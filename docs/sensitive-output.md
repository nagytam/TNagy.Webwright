# Sensitive output

## Sensitive output

Treat these files like credentials, and check them before sharing or attaching them to CI results:

- **Traces** (`BrowserContext.Tracing`, and the MSTest helpers on failure) hold page content,
  screenshots, DOM snapshots, URLs, console messages and request and response headers, including
  cookies and `Authorization`. Values filled into password fields and request and response bodies are
  left out; a secret that a page shows, logs or puts in a URL is not.
- **HAR files** hold headers, cookies, request bodies (login forms included) and, unless
  `OmitContent` is set, response bodies.
- **Storage state files** hold cookies and local storage, which usually means a signed-in session.
- **Recorded code** contains what was typed, except into password, one-time code and card fields.
- **Videos, screenshots, heap snapshots and Chrome traces** contain whatever the page held.

