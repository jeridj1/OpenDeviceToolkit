using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Investigation;
using OpenDeviceToolkit.Core.Research;
using OpenDeviceToolkit.Hardware.Investigation;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Desktop.Views;

/// <summary>
/// Investigate: state an objective, get a read-only plan, run it, and keep the
/// evidence. This is the screen that makes the investigative loop something the
/// operator can see rather than a feature of the command line.
/// </summary>
internal sealed class InvestigateView : UserControl
{
    private readonly TextBox _objective = new()
    {
        Watermark = "What do you want to find out or do? e.g. work out what this board's pins do",
        AcceptsReturn = true,
        Height = 64,
        TextWrapping = TextWrapping.Wrap
    };

    private readonly TextBox _target = new()
    {
        Watermark = "What is it? e.g. Digispark ATtiny85 board, unknown PCB, LG V50"
    };

    private readonly CheckBox _online = new()
    {
        Content = "Search online sources (needs internet)",
        IsChecked = true
    };

    private readonly TextBlock _plan = Palette.Label("No investigation yet.", 12);
    private readonly TextBlock _hypotheses = Palette.Label("Hypotheses appear here after an investigation starts.", 12);
    private readonly TextBlock _evidence = Palette.Label("Evidence is recorded here as it is collected.", 12);
    private readonly TextBlock _status = Palette.Label(string.Empty, 12, Palette.Muted);

    private readonly Button _start;
    private readonly Button _next;
    private readonly Button _all;
    private readonly Button _save;
    private readonly Button _load;

    private InvestigationSession? _session;
    private InvestigationRunner? _runner;
    private IRp2040Controller? _controller;
    private ResearchEngine? _research;
    private bool _busy;

