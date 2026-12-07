using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Tests.Research;

/// <summary>
/// Deterministic research source used to exercise engine behaviour without
/// touching the network. Records the queries it receives.
/// </summary>
internal sealed class FakeResearchSource : IResearchSource
{
    private readonly IReadOnlyList<ResearchResult> _results;

    public FakeResearchSource(string name, int priority, params ResearchResult[] results)
    {
        Name = name;
        Priority = priority;
        _results = results;
    }

    public string Name { get; }
    public int Priority { get; }
    public List<string> Queries { get; } = new();

    public Task<IReadOnlyList<ResearchResult>> SearchAsync(
        string query,
        UsbDeviceInfo? deviceInfo = null,
        CancellationToken cancellationToken = default)
    {
        Queries.Add(query);
        return Task.FromResult(_results);
    }

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
}

public class ResearchEngineTests : IDisposable
{
    private readonly Workspace _workspace;
    private readonly AppLogger _logger;
    private readonly CommandRunner _runner;
    private readonly ResearchEngine _engine;

    public ResearchEngineTests()
    {
        // Keep log/session output inside a throwaway directory instead of the user's workspace.
        _workspace = new Workspace(Path.Combine(Path.GetTempPath(), "odt-research-" + Guid.NewGuid().ToString("N")));
        _logger = new AppLogger(_workspace);
        _runner = new CommandRunner();
        _engine = new ResearchEngine(_workspace, _logger, _runner);
    }

    public void Dispose()
    {
        _engine.Dispose();
        if (Directory.Exists(_workspace.Root))
            Directory.Delete(_workspace.Root, recursive: true);
    }

    [Fact]
    public void StartSession_CreatesNewSession()
    {
        var session = _engine.StartSession("test-device", "test objective");

        Assert.NotNull(session);
        Assert.Equal("test-device", session.DeviceId);
        Assert.Equal("test objective", session.Objective);
        Assert.Equal(ResearchStatus.InProgress, session.Status);
    }

    [Fact]
    public void StartSession_ReplacesPreviousSession()
    {
        var first = _engine.StartSession("device-1", "first");
        var second = _engine.StartSession("device-2", "second");

        Assert.NotSame(first, second);
        Assert.Same(second, _engine.CurrentSession);
    }

    [Fact]
    public void EndSession_CompletesSession()
    {
        _engine.StartSession("device", "objective");
        _engine.EndSession(ResearchStatus.Completed);

        Assert.Null(_engine.CurrentSession);
    }

    [Fact]
    public void GenerateHypotheses_CreatesHypothesesFromResults()
    {
        var results = new List<ResearchResult>
        {
            ResearchResult.Create("Test Exploit", "GitHub", "https://example.com", confidence: 0.9, estimatedRisk: RiskLevel.PotentialBrick),
            ResearchResult.Create("Another Method", "XDA", "https://xda.com", confidence: 0.7, estimatedRisk: RiskLevel.Reversible)
        };

        var hypotheses = _engine.GenerateHypotheses(results);

        Assert.Equal(2, hypotheses.Count);
        Assert.All(hypotheses, h => Assert.True(h.Confidence > 0));
        Assert.Equal(RiskLevel.PotentialBrick, hypotheses[0].Risk);
        Assert.Contains(hypotheses[0].Evidence, e => e.Contains("https://example.com", StringComparison.Ordinal));
    }

    [Fact]
    public void CreatePlan_CreatesPlanWithSteps()
    {
        var hypotheses = new List<ResearchHypothesis>
        {
            new("Test 1", RiskLevel.ReadOnly, 0.8, new[] { "evidence1" }),
            new("Test 2", RiskLevel.PersistentWrite, 0.6, new[] { "evidence2" })
        };

        var plan = _engine.CreatePlan("device", "objective", hypotheses);

        Assert.Equal(2, plan.Steps.Count);
        Assert.Equal("device", plan.DeviceId);
        Assert.Equal("objective", plan.Objective);
    }

    [Fact]
    public void CreatePlan_RequiresConfirmationForPersistentWriteSteps()
    {
        var hypotheses = new List<ResearchHypothesis>
        {
            new("Read only", RiskLevel.ReadOnly, 0.9, new[] { "e" }),
            new("Write", RiskLevel.PersistentWrite, 0.5, new[] { "e" })
        };

        var plan = _engine.CreatePlan("device", "objective", hypotheses);

        // Highest confidence first; the risky step must still be gated.
        Assert.False(plan.Steps[0].RequiresConfirmation);
        Assert.True(plan.Steps[1].RequiresConfirmation);
    }

