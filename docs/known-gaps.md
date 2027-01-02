# Known gaps

Playwright features that are missing, differ here, or have not been tried on every platform.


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
- Windows outside CI. The CI matrix runs the test suite on `windows-latest`, but no local Windows run is recorded here.
- The values of the device presets, which were written from memory and not checked against the
  devices.


### Audit limits

- Total blocking time ends at the last long task seen, not at time to interactive, so it can be lower or higher than
  Lighthouse's value for the same page.
- The privacy audit reads cookies from the context's jar only when it is asked to, so a cookie set and removed between
  two checks is not seen. It does not read local or session storage, and it sees requests from the page's own session
  only, not from cross-origin iframes in another process.
- The privacy audit treats a host as first-party when it equals the site's host or is a subdomain of it. It does not
  know public suffixes, so `www.example.com` and `example.com` are different sites unless `SiteHost` says otherwise.
- The keyboard audit detects a focus indicator by comparing computed styles before and after focus. A focus ring
  that is drawn some other way, or a style that changes while the element is unfocused, can be misjudged. Tab order
  does not cross into iframes. Elements that react to a click without an interactive role are not detected.
- Security headers are checked on the response you pass in. Headers that a page sets with `<meta>` tags, or that a
  later response sets, are not checked.
