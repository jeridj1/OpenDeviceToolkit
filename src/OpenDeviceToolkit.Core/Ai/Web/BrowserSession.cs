using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace OpenDeviceToolkit.Core.Ai.Web;

/// <summary>A browser executable that can be driven over the DevTools protocol.</summary>
public sealed record BrowserInstall(string Name, string ExecutablePath);

/// <summary>
/// Finds a Chromium-based browser. Only Chromium browsers can be driven this
/// way; Firefox and Safari cannot.
/// </summary>
public static class BrowserLocator
{
    public static IReadOnlyList<BrowserInstall> FindAll()
    {
        var found = new List<BrowserInstall>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;
            if (!seen.Add(Path.GetFullPath(path)))
                return;
            found.Add(new BrowserInstall(name, Path.GetFullPath(path)));
        }

        if (OperatingSystem.IsWindows())
        {
            var programFiles = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
            var programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)";
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            Add("Google Chrome", Path.Combine(programFiles, "Google", "Chrome", "Application", "chrome.exe"));
            Add("Google Chrome", Path.Combine(programFilesX86, "Google", "Chrome", "Application", "chrome.exe"));
            Add("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "Application", "chrome.exe"));
            Add("Microsoft Edge", Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"));
            Add("Microsoft Edge", Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"));
            Add("Brave", Path.Combine(programFiles, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));
            Add("Chromium", Path.Combine(localAppData, "Chromium", "Application", "chrome.exe"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            Add("Google Chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");
            Add("Microsoft Edge", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge");
            Add("Brave", "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser");
            Add("Chromium", "/Applications/Chromium.app/Contents/MacOS/Chromium");
        }
        else
        {
            foreach (var name in new[]
                     {
                         "google-chrome", "google-chrome-stable", "chromium", "chromium-browser",
                         "microsoft-edge", "microsoft-edge-stable", "brave-browser"
                     })
            {
                Add(name, FindOnPath(name) ?? KnownAbsolutePath(name));
            }
        }

        return found;
    }

    public static BrowserInstall? FindPreferred()
    {
        var all = FindAll();
        // Prefer a real Chrome install; Edge is the usual fallback on Windows.
        return all.FirstOrDefault(b => b.Name.Contains("Chrome", StringComparison.OrdinalIgnoreCase))
               ?? all.FirstOrDefault();
    }

    private static string? FindOnPath(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), name);
                if (File.Exists(candidate))
                    return candidate;

                var withSuffix = candidate + ".exe";
                if (OperatingSystem.IsWindows() && File.Exists(withSuffix))
                    return withSuffix;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry is not worth failing over.
            }
        }

        return null;
    }

    private static string? KnownAbsolutePath(string name) =>
        name switch
        {
            "chromium" => File.Exists("/usr/bin/chromium") ? "/usr/bin/chromium" : null,
            "chromium-browser" => File.Exists("/usr/bin/chromium-browser") ? "/usr/bin/chromium-browser" : "/snap/bin/chromium",
            _ => null
        };
}

/// <summary>An open page target in the ODT browser profile.</summary>
public sealed record BrowserTab(string TargetId, string WebSocketUrl, string Url);

/// <summary>
/// Owns the dedicated browser profile and the DevTools endpoint.
///
/// The profile lives under the ODT data directory, so the operator's normal
/// browsing is never touched, and a sign-in done once survives later runs.
/// The browser is deliberately left running when ODT exits: that is what keeps
/// the web session signed in.
/// </summary>
public sealed class BrowserSession : IDisposable
{
    private readonly HttpClient _http;
    private bool _disposed;

    private BrowserSession(int port, string profileDirectory, string? executable)
    {
        Port = port;
        ProfileDirectory = profileDirectory;
        Executable = executable;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    }

