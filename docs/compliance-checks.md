# Correctness, performance and compliance checks

These checks look at what a page loads, how its cookies are set, what the browser blocks, and how the page meets
accessibility criteria. Each one returns a report you can read, and most have an assertion that retries until the page
passes or the timeout ends.

## Broken resources

`Page.Resources.BrokenAsync` lists the requests that failed at the network level or got an HTTP error status (400 and up).
`Expect(page).ToHaveNoBrokenResourcesAsync` fails when there is any.

```csharp
await Page.Resources.MarkAsync();          // count only what happens from here on
await Page.GotoAsync(url);
var report = await Page.Resources.BrokenAsync(new Regex("analytics"));   // ignore matching URLs
```

## Resource budgets

`ResourceBudget` sets limits on total bytes, request count, third-party bytes, and bytes per kind of resource (script,
stylesheet, image, font, media, other). Bytes are the encoded response body and headers as the network reports them,
so a cached response counts as 0.

```csharp
var budget = new ResourceBudget
{
    MaxTotalBytes = 1_500_000,
    MaxRequests = 60,
    MaxThirdPartyBytes = 200_000,
    MaxBytesByKind = new Dictionary<ResourceKind, long> { [ResourceKind.Script] = 400_000 },
};
await Assertions.Expect(Page).ToMeetResourceBudgetAsync(budget);
```

Budgets count the requests since `Page.Resources.MarkAsync`, or all the page's retained requests when it was never marked.
The page keeps its last 200 requests.

## Throttling

`Page.ThrottleAsync` applies network conditions and a CPU slowdown until the returned scope is disposed, then restores the
settings the page had before.

```csharp
await using (await Page.ThrottleAsync(NetworkPresets.Slow3G, CpuThrottling.MobileDefault))
{
    await Page.GotoAsync(url);
}
```

`CpuThrottling.MobileDefault` is 4, the slowdown Lighthouse uses by default.

## Cookie attributes

`Page.Security.CookieAttributesAsync` checks the cookies of the browser context for the page's URL:

| Rule | Checked when |
| --- | --- |
| `MissingSecure` | the site is HTTPS and the cookie is not `Secure` |
| `SameSiteNoneWithoutSecure` | `SameSite=None` without `Secure` (browsers reject it) |
| `SessionCookieScriptReadable` | the name looks like a session or auth cookie (`session`, `sid`, `auth`, `token`, `jwt`, and so on) and it is not `HttpOnly` |
| `LifetimeTooLong` | a persistent cookie lives longer than `MaxLifetimeDays` (400 by default, the Chrome cap) |

Name patterns are set with `CookieAuditOptions.SessionNameFragments` and `IgnoreNames`. `IgnoreNames` accepts a trailing
`*` for prefixes. `CookieAttributeAudit.Evaluate` runs the same rules on cookies you already have.

## CSP violations

Start the monitor before the page loads, then check for violations:

```csharp
await Page.Security.StartAsync();
await Page.GotoAsync(url);
await Assertions.Expect(Page).ToHaveNoCspViolationsAsync();
```

`Page.Security.CspViolations` lists them, each with the blocked URL and the violated directive. Chrome reports these
through its issues stream, so they are captured for every policy the page sets, whether it enforces or only reports.

## TLS certificate expiry

`TlsExpiry.CheckAsync` connects to an https URL and reports the certificate's validity. It needs no browser.

```csharp
var report = await TlsExpiry.CheckAsync("https://shop.example/", warnDays: 30);
if (!report.Passed) Console.WriteLine(report);
```

The status is `Valid`, `ExpiringSoon`, `Expired` or `NotYetValid`. The check reads the dates only: it does not validate the
chain or the host name, so an untrusted certificate is still reported.

## WCAG 2.2 checks

Set `Wcag22 = true` in `AccessibilityAuditOptions`:

- **`TargetSize` (2.5.8):** a target under 24 by 24 CSS pixels where another target lies inside its 24 px circle. Inline
  links are exempt, and an isolated small target passes the spacing exception.
- **`FocusNotObscured` (2.4.11):** a focusable element whose four corners and centre are all covered by other content
  after it is scrolled into view. The page's scroll position is restored afterwards.

The checks are off by default, so existing reports do not change.

## Failure artifacts

Set `Assertions.FailureArtifacts` to save files when an assertion fails. Each file is listed in
`AssertionException.Attachments`.

```csharp
Assertions.FailureArtifacts = new FailureArtifactOptions
{
    Directory = "test-results/failures",
    Screenshot = true,   // PNG of the page at the moment of failure
    Trace = true,        // the trace recorded so far, as HTML (needs Context.Tracing.StartAsync)
    Har = true,          // the requests the page has kept, as HAR
};
```

Set it to `null` to turn the capture off again. Saving is best effort: if a file cannot be written, the assertion still
fails with its own message and the reason is listed in `Attachments`. Only page and locator assertions save files.

## Limits

- Budgets and broken-resource checks see the requests the page has kept (its last 200), not the network beyond them.
- CSP violations depend on Chrome's issues stream. A violation Chrome does not report as an issue is not captured.
- The WCAG checks test the DOM, not the rendered result in every state. They do not simulate keyboard focus, so
  `FocusNotObscured` checks what is covering each element after scrolling, not what happens on a real focus change.
- `FailureArtifacts` writes the trace only while tracing is running, and the HAR from the requests kept by the page.
