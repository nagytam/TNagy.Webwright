using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>What <see cref="Locator.DropAsync"/> drops onto the element.</summary>
public sealed class DropPayload
{
    /// <summary>Clipboard-like entries: a MIME type and its text, such as <c>text/plain</c> or <c>text/uri-list</c>.</summary>
    public IEnumerable<KeyValuePair<string, string>>? Data { get; set; }

    /// <summary>Files to read from disk and drop.</summary>
    public IEnumerable<string>? FilePaths { get; set; }

    /// <summary>Files whose content is already in memory.</summary>
    public IEnumerable<FilePayload>? Files { get; set; }
}

/// <summary>Options for <see cref="Locator.DropAsync"/>.</summary>
public sealed class LocatorDropOptions
{
    /// <summary>The point to drop on, relative to the element's top-left corner. Defaults to the centre.</summary>
    public Position? Position { get; set; }

    /// <summary>Maximum time in milliseconds. Defaults to <see cref="Page.DefaultTimeout"/>.</summary>
    public double? Timeout { get; set; }
}

/// <summary>Simulated external drops.</summary>
public sealed partial class Locator
{
    /// <summary>
    /// Simulates a drop of files and clipboard-like data onto the element. Dispatches <c>dragenter</c>, <c>dragover</c>
    /// and <c>drop</c> on the element, with a <c>DataTransfer</c> holding the payload. If the element's <c>dragover</c>
    /// listener does not call <c>preventDefault()</c>, the element rejected the drop: <c>dragleave</c> is dispatched and
    /// this method throws. Unlike a real drop, the events go to the element itself, not to whatever is under the point.
    /// </summary>
    public async Task DropAsync(DropPayload payload, LocatorDropOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        options ??= new LocatorDropOptions();

        var files = new List<FilePayload>(payload.Files ?? []);
        foreach (var path in payload.FilePaths ?? [])
        {
            var full = Path.GetFullPath(path);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException("The file to drop does not exist.", full);
            }

            files.Add(new FilePayload(Path.GetFileName(full), MimeTypes.ForPath(full), await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false)));
        }

        var content = new
        {
            files = files.Select(f => new { name = f.Name, mimeType = f.MimeType, data = Convert.ToBase64String(f.Buffer) }).ToArray(),
            data = (payload.Data ?? []).Select(entry => new { type = entry.Key, value = entry.Value }).ToArray(),
            position = options.Position is { } point ? new { x = point.X, y = point.Y } : null,
        };

        var accepted = await PerformAsync("drop", options.Timeout, ActionableReadiness, async (el, ct) =>
        {
            var result = await el.Scope.CallFunctionAsync(el.ObjectId, DropScript, [content], returnByValue: true, ct).ConfigureAwait(false);
            return Attempt<bool>.Done(Json.ValueOf<string>(result) == "dropped");
        }, cancellationToken).ConfigureAwait(false);

        if (!accepted)
        {
            throw new WebwrightException("The drop target rejected the drop: its dragover listener did not call preventDefault().");
        }
    }

    private const string DropScript = """
function(payload, position) {
  const rect = this.getBoundingClientRect();
  const x = position ? rect.left + position.x : rect.left + rect.width / 2;
  const y = position ? rect.top + position.y : rect.top + rect.height / 2;
  const transfer = new DataTransfer();
  for (const file of payload.files) {
    const bytes = Uint8Array.from(atob(file.data), (c) => c.charCodeAt(0));
    transfer.items.add(new File([bytes], file.name, { type: file.mimeType }));
  }
  for (const entry of payload.data) transfer.setData(entry.type, entry.value);
  const init = { bubbles: true, cancelable: true, composed: true, clientX: x, clientY: y, dataTransfer: transfer };
  this.dispatchEvent(new DragEvent('dragenter', init));
  if (this.dispatchEvent(new DragEvent('dragover', init))) {
    this.dispatchEvent(new DragEvent('dragleave', init));
    return 'rejected';
  }
  this.dispatchEvent(new DragEvent('drop', init));
  return 'dropped';
}
""";
}