    public int Port { get; }
    public string ProfileDirectory { get; }
    public string? Executable { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public static string DefaultProfileDirectory =>
        Path.Combine(PlatformPaths.DataDirectory, "browser-profile");

    /// <summary>
    /// Reuses a running ODT browser if its DevTools endpoint still answers,
    /// otherwise launches one with remote debugging on an ephemeral port.
    /// </summary>
    public static async Task<BrowserSession> LaunchOrConnectAsync(
        string? profileDirectory = null,
        string? browserPath = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var profile = string.IsNullOrWhiteSpace(profileDirectory)
            ? DefaultProfileDirectory
            : Path.GetFullPath(profileDirectory);

        Directory.CreateDirectory(profile);

        // One probe client for the whole method: it is used to check a stale
        // port file and then to wait for the freshly launched browser.
        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var existingPort = await TryReadLivePortAsync(profile, probe, cancellationToken).ConfigureAwait(false);
        if (existingPort is not null)
        {
            log?.Invoke($"Reusing the running ODT browser on port {existingPort}.");
            return new BrowserSession(existingPort.Value, profile, null);
        }

        var install = ResolveBrowser(browserPath);
        log?.Invoke($"Starting {install.Name} with the ODT profile: {profile}");

        var portFile = Path.Combine(profile, "DevToolsActivePort");
        TryDelete(portFile);

        var startInfo = new ProcessStartInfo(install.ExecutablePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = false
        };

        startInfo.ArgumentList.Add("--remote-debugging-port=0");
        startInfo.ArgumentList.Add("--user-data-dir=" + profile);
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--no-default-browser-check");
        startInfo.ArgumentList.Add("--disable-features=Translate,MediaRouter");
        startInfo.ArgumentList.Add("--disable-background-mode");
        startInfo.ArgumentList.Add("about:blank");

        foreach (var extra in ExtraArguments())
            startInfo.ArgumentList.Add(extra);

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start {install.Name}.");

        // Chrome is chatty on stderr. Drain the pipes so it can never block,
        // without keeping ODT alive or printing browser noise into a report.
        process.OutputDataReceived += static (_, _) => { };
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var port = await TryReadLivePortAsync(profile, probe, cancellationToken).ConfigureAwait(false);
            if (port is not null)
            {
                log?.Invoke($"Browser ready on port {port.Value}.");
                return new BrowserSession(port.Value, profile, install.ExecutablePath);
            }

            if (process.HasExited)
                throw new InvalidOperationException(
                    $"{install.Name} exited immediately (code {process.ExitCode}). " +
                    "If this is a container, Chrome may need extra flags; set ODT_CHROME_ARGS.");

            await Task.Delay(400, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Timed out waiting for {install.Name} to open its DevTools port.");
    }

    /// <summary>True when a live ODT browser is already listening.</summary>
    public static async Task<bool> IsRunningAsync(string? profileDirectory = null, CancellationToken cancellationToken = default)
    {
        var profile = string.IsNullOrWhiteSpace(profileDirectory)
            ? DefaultProfileDirectory
            : Path.GetFullPath(profileDirectory);

        if (!Directory.Exists(profile))
            return false;

        using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        return await TryReadLivePortAsync(profile, probe, cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>
    /// Returns the page ODT should drive, creating one if the profile has no tab.
    /// Navigating the same page keeps tab spam down; the profile is ODT-only.
    /// </summary>
    public async Task<BrowserTab> GetPageAsync(CancellationToken cancellationToken = default)
    {
        var existing = await FindPageAsync(cancellationToken).ConfigureAwait(false);
        if (existing is not null)
            return existing;

        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Get })
        {
            try
            {
                using var request = new HttpRequestMessage(method, BaseUrl + "/json/new?about:blank");
                using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    continue;

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var tab = ParseTab(json);
                if (tab is not null)
                    return tab;
            }
            catch (HttpRequestException)
            {
                // Try the other verb; older and newer Chrome differ here.
            }
        }

        throw new InvalidOperationException("The browser has no page target ODT can drive.");
    }

    private async Task<BrowserTab?> FindPageAsync(CancellationToken cancellationToken)
    {
        var json = await _http.GetStringAsync(BaseUrl + "/json/list", cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("type", out var type) || type.GetString() != "page")
                continue;

            if (!entry.TryGetProperty("webSocketDebuggerUrl", out var ws) || string.IsNullOrWhiteSpace(ws.GetString()))
                continue;

            var id = entry.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "page" : "page";
            var url = entry.TryGetProperty("url", out var urlElement) ? urlElement.GetString() ?? "about:blank" : "about:blank";
            return new BrowserTab(id, ws.GetString()!, url);
        }

        return null;
    }

    private static BrowserTab? ParseTab(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("webSocketDebuggerUrl", out var ws) || string.IsNullOrWhiteSpace(ws.GetString()))
            return null;

        var id = root.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "page" : "page";
        var url = root.TryGetProperty("url", out var urlElement) ? urlElement.GetString() ?? "about:blank" : "about:blank";
        return new BrowserTab(id, ws.GetString()!, url);
    }

    private static async Task<int?> TryReadLivePortAsync(string profile, HttpClient probe, CancellationToken cancellationToken)
    {
        var portFile = Path.Combine(profile, "DevToolsActivePort");
        if (!File.Exists(portFile))
            return null;

        try
        {
            var lines = await File.ReadAllLinesAsync(portFile, cancellationToken).ConfigureAwait(false);
            if (lines.Length == 0 || !int.TryParse(lines[0].Trim(), out var port) || port is <= 0 or > 65535)
                return null;

            var response = await probe.GetAsync($"http://127.0.0.1:{port}/json/version", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            return port;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Stale port file, browser gone, or a transient connection refusal.
            return null;
        }
    }

    private static BrowserInstall ResolveBrowser(string? browserPath)
    {
        if (!string.IsNullOrWhiteSpace(browserPath))
        {
            var full = Path.GetFullPath(browserPath);
            if (!File.Exists(full))
                throw new FileNotFoundException("The browser executable was not found.", full);
            return new BrowserInstall("custom browser", full);
        }

        return BrowserLocator.FindPreferred()
               ?? throw new InvalidOperationException(
                   "No Chrome, Chromium, Edge or Brave installation was found. " +
                   "Install one, pass --browser <path>, or use 'odt photo --manual'.");
    }

    private static IEnumerable<string> ExtraArguments()
    {
        var extra = Environment.GetEnvironmentVariable("ODT_CHROME_ARGS");
        if (string.IsNullOrWhiteSpace(extra))
            yield break;

        foreach (var part in extra.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return part;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: a stale file is detected and replaced on launch.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _http.Dispose();
    }
}
