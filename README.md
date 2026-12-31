# TNagy.Webwright

A browser automation library for .NET in the style of Playwright, written entirely in C#.
It drives Chrome and Microsoft Edge directly over the Chrome DevTools Protocol (CDP). There is no
Node.js dependency and no bundled browser: it uses a browser installed on your machine, or one you
ask it to download.

Coming from Microsoft.Playwright? See [Migrating from Playwright for .NET](#migrating-from-playwright-for-net).

## Requirements

- .NET SDK 11 (the library and tests target `net11.0`)
- Google Chrome, Chromium or Microsoft Edge. See [Browsers](#browsers) for how one is found.

## Quick start

```csharp
using TNagy.Webwright;

await using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(); // headless by default
await using var context = await browser.NewContextAsync();
var page = await context.NewPageAsync();

await page.GotoAsync("https://example.com");
await Assertions.Expect(page).ToHaveTitleAsync("Example Domain");
await page.GetByRole("link").ClickAsync();
```

Launch options: `Headless` (default `true`), `ExecutablePath`, `Channel`, `Args`, `Timeout`,
`ChromiumSandbox`, `Proxy` and `FakeMedia` (fake camera and microphone).

## Examples

[`samples/TNagy.Webwright.Samples`](https://github.com/nagytam/TNagy.Webwright/blob/main/samples/TNagy.Webwright.Samples/Examples.cs) holds runnable examples. They serve
their own pages, so they work offline, and the test suite runs each of them.

```bash
dotnet run --project samples/TNagy.Webwright.Samples
```

Name one to run it alone, and add `--headed` to watch:

```bash
dotnet run --project samples/TNagy.Webwright.Samples -- forms --headed
```

| Example | Shows |
| --- | --- |
| `quickstart` | Navigation, role locators, retrying assertions |
| `forms` | Filling, selecting, checking, soft assertions |
| `network` | Routing, faked responses, waiting for a response |
| `popups-and-frames` | New windows and iframes |
| `components` | One helper for the page, a part of it and an iframe (`ILocatorScope`) |
| `mobile` | Device emulation, touch, color scheme, geolocation |
| `debugging` | Console messages, page errors, tracing |

## When something fails inside a callback

A route handler that throws aborts its request, so the page only sees a network error. Subscribe to the context's
`RouteHandlerFailed` to get the exception; `ContextTest` of the MSTest helpers writes it to the test output.

```csharp
context.RouteHandlerFailed += failure => Console.WriteLine($"{failure.Request.Url}: {failure.Exception}");
```

## Asserting on page errors

`Expect(page)` also checks what the page reported: console messages, uncaught errors and failed or HTTP-error
requests. The checks read the page's histories, which keep the last 200 entries and survive navigations, so clear
them before the action under test.

```csharp
await page.ClearConsoleMessagesAsync();
await page.ClearPageErrorsAsync();
await page.GotoAsync(url);

await Assertions.Expect(page).ToHaveNoConsoleErrorsAsync(ignore: new Regex("favicon"));
await Assertions.Expect(page).ToHaveNoPageErrorsAsync();
await Assertions.Expect(page).ToHaveNoFailedRequestsAsync();
await Assertions.Expect(page).ToHaveNoHttpErrorsAsync(ignore: new Regex("/analytics"));
await Assertions.Expect(page).ToHaveConsoleMessageAsync("saved", type: "log");
await Assertions.Expect(page).Not.ToHavePageErrorAsync(new Regex("TypeError"));
```

- `ToHaveNoConsoleErrorsAsync` looks at messages of type `error`. `ToHaveConsoleMessageAsync` takes exact text, or a
  `Regex`, and an optional `type` such as `"warning"`.
- `ToHaveNoPageErrorsAsync` and `ToHavePageErrorAsync` read the errors that the `PageError` event passes.
- `ToHaveNoFailedRequestsAsync` looks for requests that failed at the network level. `ToHaveNoHttpErrorsAsync` looks
  for responses with status 400 and above.
- The `ignore` pattern excludes messages, errors or URLs that match it. A failed assertion names what it found.

## Waiting and timeouts

- Actions wait for their element to be ready, and assertions retry, until a timeout: 30 s for actions and
  navigations (`SetDefaultTimeout`), 5 s for assertions (`Assertions.DefaultTimeout`). Retries start a few
  milliseconds apart and back off to 100 ms.
- The timeout also applies when the page cannot answer, for example while a dialog is open. Typing with a
  `Delay` is not cut off by it.
- Every action, wait and assertion takes a `CancellationToken`.
- A page's console, error, frame and crash events are delivered one at a time, in order. A handler that blocks
  holds back the ones after it.

## Page objects and helpers

`Page`, `Frame`, `FrameLocator` and `Locator` implement `ILocatorScope`, the locator factories they share. Take it in
a helper that should not care where its markup is. Through the interface every scope has `Locator(selector)`; on a
`Locator` itself that method is called `Locate`.

```csharp
static Task SignInAsync(ILocatorScope form, string email) => form.GetByLabel("Email").FillAsync(email);
```

## Browsers

Without options, `LaunchAsync` uses the first of: `WEBWRIGHT_CHROME`, an installed Chrome or
Chromium, a Chrome downloaded by `ChromeInstaller`, then another Chromium-based browser (Edge, and
Brave on macOS). `ExecutablePath` overrides all of this.

For Edge, set `Channel` to `msedge`, `msedge-beta`, `msedge-dev` or `msedge-canary`
(`WEBWRIGHT_EDGE` overrides where it is). `chrome` asks for Chrome or Chromium only.

`ChromeInstaller` downloads Chrome for Testing when no Chrome is installed. Nothing is downloaded
unless you call it, for example from a test setup method:

```csharp
using TNagy.Webwright;

string chrome = await ChromeInstaller.EnsureInstalledAsync(
    progress: new Progress<ChromeInstallProgress>(p => Console.WriteLine($"{p.Stage} {p.Fraction:P0}")));
```

`ChromeInstallerOptions` sets the cache directory, the release channel, a mirror for the version
list, and whether an installed Chrome is acceptable. `LaunchAsync` finds Stable downloads in the
default cache by itself; in other cases pass the returned path as `ExecutablePath`.

Two other ways to start:

- `Chromium.LaunchPersistentContextAsync(userDataDir)` keeps cookies and storage between runs, and
  can load unpacked extensions. The directory is never deleted.
- `Chromium.ConnectOverCDPAsync("http://localhost:9222")` attaches to a running browser. Closing it
  disconnects and leaves the browser and its tabs running.

## API surface

| Area | Entry points |
| --- | --- |
| Browser | `LaunchAsync`, `LaunchPersistentContextAsync`, `ConnectOverCDPAsync`, `Browser.NewContextAsync`, `NewPageAsync` |
| Context options | viewport, device scale, mobile, touch, user agent, locale, time zone, color scheme, headers, HTTP credentials, proxy, permissions, geolocation, offline, base URL, JavaScript off, HTTPS errors (`BrowserNewContextOptions`); presets in `playwright.Devices["iPhone 13"]` |
| Pages | `GotoAsync`, `ReloadAsync`, `GoBackAsync`, `GoForwardAsync`, `SetContentAsync`, `EvaluateAsync<T>`, `EvaluateHandleAsync`, `WaitForFunctionAsync`, `AddInitScriptAsync`, `ExposeFunctionAsync`, `ExposeBindingAsync`, `AddScriptTagAsync` |
| Popups and workers | `RunAndWaitForPopupAsync`, `BrowserContext.RunAndWaitForPageAsync`, `Page.Workers`, `BrowserContext.ServiceWorkers` |
| Frames | `Page.Frames`, `Page.FrameLocator`, `Locator.ContentFrame` |
| Locators | `Locator` (CSS, `xpath=`, `text=`), `GetByRole` (with `Checked`, `Disabled`, `Expanded`, `Level`, `Pressed`, `Selected`), `GetByText`, `GetByLabel`, `GetByPlaceholder`, `GetByAltText`, `GetByTitle`, `GetByTestId`; `First`/`Last`/`Nth`/`Filter`/`And`/`Or` |
| Actions | `ClickAsync` (with `Delay`), `DblClickAsync`, `FillAsync`, `PressSequentiallyAsync`, `PressAsync`, `CheckAsync`, `SelectOptionAsync`, `HoverAsync`, `TapAsync`, `DragToAsync`, `DispatchEventAsync` |
| Files | `SetInputFilesAsync`, `RunAndWaitForFileChooserAsync`, `RunAndWaitForDownloadAsync`, `Download.SaveAsAsync` |
| Input | `Page.Keyboard`, `Page.Mouse`, `Page.Touchscreen` (tap, scroll, pinch) |
| Assertions | `Assertions.Expect(locator or page)` with `Not`, auto-retry until timeout; `ToHaveRoleAsync`, `ToHaveAccessibleNameAsync`, `ToHaveAccessibleDescriptionAsync`, `ToHaveAccessibleErrorMessageAsync`, `ToMatchAriaSnapshotAsync`; page errors `ToHaveNoConsoleErrorsAsync`, `ToHaveConsoleMessageAsync`, `ToHaveNoPageErrorsAsync`, `ToHavePageErrorAsync`, `ToHaveNoFailedRequestsAsync`, `ToHaveNoHttpErrorsAsync`; `SoftAssertions` |
| Locator handlers | `Page.AddLocatorHandlerAsync` runs a handler when an overlay blocks an action, `RemoveLocatorHandlerAsync` |
| Capture | `Page.ScreenshotAsync` (full page, clip, mask, JPEG), `Locator.ScreenshotAsync`, `Page.PdfAsync`, video via `RecordVideoDir` |
| Network | `RouteAsync` on a page or context (fulfill, continue, abort, fallback, fetch), request/response events and waits, WebSocket frames, `Page.RouteWebSocketAsync` (mocked sockets), `StartHar`, `RouteFromHarAsync`, `SetOfflineAsync`, `EmulateNetworkConditionsAsync` with `NetworkPresets` |
| API testing | `Playwright.ApiRequest.NewContextAsync`, `BrowserContext.ApiRequest` (shares cookies) |
| Cookies and storage | `AddCookiesAsync`, `CookiesAsync`, `ClearCookiesAsync`, `StorageStateAsync` (JSON), `SetStorageStateAsync`, `Page.LocalStorage`, `SessionStorage`, `IndexedDb`, `CacheStorage`, `SiteStorage` |
| Permissions and dialogs | `GrantPermissionsAsync`, `ClearPermissionsAsync`, `Dialog`, `Console`, `PageError` |
| Emulation and time | `EmulateMediaAsync`, `SetViewportSizeAsync`, `SetCpuThrottlingRateAsync`, `BrowserContext.Clock` |
| Devices | `Page.Devices` (geolocation, orientation, sensors, Bluetooth adapter), `Page.AddVirtualAuthenticatorAsync` (WebAuthn) |
| PWA and web platform | `Page.ServiceWorkers` (push and sync events too), `GetManifestAsync`, `GetInstallabilityErrorsAsync`, `FedCm`, `WebAudio`, `Animations`, `Locator.AutofillAsync` |
| Audits | `Page.Accessibility` (`SnapshotAsync`, `AuditAsync`), `Locator.AriaSnapshotAsync`, `WebVitals`, `PerformanceBudget`, `Security` (certificates, CSP, mixed content, cookies), `Css`, `DomBreakpoints` |
| Profiling | `Page.Tracing` (raw Chrome trace), `CpuProfiler`, `HeapProfiler` (snapshots, leak detection), `Coverage`, `GetPerformanceMetricsAsync` |
| Authoring | `BrowserContext.Tracing` (HTML trace viewer), `StartRecordingAsync` (writes C#), `Page.PickLocatorAsync`, `Locator.SuggestAsync` |
| Raw protocol | `BrowserContext.NewCDPSessionAsync`, `Browser.NewBrowserCDPSessionAsync` |
| Chrome built-in AI | `ChromeBuiltInModel` (availability, prompts, sessions, download progress) |

Routing and downloads, for example:

```csharp
using TNagy.Webwright;

await using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
await using var context = await browser.NewContextAsync();
await context.Tracing.StartAsync();
var page = await context.NewPageAsync();

await page.RouteAsync("**/report", route => route.FulfillAsync(new RouteFulfillOptions
{
    ContentType = "text/html",
    Body = "<a download='report.txt' href='data:text/plain,hello'>Save</a>",
}));
await page.GotoAsync("https://app.test/report");
var download = await page.RunAndWaitForDownloadAsync(() => page.GetByRole("link").ClickAsync());
await download.SaveAsAsync("report.txt");

await context.Tracing.StopAsync("trace.html");
```

## MSTest helpers

`TNagy.Webwright.MSTest` is a separate project with three base classes: `BrowserTest` (one browser per
test class), `ContextTest` (a context per test; on failure it attaches screenshots and a trace) and
`PageTest` (a page per test).

```csharp
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TNagy.Webwright.MSTest;

[TestClass]
public sealed class HomeTests : PageTest
{
    [TestMethod]
    public async Task HasATitle()
    {
        await Page.SetContentAsync("<title>Home</title>");
        await Expect(Page).ToHaveTitleAsync("Home");
    }
}
```

Override `LaunchOptions`, `ContextOptions`, `TraceOnFailure` (on by default) or
`DownloadChromeIfMissing` (off by default, Chrome only).

## Playwright compatibility

The API is modelled on Playwright for .NET: the same object model, locators, auto-waiting, strict mode and retrying
assertions, with mostly the same method names. It is **not a drop-in replacement**. Expect to change the namespace,
some types and option names, and to find that a few members do not exist. The comparisons here are against
Microsoft.Playwright 1.66.

### What carries over

- `Playwright.CreateAsync`, `Chromium.LaunchAsync`, `NewContextAsync`, `NewPageAsync` and `GotoAsync`.
- `Locator(selector)` on pages and frames, `GetByRole`, `GetByText`, `GetByLabel`, `GetByPlaceholder`,
  `GetByAltText`, `GetByTitle`, `GetByTestId`, `FrameLocator`, `First`, `Last`, `Nth`, `Filter`, `And` and `Or`.
- The common actions, and most `Expect(...)` assertions on pages and locators.
- Actions wait for their element and fail when a locator matches several. Assertions retry, for 5 s by default.
- Dialogs are dismissed when nothing handles `Dialog`.
- Device names in `playwright.Devices`.

### Interfaces

`IPlaywright`, `IBrowserType`, `IBrowser`, `IBrowserContext`, `IPage`, `IFrame`, `ILocator`, `IMouse` and
`IKeyboard` are public. They declare the members that the classes share with Playwright, and `Expect` accepts `IPage`
and `ILocator`, so code can be typed to the interfaces, with these limits:

- Members that only this library has, such as device emulation, storage inspectors and audits, are generally on the
  classes only.
- `IFrameLocator`, `IRoute`, `IRequest`, `IResponse`, `IDialog`, `IDownload` and other such types do not exist. Use
  `FrameLocator`, `Route`, `Request` and so on.
- `FilterOptions.Has`, `FilterOptions.HasNot` and `ScreenshotOptions.Mask` take a `Locator`, so cast an `ILocator`
  for them: `(Locator)row`.
- The interfaces cannot be mixed with other implementations: passing a test fake to `And`, `Or`, `DragToAsync`,
  `AddLocatorHandlerAsync` or `Expect` throws an `ArgumentException`.

## Advantages over Playwright

- **No Node.js driver.** The library talks to the browser over CDP from C#. Playwright for .NET starts a bundled
  Node.js driver process, which adds about 155 MB per build output and a slower first launch.
- **Smaller package.** `TNagy.Webwright.dll` is about 1.8 MB. `Microsoft.Playwright` is about 2.4 MB, plus the driver
  package (231 MB `.nupkg`, 688 MB extracted for all platforms).
- **No bundled browser cache.** Webwright uses a Chrome you already have, or downloads Chrome for Testing only when
  you ask it to. Playwright keeps its own browser downloads (about 593 MB here: Chromium, headless shell, ffmpeg).
- **Faster cold start.** The first launch took about 0.6 s, against about 4.0 s for Playwright, which mostly
  starts the Node driver.
- **Same speed once warm.** With the same browser binary, launch, page creation, actions and close take about the
  same time in both libraries (about 780 ms and 800 ms per run). The library adds no measurable overhead.
- **Memory follows the browser.** With the same browser binary, both libraries peak at about 200 MB.

These numbers come from one Apple M5 Mac (macOS 27), six headless iterations of a local page, and a Playwright
.NET 1.66.1 comparison. Browser choice still matters more than the library: Playwright's default headless shell
is smaller than a full installed Chrome, so Webwright with the same default browser would use more memory.

## Migrating from Playwright for .NET

### Before you start

These have no equivalent here. If you depend on one, stay on Playwright for that code:

- Firefox and WebKit.
- Connecting to a Playwright server (`ConnectAsync`). `ConnectOverCDPAsync` works.
- `trace.zip` and the Playwright trace viewer. Traces are HTML files.
- xUnit and NUnit base classes.
- Forwarding a routed WebSocket to the server (`ConnectToServer`).

See also [Known gaps](#known-gaps).

### 1. Replace the packages and namespaces

Remove the `Microsoft.Playwright` packages and add the library (the MSTest helpers are not published as a package,
so reference their project):

```bash
dotnet add package TNagy.Webwright
```

The library needs `net11.0`. Then replace the namespaces:

| Playwright | Here |
| --- | --- |
| `using Microsoft.Playwright;` | `using TNagy.Webwright;` |
| `using Microsoft.Playwright.MSTest;` | `using TNagy.Webwright.MSTest;` |
| `using static Microsoft.Playwright.Assertions;` | `using static TNagy.Webwright.Assertions;` |

There is no `playwright.ps1 install` step. An installed Chrome or Edge is used, or `ChromeInstaller` downloads one
(see [Browsers](#browsers)).

### 2. Change the other declared types

`IPage`, `ILocator`, `IFrame`, `IBrowserContext`, `IBrowser` and `IPlaywright` can stay. For types without an
interface, drop the `I`: `IRoute` is `Route`, `IResponse` is `Response`, `IFrameLocator` is `FrameLocator`, and so on.
See [Interfaces](#interfaces).

`IPlaywright` is `IAsyncDisposable`, so write `await using var playwright`, not `using`.

### 3. Rename option classes

Playwright has an options class per method; here they are shared. Target-typed `new() { … }` needs no change unless
listed in step 4.

| Playwright | Here |
| --- | --- |
| `PageClickOptions`, `LocatorClickOptions` | `ClickOptions` |
| `…FillOptions`, `…HoverOptions`, `…CheckOptions`, `…PressOptions` | `ActionOptions` |
| `PageGotoOptions`, `PageReloadOptions` | `GotoOptions` |
| `PageScreenshotOptions`, `LocatorScreenshotOptions` | `ScreenshotOptions` |
| `…GetByRoleOptions` | `GetByRoleOptions` |
| `LocatorFilterOptions` | `FilterOptions` |
| `LocatorWaitForOptions`, `PageWaitForSelectorOptions` | `WaitForOptions`; `State` takes `WaitForSelectorState` or `WaitForState` |
| `LocatorAssertionsTo…Options`, `PageAssertionsTo…Options` | `AssertionOptions` |
| `TracingStartOptions` | `ContextTracingOptions` |
| `BrowserTypeLaunchOptions`, `BrowserNewContextOptions`, `RouteFulfillOptions` | Unchanged names |

### 4. Fix what still does not compile

| Playwright | Here |
| --- | --- |
| `GetByLabel("x", new() { Exact = true })` | `GetByLabel("x", exact: true)` (the `new()` form is ambiguous) |
| `GetByText("x", new() { Exact = true })`, same for `GetByPlaceholder`, `GetByAltText`, `GetByTitle` | `GetByText("x", exact: true)` |
| `new LaunchOptions { SlowMo = 50 }` | `new BrowserTypeLaunchOptions { SlowMo = 50 }`, applied after each locator action (not after direct `Keyboard` or `Mouse` calls) |
| `BaseURL`, `IgnoreHTTPSErrors`, `ExtraHTTPHeaders` | `BaseUrl`, `IgnoreHttpsErrors`, `ExtraHttpHeaders` |
| `ViewportSize = new() { Width = 800, Height = 600 }` | `ViewportSize = new(800, 600)` |
| `SetViewportSizeAsync(800, 600)` | `SetViewportSizeAsync(new ViewportSize(800, 600))` |
| `ViewportSize.NoViewport` | `null` |
| `Position = new() { X = 1, Y = 2 }` | `Position = new(1, 2)` |
| `Modifiers = new[] { KeyboardModifier.Shift }` | Works as is. `Modifiers = KeyModifiers.Shift` (combine with `\|`) works too |
| `WaitForURLAsync(...)` on a page or a frame | `WaitForUrlAsync(...)`. This is a deliberate difference from Playwright's name, kept for consistency with the other .NET method names here. Same arguments: string, `Regex` or predicate. |
| `SetExtraHTTPHeadersAsync(...)` on a page or context | `SetExtraHttpHeadersAsync(...)`. This is a deliberate difference from Playwright's name, kept for the same reason. |
| `Keyboard.PressAsync(key, new() { Delay = 100 })` | `Keyboard.PressAsync(key, delayMs: 100)` |
| `Keyboard.TypeAsync(text, new() { Delay = 100 })` | `Keyboard.TypeAsync(text, delayMs: 100)` |
| `Mouse.MoveAsync(x, y, new() { Steps = 5 })` | `Mouse.MoveAsync(x, y, steps: 5)` |
| `Tracing.StopAsync(new() { Path = "t.zip" })` | `Tracing.StopAsync("trace.html")` |
| `page.APIRequest`, `playwright.APIRequest`, `context.APIRequest` | `ApiRequest` (on `BrowserContext` and `Playwright`) |
| `webSocketRoute.CloseAsync(...)` | `Close(...)` |
| `playwright.Firefox`, `playwright.Webkit`, `browserType.ExecutablePath` | Not available (Chromium only) |
| `page.RouteFromHARAsync`, `context.RouteFromHARAsync` | Not available: use `Route` with the recorded responses |
| `page.CancelPickLocatorAsync` | Not available |
| `request.ExistingResponse()` | `request.ExistingResponse` (a property, as in Playwright) |
| `locator.Locator(selector)` on a `Locator` | Works here too, through the `LocatorExtensions.Locator` extension; `Locate(selector)` is the class's own name, and both behave the same |

For example, this Playwright code:

```csharp
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
IPage page = await browser.NewPageAsync(new() { BaseURL = "https://example.com" });

await page.GotoAsync("/");
ILocator link = page.Locator("body").Locator("a");
await Expect(link).ToBeVisibleAsync();
await page.GetByText("Learn more", new() { Exact = true }).ClickAsync();
```

becomes:

```csharp
using TNagy.Webwright;
using static TNagy.Webwright.Assertions;

await using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync();
IPage page = await browser.NewPageAsync(new() { BaseUrl = "https://example.com" });

await page.GotoAsync("/");
ILocator link = page.Locator("body").Locator("a");
await Expect(link).ToBeVisibleAsync();
await page.GetByText("Learn more", exact: true).ClickAsync();
```

### 5. Check what compiles but behaves differently

- **Timeouts throw `WebwrightTimeoutException`, which derives from `System.TimeoutException` as Playwright's does.**
  Code that caught `WebwrightException` for timeouts must catch `TimeoutException` now. Other errors derive from
  `WebwrightException`, not `PlaywrightException`.
- **Selectors** are CSS, `xpath=`, a leading `//`, `text=`, and `role=` with `[name=…]`, `[exact]`, `[level=n]` and
  the state attributes such as `[checked]`. They chain with `>>`, and `:visible`, `:has-text()` and
  `:has-not-text()` narrow a part. Other Playwright engines, such as `id=` or `internal:` selectors, are read as CSS
  and fail there.
- `PageError` passes the error's stack, or `Name: message` when there is no stack, as a string.
  `ConsoleMessage` has `Type`, `Text`, `Location`, `Timestamp` and `Page`.
- Videos are Motion JPEG AVI files.
- A page that opens while a context WebSocket route is being added can run that route's handler twice.
- **`ClientCertificates` throws.** Remove the option, or keep the mutual-TLS part of the code on Playwright. Nothing else
  about the context changes when the option is absent.

### 6. Move the tests

`PageTest`, `ContextTest` and `BrowserTest` exist for MSTest, with these differences:

- Options are properties to override, `protected override BrowserNewContextOptions ContextOptions => new() { … };`,
  where Playwright has a `ContextOptions()` method.
- Settings come from `LaunchOptions`, not from `.runsettings` or variables such as `HEADED` and `BROWSER`.
- A failed test attaches screenshots and a trace by itself; remove your own code for that.

## Changes from the previous version

Page events were renamed to Playwright's names, and their handlers take the sender and the argument:

```csharp
page.Console += (_, message) => Console.WriteLine(message.Text);
page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
```

| Previously | Now |
| --- | --- |
| `Closed` | `Close` |
| `DialogOpened` | `Dialog` |
| `ConsoleMessageReceived` | `Console` |
| `Crashed` | `Crash` |
| `WorkerCreated` | `Worker` |

`RouteHandlerFailed` keeps a one-argument handler. A `WebSocket` raises `Close`, `FrameSent`, `FrameReceived` and
`SocketError` with the sender, as Playwright does, so `socket.Closed` is now `socket.Close`. The request, response, page, download,
service worker, close, console, dialog, page close, page load, web error and frame events of `BrowserContext`, and
`Browser.Disconnected`, take the sender as in
Playwright: `context.Request += (_, request) => …`. The context's `ServiceWorkerCreated` is now `ServiceWorker`. A `Worker` raises `Close` and `Console`, which take the worker as sender, instead of `Closed` and
`ConsoleMessageReceived`.

Storage state follows Playwright too: `StorageStateAsync` returns the JSON text, `StorageStateOptions` is now
`BrowserContextStorageStateOptions` with `IndexedDB`, and `StorageState.Parse` reads the text back:

```csharp
var json = await context.StorageStateAsync(new() { Path = "state.json" });
var state = StorageState.Parse(json);
await otherContext.SetStorageStateAsync("state.json");
```

Other changes:

- `WaitForUrlAsync` and `SetExtraHttpHeadersAsync` are deliberate differences: Playwright's `WaitForURLAsync` and
  `SetExtraHTTPHeadersAsync` are not provided, so rename those calls.
- `Playwright.Selectors.RegisterAsync(name, new() { Script = "…" })` registers a custom selector engine, used as
  `name=body` in locators (chained with `>>` like the built-in engines). The script must evaluate to an object with a
  `queryAll(root, selector)` or `query(root, selector)` function. Registered names cannot be built-in names, and a
  locator takes the engine it was made with. The script runs in the page, so a page's Content Security Policy can block it.
- `Frame.GotoAsync`, `Frame.SetContentAsync`, `Frame.WaitForNavigationAsync`, `Frame.RunAndWaitForNavigationAsync` and
  `Frame.FrameElementAsync` (the iframe element in the parent frame).
- `Page` waits and shortcuts that were on the class only are also declared on `IPage`.
- `Locator.DropAsync(DropPayload, LocatorDropOptions)` simulates dropping files, file paths or clipboard data.
- `Assertions.SetDefaultExpectTimeout`, `LocatorAssertions.ToContainClassAsync` (the element has these classes among others),
  `WebStorage.ItemsAsync` (of the new `WebStorageItem`), `FrameLocator.FrameLocator(selector)` (an extension, since C#
  does not allow a member named like its own type), `Frame.WaitForUrlAsync`, `BrowserContext.IsClosed`,
  `BrowserContext.SetDefaultNavigationTimeout` (a page's own `SetDefaultNavigationTimeout` takes precedence),
  `BrowserContext.DialogClosed`, and `BrowserContext.WaitForConsoleMessageAsync` with its `RunAndWait` form.
- `Locator.AriaSnapshotJSONAsync` and `Page.AriaSnapshotJSONAsync` return the aria tree as a JSON list.
- `Page.Screencast` (`IScreencast`): `StartAsync` with `OnFrame`, overlays, chapters and action annotations.
- `Page.Webmcp` and `Frame.Webmcp` (`IWebMCP`): `ToolsAsync` and `CallToolAsync`.
- `BrowserContext.BackgroundPages` (always empty) and `ContextTracing.GroupAsync` / `GroupEndAsync`.
- `First` and `Last` are properties, not methods: `locator.First.ClickAsync()`.
- `PageError` is a string (see [Migrating](#migrating-from-playwright-for-net)); `WebwrightTimeoutException` derives
  from `TimeoutException`.
- New on `Page`: element queries (`QuerySelectorAsync`, `QuerySelectorAllAsync`, `EvalOnSelectorAsync`,
  `EvalOnSelectorAllAsync`), `Frame(name)`, `ViewportSize`, `OpenerAsync`, `AriaSnapshotAsync` (of the `html` element),
  `RequestGCAsync`, `HideHighlightAsync`, `SetDefaultNavigationTimeout` (applies to `GotoAsync`), histories
  (`ConsoleMessagesAsync`, `PageErrorsAsync`, `RequestsAsync` and their `Clear` methods), `WaitForConsoleMessageAsync`,
  `RunAndWaitForConsoleMessageAsync`, `WaitForRequestFinishedAsync` and `RunAndWaitForRequestFinishedAsync`, and the
  `Load`, `DOMContentLoaded` and `DialogClosed` events. The console and error histories keep the last 200 entries; the
  request history keeps every request of the page.
- New on `Locator`: `Describe` and `Description`, `Within`, `Visible`, `ElementHandlesAsync`, `EvaluateAllAsync`,
  `WaitForFunctionAsync`, and `HideHighlightAsync` (of the page).
- New on `ElementHandle`: the actions `DblClickAsync`, `FocusAsync`, `TapAsync`, `SetCheckedAsync`, `TypeAsync`,
  `SelectOptionAsync`, `SelectTextAsync`, `DispatchEventAsync`, the `Is*` queries, `OwnerFrameAsync`, and the queries
  `QuerySelectorAsync`, `QuerySelectorAllAsync`, `EvalOnSelectorAsync` and `EvalOnSelectorAllAsync`. The queries take
  CSS only, not the locator syntax.
- New on `Frame`: the selector shortcuts of `Page` (clicks, fills, checks, `Get*`, `Is*`, `SetInputFilesAsync`,
  `DragAndDropAsync`, `WaitForSelectorAsync`) and the element queries.
- New on `Video`: `PathAsync`, which waits for the page to close.
- New on `BrowserContext.Tracing`: `StartChunkAsync`, `StopChunkAsync`, `StartHarAsync` and `StopHarAsync`. A chunk is a
  whole recording here, so `StartChunkAsync` throws while one is running.
- New on `WebSocket`: `WaitForFrameSentAsync`, `WaitForFrameReceivedAsync` and their `RunAndWait` forms. A wait also
  returns a frame that arrived before it started, as `WaitForFrameAsync` already did.
- New on `Request` and `Response`: `HeaderValueAsync`, `HeadersArrayAsync` (of the new `Header` record), `ExistingResponse` (a property, as in Playwright),
  `PostDataJSON` and `PostDataBuffer`. `Response` also has `HeaderValuesAsync`, `HttpVersionAsync`, `ServerAddrAsync`
  and `SecurityDetailsAsync`.
- New on `Dialog`: `Page`, the page the dialog opened in.
- New on `Locator`: `NormalizeAsync` and `HighlightAsync`, which outlines the element until the returned object is disposed.
- New events on `BrowserContext`: `Dialog`, `PageClose`, `PageLoad`, `WebError`, `FrameAttached`, `FrameDetached` and
  `FrameNavigated`. `WebError` is a new class with the `Page` and the `Error`, which is the string form of the page
  error. `Dialog` takes dialogs in place of the page, so a dialog with no handler anywhere is still dismissed.
- `WaitForTimeoutAsync`, `PauseAsync` (waits for Enter in the console, and returns at once when the
  input is redirected), `BringToFrontAsync`, `WaitForNavigationAsync` and `RunAndWaitForNavigationAsync` (main frame
  only; they do not return the response), and selector shortcuts for `DblClickAsync`, `TapAsync`, `FocusAsync`,
  `SetCheckedAsync`, `GetAttributeAsync`, `InnerHTMLAsync`, `InputValueAsync`, `IsCheckedAsync`, `IsEnabledAsync`,
  `IsDisabledAsync`, `IsEditableAsync` and `IsHiddenAsync`. `Frame` has `WaitForTimeoutAsync`.
- New on `Mouse`: `DblClickAsync(x, y, options)`. `Keyboard.PressAsync(key, delayMs)` waits between the key down and up.
- `FilterOptions.Visible` narrows to visible or hidden elements, and `BrowserTypeLaunchOptions.SlowMo` delays each
  locator action.
- `Playwright.Selectors.SetTestIdAttribute` changes the attribute that `GetByTestId` reads. Locators made before the
  call keep the old attribute.
- `WaitForFunctionAsync` calls the expression when it is a function and awaits promises, like `EvaluateAsync`.
- Timeouts now also end a call that the page does not answer.
- Closing the page that `Browser.NewPageAsync` returned closes its context too, unless the context has other
  pages by then.
- `CookieMatcher`, which `Page.CookiesAsync(urls)` uses, follows RFC 6265: a cookie without a leading dot in its
  domain is for that host only, a path matches whole segments, expired cookies are left out, and secure cookies
  match loopback addresses over HTTP.
- `Worker.WaitForFunctionAsync` treats its expression like the page's does, and a worker's events are delivered
  in order.
- `Touchscreen.TapAsync` and `ScrollAsync` send raw touch events. A scroll moves slightly less than the distance
  asked for, by the few pixels the browser uses to recognize the gesture.
- Assertions and the `Page` shortcuts such as `ClickAsync(selector)` gained an optional `CancellationToken`;
  code compiled against an older build must be recompiled.
- `GotoAsync` and `ReloadAsync` return the document's `Response?` (null when nothing was requested).
- `GoBackAsync` and `GoForwardAsync` return `HistoryNavigation(Navigated, Response)`, not `bool`.
- `EvaluateAsync` and `EvaluateHandleAsync` call the expression when it evaluates to a function.
- `Locator.EvaluateAsync<T>` is now `(function, CancellationToken)` or
  `(function, arg, timeout, CancellationToken)`. **A call that passed a timeout as the second
  argument still compiles, but the number is now passed to the function as `arg`.**
- `GetByRole` skips elements hidden from assistive technology unless `IncludeHidden` is set, and
  roles and accessible names are computed more closely to the specifications, so some locators match
  differently.
- CSS and text locators reach into open shadow roots. XPath does not.
- Contexts default to a light color scheme, whatever the machine uses. Set `ColorScheme` to
  `ColorScheme.NoOverride` to follow the system.
- Contexts accept downloads by default (`AcceptDownloads`), into a temporary directory that is
  deleted when the context closes.

## Sensitive output

Treat these files like credentials, and check them before sharing or attaching them to CI results:

- **Traces** (`BrowserContext.Tracing`, and the MSTest helpers on failure) hold page content,
  screenshots, DOM snapshots, URLs, console messages and request and response headers, including
  cookies and `Authorization`. Values filled into password fields and request and response bodies are
  left out; a secret that a page shows, logs or puts in a URL is not.
- **HAR files** hold headers, cookies, request bodies (login forms included) and, unless
  `OmitContent` is set, response bodies.
- **Storage state files** hold cookies and local storage, which usually means a signed-in session.
- **Recorded code** contains what was typed, except into password, one-time code and card fields.
- **Videos, screenshots, heap snapshots and Chrome traces** contain whatever the page held.

## Persistent and connected browsers

These can hold your own data. `ClearCookiesAsync`, `SiteStorage.ClearAsync` and the other storage
methods act on it for real. While connected, dialogs in the open tabs are dismissed unless you
handle `Dialog`. `ConnectOverCDPOptions.AcceptDownloads` is off by default: turning it on
sends your own downloads in that browser to a temporary directory **that is deleted when you
disconnect**. A persistent context accepts downloads by default, with the same deletion on close.

## Environment variables

| Variable | Effect |
| --- | --- |
| `WEBWRIGHT_CHROME` | Chrome or Chromium executable to use |
| `WEBWRIGHT_EDGE` | Edge executable for the `msedge` channels |
| `WEBWRIGHT_CACHE` | Where `ChromeInstaller` keeps downloads |
| `WEBWRIGHT_PASSWORD` | Read by code that the recorder writes for password fields |
| `WEBWRIGHT_DOWNLOAD_CHROME` | Tests only: `1` lets the test run download Chrome if none is installed |
| `WEBWRIGHT_ALLOW_MODEL_DOWNLOAD` | Tests only: `1` enables the model download test |

## Chrome's built-in AI model

`TNagy.Webwright.Ai.ChromeBuiltInModel` calls Chrome's Prompt API (the global `LanguageModel`)
directly from C#. The model is Chrome's on-device model; this library does not ship it.

Two rules keep this safe:

- `CreateSessionAsync` refuses to start when the model still has to be downloaded
  (several gigabytes), unless you pass `AllowDownload = true`.
- `DownloadAsync` reports progress as a fraction from 0 to 1.

The package `TNagy.Blazor.BrowserAI` was considered and not referenced: it is a Blazor
component library, and its model code is JavaScript calling the same browser API. Calling
the API from C# avoids pulling in an ASP.NET dependency.

## Locator handlers and WebSocket mocks

`Page.AddLocatorHandlerAsync(locator, handler)` runs `handler` when an action cannot proceed and the locator is
visible, for example a cookie banner over the button being clicked. The action then retries. Handlers run only
during actions, not during assertions or waits. `Times` removes a handler after that many runs.

`Page.RouteWebSocketAsync(urlGlob, handler)` answers WebSockets that the page opens, without a server. The
handler gets a `WebSocketRoute`: `OnMessage`, `Send`, `SendBinary`, `Close` and `OnClose`. Routes apply to
documents that load after they are set, and to the current main document.

`BrowserContext.RouteWebSocketAsync(urlGlob, handler)` does the same for every page of the context, including
pages opened later. Messages the page sends before `OnMessage` is set are kept and delivered when it is set.

## Known gaps

- WebSocket routes cannot forward to a real server (Playwright's `ConnectToServer`). A mocked socket never connects.
- `SlowMo` and `ClickOptions.Delay` are the only delays on actions. `SlowMo` does not apply to direct `Keyboard` and
  `Mouse` calls, and `Keyboard.PressAsync` and `TypeAsync` take a `delayMs` parameter instead of options.
- Not implemented from Playwright's surface: the `JsonElement` overloads of the evaluate methods.
- Also missing, found by comparing the public API with Microsoft.Playwright 1.66.1: `BrowserContext.SetHTTPCredentialsAsync`
  (use the `HttpCredentials` or `HttpCredentialsList` context option), `Browser.BrowserType`,
  `Browser.Context`, `Browser.BindAsync` and `UnbindAsync`, `Cookie.PartitionKey`,
  `VirtualCredential.Id` and `PublicKey`, `CancelPickLocatorAsync`, and the `Debugger` API.
  Code that uses any of these will not compile. The compiler finds them; use the replacement in the table above where
  there is one, and otherwise keep that part of the code on Playwright.
- `StrictSelectors` defaults to true here, where Playwright defaults to false. Locators are always strict; the page methods that take a
  selector (`Page.ClickAsync` and the like) are strict by default too, so existing code keeps its behaviour. Set it to false for the first match.
- `ClientCertificates` is not supported and throws `NotSupportedException` when a context or browser is created with it.
  Chrome's DevTools protocol has no way to hand a client certificate to a page, and this library drives Chrome only over
  that protocol. Code that needs mutual TLS must stay on Playwright for that part.
- `ScrollMode.None` skips scrolling the element into view. Iframe ancestors are not scrolled either, so a point outside the viewport is not hit.
- `HandleSIGINT`, `HandleSIGTERM` and `HandleSIGHUP` default to true, as in Playwright: a signal closes the browser, then the process ends with the signal's default action.
- `ArtifactsDir` is the default for downloads and for relative trace paths; `DownloadsPath` and `TracesDir` override it. Video directories come from `RecordVideoDir`, not `ArtifactsDir`.
- `GetByRef` resolves refs in the main document, against the latest `AriaSnapshotMode.Ai` snapshot. Refs of iframe content are not produced.
- `RouteFromHARAsync` replays a HAR file with a glob `UrlFilter` only (no regular expressions). `RouteFromHarOptions.Update`
  throws `NotSupportedException`.
- `RecordHarOptions.Mode` is accepted for compatibility and is not applied: recordings are always full.
- Request header sizes in `Request.SizesAsync` are estimates from the header text, not bytes read from the socket.
- Screencasts write `.webm` (VP9) or `.mp4` (H.264) through `ffmpeg`, found on the PATH or at `WEBWRIGHT_FFMPEG`. Without
  ffmpeg, or for another extension, `ScreencastStartOptions.Path` throws `NotSupportedException` before capture starts.
  `Page.Video` still writes AVI without ffmpeg.
- Aria snapshots as JSON (`AriaSnapshotJSONAsync`) cannot use `Boxes`; it throws
  `NotSupportedException`.
- WebMCP needs the browser's `navigator.modelContext`. Chrome 159, the one tested, does not provide it, so
  `Webmcp.ToolsAsync` throws there. Tools the page registers before the library first sees the page are not listed.
  Only the `registerTool`, `unregisterTool`, `provideContext` and `clearContext` calls are tracked, so the names
  are those of the proposal; check them against the browser you target.
- `BackgroundPages` is always empty, and the `BackgroundPage` event is never raised: Chromium removed background
  pages with Manifest V2.
- Trace groups (`ContextTracing.GroupAsync`) are shown as one entry named after the group, with the operations that
  follow it recorded in the trace. The HTML viewer does not nest them.
- `Locator.DropAsync` dispatches its events on the element itself, not on whatever is under the drop point.
- Differences in shape: `BrowserContext.Tracing.StartAsync` returns `Task`, not a disposable. `Locator.NormalizeAsync`
  returns the same locator, since locators are not rewritten to CSS. `Response.HeaderValuesAsync` holds at most one
  value, because a header sent more than once keeps its last value. `SecurityDetailsAsync` gives the issuer, protocol,
  subject and validity only.
- Element queries inside an `ElementHandle` take CSS; the page's `QuerySelectorAsync` takes the locator syntax.
- Aria snapshots list elements with their role, name and states only. Text that is not a name is not included,
  and templates match structure, not exact text.
- Firefox and WebKit are not supported. Device presets emulate screen, touch and user agent in
  Chromium only.
- xUnit and NUnit helpers are not provided.
- Casting (the Cast protocol domain) is not implemented.
- Shared workers are not exposed.
- In cross-site iframes, `Page.Css` and `Page.DomBreakpoints` do not work. Trace DOM snapshots and
  the accessibility audit cover the main document only.
- `Clock` does not affect workers or CSS animations.
- Videos are Motion JPEG AVI files, and traces use TNagy.Webwright's own HTML format, not Playwright's
  `trace.zip`.
- Page-level routes do not apply to popups or service workers; use context routes for those. Context
  WebSocket routes reach popups, but not service workers.
  Requests a service worker answers from its own cache are not intercepted.
- `StorageStateAsync` leaves out `sessionStorage`.
- WebUSB and Web MIDI have no CDP domain, so they cannot be emulated.
- `BluetoothEmulation` is missing from some Chrome builds. Those tests are marked inconclusive.
- Heap snapshot summaries and comparisons parse whole files in memory.

### Not verified

The library has been developed on macOS and Linux and tested with an installed Google Chrome. These have not
been tried:

- A real Microsoft Edge. The test that launches it is inconclusive when Edge is absent.
- A real Chrome for Testing download. `ChromeInstaller` is tested against a local server with fake
  archives.
- Windows.
- The values of the device presets, which were written from memory and not checked against the
  devices.

## Running the tests

```bash
dotnet test tests/TNagy.Webwright.Tests/TNagy.Webwright.Tests.csproj
```

The tests use MSTest and run one at a time. Browser-dependent tests need Chrome and mark
themselves inconclusive when it is missing. A full run takes several minutes. Per-test time limits are set in `test.runsettings` (two minutes per test).

GitHub Actions ([ci.yml](https://github.com/nagytam/TNagy.Webwright/blob/main/.github/workflows/ci.yml)) builds and tests
pull requests on Linux, macOS and Windows.

The built-in AI model tests are currently `[Ignore]`d because they are very slow. The
download-progress test among them downloads several gigabytes and also needs
`WEBWRIGHT_ALLOW_MODEL_DOWNLOAD=1`.

## Project layout

- `samples/TNagy.Webwright.Samples`: runnable examples
- `src/TNagy.Webwright`: the library
- `src/TNagy.Webwright/Internal`: CDP transport, process control, in-page JavaScript engine
- `src/TNagy.Webwright.MSTest`: MSTest base classes
- `tests/TNagy.Webwright.Tests`: unit and integration tests, with local test servers

## License

MIT. See [LICENSE](https://github.com/nagytam/TNagy.Webwright/blob/main/LICENSE).
