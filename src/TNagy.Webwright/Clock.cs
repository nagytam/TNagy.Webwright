using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// Control of the time that the pages of a context see: <c>Date</c> and, after <see cref="InstallAsync"/>, timers,
/// animation frames, idle callbacks and <c>performance.now</c>. It covers all frames of all pages, popups and later
/// documents included, but not workers or CSS animations.
/// </summary>
/// <remarks>Install it before the page under test loads; timers set earlier stay real.</remarks>
public sealed class Clock
{
    private readonly BrowserContext _context;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    // Per session: whether the clock is registered for new documents, and the registration of the latest state.
    private readonly Dictionary<CdpSession, Task<string?>> _sessions = new();
    private State? _state;

    internal Clock(BrowserContext context) => _context = context;

    /// <summary>Replaces the page's timers with fake ones and lets time run from <paramref name="time"/>, or from now.</summary>
    public Task InstallAsync(DateTimeOffset? time = null, CancellationToken cancellationToken = default) =>
        ChangeAsync(
            state => state with
            {
                Timers = true,
                Base = time is { } t ? t.ToUnixTimeMilliseconds() : state.TimeAt(Now()),
                Anchor = Now(),
                Running = true,
                Fixed = null,
            },
            cancellationToken);

    /// <summary>Makes <c>Date</c> always show this time. Timers keep running.</summary>
    public Task SetFixedTimeAsync(DateTimeOffset time, CancellationToken cancellationToken = default) =>
        ChangeAsync(state => state with { Fixed = time.ToUnixTimeMilliseconds() }, cancellationToken);

    /// <summary>Sets the current time without firing any timer, as when the user changes the system clock.</summary>
    public Task SetSystemTimeAsync(DateTimeOffset time, CancellationToken cancellationToken = default) =>
        ChangeAsync(state => state with { Base = time.ToUnixTimeMilliseconds(), Anchor = Now(), Fixed = null }, cancellationToken);

    /// <summary>Jumps ahead, firing each timer that falls due once, as when a laptop wakes up.</summary>
    public Task FastForwardAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
        AdvanceAsync("fastForward", Milliseconds(duration), pause: false, cancellationToken);

    /// <summary>Lets the time pass at once, firing every timer as often as it falls due.</summary>
    public Task RunForAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
        AdvanceAsync("runFor", Milliseconds(duration), pause: false, cancellationToken);

    /// <summary>Jumps ahead to <paramref name="time"/> like <see cref="FastForwardAsync"/> and stops there.</summary>
    public Task PauseAtAsync(DateTimeOffset time, CancellationToken cancellationToken = default) =>
        AdvanceAsync("fastForward", time.ToUnixTimeMilliseconds(), pause: true, cancellationToken);

    /// <summary>Stops time where it is.</summary>
    public Task PauseAsync(CancellationToken cancellationToken = default) =>
        ChangeAsync(state => Installed(state) with { Base = state.TimeAt(Now()), Running = false }, cancellationToken);

    /// <summary>Lets time run again after a pause.</summary>
    public Task ResumeAsync(CancellationToken cancellationToken = default) =>
        ChangeAsync(state => Installed(state) with { Base = state.TimeAt(Now()), Anchor = Now(), Running = true }, cancellationToken);

    /// <summary>Registers the clock with a new page or frame, before it is resumed.</summary>
    internal void Apply(CdpSession session, Action<string, object?> send)
    {
        lock (_sync)
        {
            if (_state is { } state && _sessions.TryAdd(session, Task.FromResult<string?>(null)))
            {
                send("Page.addScriptToEvaluateOnNewDocument", new { source = SourceFor(state), runImmediately = true });
            }
        }
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static double Milliseconds(TimeSpan duration) =>
        duration >= TimeSpan.Zero ? duration.TotalMilliseconds : throw new ArgumentOutOfRangeException(nameof(duration), "Time cannot go back.");

    private static State Installed(State state) =>
        state.Timers ? state : throw new WebwrightException("Call Clock.InstallAsync first.");

    private static string SourceFor(State state) => $"{ClockScript.Source}({JsonSerializer.Serialize(state, Internal.Script.ValueOptions)})";

    private static State Initial() => new(Now(), Now(), Running: true, Fixed: null, Timers: false);

    private async Task ChangeAsync(Func<State, State> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PublishAsync(change(_state ?? Initial()), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // milliseconds: how far to go, or with pause the time to stop at.
    private async Task AdvanceAsync(string method, double milliseconds, bool pause, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = Installed(_state ?? Initial());
            var start = state.TimeAt(Now());
            var duration = pause ? milliseconds - start : milliseconds;
            if (duration < 0)
            {
                throw new WebwrightException("The clock cannot be paused at a time that has passed.");
            }

            // Hold the time still while the frames go through it one after another.
            await PublishAsync(state with { Base = start, Running = false }, cancellationToken).ConfigureAwait(false);
            await InFramesAsync(
                $"window.__webwright_clock?.{method}({JsonSerializer.Serialize(duration)})", cancellationToken).ConfigureAwait(false);
            var running = state.Running && !pause;
            await PublishAsync(state with { Base = start + duration, Anchor = Now(), Running = running }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task PublishAsync(State state, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _state = state;
        }

        var sync = $"window.__webwright_clock?.sync({JsonSerializer.Serialize(state, Internal.Script.ValueOptions)})";
        foreach (var page in _context.Pages)
        {
            foreach (var session in page.ScriptSessions())
            {
                try
                {
                    await RegisterAsync(session, state, sync, cancellationToken).ConfigureAwait(false);
                }
                catch (WebwrightException) when (session != page.Session || page.IsClosed)
                {
                    // The page or frame went away.
                }
            }
        }

        // Documents that are loaded already.
        await InFramesAsync(SourceFor(state), cancellationToken).ConfigureAwait(false);
    }

    private async Task RegisterAsync(CdpSession session, State state, string sync, CancellationToken cancellationToken)
    {
        Task<string?>? previous;
        lock (_sync)
        {
            _sessions.TryGetValue(session, out previous);
        }

        // The first registration creates the clock, ahead of scripts added later; the following ones update it.
        var source = previous is null ? SourceFor(state) : sync;
        var added = await session.SendAsync("Page.addScriptToEvaluateOnNewDocument", new { source }, cancellationToken).ConfigureAwait(false);
        var id = previous is null ? null : added.GetProperty("identifier").GetString();
        lock (_sync)
        {
            _sessions[session] = Task.FromResult(id);
        }

        if (previous is not null && await previous.ConfigureAwait(false) is { } old)
        {
            await session.SendAsync("Page.removeScriptToEvaluateOnNewDocument", new { identifier = old }, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task InFramesAsync(string expression, CancellationToken cancellationToken)
    {
        foreach (var page in _context.Pages)
        {
            IReadOnlyList<Frame> frames;
            try
            {
                frames = page.Frames;
            }
            catch (WebwrightException)
            {
                continue;
            }

            foreach (var frame in frames)
            {
                try
                {
                    await frame.EvaluateRemoteAsync(expression, returnByValue: true, cancellationToken).ConfigureAwait(false);
                }
                catch (WebwrightException ex) when (ex is not EvaluationException && (!frame.IsMainFrame || page.IsClosed))
                {
                    // The frame went away or is not ready; new documents get the state from the registered script.
                }
            }
        }
    }

    // Times are milliseconds since the Unix epoch.
    private sealed record State(double Base, double Anchor, bool Running, double? Fixed, bool Timers)
    {
        public double TimeAt(double now) => Running ? Base + Math.Max(0, now - Anchor) : Base;
    }
}
