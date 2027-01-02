# Browsers

Which browser is used, how Chrome is downloaded and cached, and the other ways to start one.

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


## Persistent and connected browsers

These can hold your own data. `ClearCookiesAsync`, `SiteStorage.ClearAsync` and the other storage
methods act on it for real. While connected, dialogs in the open tabs are dismissed unless you
handle `Dialog`. `ConnectOverCDPOptions.AcceptDownloads` is off by default: turning it on
sends your own downloads in that browser to a temporary directory **that is deleted when you
disconnect**. A persistent context accepts downloads by default, with the same deletion on close.


## Chrome download cache

`ChromeInstaller` keeps what it downloads in one cache directory, `ChromeInstaller.DefaultCacheDirectory`:

| Platform | Default location |
| --- | --- |
| Linux | `$XDG_CACHE_HOME/webwright`, or `~/.cache/webwright` |
| macOS | `~/Library/Caches/TNagy.Webwright` |
| Windows | `%LOCALAPPDATA%\TNagy.Webwright\Cache` |

Set `WEBWRIGHT_CACHE` (or `ChromeInstallerOptions.CacheDirectory`) to choose another place. Inside it, each
download is a folder named after its channel, platform and version, for example `chrome/stable-linux64-<version>`.

- **Downloads are reused, not refreshed.** Every later call, and every other process on the machine, uses the newest
  complete download in the cache. To get a newer Chrome, delete that download's folder or the whole cache.
- **Concurrent callers share one download.** A lock file makes the others wait and then use the result.
- **Installed Chrome wins.** `EnsureInstalledAsync` returns an installed Chrome before it looks at the cache, so
  nothing is downloaded on a machine that already has one (`UseInstalledChrome` is true by default).

### Caching downloads in CI

A fresh CI runner has no cache, so every run would download Chrome again. To avoid that, point `WEBWRIGHT_CACHE` at
a directory your CI system keeps between runs. In GitHub Actions this repository does the following in
[`ci.yml`](https://github.com/nagytam/TNagy.Webwright/blob/main/.github/workflows/ci.yml):

```yaml
- name: Compute the Chrome cache week
  id: chrome-week
  shell: bash
  run: echo "week=$(date -u +%G-W%V)" >> "$GITHUB_OUTPUT"
- name: Restore the Chrome download cache
  uses: actions/cache@v6
  with:
    path: ${{ runner.temp }}/webwright-cache
    key: chrome-${{ runner.os }}-${{ runner.arch }}-${{ steps.chrome-week.outputs.week }}
- name: Run the tests
  env:
    WEBWRIGHT_CACHE: ${{ runner.temp }}/webwright-cache
  run: dotnet test ...
```

The key contains the ISO week, so a cache is reused for a week and then replaced with a newer Chrome. Leave out
`restore-keys`: a fallback to an older week's cache would keep an old Chrome in use.
