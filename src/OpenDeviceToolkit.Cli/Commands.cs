using OpenDeviceToolkit.Android;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Ai;
using OpenDeviceToolkit.Core.Firmware;
using OpenDeviceToolkit.Core.Research;
using OpenDeviceToolkit.Hardware;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Cli;

internal static class Commands
{
    private static readonly CommandRunner Runner = new();

    private static Workspace CurrentWorkspace => Config.Current.Workspace.ToWorkspace();

    // ------------------------------------------------------------- environment

    public static async Task<int> EnvironmentAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "help");

        var workspace = CurrentWorkspace;
        var logger = new AppLogger(workspace);
        var diagnostics = new EnvironmentDiagnostics(workspace, Runner, UsbDeviceEnumerator.IsSupported ? new UsbDeviceEnumerator(logger) : null);

        Ui.Header("Environment check");
        var results = await diagnostics.RunAsync();

        foreach (var item in results)
            Ui.Status(item.Status, item.Name, item.Value, item.Evidence);

        var failures = results.Count(r => r.Status == DiagnosticStatus.Fail);
        var warnings = results.Count(r => r.Status == DiagnosticStatus.Warning);

        Ui.Line();
        Ui.Line($"Summary: {results.Count} checks, {failures} failure(s), {warnings} warning(s).");

        if (failures > 0)
        {
            Ui.Error("Fix the failures above before expecting device operations to work.");
            return 1;
        }

        if (warnings > 0)
            Ui.Warn("Warnings do not block read-only inspection, but some features will be unavailable.");
        else
            Ui.Success("Everything ODT checks for is in place.");

        return 0;
    }

    // -------------------------------------------------------------------- usb

    public static int Usb(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "all");

        var workspace = CurrentWorkspace;
        var logger = new AppLogger(workspace);
        var enumerator = new UsbDeviceEnumerator(logger);

        if (!UsbDeviceEnumerator.IsSupported)
        {
            Ui.Error($"USB enumeration is not implemented on {PlatformPaths.PlatformName}.");
            return 1;
        }

        var devices = enumerator.EnumerateDevices();
        var android = enumerator.GetAndroidDevices(devices);

        Ui.Header($"USB devices ({devices.Count})");
        Ui.Info("Backend: " + UsbDeviceEnumerator.BackendDescription);

        foreach (var device in devices)
        {
            var tag = android.Contains(device) ? " [Android/RP2040]" : string.Empty;
            Ui.Line($"  {device.DisplayName}{tag}");
            Ui.Line($"    id       {device.DeviceId}");
            if (!string.IsNullOrWhiteSpace(device.VidPid))
                Ui.Line($"    vid/pid  {device.VidPid}");
            if (!string.IsNullOrWhiteSpace(device.Manufacturer))
                Ui.Line($"    vendor   {device.Manufacturer}");
            if (!string.IsNullOrWhiteSpace(device.LocationInfo))
                Ui.Line($"    location {device.LocationInfo}");
        }

        if (devices.Count == 0)
        {
            Ui.Warn("No USB devices found.");
            Ui.Info("In a container or VM, USB devices must be passed through from the host.");
        }

        Ui.Line();
        Ui.Line($"Android/RP2040 candidates: {android.Count}");
        return 0;
    }

    // ------------------------------------------------------------------- adb

    public static async Task<int> ScanAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "serial");

        var (_, device) = await SelectDeviceAsync(options.Get("serial"));
        if (device is null)
            return 1;

        PrintDeviceSummary(device);
        return 0;
    }

    public static async Task<int> InspectAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "serial");

        var (adb, device) = await SelectDeviceAsync(options.Get("serial"));
        if (adb is null || device is null)
            return 1;

        PrintDeviceSummary(device);

        Ui.Header($"All properties ({device.Properties.Count})");
        foreach (var property in device.Properties.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            Ui.Line($"[{property.Key}]: [{property.Value}]");

        return 0;
    }

    public static async Task<int> DeepScanAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "serial");

        var (adb, device) = await SelectDeviceAsync(options.Get("serial"));
        if (adb is null || device is null)
            return 1;

        var workspace = CurrentWorkspace;
        var logger = new AppLogger(workspace);

        Ui.Header("Deep read-only scan");
        Ui.Info("Only read-only shell commands are used; nothing is modified.");

        var diagnostics = await new AndroidDiagnosticService(adb).RunReadOnlyAsync(device.Serial);
        foreach (var item in diagnostics)
        {
            var label = item.Success ? "PASS" : "FAIL";
            Ui.Line($"[{label}] {item.Name} ({item.Duration.TotalMilliseconds:F0} ms)");
            if (!string.IsNullOrWhiteSpace(item.Output))
                Ui.Line("    " + item.Output.Replace("\r", string.Empty).Replace("\n", "\n    "));
        }

        var capabilities = new AndroidCapabilityAnalyzer().Analyze(device);
        Ui.Header("Capabilities");
        foreach (var capability in capabilities)
            Ui.Line($"[{capability.Status.ToString().ToUpperInvariant()}] {capability.Name} - {capability.Evidence}");

        var plan = new AndroidCapabilityPlanner().Plan(device);
        Ui.Header("Planned operations");
        foreach (var step in plan)
            Ui.Line($"[{(step.Ready ? "READY" : "BLOCKED")}] {step.Name} ({step.Risk}) - {step.Reason}");

        var reportPath = new AndroidDiagnosticReportWriter().Write(workspace, device, diagnostics);
        Ui.Line();
        Ui.Success("Report written to: " + reportPath);

        var failures = diagnostics.Count(d => !d.Success);
        if (failures > 0)
            Ui.Warn($"{failures} probe(s) failed; usually this means the shell lacks permission for that path.");

        return 0;
    }

    public static async Task<int> ReportAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "serial");

        var (_, device) = await SelectDeviceAsync(options.Get("serial"));
        if (device is null)
            return 1;

        var path = new AndroidReportWriter().Write(CurrentWorkspace, device);
        Ui.Success("Report written to: " + path);
        return 0;
    }

    // -------------------------------------------------------------- fastboot

    public static async Task<int> FastbootAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "serial", "confirm");

        var sub = options.Positional.Count > 0 ? options.Positional[0].ToLowerInvariant() : "devices";
        var workspace = CurrentWorkspace;
        var logger = new AppLogger(workspace);
        var tool = new ToolLocator(workspace).Find("fastboot");

        if (!tool.Found || string.IsNullOrWhiteSpace(tool.Path))
        {
            Ui.Error("fastboot was not found.");
            Ui.Info(PlatformPaths.IsLinux
                ? "Install it with: sudo apt install android-sdk-platform-tools  (or add platform-tools to PATH)"
                : "Install Android platform-tools or place fastboot.exe in the workspace Tools folder.");
            return 1;
        }

        var manager = new FastbootManager(Runner, tool.Path);
        if (!await manager.IsAvailableAsync())
        {
            Ui.Error("fastboot was found at " + tool.Path + " but could not be started.");
            return 1;
        }

        var serial = options.Get("serial");

        switch (sub)
        {
            case "devices":
            {
                var devices = await manager.GetDevicesAsync();
                Ui.Header("Fastboot devices");
                if (devices.Count == 0)
                {
                    Ui.Warn("No devices in fastboot mode.");
                    Ui.Info("Boot the device to its bootloader first (usually Volume Down + Power).");
                    return 3;
                }

                foreach (var device in devices)
                    Ui.Line($"  {device.Serial}  {device.State}");
                return 0;
            }

            case "getvar":
            {
                var name = options.Positional.Count > 1 ? options.Positional[1] : options.Get("name");
                if (string.IsNullOrWhiteSpace(name))
                    throw new UsageException("fastboot getvar needs a variable name, e.g. 'odt fastboot getvar product'.");

                var target = await ResolveFastbootSerialAsync(manager, serial);
                if (target is null)
                    return 3;

                var service = new FastbootOperationService(manager);
                var result = await service.GetVarAsync(target, name);
                if (!result.Executed)
                {
                    Ui.Warn(result.Message);
                    return 3;
                }

                Ui.Line($"{name}: {result.Message}");
                return 0;
            }

            case "reboot":
            {
                var target = await ResolveFastbootSerialAsync(manager, serial);
                if (target is null)
                    return 3;

                if (!options.Has("confirm") && !Ui.Confirm($"Reboot device {target} out of fastboot?"))
                    return 3;

                var service = new FastbootOperationService(manager);
                var result = await service.RebootAsync(target, explicitlyConfirmed: true);
                if (!result.Executed)
                {
                    Ui.Warn(result.Message);
                    return 1;
                }

                logger.Info($"fastboot reboot on '{target}' executed.");
                Ui.Success(result.Message);
                return 0;
            }

            default:
                throw new UsageException($"Unknown fastboot command '{sub}'. Use devices, getvar or reboot.");
        }
    }

    // -------------------------------------------------------------- firmware

    public static async Task<int> FirmwareAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "sha256", "size", "model", "device-model");

        var sub = options.Positional.Count > 0 ? options.Positional[0].ToLowerInvariant() : string.Empty;
        if (sub != "validate")
            throw new UsageException("Usage: odt firmware validate <file> [--sha256 H] [--size N] [--model M] [--device-model M]");

        var path = options.Positional.Count > 1 ? options.Positional[1] : null;
        if (string.IsNullOrWhiteSpace(path))
            throw new UsageException("firmware validate needs a file path.");

        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            Ui.Error("File not found: " + full);
            return 1;
        }

        long? expectedSize = null;
        var sizeText = options.Get("size");
        if (!string.IsNullOrWhiteSpace(sizeText))
        {
            if (!long.TryParse(sizeText, out var parsed) || parsed < 0)
                throw new UsageException("--size must be a non-negative byte count.");
            expectedSize = parsed;
        }

        var spec = new FirmwareArtifactSpec(
            ExpectedSha256: options.Get("sha256"),
            ExpectedSize: expectedSize,
            ExpectedModel: options.Get("model"),
            DeviceModel: options.Get("device-model"));

        var service = new FirmwareArtifactService();
        var artifact = await service.AcquireAsync(full);
        var validated = await service.ValidateAsync(artifact, spec);

        Ui.Header("Firmware artifact");
        Ui.Detail("File", validated.FilePath);
        Ui.Detail("Size", validated.Size + " bytes");
        Ui.Detail("SHA-256", validated.Sha256);
        Ui.Detail("Status", validated.ValidationStatus.ToString());
        Ui.Detail("Message", validated.ValidationMessage);

        switch (validated.ValidationStatus)
        {
            case FirmwareValidationStatus.Verified:
                Ui.Success("Artifact matches every supplied expectation.");
                return 0;
            case FirmwareValidationStatus.Unverified:
                Ui.Warn("Nothing was verified: pass --sha256, --size or --model/--device-model to check this file.");
                return 3;
            default:
                Ui.Error("Artifact rejected: " + validated.ValidationStatus);
                return 1;
        }
    }

    // ---------------------------------------------------------------- pinout

    public static int Pinout(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options);

        var query = options.Positional.Count > 0 ? string.Join(' ', options.Positional) : string.Empty;

        if (string.IsNullOrWhiteSpace(query) || query.Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            Ui.Header("Known chip pinouts");
            foreach (var id in PinoutDatabase.GetChipIdentifiers())
                Ui.Line("  " + id);
            Ui.Line();
            Ui.Info("Run 'odt pinout <chip>' for pin functions and RP2040 wiring guidance.");
            return 0;
        }

        var pinout = PinoutDatabase.GetPinout(query);
        if (pinout is null)
        {
            Ui.Error("No pinout found for '" + query + "'.");
            Ui.Info("Run 'odt pinout list' to see the known chips.");
            return 3;
        }

        Ui.Header(pinout.Name);
        Ui.Detail("Manufacturer", pinout.Manufacturer);
        Ui.Detail("Description", pinout.Description);

        foreach (var iface in pinout.ProgrammingInterfaces)
        {
            Ui.Section(iface.Type + " interface");
            if (iface.ClockPin.HasValue)
                Ui.Detail("Clock pin", iface.ClockPin.ToString());
            if (iface.DataPin.HasValue)
                Ui.Detail("Data pin", iface.DataPin.ToString());
            Ui.Detail("Voltage", iface.Voltage + " V");
            Ui.Detail("Notes", iface.Notes);
            Ui.Line();
            Ui.Line(PinoutDatabase.GetWiringInstructions(query, iface.Type));
        }

        Ui.Warn("Verify voltages with a meter before connecting anything. RP2040 GPIO is not 5V tolerant.");
        return 0;
    }

    // -------------------------------------------------------------- research

    public static async Task<int> ResearchAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "online", "offline", "device");

        var objective = string.Join(' ', options.Positional).Trim();
        if (string.IsNullOrWhiteSpace(objective))
            throw new UsageException("research needs an objective, e.g. 'odt research \"LG V50 bootloader unlock\"'.");

        var workspace = CurrentWorkspace;
        var logger = new AppLogger(workspace);
        using var engine = new ResearchEngine(workspace, logger, Runner);

        var online = options.Has("online") && !options.Has("offline");
        if (!online)
        {
            foreach (var source in engine.Sources.Where(s => s is not OfflineResearcher).ToList())
                engine.RemoveSource(source);
        }

        var device = options.Get("device");
        var session = engine.StartSession(device ?? "unidentified", objective);

        Ui.Header("Research");
        Ui.Detail("Objective", objective);
        Ui.Detail("Device", device ?? "unidentified");
        Ui.Detail("Sources", string.Join(", ", engine.Sources.Select(s => s.Name)));

        var results = await engine.SearchAsync(objective);
        var hypotheses = engine.GenerateHypotheses(results);

        Ui.Line();
        if (results.Count == 0)
            Ui.Warn("No results. Offline knowledge covers only a few device families; try --online.");
        foreach (var result in results)
        {
            Ui.Line($"[{result.EstimatedRisk}] {result.Display}");
            if (!string.IsNullOrWhiteSpace(result.Url))
                Ui.Line("    " + result.Url);
        }

        Ui.Line();
        Ui.Line($"Hypotheses ({hypotheses.Count}):");
        foreach (var hypothesis in hypotheses.OrderByDescending(h => h.Confidence))
            Ui.Line($"  - {hypothesis.Description} (confidence {hypothesis.Confidence:P0}, risk {hypothesis.Risk})");

        Ui.Line();
        Ui.Warn("Research output is unverified knowledge, not a procedure. Treat every method as a hypothesis to validate.");
        Ui.Info("Nothing was executed. Consequential operations are performed through guarded commands only.");

        engine.EndSession(ResearchStatus.Completed);
        return 0;
    }

    // ----------------------------------------------------------------- probe

    public static async Task<int> ProbeAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "mock", "port", "target", "baud");

        var target = options.Get("target", "Auto-detect")!;
        var useMock = options.Has("mock");
        var port = options.Get("port");

        var baud = SerialRp2040Controller.DefaultBaudRate;
        var baudText = options.Get("baud");
        if (!string.IsNullOrWhiteSpace(baudText) && (!int.TryParse(baudText, out baud) || baud <= 0))
            throw new UsageException("--baud must be a positive integer.");

        IRp2040Controller controller;
        if (useMock)
        {
            controller = new MockRp2040Controller();
            Ui.Warn("Using the mock controller: every reading below is synthetic and is NOT evidence about real hardware.");
        }
        else if (!string.IsNullOrWhiteSpace(port))
        {
            controller = new SerialRp2040Controller(port, baud);
        }
        else
        {
            var detected = Rp2040ControllerFactory.FindLikelyPicoPort();
            controller = new SerialRp2040Controller(detected, baud);
            Ui.Info(detected is null
                ? "No serial port detected; the probe will fail unless one appears."
                : "Using serial port " + detected);
        }

        using (controller)
        {
            Ui.Header("Guided RP2040 probe");
            Ui.Detail("Target", target);
            var transportText = useMock
                ? "mock (synthetic data)"
                : "serial " + (controller is SerialRp2040Controller serial ? serial.PortName ?? "(auto-detect)" : "(auto-detect)");
            Ui.Detail("Transport", transportText);

            var workflow = new ProbeWorkflow(controller);
            var result = await workflow.RunAsync(new ProbeTarget(target));

            Ui.Line();
            Ui.Detail("Connected", result.Connected.ToString());

            Ui.Section("Connection guidance");
            foreach (var line in result.ConnectionGuidance)
                Ui.Line("  " + line);

            Ui.Section("Observations");
            foreach (var observation in result.Observations)
                Ui.Line($"  [{(observation.Success ? "OK" : "FAIL")}] {observation.Name}: {observation.Value}");

            Ui.Section("Inferred capabilities");
            foreach (var capability in result.Capabilities)
                Ui.Line($"  [{(capability.Available ? "YES" : "NO ")}] {capability.Name} - {capability.Evidence}");

            if (result.Notes.Count > 0)
            {
                Ui.Section("Notes");
                foreach (var note in result.Notes)
                    Ui.Line("  " + note);
            }

            if (!result.Connected)
            {
                Ui.Error("The bridge did not connect. Nothing was driven.");
                Ui.Info("Check the Pico is flashed with the ODT firmware, then check the port and dialout group.");
                return 1;
            }

            Ui.Line();
            Ui.Success("Probe complete. All measurements were read-only.");
            return 0;
        }
    }

    // -------------------------------------------------------------------- ai

    public static async Task<int> AiAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "objective", "evidence", "envelope", "target");

        var sub = options.Positional.Count > 0 ? options.Positional[0].ToLowerInvariant() : "analyze";

        if (sub == "key")
            return AiKeyCommand(options);

        if (sub != "analyze")
            throw new UsageException("Usage: odt ai analyze|key ...");

        var objective = options.Get("objective") ?? string.Join(' ', options.Positional.Skip(1)).Trim();
        var evidence = options.Get("evidence", string.Empty)!;
        if (string.IsNullOrWhiteSpace(objective) && string.IsNullOrWhiteSpace(evidence))
            throw new UsageException("ai analyze needs --objective \"...\" and/or --evidence \"...\".");

        if (!Enum.TryParse<RiskLevel>(options.Get("envelope", "ReadOnly"), ignoreCase: true, out var envelope) || !Enum.IsDefined(envelope))
            throw new UsageException("--envelope must be one of: ReadOnly, Reversible, PersistentWrite, PotentialBrick, EWasteMode.");

        var request = new AiRequest
        {
            Objective = objective,
            DiagnosticContext = evidence,
            TargetSummary = options.Get("target", "Operator-provided hardware (see evidence)")!,
            AuthorizedEnvelope = envelope
        };

        var router = AiRouter.FromConfig(Config.Current);
        Ui.Header("AI assist");
        Ui.Detail("Providers", router.Providers.Count == 0 ? "(none configured)" : string.Join(", ", router.Providers.Select(p => p.DisplayName + (p.IsConfigured ? " [ready]" : " [no key]"))));
        Ui.Detail("Envelope", envelope.ToString());

        var result = await router.AnalyzeAsync(request);

        if (result.Status != AiRouterStatus.Ok || result.Recommendation is null)
        {
            Ui.Warn(result.Message);
            foreach (var error in result.ProviderErrors)
                Ui.Info("  " + error);
            if (result.Status == AiRouterStatus.NoProviderConfigured)
            {
                Ui.Info("Install Ollama (fully local) or store a key: odt ai key set mistral");
                Ui.Info("Keys are stored with " + AiKeyStore.ProtectionDescription + " in " + new AiKeyStore().StorePath);
            }
            return 1;
        }

        var recommendation = result.Recommendation;
        Ui.Success(result.Message);
        Ui.Line();
        Ui.Section("Summary");
        Ui.Line(recommendation.Summary);

        foreach (var warning in recommendation.Warnings)
            Ui.Warn("  ! " + warning);

        Ui.Section("Proposed actions (advisory only)");
        foreach (var action in recommendation.Actions)
        {
            var status = action.Status switch
            {
                AiActionStatus.BlockedByEnvelope => "BLOCKED - above the authorized envelope",
                AiActionStatus.Malformed => "REJECTED - failed validation",
                _ => "PROPOSED"
            };
            Ui.Line($"  [{action.Risk}] {status}");
            Ui.Line("    " + action.Description);
            Ui.Line("    instrument: " + action.Mode);
            if (action.Parameters.Count > 0)
                Ui.Line("    parameters: " + string.Join(", ", action.Parameters.Select(p => p.Key + "=" + p.Value)));
            if (!string.IsNullOrWhiteSpace(action.StatusReason))
                Ui.Line("    reason: " + action.StatusReason);
        }

        Ui.Line();
        Ui.Warn("AI output is untrusted advice. ODT does not execute it; any action still needs the normal guarded command.");
        return 0;
    }

    private static int AiKeyCommand(CommandOptions options)
    {
        var store = new AiKeyStore();
        var action = options.Positional.Count > 1 ? options.Positional[1].ToLowerInvariant() : "list";

        if (action == "list")
        {
            Ui.Header("AI provider keys");
            Ui.Detail("Store", store.StorePath);
            Ui.Detail("Protection", AiKeyStore.ProtectionDescription);
            var stored = store.GetStoredProviders();
            Ui.Detail("Stored", stored.Count == 0 ? "(none)" : string.Join(", ", stored));
            return 0;
        }

        var providerText = options.Positional.Count > 2 ? options.Positional[2] : string.Empty;
        if (string.IsNullOrWhiteSpace(providerText))
            throw new UsageException("Specify a provider: mistral, openai or openrouter.");

        if (!TryParseCloudProvider(providerText, out var provider))
            throw new UsageException($"'{providerText}' is not a cloud provider. Use mistral, openai or openrouter (Ollama needs no key).");

        if (action == "delete")
        {
            store.DeleteKey(provider);
            Ui.Success($"Removed the stored {provider} key.");
            return 0;
        }

        if (action != "set")
            throw new UsageException("Usage: odt ai key set|list|delete <provider>");

        var key = Ui.ReadSecret($"API key for {provider} (input hidden): ");
        if (string.IsNullOrWhiteSpace(key))
        {
            Ui.Error("No key provided.");
            return 1;
        }

        store.SaveKey(provider, key);
        Ui.Success($"Stored the {provider} key in {store.StorePath} ({AiKeyStore.ProtectionDescription}).");
        return 0;
    }

    private static bool TryParseCloudProvider(string text, out AiProviderKind provider)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "mistral":
                provider = AiProviderKind.Mistral;
                return true;
            case "openai":
            case "open-ai":
                provider = AiProviderKind.OpenAi;
                return true;
            case "openrouter":
            case "open-router":
                provider = AiProviderKind.OpenRouter;
                return true;
            default:
                provider = AiProviderKind.None;
                return false;
        }
    }

    // ---------------------------------------------------------------- config

    public static int ConfigCommand(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "set-workspace", "set-adb");

        var config = Config.Current;
        var changed = false;

        var workspace = options.Get("set-workspace");
        if (!string.IsNullOrWhiteSpace(workspace))
        {
            config.Workspace.RootPath = Path.GetFullPath(workspace);
            changed = true;
        }

        var adbPath = options.Get("set-adb");
        if (!string.IsNullOrWhiteSpace(adbPath))
        {
            config.Adb.CustomPath = Path.GetFullPath(adbPath);
            changed = true;
        }

        if (changed)
        {
            config.Save();
            Ui.Success("Configuration saved to " + AppConfig.UserConfigPath);
        }

        Ui.Header("Configuration");
        Ui.Detail("Loaded from", AppConfig.LoadedFrom ?? "defaults (no file yet)");
        Ui.Detail("User config", AppConfig.UserConfigPath);
        Ui.Detail("Bundled config", AppConfig.BundledConfigPath);
        Ui.Detail("Workspace", config.Workspace.RootPath);
        Ui.Detail("ADB custom path", config.Adb.CustomPath ?? "(not set)");
        Ui.Detail("AI providers", string.Join(" > ", config.Ai.ProviderPriority));
        Ui.Detail("Secret store", new AiKeyStore().StorePath);

        var locator = new ToolLocator(CurrentWorkspace);
        var adb = locator.Find("adb");
        var fastboot = locator.Find("fastboot");
        Ui.Detail("adb", adb.Found ? adb.Path! : "not found");
        Ui.Detail("fastboot", fastboot.Found ? fastboot.Path! : "not found");

        if (!adb.Found)
        {
            Ui.Line();
            Ui.Warn(PlatformPaths.IsLinux
                ? "Install platform-tools: sudo apt install adb fastboot  (or unzip Google's platform-tools and set --set-adb)"
                : "Install Android platform-tools or set --set-adb to the folder containing adb.exe.");
        }

        return 0;
    }

    public static int WorkspaceCommand(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "create");

        var workspace = CurrentWorkspace;
        Ui.Header("Workspace");
        Ui.Detail("Root", workspace.Root);
        Ui.Detail("Reports", workspace.Reports);
        Ui.Detail("Logs", workspace.Logs);
        Ui.Detail("Backups", workspace.Backups);
        Ui.Detail("Firmware", workspace.Firmware);
        Ui.Detail("Tools", workspace.Tools);

        if (options.Has("create"))
        {
            workspace.EnsureDirectories();
            Ui.Success("Workspace directories are ready.");
        }
        else if (!Directory.Exists(workspace.Root))
        {
            Ui.Warn("Workspace does not exist yet. Run 'odt workspace --create'.");
        }

        return 0;
    }

    // --------------------------------------------------------------- helpers

    private static void RejectUnknown(CommandOptions options, params string[] allowed)
    {
        var unknown = options.Unknown(allowed);
        if (unknown.Count > 0)
            throw new UsageException("Unknown option(s): " + string.Join(", ", unknown.Select(u => "--" + u)));
    }

    private static async Task<(AdbManager? Adb, AndroidDevice? Device)> SelectDeviceAsync(string? serial)
    {
        var workspace = CurrentWorkspace;
        workspace.EnsureDirectories();
        var tool = new ToolLocator(workspace).Find("adb");

        if (!tool.Found || string.IsNullOrWhiteSpace(tool.Path))
        {
            Ui.Error("ADB was not found.");
            Ui.Info(PlatformPaths.IsLinux
                ? "Install it with: sudo apt install adb   (or add platform-tools to PATH)"
                : "Install Android platform-tools or place adb.exe in the workspace Tools folder.");
            return (null, null);
        }

        var adb = new AdbManager(Runner, tool.Path);
        if (!await adb.IsAvailableAsync())
        {
            Ui.Error("ADB was found at " + tool.Path + " but could not be started.");
            return (null, null);
        }

        var devices = await adb.GetDevicesAsync();
        if (devices.Count == 0)
        {
            Ui.Warn("No Android device detected.");
            Ui.Info("Connect the device with USB debugging enabled and authorize this computer.");
            return (null, null);
        }

        var selected = string.IsNullOrWhiteSpace(serial)
            ? devices.FirstOrDefault(d => d.State == DeviceConnectionState.Connected)
            : devices.FirstOrDefault(d => d.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase));

        if (selected.Serial is null)
        {
            Ui.Error(string.IsNullOrWhiteSpace(serial)
                ? "No device is in the 'device' state."
                : $"No device with serial '{serial}' was found.");
            foreach (var candidate in devices)
                Ui.Info($"  {candidate.Serial}  {candidate.State}");
            Ui.Info("If the state is 'unauthorized', accept the USB debugging prompt on the phone.");
            return (null, null);
        }

        if (selected.State != DeviceConnectionState.Connected)
        {
            Ui.Error($"Device {selected.Serial} is {selected.State}, not online.");
            return (null, null);
        }

        var device = await adb.InspectAsync(selected.Serial);
        if (device is null)
        {
            Ui.Error("ADB reported the device but reading its properties failed.");
            return (null, null);
        }

        return (adb, device);
    }

    private static async Task<string?> ResolveFastbootSerialAsync(FastbootManager manager, string? serial)
    {
        if (!string.IsNullOrWhiteSpace(serial))
            return serial;

        var devices = await manager.GetDevicesAsync();
        if (devices.Count == 0)
        {
            Ui.Warn("No device in fastboot mode.");
            return null;
        }

        return devices[0].Serial;
    }

    private static void PrintDeviceSummary(AndroidDevice device)
    {
        Ui.Header("Android device");
        Ui.Detail("Serial", device.Serial);
        Ui.Detail("Manufacturer", device.Manufacturer);
        Ui.Detail("Model", device.Model);
        Ui.Detail("Android", device.AndroidVersion);
        Ui.Detail("Security patch", device.SecurityPatch);
        Ui.Detail("Build ID", device.BuildId);
        Ui.Detail("Software", device.SoftwareVersion);
        Ui.Detail("Platform", device.Platform);
        Ui.Detail("Hardware", device.Hardware);
        Ui.Detail("Verified boot", device.BootState);
        Ui.Detail("Flash locked", device.FlashLocked);
        Ui.Detail("Slot", device.Slot);
        Ui.Line();
        Ui.Info("Everything above is read-only. Nothing was changed on the device.");
    }
}