    public InvestigateView(MainWindow window)
    {
        _ = window;

        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(Palette.Label("Investigate", 20, Palette.Text, FontWeight.SemiBold));
        header.Children.Add(Palette.Label(
            "ODT builds a read-only plan, runs what it can, and records what it found. Nothing above the authorized risk envelope is executed.",
            13, Palette.Muted));

        _objective.Text = string.Empty;

        _start = Palette.PrimaryButton("Start investigation");
        _start.Click += async (_, _) => await StartAsync();

        _next = Palette.SecondaryButton("Run next step");
        _next.Click += async (_, _) => await RunNextAsync();

        _all = Palette.SecondaryButton("Run all safe steps");
        _all.Click += async (_, _) => await RunAllAsync();

        _save = Palette.SecondaryButton("Save report");
        _save.Click += (_, _) => SaveReport();

        _load = Palette.GhostButton("Load last investigation");
        _load.Click += (_, _) => LoadLast();

        var fields = new StackPanel { Spacing = 8 };
        fields.Children.Add(Palette.Caption("Objective"));
        fields.Children.Add(_objective);
        fields.Children.Add(Palette.Caption("Target"));
        fields.Children.Add(_target);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(_start);
        toolbar.Children.Add(_next);
        toolbar.Children.Add(_all);
        toolbar.Children.Add(_save);
        toolbar.Children.Add(_load);
        toolbar.Children.Add(_online);

        var setupCard = Palette.Card(Palette.Stack(12));
        var setupStack = (StackPanel)setupCard.Child!;
        setupStack.Children.Add(Palette.Label(
            "Everything on this screen is read-only: USB descriptors, public sources, one voltage reading and a high-impedance signal observation.",
            12, Palette.Muted));
        setupStack.Children.Add(fields);
        setupStack.Children.Add(toolbar);

        // Grids, not StackPanels: a StackPanel measures its children with unbounded
        // height, so a ScrollViewer inside one never scrolls — it just grows past the card.
        var planCard = Palette.Card(HeaderAndScroll("Plan and result", _plan));
        var hypothesisCard = Palette.Card(HeaderAndScroll("Hypotheses", _hypotheses));
        var evidenceCard = Palette.Card(HeaderAndScroll("Evidence", _evidence));

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("1.1*,1*,1.2*"), ColumnSpacing = 20 };
        columns.Children.Add(planCard);
        Grid.SetColumn(hypothesisCard, 1);
        columns.Children.Add(hypothesisCard);
        Grid.SetColumn(evidenceCard, 2);
        columns.Children.Add(evidenceCard);

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            RowSpacing = 16,
            Margin = new Thickness(28, 24, 28, 24)
        };
        layout.Children.Add(header);
        Grid.SetRow(setupCard, 1);
        layout.Children.Add(setupCard);
        Grid.SetRow(columns, 2);
        layout.Children.Add(columns);
        Grid.SetRow(_status, 3);
        layout.Children.Add(_status);

        Content = layout;
        SetBusy(false);
    }

    private static Grid HeaderAndScroll(string title, Control body)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10 };
        grid.Children.Add(Palette.Label(title, 14, Palette.Text, FontWeight.SemiBold));

        var scroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);
        return grid;
    }

    private async Task StartAsync()
    {
        if (_busy)
            return;

        var objective = (_objective.Text ?? string.Empty).Trim();
        var target = (_target.Text ?? string.Empty).Trim();

        if (objective.Length == 0 && target.Length == 0)
        {
            _status.Text = "Describe the target, the objective, or both.";
            return;
        }

        _busy = true;
        SetBusy(true);

        try
        {
            DisposeSession();

            var availability = InvestigationRunner.DetectAvailability();
            _session = InvestigationSession.Create(objective, target, RiskLevel.ReadOnly, availability);
            _runner = CreateRunner(availability);

            Render();

            _status.Text = availability.PicoBridge
                ? "Investigation started with the RP2040 bridge available."
                : "Investigation started without an RP2040 bridge: the electrical steps are recorded as blocked, with what they need.";
        }
        catch (Exception ex)
        {
            _status.Text = "Could not start the investigation: " + ex.Message;
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }

        await Task.CompletedTask;
    }

    private async Task RunNextAsync()
    {
        if (_busy)
            return;

        if (_runner is null || _session is null)
        {
            _status.Text = "Start an investigation first.";
            return;
        }

        _busy = true;
        SetBusy(true);

        try
        {
            var result = await _runner.RunNextAsync();
            _status.Text = result is null
                ? "No experiment is left that can add information. Read the hypothesis verdicts and the evidence before drawing a conclusion."
                : $"{result.Experiment.Title}: {result.Experiment.State} — {result.Message}";

            Render();
        }
        catch (Exception ex)
        {
            _status.Text = "The experiment failed: " + ex.Message;
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private async Task RunAllAsync()
    {
        if (_busy)
            return;

        if (_runner is null || _session is null)
        {
            _status.Text = "Start an investigation first.";
            return;
        }

        _busy = true;
        SetBusy(true);

        try
        {
            _status.Text = "Running the plan…";
            var results = await _runner.RunAllReadOnlyAsync();

            var succeeded = results.Count(result => result.Succeeded);
            var failed = results.Count(result => result.Executed && !result.Succeeded);
            var blocked = results.Count(result => !result.Executed);

            _status.Text = results.Count == 0
                ? "Nothing was left to run."
                : $"Ran {results.Count} step(s): {succeeded} succeeded, {failed} failed, {blocked} blocked.";

            Render();
        }
        catch (Exception ex)
        {
            _status.Text = "The run stopped: " + ex.Message;
        }
        finally
        {
            _busy = false;
            SetBusy(false);
        }
    }

    private void SaveReport()
    {
        if (_session is null)
        {
            _status.Text = "There is nothing to save yet.";
            return;
        }

        try
        {
            _session.Save(ReportStore.InvestigationsDirectory);
            var path = ReportStore.SaveInvestigation(_session.ToMarkdown());
            _status.Text = $"Saved {Path.GetFileName(path)} to the reports folder, plus the session record so it can be resumed.";
        }
        catch (Exception ex)
        {
            _status.Text = "Could not save the report: " + ex.Message;
        }
    }

    private void LoadLast()
    {
        if (_busy)
            return;

        try
        {
            var sessions = InvestigationSession.LoadAll(ReportStore.InvestigationsDirectory);
            var latest = sessions.OrderByDescending(session => session.StartedAt).FirstOrDefault();
            if (latest is null)
            {
                _status.Text = "No saved investigation was found yet.";
                return;
            }

            DisposeSession();
            _session = latest;
            _runner = CreateRunner(InvestigationRunner.DetectAvailability());

            _objective.Text = _session.Objective;
            _target.Text = _session.TargetDescription;

            Render();
            _status.Text = "Loaded the most recent saved investigation.";
        }
        catch (Exception ex)
        {
            _status.Text = "Could not load the investigation: " + ex.Message;
        }
    }

    private InvestigationRunner CreateRunner(InstrumentAvailability availability)
    {
        var workspace = ReportStore.Current;
        workspace.EnsureDirectories();

        var logger = new AppLogger(workspace);
        _controller = availability.PicoBridge ? Rp2040ControllerFactory.CreateForPlatform() : null;
        _research = new ResearchEngine(workspace, logger, new CommandRunner());

        if (_online.IsChecked != true)
        {
            foreach (var source in _research.Sources.Where(source => source is not OfflineResearcher).ToList())
                _research.RemoveSource(source);
        }

        return new InvestigationRunner(_session!, _controller, _research, new UsbDeviceEnumerator(logger));
    }

    private void DisposeSession()
    {
        _controller?.Dispose();
        _research?.Dispose();
        _controller = null;
        _research = null;
        _runner = null;
    }

    private void Render()
    {
        if (_session is null)
            return;

        _plan.Text = DescribePlan(_session);
        _hypotheses.Text = DescribeHypotheses(_session);
        _evidence.Text = DescribeEvidence(_session);
    }

    private static string DescribePlan(InvestigationSession session)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Target: {(session.TargetDescription.Length == 0 ? "unidentified" : session.TargetDescription)}");
        builder.AppendLine($"Envelope: {session.Envelope}  ·  {session.FinishedCount} of {session.Experiments.Count} finished");
        builder.AppendLine();

        foreach (var experiment in session.Experiments)
        {
            builder.AppendLine($"[{Mark(experiment.State)}] {experiment.Title}  ({experiment.Risk}, {experiment.Instrument})");
            builder.AppendLine("    " + experiment.Rationale);

            foreach (var wiring in experiment.Wiring)
                builder.AppendLine("    connect: " + experiment.WiringLine(wiring));

            foreach (var check in experiment.Preflight)
                builder.AppendLine("    preflight: " + check);

            if (!string.IsNullOrWhiteSpace(experiment.Outcome))
                builder.AppendLine("    → " + experiment.Outcome);

            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string DescribeHypotheses(InvestigationSession session)
    {
        if (session.Hypotheses.Count == 0)
            return "No hypotheses have been formed yet.";

        var builder = new StringBuilder();
        foreach (var hypothesis in session.Hypotheses)
        {
            var flag = hypothesis.NeedsConfirmation ? "NEEDS CONFIRMATION" : Mark(hypothesis.State);
            builder.AppendLine($"[{flag}] {hypothesis.Claim}");
            if (!string.IsNullOrWhiteSpace(hypothesis.Reasoning))
                builder.AppendLine("    " + hypothesis.Reasoning);
            builder.AppendLine($"    support: {hypothesis.SupportingEvidence.Count}  ·  against: {hypothesis.ContradictingEvidence.Count}");
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string Mark(HypothesisState state) => state switch
    {
        HypothesisState.Proposed => "PROPOSED",
        HypothesisState.Supported => "SUPPORTED",
        HypothesisState.Contradicted => "CONTRADICTED",
        HypothesisState.Inconclusive => "INCONCLUSIVE",
        _ => "?"
    };

    private static string DescribeEvidence(InvestigationSession session)
    {
        if (session.Evidence.Entries.Count == 0)
            return "Nothing recorded yet.";

        var builder = new StringBuilder();
        foreach (var entry in Enumerable.Reverse(session.Evidence.Entries))
        {
            builder.AppendLine($"[{entry.Standing}] {entry.Title}");
            builder.AppendLine("    " + entry.Summary);
            builder.AppendLine($"    {entry.Source}  ·  {entry.RecordedAt.ToLocalTime():HH:mm:ss}");
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string Mark(ExperimentState state) => state switch
    {
        ExperimentState.Proposed => "NEXT",
        ExperimentState.Running => "RUNNING",
        ExperimentState.Succeeded => "DONE",
        ExperimentState.Failed => "FAILED",
        ExperimentState.Blocked => "BLOCKED",
        ExperimentState.Skipped => "SKIPPED",
        _ => "?"
    };

    private void SetBusy(bool busy)
    {
        var ready = !busy && _session is not null;
        _start.IsEnabled = !busy;
        _next.IsEnabled = ready;
        _all.IsEnabled = ready;
        _save.IsEnabled = ready;
        _load.IsEnabled = !busy;
    }
}
