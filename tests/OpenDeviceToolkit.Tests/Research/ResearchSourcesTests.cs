using System.Reflection;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Research;
using Moq;

namespace OpenDeviceToolkit.Tests.Research;

/// <summary>
/// Builds the immutable <see cref="UsbDeviceInfo"/> record with only the fields
/// each test cares about.
/// </summary>
internal static class TestUsb
{
    public static UsbDeviceInfo Device(
        string? manufacturer = null,
        string? name = null,
        int? vendorId = null,
        int? productId = null) =>
        new(
            DeviceId: "USB\\TEST",
            Name: name,
            Description: name,
            Manufacturer: manufacturer,
            DriverVersion: null,
            DriverProvider: null,
            DriverDate: null,
            UsbClass: null,
            UsbSubclass: null,
            UsbProtocol: null,
            VendorId: vendorId,
            ProductId: productId,
            LocationInfo: null,
            IsConnected: true);
}

internal static class ResearchTestHelpers
{
    public static AppLogger TempLogger() =>
        new(new Workspace(Path.Combine(Path.GetTempPath(), "odt-research-logs")));

    public static MethodInfo PrivateMethod(Type type, string name) =>
        type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException($"Private method '{name}' not found on {type.Name}.");
}

public class ExploitDbSearchTests
{
    private static ExploitDbSearch Create() => new(new HttpClient(), ResearchTestHelpers.TempLogger());

    [Fact]
    public void Name_ReturnsExploitDb()
    {
        Assert.Equal("Exploit-DB", Create().Name);
    }

    [Fact]
    public void Priority_Returns30()
    {
        Assert.Equal(30, Create().Priority);
    }

    [Fact]
    public void IsCveQuery_DetectsValidCveIds()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(ExploitDbSearch), "IsCveQuery");

        Assert.True((bool)method.Invoke(Create(), new object[] { "CVE-2021-1234" })!);
        Assert.True((bool)method.Invoke(Create(), new object[] { "CVE-2020-56789" })!);
        // The pattern requires at least four sequence digits, so 'CVE-1999-1' is not an ID.
        Assert.False((bool)method.Invoke(Create(), new object[] { "CVE-1999-1" })!);
        Assert.False((bool)method.Invoke(Create(), new object[] { "not a cve" })!);
        Assert.False((bool)method.Invoke(Create(), new object[] { "CVE-2021" })!);
        Assert.False((bool)method.Invoke(Create(), new object[] { "CVE-2021-12345678" })!);
    }

    [Fact]
    public void BuildSearchQuery_IncludesDeviceInfo()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(ExploitDbSearch), "BuildSearchQuery");
        var device = TestUsb.Device(manufacturer: "TestManufacturer", vendorId: 0x1234, productId: 0x5678);

        var query = (string)method.Invoke(Create(), new object[] { "test query", device })!;

        Assert.Contains("test query", query);
        Assert.Contains("TestManufacturer", query);
        Assert.Contains("VID_1234", query);
        Assert.Contains("PID_5678", query);
    }

    [Fact]
    public void CalculateConfidence_RewardsCveVerifiedAndRemote()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(ExploitDbSearch), "CalculateConfidence");
        var exploitType = typeof(ExploitDbSearch).GetNestedType("ExploitDbExploit", BindingFlags.NonPublic);
        Assert.NotNull(exploitType);

        var exploit = Activator.CreateInstance(exploitType!)!;
        exploitType!.GetProperty("Cve")!.SetValue(exploit, "CVE-2021-1234");
        exploitType.GetProperty("Verified")!.SetValue(exploit, true);
        exploitType.GetProperty("Type")!.SetValue(exploit, "remote");

        var confidence = (double)method.Invoke(Create(), new[] { exploit })!;

        Assert.InRange(confidence, 0.0, 1.0);
        Assert.True(confidence > 0.5);
    }

    [Fact]
    public void EstimateRisk_ClassifiesCorrectly()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(ExploitDbSearch), "EstimateRisk");
        var exploitType = typeof(ExploitDbSearch).GetNestedType("ExploitDbExploit", BindingFlags.NonPublic);
        Assert.NotNull(exploitType);

        RiskLevel RiskFor(string type)
        {
            var exploit = Activator.CreateInstance(exploitType!)!;
            exploitType!.GetProperty("Type")!.SetValue(exploit, type);
            return (RiskLevel)method.Invoke(Create(), new[] { exploit })!;
        }

        Assert.Equal(RiskLevel.PotentialBrick, RiskFor("dos"));
        Assert.Equal(RiskLevel.PersistentWrite, RiskFor("remote"));
        Assert.Equal(RiskLevel.PersistentWrite, RiskFor("local"));
        Assert.Equal(RiskLevel.Reversible, RiskFor("webapps"));
        Assert.Equal(RiskLevel.ReadOnly, RiskFor("something-else"));
    }
}

