using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>A CSS animation, CSS transition or Web Animation, as it was when it was reported.</summary>
/// <param name="Id">Identifies it in other calls.</param>
/// <param name="Name">The animation or transition property name; a Web Animation's id.</param>
/// <param name="Type">"CSSAnimation", "CSSTransition" or "WebAnimation".</param>
/// <param name="Duration">One iteration, in milliseconds.</param>
/// <param name="Delay">Milliseconds before it starts.</param>
public sealed record AnimationInfo(string Id, string Name, string Type, double Duration, double Delay);

/// <summary>
/// Watches and controls the page's animations: speed them up, freeze them or jump to a point. Call
/// <see cref="EnableAsync"/> first.
/// </summary>
public sealed class Animations
{
    private readonly Page _page;
    private readonly object _sync = new();
    private readonly Dictionary<string, AnimationInfo> _animations = new();
    private bool _enabled;

    internal Animations(Page page) => _page = page;

    /// <summary>Raised when an animation starts.</summary>
    public event Action<AnimationInfo>? Started;

    public async Task EnableAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_enabled)
            {
                _page.Session.EventReceived += OnEvent;
                _enabled = true;
            }
        }

        await _page.Session.SendAsync("Animation.enable", null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The animations that started since <see cref="EnableAsync"/> and were not cancelled.</summary>
    public IReadOnlyList<AnimationInfo> All
    {
        get
        {
            lock (_sync)
            {
                return _animations.Values.ToArray();
            }
        }
    }

    /// <summary>
    /// Sets the speed of all animations of the page: 1 is normal, 0 freezes them, 10 runs them ten times as fast.
    /// </summary>
    public async Task SetPlaybackRateAsync(double rate, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        await EnableAsync(cancellationToken).ConfigureAwait(false);
        await _page.Session.SendAsync("Animation.setPlaybackRate", new { playbackRate = rate }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Pauses or resumes one animation.</summary>
    public Task SetPausedAsync(string animationId, bool paused, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(animationId);
        return _page.Session.SendAsync("Animation.setPaused", new { animations = new[] { animationId }, paused }, cancellationToken);
    }

    /// <summary>Moves one animation to <paramref name="time"/> milliseconds from its start.</summary>
    public Task SeekAsync(string animationId, double time, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(animationId);
        ArgumentOutOfRangeException.ThrowIfNegative(time);
        return _page.Session.SendAsync("Animation.seekAnimations", new { animations = new[] { animationId }, currentTime = time }, cancellationToken);
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "Animation.animationStarted")
        {
            var animation = parameters.GetProperty("animation");
            var source = animation.GetProperty("source");
            var info = new AnimationInfo(
                animation.GetProperty("id").GetString()!,
                animation.GetProperty("name").GetString() ?? string.Empty,
                animation.GetProperty("type").GetString()!,
                source.GetProperty("duration").GetDouble(),
                source.GetProperty("delay").GetDouble());
            lock (_sync)
            {
                _animations[info.Id] = info;
            }

            _events.Post(() => Started?.Invoke(info));
        }
        else if (method == "Animation.animationCanceled")
        {
            lock (_sync)
            {
                _animations.Remove(parameters.GetProperty("id").GetString()!);
            }
        }
    }

    private readonly Internal.EventQueue _events = new();
}
