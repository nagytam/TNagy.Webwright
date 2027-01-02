# Changes from the previous version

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
- `PageError` is a string (see [Migrating](migrating-from-playwright.md)); `WebwrightTimeoutException` derives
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


## New audit checks

These additions do not change existing behaviour. Each one is opt-in, or reports only through a new member:

- `WebVitalsReport` has `LongTasks`, `LongTaskCount` and `TotalBlockingTime`. `PerformanceBudget` has matching limits.
- `Page.Privacy` (`PrivacyAudit`) checks consent flows for cookies and third-party requests.
- `Page.Security.CheckHeadersAsync` and `SecurityHeaderAudit` check response headers.
- `AccessibilityAuditOptions.Keyboard` adds the keyboard checks. It is off by default because it moves focus.
- `AccessibilityRule` has five new members at the end: `PositiveTabIndex`, `InteractiveNotFocusable`,
  `NotKeyboardReachable`, `KeyboardTrap` and `NoFocusIndicator`. A `switch` over the enum needs a case for each.
