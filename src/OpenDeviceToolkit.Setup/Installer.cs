using System.Diagnostics;

namespace OpenDeviceToolkit.Setup;

/// <summary>
/// The guided install: check, confirm, copy, integrate, download the speech
/// model, verify. Every step says what it did; nothing pretends to have worked.
/// </summary>
public static class Installer
{
    private const int TotalSteps = 8;

    public static string Version =>
        (typeof(Installer).Assembly.GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    // --------------------------------------------------------------- install

    public static int Install(SetupOptions options)
    {
        Ui.Interactive = !options.Silent && !options.AssumeYes && !Console.IsInputRedirected;
        Ui.Banner();

        Ui.Step(1, TotalSteps, "Checking this machine");
        if (!InstallLayout.IsSupported(out var unsupported))
        {
            Ui.Error(unsupported);
            return 1;
        }

        Ui.Detail("Platform", InstallLayout.CurrentPlatformId);
        Ui.Detail("Setup version", Version);

        var installDirectory = Path.GetFullPath(options.Directory ?? InstallLayout.DefaultInstallDirectory);
        Ui.Detail("Install location", installDirectory);

        PayloadSource payload;
        try
        {
            payload = PayloadSource.Open(options.Source);
        }
        catch (Exception ex)
        {
            Ui.Error(ex.Message);
            return 1;
        }

        using (payload)
        {
            if (payload.Manifest is { } manifest)
            {
                Ui.Detail("Payload", $"{manifest.Version} ({manifest.Platform})");
                if (!manifest.MatchesCurrentPlatform(out var mismatch))
                {
                    Ui.Error(mismatch);
                    return 1;
                }
            }
            else
            {
                Ui.Warn("The payload has no manifest.json; treating it as a development build.");
            }

            Ui.Step(2, TotalSteps, "Confirming the installation");
            Ui.Info("Files are installed for the current user; no administrator rights are needed.");
            Ui.Info("Your configuration and workspace live in your home directory and are not overwritten.");
            if (!Ui.Ask($"Install {InstallLayout.ProductName} {Version}?", defaultYes: true))
            {
                Ui.Warn("Cancelled. Nothing was changed.");
                return 0;
            }

            if (Directory.Exists(installDirectory)
                && !Ui.Ask("That folder already exists. Replace the installation there?", defaultYes: true))
            {
                Ui.Warn("Cancelled. Nothing was changed.");
                return 0;
            }

            if (!CanWrite(installDirectory))
            {
                Ui.Error($"Cannot write to {installDirectory}.");
                Ui.Info(OperatingSystem.IsWindows()
                    ? "Pass a user-writable folder with --dir, for example %LOCALAPPDATA%\\Programs\\OpenDeviceToolkit."
                    : "Pass a user-writable folder with --dir, or run the setup with sudo.");
                return 1;
            }

            Ui.Step(3, TotalSteps, "Copying program files");
            Ui.Info("From: " + payload.Description);
            var staging = installDirectory + ".staging-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                payload.ExtractTo(staging);
                Ui.Success("Program files copied.");
            }
            catch (Exception ex)
            {
                Ui.Error("Copy failed: " + ex.Message);
                TryDeleteDirectory(staging);
                return 1;
            }

            if (!File.Exists(InstallLayout.CliExecutable(staging)))
            {
                Ui.Error("The payload does not contain the odt program (cli/odt). Nothing was installed.");
                TryDeleteDirectory(staging);
                return 1;
            }

            Ui.Step(4, TotalSteps, "Installing");
            try
            {
                SwapIntoPlace(staging, installDirectory);
            }
            catch (Exception ex)
            {
                Ui.Error("Install failed: " + ex.Message);
                TryDeleteDirectory(staging);
                return 1;
            }

            EnsureExecutables(installDirectory);
            Ui.Success("Program files are in " + installDirectory);

            var record = new InstallRecord
            {
                Version = Version,
                Platform = InstallLayout.CurrentPlatformId,
                InstalledUtc = DateTimeOffset.UtcNow.ToString("O"),
                InstallDirectory = installDirectory
            };

            Ui.Step(5, TotalSteps, "Command line, shortcuts and uninstall");
            if (options.NoPath)
            {
                Ui.Info("Skipped PATH changes (--no-path).");
            }
            else
            {
                try
                {
                    SystemIntegration.AddToUserPath(record, installDirectory, Ui.Info);
                }
                catch (Exception ex)
                {
                    Ui.Warn("Could not update PATH: " + ex.Message);
                }
            }

            if (options.NoShortcuts)
            {
                Ui.Info("Skipped shortcuts (--no-shortcuts).");
            }
            else
            {
                try
                {
                    SystemIntegration.CreateShortcuts(record, desktop: false, Ui.Info);
                }
                catch (Exception ex)
                {
                    Ui.Warn("Could not create shortcuts: " + ex.Message);
                }
            }

            try
            {
                SystemIntegration.CopySetupForUninstall(record, Ui.Info);
            }
            catch (Exception ex)
            {
                Ui.Warn("Could not copy the uninstaller: " + ex.Message);
            }

            record.Save(installDirectory);
            if (OperatingSystem.IsWindows())
                SystemIntegration.RegisterUninstall(record, Ui.Info);

            Ui.Step(6, TotalSteps, "Creating the workspace");
            var workspaceExit = RunCli(installDirectory, new[] { "workspace", "--create" }, quiet: !Ui.Interactive);
            if (workspaceExit == 0)
                Ui.Success("Workspace ready.");
            else
                Ui.Warn("The workspace was not created; run 'odt workspace --create' when you are ready.");

            Ui.Step(7, TotalSteps, "Offline speech model");
            if (options.NoModel)
            {
                Ui.Info("Skipped (--no-model). Download it later with: odt voice --setup");
            }
            else
            {
                var model = options.Model ?? "tiny.en";
                Ui.Info($"Downloading the {model} speech model once (about 75 MB). No account or key is used.");
                var modelExit = RunCli(installDirectory, new[] { "voice", "--setup", "--model", model }, quiet: !Ui.Interactive);

                if (modelExit == 0)
                {
                    record.Model = model;
                    record.Save(installDirectory);
                    Ui.Success("Speech works offline now.");
                }
                else
                {
                    Ui.Warn("The model download did not finish. Speech will work after you run:");
                    Ui.Info("  odt voice --setup");
                }
            }

            Ui.Step(8, TotalSteps, "Verifying");
            var verified = Verify(installDirectory, out var versionLine);
            PrintSummary(installDirectory, verified, versionLine);

            if (verified && options.Launch && OperatingSystem.IsWindows())
                TryLaunchGui(installDirectory);

            return verified ? 0 : 1;
        }
    }

