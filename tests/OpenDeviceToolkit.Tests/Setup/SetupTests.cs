using System.IO.Compression;
using System.Text;
using OpenDeviceToolkit.Setup;

namespace OpenDeviceToolkit.Tests.Setup;

public class SetupOptionsTests
{
    [Fact]
    public void Parse_ReadsEveryDocumentedOption()
    {
        var options = SetupOptions.Parse(new[]
        {
            "--silent", "--yes", "--uninstall", "--purge", "--no-model", "--no-path",
            "--no-shortcuts", "--launch", "--dir", "/tmp/odt", "--source", "/tmp/p.zip",
            "--model", "base.en"
        });

        Assert.True(options.Silent);
        Assert.True(options.AssumeYes);
        Assert.True(options.Uninstall);
        Assert.True(options.Purge);
        Assert.True(options.NoModel);
        Assert.True(options.NoPath);
        Assert.True(options.NoShortcuts);
        Assert.True(options.Launch);
        Assert.Equal("/tmp/odt", options.Directory);
        Assert.Equal("/tmp/p.zip", options.Source);
        Assert.Equal("base.en", options.Model);
    }

    [Fact]
    public void Parse_AcceptsEqualsForm()
    {
        var options = SetupOptions.Parse(new[] { "--dir=/opt/odt", "--model=tiny.en" });
        Assert.Equal("/opt/odt", options.Directory);
        Assert.Equal("tiny.en", options.Model);
    }

    [Fact]
    public void Parse_UnknownOptionThrows()
    {
        Assert.Throws<SetupUsageException>(() => SetupOptions.Parse(new[] { "--frobnicate" }));
    }

    [Fact]
    public void Parse_MissingValueThrows()
    {
        Assert.Throws<SetupUsageException>(() => SetupOptions.Parse(new[] { "--dir" }));
        Assert.Throws<SetupUsageException>(() => SetupOptions.Parse(new[] { "--source", "--silent" }));
    }

    [Fact]
    public void Parse_NoArgumentsKeepsDefaults()
    {
        var options = SetupOptions.Parse(Array.Empty<string>());
        Assert.False(options.Silent);
        Assert.False(options.Uninstall);
        Assert.Null(options.Directory);
    }
}

public class InstallLayoutTests
{
    [Fact]
    public void CurrentPlatformId_IsPlatformDashArchitecture()
    {
        var id = InstallLayout.CurrentPlatformId;
        Assert.Contains("-", id);
        Assert.True(id.StartsWith("linux-", StringComparison.Ordinal) || id.StartsWith("windows-", StringComparison.Ordinal) || id.StartsWith("macos-", StringComparison.Ordinal));
    }

    [Fact]
    public void CliExecutable_LivesInTheCliFolder()
    {
        var path = InstallLayout.CliExecutable(Path.Combine("root", "odt"));
        Assert.Equal(InstallLayout.CliFolderName, Path.GetFileName(Path.GetDirectoryName(path)));
        Assert.Equal(OperatingSystem.IsWindows() ? "odt.exe" : "odt", Path.GetFileName(path));
    }

    [Fact]
    public void DefaultInstallDirectory_IsUnderTheUserProfile()
    {
        var directory = InstallLayout.DefaultInstallDirectory;
        Assert.True(Path.IsPathRooted(directory));
        Assert.StartsWith(InstallLayout.HomeDirectory, directory, StringComparison.Ordinal);
    }

    [Fact]
    public void SetupExecutableName_MatchesThePlatform()
    {
        Assert.Equal(OperatingSystem.IsWindows() ? "OpenDeviceToolkitSetup.exe" : "OpenDeviceToolkitSetup", InstallLayout.SetupExecutableName);
    }
}

