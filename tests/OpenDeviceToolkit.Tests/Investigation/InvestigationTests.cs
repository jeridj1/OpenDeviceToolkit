using OpenDeviceToolkit.Core.Evidence;
using OpenDeviceToolkit.Core.Investigation;
using OpenDeviceToolkit.Core.Research;
using OpenDeviceToolkit.Hardware.Investigation;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Tests.Investigation;

public sealed class EvidenceLedgerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "odt-evidence-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void Ledger_appends_and_filters_by_kind_and_tag()
    {
        var ledger = new EvidenceLedger();

        ledger.Add(EvidenceKind.Voltage, "Target voltage", "3.30 V", "odt-rp2040", data: new Dictionary<string, string> { ["volts"] = "3.3" }, tags: new[] { "electrical" });
        ledger.Add(EvidenceKind.ResearchFinding, "A pinout", "reported elsewhere", "github: https://example.invalid", EvidenceStanding.Reported);

        Assert.Equal(2, ledger.Entries.Count);
        Assert.Single(ledger.OfKind(EvidenceKind.Voltage));
        Assert.Single(ledger.WithTag("electrical"));
        Assert.Equal(EvidenceStanding.Reported, ledger.Entries[1].Standing);
        Assert.Equal("Target voltage", ledger.LastOfKind(EvidenceKind.Voltage)!.Title);
    }

    [Fact]
    public void Ledger_round_trips_through_json()
    {
        var ledger = new EvidenceLedger();
        ledger.Add(
            EvidenceKind.Voltage,
            "Target voltage",
            "3.30 V",
            "odt-rp2040",
            EvidenceStanding.Observed,
            new Dictionary<string, string> { ["volts"] = "3.3" },
            new[] { "electrical" });

        var path = Path.Combine(_directory, "ledger.json");
        ledger.Save(path);

        var loaded = EvidenceLedger.TryLoad(path);

        Assert.NotNull(loaded);
        Assert.Single(loaded!.Entries);
        Assert.Equal("3.3", loaded.Entries[0].Data["volts"]);
        Assert.Contains("electrical", loaded.Entries[0].Tags);
        Assert.Equal(EvidenceKind.Voltage, loaded.Entries[0].Kind);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}

public sealed class InvestigationPlannerTests
{
    [Fact]
    public void Plan_without_an_instrument_has_no_electrical_steps()
    {
        var plan = InvestigationPlanner.Build("work out the pins", "unknown board", new InstrumentAvailability(UsbInventory: true, PicoBridge: false));

        Assert.DoesNotContain(plan, experiment => experiment.Kind is ExperimentKind.MeasureTargetVoltage or ExperimentKind.CaptureLogic);
        Assert.All(plan, experiment => Assert.Equal(RiskLevel.ReadOnly, experiment.Risk));
        Assert.Contains(plan, experiment => experiment.Kind == ExperimentKind.FingerprintUsb);
    }

