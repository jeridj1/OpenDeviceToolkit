using System.Text.Json;

namespace OpenDeviceToolkit.Core.Research;

/// <summary>
/// Represents an active research session for a specific device or objective.
/// Tracks hypotheses, tests, results, and progress.
/// </summary>
public sealed class ResearchSession : IDisposable
{
    private readonly string _sessionId;
    private readonly string _deviceId;
    private readonly string _objective;
    private readonly List<ResearchHypothesis> _hypotheses = new();
    private readonly List<ResearchResult> _results = new();
    private readonly List<ResearchStep> _executedSteps = new();
    private DateTime _startedAt;
    private DateTime? _completedAt;
    private ResearchStatus _status = ResearchStatus.InProgress;

    /// <summary>
    /// Initializes a new research session.
    /// </summary>
    public ResearchSession(string deviceId, string objective)
        : this(Guid.NewGuid().ToString(), deviceId, objective, DateTime.UtcNow, null, ResearchStatus.InProgress)
    {
    }

    private ResearchSession(string sessionId, string deviceId, string objective, DateTime startedAt, DateTime? completedAt, ResearchStatus status)
    {
        _sessionId = sessionId;
        _deviceId = deviceId;
        _objective = objective;
        _startedAt = startedAt;
        _completedAt = completedAt;
        _status = status;
    }

    /// <summary>
    /// Gets the unique session identifier.
    /// </summary>
    public string SessionId => _sessionId;

    /// <summary>
    /// Gets the target device identifier.
    /// </summary>
    public string DeviceId => _deviceId;

    /// <summary>
    /// Gets the research objective.
    /// </summary>
    public string Objective => _objective;

    /// <summary>
    /// Gets the session start time.
    /// </summary>
    public DateTime StartedAt => _startedAt;

    /// <summary>
    /// Gets the session completion time, or null if still in progress.
    /// </summary>
    public DateTime? CompletedAt => _completedAt;

    /// <summary>
    /// Gets the current session status.
    /// </summary>
    public ResearchStatus Status => _status;

    /// <summary>
    /// Gets the duration of the session.
    /// </summary>
    public TimeSpan Duration => _completedAt.HasValue
        ? _completedAt.Value - _startedAt
        : DateTime.UtcNow - _startedAt;

    /// <summary>
    /// Gets all hypotheses generated during this session.
    /// </summary>
    public IReadOnlyList<ResearchHypothesis> Hypotheses => _hypotheses.AsReadOnly();

    /// <summary>
    /// Gets all results collected during this session.
    /// </summary>
    public IReadOnlyList<ResearchResult> Results => _results.AsReadOnly();

    /// <summary>
    /// Gets all steps executed during this session.
    /// </summary>
    public IReadOnlyList<ResearchStep> ExecutedSteps => _executedSteps.AsReadOnly();

    /// <summary>
    /// Adds a hypothesis to the session.
    /// </summary>
    public void AddHypothesis(ResearchHypothesis hypothesis) => _hypotheses.Add(hypothesis);

    /// <summary>
    /// Adds a result to the session.
    /// </summary>
    public void AddResult(ResearchResult result) => _results.Add(result);

    /// <summary>
    /// Adds multiple results to the session.
    /// </summary>
    public void AddResults(IEnumerable<ResearchResult> results) => _results.AddRange(results);

    /// <summary>
    /// Records an executed step.
    /// </summary>
    public void RecordStep(ResearchStep step) => _executedSteps.Add(step);

    /// <summary>
    /// Gets the current best hypothesis based on confidence.
    /// </summary>
    public ResearchHypothesis? GetBestHypothesis() =>
        _hypotheses.OrderByDescending(h => h.Confidence).FirstOrDefault();

    /// <summary>
    /// Gets hypotheses that haven't been tested yet.
    /// </summary>
    public IReadOnlyList<ResearchHypothesis> GetUntestedHypotheses()
    {
        var testedDescriptions = _executedSteps.Select(s => s.Description).ToHashSet();
        return _hypotheses.Where(h => !testedDescriptions.Contains(h.Description)).ToList().AsReadOnly();
    }

