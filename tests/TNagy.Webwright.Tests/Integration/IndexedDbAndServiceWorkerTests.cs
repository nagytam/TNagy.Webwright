using TNagy.Webwright.Tests.Infrastructure;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class IndexedDbTests : BrowserTestBase
{
    // Creates "shop" with an "items" store (keyPath id, index byName) holding two records.
    private const string SeedScript = """
(async () => {
  await new Promise((resolve, reject) => {
    const open = indexedDB.open('shop', 1);
    open.onupgradeneeded = () => {
      const store = open.result.createObjectStore('items', { keyPath: 'id' });
      store.createIndex('byName', 'name', { unique: false });
    };
    open.onsuccess = () => {
      const tx = open.result.transaction('items', 'readwrite');
      const store = tx.objectStore('items');
      store.put({ id: 1, name: 'apple' });
      store.put({ id: 2, name: 'banana' });
      tx.oncomplete = () => { open.result.close(); resolve(); };
      tx.onerror = () => reject(tx.error);
    };
    open.onerror = () => reject(open.error);
  });
  return true;
})()
""";

    [TestInitialize]
    public async Task Seed()
    {
        Server.Route("/db", "<!doctype html><title>db</title>");
        await Page.GotoAsync(Server.Url("/db"));
        Assert.IsTrue(await Page.EvaluateAsync<bool>(SeedScript));
    }

    [TestMethod]
    public async Task DatabaseNames_ListsTheSeededDatabase()
    {
        var names = await Page.IndexedDb.DatabaseNamesAsync();
        CollectionAssert.Contains(names.ToList(), "shop");
    }

    [TestMethod]
    public async Task GetDatabase_ReportsVersionStoresAndIndexes()
    {
        var db = await Page.IndexedDb.GetDatabaseAsync("shop");
        Assert.AreEqual("shop", db.Name);
        Assert.AreEqual(1, db.Version);

        var store = db.ObjectStores.Single();
        Assert.AreEqual("items", store.Name);
        Assert.AreEqual("id", store.KeyPath);
        Assert.IsFalse(store.AutoIncrement);

        var index = store.Indexes.Single();
        Assert.AreEqual("byName", index.Name);
        Assert.AreEqual("name", index.KeyPath);
        Assert.IsFalse(index.Unique);
    }

    [TestMethod]
    public async Task Records_ReturnTheStoredValuesInKeyOrder()
    {
        var records = await Page.IndexedDb.RecordsAsync("shop", "items");
        Assert.AreEqual(2, records.Count);
        Assert.AreEqual("1", records[0].Key);
        Assert.AreEqual("2", records[1].Key);
        // Structured-clone objects come back as their description, so the value is not expanded.
        Assert.IsFalse(string.IsNullOrEmpty(records[0].Value));
    }

    [TestMethod]
    public async Task Records_PagesWithSkipAndSize()
    {
        var second = await Page.IndexedDb.RecordsAsync("shop", "items", skip: 1, pageSize: 1);
        Assert.AreEqual(1, second.Count);
        Assert.AreEqual("2", second[0].Key);
    }

    [TestMethod]
    public async Task ClearObjectStore_RemovesRecordsButKeepsTheSchema()
    {
        await Page.IndexedDb.ClearObjectStoreAsync("shop", "items");
        Assert.AreEqual(0, (await Page.IndexedDb.RecordsAsync("shop", "items")).Count);
        Assert.AreEqual("items", (await Page.IndexedDb.GetDatabaseAsync("shop")).ObjectStores.Single().Name);
    }

    [TestMethod]
    public async Task DeleteDatabase_RemovesIt()
    {
        await Page.IndexedDb.DeleteDatabaseAsync("shop");
        CollectionAssert.DoesNotContain((await Page.IndexedDb.DatabaseNamesAsync()).ToList(), "shop");
    }

    [TestMethod]
    public async Task OnAboutBlank_Throws()
    {
        var blank = await Context.NewPageAsync();
        await Assert.ThrowsAsync<WebwrightException>(() => blank.IndexedDb.DatabaseNamesAsync());
    }
}

[TestClass]
public class ServiceWorkerTests : BrowserTestBase
{
    private const string RegisterScript = "navigator.serviceWorker.register('/sw.js', { scope: '/scoped/' }).then(() => navigator.serviceWorker.ready).then(() => true)";

    [TestInitialize]
    public async Task Register()
    {
        Server.Route("/sw.js", "self.addEventListener('install', () => self.skipWaiting());", "application/javascript");
        Server.Route("/scoped/", "<!doctype html><title>scoped</title>");
        await Page.GotoAsync(Server.Url("/scoped/"));
        Assert.IsTrue(await Page.EvaluateAsync<bool>(RegisterScript));
    }

    private async Task<ServiceWorkerRegistration> FindRegistrationAsync()
    {
        // Registration events arrive after the domain is enabled; poll briefly for them.
        for (var i = 0; i < 50; i++)
        {
            var found = (await Page.ServiceWorkers.RegistrationsAsync())
                .FirstOrDefault(r => r.ScopeUrl.EndsWith("/scoped/", StringComparison.Ordinal));
            if (found is not null && found.Versions.Count > 0)
            {
                return found;
            }

            await Task.Delay(100);
        }

        Assert.Fail("the service worker registration was never reported");
        throw new InvalidOperationException();
    }

    [TestMethod]
    public async Task Registrations_ReportScopeAndScript()
    {
        var registration = await FindRegistrationAsync();
        StringAssert.EndsWith(registration.ScopeUrl, "/scoped/");
        Assert.IsTrue(registration.Versions.Any(v => v.ScriptUrl.EndsWith("/sw.js", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Versions_ReportAStatus()
    {
        var registration = await FindRegistrationAsync();
        var version = registration.Versions.First();
        CollectionAssert.Contains(new[] { "new", "installing", "installed", "activating", "activated", "redundant" }, version.Status);
    }

    [TestMethod]
    public async Task Unregister_RemovesTheRegistration()
    {
        var registration = await FindRegistrationAsync();
        await Page.ServiceWorkers.UnregisterAsync(registration.ScopeUrl);

        for (var i = 0; i < 50; i++)
        {
            var remaining = await Page.ServiceWorkers.RegistrationsAsync();
            if (!remaining.Any(r => r.Id == registration.Id))
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail("the registration was still reported after unregister");
    }

    [TestMethod]
    public async Task Disable_ThenReadingAgain_ReEnablesAndReportsRegistrations()
    {
        await FindRegistrationAsync();
        await Page.ServiceWorkers.DisableAsync();
        var again = await FindRegistrationAsync();
        StringAssert.EndsWith(again.ScopeUrl, "/scoped/");
    }
}