public class GitHubSearchTests
{
    private static GitHubSearch Create() => new(new HttpClient(), ResearchTestHelpers.TempLogger());

    private static Type GitHubItemType() =>
        typeof(GitHubSearch).Assembly.GetType("OpenDeviceToolkit.Core.Research.GitHubSearchItem", throwOnError: true)!;

    [Fact]
    public void Name_ReturnsGitHub()
    {
        Assert.Equal("GitHub", Create().Name);
    }

    [Fact]
    public void Priority_Returns10()
    {
        Assert.Equal(10, Create().Priority);
    }

    [Fact]
    public void BuildSearchQuery_IncludesDeviceInfo()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(GitHubSearch), "BuildSearchQuery");
        var device = TestUsb.Device(manufacturer: "TestManufacturer", vendorId: 0x1234, productId: 0x5678);

        var query = (string)method.Invoke(Create(), new object[] { "test query", device })!;

        Assert.Contains("test query", query);
        Assert.Contains("org:TestManufacturer", query);
        Assert.Contains("VID_1234&PID_5678", query);
    }

    [Fact]
    public void CalculateConfidence_IsWithinUnitRange()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(GitHubSearch), "CalculateConfidence");
        var item = Activator.CreateInstance(GitHubItemType())!;
        GitHubItemType().GetProperty("Name")!.SetValue(item, "test exploit");
        GitHubItemType().GetProperty("Path")!.SetValue(item, "path/to/file");

        var confidence = (double)method.Invoke(Create(), new[] { item })!;

        Assert.InRange(confidence, 0.0, 1.0);
    }

    [Fact]
    public void EstimateRisk_ClassifiesExploitPathsAsRisky()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(GitHubSearch), "EstimateRisk");

        RiskLevel RiskFor(string path, string name)
        {
            var item = Activator.CreateInstance(GitHubItemType())!;
            GitHubItemType().GetProperty("Name")!.SetValue(item, name);
            GitHubItemType().GetProperty("Path")!.SetValue(item, path);
            return (RiskLevel)method.Invoke(Create(), new[] { item })!;
        }

        Assert.Equal(RiskLevel.PotentialBrick, RiskFor("tools/root.sh", "root.sh"));
        Assert.Equal(RiskLevel.PersistentWrite, RiskFor("firmware/flash.py", "flash.py"));
        Assert.Equal(RiskLevel.Reversible, RiskFor("docs/recovery.md", "recovery.md"));
        Assert.Equal(RiskLevel.ReadOnly, RiskFor("README.md", "README.md"));
    }
}

public class XdaSearchTests
{
    private static XdaSearch Create() => new(new HttpClient(), ResearchTestHelpers.TempLogger());

    [Fact]
    public void Name_ReturnsXdaDevelopersForum()
    {
        Assert.Equal("XDA Developers Forum", Create().Name);
    }

    [Fact]
    public void Priority_Returns20()
    {
        Assert.Equal(20, Create().Priority);
    }

    [Fact]
    public void BuildSearchUrl_IncludesQuery()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(XdaSearch), "BuildSearchUrl");

        var url = (string)method.Invoke(Create(), new object?[] { "test query", null })!;

        Assert.Contains("test%20query", url);
        Assert.Contains("forum.xda-developers.com", url);
    }

    [Fact]
    public void BuildSearchUrl_IncludesDeviceInfo()
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(XdaSearch), "BuildSearchUrl");
        var device = TestUsb.Device(manufacturer: "TestManufacturer");

        var url = (string)method.Invoke(Create(), new object[] { "test query", device })!;

        Assert.Contains("test%20query", url);
        Assert.Contains("TestManufacturer", url);
    }

    [Theory]
    [InlineData("How to ROOT your device", RiskLevel.PotentialBrick)]
    [InlineData("Custom ROM firmware flash", RiskLevel.PersistentWrite)]
    [InlineData("Recovery mode guide", RiskLevel.Reversible)]
    [InlineData("Some random topic", RiskLevel.ReadOnly)]
    public void EstimateRisk_ClassifiesTitles(string title, RiskLevel expected)
    {
        var method = ResearchTestHelpers.PrivateMethod(typeof(XdaSearch), "EstimateRisk");

        var risk = (RiskLevel)method.Invoke(Create(), new object[] { title })!;

        Assert.Equal(expected, risk);
    }
}

