using System.Text.Json;
using System.Text.Json.Serialization;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>One <c>localStorage</c> entry.</summary>
public sealed record StorageEntry(string Name, string Value);

/// <summary>The storage of one origin.</summary>
public sealed class OriginState
{
    public required string Origin { get; set; }

    public List<StorageEntry> LocalStorage { get; set; } = new();

    /// <summary>
    /// The IndexedDB databases with their stores, indexes and records, one element per database, in a format private
    /// to this library. Null when not saved.
    /// </summary>
    [JsonPropertyName("indexedDB")]
    public List<JsonElement>? IndexedDb { get; set; }
}

/// <summary>
/// The cookies and storage of a context, to be restored in another one, for example to stay signed in.
/// Cookies and localStorage use the same JSON layout as Playwright.
/// </summary>
public sealed class StorageState
{
    private static readonly JsonSerializerOptions Indented = new(Json.Options) { WriteIndented = true };

    public List<Cookie> Cookies { get; set; } = new();

    public List<OriginState> Origins { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, Indented);

    public static StorageState Parse(string json) =>
        JsonSerializer.Deserialize<StorageState>(json, Json.Options) ?? throw new WebwrightException("The storage state is empty.");

    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } directory)
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(path, ToJson(), cancellationToken).ConfigureAwait(false);
    }

    public static async Task<StorageState> LoadAsync(string path, CancellationToken cancellationToken = default) =>
        Parse(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false));
}

/// <summary>Options for <see cref="BrowserContext.StorageStateAsync"/>.</summary>
public sealed class BrowserContextStorageStateOptions
{
    /// <summary>When set, the state is also written to this file.</summary>
    public string? Path { get; set; }

    /// <summary>Include IndexedDB databases.</summary>
    public bool IndexedDB { get; set; }
}
