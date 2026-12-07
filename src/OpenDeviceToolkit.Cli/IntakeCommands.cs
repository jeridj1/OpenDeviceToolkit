using System.Text.Json;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Ai;
using OpenDeviceToolkit.Core.Audio;
using OpenDeviceToolkit.Core.Intake;
using OpenDeviceToolkit.Core.Research;
using OpenDeviceToolkit.Hardware.Rp2040;
using OpenDeviceToolkit.Voice;

namespace OpenDeviceToolkit.Cli;

/// <summary>
/// Voice and objective intake: the front door. Everything here works without
/// an API key; voice needs a local model file, and the model-assisted path is
/// opt-in and validated exactly like a cloud provider reply.
/// </summary>
internal static class IntakeCommands
{
    // ------------------------------------------------------------------ voice

    public static async Task<int> VoiceAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "file", "seconds", "device", "model", "language", "setup", "ask", "speak", "list-models");

        if (options.Has("list-models"))
        {
            Ui.Header("Speech models (none are bundled)");
            foreach (var model in SpeechModelCatalog.All)
                Ui.Line("  " + model.Describe());
            Ui.Line();
            Ui.Info($"Download one with: odt voice --setup --model {SpeechModelCatalog.Default.Id}");
            Ui.Info($"Models live in: {SpeechModelCatalog.ModelsDirectory}");
            return 0;
        }

        if (options.Has("setup"))
        {
            var id = options.Get("model") ?? SpeechModelCatalog.Default.Id;
            var model = SpeechModelCatalog.Find(id);
            if (model is null)
            {
                Ui.Error($"Unknown model '{id}'. Use: {string.Join(", ", SpeechModelCatalog.All.Select(m => m.Id))}");
                return 2;
            }

            Ui.Header($"Downloading {model.Id}");
            Ui.Detail("Source", model.Url);
            Ui.Detail("Target", Path.Combine(SpeechModelCatalog.ModelsDirectory, model.FileName));
            try
            {
                var progress = new Progress<string>(p => Ui.Info(p));
                var path = await WhisperTranscriber.DownloadModelAsync(model, progress).ConfigureAwait(false);
                Ui.Success($"Model ready: {path}");
                Ui.Info("Speech now works offline. No account or key is involved.");
                return 0;
            }
            catch (Exception ex)
            {
                Ui.Error("Download failed: " + ex.Message);
                Ui.Info($"You can also copy {model.FileName} there manually (same file, any source).");
                return 1;
            }
        }

        var modelPath = options.Get("model") ?? WhisperTranscriber.FindInstalledModel() ?? WhisperTranscriber.DefaultModelPath();
        var language = options.Get("language", "en") ?? "en";
        var transcriber = new WhisperTranscriber(modelPath, language);

        string wavPath;
        if (options.Has("file"))
        {
            wavPath = options.Require("file");
            if (!File.Exists(wavPath))
            {
                Ui.Error($"Audio file not found: {wavPath}");
                return 1;
            }
        }
        else
        {
            var seconds = 6;
            var secondsText = options.Get("seconds");
            if (secondsText is not null && (!int.TryParse(secondsText, out seconds) || seconds < 1 || seconds > 120))
            {
                Ui.Error("--seconds must be between 1 and 120.");
                return 2;
            }

            var clip = Path.Combine(Path.GetTempPath(), $"odt-voice-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
            Ui.Header("Recording");
            Ui.Info($"Speak now ({seconds}s)...");
            var recorded = await AudioRecorder.RecordAsync(seconds, clip, options.Get("device")).ConfigureAwait(false);
            if (!recorded.Ok)
            {
                Ui.Error(recorded.Message);
                return 1;
            }
            wavPath = recorded.Path;
        }

        var audio = WavInfo.Read(wavPath);
        Ui.Detail("Audio", audio.Describe());

        var result = await transcriber.TranscribeAsync(wavPath).ConfigureAwait(false);
        if (result.Status != TranscriptionStatus.Ok)
        {
            Ui.Error(result.Message);
            if (result.Status == TranscriptionStatus.ModelMissing && !transcriber.IsReady)
                Ui.Info("Run: odt voice --setup    (one-time, 75 MB, works offline afterwards)");
            return result.Status == TranscriptionStatus.ModelMissing ? 3 : 1;
        }

        Ui.Header("Transcript");
        Ui.Line(result.Text);

        if (options.Has("ask"))
        {
            var objective = ObjectiveParser.Parse(result.Text, IntakeSource.Voice);
            PrintObjective(objective);
            if (options.Has("speak"))
                SpeechOutput.Speak($"{objective.KindLabel}. {string.Join(" ", objective.MissingInformation)}");
        }
        else if (options.Has("speak"))
        {
            SpeechOutput.Speak(result.Text);
        }

        return 0;
    }

    // -------------------------------------------------------------------- ask

    public static async Task<int> AskAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "text", "file", "import", "packet", "json", "speak", "evidence", "envelope");

        if (options.Has("import"))
        {
            var path = options.Require("import");
            if (!File.Exists(path))
            {
                Ui.Error($"Reply file not found: {path}");
                return 1;
            }

            var reply = ManualAiBridge.ParseReply(await File.ReadAllTextAsync(path).ConfigureAwait(false));
            PrintRecommendation(reply);
            return reply.Actions.Count > 0 || !string.IsNullOrWhiteSpace(reply.Summary) ? 0 : 1;
        }

        var text = options.Get("text") ?? string.Join(" ", options.Positional).Trim();
        IntakeSource source = IntakeSource.Text;

        if (text.Length == 0 && options.Has("file"))
        {
            var file = options.Require("file");
            if (!File.Exists(file))
            {
                Ui.Error($"File not found: {file}");
                return 1;
            }

            if (Path.GetExtension(file).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            {
                var modelPath = WhisperTranscriber.FindInstalledModel() ?? WhisperTranscriber.DefaultModelPath();
                var transcribed = await new WhisperTranscriber(modelPath).TranscribeAsync(file).ConfigureAwait(false);
                if (transcribed.Status != TranscriptionStatus.Ok)
                {
                    Ui.Error(transcribed.Message);
                    return 3;
                }
                text = transcribed.Text;
                source = IntakeSource.Voice;
                Ui.Detail("Transcript", text);
            }
            else
            {
                text = (await File.ReadAllTextAsync(file).ConfigureAwait(false)).Trim();
            }
        }

        if (text.Length == 0)
        {
            Ui.Error("Nothing to work with.");
            Ui.Info("Try: odt ask \"I have an old wheelchair controller I want to drive a mower with\"");
            Ui.Info("  or: odt ask --file note.wav      (spoken, needs a model)");
            Ui.Info("  or: odt ask --import reply.json  (paste back an AI reply)");
            return 2;
        }

        var objective = ObjectiveParser.Parse(text, source);

        if (options.Has("json"))
        {
            Ui.Line(JsonSerializer.Serialize(new
            {
                objective.RawText,
                kind = objective.KindLabel,
                objective.TargetHint,
                objective.Constraints,
                safety = objective.SafetyClass.ToString(),
                objective.Confidence,
                objective.MissingInformation,
                source = objective.Source.ToString(),
                objective.NeedsClarification
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        else
        {
            PrintObjective(objective);
        }

        if (options.Has("packet"))
        {
            var envelopeText = options.Get("envelope", "ReadOnly") ?? "ReadOnly";
            if (!Enum.TryParse<RiskLevel>(envelopeText, ignoreCase: true, out var envelope) || !Enum.IsDefined(envelope))
            {
                Ui.Error($"Unknown --envelope '{envelopeText}'. Use ReadOnly, Reversible, PersistentWrite or PotentialBrick.");
                return 2;
            }

            var request = new AiRequest
            {
                Objective = text,
                TargetSummary = objective.TargetHint,
                DiagnosticContext = options.Get("evidence", string.Empty) ?? string.Empty,
                AuthorizedEnvelope = envelope
            };

            var reports = Path.Combine(Config.Current.Workspace.RootPath, "Reports");
            var packetPath = ManualAiBridge.WritePacket(reports, ManualAiBridge.BuildPacket(request));
            Ui.Header("AI packet written");
            Ui.Detail("File", packetPath);
            Ui.Info("Paste its contents into any AI chat you already use (no key, no account).");
            Ui.Info("Then save the JSON reply and run: odt ask --import <reply.json>");
        }

        if (options.Has("speak"))
        {
            var spoken = objective.NeedsClarification && objective.MissingInformation.Count > 0
                ? string.Join(" ", objective.MissingInformation)
                : $"Goal understood: {objective.KindLabel} {objective.TargetHint}.";
            SpeechOutput.Speak(spoken);
        }

        return 0;
    }

    // ------------------------------------------------------------------- plan

    public static async Task<int> PlanAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "text", "file", "json");

        var text = options.Get("text") ?? string.Join(" ", options.Positional).Trim();
        if (text.Length == 0)
        {
            Ui.Error("Describe what you want, in your own words.");
            Ui.Info("Example: odt plan \"work out what the joystick talks to so I can drive a mower safely\"");
            return 2;
        }

        var objective = ObjectiveParser.Parse(text);
        PrintObjective(objective);

        if (objective.NeedsClarification)
        {
            Ui.Header("Blocked on missing information");
            Ui.Info("Answer these and the plan becomes concrete. ODT will not guess a device capability.");
            return 0;
        }

        Ui.Header("Suggested next steps (nothing is executed)");
        foreach (var step in BuildPlan(objective))
            Ui.Line("  " + step);

        Ui.Line();
        Ui.Info("Evidence first: odt usb / odt inspect / odt pinout / odt research \"" + objective.TargetHint + "\" --offline");
        Ui.Info("For model help without a key: odt ask --packet \"" + text + "\"");

        await Task.CompletedTask.ConfigureAwait(false);
        return 0;
    }

    private static IEnumerable<string> BuildPlan(ObjectiveRequest objective)
    {
        var target = string.IsNullOrWhiteSpace(objective.TargetHint) ? "the target" : objective.TargetHint;

        switch (objective.Kind)
        {
            case ObjectiveKind.Identify:
                yield return "1. Photograph both sides of the board and note every silkscreen marking.";
                yield return "2. odt usb - list what the device presents when plugged in (VID/PID is often decisive).";
                yield return "3. Read the main chip markings; odt pinout <chip> if a family is recognised.";
                yield return "4. Record anything unmarked as unknown. Do not probe a pin whose voltage is unknown.";
                break;

            case ObjectiveKind.Inspect:
                yield return "1. odt inspect (Android) or odt usb for a raw inventory.";
                yield return "2. odt deep-scan for read-only probes; report to the workspace.";
                yield return "3. Keep the workspace report as evidence for later steps.";
                break;

            case ObjectiveKind.Backup:
                yield return "1. Confirm the read path is non-destructive (no unlock, no erase) before reading flash.";
                yield return "2. Record chip model, voltage and package before attaching anything.";
                yield return "3. Hash what you read and store the hash with the image (odt firmware validate).";
                yield return "4. Keep the original untouched until a restore path is proven.";
                break;

            case ObjectiveKind.Analyze:
                yield return "1. Identify the bus electrically first: idle levels, pull-ups, differential pairs.";
                yield return "2. Passive capture only until the protocol is understood (odt probe / CAPTURE).";
                yield return "3. Measure timing against the datasheet before trusting any decode.";
                yield return "4. Write down what is unknown; do not label a pin you have not verified.";
                break;

            case ObjectiveKind.Unlock:
                yield return "1. Establish exactly which privilege boundary you need (debug access, bootloader, root).";
                yield return "2. Check for a supported, documented path before considering anything experimental.";
                yield return "3. Treat every published exploit as a hypothesis: verify it applies to this exact firmware.";
                yield return "4. Only with an authorised, backed-up device: attempt the least invasive path first.";
                break;

            case ObjectiveKind.Program:
                yield return "1. Identify the programming interface (SWD, UART bootloader, SPI flash, ISP).";
                yield return "2. Confirm target voltage and never drive a pin before measuring it.";
                yield return "3. Take a full backup and verify it (odt firmware validate <file> --sha256 ...).";
                yield return "4. Write, then verify the written image against the intended hash.";
                break;

            case ObjectiveKind.Repair:
                yield return "1. Establish whether the fault is power, clock, firmware or hardware.";
                yield return "2. Read-only diagnostics first; a working backup makes every later step reversible.";
                yield return "3. Recovery paths only from documented sources for this exact model.";
                break;

            case ObjectiveKind.Repurpose:
                yield return "1. Separate what still works from what is proprietary: motors, drivers, sensors, UI.";
                yield return "2. Never remove an OEM safety function (brake, current limit, E-stop) without a replacement.";
                yield return "3. Keep the OEM controller as the power stage; inject commands instead of rewiring power.";
                yield return "4. Add a hardware E-stop and watchdog outside all software before anything moves.";
                yield return "5. Test on blocks with the wheels off the ground, at reduced current, before real use.";
                break;

            default:
                yield return $"1. Gather evidence about {target} before planning any change.";
                break;
        }
    }

    // ------------------------------------------------------------------- pico

    public static async Task<int> PicoAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "confirm", "file");

        var action = options.Positional.Count > 0 ? options.Positional[0].ToLowerInvariant() : "info";

        if (action is "roles" or "list")
        {
            Ui.Header("Pico roles");
            foreach (var role in PicoBootloader.Roles)
                Ui.Status(role.Implemented ? DiagnosticStatus.Pass : DiagnosticStatus.Unknown,
                    role.Id + " - " + role.Name,
                    role.Implemented ? "implemented" : "not implemented",
                    role.Notes);
            Ui.Line();
            Ui.Info("Only implemented roles can be flashed today; the rest are stated as unavailable on purpose.");
            return 0;
        }

        if (action is "info")
        {
            var volumes = PicoBootloader.FindBootloaderVolumes();
            Ui.Header("Pico bootloader");
            if (volumes.Count == 0)
            {
                Ui.Warn("No RP2040/RP2350 bootloader volume found. Hold BOOTSEL while plugging the Pico in.");
                Ui.Info("Then run: odt pico flash --file <firmware.uf2> --confirm");
                return 0;
            }

            foreach (var volume in volumes)
            {
                Ui.Detail("Volume", volume.RootPath);
                Ui.Detail("Label", volume.Label);
                if (volume.BoardInfo.Length > 0) Ui.Detail("Board", volume.BoardInfo);
            }
            return 0;
        }

        if (action == "flash")
        {
            var file = options.Get("file") ?? (options.Positional.Count > 1 ? options.Positional[1] : null);
            if (string.IsNullOrWhiteSpace(file))
            {
                Ui.Error("Usage: odt pico flash --file <firmware.uf2> --confirm");
                return 2;
            }

            if (!options.Has("confirm"))
            {
                Ui.Warn("Flashing replaces the firmware on the Pico. Re-run with --confirm to proceed.");
                return 3;
            }

            var info = PicoBootloader.Inspect(file);
            if (!info.IsValid)
            {
                Ui.Error("Not a usable UF2: " + info.Reason);
                return 1;
            }

            Ui.Header("Flashing");
            Ui.Detail("Image", file);
            Ui.Detail("Blocks", info.Blocks.ToString());
            Ui.Detail("Bytes", info.Bytes.ToString());

            var result = await PicoBootloader.FlashAsync(file, PicoBootloader.FindBootloaderVolumes()).ConfigureAwait(false);
            if (!result.Ok)
            {
                Ui.Error(result.Message);
                return 1;
            }

            Ui.Success(result.Message);
            return 0;
        }

        Ui.Error($"Unknown pico action '{action}'. Use: info, roles, flash --file <uf2> --confirm");
        return 2;
    }

    // ---------------------------------------------------------------- helpers

    private static void PrintObjective(ObjectiveRequest objective)
    {
        Ui.Header("Objective");
        Ui.Detail("Heard", objective.RawText);
        Ui.Detail("Goal", objective.KindLabel);
        Ui.Detail("Target", objective.TargetHint.Length == 0 ? "(unknown)" : objective.TargetHint);
        Ui.Detail("Safety class", objective.SafetyClass.ToString());
        Ui.Detail("Confidence", $"{objective.Confidence:P0} ({(objective.Source == IntakeSource.Voice ? "voice" : "text")})");

        if (objective.Constraints.Count > 0)
        {
            Ui.Detail("Constraints", string.Empty);
            foreach (var constraint in objective.Constraints)
                Ui.Line("    - " + constraint);
        }

        if (objective.MissingInformation.Count > 0)
        {
            Ui.Header("Still needed");
            foreach (var question in objective.MissingInformation)
                Ui.Line("  ? " + question);
        }
        else if (!objective.NeedsClarification)
        {
            Ui.Success("Enough to start: the goal and target are both clear.");
        }

        if (objective.MayModifyDevice)
            Ui.Warn("This goal can change stored state; every operation still needs --confirm and a backup.");
    }

    private static void PrintRecommendation(AiRecommendation recommendation)
    {
        Ui.Header("AI reply");
        if (!string.IsNullOrWhiteSpace(recommendation.Summary))
            Ui.Line(recommendation.Summary);

        if (recommendation.Warnings.Count > 0)
        {
            Ui.Header("Warnings");
            foreach (var warning in recommendation.Warnings)
                Ui.Line("  - " + warning);
        }

        if (recommendation.Actions.Count == 0)
        {
            Ui.Warn("No actions were extracted from the reply.");
            return;
        }

        Ui.Header("Proposed actions");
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
            if (!string.IsNullOrWhiteSpace(action.Mode)) Ui.Line("    instrument: " + action.Mode);
        }

        Ui.Line();
        Ui.Warn("Advice only. ODT never executes a proposed action; guarded commands still need --confirm.");
    }

    private static void RejectUnknown(CommandOptions options, params string[] allowed)
    {
        var unknown = options.Unknown(allowed);
        if (unknown.Count > 0)
            throw new UsageException("Unknown option(s): " + string.Join(", ", unknown.Select(u => "--" + u)));
    }
}
