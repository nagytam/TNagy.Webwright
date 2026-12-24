namespace Sharpwright.Internal;

/// <summary>Locates a Chrome or Chromium executable on the current machine.</summary>
internal static class ChromeExecutable
{
    public const string EnvironmentVariable = "SHARPWRIGHT_CHROME";

    /// <summary>Resolves the executable: explicit path, then SHARPWRIGHT_CHROME, then well-known install locations.</summary>
    public static string Resolve(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            if (File.Exists(explicitPath))
            {
                return explicitPath;
            }

            throw new BrowserNotFoundException($"No browser executable exists at \"{explicitPath}\".");
        }

        var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            if (File.Exists(fromEnvironment))
            {
                return fromEnvironment;
            }

            throw new BrowserNotFoundException($"{EnvironmentVariable} is set to \"{fromEnvironment}\", but that file does not exist.");
        }

        return TryFind() ?? throw new BrowserNotFoundException(
            "No Chrome or Chromium executable was found. Install Google Chrome, or set LaunchOptions.ExecutablePath or the SHARPWRIGHT_CHROME environment variable.");
    }

    /// <summary>Returns the first installed candidate, or null.</summary>
    public static string? TryFind() => CandidatePaths().FirstOrDefault(File.Exists);

    /// <summary>All locations searched, in priority order.</summary>
    public static IEnumerable<string> CandidatePaths()
    {
        if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome";
            yield return "/Applications/Chromium.app/Contents/MacOS/Chromium";
            yield return "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge";
            yield return "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser";
        }
        else if (OperatingSystem.IsWindows())
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(programFiles, "Google", "Chrome", "Application", "chrome.exe");
            yield return Path.Combine(programFilesX86, "Google", "Chrome", "Application", "chrome.exe");
            yield return Path.Combine(localAppData, "Google", "Chrome", "Application", "chrome.exe");
            yield return Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe");
            yield return Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe");
        }
        else
        {
            yield return "/usr/bin/google-chrome";
            yield return "/usr/bin/google-chrome-stable";
            yield return "/usr/bin/chromium";
            yield return "/usr/bin/chromium-browser";
            yield return "/snap/bin/chromium";
            yield return "/usr/bin/microsoft-edge";
        }

        var names = OperatingSystem.IsWindows()
            ? new[] { "chrome.exe", "msedge.exe" }
            : new[] { "google-chrome", "chromium", "chromium-browser", "chrome", "msedge" };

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
