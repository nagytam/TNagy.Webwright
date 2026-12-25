using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Ai;

/// <summary>
/// A live session with Chrome's built-in language model. The session stays in the page until
/// <see cref="DestroyAsync"/> is called or it is disposed; it keeps the conversation context, so prompts build on each other.
/// </summary>
public sealed class ChromeModelSession : IAsyncDisposable
{
    private readonly Page _page;
    private bool _destroyed;

    internal ChromeModelSession(Page page, int id, double inputUsage, double inputQuota)
    {
        _page = page;
        Id = id;
        InputUsage = inputUsage;
        InputQuota = inputQuota;
    }

    /// <summary>Identifier of the session inside the page.</summary>
    public int Id { get; }

    /// <summary>Tokens of context used when the session was created, cloned or last checked with <see cref="UsageAsync"/>.</summary>
    public double InputUsage { get; private set; }

    /// <summary>The most tokens of context the session can hold before it runs out of room.</summary>
    public double InputQuota { get; private set; }

    /// <summary>Sends a prompt in this session and returns the full reply.</summary>
    public async Task<string> PromptAsync(string prompt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(prompt);
        ThrowIfDestroyed();

        var reply = await _page.EvaluateAsync<string>(
            $"(async () => {{ const s = window.__webwrightAi?.sessions[{Id}]; if (!s) throw new Error('session is destroyed'); return await s.prompt({JsonSerializer.Serialize(prompt, Json.Options)}); }})()",
            cancellationToken).ConfigureAwait(false);
        await UsageAsync(cancellationToken).ConfigureAwait(false);
        return reply ?? string.Empty;
    }

    /// <summary>Copies this session, including its context, into a new independent session.</summary>
    public async Task<ChromeModelSession> CloneAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDestroyed();
        var state = await _page.EvaluateAsync<SessionState>(
            $"(async () => {{ const ai = window.__webwrightAi; const source = ai?.sessions[{Id}]; if (!source) throw new Error('session is destroyed'); const copy = await source.clone(); const id = ai.next++; ai.sessions[id] = copy; return {{ id, inputUsage: copy.inputUsage, inputQuota: copy.inputQuota }}; }})()",
            cancellationToken).ConfigureAwait(false);
        return new ChromeModelSession(_page, state!.Id, state.InputUsage, state.InputQuota);
    }

    /// <summary>Refreshes <see cref="InputUsage"/> and <see cref="InputQuota"/> from the page.</summary>
    public async Task UsageAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDestroyed();
        var state = await _page.EvaluateAsync<SessionState>(
            $"(() => {{ const s = window.__webwrightAi?.sessions[{Id}]; if (!s) throw new Error('session is destroyed'); return {{ id: {Id}, inputUsage: s.inputUsage, inputQuota: s.inputQuota }}; }})()",
            cancellationToken).ConfigureAwait(false);
        InputUsage = state!.InputUsage;
        InputQuota = state.InputQuota;
    }

    /// <summary>Destroys the session in the page and frees its resources. Calling it again does nothing.</summary>
    public async Task DestroyAsync(CancellationToken cancellationToken = default)
    {
        if (_destroyed)
        {
            return;
        }

        await _page.EvaluateAsync<bool>(
            $"(() => {{ const ai = window.__webwrightAi; const s = ai?.sessions[{Id}]; if (s) {{ s.destroy(); delete ai.sessions[{Id}]; }} return true; }})()",
            cancellationToken).ConfigureAwait(false);
        _destroyed = true;
    }

    /// <summary>Like <see cref="DestroyAsync"/>, and does nothing when the page is already gone.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await DestroyAsync().ConfigureAwait(false);
        }
        catch (WebwrightException)
        {
            // The page closed or navigated, which took the session with it.
            _destroyed = true;
        }
    }

    private void ThrowIfDestroyed()
    {
        if (_destroyed)
        {
            throw new WebwrightException($"The built-in model session {Id} was destroyed.");
        }
    }

    internal sealed record SessionState(int Id, double InputUsage, double InputQuota);
}
