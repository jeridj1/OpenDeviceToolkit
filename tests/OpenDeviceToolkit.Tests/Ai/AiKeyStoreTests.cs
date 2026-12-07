using System.Text;
using OpenDeviceToolkit.Core.Ai;

namespace OpenDeviceToolkit.Tests.Ai;

public class AiKeyStoreTests
{
    private static string TempPath()
        => Path.Combine(Path.GetTempPath(), "odt-aikeys-" + Guid.NewGuid().ToString("N") + ".bin");

    /// <summary>
    /// On Unix the protector keeps its key file under XDG_CONFIG_HOME, so point
    /// that at a throwaway directory instead of the real user config.
    /// </summary>
    private sealed class TempConfigDirectory : IDisposable
    {
        private readonly string? _previous;
        private readonly string? _directory;

        public TempConfigDirectory()
        {
            if (OperatingSystem.IsWindows())
                return;

            _previous = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            _directory = Path.Combine(Path.GetTempPath(), "odt-config-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", _directory);
        }

        public void Dispose()
        {
            if (OperatingSystem.IsWindows() || _directory is null)
                return;

            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", _previous);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void RoundTrip_PersistsAndDeletesKeys()
    {
        using var config = new TempConfigDirectory();
        var path = TempPath();
        try
        {
            var store = new AiKeyStore(path);
            store.SaveKey(AiProviderKind.Mistral, "  my-key  ");
            Assert.Equal("my-key", store.GetKey(AiProviderKind.Mistral));

            // A brand new instance over the same file sees the same key.
            Assert.Equal("my-key", new AiKeyStore(path).GetKey(AiProviderKind.Mistral));
            Assert.Contains("Mistral", store.GetStoredProviders());

            store.DeleteKey(AiProviderKind.Mistral);
            Assert.Null(store.GetKey(AiProviderKind.Mistral));
            Assert.Empty(store.GetStoredProviders());
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void StoredFile_DoesNotContainThePlaintextKey()
    {
        using var config = new TempConfigDirectory();
        var path = TempPath();
        try
        {
            const string secret = "sk-very-secret-value-1234567890";
            new AiKeyStore(path).SaveKey(AiProviderKind.OpenAi, secret);

            var raw = File.ReadAllText(path, Encoding.UTF8);
            Assert.DoesNotContain(secret, raw, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CorruptFile_IsTreatedAsEmptyStore()
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(path, "this is not a protected blob");
            var store = new AiKeyStore(path);

            Assert.Null(store.GetKey(AiProviderKind.OpenAi));
            Assert.Empty(store.GetStoredProviders());
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void SaveKey_RejectsProvidersWithoutKeys()
    {
        var store = new AiKeyStore(TempPath());

        Assert.Throws<ArgumentException>(() => store.SaveKey(AiProviderKind.Ollama, "x"));
        Assert.Throws<ArgumentException>(() => store.SaveKey(AiProviderKind.None, "x"));
    }

    [Fact]
    public void SaveKey_RejectsEmptyKey()
    {
        var store = new AiKeyStore(TempPath());

        Assert.Throws<ArgumentException>(() => store.SaveKey(AiProviderKind.Mistral, "   "));
    }

    [Fact]
    public void StorePath_DefaultsToPerUserConfigDirectory()
    {
        var store = new AiKeyStore();

        Assert.True(Path.IsPathRooted(store.StorePath));
        Assert.Contains("ai-keys.bin", store.StorePath, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(AiKeyStore.ProtectionDescription));
    }
}
