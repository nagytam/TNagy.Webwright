using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>File inputs.</summary>
public sealed partial class Locator
{
    /// <summary>
    /// Selects the file of an <c>&lt;input type=file&gt;</c>, or of the input a matched label belongs to. The element
    /// need not be visible. An empty list clears the selection.
    /// </summary>
    public Task SetInputFilesAsync(string path, double? timeout = null, CancellationToken cancellationToken = default) =>
        SetInputFilesAsync([path], timeout, cancellationToken);

    /// <inheritdoc cref="SetInputFilesAsync(string, double?, CancellationToken)"/>
    public async Task SetInputFilesAsync(IEnumerable<string> paths, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var files = paths.Select(Path.GetFullPath).ToArray();
        if (files.FirstOrDefault(f => !File.Exists(f)) is { } missing)
        {
            throw new FileNotFoundException("The file to upload does not exist.", missing);
        }

        // A browser on another machine cannot read local paths: send the content instead. That is also the way to
        // clear the input, which the protocol command does not do for an empty list.
        if (Page.Context.Browser.IsConnectedOverCdp || files.Length == 0)
        {
            var payloads = new List<FilePayload>();
            foreach (var file in files)
            {
                payloads.Add(new FilePayload(Path.GetFileName(file), MimeTypes.ForPath(file), await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false)));
            }

            await SetInputFilesAsync(payloads, timeout, cancellationToken).ConfigureAwait(false);
            return;
        }

        await OnFileInputAsync(
            files.Length,
            (el, inputId, ct) => el.Session.SendAsync("DOM.setFileInputFiles", new { files, objectId = inputId }, ct),
            timeout,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc cref="SetInputFilesAsync(string, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(FilePayload file, double? timeout = null, CancellationToken cancellationToken = default) =>
        SetInputFilesAsync([file], timeout, cancellationToken);

    /// <inheritdoc cref="SetInputFilesAsync(string, double?, CancellationToken)"/>
    public Task SetInputFilesAsync(IEnumerable<FilePayload> files, double? timeout = null, CancellationToken cancellationToken = default)
    {
        var content = files.Select(f => new { name = f.Name, mimeType = f.MimeType, data = Convert.ToBase64String(f.Buffer) }).ToArray();
        return OnFileInputAsync(
            content.Length,
            (el, inputId, ct) => el.Scope.CallFunctionAsync(
                inputId,
                """
function(files) {
  const transfer = new DataTransfer();
  for (const file of files) {
    const bytes = Uint8Array.from(atob(file.data), (c) => c.charCodeAt(0));
    transfer.items.add(new File([bytes], file.name, { type: file.mimeType }));
  }
  this.files = transfer.files;
  this.dispatchEvent(new Event('input', { bubbles: true, composed: true }));
  this.dispatchEvent(new Event('change', { bubbles: true }));
}
""",
                [content],
                returnByValue: true,
                ct),
            timeout,
            cancellationToken);
    }

    private Task OnFileInputAsync(
        int count, Func<ElementHandle, string, CancellationToken, Task> set, double? timeout, CancellationToken cancellationToken) =>
        PerformAsync("set input files of", timeout, null, async (el, ct) =>
        {
            var input = await el.Scope.CallFunctionAsync(
                el.ObjectId,
                """
function(count) {
  const input = this.tagName === 'INPUT' ? this : this.closest('label')?.control || this;
  if (input.tagName !== 'INPUT' || input.type !== 'file') throw new Error('The element is not an <input type=file>.');
  if (count > 1 && !input.multiple) throw new Error('The file input takes one file only.');
  return input;
}
""",
                [count],
                returnByValue: false,
                ct).ConfigureAwait(false);
            var inputId = input.GetProperty("objectId").GetString()!;
            try
            {
                await set(el, inputId, ct).ConfigureAwait(false);
            }
            finally
            {
                _ = Script.ReleaseAsync(el.Session, inputId);
            }

            return Attempt<bool>.Done(true);
        }, cancellationToken);
}