    // ------------------------------------------------------------- uninstall

    public static int Uninstall(SetupOptions options)
    {
        Ui.Interactive = !options.Silent && !options.AssumeYes && !Console.IsInputRedirected;
        Ui.Banner();

        Ui.Step(1, 3, "Removing the installation");
        var installDirectory = Path.GetFullPath(options.Directory ?? InstallLayout.DefaultInstallDirectory);
        Ui.Detail("Install location", installDirectory);

        var record = InstallRecord.TryRead(installDirectory) ?? new InstallRecord
        {
            InstallDirectory = installDirectory
        };

        if (!Ui.Ask("Remove the program files?", defaultYes: true))
        {
            Ui.Warn("Cancelled. Nothing was changed.");
            return 0;
        }

        SystemIntegration.RemoveShortcuts(record, Ui.Info);
        SystemIntegration.RemoveFromUserPath(record, Ui.Info);
        SystemIntegration.UnregisterUninstall(Ui.Info);

        Ui.Step(2, 3, "Deleting files");
        var leftover = DeleteInstallDirectory(installDirectory);
        if (leftover)
        {
            Ui.Warn("Some files could not be removed. Close any running ODT window, then delete the folder manually:");
            Ui.Info("  " + installDirectory);
        }
        else
        {
            Ui.Success("Program files removed.");
        }

        Ui.Step(3, 3, "Your data");
        Ui.Info("Configuration, downloaded speech models and your workspace were left in place.");
        if (options.Purge)
        {
            // --purge is already an explicit instruction, so it does not need a
            // second question in silent mode; an interactive run still confirms.
            var confirmed = !Ui.Interactive
                            || Ui.Ask("Also delete configuration, models and the default workspace? This cannot be undone.", defaultYes: false);

            if (confirmed)
            {
                foreach (var directory in KnownUserDataDirectories())
                {
                    if (TryDeleteDirectory(directory, report: false))
                        Ui.Info("Deleted " + directory);
                }

                Ui.Warn("Custom workspace paths outside the defaults were not touched.");
            }
            else
            {
                Ui.Info("Kept your data.");
            }
        }

        Console.WriteLine();
        Ui.Success("Uninstall finished.");
        return 0;
    }