    [Fact]
    public async Task SearchAsync_DeduplicatesResultsByUrl()
    {
        foreach (var source in _engine.Sources.ToList())
            _engine.RemoveSource(source);

        var shared = "https://example.com/exploit";
        _engine.AddSource(new FakeResearchSource("First", 10,
            ResearchResult.Create("Exploit A", "First", shared, confidence: 0.4)));
        _engine.AddSource(new FakeResearchSource("Second", 20,
            ResearchResult.Create("Exploit B", "Second", shared, confidence: 0.9),
            ResearchResult.Create("Other", "Second", "https://example.com/other", confidence: 0.5)));

        var results = await _engine.SearchAsync("anything");

        Assert.Equal(2, results.Count);
        Assert.Single(results, r => r.Url == shared);
        // Highest confidence first.
        Assert.Equal("Exploit B", results[0].Title);
    }

    [Fact]
    public async Task SearchAsync_QueriesSourcesInDescendingPriorityOrder()
    {
        foreach (var source in _engine.Sources.ToList())
            _engine.RemoveSource(source);

        var order = new List<string>();
        _engine.AddSource(new RecordingSource("Low", 5, order));
        _engine.AddSource(new RecordingSource("High", 50, order));
        _engine.AddSource(new RecordingSource("Middle", 20, order));

        await _engine.SearchAsync("anything");

        Assert.Equal(new[] { "High", "Middle", "Low" }, order);
    }

    [Fact]
    public void RiskLevel_RequiresConfirmation()
    {
        Assert.False(RiskLevel.ReadOnly.RequiresConfirmation());
        Assert.False(RiskLevel.Reversible.RequiresConfirmation());
        Assert.True(RiskLevel.PersistentWrite.RequiresConfirmation());
        Assert.True(RiskLevel.PotentialBrick.RequiresConfirmation());
        Assert.True(RiskLevel.EWasteMode.RequiresConfirmation());
    }

    [Fact]
    public void RiskLevel_RequiresDoubleConfirmation()
    {
        Assert.False(RiskLevel.ReadOnly.RequiresDoubleConfirmation());
        Assert.False(RiskLevel.Reversible.RequiresDoubleConfirmation());
        Assert.False(RiskLevel.PersistentWrite.RequiresDoubleConfirmation());
        Assert.True(RiskLevel.PotentialBrick.RequiresDoubleConfirmation());
        Assert.True(RiskLevel.EWasteMode.RequiresDoubleConfirmation());
    }

    private sealed class RecordingSource : IResearchSource
    {
        private readonly List<string> _order;
        public RecordingSource(string name, int priority, List<string> order)
        {
            Name = name;
            Priority = priority;
            _order = order;
        }

        public string Name { get; }
        public int Priority { get; }

        public Task<IReadOnlyList<ResearchResult>> SearchAsync(string query, UsbDeviceInfo? deviceInfo = null, CancellationToken cancellationToken = default)
        {
            _order.Add(Name);
            return Task.FromResult<IReadOnlyList<ResearchResult>>(Array.Empty<ResearchResult>());
        }

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    }
}

public class ResearchSessionTests
{
    [Fact]
    public void AddHypothesis_AddsToSession()
    {
        var session = new ResearchSession("device", "objective");
        var hypothesis = new ResearchHypothesis("test", RiskLevel.ReadOnly, 0.5, new[] { "evidence" });

        session.AddHypothesis(hypothesis);

        Assert.Single(session.Hypotheses);
        Assert.Equal(hypothesis, session.Hypotheses[0]);
    }

    [Fact]
    public void AddResult_AddsToSession()
    {
        var session = new ResearchSession("device", "objective");
        var result = ResearchResult.Create("test", "source", "url");

        session.AddResult(result);

        Assert.Single(session.Results);
    }

    [Fact]
    public void GetBestHypothesis_ReturnsHighestConfidence()
    {
        var session = new ResearchSession("device", "objective");
        session.AddHypothesis(new ResearchHypothesis("low", RiskLevel.ReadOnly, 0.3, new[] { "e1" }));
        session.AddHypothesis(new ResearchHypothesis("high", RiskLevel.ReadOnly, 0.9, new[] { "e2" }));

        var best = session.GetBestHypothesis();

        Assert.NotNull(best);
        Assert.Equal("high", best!.Description);
    }

