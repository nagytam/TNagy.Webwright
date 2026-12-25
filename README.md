# TNagy.Webwright

A browser automation library for .NET in the style of Playwright, written entirely in C#.
It drives Chrome and Microsoft Edge directly over the Chrome DevTools Protocol (CDP). There is no
Node.js dependency and no bundled browser: it uses a browser installed on your machine, or one you
ask it to download.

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
| Assertions | `Assertions.Expect(locator or page)` with `Not`, auto-retry until timeout; `ToHaveRoleAsync`, `ToHaveAccessibleNameAsync`, `ToHaveAccessibleDescriptionAsync`, `ToHaveAccessibleErrorMessageAsync`, `ToMatchAriaSnapshotAsync`; `SoftAssertions` |
| Locator handlers | `Page.AddLocatorHandlerAsync` runs a handler when an overlay blocks an action, `RemoveLocatorHandlerAsync` |
| Capture | `Page.ScreenshotAsync` (full page, clip, mask, JPEG), `Locator.ScreenshotAsync`, `Page.PdfAsync`, video via `RecordVideoDir` |
| Network | `RouteAsync` on a page or context (fulfill, continue, abort, fallback, fetch), request/response events and waits, WebSocket frames, `Page.RouteWebSocketAsync` (mocked sockets), `StartHar`, `RouteFromHarAsync`, `SetOfflineAsync`, `EmulateNetworkConditionsAsync` with `NetworkPresets` |
| API testing | `Playwright.ApiRequest.NewContextAsync`, `BrowserContext.ApiRequest` (shares cookies) |
| Cookies and storage | `AddCookiesAsync`, `CookiesAsync`, `ClearCookiesAsync`, `StorageStateAsync`, `Page.LocalStorage`, `SessionStorage`, `IndexedDb`, `CacheStorage`, `SiteStorage` |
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

The API follows Playwright for .NET where it can. Code written against Playwright compiles here
in most places, and these are the points where it does not, or where this library goes further.

### Interfaces

`IPlaywright`, `IBrowserType`, `IBrowser`, `IBrowserContext`, `IPage`, `IFrame`, `ILocator`, `IMouse` and
`IKeyboard` are public. The concrete classes implement them, so code typed to the interface works with
either. `IPage` and `IBrowserContext` also declare `RouteWebSocketAsync`, and `IBrowserContext` declares
`RouteAsync`. `ILocator` declares `Locator(string)`, the Playwright name for `Locate`.

### Matching names and shapes

| Playwright | Here | Notes |
| --- | --- | --- |
| `GetByRole(AriaRole.Tab)` | `GetByRole(AriaRole role, GetByRoleOptions?)` | The string overload stays. `AriaRole` members are the lowercase role names. |
| `GetByLabel("x", new GetByLabelOptions { Exact = true })` | `GetByLabel(string, GetByLabelOptions)` | The `bool exact` overload stays. |
| `Expect(x).ToBeVisibleAsync(new() { Timeout = 5_000 })` | An `AssertionOptions` overload on every assertion that takes a timeout | The `double? timeout` overloads stay. A bare `null` second argument is ambiguous, so cast it: `(AssertionOptions?)null`. |
| `locator.First`, `locator.Last` | Properties | Breaking change from the methods `First()` and `Last()`. |
| `locator.SelectOptionAsync(new SelectOptionValue { Label = "Apple" })` | `SelectOptionValue { Value, Label, Index }` overloads | A string still selects by value or label. |
| `locator.EvaluateAsync("el => ...")` | Non-generic overload returning `JsonElement?` | Also on `Page`, `Frame` and `ILocator`. |
| `Page.RouteWebSocketAsync`, `BrowserContext.RouteWebSocketAsync` | Both exist | Context routes cover every page, including pages opened later. |

### Events

Page events use Playwright's names, and their handlers take the sender and the argument:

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

`Worker`, `WebSocket` and `BrowserContext` events keep their earlier names and one-argument handlers.

### Differences from Playwright

- `GetByRole`, `GetByLabel` and the other locator factories on the concrete `Page`, `Frame` and `Locator`
  classes return `Locator`. Playwright returns `ILocator`. Type the variable as `ILocator` to get the
  interface. The concrete return type stays because callers use members only `Locator` has.
- `PageError` passes this library's `PageError` object. Playwright passes a string.
- `IPage` exposes the `Console` and `PageError` events. The other page events are on the concrete `Page`.
- `ILocator` has the non-generic `EvaluateAsync` but no generic `EvaluateAsync<T>`. Use the concrete
  `Locator` for the generic form.
- A page that opens while a context WebSocket route is being added can run that route's handler twice.

## Changes from the previous version

- `First` and `Last` are properties, not methods: `locator.First.ClickAsync()`.
- Page events were renamed to Playwright's names, and take `(sender, argument)` handlers. See
  [Playwright compatibility](#playwright-compatibility).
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
- `ClickOptions.Delay` is the only action delay. Keyboard presses have no delay option.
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
