namespace TNagy.Webwright;

/// <summary>The load states <see cref="Page.WaitForLoadStateAsync(LoadState, double?, CancellationToken)"/> waits for.</summary>
public enum LoadState
{
    /// <summary>The load event has fired.</summary>
    Load,
    /// <summary>DOMContentLoaded has fired.</summary>
    DOMContentLoaded,
    /// <summary>The page has been quiet for a while.</summary>
    NetworkIdle,
}

/// <summary>Whether service workers of a context run.</summary>
public enum ServiceWorkerPolicy
{
    /// <summary>Service workers run (default).</summary>
    Allow,
    /// <summary>Service workers are stopped and their requests bypass them.</summary>
    Block,
}

/// <summary>The value of the <c>prefers-contrast</c> media feature.</summary>
public enum Contrast
{
    /// <summary><c>prefers-contrast: no-preference</c>.</summary>
    NoPreference,
    /// <summary><c>prefers-contrast: more</c>.</summary>
    More,
    /// <summary><c>prefers-contrast: less</c>.</summary>
    Less,
}

/// <summary>How much of a request or response body a HAR recording keeps.</summary>
public enum HarContentPolicy
{
    /// <summary>Leave the bodies out.</summary>
    Omit,
    /// <summary>Keep the bodies in the file.</summary>
    Embed,
    /// <summary>Keep the bodies in the file. Treated as <see cref="Embed"/>, since attachments are not written.</summary>
    Attach,
}

/// <summary>Which entries a HAR recording keeps.</summary>
public enum HarMode
{
    /// <summary>Every entry, with timings and details (default).</summary>
    Full,
    /// <summary>Accepted for compatibility; recordings are always full.</summary>
    Minimal,
}

/// <summary>Records a context's network to a HAR file. See <see cref="BrowserNewContextOptions.RecordHar"/>.</summary>
public sealed class RecordHarOptions
{
    /// <summary>The file to write when the context closes.</summary>
    public required string Path { get; set; }

    /// <summary>What to keep of the response bodies.</summary>
    public HarContentPolicy Content { get; set; } = HarContentPolicy.Embed;

    /// <summary>Accepted for compatibility; recordings are always full.</summary>
    public HarMode Mode { get; set; } = HarMode.Full;

    /// <summary>Record only requests whose URL matches this glob. Regular expressions are not supported.</summary>
    public string? UrlFilter { get; set; }
}
