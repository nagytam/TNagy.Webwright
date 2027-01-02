# Configuration

Environment variables read by the library and the tests.

## Environment variables

| Variable | Effect |
| --- | --- |
| `WEBWRIGHT_CHROME` | Chrome or Chromium executable to use |
| `WEBWRIGHT_EDGE` | Edge executable for the `msedge` channels |
| `WEBWRIGHT_CACHE` | Where `ChromeInstaller` keeps downloads |
| `WEBWRIGHT_PASSWORD` | Read by code that the recorder writes for password fields |
| `WEBWRIGHT_DOWNLOAD_CHROME` | Tests only: `1` lets the test run download Chrome if none is installed |
| `WEBWRIGHT_ALLOW_MODEL_DOWNLOAD` | Tests only: `1` enables the model download test |
| `WEBWRIGHT_FFMPEG` | `ffmpeg` executable used to write `.webm` and `.mp4` screencasts |
