using System.Runtime.InteropServices;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Release channel of Chrome for Testing.</summary>
public enum ChromeReleaseChannel
{
    Stable,
    Beta,
    Dev,
    Canary,
}

/// <summary>What <see cref="ChromeInstaller"/> is currently doing.</summary>
public enum ChromeInstallStage
{
    Downloading,
    Extracting,
}

/// <summary>Progress of a Chrome download. Byte counts are zero while extracting.</summary>
public sealed record ChromeInstallProgress(ChromeInstallStage Stage, long BytesReceived, long? TotalBytes)
{
    /// <summary>Downloaded share from 0 to 1, or null when the size is unknown or nothing is being downloaded.</summary>
    public double? Fraction => Stage == ChromeInstallStage.Downloading && TotalBytes > 0 ? (double)BytesReceived / TotalBytes.Value : null;
}

/// <summary>Options for <see cref="ChromeInstaller"/>.</summary>
public sealed class ChromeInstallerOptions
{
    /// <summary>
    /// Where downloads are kept. Defaults to <see cref="ChromeInstaller.DefaultCacheDirectory"/>. With another directory,
    /// pass the returned path as <see cref="BrowserTypeLaunchOptions.ExecutablePath"/>; LaunchAsync only searches the default.
    /// </summary>
    public string? CacheDirectory { get; set; }

    /// <summary>Channel to download. LaunchAsync finds only Stable downloads on its own.</summary>
    public ChromeReleaseChannel Channel { get; set; } = ChromeReleaseChannel.Stable;

    /// <summary>
    /// Accept WEBWRIGHT_CHROME or an installed Chrome/Chromium instead of downloading (Stable channel only).
    /// Set to false to always use Chrome for Testing.
    /// </summary>
    public bool UseInstalledChrome { get; set; } = true;

    /// <summary>The Chrome for Testing version list. Change it to use a mirror.</summary>
    public Uri VersionsUrl { get; set; } = new("https://googlechromelabs.github.io/chrome-for-testing/last-known-good-versions-with-downloads.json");
}

/// <summary>
/// Makes sure a Chrome is available, downloading Chrome for Testing into a per-user cache when none is installed.
/// Nothing is downloaded unless <see cref="EnsureInstalledAsync"/> is called; call it from a test setup method
/// such as MSTest's [AssemblyInitialize].
/// </summary>
public static class ChromeInstaller
{
    /// <summary>Environment variable overriding the download cache directory.</summary>
    internal const string CacheEnvironmentVariable = "WEBWRIGHT_CACHE";

