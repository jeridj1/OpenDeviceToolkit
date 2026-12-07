using System.Runtime.InteropServices;
using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Cli;

internal static class Program
{
    public const string Version = "0.9.0";

    private static async Task<int> Main(string[] args)
    {
        var command = args.Length == 0 ? "help" : args[0].Trim().ToLowerInvariant();
        var rest = args.Skip(1).ToArray();

        try
        {
            switch (command)
            {
                case "help":
                case "--help":
                case "-h":
                    ShowHelp();
                    return 0;
                case "version":
                case "--version":
                case "-v":
                    ShowVersion();
                    return 0;
                case "env":
                    return await Commands.EnvironmentAsync(rest);
                case "usb":
                    return Commands.Usb(rest);
                case "scan":
                    return await Commands.ScanAsync(rest);
                case "inspect":
                    return await Commands.InspectAsync(rest);
                case "deep-scan":
                    return await Commands.DeepScanAsync(rest);
                case "report":
                    return await Commands.ReportAsync(rest);
                case "fastboot":
                    return await Commands.FastbootAsync(rest);
                case "firmware":
                    return await Commands.FirmwareAsync(rest);
                case "pinout":
                    return Commands.Pinout(rest);
                case "research":
                    return await Commands.ResearchAsync(rest);
                case "probe":
                    return await Commands.ProbeAsync(rest);
                case "ai":
                    return await Commands.AiAsync(rest);
                case "voice":
                    return await IntakeCommands.VoiceAsync(rest);
                case "ask":
                    return await IntakeCommands.AskAsync(rest);
                case "plan":
                    return await IntakeCommands.PlanAsync(rest);
                case "pico":
                    return await IntakeCommands.PicoAsync(rest);
                case "photo":
                    return await WebAiCommands.PhotoAsync(rest);
                case "webai":
                    return await WebAiCommands.WebAiAsync(rest);
                case "config":
                    return Commands.ConfigCommand(rest);
                case "workspace":
                    return Commands.WorkspaceCommand(rest);
                default:
                    Ui.Error($"Unknown command '{command}'.");
                    Ui.Info("Run 'odt --help' for the command list.");
                    return 2;
            }
        }
        catch (UsageException ex)
        {
            Ui.Error(ex.Message);
            Ui.Info("Run 'odt --help' for usage.");
            return 2;
        }
        catch (OperationCanceledException)
        {
            Ui.Warn("Cancelled.");
            return 130;
        }
        catch (Exception ex)
        {
            Ui.Error("Error: " + ex.Message);
            Ui.Info(ex.GetType().Name);
            return 1;
        }
    }

    private static int ShowVersion()
    {
        Ui.Line($"Open Device Toolkit (odt) {Version}");
        Ui.Line($"Platform: {PlatformPaths.PlatformName} ({RuntimeInformation.OSArchitecture}), .NET {Environment.Version}");
        Ui.Line($"Workspace: {Config.Current.Workspace.RootPath}");
        return 0;
    }