    [Fact]
    public void Complete_SetsStatusAndTimestamp()
    {
        var session = new ResearchSession("device", "objective");

        session.Complete(ResearchStatus.Completed);

        Assert.Equal(ResearchStatus.Completed, session.Status);
        Assert.NotNull(session.CompletedAt);
    }

    [Fact]
    public void Save_WritesSessionJson()
    {
        var directory = Path.Combine(Path.GetTempPath(), "odt-session-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new ResearchSession("device", "objective");
            session.AddResult(ResearchResult.Create("test", "source", "https://example.com"));
            session.Complete(ResearchStatus.Completed);

            session.Save(directory);

            var file = Assert.Single(Directory.GetFiles(directory, "session_*.json"));
            var json = File.ReadAllText(file);
            Assert.Contains("device", json, StringComparison.Ordinal);
            Assert.Contains("objective", json, StringComparison.Ordinal);
            Assert.Contains("https://example.com", json, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsNull()
    {
        Assert.Null(ResearchSession.Load(Path.Combine(Path.GetTempPath(), "odt-missing-" + Guid.NewGuid().ToString("N") + ".json")));
    }

    [Fact]
    public void LoadAll_MissingDirectory_ReturnsEmpty()
    {
        Assert.Empty(ResearchSession.LoadAll(Path.Combine(Path.GetTempPath(), "odt-missing-" + Guid.NewGuid().ToString("N"))));
    }

    [Fact]
    public void Save_ThenLoad_RoundTripsSession()
    {
        var directory = Path.Combine(Path.GetTempPath(), "odt-session-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new ResearchSession("device", "objective");
            session.AddResult(ResearchResult.Create("test", "source", "https://example.com"));
            session.Complete(ResearchStatus.Completed);

            session.Save(directory);

            var single = Assert.Single(ResearchSession.LoadAll(directory));
            Assert.Equal("device", single.DeviceId);
            Assert.Single(single.Results);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}

public class ResearchPlanTests
{
    [Fact]
    public void AddStep_AddsToPlan()
    {
        var plan = new ResearchPlan("device", "objective");

        plan.AddStep(new ResearchStep("test", RiskLevel.ReadOnly));

        Assert.Single(plan.Steps);
    }

    [Fact]
    public void Advance_MovesToNextStep()
    {
        var plan = new ResearchPlan("device", "objective");
        plan.AddStep(new ResearchStep("step1", RiskLevel.ReadOnly));
        plan.AddStep(new ResearchStep("step2", RiskLevel.ReadOnly));

        Assert.True(plan.Advance());
        Assert.Equal(0, plan.CurrentStepIndex);
        Assert.True(plan.Advance());
        Assert.Equal(1, plan.CurrentStepIndex);
    }

    [Fact]
    public void Advance_ReturnsFalsePastLastStep()
    {
        var plan = new ResearchPlan("device", "objective");
        plan.AddStep(new ResearchStep("step1", RiskLevel.ReadOnly));

        Assert.True(plan.Advance());
        Assert.False(plan.Advance());
        Assert.Equal(0, plan.CurrentStepIndex);
    }

    [Fact]
    public void CompleteCurrentStep_MarksStepAsComplete()
    {
        var plan = new ResearchPlan("device", "objective");
        plan.AddStep(new ResearchStep("step1", RiskLevel.ReadOnly));
        plan.AddStep(new ResearchStep("step2", RiskLevel.ReadOnly));
        plan.Advance();

        plan.CompleteCurrentStep(true, "success");

        Assert.True(plan.Steps[0].Success);
        Assert.Equal("success", plan.Steps[0].Result);
        Assert.NotNull(plan.Steps[0].CompletedAt);
    }

    [Fact]
    public void IsComplete_ReturnsTrueWhenAllStepsDone()
    {
        var plan = new ResearchPlan("device", "objective");
        plan.AddStep(new ResearchStep("step1", RiskLevel.ReadOnly));

        Assert.False(plan.IsComplete);
        plan.Advance();
        plan.CompleteCurrentStep(true);

        Assert.True(plan.IsComplete);
    }

    [Fact]
    public void ResearchStep_RiskyStepRequiresConfirmation()
    {
        var safe = new ResearchStep("inspect", RiskLevel.ReadOnly);
        var risky = new ResearchStep("flash", RiskLevel.PersistentWrite);

        Assert.False(safe.RequiresConfirmation);
        Assert.True(safe.Ready);
        Assert.True(risky.RequiresConfirmation);
        Assert.False(risky.Ready);
    }
}
