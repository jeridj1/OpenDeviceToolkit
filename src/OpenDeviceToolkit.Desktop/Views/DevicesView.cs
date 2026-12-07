using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDeviceToolkit.Android;
using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Desktop.Views;

/// <summary>
/// Devices: the read-only ADB view and the USB inventory, using the same
/// services the CLI uses.
/// </summary>
internal sealed class DevicesView : UserControl
{
    private readonly TextBlock _android;
    private readonly TextBlock _usb;
    private readonly TextBlock _status;
    private readonly Button _scan;

    public DevicesView(MainWindow window)
    {
        _ = window;

        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(Palette.Label("Devices", 20, Palette.Text, FontWeight.SemiBold));
        header.Children.Add(Palette.Label("Everything ODT can see over ADB and USB. Read-only: nothing here changes a device.", 13, Palette.Muted));

        _scan = Palette.PrimaryButton("Scan for Android devices");
        _scan.Click += async (_, _) => await ScanAsync();

        var refreshUsb = Palette.SecondaryButton("Refresh USB");
        refreshUsb.Click += (_, _) => RefreshUsb();

        var openWorkspace = Palette.GhostButton("Open workspace");
        openWorkspace.Click += (_, _) => ReportStore.OpenWithShell(ReportStore.Current.Root);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(_scan);
        toolbar.Children.Add(refreshUsb);
        toolbar.Children.Add(openWorkspace);
        toolbar.Children.Add(Palette.Label("ADB and USB are read-only here.", 11, Palette.Muted));

        _android = Palette.Label("Press “Scan for Android devices”.", 13);
        _usb = Palette.Label("Press “Refresh USB”.", 13);
        _status = Palette.Label(string.Empty, 12, Palette.Muted);

        var androidCard = Palette.Card(Palette.Stack(12, Orientation.Vertical));
        var androidStack = (StackPanel)androidCard.Child!;
        androidStack.Children.Add(Palette.Label("Android over ADB", 14, Palette.Text, FontWeight.SemiBold));
        androidStack.Children.Add(new ScrollViewer
        {
            Content = _android,
            Height = 260,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });

        var usbCard = Palette.Card(Palette.Stack(12, Orientation.Vertical));
        var usbStack = (StackPanel)usbCard.Child!;
        usbStack.Children.Add(Palette.Label("USB devices", 14, Palette.Text, FontWeight.SemiBold));
        usbStack.Children.Add(new ScrollViewer
        {
            Content = _usb,
            Height = 260,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });

        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 20 };
        cards.Children.Add(androidCard);
        Grid.SetColumn(usbCard, 1);
        cards.Children.Add(usbCard);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*"), RowSpacing = 16, Margin = new Thickness(28, 24, 28, 24) };
        layout.Children.Add(header);
        Grid.SetRow(toolbar, 1);
        layout.Children.Add(toolbar);
        Grid.SetRow(cards, 3);
        layout.Children.Add(cards);
        Grid.SetRow(_status, 4);
        layout.Children.Add(_status);

        Content = layout;
        RefreshUsb();
    }

    private async Task ScanAsync()
    {
        _scan.IsEnabled = false;
        _status.Text = "Looking for adb…";

        try
        {
            var adb = new AdbManager(new CommandRunner());
            if (!await adb.IsAvailableAsync())
            {
                _android.Text = "ADB was not found on this machine.\n\n" +
                                "Install the Android platform tools (adb) and make sure it is on PATH, then scan again.";
                _status.Text = "ADB is missing.";
                return;
            }

            var devices = await adb.GetDevicesAsync();
            if (devices.Count == 0)
            {
                _android.Text = "ADB is installed, but no device is connected.\n\n" +
                                "Enable USB debugging on the phone, connect the data cable, and accept the prompt on the phone.";
                _status.Text = "No Android devices found.";
                return;
            }

            var builder = new StringBuilder();
            foreach (var (serial, state) in devices)
            {
                builder.AppendLine($"{serial}  ·  {state}");
                if (state != DeviceConnectionState.Connected)
                {
                    builder.AppendLine("  Not ready: check the cable and the authorization prompt on the phone.");
                    builder.AppendLine();
                    continue;
                }

                var device = await adb.InspectAsync(serial);
                if (device is null)
                {
                    builder.AppendLine("  Could not read the device properties.");
                    builder.AppendLine();
                    continue;
                }

                builder.AppendLine($"  Model       {device.Manufacturer} {device.Model}".TrimEnd());
                builder.AppendLine($"  Android     {device.AndroidVersion}  (build {device.BuildId})");
                builder.AppendLine($"  Platform    {device.Platform}");
                builder.AppendLine($"  Bootloader  {device.BootState}  locked={device.FlashLocked}");
                builder.AppendLine();
            }

            _android.Text = builder.ToString().TrimEnd();
            _status.Text = $"{devices.Count} device(s) reported by adb.";
        }
        catch (Exception ex)
        {
            _android.Text = ex.Message;
            _status.Text = "The scan failed.";
        }
        finally
        {
            _scan.IsEnabled = true;
        }
    }

    private void RefreshUsb()
    {
        try
        {
            if (!UsbDeviceEnumerator.IsSupported)
            {
                _usb.Text = "USB listing is only implemented on Windows and Linux.";
                return;
            }

            var devices = new UsbDeviceEnumerator().EnumerateDevices();
            if (devices.Count == 0)
            {
                _usb.Text = "No USB devices were reported by this machine.";
                return;
            }

            var builder = new StringBuilder();
            foreach (var device in devices.Take(20))
            {
                builder.AppendLine(device.DisplayName);
                var details = device.VidPid;
                if (!string.IsNullOrWhiteSpace(device.Manufacturer))
                    details = string.Join(" · ", new[] { details, device.Manufacturer }.Where(part => !string.IsNullOrWhiteSpace(part)));
                if (!string.IsNullOrWhiteSpace(details))
                    builder.AppendLine("  " + details);
            }

            if (devices.Count > 20)
                builder.AppendLine($"… and {devices.Count - 20} more.");

            _usb.Text = builder.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            _usb.Text = "Could not read the USB inventory: " + ex.Message;
        }
    }
}
