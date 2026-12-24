using System.IO.Compression;

namespace TNagy.Webwright.Internal;

/// <summary>
/// Extracts a zip archive keeping Unix permissions and symbolic links (which <see cref="ZipFile"/> does not),
/// and refusing any entry or link that would reach outside the destination.
/// </summary>
internal static class ZipExtractor
{
    private const int FileTypeMask = 0xF000;
    private const int SymbolicLink = 0xA000;

    public static void Extract(string archivePath, string destination, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var files = new List<(ZipArchiveEntry Entry, string Name)>();
        var directories = new List<string>();
        var links = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in archive.Entries)
        {
            var parts = entry.FullName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (entry.FullName.StartsWith('/') || entry.FullName.StartsWith('\\') || parts.Any(p => p is "." or ".." || p.Contains(':')))
            {
                throw new InvalidDataException($"The archive entry \"{entry.FullName}\" points outside the destination.");
            }

            var name = string.Join('/', parts);
            if (name.Length == 0)
            {
                continue;
            }

            if (((entry.ExternalAttributes >> 16) & FileTypeMask) == SymbolicLink)
            {
                using var reader = new StreamReader(entry.Open());
                links[name] = reader.ReadToEnd();
            }
            else if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                directories.Add(name);
            }
            else
            {
                files.Add((entry, name));
            }
        }

        // Validate everything before writing anything.
        foreach (var name in files.Select(f => f.Name).Concat(directories).Concat(links.Keys))
        {
            for (var slash = name.LastIndexOf('/'); slash > 0; slash = name.LastIndexOf('/', slash - 1))
            {
                if (links.Keys.Contains(name[..slash], StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"The archive entry \"{name}\" is placed through a symbolic link.");
                }
            }
        }

        // Some file systems ignore case and Unicode form. Links are kept unambiguous so that the check below
        // resolves them exactly as the file system will.
        var linkNames = new HashSet<string>(links.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, target) in links)
        {
            if (!System.Text.Ascii.IsValid(name) || !System.Text.Ascii.IsValid(target))
            {
                throw new InvalidDataException($"The symbolic link \"{name}\" has a non-ASCII name or target.");
            }

            EnsureLinkStaysInside(name, target, links, linkNames);
        }

        // Backstop for names the operating system rewrites, such as trailing dots and spaces on Windows.
        var rootPrefix = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        foreach (var name in files.Select(f => f.Name).Concat(directories).Concat(links.Keys))
        {
            if (!Path.GetFullPath(Path.Combine(destination, name)).StartsWith(rootPrefix, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"The archive entry \"{name}\" points outside the destination.");
            }
        }

        Directory.CreateDirectory(destination);
        foreach (var name in directories)
        {
            Directory.CreateDirectory(Path.Combine(destination, name));
        }

        foreach (var (entry, name) in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);

            var mode = (entry.ExternalAttributes >> 16) & 0x1FF;
            if (!OperatingSystem.IsWindows() && mode != 0)
            {
                File.SetUnixFileMode(path, (UnixFileMode)mode | UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        // Links come last so that no file is ever written through one.
        foreach (var (name, target) in links)
        {
            var path = Path.Combine(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.CreateSymbolicLink(path, target);
        }
    }

    /// <summary>Follows a link the way the file system would, through other links, and fails if it ever leaves the root.</summary>
    private static void EnsureLinkStaysInside(string name, string target, Dictionary<string, string> links, HashSet<string> linkNames)
    {
        var current = name.Split('/').SkipLast(1).ToList();
        var pending = new Stack<string>();
        var followed = 0;

        void Push(string path)
        {
            if (path.Length == 0 || path.StartsWith('/') || path.StartsWith('\\') || path.Contains(':'))
            {
                throw new InvalidDataException($"The symbolic link \"{name}\" has a target outside the destination.");
            }

            foreach (var part in path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Reverse())
            {
                pending.Push(part);
            }
        }

        Push(target);
        while (pending.Count > 0)
        {
            var part = pending.Pop();
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (current.Count == 0)
                {
                    throw new InvalidDataException($"The symbolic link \"{name}\" leads outside the destination.");
                }

                current.RemoveAt(current.Count - 1);
                continue;
            }

            current.Add(part);
            var reached = string.Join('/', current);
            if (linkNames.TryGetValue(reached, out var linkName))
            {
                if (linkName != reached || !links.TryGetValue(linkName, out var next))
                {
                    throw new InvalidDataException($"The symbolic link \"{name}\" refers to another link in different case.");
                }

                if (++followed > 32)
                {
                    throw new InvalidDataException($"The symbolic link \"{name}\" loops.");
                }

                current.RemoveAt(current.Count - 1);
                Push(next);
            }
        }
    }
}
