using System.Globalization;
using OpenDeviceToolkit.Core.Evidence;
using OpenDeviceToolkit.Core.Investigation;
using OpenDeviceToolkit.Core.Research;
using OpenDeviceToolkit.Hardware.Investigation;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Tests.Investigation;

public sealed class HypothesisEvaluatorTests
{
    private static Hypothesis HypothesisOf(IEnumerable<Hypothesis> hypotheses, HypothesisKind kind) =>
        Assert.Single(hypotheses, hypothesis => hypothesis.Kind == kind);

    private static Dictionary<string, string> VoltageData(double volts) => new()
    {
        ["volts"] = volts.ToString("0.###", CultureInfo.InvariantCulture),
        ["pin"] = "26"
    };

    private static Dictionary<string, string> UartData(double validity, int validFrames) => new()
    {
        ["top_candidate"] = "UART",
        ["top_confidence"] = "0.8",
        ["uart_baud"] = "115200",
        ["uart_validity"] = validity.ToString("0.###", CultureInfo.InvariantCulture),
        ["uart_valid_frames"] = validFrames.ToString(CultureInfo.InvariantCulture),
        ["uart_total_frames"] = validFrames.ToString(CultureInfo.InvariantCulture),
        ["uart_text"] = "OK"
    };

    [Fact]
    public void Catalog_hypotheses_start_proposed()
    {
        var hypotheses = HypothesisCatalog.Form("unknown board");

        Assert.Equal(4, hypotheses.Count);
        Assert.All(hypotheses, hypothesis => Assert.Equal(HypothesisState.Proposed, hypothesis.State));
        Assert.All(hypotheses, hypothesis => Assert.False(hypothesis.IsResolved));

        // Without a target description there is no USB claim to test.
        Assert.DoesNotContain(
            HypothesisCatalog.Form(string.Empty),
            hypothesis => hypothesis.Kind == HypothesisKind.TargetEnumeratesOnUsb);
    }

