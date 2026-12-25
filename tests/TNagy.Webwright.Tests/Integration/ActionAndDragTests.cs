using TNagy.Webwright.Tests.Infrastructure;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Tests.Integration;

[TestClass]
public class AdditionalElementActionTests : BrowserTestBase
{
    [TestInitialize]
    public Task Load() => SetHtmlAsync("""
<style>#pad { position: absolute; left: 20px; top: 100px; width: 200px; height: 100px; border: 10px solid; padding: 5px }</style>
<input id="i" aria-label="field">
<p id="words">select these words</p>
<div id="pad">pad</div>
<script>
  window.log = [];
  const i = document.getElementById('i');
  for (const type of ['keydown', 'blur']) i.addEventListener(type, e => log.push(type + (e.key ? ':' + e.key : '')));
  const pad = document.getElementById('pad');
  for (const type of ['click', 'custom', 'keydown', 'dragstart', 'pointerdown']) {
    pad.addEventListener(type, e => log.push([e.constructor.name, e.type, e.bubbles, e.detail?.id ?? e.key ?? '', e.offsetX ?? ''].join('|')));
  }
</script>
""");

    private Task<string[]?> LogAsync() => Page.EvaluateAsync<string[]>("window.log.splice(0)");

    [TestMethod]
    public async Task DispatchEvent_CreatesTheMatchingEventClass()
    {
        var pad = Page.Locator("#pad");
        await pad.DispatchEventAsync("click");
        await pad.DispatchEventAsync("keydown", new { key = "Q" });
        await pad.DispatchEventAsync("custom", new { detail = new { id = 7 }, bubbles = false });
        await pad.DispatchEventAsync("dragstart");
        await Page.DispatchEventAsync("#pad", "pointerdown");
        var log = await LogAsync();
        Assert.AreEqual(5, log!.Length);
        StringAssert.StartsWith(log[0], "MouseEvent|click|true");
        StringAssert.StartsWith(log[1], "KeyboardEvent|keydown|true|Q");
        StringAssert.StartsWith(log[2], "CustomEvent|custom|false|7");
        StringAssert.StartsWith(log[3], "DragEvent|dragstart|true");
        StringAssert.StartsWith(log[4], "PointerEvent|pointerdown|true");
    }

    [TestMethod]
    public async Task Blur_SelectText_AndPressSequentially()
    {
        var input = Page.Locator("#i");
        await input.PressSequentiallyAsync("hi");
        await Expect(input).ToHaveValueAsync("hi");
        CollectionAssert.AreEqual(new[] { "keydown:h", "keydown:i" }, await LogAsync());

        await input.SelectTextAsync();
        await Page.Keyboard.TypeAsync("z");
        await Expect(input).ToHaveValueAsync("z");

        await input.BlurAsync();
        await Expect(input).Not.ToBeFocusedAsync();
        CollectionAssert.Contains(await LogAsync(), "blur");

        await Page.Locator("#words").SelectTextAsync();
        Assert.AreEqual("select these words", await Page.EvaluateAsync<string>("getSelection().toString()"));
    }

    [TestMethod]
    public async Task Click_PositionIsRelativeToThePaddingBox()
    {
        await Page.Locator("#pad").ClickAsync(new ClickOptions { Position = new Position(7, 9) });
        CollectionAssert.AreEqual(new[] { "PointerEvent|pointerdown|true||7", "PointerEvent|click|true||7" }, await LogAsync());
    }

    [TestMethod]
    public async Task Click_PositionOutsideTheViewport_IsScrolledTo()
    {
        await SetHtmlAsync("""
<body style="margin:0"><div id="tall" style="width:100px;height:5000px" onclick="window.y = event.offsetY"></div>
<div style="height:100px;overflow:auto" id="box"><div id="inner" style="height:2000px;width:100px" onclick="window.z = event.offsetY"></div></div>
""");
        await Page.Locator("#tall").ClickAsync(new ClickOptions { Position = new Position(5, 4500), Timeout = 3_000 });
        Assert.AreEqual(4500, await Page.EvaluateAsync<int>("window.y"));
        await Page.Locator("#inner").ClickAsync(new ClickOptions { Position = new Position(5, 1500), Timeout = 3_000 });
        Assert.AreEqual(1500, await Page.EvaluateAsync<int>("window.z"));
    }

