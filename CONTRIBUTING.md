# Contributing to TNagy.Webwright

Thanks for helping. This page covers how to build and test the library, what a good change looks like, and how
changes reach NuGet. For the user documentation, start with the [README](README.md) and the files in [`docs/`](docs/).

## Before you start

- For a bug, check the [known gaps](docs/known-gaps.md) first; some differences from Playwright are deliberate.
- For a larger change or a new API, open an issue first so the design can be agreed before the code is written.
- Report security problems privately, as described in [SECURITY.md](SECURITY.md).

## Set up

You need:

- The .NET SDK 11 (`11.0.x`). CI uses the same version.
- Google Chrome, Chromium or Microsoft Edge. Without one, browser tests report *inconclusive* instead of failing.

Clone the repository and build the solution:

```bash
git clone https://github.com/nagytam/TNagy.Webwright.git
cd TNagy.Webwright
dotnet build TNagy.Webwright.slnx
```

### Chrome for the tests

The tests find a browser the same way the library does (see [Browsers](docs/browsers.md)). If you have none, let the
test run download Chrome for Testing once into the cache:

```bash
WEBWRIGHT_DOWNLOAD_CHROME=1 dotnet test tests/TNagy.Webwright.Tests/TNagy.Webwright.Tests.csproj
```

Set `WEBWRIGHT_CACHE` to keep that download somewhere other than the default cache directory. All variables are listed
in [Configuration](docs/configuration.md).

## Run the tests

```bash
dotnet test tests/TNagy.Webwright.Tests/TNagy.Webwright.Tests.csproj
```

A full run takes several minutes. To run part of the suite, filter by class or test name:

```bash
dotnet test tests/TNagy.Webwright.Tests/TNagy.Webwright.Tests.csproj --filter "FullyQualifiedName~PageErrorAssertionTests"
dotnet test tests/TNagy.Webwright.Tests/TNagy.Webwright.Tests.csproj --filter "FullyQualifiedName~TNagy.Webwright.Tests.Unit"
```

The tests run one at a time. Each test has a two-minute limit, set in
[`test.runsettings`](tests/TNagy.Webwright.Tests/test.runsettings).

Some tests are skipped or need an explicit opt-in:

- The built-in AI model tests are `[Ignore]`d because they are very slow. The download-progress test also downloads
  several gigabytes and needs `WEBWRIGHT_ALLOW_MODEL_DOWNLOAD=1`.
- Tests for features a browser lacks (for example `BluetoothEmulation` in some Chrome builds) report inconclusive.

The samples are runnable too, and the test suite runs each of them:

```bash
dotnet run --project samples/TNagy.Webwright.Samples
dotnet run --project samples/TNagy.Webwright.Samples -- forms --headed
```

## Project layout

- `src/TNagy.Webwright`: the library. Public API in `*.cs` files grouped by class (`Page.Actions.cs` holds part of
  `Page`); implementation details in `Internal/`, which holds the CDP transport, process control and the in-page
  JavaScript engine.
- `src/TNagy.Webwright.MSTest`: MSTest base classes (`PageTest`, `ContextTest`, `BrowserTest`).
- `tests/TNagy.Webwright.Tests`: `Unit/` for pure logic, `Integration/` for tests against Chrome, and `Infrastructure/`
  with the local test servers and the shared browser.
- `samples/TNagy.Webwright.Samples`: runnable examples that serve their own pages.
- `docs/`: the guides, linked from the README.

## What a change needs

- **Tests.** Add or update a test for each behaviour you change. Browser behaviour is tested against a real browser in
  `Integration/`; logic that needs no browser goes in `Unit/`. Name a test file after the feature it covers.
- **Compatibility with Playwright.** Methods and events keep Playwright for .NET's names and shapes where the library
  has them. If a difference is deliberate, explain it in the XML documentation and in `docs/known-gaps.md` or
  `docs/upgrading.md`.
- **Public API.** Document new public members with XML comments. Keep the interfaces (`IPage`, `ILocator`, ...) in step
  with the classes when Playwright declares the member on the interface too.
- **Documentation.** Update the guide that covers the area (see the table in the [README](README.md#documentation)).
  Changes users will notice belong in `docs/upgrading.md`.
- **Style.** Nullable reference types and implicit usings are on. Follow the formatting of the surrounding code.
  Async methods end in `Async` and take a `CancellationToken` when they can wait.

Before you open a pull request, make sure the solution builds and the tests you touched pass on your machine.

## Pull requests

1. Branch from `main`.
2. Keep the change focused; split unrelated fixes into separate pull requests.
3. Fill in the pull request template.
4. CI runs the build and tests on Linux, macOS and Windows. A failing job is a signal, not noise: look at the trx
   results that CI uploads on failure before you rerun it.

CI reuses a downloaded Chrome through an actions cache (see [Caching downloads in CI](docs/browsers.md#caching-downloads-in-ci)),
so a rerun does not download Chrome again.

## Releases

Every push to `main` publishes the package with the version `0.0.0.<run number>` through the
[publish workflow](.github/workflows/publish.yml), after the tests pass. Releases are not tagged yet.

## Code of conduct

Be respectful and specific in issues and reviews. Assume good intent, and keep the discussion about the code.
