using OpenDeviceToolkit.Hardware;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Tests;

using ProbeTarget = OpenDeviceToolkit.Hardware.ProbeTarget;

public sealed class ProbeWorkflowTests
{
    [Fact]
    public async Task RunAsync_ConnectedTarget_ProducesGuidanceObservationsAndCapabilities()
    {
        var workflow = new ProbeWorkflow(new MockRp2040Controller());

        var result = await workflow.RunAsync(new ProbeTarget("UART console on STM32F103"));

        Assert.Equal("UART console on STM32F103", result.TargetDescription);
        Assert.True(result.Connected);
        Assert.NotEmpty(result.ConnectionGuidance);
        Assert.NotEmpty(result.Observations);
        Assert.NotEmpty(result.Capabilities);
    }

    [Fact]
    public async Task RunAsync_KnownChip_EnablesChipSpecificInterfaces()
    {
        var workflow = new ProbeWorkflow(new MockRp2040Controller());

        var result = await workflow.RunAsync(new ProbeTarget("STM32F103"));

        Assert.Contains(result.Capabilities, c => c.Name.StartsWith("SWD", StringComparison.Ordinal));
        Assert.Contains(result.Capabilities, c => c.Name.StartsWith("UART", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_KnownChipInsideSentence_ResolvesPinout()
    {
        var workflow = new ProbeWorkflow(new MockRp2040Controller());

        var result = await workflow.RunAsync(new ProbeTarget("UART console on STM32F103 board"));

        Assert.Contains(result.Capabilities, c => c.Name.StartsWith("SWD", StringComparison.Ordinal) && c.Available);
        Assert.Contains(result.Notes, n => n.Contains("STM32F103", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_PartHint_OverridesDescription()
    {
        var workflow = new ProbeWorkflow(new MockRp2040Controller());

        var result = await workflow.RunAsync(new ProbeTarget("unlabeled header", "ESP8266"));

        Assert.Contains(result.Capabilities, c => c.Name.StartsWith("UART", StringComparison.Ordinal) && c.Available);
    }

    [Fact]
    public async Task RunAsync_MockVoltage_EnablesDirectGpioDrive()
    {
        var workflow = new ProbeWorkflow(new MockRp2040Controller());

        var result = await workflow.RunAsync(new ProbeTarget("unknown board"));

        var drive = Assert.Single(result.Capabilities, c => c.Name.StartsWith("Direct GPIO drive", StringComparison.Ordinal));
        Assert.True(drive.Available);
    }

    [Fact]
    public async Task RunAsync_MockController_IsLabelledAsSynthetic()
    {
        var workflow = new ProbeWorkflow(new MockRp2040Controller());

        var result = await workflow.RunAsync(new ProbeTarget("unknown board"));

        Assert.Contains(result.Notes, n => n.Contains("mock", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ClampSampleRate_CapsSamplesAtTheWorkflowLimit()
    {
        var duration = TimeSpan.FromMilliseconds(1000);

        var clamped = ProbeWorkflow.ClampSampleRate(duration, 1_000_000);

        Assert.InRange(clamped, 1, ProbeWorkflow.MaxCaptureSamples);
        Assert.True(clamped * duration.TotalSeconds <= ProbeWorkflow.MaxCaptureSamples);
    }

    [Fact]
    public void ClampSampleRate_KeepsLowRatesUnchanged()
    {
        Assert.Equal(1_000, ProbeWorkflow.ClampSampleRate(TimeSpan.FromMilliseconds(10), 1_000));
    }

    [Fact]
    public void InferCapabilities_UnknownVoltage_DisablesReadonlyAndDrive()
    {
        var caps = ProbeWorkflow.InferCapabilities(voltage: null, pinout: null);

        Assert.All(caps, c => Assert.False(c.Available));
    }

    [Fact]
    public void InferCapabilities_FiveVolt_EnablesReadonlyButNotDirectDrive()
    {
        var caps = ProbeWorkflow.InferCapabilities(voltage: 5.0, pinout: null);

        Assert.True(caps.Single(c => c.Name.StartsWith("Read-only", StringComparison.Ordinal)).Available);
        Assert.False(caps.Single(c => c.Name.StartsWith("Direct GPIO drive", StringComparison.Ordinal)).Available);
    }

    [Fact]
    public void InferCapabilities_KnownPinout_AddsInterfaceCapabilities()
    {
        var pinout = PinoutDatabase.GetPinout("STM32F103");

        var caps = ProbeWorkflow.InferCapabilities(voltage: 3.3, pinout);

        Assert.NotNull(pinout);
        Assert.Contains(caps, c => c.Name.StartsWith("SWD", StringComparison.Ordinal) && c.Available);
    }
}

public sealed class MockRp2040ControllerTests
{
    [Fact]
    public async Task CaptureLogicAsync_ProducesDeterministicMonotonicWaveform()
    {
        var controller = new MockRp2040Controller();

        var capture = await controller.CaptureLogicAsync(new[] { 0, 1 }, TimeSpan.FromMilliseconds(20), 1_000);

        Assert.Equal(20, capture.Samples.Count);
        Assert.Equal(2, capture.Pins.Count);
        for (var i = 1; i < capture.Samples.Count; i++)
            Assert.True(capture.Samples[i].Timestamp > capture.Samples[i - 1].Timestamp);
        Assert.Contains(capture.Samples, s => s.PinStates[0]);
        Assert.Contains(capture.Samples, s => !s.PinStates[0]);
    }

    [Fact]
    public async Task CaptureLogicAsync_IsCancellable()
    {
        var controller = new MockRp2040Controller();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            controller.CaptureLogicAsync(new[] { 0 }, TimeSpan.FromSeconds(1), 100_000, cts.Token));
    }

    [Fact]
    public async Task MeasureVoltageAsync_ReportsOnlyTheAdcPin()
    {
        var controller = new MockRp2040Controller();

        Assert.Equal(3.3, await controller.MeasureVoltageAsync(SerialRp2040Controller.VoltageMeasurementPin));
        Assert.Null(await controller.MeasureVoltageAsync(5));
    }

    [Fact]
    public void VoltageParser_HandlesFirmwareReplyAndRejectsGarbage()
    {
        Assert.Equal(3.312, SerialRp2040Controller.ParseVoltage("VOLTAGE 3.3120"));
        Assert.Equal(3.3, SerialRp2040Controller.ParseVoltage("VOLTAGE 3,3000"));
        Assert.Null(SerialRp2040Controller.ParseVoltage("ERR UNKNOWN_COMMAND"));
        Assert.Null(SerialRp2040Controller.ParseVoltage("VOLTAGE NaN"));
        Assert.Null(SerialRp2040Controller.ParseVoltage("VOLTAGE -1.0"));
    }

    [Fact]
    public void CaptureParser_UnpacksOldestSampleFromBit31()
    {
        // 0x80000000 => only the oldest sample (bit 31) is high.
        var (rate, words, samples) = SerialRp2040Controller.ParseCaptureResponse("CAPTURE 1000 1 80000000");

        Assert.Equal(1000, rate);
        Assert.Equal(1, words);
        Assert.Equal(32, samples.Count);
        Assert.True(samples[0]);
        Assert.All(samples.Skip(1), s => Assert.False(s));

        // 0x00000001 => only the newest sample (bit 0, index 31) is high.
        var newest = SerialRp2040Controller.ParseCaptureResponse("CAPTURE 1000 1 00000001").Samples;
        Assert.True(newest[31]);
        Assert.All(newest.Take(31), s => Assert.False(s));
    }

    [Fact]
    public void CaptureParser_SurfacesFirmwareErrors()
    {
        Assert.Throws<Rp2040Exception>(() => SerialRp2040Controller.ParseCaptureResponse("ERR BAD_CAPTURE"));
    }

    [Fact]
    public void HelloParser_ReadsVersionAndCapabilities()
    {
        var info = SerialRp2040Controller.ParseHello("HELLO 0.3.0 1 SNIFF VOLTAGE LOGIC_CAPTURE");

        Assert.Equal("0.3.0", info.FirmwareVersion);
        Assert.Equal(1, info.ProtocolVersion);
        Assert.Contains(Rp2040Mode.LogicAnalyzer, info.SupportedModes);
    }

    [Fact]
    public async Task UsbTransport_DoesNotPretendToWork()
    {
        using var controller = new UsbRp2040Controller();

        Assert.False(await controller.ConnectAsync());
        Assert.False(controller.IsConnected);
        Assert.Contains("not implemented", controller.LastError, StringComparison.OrdinalIgnoreCase);
    }
}
