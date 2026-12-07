using System.IO.Compression;

namespace OpenDeviceToolkit.Setup;

/// <summary>
/// Opens the payload the installer carries. Order of preference:
/// the built-in resource (normal release), an explicit --source, then a
/// payload.zip next to the executable (useful for development builds).
/// </summary>
public sealed class PayloadSource : IDisposable
{
    private readonly Stream? _embeddedStream;
    private readonly string? _zipPath;
    private readonly string? _directory;
    private bool _disposed;

    private PayloadSource(Stream? embeddedStream, string? zipPath, string? directory, string description, PayloadManifest? manifest)
    {
        _embeddedStream = embeddedStream;
        _zipPath = zipPath;
        _directory = directory;
        Description = description;
        Manifest = manifest;
    }

    public string Description { get; }
    public PayloadManifest? Manifest { get; }

    public static PayloadSource Open(string? explicitSource)
    {
        if (!string.IsNullOrWhiteSpace(explicitSource))
        {
            var full = Path.GetFullPath(explicitSource);

            if (Directory.Exists(full))
                return new PayloadSource(null, null, full, "payload directory " + full, PayloadManifest.ReadFromDirectory(full));

            if (File.Exists(full))
            {
                var stream = File.OpenRead(full);
                return new PayloadSource(stream, full, null, "payload archive " + full, PayloadArchive.ReadManifest(stream));
            }

            throw new FileNotFoundException($"Payload source not found: {full}");
        }

        var embedded = typeof(PayloadSource).Assembly.GetManifestResourceStream("payload.zip");
        if (embedded is not null)
            return new PayloadSource(embedded, null, null, "payload built into this installer", PayloadArchive.ReadManifest(embedded));

        var beside = Path.Combine(AppContext.BaseDirectory, "payload.zip");
        if (File.Exists(beside))
        {
            var stream = File.OpenRead(beside);
            return new PayloadSource(stream, beside, null, beside, PayloadArchive.ReadManifest(stream));
        }

        throw new InvalidOperationException(
            "This setup program has no built-in payload and found no payload.zip next to it. " +
            "Build it with scripts/build-installer.sh, or pass --source <payload.zip|directory>.");
    }

    public void ExtractTo(string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);

        if (_embeddedStream is not null)
        {
            _embeddedStream.Position = 0;
            PayloadArchive.ExtractZip(_embeddedStream, targetDirectory);
            return;
        }

        if (_zipPath is not null)
        {
            using var stream = File.OpenRead(_zipPath);
            PayloadArchive.ExtractZip(stream, targetDirectory);
            return;
        }

        if (_directory is not null)
        {
            PayloadArchive.CopyDirectory(_directory, targetDirectory);
            return;
        }

        throw new InvalidOperationException("There is no payload to extract.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _embeddedStream?.Dispose();
    }
}

/// <summary>Zip and directory extraction with a path-traversal guard.</summary>
public static class PayloadArchive
{
    public static PayloadManifest? ReadManifest(Stream zipStream)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.GetEntry("manifest.json");
        if (entry is null)
            return null;

        using var reader = new StreamReader(entry.Open());
        return PayloadManifest.Parse(reader.ReadToEnd());
    }

    public static void ExtractZip(Stream zipStream, string targetDirectory)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var root = Path.GetFullPath(targetDirectory);
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            if (name.Length == 0)
                continue;

            if (Path.IsPathRooted(name) || name.Contains(":", StringComparison.Ordinal)
                || name.Split('/').Any(part => part == ".."))
                throw new InvalidDataException("The payload contains an unsafe path: " + entry.FullName);

            var destination = Path.GetFullPath(Path.Combine(root, name));
            if (!destination.StartsWith(prefix, StringComparison.Ordinal) && destination != root)
                throw new InvalidDataException("The payload would write outside the install directory: " + entry.FullName);

            if (name.EndsWith("/", StringComparison.Ordinal))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            entry.ExtractToFile(destination, overwrite: true);
        }
    }

    public static void CopyDirectory(string sourceDirectory, string targetDirectory)
    {
        var source = Path.GetFullPath(sourceDirectory);
        Directory.CreateDirectory(targetDirectory);

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(targetDirectory, relative);
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            File.Copy(file, destination, overwrite: true);
        }
    }
}