public class PayloadManifestTests
{
    [Fact]
    public void Parse_ReadsAFullManifest()
    {
        var manifest = PayloadManifest.Parse("""
            {"version":"0.9.0","platform":"linux-x64","built":"2026-12-07T00:00:00Z"}
            """);

        Assert.NotNull(manifest);
        Assert.Equal("0.9.0", manifest!.Version);
        Assert.Equal("linux-x64", manifest.Platform);
    }

    [Fact]
    public void MatchesCurrentPlatform_RejectsAnotherPlatform()
    {
        var manifest = new PayloadManifest { Platform = "windows-x64" };
        Assert.False(manifest.MatchesCurrentPlatform(out var reason));
        Assert.Contains("payload is for", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MatchesCurrentPlatform_AcceptsTheCurrentOne()
    {
        var manifest = new PayloadManifest { Platform = InstallLayout.CurrentPlatformId };
        Assert.True(manifest.MatchesCurrentPlatform(out var reason));
        Assert.Empty(reason);
    }

    [Fact]
    public void Parse_ReturnsNullForBrokenJson()
    {
        Assert.Null(PayloadManifest.Parse("{not json"));
    }
}

public class PayloadArchiveTests
{
    private static MemoryStream CreateZip(params (string Name, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void ExtractZip_WritesEveryEntry()
    {
        var target = Path.Combine(Path.GetTempPath(), "odt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var zip = CreateZip(("manifest.json", "{}"), ("cli/odt", "binary"));
            PayloadArchive.ExtractZip(zip, target);

            Assert.True(File.Exists(Path.Combine(target, "manifest.json")));
            Assert.True(File.Exists(Path.Combine(target, "cli", "odt")));
        }
        finally
        {
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public void ExtractZip_RejectsPathTraversal()
    {
        var target = Path.Combine(Path.GetTempPath(), "odt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var zip = CreateZip(("../escaped.txt", "no"));
            Assert.Throws<InvalidDataException>(() => PayloadArchive.ExtractZip(zip, target));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(target)!, "escaped.txt")));
        }
        finally
        {
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public void ReadManifest_ReturnsNullWhenAbsent()
    {
        using var zip = CreateZip(("cli/odt", "binary"));
        Assert.Null(PayloadArchive.ReadManifest(zip));
    }

    [Fact]
    public void ReadManifest_ParsesTheManifestEntry()
    {
        using var zip = CreateZip(("manifest.json", """{"version":"9.9.9","platform":"linux-x64"}"""));
        var manifest = PayloadArchive.ReadManifest(zip);
        Assert.NotNull(manifest);
        Assert.Equal("9.9.9", manifest!.Version);
    }
}

public class PathListTests
{
    [Fact]
    public void Add_AppendsOnce()
    {
        var separator = Path.PathSeparator;
        var first = PathList.Add("/a", "/b");
        Assert.Equal($"/a{separator}/b", first);

        var second = PathList.Add(first, "/b");
        Assert.Equal(first, second);
    }

    [Fact]
    public void Add_HandlesAnEmptyList()
    {
        Assert.Equal("/only", PathList.Add(string.Empty, "/only"));
        Assert.Equal("/only", PathList.Add(null, "/only"));
    }

    [Fact]
    public void Contains_CanIgnoreCase()
    {
        var list = string.Join(Path.PathSeparator, "/tools", "/odt");
        Assert.True(PathList.Contains(list, "/ODT", caseInsensitive: true));
        Assert.False(PathList.Contains(list, "/ODT", caseInsensitive: false));
    }

    [Fact]
    public void Remove_DropsOnlyTheMatchingEntry()
    {
        var separator = Path.PathSeparator;
        var list = string.Join(separator, "/a", "/b", "/c");
        Assert.Equal(string.Join(separator, "/a", "/c"), PathList.Remove(list, "/b"));
    }

    [Fact]
    public void Remove_IsSafeWhenTheEntryIsAbsent()
    {
        Assert.Equal("/a", PathList.Remove("/a", "/missing"));
        Assert.Equal(string.Empty, PathList.Remove(null, "/a"));
    }
}
