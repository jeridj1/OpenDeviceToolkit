namespace OpenDeviceToolkit.Setup;

/// <summary>Console helpers for the guided installer.</summary>
internal static class Ui
{
    public static bool Interactive { get; set; } = !Console.IsInputRedirected;

    public static void Banner()
    {
        var line = new string('=', 64);
        Console.WriteLine(line);
        Console.WriteLine($"  {InstallLayout.ProductName} - Setup {Installer.Version}");
        Console.WriteLine("  Guided installer for Linux and Windows");
        Console.WriteLine(line);
    }

    public static void Step(int number, int total, string title)
    {
        Console.WriteLine();
        Console.WriteLine($"[{number}/{total}] {title}");
        Console.WriteLine(new string('-', Math.Min(64, title.Length + 8)));
    }

    public static void Info(string message) => Console.WriteLine("  " + message);

    public static void Detail(string label, string value) => Console.WriteLine($"  {label,-22} {value}");

    public static void Success(string message) => Console.WriteLine("  OK    " + message);

    public static void Warn(string message) => Console.WriteLine("  WARN  " + message);

    public static void Error(string message) => Console.Error.WriteLine("  ERROR " + message);

    /// <summary>
    /// Asks a yes/no question. In silent mode, or when stdin is not a terminal,
    /// the documented default is used so the installer can never hang in a
    /// script or CI job.
    /// </summary>
    public static bool Ask(string question, bool defaultYes)
    {
        if (!Interactive)
            return defaultYes;

        Console.Write("  " + question + (defaultYes ? " [Y/n] " : " [y/N] "));
        var answer = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(answer))
            return defaultYes;

        return answer.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
    }
}