    [Fact]
    public void Supply_hypothesis_follows_the_measured_voltage()
    {
        var ledger = new EvidenceLedger();
        var hypothesis = HypothesisOf(HypothesisCatalog.Form("board"), HypothesisKind.SupplyWithinInputDomain);

        HypothesisEvaluator.Evaluate(new[] { hypothesis }, ledger);
        Assert.Equal(HypothesisState.Inconclusive, hypothesis.State);

        var atLimit = ledger.Add(
            EvidenceKind.Voltage, "Target voltage", "3.30 V", "odt-rp2040",
            EvidenceStanding.Observed, VoltageData(3.3));
        HypothesisEvaluator.Evaluate(new[] { hypothesis }, ledger);
        Assert.Equal(HypothesisState.Supported, hypothesis.State);
        Assert.Equal(new[] { atLimit.Id }, hypothesis.SupportingEvidence);
        Assert.True(hypothesis.IsResolved);

        // Newer evidence supersedes older evidence: 5 V contradicts the claim.
        var tooHigh = ledger.Add(
            EvidenceKind.Voltage, "Target voltage", "5.00 V", "odt-rp2040",
            EvidenceStanding.Observed, VoltageData(5.0));
        HypothesisEvaluator.Evaluate(new[] { hypothesis }, ledger);
        Assert.Equal(HypothesisState.Contradicted, hypothesis.State);
        Assert.Empty(hypothesis.SupportingEvidence);
        Assert.Equal(new[] { tooHigh.Id }, hypothesis.ContradictingEvidence);
        Assert.Contains("level shifting", hypothesis.Reasoning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Reported_findings_never_decide_a_hypothesis()
    {
        var ledger = new EvidenceLedger();
        var hypotheses = HypothesisCatalog.Form("unknown board").ToList();
        ledger.Add(
            EvidenceKind.ResearchFinding,
            "UART console report",
            "someone says GP0 is a 115200 UART",
            "github: https://example.invalid",
            EvidenceStanding.Reported,
            tags: new[] { "research" });

        HypothesisEvaluator.Evaluate(hypotheses, ledger);

        Assert.All(hypotheses, hypothesis => Assert.Equal(HypothesisState.Inconclusive, hypothesis.State));
        Assert.All(hypotheses, hypothesis => Assert.Empty(hypothesis.SupportingEvidence));
        Assert.All(hypotheses, hypothesis => Assert.Empty(hypothesis.ContradictingEvidence));
    }

    [Fact]
    public void Signal_analysis_supports_uart_and_contradicts_the_periodic_claim()
    {
        var ledger = new EvidenceLedger();
        var hypotheses = HypothesisCatalog.Form(string.Empty).ToList();
        ledger.Add(
            EvidenceKind.LogicCapture, "Logic activity on GP0", "42 samples", "odt-rp2040",
            EvidenceStanding.Observed,
            new Dictionary<string, string> { ["transitions"] = "12" });
        var analysis = ledger.Add(
            EvidenceKind.SignalAnalysis, "Signal analysis on GP0", "Matches UART at 115200 baud", "odt-rp2040",
            EvidenceStanding.Inferred, UartData(0.95, 5));

        HypothesisEvaluator.Evaluate(hypotheses, ledger);

        var uart = HypothesisOf(hypotheses, HypothesisKind.SignalLineCarriesUart);
        Assert.Equal(HypothesisState.Supported, uart.State);
        Assert.False(uart.NeedsConfirmation);
        Assert.True(uart.IsResolved);
        Assert.Equal(new[] { analysis.Id }, uart.SupportingEvidence);
        Assert.Contains("115200", uart.Reasoning);

        var periodic = HypothesisOf(hypotheses, HypothesisKind.SignalLineCarriesClockOrPwm);
        Assert.Equal(HypothesisState.Contradicted, periodic.State);
        Assert.Equal(new[] { analysis.Id }, periodic.ContradictingEvidence);
    }

    [Fact]
    public void A_single_weak_uart_match_needs_confirmation()
    {
        var ledger = new EvidenceLedger();
        var uart = HypothesisOf(HypothesisCatalog.Form(string.Empty), HypothesisKind.SignalLineCarriesUart);
        ledger.Add(
            EvidenceKind.LogicCapture, "Logic activity on GP0", "42 samples", "odt-rp2040",
            EvidenceStanding.Observed,
            new Dictionary<string, string> { ["transitions"] = "12" });
        ledger.Add(
            EvidenceKind.SignalAnalysis, "Signal analysis on GP0", "Matches UART weakly", "odt-rp2040",
            EvidenceStanding.Inferred, UartData(0.8, 1));

        HypothesisEvaluator.Evaluate(new[] { uart }, ledger);

        Assert.Equal(HypothesisState.Supported, uart.State);
        Assert.True(uart.NeedsConfirmation);
        Assert.False(uart.IsResolved);
        Assert.Contains("weak", uart.Reasoning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_idle_capture_contradicts_both_signal_claims()
    {
        var ledger = new EvidenceLedger();
        var hypotheses = HypothesisCatalog.Form(string.Empty).ToList();
        ledger.Add(
            EvidenceKind.LogicCapture, "Logic activity on GP0", "idle", "odt-rp2040",
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["transitions"] = "0",
                ["high_fraction"] = "1"
            });

        HypothesisEvaluator.Evaluate(hypotheses, ledger);

        Assert.Equal(HypothesisState.Contradicted, HypothesisOf(hypotheses, HypothesisKind.SignalLineCarriesUart).State);
        Assert.Equal(HypothesisState.Contradicted, HypothesisOf(hypotheses, HypothesisKind.SignalLineCarriesClockOrPwm).State);
    }

    [Fact]
    public void Usb_hypothesis_tracks_inventory_results()
    {
        var unmatched = HypothesisOf(HypothesisCatalog.Form("unknown board"), HypothesisKind.TargetEnumeratesOnUsb);
        HypothesisEvaluator.Evaluate(new[] { unmatched }, new EvidenceLedger());
        Assert.Equal(HypothesisState.Inconclusive, unmatched.State);

        var matchedLedger = new EvidenceLedger();
        matchedLedger.Add(
            EvidenceKind.Fingerprint, "USB: Unknown Board", "vid/pid", "usb-enumeration",
            EvidenceStanding.Observed,
            tags: new[] { "usb", "candidate" });
        var matched = HypothesisOf(HypothesisCatalog.Form("unknown board"), HypothesisKind.TargetEnumeratesOnUsb);
        HypothesisEvaluator.Evaluate(new[] { matched }, matchedLedger);
        Assert.Equal(HypothesisState.Supported, matched.State);

        var gapLedger = new EvidenceLedger();
        gapLedger.Add(
            EvidenceKind.Fingerprint, "USB inventory", "5 USB device(s) reported by the host.", "usb-enumeration",
            EvidenceStanding.Observed,
            new Dictionary<string, string> { ["count"] = "5" },
            new[] { "usb" });
        gapLedger.Add(
            EvidenceKind.Note, "No USB device matched the target", "none matched", "usb-enumeration",
            EvidenceStanding.Inferred,
            tags: new[] { "usb", "gap" });
        var missing = HypothesisOf(HypothesisCatalog.Form("unknown board"), HypothesisKind.TargetEnumeratesOnUsb);
        HypothesisEvaluator.Evaluate(new[] { missing }, gapLedger);
        Assert.Equal(HypothesisState.Contradicted, missing.State);
    }
}

public sealed class NextExperimentSelectorTests
{
    private static readonly InstrumentAvailability Both = new(UsbInventory: true, PicoBridge: true);
    private static readonly InstrumentAvailability BridgeOnly = new(UsbInventory: false, PicoBridge: true);

    private static void AddVoltage(InvestigationSession session, double volts) =>
        session.Evidence.Add(
            EvidenceKind.Voltage, "Target voltage", $"{volts:0.00} V", "odt-rp2040",
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["volts"] = volts.ToString("0.###", CultureInfo.InvariantCulture),
                ["pin"] = "26"
            },
            new[] { "electrical", "voltage" });

    private static void AddSignalAnalysis(InvestigationSession session, Dictionary<string, string> data)
    {
        session.Evidence.Add(
            EvidenceKind.LogicCapture, "Logic activity on GP0", "42 samples", "odt-rp2040",
            EvidenceStanding.Observed,
            new Dictionary<string, string> { ["transitions"] = "12" },
            new[] { "electrical", "signal" });
        session.Evidence.Add(
            EvidenceKind.SignalAnalysis, "Signal analysis on GP0", "analysis verdict", "odt-rp2040",
            EvidenceStanding.Inferred, data,
            new[] { "electrical", "signal", "analysis" });
    }

    private static InvestigationSession EmptyPlan(string target, InstrumentAvailability availability)
    {
        var session = InvestigationSession.Create("work out the pins", target, RiskLevel.ReadOnly, availability);
        session.Experiments.Clear();
        return session;
    }

    [Fact]
    public void Selector_picks_the_experiment_that_settles_the_most_hypotheses()
    {
        var session = EmptyPlan("unknown board", Both);
        AddVoltage(session, 3.3);

        var proposal = NextExperimentSelector.Select(session, Both);

        Assert.NotNull(proposal);
        Assert.Equal(ExperimentKind.CaptureLogic, proposal!.Experiment.Kind);
        Assert.Equal(2.0, proposal.Score, 3);
        Assert.Equal(2, proposal.HypothesisIds.Count);
        Assert.Equal(proposal.HypothesisIds, proposal.Experiment.TestsHypotheses);
        Assert.Contains("discriminate", proposal.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Voltage_measurement_is_chosen_first_when_it_unlocks_the_signal_observation()
    {
        var session = EmptyPlan("unknown board", Both);

        var proposal = NextExperimentSelector.Select(session, Both);

        Assert.NotNull(proposal);
        Assert.Equal(ExperimentKind.MeasureTargetVoltage, proposal!.Experiment.Kind);
        Assert.Equal(
            NextExperimentSelector.OpenHypothesisWeight + NextExperimentSelector.PrerequisiteBonus,
            proposal.Score,
            3);
        Assert.Single(proposal.HypothesisIds);
        Assert.Contains("unlocks", proposal.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Selector_respects_what_the_machine_can_do()
    {
        var session = EmptyPlan("unknown board", Both);

        Assert.Null(NextExperimentSelector.Select(session, InstrumentAvailability.None));

        var usbOnly = NextExperimentSelector.Select(session, new InstrumentAvailability(UsbInventory: true, PicoBridge: false));
        Assert.NotNull(usbOnly);
        Assert.Equal(ExperimentKind.FingerprintUsb, usbOnly!.Experiment.Kind);
    }

    [Fact]
    public void Selector_does_not_retry_an_executed_capture()
    {
        var session = EmptyPlan(string.Empty, BridgeOnly);
        AddVoltage(session, 3.3);
        session.Experiments.Add(new Experiment
        {
            Title = "Capture",
            Kind = ExperimentKind.CaptureLogic,
            Instrument = "odt-rp2040",
            State = ExperimentState.Failed
        });

        Assert.Null(NextExperimentSelector.Select(session, BridgeOnly));
    }

    [Fact]
    public void Selector_proposes_one_confirming_capture_for_a_weak_match()
    {
        var session = EmptyPlan(string.Empty, BridgeOnly);
        AddVoltage(session, 3.3);
        AddSignalAnalysis(session, new Dictionary<string, string>
        {
            ["top_candidate"] = "UART",
            ["top_confidence"] = "0.8",
            ["uart_baud"] = "115200",
            ["uart_validity"] = "0.8",
            ["uart_valid_frames"] = "1",
            ["uart_text"] = "OK"
        });
        session.Experiments.Add(new Experiment
        {
            Title = "Capture",
            Kind = ExperimentKind.CaptureLogic,
            Instrument = "odt-rp2040",
            State = ExperimentState.Succeeded
        });

        var proposal = NextExperimentSelector.Select(session, BridgeOnly);

        Assert.NotNull(proposal);
        Assert.Equal(ExperimentKind.CaptureLogic, proposal!.Experiment.Kind);
        Assert.Equal(NextExperimentSelector.ConfirmationWeight, proposal.Score, 3);
        Assert.Contains("weak", proposal.Reason, StringComparison.OrdinalIgnoreCase);

        // A second executed capture ends the confirmation loop even if the match stays weak.
        session.Experiments.Add(new Experiment
        {
            Title = "Capture again",
            Kind = ExperimentKind.CaptureLogic,
            Instrument = "odt-rp2040",
            State = ExperimentState.Succeeded
        });
        Assert.Null(NextExperimentSelector.Select(session, BridgeOnly));
    }
}

public sealed class AdaptiveInvestigationTests
{
    private static Hypothesis HypothesisOf(InvestigationSession session, HypothesisKind kind) =>
        Assert.Single(session.Hypotheses, hypothesis => hypothesis.Kind == kind);

    [Fact]
    public async Task Runner_adds_experiments_from_open_hypotheses_until_they_are_decided()
    {
        var session = new InvestigationSession
        {
            Envelope = RiskLevel.ReadOnly,
            TargetDescription = "unknown board"
        };
        session.Hypotheses.AddRange(HypothesisCatalog.Form(session.TargetDescription));
        session.Experiments.Add(new Experiment
        {
            Title = "Confirm the measuring instrument",
            Kind = ExperimentKind.InstrumentCheck,
            Instrument = "odt-rp2040"
        });

        using var controller = new MockRp2040Controller();
        var runner = new InvestigationRunner(session, controller);

        var results = await runner.RunAllReadOnlyAsync();

        Assert.Equal(
            new[] { ExperimentKind.InstrumentCheck, ExperimentKind.MeasureTargetVoltage, ExperimentKind.CaptureLogic },
            results.Select(result => result.Experiment.Kind).ToArray());

        Assert.Equal(HypothesisState.Supported, HypothesisOf(session, HypothesisKind.SupplyWithinInputDomain).State);
        Assert.Equal(HypothesisState.Supported, HypothesisOf(session, HypothesisKind.SignalLineCarriesClockOrPwm).State);
        Assert.Equal(HypothesisState.Contradicted, HypothesisOf(session, HypothesisKind.SignalLineCarriesUart).State);

        // The USB claim cannot be tested without a USB enumerator, so it stays open.
        Assert.Equal(HypothesisState.Inconclusive, HypothesisOf(session, HypothesisKind.TargetEnumeratesOnUsb).State);

        var selected = session.Experiments.Where(experiment => experiment.TestsHypotheses.Count > 0).ToList();
        Assert.Equal(2, selected.Count);
        Assert.Contains(selected, experiment => experiment.Kind == ExperimentKind.MeasureTargetVoltage);
        Assert.Contains(selected, experiment => experiment.Kind == ExperimentKind.CaptureLogic);

        // Running again adds nothing: every testable claim is decided.
        Assert.Empty(await runner.RunAllReadOnlyAsync());
    }
}
