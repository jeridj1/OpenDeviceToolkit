namespace OpenDeviceToolkit.Core.Evidence;

/// <summary>What kind of fact an evidence entry records.</summary>
public enum EvidenceKind
{
    Fingerprint,
    InstrumentState,
    Voltage,
    LogicCapture,
    ResearchFinding,
    OperatorStatement,
    ExperimentOutcome,
    Note,

    /// <summary>Interpretation of a capture (edge timing, baud, protocol candidates). Always inferred.</summary>
    SignalAnalysis
}

/// <summary>
/// How strongly an entry is supported.
///
/// <see cref="Observed"/> is something ODT itself measured or read from the machine.
/// <see cref="Reported"/> is a claim from an outside source (a search result, a
/// datasheet, an AI reply) and is never treated as fact.
/// <see cref="Inferred"/> is a conclusion ODT derived from other entries.
/// </summary>
public enum EvidenceStanding
{
    Observed,
    Reported,
    Inferred
}

/// <summary>
/// One recorded fact with its provenance. Entries are immutable and are never
/// edited once written: the ledger is the investigation's memory, so a wrong
/// conclusion has to be superseded by a newer entry, not quietly overwritten.
/// </summary>
public sealed record EvidenceEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("n");
    public EvidenceKind Kind { get; init; }
    public EvidenceStanding Standing { get; init; } = EvidenceStanding.Observed;
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;

    /// <summary>Where this came from: "usb-enumeration", "odt-rp2040 0.3.0", "github", "operator".</summary>
    public string Source { get; init; } = string.Empty;

    public DateTimeOffset RecordedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Structured values (volts, sample counts, URLs) so later steps can reason, not just display.</summary>
    public IReadOnlyDictionary<string, string> Data { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Append-only record of everything an investigation has established.
/// It belongs to ODT, not to any AI provider, and it is the only thing later
/// steps are allowed to reason from.
/// </summary>
public sealed class EvidenceLedger
{
    /// <summary>Settable so the ledger round-trips through JSON.</summary>
    public List<EvidenceEntry> Entries { get; set; } = new();

    public EvidenceEntry Add(
        EvidenceKind kind,
        string title,
        string summary,
        string source,
        EvidenceStanding standing = EvidenceStanding.Observed,
        IReadOnlyDictionary<string, string>? data = null,
        IEnumerable<string>? tags = null)
    {
        var entry = new EvidenceEntry
        {
            Kind = kind,
            Standing = standing,
            Title = title,
            Summary = summary,
            Source = source,
            Data = data is null ? new Dictionary<string, string>() : new Dictionary<string, string>(data),
            Tags = tags is null ? new List<string>() : tags.ToList()
        };

        Entries.Add(entry);
        return entry;
    }

    public IReadOnlyList<EvidenceEntry> OfKind(EvidenceKind kind) =>
        Entries.Where(entry => entry.Kind == kind).ToList().AsReadOnly();

    public IReadOnlyList<EvidenceEntry> WithTag(string tag) =>
        Entries.Where(entry => entry.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToList().AsReadOnly();

    public EvidenceEntry? LastOfKind(EvidenceKind kind) =>
        Entries.LastOrDefault(entry => entry.Kind == kind);

    public bool IsEmpty => Entries.Count == 0;

    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this, JsonOptions));
    }

    public static EvidenceLedger? TryLoad(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<EvidenceLedger>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            return null;
        }
    }

    internal static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };
}