    private static void ShowHelp()
    {
        Ui.Line("Open Device Toolkit - cross-platform device diagnostics workbench");
        Ui.Line($"Version {Version} - runs on Debian/Ubuntu Linux and Windows 11.");
        Ui.Line();
        Ui.Line("USAGE");
        Ui.Line("  odt <command> [options]");
        Ui.Line();
        Ui.Line("DIAGNOSTICS");
        Ui.Line("  env                       Check the OS, .NET, workspace, ADB, Fastboot, USB and permissions");
        Ui.Line("  usb                       List connected USB devices (Linux /sys, Windows WMI)");
        Ui.Line("  scan                      Detect an Android device over ADB and summarize it");
        Ui.Line("  inspect [--serial S]      Dump every readable Android property");
        Ui.Line("  deep-scan [--serial S]    Run read-only Android probes and write a diagnostic report");
        Ui.Line("  report [--serial S]       Write a device report into the workspace Reports folder");
        Ui.Line();
        Ui.Line("BOOTLOADER / FIRMWARE");
        Ui.Line("  fastboot devices          List devices in fastboot mode");
        Ui.Line("  fastboot getvar <name>    Read one fastboot variable (read-only)");
        Ui.Line("  fastboot reboot --confirm Reboot out of fastboot (state change, needs --confirm)");
        Ui.Line("  firmware validate <file>  Hash a firmware file and check --sha256/--size/--model");
        Ui.Line();
        Ui.Line("HARDWARE / RESEARCH");
        Ui.Line("  pinout [chip|list]        Show known chip pinouts and wiring guidance");
        Ui.Line("  probe [--mock|--port P]   Guided read-only RP2040 probe (real port or --mock)");
        Ui.Line("  research <objective>      Offline-first research on a device or objective");
        Ui.Line("  research <objective> --online   Also query GitHub, XDA and Exploit-DB");
        Ui.Line();
        Ui.Line("VOICE / OBJECTIVE INTAKE (works without any API key)");
        Ui.Line("  ask \"<what you want, in your own words>\"   Parse a goal into kind, target, safety class and gaps");
        Ui.Line("  ask --packet \"...\"         Write a paste-ready AI packet (no key, no account; import the reply)");
        Ui.Line("  ask --import reply.json   Validate and show an AI reply you pasted back");
        Ui.Line("  ask --json \"...\"           Same parse, machine-readable");
        Ui.Line("  plan \"<goal>\"              Goal -> honest next steps (nothing is executed)");
        Ui.Line("  voice --setup             Download a 75 MB offline speech model once (tiny.en default)");
        Ui.Line("  voice --seconds 6 --ask   Record, transcribe locally, then parse the goal");
        Ui.Line("  voice --file note.wav     Transcribe an existing 16 kHz mono WAV");
        Ui.Line("  voice --list-models       Show the model choices and sizes");
        Ui.Line();
        Ui.Line("PICO / RP2040");
        Ui.Line("  pico info                 Show a Pico in BOOTSEL mode (RPI-RP2 volume)");
        Ui.Line("  pico roles                Which Pico roles the firmware really implements");
        Ui.Line("  pico flash --file X.uf2 --confirm   Verify a UF2 and flash it onto the Pico");
        Ui.Line();
        Ui.Line("PHOTOS / FREE WEB AI (no API key)");
        Ui.Line("  photo <img...> [--ask \"...\"]   Send board photos to a free web AI you are signed into");
        Ui.Line("  photo <img...> --manual    Write a paste-ready packet instead of driving a browser");
        Ui.Line("  photo --import reply.txt  Save an answer you pasted back, with the evidence trail");
        Ui.Line("  webai login --site gemini Sign in once in ODT's own browser profile");
        Ui.Line("  webai status              Which browsers were found, and whether a session is live");
        Ui.Line("  webai sites               The supported free sites (aistudio, gemini, chatgpt, copilot, claude)");
        Ui.Line();
        Ui.Line("AI ASSIST (advisory only; never executes anything)");
        Ui.Line("  ai analyze --objective \"...\" [--evidence \"...\"] [--envelope ReadOnly|Reversible|EWasteMode]");
        Ui.Line("  ai key set <provider>     Store an API key (mistral|openai|openrouter); reads from stdin");
        Ui.Line("  ai key list               Show which providers have a stored key");
        Ui.Line("  ai key delete <provider>  Remove a stored key");
        Ui.Line();
        Ui.Line("SETUP");
        Ui.Line("  config                    Show paths and tool locations");
        Ui.Line("  config --set-workspace P  Save the workspace root");
        Ui.Line("  config --set-adb PATH     Save the ADB/platform-tools directory");
        Ui.Line("  workspace [--create]      Show (or create) the workspace directories");
        Ui.Line();
        Ui.Line("EXIT CODES");
        Ui.Line("  0 success   1 failure   2 bad usage   3 needs attention/confirmation   130 cancelled");
        Ui.Line();
        Ui.Line("PATHS");
        Ui.Line($"  Config:    {AppConfig.UserConfigPath}");
        Ui.Line($"  Workspace: {Config.Current.Workspace.RootPath}");
        Ui.Line();
        Ui.Line("NOTES");
        Ui.Line("  * Read-only by default. State-changing operations require explicit --confirm.");
        Ui.Line("  * The desktop GUI (OpenDeviceToolkit.App) is Windows-only; this CLI is the Linux interface.");
        Ui.Line("  * Voice needs a local model (odt voice --setup). No account or API key is used anywhere.");
        Ui.Line("  * ADB/Fastboot come from Android platform-tools: apt install adb fastboot, or Google's zip.");
    }
}
