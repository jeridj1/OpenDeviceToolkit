using OpenDeviceToolkit.Android;
using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Tests.Android;

internal static class TestDevices
{
    public static AndroidDevice Connected(params (string Key, string Value)[] properties)
    {
        var map = properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        return new AndroidDevice("test-serial", DeviceConnectionState.Connected, map);
    }

    public static AndroidDevice Offline() =>
        new("test-serial", DeviceConnectionState.Offline, new Dictionary<string, string>());
}

public class AndroidDeviceTests
{
    [Fact]
    public void Properties_AreExposedFromThePropertyMap()
    {
        var device = TestDevices.Connected(
            ("ro.product.model", "LM-V450"),
            ("ro.product.manufacturer", "LGE"),
            ("ro.build.version.release", "12"),
            ("ro.boot.verifiedbootstate", "green"),
            ("ro.boot.flash.locked", "1"),
            ("ro.boot.slot_suffix", "_a"));

        Assert.Equal("test-serial", device.Serial);
        Assert.Equal(DeviceConnectionState.Connected, device.State);
        Assert.Equal("LM-V450", device.Model);
        Assert.Equal("LGE", device.Manufacturer);
        Assert.Equal("12", device.AndroidVersion);
        Assert.Equal("green", device.BootState);
        Assert.Equal("1", device.FlashLocked);
        Assert.Equal("_a", device.Slot);
    }

    [Fact]
    public void Get_ReturnsEmptyStringForUnknownProperty()
    {
        var device = TestDevices.Connected();

        Assert.Equal(string.Empty, device.Get("ro.does.not.exist"));
        Assert.Equal(string.Empty, device.Model);
    }
}

public class AndroidCapabilityAnalyzerTests
{
    [Fact]
    public void Analyze_OnlineDevice_ReportsAdbShellAvailable()
    {
        var capabilities = new AndroidCapabilityAnalyzer().Analyze(TestDevices.Connected());

        var adbShell = Assert.Single(capabilities, c => c.Name == "ADB shell");
        Assert.Equal(CapabilityStatus.Available, adbShell.Status);
    }

    [Fact]
    public void Analyze_OfflineDevice_ReportsAdbShellUnavailable()
    {
        var capabilities = new AndroidCapabilityAnalyzer().Analyze(TestDevices.Offline());

        var adbShell = Assert.Single(capabilities, c => c.Name == "ADB shell");
        Assert.Equal(CapabilityStatus.Unavailable, adbShell.Status);
    }

    [Fact]
    public void Analyze_ReportsBootStateEvidenceWithoutClaimingAnUnlockPath()
    {
        var device = TestDevices.Connected(
            ("ro.boot.verifiedbootstate", "green"),
            ("ro.boot.flash.locked", "1"));

        var capabilities = new AndroidCapabilityAnalyzer().Analyze(device);

        var verifiedBoot = Assert.Single(capabilities, c => c.Name == "Verified Boot state");
        Assert.Equal(CapabilityStatus.Available, verifiedBoot.Status);
        Assert.Contains("ro.boot.verifiedbootstate=green", verifiedBoot.Evidence);

        var lockState = Assert.Single(capabilities, c => c.Name == "Bootloader lock state");
        Assert.Equal(CapabilityStatus.Available, lockState.Status);
    }

    [Fact]
    public void Analyze_UnknownProperty_IsReportedAsUnknownNotGuessed()
    {
        var capabilities = new AndroidCapabilityAnalyzer().Analyze(TestDevices.Connected());

        var verifiedBoot = Assert.Single(capabilities, c => c.Name == "Verified Boot state");
        Assert.Equal(CapabilityStatus.Unknown, verifiedBoot.Status);
    }
}

public class AndroidCapabilityPlannerTests
{
    [Fact]
    public void Plan_ReadOnlyStepsAreReadyForAnOnlineDevice()
    {
        var plan = new AndroidCapabilityPlanner().Plan(TestDevices.Connected());

        Assert.NotEmpty(plan);
        Assert.Contains(plan, p => p.Name == "Read-only device inspection" && p.Ready);
    }

    [Fact]
    public void Plan_NeverAuthorizesPersistentWrites()
    {
        var device = TestDevices.Connected(
            ("ro.product.manufacturer", "LGE"),
            ("ro.product.model", "LM-V450"),
            ("ro.build.id", "V450VM40a"),
            ("ro.boot.flash.locked", "0"));

        var plan = new AndroidCapabilityPlanner().Plan(device);

        var write = Assert.Single(plan, p => p.Risk == OperationRisk.PersistentWrite);
        Assert.False(write.Ready);
    }

    [Fact]
    public void Plan_OfflineDevice_HasNoReadySteps()
    {
        var plan = new AndroidCapabilityPlanner().Plan(TestDevices.Offline());

        Assert.DoesNotContain(plan, p => p.Ready);
    }
}