    [TestMethod]
    public async Task Click_Trial_ChecksActionabilityWithoutClicking()
    {
        await Page.Locator("#pad").ClickAsync(new ClickOptions { Trial = true });
        Assert.AreEqual(0, (await LogAsync())!.Length);
        await Page.EvaluateAsync<object>("document.getElementById('pad').style.display = 'none'");
        await Assert.ThrowsAsync<WebwrightTimeoutException>(() => Page.Locator("#pad").ClickAsync(new ClickOptions { Trial = true, Timeout = 400 }));
    }

    [TestMethod]
    public async Task Click_WaitsForAnAnimationToFinish()
    {
        await SetHtmlAsync("""
<style>@keyframes slide { from { transform: translateX(400px) } to { transform: none } }
button { animation: slide 1.2s linear }</style>
<button onclick="window.moving = document.getAnimations().length">Go</button>
""");
        await Page.Locator("button").ClickAsync();
        Assert.AreEqual(0, await Page.EvaluateAsync<int>("window.moving"));
    }

    [TestMethod]
    public async Task PagesBehindOtherPages_KeepRenderingAndStayClickable()
    {
        await SetHtmlAsync("<button onclick=\"window.n = 1\">Go</button>");
        var others = new List<BrowserContext>();
        try
        {
            for (var i = 0; i < 4; i++)
            {
                others.Add(await Browser.NewContextAsync());
                await others[^1].NewPageAsync();
            }

            Assert.AreEqual("visible", await Page.EvaluateAsync<string>("document.visibilityState"));
            await Page.Locator("button").ClickAsync(new ClickOptions { Timeout = 3_000 });
            Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.n"));
        }
        finally
        {
            foreach (var context in others)
            {
                await context.CloseAsync();
            }
        }
    }

    [TestMethod]
    public async Task Click_NeverStableElement_TimesOutUnlessForced()
    {
        // A timer moves the button, not a CSS animation: timers keep running when the browser does not paint frames,
        // so the button's box changes between the two frames the stability check compares.
        await SetHtmlAsync("""
<style>button { width: 300px }</style>
<button onclick="window.n = 1">Go</button>
<script>
  const moving = document.querySelector('button');
  let step = 0;
  setInterval(() => { moving.style.marginLeft = (step = (step + 1) % 500) + 'px'; }, 10);
</script>
""");
        // Wait until the animation has visibly moved the button, so the stability check runs against a moving element.
        await Page.WaitForFunctionAsync("""
() => {
  const b = document.querySelector('button');
  if (window.startX === undefined) window.startX = b.getBoundingClientRect().x;
  return b.getBoundingClientRect().x !== window.startX;
}
""");
        // Diagnostics for the macOS CI failure: frames the page runs, box positions it sees, and its visibility.
        var samples = await Page.EvaluateAsync<string>("""
() => new Promise((resolve) => {
  const b = document.querySelector('button');
  const xs = [];
  let frames = 0;
  const frame = () => { frames++; requestAnimationFrame(frame); };
  requestAnimationFrame(frame);
  const sampler = setInterval(() => xs.push(b.getBoundingClientRect().x), 50);
  setTimeout(() => {
    clearInterval(sampler);
    resolve(JSON.stringify({ frames, xs, visibility: document.visibilityState, focus: document.hasFocus() }));
  }, 300);
})
""");
        WebwrightTimeoutException? error = null;
        try
        {
            await Page.Locator("button").ClickAsync(new ClickOptions { Timeout = 800 });
        }
        catch (WebwrightTimeoutException timeout)
        {
            error = timeout;
        }

        Assert.IsNotNull(error, $"the click went through an unstable element; page samples: {samples}");
        StringAssert.Contains(error.Message, "not stable");
        await Page.Locator("button").ClickAsync(new ClickOptions { Force = true });
        Assert.AreEqual(1, await Page.EvaluateAsync<int>("window.n"));
    }
}

[TestClass]
public class DragAndDropTests : BrowserTestBase
{
    [TestInitialize]
    public Task Load() => SetHtmlAsync("""
<style>div { width: 100px; height: 60px; border: 1px solid; margin: 10px }</style>
<div id="card" draggable="true">card</div>
<div id="bin">bin</div>
<div id="wall">wall</div>
<div id="knob">knob</div>
<div id="slot" style="margin-top: 1500px">slot</div>
<button onclick="window.log.push('clicked')">after</button>
<script>
  window.log = [];
  const card = document.getElementById('card');
  card.addEventListener('dragstart', e => { log.push('dragstart'); e.dataTransfer.setData('text/plain', 'payload'); });
  card.addEventListener('dragend', e => log.push('dragend:' + e.dataTransfer.dropEffect));
  for (const id of ['bin', 'slot']) {
    const zone = document.getElementById(id);
    zone.addEventListener('dragenter', e => { e.preventDefault(); });
    zone.addEventListener('dragover', e => e.preventDefault());
    zone.addEventListener('drop', e => { e.preventDefault(); log.push('drop:' + id + ':' + e.dataTransfer.getData('text/plain')); });
  }
  const knob = document.getElementById('knob');
  knob.addEventListener('mousedown', () => {
    let moves = 0;
    const move = e => { moves++; window.buttons = e.buttons; };
    document.addEventListener('mousemove', move);
    document.addEventListener('mouseup', e => {
      document.removeEventListener('mousemove', move);
      log.push('released on ' + e.target.id + ' after ' + moves + ' moves, buttons ' + window.buttons);
    }, { once: true });
  });
</script>
""");

