using OpenDeviceToolkit.App;

namespace OpenDeviceToolkit.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        Application.ThreadException += (_, e) => ReportFatal(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportFatal(e.ExceptionObject as Exception);

        try
        {
            Application.Run(new DashboardShell());
        }
        catch (Exception ex)
        {
            ReportFatal(ex);
        }
    }

    private static void ReportFatal(Exception? exception)
    {
        var message = exception?.ToString() ?? "Unknown error.";
        try
        {
            var logDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "OpenDeviceToolkit");
            Directory.CreateDirectory(logDirectory);
            File.AppendAllText(
                Path.Combine(logDirectory, "crash.log"),
                DateTime.Now.ToString("O") + Environment.NewLine + message + Environment.NewLine + Environment.NewLine);
        }
        catch
        {
            // Reporting must never throw.
        }

        MessageBox.Show(
            "Open Device Toolkit hit an unexpected error and needs to close.\n\n" +
            message + "\n\nDetails were written to %APPDATA%\\OpenDeviceToolkit\\crash.log.",
            "Open Device Toolkit",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
