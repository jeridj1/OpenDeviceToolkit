using System.Text.RegularExpressions;
using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Core.Intake;

/// <summary>
/// Turns free text (typed or transcribed speech) into an <see cref="ObjectiveRequest"/>
/// without any AI model. This is deliberately deterministic: it runs on a
/// 2008 laptop with no download, and it never invents a capability. When the
/// text is too vague it returns questions instead of a guess.
/// </summary>
/// <remarks>
/// A language model can improve on this later, but the deterministic path must
/// always exist so the feature works offline and its failures are explainable.
/// </remarks>
public static class ObjectiveParser
{
    private static readonly (ObjectiveKind Kind, string[] Patterns)[] KindRules =
    {
        (ObjectiveKind.Repurpose, new[]
        {
            "repurpose", "convert", "turn it into", "turn this into", "turn into",
            "make it into", "make this into", "second life", "new purpose",
            "mow", "lawn mower", "lawnmower", "automate"
        }),
        (ObjectiveKind.Backup, new[]
        {
            "back up", "backup", "back it up", "make an image", "dump the firmware",
            "dump firmware", "read out the firmware", "copy the firmware"
        }),
        (ObjectiveKind.Unlock, new[]
        {
            "unlock", "root", "jailbreak", "gain access", "get access", "take control",
            "bypass", "full control", "get into", "crack"
        }),
        (ObjectiveKind.Program, new[]
        {
            "flash", "reflash", "program", "reprogram", "burn", "write the firmware",
            "install the firmware", "upload the firmware", "put the firmware on",
            "edl mode", "download mode", "bootloader mode", "dfu mode", "into recovery",
            "into bootloader", "into fastboot"
        }),
        (ObjectiveKind.Repair, new[]
        {
            "fix", "repair", "recover", "unbrick", "revive", "bring it back",
            "not working", "broken", "dead"
        }),
        (ObjectiveKind.Analyze, new[]
        {
            "analyze", "analyse", "reverse engineer", "reverse-engineer", "figure out",
            "work out", "decode", "sniff", "capture", "logic analy", "how it works",
            "what protocol", "which protocol", "test pad", "pinout"
        }),
        (ObjectiveKind.Identify, new[]
        {
            "what is", "what's this", "identify", "what chip", "which chip",
            "what board", "read the markings", "who makes"
        }),
        (ObjectiveKind.Inspect, new[]
        {
            "inspect", "read out", "dump", "scan", "check", "look at", "read the",
            "measure", "list"
        })
    };

    /// <summary>
    /// Target hints, longest phrase first so "wheelchair controller" wins over
    /// "controller". These are hints for the next step, not identification.
    /// </summary>
    private static readonly string[] TargetHints =
    {
        "wheelchair controller", "motor controller", "wheelchair", "joystick", "shark bus",
        "sharkbus", "raspberry pi pico 2", "raspberry pi pico", "rp2040", "rp2350", "pico",
        "stm32", "esp32", "esp8266", "atmega", "arduino", "qualcomm", "snapdragon",
        "android phone", "android", "samsung", "pixel", "lg phone", "iphone",
        "circuit board", "pcb", "mainboard", "motherboard", "controller board",
        "logic analyzer", "eeprom", "flash chip", "battery", "bms", "inverter",
        "mower", "lawn mower", "scooter", "ebike", "robot", "sensor", "chip"
    };

    private static readonly string[] ConstraintMarkers =
    {
        "without", "don't", "do not", "must not", "never", "avoid", "keep", "leave",
        "preserve", "no soldering", "no cutting", "only if", "as long as", "safely",
        "safety", "limit", "max"
    };

