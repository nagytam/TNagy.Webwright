using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Ai;

/// <summary>Options for <see cref="ChromeBuiltInModel.CreateSessionAsync"/>.</summary>
public sealed class ChromeModelSessionOptions
{
    /// <summary>Instructions the model follows for the whole session.</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>When true, a model that is not downloaded yet is downloaded before the session starts.</summary>
    public bool AllowDownload { get; set; }
}

/// <summary>
/// Access to Chrome's built-in language model (Gemini Nano) through the Prompt API, which Chrome exposes to pages as the
/// global <c>LanguageModel</c>. This is the same browser interface that TNagy.Blazor.BrowserAI uses, called directly from C#
/// so that the automation library needs no Blazor host.
/// </summary>
public sealed class ChromeBuiltInModel
{
    private const string Unsupported = "unsupported";

    private readonly Page _page;

    public ChromeBuiltInModel(Page page)
    {
        _page = page ?? throw new ArgumentNullException(nameof(page));
    }

    /// <summary>
    /// Returns "available", "downloadable", "downloading", "unavailable", or "unsupported" when the page has no Prompt API.
    /// </summary>
    public async Task<string> AvailabilityAsync(CancellationToken cancellationToken = default)
    {
        var result = await _page.EvaluateAsync<string>(
            "(async () => typeof LanguageModel === 'undefined' ? 'unsupported' : await LanguageModel.availability())()",
            cancellationToken).ConfigureAwait(false);
        return result ?? Unsupported;
    }

    /// <summary>
    /// Sends one prompt to the built-in model and returns the reply. A session is created and destroyed per call.
    /// Chrome may download the model first, which requires a user gesture; the call supplies one.
    /// </summary>
    public async Task<string> PromptAsync(string prompt, string? systemPrompt = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(prompt);

        var script = $$"""
(async () => {
  if (typeof LanguageModel === 'undefined') return { unsupported: true };
  const system = {{JsonSerializer.Serialize(systemPrompt, Json.Options)}};
  const options = system ? { initialPrompts: [{ role: 'system', content: system }] } : {};
  const session = await LanguageModel.create(options);
  try {
    return { text: await session.prompt({{JsonSerializer.Serialize(prompt, Json.Options)}}) };
  } finally {
    session.destroy();
  }
})()
""";

        var response = await _page.EvaluateRemoteAsync(script, returnByValue: true, cancellationToken, userGesture: true).ConfigureAwait(false);
        var value = response.GetProperty("value");
        if (value.TryGetProperty("unsupported", out _))
        {
            throw new WebwrightException("Chrome's built-in model is not available: this browser does not expose the Prompt API (LanguageModel).");
        }

        return value.GetProperty("text").GetString() ?? string.Empty;
    }

    /// <summary>
    /// Creates a session that keeps its context across prompts. When the model is not downloaded yet, creation refuses
    /// unless <see cref="ChromeModelSessionOptions.AllowDownload"/> is set, because the model is several gigabytes.
    /// </summary>
    public async Task<ChromeModelSession> CreateSessionAsync(ChromeModelSessionOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new ChromeModelSessionOptions();
        var state = await AvailabilityAsync(cancellationToken).ConfigureAwait(false);

        if (state == Unsupported)
        {
            throw new WebwrightException("Chrome's built-in model is not available: this browser does not expose the Prompt API (LanguageModel).");
        }

        if (state == "unavailable")
        {
            throw new WebwrightException("Chrome's built-in model is unavailable on this device.");
        }

        if (state is "downloadable" or "downloading")
        {
            if (!options.AllowDownload)
            {
                throw new WebwrightException(
                    $"Chrome's built-in model is '{state}'. Set AllowDownload to download it (several gigabytes), or call DownloadAsync first.");
            }

            await DownloadAsync(null, cancellationToken).ConfigureAwait(false);
        }

        var system = JsonSerializer.Serialize(options.SystemPrompt, Json.Options);
        var script = $$"""
(async () => {
  const ai = (window.__webwrightAi ??= { next: 1, sessions: {} });
  const system = {{system}};
  const opts = system ? { initialPrompts: [{ role: 'system', content: system }] } : {};
  const s = await LanguageModel.create(opts);
  const id = ai.next++;
  ai.sessions[id] = s;
  return { id, inputUsage: s.inputUsage, inputQuota: s.inputQuota };
})()
""";

        var response = await _page.EvaluateRemoteAsync(script, returnByValue: true, cancellationToken, userGesture: true).ConfigureAwait(false);
        var value = response.GetProperty("value");
        return new ChromeModelSession(
            _page,
            value.GetProperty("id").GetInt32(),
            value.GetProperty("inputUsage").GetDouble(),
            value.GetProperty("inputQuota").GetDouble());
    }

    /// <summary>
    /// Downloads the model when it is not on the device yet, reporting progress as a fraction from 0 to 1.
    /// Returns at once when the model is already available. Chrome needs a user gesture to start a download,
    /// which this call supplies.
    /// </summary>
    public async Task DownloadAsync(Action<double>? onProgress = null, CancellationToken cancellationToken = default)
    {
        var state = await AvailabilityAsync(cancellationToken).ConfigureAwait(false);
        if (state == "available")
        {
            onProgress?.Invoke(1);
            return;
        }

        if (state is Unsupported or "unavailable")
        {
            throw new WebwrightException($"The built-in model cannot be downloaded here (state: '{state}').");
        }

        // The create call runs in the background, so the download continues while this method polls its progress.
        await _page.EvaluateRemoteAsync(
            """
(() => {
  const progress = window.__webwrightDownload = { loaded: 0, state: 'starting', error: null };
  LanguageModel.create({
    monitor(m) {
      m.addEventListener('downloadprogress', e => { progress.loaded = e.loaded; progress.state = 'downloading'; });
    }
  }).then(s => { s.destroy(); progress.loaded = 1; progress.state = 'done'; })
    .catch(e => { progress.state = 'error'; progress.error = String(e); });
  return true;
})()
""",
            returnByValue: true,
            cancellationToken,
            userGesture: true).ConfigureAwait(false);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var progress = await _page.EvaluateAsync<DownloadState>(
                "window.__webwrightDownload ?? { loaded: 0, state: 'starting', error: null }",
                cancellationToken).ConfigureAwait(false)
                ?? new DownloadState(0, "starting", null);
            onProgress?.Invoke(progress.Loaded);

            if (progress.State == "done")
            {
                return;
            }

            if (progress.State == "error")
            {
                throw new WebwrightException($"The built-in model download failed: {progress.Error}");
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record DownloadState(double Loaded, string State, string? Error);
}
