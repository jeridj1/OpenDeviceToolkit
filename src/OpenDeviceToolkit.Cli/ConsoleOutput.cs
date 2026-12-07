using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Cli;

/// <summary>
/// Console output helpers. Colour is suppressed automatically when output is
/// redirected or NO_COLOR is set, so logs and CI output stay readable.
/// </summary>
internal static class Ui
{
    private static readonly bool ColorEnabled =
        !Console.IsOutputRedirected &&
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

    public static void Header(string text)
    {
        Write(string.Empty);
        Write(text, ConsoleColor.Cyan);
        Write(new string('-', Math.Min(72, Math.Max(8, text.Length))), ConsoleColor.DarkGray);
    }

    public static void Section(string text) => Write(string.Empty + text, ConsoleColor.Yellow);

    public static void Line(string text = "") => Write(text);

    public static void Detail(string label, string? value) => Write($"  {label,-22} {value}");

    public static void Success(string text) => Write(text, ConsoleColor.Green);

    public static void Warn(string text) => Write(text, ConsoleColor.Yellow);

    public static void Error(string text) => Write(text, ConsoleColor.Red);

    public static void Info(string text) => Write(text, ConsoleColor.DarkGray);

    public static void Status(DiagnosticStatus status, string name, string value, string? evidence = null)
    {
        var color = status switch
        {
            DiagnosticStatus.Pass => ConsoleColor.Green,
            DiagnosticStatus.Warning => ConsoleColor.Yellow,
            DiagnosticStatus.Fail => ConsoleColor.Red,
            _ => ConsoleColor.DarkGray
        };
        Write($"[{status.ToString().ToUpperInvariant(),-7}] {name}: {value}", color);
        if (!string.IsNullOrWhiteSpace(evidence))
            Write("          " + evidence, ConsoleColor.DarkGray);
    }

    /// <summary>Asks a yes/no question. Returns false when input is not interactive.</summary>
    public static bool Confirm(string question)
    {
        if (Console.IsInputRedirected)
        {
            Warn("Refusing to continue: the operation needs explicit confirmation but no interactive terminal is attached.");
            Warn("Re-run in a terminal, or pass the documented confirmation flag (for example --confirm).");
            return false;
        }

        Console.Write(question + " [y/N] ");
        var answer = Console.ReadLine();
        return answer is not null && answer.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads a secret from stdin without echoing it when possible.</summary>
    public static string? ReadSecret(string prompt)
    {
        if (Console.IsInputRedirected)
            return Console.ReadLine();

        Console.Write(prompt);
        var builder = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return builder.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (builder.Length > 0)
                    builder.Length--;
                continue;
            }
            if (!char.IsControl(key.KeyChar))
                builder.Append(key.KeyChar);
        }
    }

    private static void Write(string text, ConsoleColor color = ConsoleColor.Gray)
    {
        if (!ColorEnabled)
        {
            Console.WriteLine(text);
            return;
        }

        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ForegroundColor = previous;
    }
}