    private static readonly Regex VoltagePattern =
        new(@"\b\d+(?:\.\d+)?\s?(?:v|volt|volts)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CurrentPattern =
        new(@"\b\d+(?:\.\d+)?\s?(?:a|amp|amps|ma)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Parses one utterance. Never throws; ambiguous input produces a
    /// low-confidence objective with clarification questions.
    /// </summary>
    public static ObjectiveRequest Parse(string? text, IntakeSource source = IntakeSource.Text)
    {
        var raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return new ObjectiveRequest
            {
                Source = source,
                Confidence = 0,
                MissingInformation = new[] { "Nothing was said or typed. Describe the device and what you want it to do." }
            };
        }

        var normalized = Normalize(raw);

        var kind = ObjectiveKind.Unknown;
        var kindHits = 0;
        foreach (var (candidate, patterns) in KindRules)
        {
            var hits = patterns.Count(p => normalized.Contains(p, StringComparison.Ordinal));
            if (hits > kindHits)
            {
                kind = candidate;
                kindHits = hits;
            }
        }

        var target = FindTarget(raw, normalized);
        var constraints = FindConstraints(raw);

        var confidence = 0.2;
        if (kind != ObjectiveKind.Unknown) confidence += 0.35;
        if (target.Length > 0) confidence += 0.3;
        if (constraints.Count > 0) confidence += 0.1;
        confidence = Math.Min(0.95, Math.Round(confidence, 2));

        var safety = SafetyFor(kind);
        var missing = new List<string>();

        if (target.Length == 0)
            missing.Add("Which device, board or chip is this about? A photo, model number or the markings on the main chip all work.");

        if (kind == ObjectiveKind.Unknown)
            missing.Add("What outcome do you want: identify it, read it, back it up, reprogram it, repair it, or give it a new purpose?");

        if ((kind is ObjectiveKind.Program or ObjectiveKind.Unlock or ObjectiveKind.Repurpose) && constraints.Count == 0)
            missing.Add("What must stay untouched or safe? For example \"keep the motor controller's protection\", \"no soldering\", or \"stay under 24 V\".");

        return new ObjectiveRequest
        {
            RawText = raw,
            Kind = kind,
            TargetHint = target,
            Constraints = constraints,
            SafetyClass = safety,
            Confidence = confidence,
            MissingInformation = missing,
            Source = source
        };
    }

    private static RiskLevel SafetyFor(ObjectiveKind kind) => kind switch
    {
        ObjectiveKind.Identify or ObjectiveKind.Inspect or ObjectiveKind.Backup or ObjectiveKind.Analyze => RiskLevel.ReadOnly,
        ObjectiveKind.Repair => RiskLevel.Reversible,
        ObjectiveKind.Program or ObjectiveKind.Unlock or ObjectiveKind.Repurpose => RiskLevel.PersistentWrite,
        _ => RiskLevel.ReadOnly
    };

    private static string Normalize(string text)
    {
        var lowered = text.ToLowerInvariant();
        return Regex.Replace(lowered, @"\s+", " ");
    }

    private static string FindTarget(string raw, string normalized)
    {
        foreach (var hint in TargetHints)
            if (normalized.Contains(hint, StringComparison.Ordinal))
                return hint;

        // Fall back to a capitalised token that is not the first word: people
        // usually type or say model numbers that way ("V50", "DX2", "STM32F103").
        var tokens = raw.Split(new[] { ' ', ',', '.', '!', '?', ';', ':' }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token.Length < 3) continue;
            if (!char.IsUpper(token[0])) continue;
            if (token.All(char.IsDigit)) continue;
            return token;
        }

        return string.Empty;
    }

    private static IReadOnlyList<string> FindConstraints(string raw)
    {
        var found = new List<string>();
        // Split on sentence breaks only when whitespace follows them, so that
        // decimal values such as "3.3 V" are not cut in half.
        var sentences = Regex.Split(raw, @"(?<=[.;!?\n])\s+")
            .Where(s => s.Trim().Length > 0)
            .ToArray();

        foreach (var sentence in sentences)
        {
            var trimmed = sentence.Trim();
            if (trimmed.Length == 0) continue;
            var lowered = trimmed.ToLowerInvariant();

            if (ConstraintMarkers.Any(m => lowered.Contains(m, StringComparison.Ordinal)))
            {
                if (!found.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    found.Add(trimmed);
                continue;
            }

            var voltage = VoltagePattern.Match(trimmed);
            if (voltage.Success && !found.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(trimmed);
                continue;
            }

            var current = CurrentPattern.Match(trimmed);
            if (current.Success && !found.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                found.Add(trimmed);
        }

        return found;
    }
}
