# Migrating from Playwright for .NET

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


## Migrating from Playwright for .NET

### Before you start

These have no equivalent here. If you depend on one, stay on Playwright for that code:

- Firefox and WebKit.
- Connecting to a Playwright server (`ConnectAsync`). `ConnectOverCDPAsync` works.
- `trace.zip` and the Playwright trace viewer. Traces are HTML files.
- xUnit and NUnit base classes.
- Forwarding a routed WebSocket to the server (`ConnectToServer`).

See also [Known gaps](known-gaps.md).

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
(see [Browsers](browsers.md)).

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