    private Task<string[]?> LogAsync() => Page.EvaluateAsync<string[]>("window.log");

    [TestMethod]
    public async Task DragTo_NativeDraggable_DeliversDataAndEndsTheDrag()
    {
        await Page.Locator("#card").DragToAsync(Page.Locator("#bin"));
        await Page.WaitForFunctionAsync("window.log.length >= 3");
        var log = (await LogAsync())!;
        CollectionAssert.AreEqual(new[] { "dragstart", "drop:bin:payload" }, log.Take(2).ToArray());
        StringAssert.StartsWith(log[2], "dragend:");
        Assert.AreNotEqual("dragend:none", log[2]);

        // The mouse is usable again afterwards.
        await Page.Locator("button").ClickAsync();
        CollectionAssert.Contains(await LogAsync(), "clicked");
    }

    [TestMethod]
    public async Task DragAndDrop_ScrollsToAnOffscreenTarget()
    {
        await Page.DragAndDropAsync("#card", "#slot", new DragOptions { Steps = 5 });
        await Page.WaitForFunctionAsync("window.log.some(l => l.startsWith('dragend'))");
        CollectionAssert.Contains(await LogAsync(), "drop:slot:payload");
    }

    [TestMethod]
    public async Task DragTo_NonAcceptingTarget_DoesNotDrop()
    {
        await Page.Locator("#card").DragToAsync(Page.Locator("#wall"));
        await Page.WaitForFunctionAsync("window.log.some(l => l.startsWith('dragend'))");
        CollectionAssert.AreEqual(new[] { "dragstart", "dragend:none" }, await LogAsync());
    }

    [TestMethod]
    public async Task ManualMouse_DragsNativeElements_AndEscapeCancels()
    {
        var from = (await Page.Locator("#card").BoundingBoxAsync())!;
        var to = (await Page.Locator("#bin").BoundingBoxAsync())!;
        await Page.Mouse.MoveAsync(from.X + 10, from.Y + 10);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync(to.X + 10, to.Y + 10, steps: 4);
        await Page.Keyboard.PressAsync("Escape");
        await Page.Mouse.UpAsync();
        await Page.WaitForFunctionAsync("window.log.some(l => l.startsWith('dragend'))");
        CollectionAssert.AreEqual(new[] { "dragstart", "dragend:none" }, await LogAsync());
    }

    [TestMethod]
    public async Task DragStart_Prevented_FallsBackToMouseEvents()
    {
        await Page.EvaluateAsync<object>("document.getElementById('card').addEventListener('dragstart', e => e.preventDefault())");
        await Page.Locator("#card").DragToAsync(Page.Locator("#bin"));
        CollectionAssert.AreEqual(new[] { "dragstart" }, await LogAsync());
    }

    [TestMethod]
    public async Task DragTo_PointerDrivenWidget_GetsMovesWithTheButtonHeld()
    {
        await Page.Locator("#knob").DragToAsync(Page.Locator("#wall"), new DragOptions { Steps = 5 });
        CollectionAssert.AreEqual(new[] { "released on wall after 5 moves, buttons 1" }, await LogAsync());
    }

    [TestMethod]
    public async Task DragTo_MissingTarget_ReleasesTheButton()
    {
        await Assert.ThrowsAsync<WebwrightTimeoutException>(
            () => Page.Locator("#knob").DragToAsync(Page.Locator("#nothing"), new DragOptions { Timeout = 500 }));
        StringAssert.StartsWith((await LogAsync())!.Single(), "released on knob");
    }

    [TestMethod]
    public async Task DragTo_Trial_DoesNothing()
    {
        await Page.Locator("#card").DragToAsync(Page.Locator("#bin"), new DragOptions { Trial = true });
        Assert.AreEqual(0, (await LogAsync())!.Length);
    }
}
