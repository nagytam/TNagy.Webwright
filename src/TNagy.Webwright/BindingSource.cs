namespace TNagy.Webwright;

/// <summary>Where a call to an exposed binding came from.</summary>
public sealed record BindingSource(BrowserContext Context, Page Page, Frame Frame);

/// <summary>A file that exists only in memory, to give to a file input.</summary>
public sealed record FilePayload(string Name, string MimeType, byte[] Buffer);

/// <summary>What <c>AddScriptTagAsync</c> adds. Set one of <see cref="Url"/>, <see cref="Path"/> and <see cref="Content"/>.</summary>
public sealed class ScriptTagOptions
{
    public string? Url { get; set; }

    /// <summary>A local file whose content is inserted.</summary>
    public string? Path { get; set; }

    public string? Content { get; set; }

    /// <summary>The type attribute, such as "module".</summary>
    public string? Type { get; set; }
}

/// <summary>What <c>AddStyleTagAsync</c> adds. Set one of <see cref="Url"/>, <see cref="Path"/> and <see cref="Content"/>.</summary>
public sealed class StyleTagOptions
{
    public string? Url { get; set; }

    /// <summary>A local file whose content is inserted.</summary>
    public string? Path { get; set; }

    public string? Content { get; set; }
}

/// <summary>A file input that the page asked the user to fill. See <see cref="TNagy.Webwright.Page.FileChooser"/>.</summary>
public sealed class FileChooser
{
    internal FileChooser(Page page, ElementHandle element, bool isMultiple)
    {
        Page = page;
        Element = element;
        IsMultiple = isMultiple;
    }

    public Page Page { get; }

    /// <summary>The input element.</summary>
    public ElementHandle Element { get; }

    public bool IsMultiple { get; }

    public Task SetFilesAsync(string path, CancellationToken cancellationToken = default) => Element.SetInputFilesAsync(path, null, cancellationToken);

    public Task SetFilesAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default) => Element.SetInputFilesAsync(paths, null, cancellationToken);

    public Task SetFilesAsync(FilePayload file, CancellationToken cancellationToken = default) => Element.SetInputFilesAsync(file, null, cancellationToken);

    public Task SetFilesAsync(IEnumerable<FilePayload> files, CancellationToken cancellationToken = default) => Element.SetInputFilesAsync(files, null, cancellationToken);
}
