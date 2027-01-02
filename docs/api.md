# Using the API

The main entry points, page objects, locator handlers, WebSocket mocks and Chrome's built-in AI model.

## Page objects and helpers

`Page`, `Frame`, `FrameLocator` and `Locator` implement `ILocatorScope`, the locator factories they share. Take it in
a helper that should not care where its markup is. Through the interface every scope has `Locator(selector)`; on a
`Locator` itself that method is called `Locate`.

```csharp
static Task SignInAsync(ILocatorScope form, string email) => form.GetByLabel("Email").FillAsync(email);
```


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


## Locator handlers and WebSocket mocks

`Page.AddLocatorHandlerAsync(locator, handler)` runs `handler` when an action cannot proceed and the locator is
visible, for example a cookie banner over the button being clicked. The action then retries. Handlers run only
during actions, not during assertions or waits. `Times` removes a handler after that many runs.

`Page.RouteWebSocketAsync(urlGlob, handler)` answers WebSockets that the page opens, without a server. The
handler gets a `WebSocketRoute`: `OnMessage`, `Send`, `SendBinary`, `Close` and `OnClose`. Routes apply to
documents that load after they are set, and to the current main document.

`BrowserContext.RouteWebSocketAsync(urlGlob, handler)` does the same for every page of the context, including
pages opened later. Messages the page sends before `OnMessage` is set are kept and delivered when it is set.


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

