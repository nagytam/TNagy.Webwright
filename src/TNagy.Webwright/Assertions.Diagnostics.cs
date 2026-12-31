using System.Text.RegularExpressions;

namespace TNagy.Webwright;

/// <summary>
/// Assertions about the errors a page has reported: console errors, uncaught page errors and failed or HTTP-error
/// requests. They read the histories kept by the page (<see cref="Page.ConsoleMessagesAsync"/>,
/// <see cref="Page.PageErrorsAsync"/> and <see cref="Page.RequestsAsync"/>), which hold the last 200 entries and
/// survive navigations. Call <see cref="Page.ClearConsoleMessagesAsync"/> or <see cref="Page.ClearPageErrorsAsync"/>
/// before the action under test to check only what it caused.
/// </summary>
public sealed partial class PageAssertions
{
    /// <summary>
    /// The page has no console error messages (console.error calls and uncaught errors reported to the console).
    /// <paramref name="ignore"/> excludes the messages whose text matches it, for known noise.
    /// </summary>
    public Task ToHaveNoConsoleErrorsAsync(Regex? ignore = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toHaveNoConsoleErrors()" + IgnoreSuffix(ignore), timeout, async ct =>
        {
            var errors = (await _page.ConsoleMessagesAsync(ct).ConfigureAwait(false))
                .Where(m => m.Type == "error" && !Ignored(ignore, m.Text))
                .Select(m => m.Text)
                .ToList();
            return (errors.Count == 0, Describe(errors, "console error"));
        }, cancellationToken);

    /// <summary>The page logged a console message of the given text, and of the given type (for example "error", "warning" or "log") when one is given.</summary>
    public Task ToHaveConsoleMessageAsync(string expected, string? type = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToHaveConsoleMessageAsync(m => m.Text == expected, $"\"{expected}\"", type, timeout, cancellationToken);

    /// <inheritdoc cref="ToHaveConsoleMessageAsync(string, string?, double?, CancellationToken)"/>
    public Task ToHaveConsoleMessageAsync(Regex expected, string? type = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        ToHaveConsoleMessageAsync(m => expected.IsMatch(m.Text), expected.ToString(), type, timeout, cancellationToken);

    private Task ToHaveConsoleMessageAsync(
        Func<ConsoleMessage, bool> matches, string expected, string? type, double? timeout, CancellationToken cancellationToken) =>
        Verify($"toHaveConsoleMessage({expected}{(type is null ? string.Empty : ", type: \"" + type + "\"")})", timeout, async ct =>
        {
            var messages = await _page.ConsoleMessagesAsync(ct).ConfigureAwait(false);
            var found = messages.Any(m => (type is null || m.Type == type) && matches(m));
            return (found, Describe(messages.Select(m => $"{m.Type}: {m.Text}").ToList(), "console message"));
        }, cancellationToken);

    /// <summary>
    /// The page has no uncaught errors (the errors the <see cref="Page.PageError"/> event reports).
    /// <paramref name="ignore"/> excludes the errors whose text matches it, for known noise.
    /// </summary>
    public Task ToHaveNoPageErrorsAsync(Regex? ignore = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toHaveNoPageErrors()" + IgnoreSuffix(ignore), timeout, async ct =>
        {
            var errors = (await _page.PageErrorsAsync(ct).ConfigureAwait(false))
                .Where(e => !Ignored(ignore, e))
                .ToList();
            return (errors.Count == 0, Describe(errors, "page error"));
        }, cancellationToken);

    /// <summary>The page reported an uncaught error equal to <paramref name="expected"/>, in the form the <see cref="Page.PageError"/> event passes.</summary>
    public Task ToHavePageErrorAsync(string expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHavePageError(\"{expected}\")", timeout, async ct =>
        {
            var errors = await _page.PageErrorsAsync(ct).ConfigureAwait(false);
            return (errors.Contains(expected, StringComparer.Ordinal), Describe(errors, "page error"));
        }, cancellationToken);

    /// <inheritdoc cref="ToHavePageErrorAsync(string, double?, CancellationToken)"/>
    public Task ToHavePageErrorAsync(Regex expected, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify($"toHavePageError({expected})", timeout, async ct =>
        {
            var errors = await _page.PageErrorsAsync(ct).ConfigureAwait(false);
            return (errors.Any(e => expected.IsMatch(e)), Describe(errors, "page error"));
        }, cancellationToken);

    /// <summary>
    /// No request of the page failed at the network level (DNS, connection refused, aborted, blocked by CORS, and so on).
    /// <paramref name="ignore"/> excludes the requests whose URL matches it.
    /// </summary>
    public Task ToHaveNoFailedRequestsAsync(Regex? ignore = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toHaveNoFailedRequests()" + IgnoreSuffix(ignore), timeout, async ct =>
        {
            var failed = (await _page.RequestsAsync(ct).ConfigureAwait(false))
                .Where(r => r.Failure is not null && !Ignored(ignore, r.Url))
                .Select(r => $"{r.Method} {r.Url}: {r.Failure}")
                .ToList();
            return (failed.Count == 0, Describe(failed, "failed request"));
        }, cancellationToken);

    /// <summary>
    /// No response of the page had an HTTP error status (400 and above). <paramref name="ignore"/> excludes the
    /// requests whose URL matches it.
    /// </summary>
    public Task ToHaveNoHttpErrorsAsync(Regex? ignore = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        Verify("toHaveNoHttpErrors()" + IgnoreSuffix(ignore), timeout, async ct =>
        {
            var errors = (await _page.RequestsAsync(ct).ConfigureAwait(false))
                .Where(r => r.Response is { Status: >= 400 } && !Ignored(ignore, r.Url))
                .Select(r => $"{r.Response!.Status} {r.Url}")
                .ToList();
            return (errors.Count == 0, Describe(errors, "HTTP error"));
        }, cancellationToken);

    private static bool Ignored(Regex? ignore, string text) => ignore is not null && ignore.IsMatch(text);

    private static string IgnoreSuffix(Regex? ignore) => ignore is null ? string.Empty : $"(ignore: {ignore})";

    private static string Describe(IReadOnlyList<string> items, string kind) =>
        items.Count == 0
            ? $"no {kind}s"
            : $"{items.Count} {kind}{(items.Count == 1 ? string.Empty : "s")}:\n  " + string.Join("\n  ", items);
}