    [Fact]
    public void Plan_with_an_instrument_orders_evidence_before_measurement()
    {
        var plan = InvestigationPlanner.Build("work out the pins", "unknown board", new InstrumentAvailability(UsbInventory: true, PicoBridge: true));

        Assert.Equal(5, plan.Count);
        Assert.Equal(ExperimentKind.InstrumentCheck, plan[0].Kind);
        Assert.Equal(ExperimentKind.CaptureLogic, plan[^1].Kind);

        var capture = plan[^1];
        Assert.NotEmpty(capture.Wiring);
        Assert.Contains(capture.Preflight, check => check.Contains("voltage", StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class InvestigationSessionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "odt-session-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void Session_saves_reloads_and_reports()
    {
        var session = InvestigationSession.Create("find the console", "unknown STM32 board", RiskLevel.ReadOnly, InstrumentAvailability.None);
        session.Experiments[0].State = ExperimentState.Succeeded;
        session.Experiments[0].Outcome = "firmware 0.3.0";
        session.Evidence.Add(
            EvidenceKind.ResearchFinding,
            "A forum thread",
            "someone reports a UART console on PA9",
            "xda: https://example.invalid",
            EvidenceStanding.Reported);

        var path = session.Save(_directory);
        var loaded = InvestigationSession.Load(path);

        Assert.NotNull(loaded);
        Assert.Equal(session.Id, loaded!.Id);
        Assert.Equal(session.Experiments.Count, loaded.Experiments.Count);
        Assert.Equal(ExperimentState.Succeeded, loaded.Experiments[0].State);
        Assert.Equal(EvidenceStanding.Reported, loaded.Evidence.Entries[^1].Standing);

        var report = loaded.ToMarkdown();
        Assert.Contains("## What ODT observed", report);
        Assert.Contains("unverified", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unknown STM32 board", report);
    }

    [Fact]
    public void Session_records_the_objective_as_evidence()
    {
        var session = InvestigationSession.Create("identify it", "some board", RiskLevel.ReadOnly, InstrumentAvailability.None);

        Assert.Single(session.Evidence.OfKind(EvidenceKind.OperatorStatement));
        Assert.Equal("some board", session.Evidence.Entries[0].Data["target"]);
        Assert.False(session.IsFinished);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}

public sealed class InvestigationRunnerTests
{
    [Fact]
    public async Task Mock_instrument_produces_voltage_and_signal_evidence()
    {
        var session = InvestigationSession.Create("see what it does", "unknown board", RiskLevel.ReadOnly, new InstrumentAvailability(UsbInventory: false, PicoBridge: true));
        using var controller = new MockRp2040Controller();
        var runner = new InvestigationRunner(session, controller);

        var results = await runner.RunAllReadOnlyAsync();

        Assert.True(session.IsFinished);
        Assert.All(results, result => Assert.NotEqual(ExperimentState.Proposed, result.Experiment.State));

        var voltage = Assert.Single(session.Evidence.OfKind(EvidenceKind.Voltage));
        Assert.Equal("3.3", voltage.Data["volts"]);

        var capture = Assert.Single(session.Evidence.OfKind(EvidenceKind.LogicCapture));
        Assert.True(int.Parse(capture.Data["transitions"]) > 0, "the synthetic square wave should have edges");
        Assert.Equal(InvestigationRunner.CaptureSampleRateHz.ToString(), capture.Data["rate_hz"]);

        // Synthetic readings must be labelled, so they can never be mistaken for a measurement.
        Assert.Single(session.Evidence.WithTag("mock"));
    }

    [Fact]
    public async Task Signal_analysis_is_recorded_as_inferred_evidence()
    {
        var session = InvestigationSession.Create("see what it does", "unknown board", RiskLevel.ReadOnly, new InstrumentAvailability(UsbInventory: false, PicoBridge: true));
        using var controller = new MockRp2040Controller();
        var runner = new InvestigationRunner(session, controller);

        await runner.RunAllReadOnlyAsync();

        // The mock produces a synthetic ~1 kHz square wave, so the analysis must
        // call it periodic and must not mistake it for a UART stream.
        var analysis = Assert.Single(session.Evidence.OfKind(EvidenceKind.SignalAnalysis));
        Assert.Equal(EvidenceStanding.Inferred, analysis.Standing);
        Assert.Contains("Periodic", analysis.Data["top_candidate"]);
        Assert.Equal("1000", analysis.Data["frequency_hz"]);
        Assert.Equal("true", analysis.Data["periodic"]);
        Assert.DoesNotContain("uart_baud", analysis.Data.Keys);

        var capture = Assert.Single(session.Evidence.OfKind(EvidenceKind.LogicCapture));
        Assert.Equal(EvidenceStanding.Observed, capture.Standing);
        Assert.Contains("analysis", analysis.Tags);
        Assert.Contains("signal", capture.Tags);

        var observation = session.Experiments.First(experiment => experiment.Kind == ExperimentKind.CaptureLogic);
        Assert.Contains("Periodic", observation.Outcome!);
    }

    [Fact]
    public async Task Signal_observation_is_blocked_until_a_voltage_is_known()
    {
        var session = new InvestigationSession { Envelope = RiskLevel.ReadOnly };
        session.Experiments.Add(new Experiment
        {
            Title = "Observe the signal",
            Kind = ExperimentKind.CaptureLogic,
            Instrument = "odt-rp2040"
        });

        using var controller = new MockRp2040Controller();
        var runner = new InvestigationRunner(session, controller);

        var result = await runner.RunNextAsync();

        Assert.NotNull(result);
        Assert.False(result!.Executed);
        Assert.Equal(ExperimentState.Blocked, result.Experiment.State);
        Assert.Contains("voltage", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(session.Evidence.OfKind(EvidenceKind.LogicCapture));
    }

    [Fact]
    public async Task Nothing_above_the_envelope_is_executed()
    {
        var session = new InvestigationSession { Envelope = RiskLevel.ReadOnly };
        session.Experiments.Add(new Experiment
        {
            Title = "Write to the chip",
            Kind = ExperimentKind.ResearchObjective,
            Risk = RiskLevel.PersistentWrite
        });

        var runner = new InvestigationRunner(session);

        var result = await runner.RunNextAsync();

        Assert.NotNull(result);
        Assert.False(result!.Executed);
        Assert.Equal(ExperimentState.Blocked, result.Experiment.State);
        Assert.Contains("envelope", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_missing_instrument_is_reported_rather_than_faked()
    {
        var session = InvestigationSession.Create("identify it", "unknown board", RiskLevel.ReadOnly, InstrumentAvailability.None);
        var runner = new InvestigationRunner(session);

        await runner.RunAllReadOnlyAsync();

        var check = session.Experiments.First(experiment => experiment.Kind == ExperimentKind.InstrumentCheck);
        Assert.Equal(ExperimentState.Failed, check.State);
        Assert.Contains("bridge", check.Outcome!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(session.Evidence.OfKind(EvidenceKind.Voltage));
        Assert.Empty(session.Evidence.OfKind(EvidenceKind.LogicCapture));

        // The plan still finished, with the blockers recorded rather than dropped.
        Assert.True(session.IsFinished);
        Assert.Contains(session.Experiments, experiment => experiment.State == ExperimentState.Blocked);
    }
}
