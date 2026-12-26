using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>
/// Emulation of one page. Chrome keeps these settings per protocol session, so they are applied to the page, to each
/// cross-site frame and, as far as workers support them, to each worker, both when it starts and when they change.
/// </summary>
public sealed partial class Page
{
    private readonly object _emulation = new();
    private readonly Dictionary<SensorType, SensorOverride> _sensors = new();
    private ViewportSize? _viewport;
    private Media _media;
    private ColorScheme _colorScheme;
    private ReducedMotion _reducedMotion;
    private ForcedColors _forcedColors;
    private Dictionary<string, string>? _extraHeaders;
    private NetworkConditions? _networkConditions;
    private double? _cpuRate;
    private int? _touchPoints;
    private Geolocation? _geolocation;
    private object? _orientation;

    private enum TargetKind
    {
        Page,
        Frame,
        Worker,
    }

    /// <summary>Emulates the CSS media type and user preference media features.</summary>
    public Task EmulateMediaAsync(EmulateMediaOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_emulation)
        {
            _media = options.Media ?? _media;
            _colorScheme = options.ColorScheme ?? _colorScheme;
            _reducedMotion = options.ReducedMotion ?? _reducedMotion;
            _forcedColors = options.ForcedColors ?? _forcedColors;
        }

        return BroadcastAsync(
            (session, _) => session.SendAsync("Emulation.setEmulatedMedia", MediaParameters(), cancellationToken), workers: false);
    }

    /// <summary>
    /// Headers sent with every request of this page, in addition to those of the context. A later call replaces them.
    /// </summary>
    public Task SetExtraHttpHeadersAsync(IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(headers);
        lock (_emulation)
        {
            _extraHeaders = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        }

        return ApplyExtraHeadersAsync(cancellationToken);
    }

    /// <summary>Resizes the viewport.</summary>
    public Task SetViewportSizeAsync(ViewportSize size, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(size);
        lock (_emulation)
        {
            _viewport = size;
        }

        return Session.SendAsync("Emulation.setDeviceMetricsOverride", MetricsParameters(size), cancellationToken);
    }

    /// <summary>Applies latency, throughput or offline simulation to this page's requests.</summary>
    public Task EmulateNetworkConditionsAsync(NetworkConditions conditions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        lock (_emulation)
        {
            _networkConditions = conditions;
        }

        return ApplyNetworkConditionsAsync(cancellationToken);
    }

    /// <summary>Slows the CPU down by <paramref name="rate"/> (4 = four times slower). 1 disables throttling.</summary>
    public Task SetCpuThrottlingRateAsync(double rate, CancellationToken cancellationToken = default)
    {
        if (rate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), "The throttling rate must be at least 1.");
        }

        lock (_emulation)
        {
            _cpuRate = rate;
        }

        return BroadcastAsync(
            (session, _) => session.SendAsync("Emulation.setCPUThrottlingRate", new { rate }, cancellationToken), workers: false);
    }

    internal Task SetTouchEmulationAsync(int maxTouchPoints, CancellationToken cancellationToken)
    {
        lock (_emulation)
        {
            _touchPoints = maxTouchPoints;
        }

        return BroadcastAsync(
            (session, _) => session.SendAsync("Emulation.setTouchEmulationEnabled", TouchParameters(maxTouchPoints), cancellationToken),
            workers: false);
    }

    /// <summary>The page's own position, or null to fall back to the context's.</summary>
    internal Task SetPageGeolocationAsync(Geolocation? geolocation, CancellationToken cancellationToken)
    {
        lock (_emulation)
        {
            _geolocation = geolocation;
        }

        return ApplyGeolocationAsync(cancellationToken);
    }

    internal Task SetOrientationAsync(object? orientation, CancellationToken cancellationToken)
    {
        lock (_emulation)
        {
            _orientation = orientation;
        }

        return BroadcastAsync(
            (session, _) => orientation is null
                ? session.SendAsync("DeviceOrientation.clearDeviceOrientationOverride", null, cancellationToken)
                : session.SendAsync("DeviceOrientation.setDeviceOrientationOverride", orientation, cancellationToken),
            workers: false);
    }

    internal Task SetSensorAsync(SensorType type, object enable, CancellationToken cancellationToken)
    {
        lock (_emulation)
        {
            _sensors[type] = new SensorOverride(enable, null);
        }

        return BroadcastAsync(
            (session, _) => session.SendAsync("Emulation.setSensorOverrideEnabled", enable, cancellationToken), workers: false);
    }

    internal Task RemoveSensorAsync(SensorType type, object disable, CancellationToken cancellationToken)
    {
        lock (_emulation)
        {
            _sensors.Remove(type);
        }

        return BroadcastAsync(
            (session, _) => session.SendAsync("Emulation.setSensorOverrideEnabled", disable, cancellationToken), workers: false);
    }

    internal Task SetSensorReadingCoreAsync(SensorType type, object reading, CancellationToken cancellationToken)
    {
        lock (_emulation)
        {
            if (_sensors.TryGetValue(type, out var sensor))
            {
                _sensors[type] = sensor with { Reading = reading };
            }
        }

        return BroadcastAsync(
            (session, _) => session.SendAsync("Emulation.setSensorOverrideReadings", reading, cancellationToken), workers: false);
    }

    // ----- Context-wide changes -----

    internal Task ApplyExtraHeadersAsync(CancellationToken cancellationToken) =>
        BroadcastAsync(
            (session, _) => session.SendAsync("Network.setExtraHTTPHeaders", new { headers = ExtraHeaders() }, cancellationToken),
            workers: true);

    internal Task ApplyNetworkConditionsAsync(CancellationToken cancellationToken) =>
        BroadcastAsync(
            async (session, _) =>
            {
                await session.SendAsync("Network.enable", null, cancellationToken).ConfigureAwait(false);
                await session.SendAsync("Network.emulateNetworkConditions", ConditionParameters(), cancellationToken).ConfigureAwait(false);
            },
            // Workers have no such command; they follow their frame.
            workers: false);

    internal Task ApplyGeolocationAsync(CancellationToken cancellationToken) =>
        BroadcastAsync(
            (session, _) => EffectiveGeolocation() is { } position
                ? session.SendAsync("Emulation.setGeolocationOverride", GeolocationParameters(position), cancellationToken)
                : session.SendAsync("Emulation.clearGeolocationOverride", null, cancellationToken),
            workers: false);

    // ----- Applying -----

    private void InitializeEmulation(BrowserNewContextOptions options)
    {
        lock (_emulation)
        {
            _viewport = options.ViewportSize;
            _media = options.Media;
            _colorScheme = options.ColorScheme;
            _reducedMotion = options.ReducedMotion;
            _forcedColors = options.ForcedColors;
        }
    }

    /// <summary>
    /// Sends every setting in force to a new session, without waiting in between: a paused target must have them all
    /// before it is resumed. Frames and workers ignore what they do not support.
    /// </summary>
    private List<Task> ApplyEmulation(CdpSession session, TargetKind kind, CancellationToken cancellationToken)
    {
        var tasks = new List<Task>();
        void Send(string method, object? parameters)
        {
            var sent = session.SendAsync(method, parameters, cancellationToken);
            tasks.Add(Optional(sent, method, kind));
        }

        var options = _options;
        if (options is null)
        {
            return tasks;
        }

        if (kind == TargetKind.Page && options.BypassCSP)
        {
            Send("Page.setBypassCSP", new { enabled = true });
        }

        if (kind != TargetKind.Worker && options.ServiceWorkers == ServiceWorkerPolicy.Block)
        {
            Send("Network.setBypassServiceWorker", new { bypass = true });
        }

        if (kind != TargetKind.Worker)
        {
            ApplyScripts(session, Send);
        }

        if (options.UserAgent is not null || options.Locale is not null)
        {
            Send("Emulation.setUserAgentOverride", Context.UserAgentParameters());
        }

        if (options.Locale is { } locale)
        {
            Send("Emulation.setLocaleOverride", new { locale });
        }

        if (options.TimezoneId is { } timezoneId)
        {
            Send("Emulation.setTimezoneOverride", new { timezoneId });
        }

        var headers = ExtraHeaders();
        if (headers.Count > 0)
        {
            Send("Network.setExtraHTTPHeaders", new { headers });
        }

        if (kind == TargetKind.Worker)
        {
            return tasks;
        }

        lock (_emulation)
        {
            if (_media != Media.NoOverride || _colorScheme != ColorScheme.NoOverride
                || _reducedMotion != ReducedMotion.NoOverride || _forcedColors != ForcedColors.NoOverride)
            {
                Send("Emulation.setEmulatedMedia", MediaParameters());
            }

            // Only the top-level target has a viewport; frames take its scale factor from it.
            if (kind == TargetKind.Page && _viewport is { } viewport)
            {
                Send("Emulation.setDeviceMetricsOverride", MetricsParameters(viewport));
            }

            if (_touchPoints is not null || options.HasTouch)
            {
                Send("Emulation.setTouchEmulationEnabled", TouchParameters(_touchPoints ?? 5));
            }

            if (_networkConditions is not null || Context.IsOffline)
            {
                Send("Network.emulateNetworkConditions", ConditionParameters());
            }

            if (_cpuRate is { } rate)
            {
                Send("Emulation.setCPUThrottlingRate", new { rate });
            }

            if (EffectiveGeolocation() is { } position)
            {
                Send("Emulation.setGeolocationOverride", GeolocationParameters(position));
            }

            if (_orientation is { } orientation)
            {
                Send("DeviceOrientation.setDeviceOrientationOverride", orientation);
            }

            foreach (var sensor in _sensors.Values)
            {
                Send("Emulation.setSensorOverrideEnabled", sensor.Enable);
                if (sensor.Reading is { } reading)
                {
                    Send("Emulation.setSensorOverrideReadings", reading);
                }
            }
        }

        if (!options.JavaScriptEnabled)
        {
            Send("Emulation.setScriptExecutionDisabled", new { value = true });
        }

        if (options.IgnoreHttpsErrors)
        {
            Send("Security.setIgnoreCertificateErrors", new { ignore = true });
        }

        return tasks;
    }

    private static async Task Optional(Task sent, string method, TargetKind kind)
    {
        try
        {
            await sent.ConfigureAwait(false);
        }
        catch (CdpException ex) when (kind != TargetKind.Page || IsAlreadyInEffect(ex))
        {
        }
    }

    // Locale and time zone belong to the renderer process, which pages of a context can share.
    private static bool IsAlreadyInEffect(CdpException exception) =>
        exception.Message.Contains("override is already in effect", StringComparison.Ordinal);

    /// <summary>Runs a command on the page's session and then on those of its frames and, if wanted, workers.</summary>
    private async Task BroadcastAsync(Func<CdpSession, TargetKind, Task> send, bool workers)
    {
        await send(Session, TargetKind.Page).ConfigureAwait(false);

        ChildTarget[] children;
        lock (_targets)
        {
            children = _children.Values.Where(c => workers || c.Worker is null).ToArray();
        }

        foreach (var child in children)
        {
            try
            {
                await send(child.Session, child.Worker is null ? TargetKind.Frame : TargetKind.Worker).ConfigureAwait(false);
            }
            catch (WebwrightException)
            {
                // The target went away or does not support the command.
            }
        }
    }

    private Dictionary<string, string> ExtraHeaders()
    {
        var headers = Context.ExtraHttpHeaders();
        lock (_emulation)
        {
            foreach (var (name, value) in _extraHeaders ?? [])
            {
                headers[name] = value;
            }
        }

        return headers;
    }

    private Geolocation? EffectiveGeolocation()
    {
        lock (_emulation)
        {
            return _geolocation ?? Context.Geolocation;
        }
    }

    private object ConditionParameters()
    {
        lock (_emulation)
        {
            var conditions = _networkConditions;
            return new
            {
                offline = Context.IsOffline || conditions?.Offline == true,
                latency = conditions?.LatencyMs ?? 0,
                downloadThroughput = conditions?.DownloadBytesPerSecond ?? -1,
                uploadThroughput = conditions?.UploadBytesPerSecond ?? -1,
            };
        }
    }

    private object MediaParameters()
    {
        lock (_emulation)
        {
            return new
            {
                media = _media switch { Media.Screen => "screen", Media.Print => "print", _ => string.Empty },
                features = new[]
                {
                    new
                    {
                        name = "prefers-contrast",
                        value = _options?.Contrast switch
                        {
                            Contrast.More => "more",
                            Contrast.Less => "less",
                            Contrast.NoPreference => "no-preference",
                            _ => string.Empty,
                        },
                    },
                    new
                    {
                        name = "prefers-color-scheme",
                        value = _colorScheme switch
                        {
                            ColorScheme.Light => "light",
                            ColorScheme.Dark => "dark",
                            ColorScheme.NoPreference => "no-preference",
                            _ => string.Empty,
                        },
                    },
                    new
                    {
                        name = "prefers-reduced-motion",
                        value = _reducedMotion switch
                        {
                            ReducedMotion.Reduce => "reduce",
                            ReducedMotion.NoPreference => "no-preference",
                            _ => string.Empty,
                        },
                    },
                    new
                    {
                        name = "forced-colors",
                        value = _forcedColors switch
                        {
                            ForcedColors.Active => "active",
                            ForcedColors.None => "none",
                            _ => string.Empty,
                        },
                    },
                },
            };
        }
    }

    private object MetricsParameters(ViewportSize viewport)
    {
        var screen = _options?.ScreenSize ?? viewport;
        var mobile = _options?.IsMobile == true;
        return new
        {
            width = viewport.Width,
            height = viewport.Height,
            deviceScaleFactor = _options?.DeviceScaleFactor ?? 1,
            mobile,
            screenWidth = screen.Width,
            screenHeight = screen.Height,
            screenOrientation = !mobile ? null : screen.Width > screen.Height
                ? new { type = "landscapePrimary", angle = 90 }
                : new { type = "portraitPrimary", angle = 0 },
        };
    }

    private static object TouchParameters(int maxTouchPoints) =>
        maxTouchPoints > 0 ? new { enabled = true, maxTouchPoints } : new { enabled = false };

    private static object GeolocationParameters(Geolocation position) =>
        new { latitude = position.Latitude, longitude = position.Longitude, accuracy = position.Accuracy };

    private sealed record SensorOverride(object Enable, object? Reading);
}
