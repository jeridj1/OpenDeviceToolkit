namespace OpenDeviceToolkit.Core;

/// <summary>
/// Represents information about a located tool.
/// </summary>
public sealed record ToolInfo(string Name, string? Path, bool Found, string? Version = null);

/// <summary>
/// Locates executable tools in the workspace, common Android SDK locations
/// (Windows, Linux and macOS), and the system PATH.
/// </summary>
public sealed class ToolLocator
{
    private readonly Workspace _workspace;
    private readonly AdbConfig? _adbConfig;

    /// <summary>
    /// Initializes a new instance of the <see cref="ToolLocator"/> class.
    /// </summary>
    public ToolLocator(Workspace workspace, AdbConfig? adbConfig = null)
    {
        _workspace = workspace;
        _adbConfig = adbConfig ?? Config.Current.Adb;
    }

    /// <summary>
    /// Finds the specified executable tool.
    /// </summary>
    /// <param name="executableName">The name of the executable (e.g., "adb", "fastboot").</param>
    /// <returns>A <see cref="ToolInfo"/> object with the tool's path and status.</returns>
    public ToolInfo Find(string executableName)
    {
        foreach (var candidate in EnumerateCandidates(executableName))
        {
            if (PlatformPaths.IsExecutableFile(candidate))
                return new ToolInfo(executableName, candidate, true);
        }

        return new ToolInfo(executableName, null, false);
    }

    /// <summary>Every path that will be probed for a tool, in priority order.</summary>
    public IEnumerable<string> EnumerateCandidates(string executableName)
    {
        var names = GetExecutableNames(executableName);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            // 1. Explicitly configured directory (absolute or relative to the install directory).
            if (!string.IsNullOrWhiteSpace(_adbConfig?.CustomPath))
            {
                foreach (var configured in ExpandConfiguredPath(_adbConfig.CustomPath))
                {
                    var candidate = Path.Combine(configured, name);
                    if (seen.Add(candidate))
                        yield return candidate;
                }
            }

            // 2. Workspace Tools directory and common layouts.
            foreach (var basePath in GetWorkspaceBasePaths())
            {
                var candidate = Path.Combine(basePath, name);
                if (seen.Add(candidate))
                    yield return candidate;
            }

            // 3. Configured search paths (relative to the workspace Tools directory).
            foreach (var searchPath in _adbConfig?.SearchPaths ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(searchPath))
                    continue;

                var fullPath = Path.IsPathRooted(searchPath)
                    ? searchPath
                    : Path.Combine(_workspace.Tools, searchPath);
                var candidate = Path.Combine(fullPath, name);
                if (seen.Add(candidate))
                    yield return candidate;
            }

            // 4. Common Android SDK locations for this platform.
            foreach (var basePath in GetSdkBasePaths())
            {
                foreach (var subPath in GetSdkSubPaths())
                {
                    var directory = Path.Combine(basePath, subPath);
                    var candidate = Path.Combine(directory, name);
                    if (seen.Add(candidate))
                        yield return candidate;
                }
            }

            // 5. System PATH.
            foreach (var directory in GetPathDirectories())
            {
                var candidate = Path.Combine(directory, name);
                if (seen.Add(candidate))
                    yield return candidate;
            }
        }
    }

    /// <summary>
    /// Gets the executable names to search for (adds .exe on Windows).
    /// </summary>
    private static string[] GetExecutableNames(string executableName)
    {
        if (string.IsNullOrWhiteSpace(executableName))
            throw new ArgumentException("A tool name is required.", nameof(executableName));

        if (PlatformPaths.IsWindows && !executableName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return new[] { executableName, executableName + ".exe" };

        return new[] { executableName };
    }

    private IEnumerable<string> GetWorkspaceBasePaths()
    {
        yield return _workspace.Tools;
        yield return Path.Combine(_workspace.Tools, "platform-tools");
        yield return Path.Combine(_workspace.Tools, "adb");
        yield return Path.Combine(_workspace.Tools, "fastboot");
        yield return Path.Combine(_workspace.Tools, "bin");

        // Tools bundled next to the executable (installer layout).
        var baseDirectory = AppContext.BaseDirectory;
        yield return Path.Combine(baseDirectory, "tools");
        yield return Path.Combine(baseDirectory, "tools", "platform-tools");
    }

    private static IEnumerable<string> ExpandConfiguredPath(string configured)
    {
        var trimmed = configured.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            yield break;

        yield return Path.IsPathRooted(trimmed)
            ? Path.GetFullPath(trimmed)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, trimmed));

        // A relative Windows-style path ("tools\\platform-tools") should also work on Unix.
        if (!PlatformPaths.IsWindows && trimmed.Contains('\\'))
        {
            var normalized = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, trimmed.Replace('\\', Path.DirectorySeparatorChar)));
            yield return normalized;
        }
    }

    /// <summary>
    /// Common Android SDK roots for the current platform, including the
    /// ANDROID_HOME / ANDROID_SDK_ROOT environment variables.
    /// </summary>
    public static IReadOnlyList<string> GetSdkBasePaths()
    {
        var paths = new List<string>();
        var home = PlatformPaths.HomeDirectory;

        void Add(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !paths.Contains(value, StringComparer.Ordinal))
                paths.Add(value);
        }

        Add(Environment.GetEnvironmentVariable("ANDROID_HOME"));
        Add(Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"));

        if (PlatformPaths.IsWindows)
        {
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Android", "android-sdk"));
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Android", "android-sdk"));
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "android-sdk"));
            Add(Path.Combine(home, "AppData", "Local", "Android", "android-sdk"));
            Add(@"C:\Android\sdk");
            Add(@"D:\Android\sdk");
        }
        else
        {
            // Google platform-tools, Debian/Ubuntu adb packages and common manual installs.
            Add("/usr/lib/android-sdk");
            Add("/opt/android-sdk");
            Add("/opt/android-sdk-linux");
            Add("/usr/local/lib/android/sdk");
            Add(Path.Combine(home, "Android", "Sdk"));
            Add(Path.Combine(home, "android-sdk"));
            Add(Path.Combine(home, "snap", "android-studio", "common", "android-sdk"));
        }

        Add(Path.Combine(home, ".android", "sdk"));
        Add(Path.Combine(home, "Library", "Android", "sdk"));

        return paths;
    }

    private static IReadOnlyList<string> GetSdkSubPaths() => new[]
    {
        "platform-tools",
        "tools",
        Path.Combine("tools", "bin"),
        Path.Combine("cmdline-tools", "latest", "bin"),
        Path.Combine("cmdline-tools", "bin")
    };

    private static IEnumerable<string> GetPathDirectories()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = directory.Trim().Trim('"');
            if (trimmed.Length == 0)
                continue;

            yield return trimmed;
        }

        // Debian/Ubuntu keep adb in /usr/bin; on macOS a Homebrew install may not be on PATH yet.
        if (!PlatformPaths.IsWindows)
        {
            yield return "/usr/bin";
            yield return "/usr/local/bin";
            yield return "/snap/bin";
        }
    }

    /// <summary>
    /// Finds all available ADB-related tools (adb, fastboot, etc.).
    /// </summary>
    public IDictionary<string, ToolInfo> FindAllAdbTools()
    {
        var tools = new Dictionary<string, ToolInfo>(StringComparer.OrdinalIgnoreCase);
        var adbTools = new[] { "adb", "fastboot", "adbd", "mke2fs", "e2fsck", "sload_fvb", "abootimg" };

        foreach (var tool in adbTools)
            tools[tool] = Find(tool);

        return tools;
    }
}
