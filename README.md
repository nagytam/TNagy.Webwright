# Sharpwright

A browser automation library for .NET in the style of Playwright, written entirely in C#.
It drives Chrome directly over the Chrome DevTools Protocol (CDP). There is no Node.js
dependency and no bundled browser: it uses a Chrome installation on your machine.

## Requirements

- .NET SDK 11 (the library and tests target `net11.0`)
- Google Chrome (or Chromium). Sharpwright looks for it in the usual install locations,
  or you can set `SHARPWRIGHT_CHROME` or pass `ExecutablePath` at launch.

## Quick start

```csharp
using Sharpwright;

await using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(); // headless by default
await using var context = await browser.NewContextAsync();
var page = await context.NewPageAsync();

await page.GotoAsync("https://example.com");
await page.Locator("a").ClickAsync();
await Assertions.Expect(page).ToHaveTitleAsync("Example Domain");
```

Launch options: `Headless` (default `true`), `ExecutablePath`, extra `Args`,
`Timeout`, and `ChromiumSandbox`.

## API surface

| Area | Entry points |
| --- | --- |
| Browser | `Playwright.Chromium.LaunchAsync`, `Browser.NewContextAsync`, `NewPageAsync` |
| Pages | `GotoAsync`, `ReloadAsync`, `GoBackAsync`, `GoForwardAsync`, `SetContentAsync`, `ScreenshotAsync`, `EvaluateAsync<T>`, `WaitForFunctionAsync` |
| Locators | `Locator`, `GetByText`, `GetByRole`, `GetByLabel`, `GetByPlaceholder`, `GetByTestId`, `GetByTitle`; chaining, `First`/`Last`/`Nth`/`Filter` |
| Actions | `ClickAsync`, `FillAsync`, `TypeAsync`, `PressAsync`, `CheckAsync`, `SelectOptionAsync`, `HoverAsync`, `TapAsync` |
| Input | `Page.Keyboard`, `Page.Mouse`, `Page.Touchscreen` (tap, scroll, pinch) |
| Assertions | `Assertions.Expect(locator or page)` with `Not`, auto-retry until timeout |
| Dialogs and console | `DialogOpened`, `ConsoleMessageReceived` events |
| Cookies | `Page.AddCookiesAsync`, `CookiesAsync`, `ClearCookiesAsync`, `BrowserContext.GrantPermissionsAsync` |
| Storage | `Page.LocalStorage`, `Page.SessionStorage`, `Page.IndexedDb` |
| Service workers | `Page.ServiceWorkers` (list registrations, unregister, start, stop) |
| Network | `Page.EmulateNetworkConditionsAsync` (offline, latency, throughput), `NetworkPresets` |
| Performance | `Page.SetCpuThrottlingRateAsync`, `GetPerformanceMetricsAsync`, `Page.Tracing` |
| Accessibility | `Page.Accessibility.SnapshotAsync`, `Locator.AccessibleRoleAsync`, `AccessibleNameAsync` |
| Coverage | `Page.Coverage` (JavaScript and CSS usage) |
| Security | `Page.AddVirtualAuthenticatorAsync` (WebAuthn) |
| Memory | `Page.HeapProfiler` (GC, heap snapshots, sampling), `HeapProfiler.SummarizeSnapshot` |
| Devices | `Page.Devices` (geolocation, device orientation, sensors, Bluetooth adapter) |
| Chrome built-in AI | `ChromeBuiltInModel` (availability, prompts, sessions, download progress) |

## Chrome's built-in AI model

`Sharpwright.Ai.ChromeBuiltInModel` calls Chrome's Prompt API (the global `LanguageModel`)
directly from C#. The model is Chrome's on-device model; this library does not ship it.

Two rules keep this safe:

- `CreateSessionAsync` refuses to start when the model still has to be downloaded
  (several gigabytes), unless you pass `AllowDownload = true`.
- `DownloadAsync` reports progress as a fraction from 0 to 1.

The package `TNagy.Blazor.BrowserAI` was considered and not referenced: it is a Blazor
component library, and its model code is JavaScript calling the same browser API. Calling
the API from C# avoids pulling in an ASP.NET dependency.

## Known gaps

Things Playwright offers that Sharpwright does not (yet):

- Network request interception and mocking (`route`)
- Frames
- File uploads (`setInputFiles`) and downloads
- PDF generation
- Storage state save and restore
- Browsers other than Chrome. Firefox and WebKit are not supported.

Things specific to the CDP surface:

- WebUSB and Web MIDI have no CDP domain, so they cannot be emulated.
- `BluetoothEmulation` is missing from some Chrome builds. Those tests are marked inconclusive.
- Heap snapshot summaries parse the whole file in memory.

## Running the tests

```bash
dotnet test tests/Sharpwright.Tests/Sharpwright.Tests.csproj
```

The tests use MSTest and run one at a time. Browser-dependent tests need Chrome and mark
themselves inconclusive when it is missing. A full run takes several minutes.

Tests that depend on Chrome's built-in model skip (inconclusive) unless the model is
`available` on the machine. The download-progress test downloads several gigabytes, so it runs only when
`SHARPWRIGHT_ALLOW_MODEL_DOWNLOAD=1` is set.

## Project layout

- `src/Sharpwright`: the library
- `src/Sharpwright/Internal`: CDP transport, process control, in-page JavaScript engine
- `tests/Sharpwright.Tests`: unit and integration tests, with a local test server

## License

MIT. See [LICENSE](LICENSE).