    // --------------------------------------------------------------- helpers

    private static void SwapIntoPlace(string staging, string destination)
    {
        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        if (File.Exists(destination))
            throw new IOException("The install path is an existing file: " + destination);

        string? backup = null;
        if (Directory.Exists(destination))
        {
            backup = destination + ".old-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            Directory.Move(destination, backup);
        }

        try
        {
            Directory.Move(staging, destination);
        }
        catch
        {
            if (backup is not null && !Directory.Exists(destination) && Directory.Exists(backup))
                Directory.Move(backup, destination);
            throw;
        }

        if (backup is null)
            return;

        try
        {
            Directory.Delete(backup, recursive: true);
        }
        catch (Exception)
        {
            // Upgrading while the old copy is running leaves the old folder behind.
        }
    }

    private static bool CanWrite(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".odt-write-test-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllText(probe, "test");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void EnsureExecutables(string installDirectory)
    {
        if (OperatingSystem.IsWindows())
            return;

        var cli = InstallLayout.CliExecutable(installDirectory);
        if (File.Exists(cli))
            SystemIntegration.EnsureExecutable(cli);

        var desktop = InstallLayout.DesktopExecutable(installDirectory);
        if (File.Exists(desktop))
            SystemIntegration.EnsureExecutable(desktop);
    }

    private static int RunCli(string installDirectory, IReadOnlyList<string> arguments, bool quiet)
    {
        var cli = InstallLayout.CliExecutable(installDirectory);
        if (!File.Exists(cli))
            return -1;

        try
        {
            var startInfo = new ProcessStartInfo(cli) { UseShellExecute = false };
            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            if (quiet)
            {
                startInfo.RedirectStandardOutput = true;
                startInfo.RedirectStandardError = true;
            }

            using var process = Process.Start(startInfo);
            if (process is null)
                return -1;

            if (quiet)
            {
                process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
            }

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static int RunCaptured(string executable, IReadOnlyList<string> arguments, out string output)
    {
        output = string.Empty;
        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo);
            if (process is null)
                return -1;

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            output = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return -1;
        }
    }

    private static bool Verify(string installDirectory, out string versionLine)
    {
        versionLine = string.Empty;
        var cli = InstallLayout.CliExecutable(installDirectory);
        if (!File.Exists(cli))
        {
            Ui.Error("The odt program is missing after installation.");
            return false;
        }

        var exit = RunCaptured(cli, new[] { "--version" }, out var output);
        if (exit != 0 || string.IsNullOrWhiteSpace(output))
        {
            Ui.Error("The installed odt did not start.");
            if (!string.IsNullOrWhiteSpace(output))
                Ui.Info(output.Trim());
            return false;
        }

        versionLine = output.Split('\n')[0].Trim();
        Ui.Success("odt runs: " + versionLine);
        return true;
    }

    private static void PrintSummary(string installDirectory, bool verified, string versionLine)
    {
        var cli = InstallLayout.CliExecutable(installDirectory);
        var app = InstallLayout.FindGui(installDirectory);
        var line = new string('=', 64);

        Console.WriteLine();
        Console.WriteLine(line);
        Console.WriteLine(verified ? "  Installation complete" : "  Installation finished with problems");
        Console.WriteLine(line);
        if (verified)
            Ui.Detail("Version", versionLine);

        Ui.Detail("Program folder", installDirectory);
        Ui.Detail("Command", cli);
        if (app is not null)
            Ui.Detail("Desktop app", app);

        Console.WriteLine();
        Console.WriteLine("  First commands:");
        Ui.Info("odt --help");
        Ui.Info("odt env");
        Ui.Info("odt photo board.jpg --site gemini      (free web AI, no API key)");
        Ui.Info("odt voice --seconds 8 --ask");
        Console.WriteLine();

        if (OperatingSystem.IsWindows())
            Ui.Info("Open a new terminal so the updated PATH is picked up.");
        Ui.Info("Uninstall later with: " + Path.Combine(installDirectory, InstallLayout.SetupExecutableName) + " --uninstall");
    }

    private static void TryLaunchGui(string installDirectory)
    {
        var app = InstallLayout.FindGui(installDirectory);
        if (app is null)
        {
            Ui.Info("No desktop app in this payload; start with odt --help.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(app) { UseShellExecute = true });
            Ui.Info("Started the desktop app.");
        }
        catch (Exception ex)
        {
            Ui.Warn("Could not start the app: " + ex.Message);
        }
    }

    /// <summary>
    /// Deletes the install folder, skipping the running setup binary. The return
    /// value is what actually still exists afterwards, so a successful removal on
    /// Linux never reports a false leftover warning.
    /// </summary>
    private static bool DeleteInstallDirectory(string directory)
    {
        if (!Directory.Exists(directory))
            return false;

        var running = Environment.ProcessPath;

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).ToList())
            {
                if (SystemIntegration.PathsEqual(file, running))
                    continue;

                try
                {
                    File.Delete(file);
                }
                catch (Exception)
                {
                    // The final directory delete may still remove it.
                }
            }

            foreach (var sub in Directory
                         .EnumerateDirectories(directory, "*", SearchOption.AllDirectories)
                         .OrderByDescending(path => path.Length)
                         .ToList())
            {
                try
                {
                    Directory.Delete(sub, recursive: true);
                }
                catch (Exception)
                {
                    // The final directory delete may still remove it.
                }
            }

            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception)
            {
                // A running executable on Windows can keep the folder alive.
            }
        }
        catch (Exception)
        {
            // Report the final state below.
        }

        return Directory.Exists(directory);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception)
        {
            // Best effort only.
        }
    }

    private static bool TryDeleteDirectory(string path, bool report)
    {
        if (!Directory.Exists(path))
            return false;

        try
        {
            Directory.Delete(path, recursive: true);
            return !Directory.Exists(path);
        }
        catch (Exception)
        {
            if (report)
                Ui.Warn("Could not delete " + path);

            return false;
        }
    }

    private static IEnumerable<string> KnownUserDataDirectories()
    {
        var home = InstallLayout.HomeDirectory;

        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            yield return Path.Combine(appData, "OpenDeviceToolkit");
            yield return Path.Combine(localAppData, "OpenDeviceToolkit");
            yield return Path.Combine(documents, "OpenDeviceToolkit");
            yield break;
        }

        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        yield return Path.Combine(
            string.IsNullOrWhiteSpace(configHome) ? Path.Combine(home, ".config") : configHome,
            "opendevicektoolkit");
        yield return Path.Combine(
            string.IsNullOrWhiteSpace(dataHome) ? Path.Combine(home, ".local", "share") : dataHome,
            "opendevicektoolkit");
        yield return Path.Combine(home, "OpenDeviceToolkit");
    }
}
