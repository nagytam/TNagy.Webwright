namespace TNagy.Webwright;

/// <summary>An uncaught error from a page, as <see cref="BrowserContext.WebError"/> reports it.</summary>
public sealed class WebError
{
    internal WebError(Page page, string error)
    {
        Page = page;
        Error = error;
    }

    /// <summary>The page the error happened in.</summary>
    public Page Page { get; }

    /// <summary>The error in the form <see cref="Page.PageError"/> passes: the stack, or "Name: message".</summary>
    public string Error { get; }
}
