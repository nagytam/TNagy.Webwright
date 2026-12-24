using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>The code recorder.</summary>
public sealed partial class BrowserContext
{
    private CodeRecorder? _recorder;
    private Task? _recorderInstalled;

    internal CodeRecorder? Recorder => _recorder;

    /// <summary>Starts writing C# from what the user does in the context's pages, popups included.</summary>
    public async Task<CodeRecorder> StartRecordingAsync(CancellationToken cancellationToken = default)
    {
        var recorder = new CodeRecorder(this);
        if (Interlocked.CompareExchange(ref _recorder, recorder, null) is not null)
        {
            throw new WebwrightException("Recording is already in progress.");
        }

        // Once per context: an exposed function cannot be taken back. Its calls are read in Page.OnBindingCalled.
        _recorderInstalled ??= Task.WhenAll(
            ExposeFunctionAsync(CodeRecorder.BindingName, (JsonElement _) => { }, cancellationToken),
            AddInitScriptAsync(CodeRecorder.Script, cancellationToken));
        await _recorderInstalled.ConfigureAwait(false);

        foreach (var page in Pages)
        {
            recorder.OnExisting(page);

            // Init scripts are for documents still to come.
            foreach (var frame in page.Frames)
            {
                try
                {
                    await frame.EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
                    await frame.EvaluateRemoteAsync(CodeRecorder.Script, returnByValue: true, cancellationToken).ConfigureAwait(false);
                }
                catch (WebwrightException) when (!frame.IsMainFrame)
                {
                    // The frame went away.
                }
            }
        }

        return recorder;
    }

    internal void EndRecording(CodeRecorder recorder) => Interlocked.CompareExchange(ref _recorder, null, recorder);
}
