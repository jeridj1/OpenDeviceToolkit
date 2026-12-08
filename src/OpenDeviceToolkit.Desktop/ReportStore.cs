using System.Diagnostics;
using System.Text;
using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Desktop;

/// <summary>
/// Saving and listing the reports the CLI also writes, in the same workspace,
/// so the GUI and the terminal share one place.
/// </summary>
internal static class ReportStore
{
    public static Workspace Current => Config.Current.Workspace.ToWorkspace();

    public static string ReportsDirectory
    {
        get
        {
            var workspace = Current;
            workspace.EnsureDirectories();
            return workspace.Reports;
        }
    }

    /// <summary>Where saved investigation sessions live, so they can be reloaded and resumed.</summary>
    public static string InvestigationsDirectory
    {
        get
        {
            var workspace = Current;
            workspace.EnsureDirectories();
            var directory = Path.Combine(workspace.WorkspaceData, "Investigations");
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    /// <summary>Writes an investigation report into the same folder the Reports screen lists.</summary>
    public static string SaveInvestigation(string markdown)
    {
        var path = Path.Combine(ReportsDirectory, $"investigation-{DateTime.Now:yyyyMMdd-HHmmss}.md");
        File.WriteAllText(path, markdown);
        return path;
    }

    public static string SavePhotoReport(string site, string prompt, IReadOnlyList<string> images, string reply, string? pageUrl, TimeSpan elapsed)
    {
        var directory = ReportsDirectory;
        var path = Path.Combine(directory, $"photo-{DateTime.Now:yyyyMMdd-HHmmss}.md");

        var builder = new StringBuilder();
        builder.AppendLine("# Photo analysis");
        builder.AppendLine();
        builder.AppendLine($"- Site: {site}");
        builder.AppendLine($"- When: {DateTime.Now:yyyy-MM-dd HH:mm}");
        builder.AppendLine($"- Elapsed: {elapsed.TotalSeconds:0.0} s");
        builder.AppendLine($"- Photos: {string.Join(", ", images.Select(Path.GetFileName))}");
        if (!string.IsNullOrWhiteSpace(pageUrl))
            builder.AppendLine($"- Page: {pageUrl}");
        builder.AppendLine();
        builder.AppendLine("## Prompt");
        builder.AppendLine();
        builder.AppendLine(prompt);
        builder.AppendLine();
        builder.AppendLine("## Reply");
        builder.AppendLine();
        builder.AppendLine(reply);

        File.WriteAllText(path, builder.ToString());
        return path;
    }

    public static IReadOnlyList<FileInfo> Recent(int count = 25)
    {
        var directory = ReportsDirectory;
        if (!Directory.Exists(directory))
            return Array.Empty<FileInfo>();

        return new DirectoryInfo(directory)
            .GetFiles("*.md")
            .OrderByDescending(file => file.LastWriteTime)
            .Take(count)
            .ToList();
    }

    public static void OpenWithShell(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Opening a file is a convenience; a missing handler is not an error
            // worth interrupting the operator with.
        }
    }
}
