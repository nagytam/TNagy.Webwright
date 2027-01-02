# TNagy.Webwright

A browser automation library for .NET in the style of Playwright, written entirely in C#.
It drives Chrome and Microsoft Edge directly over the Chrome DevTools Protocol (CDP). There is no
Node.js dependency and no bundled browser: it uses a browser installed on your machine, or one you
ask it to download.

Coming from Microsoft.Playwright? See [Migrating from Playwright for .NET](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/migrating-from-playwright.md).

## Requirements

- .NET SDK 11 (the library and tests target `net11.0`)
- Google Chrome, Chromium or Microsoft Edge. See [Browsers](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/browsers.md) for how one is found.

## Installation

```bash
dotnet add package TNagy.Webwright
```

The package targets `net11.0`. To use the MSTest base classes (`PageTest`, `ContextTest`, `BrowserTest`), reference
the `TNagy.Webwright.MSTest` project from this repository; it is not published to NuGet yet. See
[MSTest helpers](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/mstest.md).

Packages from `main` are published with the version `0.0.0.<build number>`, so pin a build you have tested.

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

## Documentation

Start with the [Quick start](#quick-start) above, then use the guides in [`docs/`](https://github.com/nagytam/TNagy.Webwright/tree/main/docs):

| Topic | Read |
| --- | --- |
| Which browser is used, Chrome downloads and their cache, persistent and connected browsers | [Browsers](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/browsers.md) |
| Entry points, page objects, routing, locator handlers, WebSocket mocks, built-in AI | [Using the API](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/api.md) |
| Waiting, timeouts, failures inside callbacks, page error assertions | [Waiting, errors and assertions](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/waiting-and-errors.md) |
| Broken resources, budgets, throttling, cookie attributes, CSP, TLS expiry, WCAG 2.2, failure artifacts | [Correctness, performance and compliance checks](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/compliance-checks.md) |
| Base classes for MSTest | [MSTest helpers](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/mstest.md) |
| Environment variables | [Configuration](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/configuration.md) |
| Moving code from Microsoft.Playwright | [Migrating from Playwright for .NET](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/migrating-from-playwright.md) |
| Why use this library, and what the measurements were | [Comparison with Playwright](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/comparison-with-playwright.md) |
| Changes from the previous version | [Upgrading](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/upgrading.md) |
| Files that hold cookies, traces and other data to protect | [Sensitive output](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/sensitive-output.md) |
| What is missing or unverified | [Known gaps](https://github.com/nagytam/TNagy.Webwright/blob/main/docs/known-gaps.md) |

## Contributing

Build, test and pull request guidelines are in [CONTRIBUTING.md](https://github.com/nagytam/TNagy.Webwright/blob/main/CONTRIBUTING.md).
To report a vulnerability, follow [SECURITY.md](https://github.com/nagytam/TNagy.Webwright/blob/main/SECURITY.md) and do not open a public issue.

## License

MIT. See [LICENSE](https://github.com/nagytam/TNagy.Webwright/blob/main/LICENSE).
