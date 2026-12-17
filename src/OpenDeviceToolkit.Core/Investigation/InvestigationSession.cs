using System.Text;
using OpenDeviceToolkit.Core.Evidence;
using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Core.Investigation;

/// <summary>
/// One investigation: the operator's goal, the plan, and everything ODT has
/// established so far. The session — not any AI conversation — is the record of
/// what is known, so it can be saved, reloaded and handed to another model or
/// another person later.
/// </summary>
public sealed class InvestigationSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");

    public string Objective { get; set; } = string.Empty;

    public string TargetDescription { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Highest risk the operator has authorized. Nothing above it is ever executed.</summary>
    public RiskLevel Envelope { get; set; } = RiskLevel.ReadOnly;

    public EvidenceLedger Evidence { get; set; } = new();

    public List<Experiment> Experiments { get; set; } = new();

    /// <summary>Claims about the target and the verdict the ledger currently supports for each.</summary>
    public List<Hypothesis> Hypotheses { get; set; } = new();

    public Experiment? NextProposed => Experiments.FirstOrDefault(experiment => experiment.State == ExperimentState.Proposed);

    public bool IsFinished => NextProposed is null;

    public int FinishedCount => Experiments.Count(experiment => experiment.IsFinished);

    public static InvestigationSession Create(
        string objective,
        string targetDescription,
        RiskLevel envelope,
        InstrumentAvailability availability)
    {
        var session = new InvestigationSession
        {
            Objective = objective?.Trim() ?? string.Empty,
            TargetDescription = targetDescription?.Trim() ?? string.Empty,
            Envelope = envelope
        };

        session.Experiments.AddRange(InvestigationPlanner.Build(session.Objective, session.TargetDescription, availability));
        session.Hypotheses.AddRange(HypothesisCatalog.Form(session.TargetDescription));

        session.Evidence.Add(
            EvidenceKind.OperatorStatement,
            "Operator's objective",
            string.IsNullOrWhiteSpace(session.Objective)
                ? "(no objective stated)"
                : session.Objective,
            "operator",
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["target"] = session.TargetDescription,
                ["envelope"] = envelope.ToString()
            },
            new[] { "objective" });

        return session;
    }

    // ------------------------------------------------------------------ files

    public string Save(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"investigation_{Id}.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this, EvidenceLedger.JsonOptions));
        return path;
    }

    public static InvestigationSession? Load(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<InvestigationSession>(
                File.ReadAllText(path),
                EvidenceLedger.JsonOptions);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            return null;
        }
    }

    public static IReadOnlyList<InvestigationSession> LoadAll(string directory)
    {
        if (!Directory.Exists(directory))
            return Array.Empty<InvestigationSession>();

        var sessions = new List<InvestigationSession>();
        foreach (var file in Directory.GetFiles(directory, "investigation_*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            var session = Load(file);
            if (session is not null)
                sessions.Add(session);
        }

        return sessions;
    }

    // ---------------------------------------------------------------- reports

    /// <summary>
    /// A self-contained report of what was established, what was reported by
    /// outside sources, what remains unknown and what is needed to continue.
    /// Written so another person or model can resume without this conversation.
    /// </summary>
    public string ToMarkdown()
    {
        var builder = new StringBuilder();

        builder.AppendLine("# Investigation — " + (string.IsNullOrWhiteSpace(TargetDescription) ? "unidentified target" : TargetDescription));
        builder.AppendLine();
        builder.AppendLine($"- Objective: {(string.IsNullOrWhiteSpace(Objective) ? "(none stated)" : Objective)}");
        builder.AppendLine($"- Started: {StartedAt.ToLocalTime():yyyy-MM-dd HH:mm}");
        builder.AppendLine($"- Session: {Id}");
        builder.AppendLine($"- Authorized risk envelope: {Envelope}");
        builder.AppendLine($"- Experiments: {FinishedCount} of {Experiments.Count} finished");
        builder.AppendLine();

        var observed = Evidence.Entries.Where(entry => entry.Standing == EvidenceStanding.Observed).ToList();
        builder.AppendLine("## What ODT observed");
        builder.AppendLine();
        if (observed.Count == 0)
        {
            builder.AppendLine("Nothing was measured or read directly.");
        }
        else
        {
            foreach (var entry in observed)
                builder.AppendLine($"- **{entry.Title}** — {entry.Summary}  ({entry.Source})");
        }
        builder.AppendLine();

        var reported = Evidence.Entries.Where(entry => entry.Standing == EvidenceStanding.Reported).ToList();
        builder.AppendLine("## What outside sources report (unverified)");
        builder.AppendLine();
        if (reported.Count == 0)
        {
            builder.AppendLine("No outside material was collected.");
        }
        else
        {
            foreach (var entry in reported)
                builder.AppendLine($"- {entry.Title} — {entry.Summary}  ({entry.Source})");
            builder.AppendLine();
            builder.AppendLine("These are claims, not evidence. Nothing above is confirmed until an observation supports it.");
        }
        builder.AppendLine();

        builder.AppendLine("## Hypotheses");
        builder.AppendLine();
        if (Hypotheses.Count == 0)
        {
            builder.AppendLine("No hypotheses have been formed yet.");
        }
        else
        {
            foreach (var hypothesis in Hypotheses)
            {
                var flag = hypothesis.NeedsConfirmation ? "Supported (needs confirmation)" : hypothesis.State.ToString();
                builder.AppendLine(
                    $"- **[{flag}]** {hypothesis.Claim} — {hypothesis.Reasoning} " +
                    $"(supporting: {hypothesis.SupportingEvidence.Count}, contradicting: {hypothesis.ContradictingEvidence.Count})");
            }
        }
        builder.AppendLine();

        builder.AppendLine("## Experiments");
        builder.AppendLine();
        foreach (var experiment in Experiments)
        {
            builder.AppendLine($"### {experiment.Title}");
            builder.AppendLine();
            builder.AppendLine($"- State: {experiment.State}   Risk: {experiment.Risk}   Instrument: {experiment.Instrument}");
            if (!string.IsNullOrWhiteSpace(experiment.Outcome))
                builder.AppendLine($"- Result: {experiment.Outcome}");
            foreach (var wiring in experiment.Wiring)
                builder.AppendLine($"- Connection: {experiment.WiringLine(wiring)}");
            foreach (var check in experiment.Preflight)
                builder.AppendLine($"- Preflight: {check}");
            builder.AppendLine();
        }

        var open = Experiments.Where(experiment => !experiment.IsFinished).ToList();
        var blocked = Experiments.Where(experiment => experiment.State == ExperimentState.Blocked).ToList();
        var unresolved = Hypotheses.Where(hypothesis => !hypothesis.IsResolved).ToList();

        builder.AppendLine("## What is needed next");
        builder.AppendLine();
        if (open.Count == 0 && blocked.Count == 0 && unresolved.Count == 0)
        {
            builder.AppendLine("Every planned experiment has finished and every hypothesis is decided by the recorded evidence. Read the hypotheses and observations above before drawing a conclusion.");
        }
        else
        {
            foreach (var experiment in blocked.Concat(open))
                builder.AppendLine($"- {experiment.Title}: {experiment.Outcome ?? "not run yet"}");
            foreach (var hypothesis in unresolved)
                builder.AppendLine($"- Open hypothesis: {hypothesis.Claim} — {hypothesis.Reasoning}");
        }

        return builder.ToString();
    }
}