    /// <summary>WEBWRIGHT_CACHE when set, otherwise a "TNagy.Webwright" folder in the user's cache directory.</summary>
    public static string DefaultCacheDirectory
    {
        get
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(CacheEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromEnvironment))
            {
                return Path.GetFullPath(fromEnvironment);
            }

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(home, "Library", "Caches", "TNagy.Webwright");
            }

            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TNagy.Webwright", "Cache");
            }

            var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            return Path.Combine(string.IsNullOrWhiteSpace(xdg) ? Path.Combine(home, ".cache") : xdg, "webwright");
        }
    }

    /// <summary>
    /// Returns the path of a usable Chrome: the installed one, else an earlier download, else a fresh download.
    /// Safe to call repeatedly and from several threads or processes at once. A cached download is not updated;
    /// delete the cache directory to get a newer version.
    /// </summary>
    /// <exception cref="WebwrightException">The platform has no build, or the download or extraction failed.</exception>
    public static async Task<string> EnsureInstalledAsync(
        ChromeInstallerOptions? options = null,
        IProgress<ChromeInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ChromeInstallerOptions();
        cancellationToken.ThrowIfCancellationRequested();

        if (options.UseInstalledChrome && options.Channel == ChromeReleaseChannel.Stable)
        {
            var installed = ChromeExecutable.FromEnvironment(ChromeExecutable.EnvironmentVariable)
                ?? ChromeExecutable.ChromeCandidatePaths().FirstOrDefault(File.Exists);
            if (installed is not null)
            {
                return installed;
            }
        }

        var platform = CurrentPlatform() ?? throw new WebwrightException(
            $"Google ships no Chrome for Testing build for {RuntimeInformation.OSDescription} on {RuntimeInformation.OSArchitecture}. Install a Chromium-based browser and set {ChromeExecutable.EnvironmentVariable}.");
        var cache = Path.GetFullPath(options.CacheDirectory ?? DefaultCacheDirectory);
        if (FindDownloaded(cache, options.Channel, platform) is { } cached)
        {
            return cached;
        }

        var root = Path.Combine(cache, "chrome");
        Directory.CreateDirectory(root);
        await using var installLock = await LockAsync(Path.Combine(root, ".lock"), cancellationToken).ConfigureAwait(false);

        // Another caller may have finished while this one waited for the lock.
        if (FindDownloaded(cache, options.Channel, platform) is { } justInstalled)
        {
            return justInstalled;
        }

        // Only the lock holder creates staging directories, so any present are left over from a killed process.
        foreach (var stale in Directory.EnumerateDirectories(root, ".staging-*"))
        {
            TryDelete(stale);
        }

        var staging = Path.Combine(root, ".staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpClient();
            var (version, url) = await FindReleaseAsync(http, options, platform, cancellationToken).ConfigureAwait(false);

            Directory.CreateDirectory(staging);
            var archive = Path.Combine(staging, "chrome.zip");
            await DownloadAsync(http, url, archive, progress, cancellationToken).ConfigureAwait(false);

            progress?.Report(new ChromeInstallProgress(ChromeInstallStage.Extracting, 0, null));
            var content = Path.Combine(staging, "content");
            await Task.Run(() => ZipExtractor.Extract(archive, content, cancellationToken), cancellationToken).ConfigureAwait(false);

            var relative = ExecutablePath(platform);
            var extracted = Path.Combine(content, relative);
            if (!File.Exists(extracted))
            {
                throw new WebwrightException($"The archive from {url} does not contain \"{relative}\".");
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(extracted, File.GetUnixFileMode(extracted) | UnixFileMode.UserExecute);
            }

            // The final directory appears in one rename, so it is either complete or absent.
            var destination = Path.Combine(root, DirectoryPrefix(options.Channel, platform) + version);
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, recursive: true);
            }

            Directory.Move(content, destination);
            return Path.Combine(destination, relative);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            throw new WebwrightException($"Could not install Chrome: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or UriFormatException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // A malformed version list, or the server did not answer in time.
            throw new WebwrightException($"Could not install Chrome: {ex.Message}", ex);
        }
        finally
        {
            TryDelete(staging);
        }
    }

    /// <summary>The newest complete download of a channel, or null.</summary>
    internal static string? FindDownloaded(string cacheDirectory, ChromeReleaseChannel channel, string platform)
    {
        var root = Path.Combine(cacheDirectory, "chrome");
        if (!Directory.Exists(root))
        {
            return null;
        }

        var prefix = DirectoryPrefix(channel, platform);
        return Directory.EnumerateDirectories(root, prefix + "*")
            .Select(directory => (
                Version: System.Version.TryParse(Path.GetFileName(directory)[prefix.Length..], out var version) ? version : null,
                Executable: Path.Combine(directory, ExecutablePath(platform))))
            .Where(candidate => candidate.Version is not null && File.Exists(candidate.Executable))
            .OrderByDescending(candidate => candidate.Version)
            .Select(candidate => candidate.Executable)
            .FirstOrDefault();
    }

    /// <summary>The Chrome for Testing platform name of this machine, or null when there cannot be a build for it.</summary>
    internal static string? CurrentPlatform()
    {
        var os = OperatingSystem.IsMacOS() ? OSPlatform.OSX
            : OperatingSystem.IsWindows() ? OSPlatform.Windows
            : OperatingSystem.IsLinux() ? OSPlatform.Linux
            : default(OSPlatform?);
        return os is null ? null : PlatformName(os.Value, RuntimeInformation.OSArchitecture, Environment.OSVersion.Version);
    }

    internal static string? PlatformName(OSPlatform os, Architecture architecture, System.Version osVersion)
    {
        if (os == OSPlatform.OSX)
        {
            return architecture switch { Architecture.Arm64 => "mac-arm64", Architecture.X64 => "mac-x64", _ => null };
        }

        if (os == OSPlatform.Windows)
        {
            return architecture switch
            {
                Architecture.X64 => "win64",
                Architecture.X86 => "win32",
                // There is no native build; Windows 11 (build 22000 and later) runs the x64 one in emulation.
                Architecture.Arm64 when osVersion.Build >= 22000 => "win64",
                _ => null,
            };
        }

        if (os == OSPlatform.Linux)
        {
            // Whether a linux-arm64 build exists is decided by the version list.
            return architecture switch { Architecture.X64 => "linux64", Architecture.Arm64 => "linux-arm64", _ => null };
        }

        return null;
    }

    /// <summary>Where the executable sits inside an extracted archive.</summary>
    internal static string ExecutablePath(string platform)
    {
        var folder = "chrome-" + platform;
        if (platform.StartsWith("mac", StringComparison.Ordinal))
        {
            return Path.Combine(folder, "Google Chrome for Testing.app", "Contents", "MacOS", "Google Chrome for Testing");
        }

        return Path.Combine(folder, platform.StartsWith("win", StringComparison.Ordinal) ? "chrome.exe" : "chrome");
    }

    private static string DirectoryPrefix(ChromeReleaseChannel channel, string platform) =>
        $"{channel.ToString().ToLowerInvariant()}-{platform}-";

    private static async Task<(string Version, Uri Url)> FindReleaseAsync(
        HttpClient http, ChromeInstallerOptions options, string platform, CancellationToken cancellationToken)
    {
        var json = await http.GetStringAsync(options.VersionsUrl, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("channels", out var channels)
            || !channels.TryGetProperty(options.Channel.ToString(), out var channel)
            || !channel.TryGetProperty("version", out var versionElement)
            || !channel.TryGetProperty("downloads", out var downloads)
            || !downloads.TryGetProperty("chrome", out var builds))
        {
            throw new WebwrightException($"{options.VersionsUrl} lists no {options.Channel} Chrome download.");
        }

        // The version becomes part of a directory name, so accept nothing but a version number.
        var version = versionElement.GetString();
        if (!System.Version.TryParse(version, out var parsed) || parsed.ToString() != version)
        {
            throw new WebwrightException($"{options.VersionsUrl} reports an invalid version \"{version}\".");
        }

        foreach (var build in builds.EnumerateArray())
        {
            if (build.GetProperty("platform").GetString() == platform)
            {
                var url = new Uri(build.GetProperty("url").GetString()!, UriKind.Absolute);
                if (url.Scheme != Uri.UriSchemeHttps && !(url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
                {
                    throw new WebwrightException($"Refusing to download Chrome over an insecure connection from {url}.");
                }

                return (version, url);
            }
        }

        throw new WebwrightException(
            $"Google ships no Chrome for Testing {options.Channel} build for \"{platform}\". Install a Chromium-based browser and set {ChromeExecutable.EnvironmentVariable}.");
    }

    private static async Task DownloadAsync(
        HttpClient http, Uri url, string file, IProgress<ChromeInstallProgress>? progress, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = File.Create(file);
        var buffer = new byte[81920];
        long received = 0;
        progress?.Report(new ChromeInstallProgress(ChromeInstallStage.Downloading, 0, total));
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            progress?.Report(new ChromeInstallProgress(ChromeInstallStage.Downloading, received, total));
        }

        if (total is not null && received != total)
        {
            throw new WebwrightException($"The download from {url} ended after {received} of {total} bytes.");
        }
    }

    /// <summary>Takes an exclusive file lock, which also excludes other processes.</summary>
    private static async Task<FileStream> LockAsync(string path, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when (ex.GetType() == typeof(IOException))
            {
                // Held by another caller.
                await Task.Delay(200, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Removed by a later install.
        }
    }
}
