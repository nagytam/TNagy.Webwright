namespace TNagy.Webwright;

/// <summary>Options for <c>GetByLabel</c>.</summary>
public sealed class GetByLabelOptions
{
    /// <summary>Require an exact, case-sensitive match of the label text (substring and ignoring case by default).</summary>
    public bool Exact { get; set; }
}