public class AndroidFileServiceTests
{
    private static AndroidFileService Service() => new(new CommandRunner());

    [Fact]
    public async Task PullAsync_OfflineDevice_IsRejectedWithoutRunningAdb()
    {
        var result = await Service().PullAsync(TestDevices.Offline(), "/sdcard/file", Path.GetTempFileName());

        Assert.False(result.Success);
        Assert.Contains("connected", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PushAsync_RequiresExplicitConfirmation()
    {
        var source = Path.GetTempFileName();
        try
        {
            var result = await Service().PushAsync(TestDevices.Connected(), source, "/sdcard/file", explicitConfirmation: false);

            Assert.False(result.Success);
            Assert.Contains("confirmation", result.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task PushAsync_MissingLocalFile_IsRejected()
    {
        var missing = Path.Combine(Path.GetTempPath(), "odt-missing-" + Guid.NewGuid().ToString("N"));
        var result = await Service().PushAsync(TestDevices.Connected(), missing, "/sdcard/file", explicitConfirmation: true);

        Assert.False(result.Success);
        Assert.Contains("does not exist", result.Message, StringComparison.OrdinalIgnoreCase);
    }
}

public class AndroidPackageServiceTests
{
    private static AndroidPackageService Service() => new(new CommandRunner());

    [Fact]
    public async Task InstallApkAsync_RequiresExplicitConfirmation()
    {
        var apk = Path.Combine(Path.GetTempPath(), "odt-" + Guid.NewGuid().ToString("N") + ".apk");
        File.WriteAllText(apk, string.Empty);
        try
        {
            var result = await Service().InstallApkAsync(TestDevices.Connected(), apk, explicitConfirmation: false);

            Assert.False(result.Success);
            Assert.Contains("confirmation", result.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { File.Delete(apk); }
    }

    [Fact]
    public async Task InstallApkAsync_RejectsNonApkFiles()
    {
        var file = Path.Combine(Path.GetTempPath(), "odt-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllText(file, string.Empty);
        try
        {
            var result = await Service().InstallApkAsync(TestDevices.Connected(), file, explicitConfirmation: true);

            Assert.False(result.Success);
            Assert.Contains("APK extension", result.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task ListPackagesAsync_OfflineDevice_IsRejected()
    {
        var result = await Service().ListPackagesAsync(TestDevices.Offline());

        Assert.False(result.Success);
        Assert.Contains("not connected", result.Message, StringComparison.OrdinalIgnoreCase);
    }
}

public class AndroidSnapshotServiceTests
{
    [Fact]
    public void Capture_RecordsIdentityAndFlashLock()
    {
        var device = TestDevices.Connected(
            ("ro.product.model", "LM-V450"),
            ("ro.product.manufacturer", "LGE"),
            ("ro.build.version.release", "12"),
            ("ro.boot.flash.locked", "1"),
            ("ro.boot.slot_suffix", "_a"));

        var snapshot = new AndroidSnapshotService().Capture(device, Array.Empty<AndroidDiagnosticResult>());

        Assert.Equal("test-serial", snapshot.Serial);
        Assert.Equal("LM-V450", snapshot.Model);
        Assert.True(snapshot.FlashLocked);
        Assert.Equal("_a", snapshot.Slot);
        Assert.Equal(device.Properties.Count, snapshot.Properties.Count);
    }

    [Fact]
    public void Compare_ReportsChangedProperties()
    {
        var before = new AndroidSnapshotService().Capture(TestDevices.Connected(("ro.boot.slot_suffix", "_a")), Array.Empty<AndroidDiagnosticResult>());
        var after = new AndroidSnapshotService().Capture(TestDevices.Connected(("ro.boot.slot_suffix", "_b")), Array.Empty<AndroidDiagnosticResult>());

        var changes = AndroidSnapshotService.Compare(before, after);

        Assert.Contains(changes, c => c.Contains("_a", StringComparison.Ordinal) && c.Contains("_b", StringComparison.Ordinal));
    }

    [Fact]
    public void Save_WritesJsonSnapshot()
    {
        var directory = Path.Combine(Path.GetTempPath(), "odt-snapshot-" + Guid.NewGuid().ToString("N"));
        try
        {
            var snapshot = new AndroidSnapshotService().Capture(TestDevices.Connected(), Array.Empty<AndroidDiagnosticResult>());
            var path = new AndroidSnapshotService().Save(snapshot, directory);

            Assert.True(File.Exists(path));
            Assert.Contains("test-serial", File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}

public class AndroidBackupServiceTests
{
    [Fact]
    public async Task BackupFileAsync_OfflineDevice_IsRejected()
    {
        var directory = Path.Combine(Path.GetTempPath(), "odt-backup-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new AndroidBackupService(new AndroidFileService(new CommandRunner()));
            var result = await service.BackupFileAsync(TestDevices.Offline(), "/dev/block/by-name/boot", directory);

            Assert.False(result.Success);
            Assert.Null(result.Sha256);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
