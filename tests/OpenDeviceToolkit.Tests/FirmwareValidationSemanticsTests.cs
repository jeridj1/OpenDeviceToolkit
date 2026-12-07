using OpenDeviceToolkit.Core.Firmware;

namespace OpenDeviceToolkit.Tests;

public sealed class FirmwareValidationSemanticsTests
{
    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    private static async Task<string> WriteAsync(byte[] contents)
    {
        var path = Path.GetTempFileName();
        await File.WriteAllBytesAsync(path, contents);
        return path;
    }

    [Fact]
    public async Task ValidateAsync_EmptySpec_IsUnverifiedNotVerified()
    {
        var path = await WriteAsync("abc"u8.ToArray());
        try
        {
            var service = new FirmwareArtifactService();
            var artifact = await service.AcquireAsync(path);

            var result = await service.ValidateAsync(artifact, FirmwareArtifactSpec.Empty);

            Assert.Equal(FirmwareValidationStatus.Unverified, result.ValidationStatus);
            Assert.Contains("cannot be verified", result.ValidationMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(AbcSha256, result.Sha256);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ValidateAsync_DeviceModelWithoutExpectedModel_IsUnverified()
    {
        var path = await WriteAsync("abc"u8.ToArray());
        try
        {
            var service = new FirmwareArtifactService();
            var artifact = await service.AcquireAsync(path);

            // Supplying only one side of the model check cannot verify anything.
            var result = await service.ValidateAsync(artifact, new FirmwareArtifactSpec(DeviceModel: "TestModel"));

            Assert.Equal(FirmwareValidationStatus.Unverified, result.ValidationStatus);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ValidateAsync_OnlyChecksTheExpectationsThatWereSupplied()
    {
        var path = await WriteAsync("abc"u8.ToArray());
        try
        {
            var service = new FirmwareArtifactService();
            var artifact = await service.AcquireAsync(path);

            var result = await service.ValidateAsync(artifact, new FirmwareArtifactSpec(ExpectedSha256: AbcSha256));

            Assert.Equal(FirmwareValidationStatus.Verified, result.ValidationStatus);
            Assert.Equal("Verified: checksum, size, and model match.", result.ValidationMessage);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ValidateAsync_MissingFile_ReportsMissing()
    {
        var path = await WriteAsync("abc"u8.ToArray());
        var service = new FirmwareArtifactService();
        var artifact = await service.AcquireAsync(path);
        File.Delete(path);

        var result = await service.ValidateAsync(artifact, new FirmwareArtifactSpec(ExpectedSha256: AbcSha256));

        Assert.Equal(FirmwareValidationStatus.Missing, result.ValidationStatus);
    }
}
