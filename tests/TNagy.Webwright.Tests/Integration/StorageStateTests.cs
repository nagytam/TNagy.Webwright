using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public sealed class StorageStateTests : BrowserTestBase
{
    /// <summary>Fills localStorage, cookies and an IndexedDB database with values JSON cannot express.</summary>
    private const string Fill = """
        (async () => {
          localStorage.setItem('token', 'abc "quoted" é');
          document.cookie = 'kept=1; max-age=3600';
          document.cookie = 'session=2';
          const open = indexedDB.open('app', 3);
          open.onupgradeneeded = () => {
            const people = open.result.createObjectStore('people', { keyPath: 'id' });
            people.createIndex('byName', 'name', { unique: true });
            people.createIndex('byTag', 'tags', { multiEntry: true });
            open.result.createObjectStore('loose', { autoIncrement: true });
          };
          const db = await new Promise(r => open.onsuccess = () => r(open.result));
          const tx = db.transaction(['people', 'loose'], 'readwrite');
          const shared = { n: 1 };
          const bytes = new Uint8Array([1, 2, 3, 250]);
          const value = {
            id: 1, name: 'Ada', tags: ['a', 'b'], when: new Date(1000), big: 12n ** 30n, nothing: undefined,
            odd: [NaN, -Infinity, -0], re: /a+/gi, map: new Map([[{ k: 1 }, new Set([1, 2])]]), bytes,
            view: new DataView(bytes.buffer, 1, 2), blob: new Blob(['blob text'], { type: 'text/plain' }),
            file: new File(['file text'], 'f.txt', { type: 'text/plain', lastModified: 5 }),
            twice: [shared, shared], ['__proto__']: 'own', nested: { o: 1, ref: 2 }
          };
          value.self = value;
          tx.objectStore('people').put(value);
          tx.objectStore('loose').put('first', new Date(2000));
          tx.objectStore('loose').put(new ArrayBuffer(2), [1, 'x']);
          await new Promise(r => tx.oncomplete = r);
          db.close();
        })()
        """;

    private const string Check = """
        (async () => {
          const request = r => new Promise((ok, no) => { r.onsuccess = () => ok(r.result); r.onerror = () => no(r.error); });
          const db = await request(indexedDB.open('app'));
          const tx = db.transaction(['people', 'loose']);
          const people = tx.objectStore('people');
          const [v, byTag, looseKeys, loose] = await Promise.all([
            request(people.index('byName').get('Ada')), request(people.index('byTag').count('b')),
            request(tx.objectStore('loose').getAllKeys()), request(tx.objectStore('loose').getAll())]);
          const checks = {
            version: db.version === 3, keyPath: people.keyPath === 'id', unique: people.index('byName').unique,
            multiEntry: byTag === 1, auto: tx.objectStore('loose').autoIncrement, date: v.when.getTime() === 1000,
            big: v.big === 12n ** 30n, undef: 'nothing' in v && v.nothing === undefined,
            numbers: Number.isNaN(v.odd[0]) && v.odd[1] === -Infinity && Object.is(v.odd[2], -0),
            regexp: v.re.source === 'a+' && v.re.flags === 'gi',
            map: [...v.map][0][0].k === 1 && [...v.map][0][1].has(2),
            bytes: v.bytes instanceof Uint8Array && v.bytes.join() === '1,2,3,250',
            view: v.view instanceof DataView && v.view.getUint8(0) === 2 && v.view.buffer === v.bytes.buffer,
            blob: await v.blob.text() === 'blob text' && v.blob.type === 'text/plain',
            file: v.file.name === 'f.txt' && v.file.lastModified === 5 && await v.file.text() === 'file text',
            identity: v.twice[0] === v.twice[1] && v.self === v,
            proto: Object.getOwnPropertyDescriptor(v, '__proto__')?.value === 'own',
            nested: v.nested.o === 1 && v.nested.ref === 2,
            looseKeys: looseKeys[0].getTime() === 2000 && looseKeys[1][1] === 'x',
            loose: loose[0] === 'first' && loose[1].byteLength === 2,
          };
          db.close();
          return Object.entries(checks).filter(([, ok]) => !ok).map(([name]) => name).join();
        })()
        """;

    private async Task<StorageState> FillAndSaveAsync(BrowserContextStorageStateOptions options)
    {
        Server.Route("/storage", "<title>storage</title>");
        await Page.GotoAsync(Server.Url("/storage"));
        await Page.EvaluateAsync<object>(Fill);
        // Saved although no page of the origin is open any more.
        await Page.GotoAsync("about:blank");
        return StorageState.Parse(await Context.StorageStateAsync(options));
    }

    [TestMethod]
    public async Task CookiesLocalStorageAndIndexedDb_AreRestoredFromAFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "webwright-state-" + Guid.NewGuid().ToString("N") + ".json");
        var pages = 0;
        Context.Page += (_, _) => pages++;
        try
        {
            var state = await FillAndSaveAsync(new() { Path = path, IndexedDB = true });
            Assert.AreEqual(0, pages, "saving opens no page of the context");
            Assert.AreEqual(1, Context.Pages.Count);
            Assert.AreEqual(2, state.Cookies.Count);
            Assert.AreEqual(1, state.Origins.Count);
            var before = Server.Requests.Count(r => r.Path == "/");

            await using var context = await Browser.NewContextAsync(new() { StorageStatePath = path });
            Assert.AreEqual(0, context.Pages.Count);
            Assert.AreEqual(before, Server.Requests.Count(r => r.Path == "/"), "restoring asks the server for nothing");
            var page = await context.NewPageAsync();
            await page.GotoAsync(Server.Url("/storage"));

            Assert.AreEqual("abc \"quoted\" é", await page.LocalStorage.GetItemAsync("token"));
            var cookies = await page.EvaluateAsync<string>("document.cookie");
            StringAssert.Contains(cookies, "kept=1");
            StringAssert.Contains(cookies, "session=2");
            Assert.AreEqual(string.Empty, await page.EvaluateAsync<string>(Check));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task SetStorageState_ReplacesTheCookiesOfTheContext()
    {
        var path = Path.Combine(Path.GetTempPath(), "webwright-set-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await FillAndSaveAsync(new() { Path = path });
            Assert.AreEqual(2, (await Context.CookiesAsync()).Count);

            await Context.ClearCookiesAsync();
            Assert.AreEqual(0, (await Context.CookiesAsync()).Count);

            await Context.SetStorageStateAsync(path);
            Assert.AreEqual(2, (await Context.CookiesAsync()).Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task State_AsAnObject_WithoutIndexedDb()
    {
        var state = await FillAndSaveAsync(new());
        Assert.IsNull(state.Origins.Single().IndexedDb);
        var parsed = StorageState.Parse(state.ToJson());
        StringAssert.Contains(state.ToJson(), "\"localStorage\"");

        await using var context = await Browser.NewContextAsync(new() { StorageState = parsed });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/storage"));

        Assert.AreEqual(1, (await page.LocalStorage.KeysAsync()).Count);
        Assert.AreEqual(0, (await page.IndexedDb.DatabaseNamesAsync()).Count);
        // What was restored is saved again, without a visit.
        await using var second = await Browser.NewContextAsync(new() { StorageState = parsed });
        Assert.AreEqual("token", StorageState.Parse(await second.StorageStateAsync()).Origins.Single().LocalStorage.Single().Name);
    }

    [TestMethod]
    public async Task ApiClients_ShareTheState()
    {
        Server.Route("/login", "ok", setCookie: "auth=yes; Path=/");
        Server.Route("/api-me", "me");
        await using var playwright = await Playwright.CreateAsync();
        await using var client = await playwright.ApiRequest.NewContextAsync();
        await client.GetAsync(Server.Url("/login"));
        var state = StorageState.Parse(await client.StorageStateAsync());
        Assert.AreEqual("auth", state.Cookies.Single().Name);

        // Into a browser context, and from it into another client.
        await using var context = await Browser.NewContextAsync(new() { StorageState = state });
        var page = await context.NewPageAsync();
        await page.GotoAsync(Server.Url("/api-me"));
        Assert.AreEqual("auth=yes", await page.EvaluateAsync<string>("document.cookie"));
        var again = StorageState.Parse(await context.ApiRequest.StorageStateAsync());
        await using var other = await playwright.ApiRequest.NewContextAsync(new() { StorageState = again });
        await other.GetAsync(Server.Url("/api-me?other"));
        Assert.AreEqual("auth=yes", Server.Requests.Last(r => r.Path == "/api-me").CookieHeader);
    }

    [TestMethod]
    public async Task ValuesThatCannotBeSaved_AreReported()
    {
        Server.Route("/storage", "<title>storage</title>");
        await Page.GotoAsync(Server.Url("/storage"));
        await Page.EvaluateAsync<object>("""
            (async () => {
              const key = await crypto.subtle.generateKey({ name: 'AES-GCM', length: 128 }, false, ['encrypt']);
              const open = indexedDB.open('keys');
              open.onupgradeneeded = () => open.result.createObjectStore('s');
              const db = await new Promise(r => open.onsuccess = () => r(open.result));
              const tx = db.transaction('s', 'readwrite');
              tx.objectStore('s').put(key, 1);
              await new Promise(r => tx.oncomplete = r);
              db.close();
            })()
            """);

        var error = await Assert.ThrowsAsync<EvaluationException>(() => Context.StorageStateAsync(new() { IndexedDB = true }));

        StringAssert.Contains(error.Message, "CryptoKey");
    }
}