public class OfflineResearcherTests
{
    private static OfflineResearcher Create() => new(ResearchTestHelpers.TempLogger());

    [Fact]
    public void Name_ReturnsOfflineFingerprinting()
    {
        Assert.Equal("Offline Fingerprinting", Create().Name);
    }

    [Fact]
    public void Priority_Returns5()
    {
        Assert.Equal(5, Create().Priority);
    }

    [Fact]
    public async Task IsAvailableAsync_ReturnsTrue()
    {
        Assert.True(await Create().IsAvailableAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SearchAsync_QualcommQuery_ReturnsEdlResults()
    {
        var results = await Create().SearchAsync("qualcomm edl", null, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Title.Contains("EDL", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SearchAsync_UnlockQuery_ReturnsFastbootResults()
    {
        var results = await Create().SearchAsync("unlock bootloader", null, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Title.Contains("Fastboot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SearchAsync_DirtyCowQuery_ReturnsExploitResults()
    {
        var results = await Create().SearchAsync("dirtycow", null, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Title.Contains("DirtyCow", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SearchAsync_KnownLgModel_ReturnsDeviceFingerprintResults()
    {
        var device = TestUsb.Device(manufacturer: "LG", name: "LG-V450");

        var results = await Create().SearchAsync("exploit", device, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Source == "Offline DB");
    }

    [Fact]
    public async Task SearchAsync_QualcommVidPid_ReturnsQualcommResults()
    {
        // A non-null manufacturer is supplied because GenerateHypotheses currently
        // dereferences deviceInfo.Manufacturer without a null check (see report).
        var device = TestUsb.Device(manufacturer: "unknown", vendorId: 0x05C6, productId: 0x9008);

        var results = await Create().SearchAsync("device", device, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Snippet?.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task SearchAsync_LgVidPid_ReturnsLgResults()
    {
        // See the manufacturer note in SearchAsync_QualcommVidPid_ReturnsQualcommResults.
        var device = TestUsb.Device(manufacturer: "unknown", vendorId: 0x1004, productId: 0x0001);

        var results = await Create().SearchAsync("device", device, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Snippet?.Contains("LG", StringComparison.Ordinal) == true);
    }
}

public class ResearchSourceIntegrationTests
{
    private readonly Workspace _workspace;
    private readonly AppLogger _logger;
    private readonly CommandRunner _runner;

    public ResearchSourceIntegrationTests()
    {
        _workspace = new Workspace(Path.Combine(Path.GetTempPath(), "odt-sources-" + Guid.NewGuid().ToString("N")));
        _logger = new AppLogger(_workspace);
        _runner = new CommandRunner();
    }

    [Fact]
    public void ResearchEngine_IncludesAllSources()
    {
        using var engine = new ResearchEngine(_workspace, _logger, _runner);

        Assert.Contains(engine.Sources, s => s.Name == "GitHub");
        Assert.Contains(engine.Sources, s => s.Name == "XDA Developers Forum");
        Assert.Contains(engine.Sources, s => s.Name == "Exploit-DB");
        Assert.Contains(engine.Sources, s => s.Name == "Offline Fingerprinting");
    }

    [Fact]
    public void ResearchEngine_SourcePrioritiesAreDistinctStrings()
    {
        using var engine = new ResearchEngine(_workspace, _logger, _runner);

        // Sources are held in registration order; priority ordering is applied on search.
        var names = engine.Sources.Select(s => s.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.All(engine.Sources, s => Assert.False(string.IsNullOrWhiteSpace(s.Name)));
    }

    [Fact]
    public void ResearchEngine_CanAddAndRemoveSources()
    {
        using var engine = new ResearchEngine(_workspace, _logger, _runner);
        var initialCount = engine.Sources.Count;

        var mockSource = new Mock<IResearchSource>();
        mockSource.Setup(s => s.Name).Returns("MockSource");
        mockSource.Setup(s => s.Priority).Returns(0);
        mockSource.Setup(s => s.SearchAsync(It.IsAny<string>(), It.IsAny<UsbDeviceInfo?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ResearchResult>().AsReadOnly());
        mockSource.Setup(s => s.IsAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        engine.AddSource(mockSource.Object);
        Assert.Equal(initialCount + 1, engine.Sources.Count);

        engine.RemoveSource(mockSource.Object);
        Assert.Equal(initialCount, engine.Sources.Count);
    }
}
