using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>An index on an object store.</summary>
public sealed record IndexedDbIndex(string Name, string KeyPath, bool Unique, bool MultiEntry);

/// <summary>An object store and its key configuration.</summary>
public sealed record IndexedDbObjectStore(string Name, string? KeyPath, bool AutoIncrement, IReadOnlyList<IndexedDbIndex> Indexes);

/// <summary>A database of the page's origin with its object stores.</summary>
public sealed record IndexedDbDatabase(string Name, double Version, IReadOnlyList<IndexedDbObjectStore> ObjectStores);

/// <summary>
/// One stored record. Primitive keys and values come through as their JSON value.
/// Objects (structured clones) come through as the text Chrome describes them with, such as "Object".
/// </summary>
public sealed record IndexedDbRecord(string Key, string PrimaryKey, string Value);

/// <summary>
/// Inspects and clears IndexedDB databases of the page's origin through the CDP IndexedDB domain.
/// The page must have loaded an http(s) URL; about:blank has no origin storage.
/// </summary>
public sealed class IndexedDb
{
    private readonly Page _page;
    private bool _enabled;

    internal IndexedDb(Page page)
    {
        _page = page;
    }

    /// <summary>Names of every database in the page's origin.</summary>
    public async Task<IReadOnlyList<string>> DatabaseNamesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);
        var result = await _page.Session.SendAsync(
            "IndexedDB.requestDatabaseNames",
            new { securityOrigin = Origin() },
            cancellationToken).ConfigureAwait(false);
        return result.GetProperty("databaseNames").EnumerateArray().Select(n => n.GetString() ?? string.Empty).ToArray();
    }

    /// <summary>Schema of one database: its version, object stores and indexes.</summary>
    public async Task<IndexedDbDatabase> GetDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);
        var result = await _page.Session.SendAsync(
            "IndexedDB.requestDatabase",
            new { securityOrigin = Origin(), databaseName = name },
            cancellationToken).ConfigureAwait(false);

        var db = result.GetProperty("databaseWithObjectStores");
        var stores = db.GetProperty("objectStores").EnumerateArray().Select(store =>
        {
            var indexes = store.GetProperty("indexes").EnumerateArray().Select(index => new IndexedDbIndex(
                index.GetProperty("name").GetString() ?? string.Empty,
                KeyPathText(index.GetProperty("keyPath")) ?? string.Empty,
                index.GetProperty("unique").GetBoolean(),
                index.GetProperty("multiEntry").GetBoolean())).ToArray();
            return new IndexedDbObjectStore(
                store.GetProperty("name").GetString() ?? string.Empty,
                KeyPathText(store.GetProperty("keyPath")),
                store.GetProperty("autoIncrement").GetBoolean(),
                indexes);
        }).ToArray();

        return new IndexedDbDatabase(db.GetProperty("name").GetString() ?? name, db.GetProperty("version").GetDouble(), stores);
    }

    /// <summary>One page of records from an object store, in key order.</summary>
    public async Task<IReadOnlyList<IndexedDbRecord>> RecordsAsync(
        string databaseName,
        string objectStoreName,
        int skip = 0,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(databaseName);
        ArgumentException.ThrowIfNullOrEmpty(objectStoreName);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);

        var result = await _page.Session.SendAsync(
            "IndexedDB.requestData",
            new { securityOrigin = Origin(), databaseName, objectStoreName, indexName = (string?)null, skipCount = skip, pageSize },
            cancellationToken).ConfigureAwait(false);

        return result.GetProperty("objectStoreDataEntries").EnumerateArray().Select(entry => new IndexedDbRecord(
            RemoteText(entry.GetProperty("key")),
            RemoteText(entry.GetProperty("primaryKey")),
            RemoteText(entry.GetProperty("value")))).ToArray();
    }

    /// <summary>Deletes a whole database.</summary>
    public async Task DeleteDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync(
            "IndexedDB.deleteDatabase",
            new { securityOrigin = Origin(), databaseName = name },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes every record from one object store, keeping its schema.</summary>
    public async Task ClearObjectStoreAsync(string databaseName, string objectStoreName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(databaseName);
        ArgumentException.ThrowIfNullOrEmpty(objectStoreName);
        await EnsureEnabledAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync(
            "IndexedDB.clearObjectStore",
            new { securityOrigin = Origin(), databaseName, objectStoreName },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureEnabledAsync(CancellationToken cancellationToken)
    {
        if (_enabled)
        {
            return;
        }

        await _page.Session.SendAsync("IndexedDB.enable", null, cancellationToken).ConfigureAwait(false);
        _enabled = true;
    }

    /// <summary>The origin (scheme, host and port) of the page, the key IndexedDB storage is scoped by.</summary>
    internal string Origin()
    {
        if (!Uri.TryCreate(_page.Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new WebwrightException($"IndexedDB needs an http(s) page; the page is at \"{_page.Url}\".");
        }

        return $"{uri.Scheme}://{uri.Authority}";
    }

    /// <summary>
    /// Key paths arrive either as null, a string, or an array of strings. Arrays are shown as "[a, b]".
    /// </summary>
    internal static string? KeyPathText(JsonElement keyPath)
    {
        if (keyPath.ValueKind == JsonValueKind.Null || keyPath.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (keyPath.TryGetProperty("type", out var type))
        {
            if (type.GetString() == "string")
            {
                return keyPath.TryGetProperty("string", out var s) ? s.GetString() : string.Empty;
            }

            if (type.GetString() == "array" && keyPath.TryGetProperty("array", out var items))
            {
                return "[" + string.Join(", ", items.EnumerateArray().Select(i => i.GetString())) + "]";
            }

            return null;
        }

        return keyPath.ValueKind == JsonValueKind.String ? keyPath.GetString() : null;
    }

    /// <summary>A Runtime.RemoteObject as text: its JSON value when it has one, otherwise its description.</summary>
    internal static string RemoteText(JsonElement remote)
    {
        if (remote.TryGetProperty("value", out var value))
        {
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();
        }

        return remote.TryGetProperty("description", out var description) ? description.GetString() ?? string.Empty : string.Empty;
    }
}