    /// <summary>
    /// Completes the session with a final status.
    /// </summary>
    public void Complete(ResearchStatus status)
    {
        _status = status;
        _completedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Saves the session state to a file inside <paramref name="directory"/>.
    /// The on-disk shape is an explicit record so it can be read back reliably
    /// (the session itself exposes read-only state only).
    /// </summary>
    public void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"session_{_sessionId}.json");

        var record = new ResearchSessionRecord(
            _sessionId,
            _deviceId,
            _objective,
            _startedAt,
            _completedAt,
            _status,
            _hypotheses.Select(h => new HypothesisRecord(h.Description, h.Risk, h.Confidence, h.Evidence.ToList())).ToList(),
            _results.Select(r => new ResultRecord(r.Title, r.Source, r.Url, r.Snippet, r.Confidence, r.EstimatedRisk, r.Timestamp, r.Tags?.ToList())).ToList(),
            _executedSteps.Select(s => new StepRecord(s.Description, s.Risk, s.Success, s.Result, s.CompletedAt)).ToList());

        File.WriteAllText(path, JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Loads a session from a file, or null when it is missing/unreadable.
    /// </summary>
    public static ResearchSession? Load(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var record = JsonSerializer.Deserialize<ResearchSessionRecord>(File.ReadAllText(path));
            if (record is null)
                return null;

            var session = new ResearchSession(record.SessionId, record.DeviceId, record.Objective, record.StartedAt, record.CompletedAt, record.Status);
            foreach (var hypothesis in record.Hypotheses)
                session.AddHypothesis(new ResearchHypothesis(hypothesis.Description, hypothesis.Risk, hypothesis.Confidence, hypothesis.Evidence));
            foreach (var result in record.Results)
                session.AddResult(new ResearchResult(
                    Guid.NewGuid().ToString(),
                    result.Title,
                    result.Source,
                    result.Url,
                    result.Snippet,
                    result.Confidence,
                    result.EstimatedRisk,
                    result.Timestamp,
                    result.Tags));
            foreach (var step in record.ExecutedSteps)
            {
                session.RecordStep(new ResearchStep(step.Description, step.Risk)
                {
                    Success = step.Success,
                    Result = step.Result,
                    CompletedAt = step.CompletedAt
                });
            }

            return session;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Loads all sessions from a directory.
    /// </summary>
    public static IReadOnlyList<ResearchSession> LoadAll(string directory)
    {
        if (!Directory.Exists(directory))
            return Array.Empty<ResearchSession>();

        var sessions = new List<ResearchSession>();
        foreach (var file in Directory.GetFiles(directory, "session_*.json"))
        {
            var session = Load(file);
            if (session != null)
                sessions.Add(session);
        }
        return sessions;
    }

    public void Dispose() => Complete(ResearchStatus.Completed);

    private sealed record ResearchSessionRecord(
        string SessionId,
        string DeviceId,
        string Objective,
        DateTime StartedAt,
        DateTime? CompletedAt,
        ResearchStatus Status,
        List<HypothesisRecord> Hypotheses,
        List<ResultRecord> Results,
        List<StepRecord> ExecutedSteps);

    private sealed record HypothesisRecord(string Description, RiskLevel Risk, double Confidence, List<string> Evidence);

    private sealed record ResultRecord(
        string Title,
        string Source,
        string Url,
        string? Snippet,
        double Confidence,
        RiskLevel EstimatedRisk,
        DateTime Timestamp,
        List<string>? Tags);

    private sealed record StepRecord(string Description, RiskLevel Risk, bool Success, string? Result, DateTime? CompletedAt);
}

/// <summary>
/// Status of a research session.
/// </summary>
public enum ResearchStatus
{
    InProgress,
    Paused,
    Completed,
    Failed,
    Cancelled
}
