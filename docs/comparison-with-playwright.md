# Comparison with Playwright for .NET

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

