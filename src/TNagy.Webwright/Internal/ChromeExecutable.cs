namespace TNagy.Webwright.Internal;

/// <summary>Locates a Chrome, Chromium or Microsoft Edge executable on the current machine.</summary>
internal static class ChromeExecutable
{
    public const string EnvironmentVariable = "WEBWRIGHT_CHROME";
    public const string EdgeEnvironmentVariable = "WEBWRIGHT_EDGE";

    /// <summary>
    /// Resolves the executable: explicit path, then the channel's environment variable, then well-known install locations.
    /// Without a channel, or with "chrome", a Chrome downloaded by <see cref="ChromeInstaller"/> is found too.
    /// </summary>
    public static string Resolve(string? explicitPath, string? channel = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            if (File.Exists(explicitPath))
            {
                return explicitPath;
            }

            throw new BrowserNotFoundException($"No browser executable exists at \"{explicitPath}\".");
        }

        var edge = channel switch
        {
            null or "" or "chrome" => false,
            "msedge" or "msedge-beta" or "msedge-dev" or "msedge-canary" => true,
            _ => throw new WebwrightException(
                $"Unknown browser channel \"{channel}\". Use \"chrome\", \"msedge\", \"msedge-beta\", \"msedge-dev\" or \"msedge-canary\"."),
        };

        var fromEnvironment = FromEnvironment(edge ? EdgeEnvironmentVariable : EnvironmentVariable);
        if (fromEnvironment is not null)
        {
            return fromEnvironment;
        }

        if (edge)
        {
            return EdgeCandidatePaths(channel!).FirstOrDefault(File.Exists) ?? throw new BrowserNotFoundException(
                $"Microsoft Edge (channel \"{channel}\") was not found. Install it, or set LaunchOptions.ExecutablePath or the {EdgeEnvironmentVariable} environment variable.");
        }

        var found = channel == "chrome"
            ? ChromeCandidatePaths().FirstOrDefault(File.Exists) ?? FindDownloaded()
            : TryFind();
        return found ?? throw new BrowserNotFoundException(
            $"No Chrome or Chromium executable was found. Install Google Chrome, call ChromeInstaller.EnsureInstalledAsync, or set LaunchOptions.ExecutablePath or the {EnvironmentVariable} environment variable.");
    }

    /// <summary>Returns the path named by an environment variable, null when it is unset; throws when the file is missing.</summary>
    public static string? FromEnvironment(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return File.Exists(value)
            ? value
            : throw new BrowserNotFoundException($"{variable} is set to \"{value}\", but that file does not exist.");
    }

    /// <summary>Returns the first installed or downloaded candidate, or null.</summary>
    public static string? TryFind() => TryFind(File.Exists, ChromeInstaller.DefaultCacheDirectory);

    /// <summary>
    /// Installed Chrome/Chromium wins, then a downloaded Chrome, then other Chromium-based browsers.
    /// The download comes before Edge so that it is used on machines where only Edge is preinstalled.
    /// </summary>
    internal static string? TryFind(Func<string, bool> exists, string cacheDirectory) =>
        ChromeCandidatePaths().FirstOrDefault(exists)
        ?? FindDownloaded(cacheDirectory)
        ?? OtherCandidatePaths().FirstOrDefault(exists);

    /// <summary>All install locations searched.</summary>
    public static IEnumerable<string> CandidatePaths() => ChromeCandidatePaths().Concat(OtherCandidatePaths());

    /// <summary>Whether the executable is Microsoft Edge, judged by its file name.</summary>
    public static bool IsEdge(string executable)
    {
        var name = Path.GetFileName(executable);
        return name.StartsWith("msedge", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("microsoft-edge", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindDownloaded() => FindDownloaded(ChromeInstaller.DefaultCacheDirectory);

    private static string? FindDownloaded(string cacheDirectory) =>
        ChromeInstaller.CurrentPlatform() is { } platform
            ? ChromeInstaller.FindDownloaded(cacheDirectory, ChromeReleaseChannel.Stable, platform)
            : null;

    /// <summary>Install locations of Google Chrome and Chromium, in priority order.</summary>
    public static IEnumerable<string> ChromeCandidatePaths()
    {
        if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";
            yield return "/Applications/Chromium.app/Contents/MacOS/Chromium";
        }
        else if (OperatingSystem.IsWindows())
        {
            foreach (var root in WindowsRoots())
            {
                yield return Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe");
            }
        }
        else
        {
            yield return "/usr/bin/google-chrome";
            yield return "/usr/bin/google-chrome-stable";
            yield return "/usr/bin/chromium";
            yield return "/usr/bin/chromium-browser";
            yield return "/snap/bin/chromium";
        }

        var names = OperatingSystem.IsWindows()
            ? new[] { "chrome.exe" }
            : new[] { "google-chrome", "chromium", "chromium-browser", "chrome" };
        foreach (var candidate in OnPath(names))
        {
            yield return candidate;
        }
    }

    /// <summary>Install locations of a Microsoft Edge channel: "msedge", "msedge-beta", "msedge-dev" or "msedge-canary".</summary>
    public static IEnumerable<string> EdgeCandidatePaths(string channel)
    {
        var suffix = channel switch
        {
            "msedge-beta" => "Beta",
            "msedge-dev" => "Dev",
            "msedge-canary" => "Canary",
            _ => null,
        };

        if (OperatingSystem.IsMacOS())
        {
            var app = suffix is null ? "Microsoft Edge" : $"Microsoft Edge {suffix}";
            var relative = $"{app}.app/Contents/MacOS/{app}";
            yield return Path.Combine("/Applications", relative);
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", relative);
        }
        else if (OperatingSystem.IsWindows())
        {
            // Canary installs side by side under "Edge SxS".
            var folder = suffix switch { null => "Edge", "Canary" => "Edge SxS", _ => $"Edge {suffix}" };
            foreach (var root in WindowsRoots())
            {
                yield return Path.Combine(root, "Microsoft", folder, "Application", "msedge.exe");
            }
        }
        else if (suffix != "Canary")
        {
            // Microsoft ships no Canary build for Linux.
            var lower = suffix is null ? string.Empty : "-" + suffix.ToLowerInvariant();
            yield return $"/usr/bin/microsoft-edge{lower}";
            if (suffix is null)
            {
                yield return "/usr/bin/microsoft-edge-stable";
            }

            yield return $"/opt/microsoft/msedge{lower}/msedge";
            foreach (var candidate in OnPath(suffix is null ? ["microsoft-edge", "msedge"] : [$"microsoft-edge{lower}"]))
            {
                yield return candidate;
            }
        }
    }

    /// <summary>Chromium-based browsers used when neither Chrome nor Chromium is present.</summary>
    private static IEnumerable<string> OtherCandidatePaths()
    {
        foreach (var candidate in EdgeCandidatePaths("msedge"))
        {
            yield return candidate;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser";
        }

        foreach (var candidate in OnPath(OperatingSystem.IsWindows() ? ["msedge.exe"] : ["msedge"]))
        {
            yield return candidate;
        }
    }

    private static IEnumerable<string> WindowsRoots()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    }

    private static IEnumerable<string> OnPath(string[] names)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                yield return Path.Combine(directory, name);
            }
        }
    }
}
