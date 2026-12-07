using System.Text;
using System.Text.Json;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Ai.Web;

namespace OpenDeviceToolkit.Cli;

/// <summary>
/// Photo analysis through a free web AI the operator is already signed into,
/// plus the paste-back fallback for when no browser can be driven.
///
/// Nothing here uses an API key. ODT opens its own Chromium profile (so normal
/// browsing is untouched), reuses the sign-in stored there, attaches the photos
/// and reads the answer back.
/// </summary>
internal static class WebAiCommands
{
    private static readonly string[] ImageExtensions =
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".heic", ".heif", ".tif", ".tiff"
    };

    // ------------------------------------------------------------------ photo

    public static async Task<int> PhotoAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options,
            "ask", "site", "timeout", "manual", "json", "out", "no-save", "profile", "browser",
            "context", "login", "status", "import", "sites");

        var wantsJson = options.Has("json");

        if (options.Has("sites"))
        {
            PrintSites();
            return 0;
        }

        var site = BrowserCatalog.Find(options.Get("site", BrowserCatalog.Default.Id));
        if (site is null)
        {
            Ui.Error($"Unknown --site. Use one of: {BrowserCatalog.IdList}");
            return 2;
        }

        if (options.Has("import"))
            return ImportReply(options, site);

        if (options.Has("login"))
            return await LoginAsync(site, options.Get("profile"), options.Get("browser")).ConfigureAwait(false);

        if (options.Has("status"))
            return await StatusAsync(site, options.Get("profile")).ConfigureAwait(false);

        var images = new List<string>();
        foreach (var candidate in options.Positional)
        {
            var full = Path.GetFullPath(candidate);
            if (!File.Exists(full))
            {
                Ui.Error($"Photo not found: {full}");
                return 1;
            }

            if (!ImageExtensions.Contains(Path.GetExtension(full), StringComparer.OrdinalIgnoreCase))
                Ui.Warn($"{Path.GetFileName(full)} is not a common photo format; the site may refuse it.");

            images.Add(full);
        }

        if (images.Count == 0)
        {
            Ui.Error("Name at least one photo.");
            Ui.Info("Example: odt photo board-top.jpg board-bottom.jpg --ask \"find the debug pads\"");
            Ui.Info("No browser? Add --manual and ODT writes a packet you can paste into any chat.");
            return 2;
        }

        if (images.Count > 8)
        {
            Ui.Error("At most 8 photos per request; free web chats reject more.");
            return 2;
        }

        var question = options.Get("ask") ?? PhotoPrompt.DefaultQuestion;
        var prompt = PhotoPrompt.Build(question, images.Select(image => Path.GetFileName(image) ?? image).ToList(), options.Get("context"));

        if (options.Has("manual"))
            return WriteManualPacket(site, prompt, images, options);

        var timeout = TimeSpan.FromMinutes(3);
        var timeoutText = options.Get("timeout");
        if (timeoutText is not null)
        {
            if (!int.TryParse(timeoutText, out var seconds) || seconds < 30 || seconds > 1800)
            {
                Ui.Error("--timeout must be between 30 and 1800 seconds.");
                return 2;
            }
            timeout = TimeSpan.FromSeconds(seconds);
        }

        if (!wantsJson)
        {
            Ui.Header("Photo analysis");
            Ui.Detail("Site", $"{site.DisplayName} ({site.Url})");
            Ui.Detail("Photos", images.Count.ToString());
            Ui.Detail("Browser profile", BrowserSession.DefaultProfileDirectory);
            Ui.Info("Free web account only; no API key is used. The browser window is left open so the sign-in is kept.");
        }

        WebAiResult result;
        try
        {
            using var session = await BrowserSession
                .LaunchOrConnectAsync(options.Get("profile"), options.Get("browser"), wantsJson ? null : Ui.Info)
                .ConfigureAwait(false);

            result = await WebAiBridge
                .AskAsync(session, new WebAiRequest
                {
                    Target = site,
                    Prompt = prompt,
                    Images = images,
                    Timeout = timeout
                }, wantsJson ? null : Ui.Info)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or FileNotFoundException
                                   or System.Net.WebSockets.WebSocketException or System.Net.Http.HttpRequestException)
        {
            if (wantsJson)
                Console.Error.WriteLine(JsonSerializer.Serialize(new { ok = false, site = site.Id, error = ex.Message }));
            else
            {
                Ui.Error("Could not use the browser: " + ex.Message);
                Ui.Info("Nothing was sent. ODT wrote a paste-ready packet instead.");
            }

            WriteManualPacket(site, prompt, images, options);
            return 3;
        }

        if (!result.Ok)
        {
            if (wantsJson)
            {
                Console.Error.WriteLine(JsonSerializer.Serialize(new
                {
                    ok = false,
                    site = site.Id,
                    error = result.Error,
                    needsLogin = result.NeedsLogin,
                    pageUrl = result.PageUrl
                }));
            }
            else
            {
                Ui.Error(result.Error ?? "The site did not answer.");
                if (result.NeedsLogin)
                {
                    Ui.Info($"Sign in once: odt webai login --site {site.Id}");
                    Ui.Info("Then run the same photo command again; the sign-in is remembered.");
                }
            }

            if (result.NeedsLogin)
                WriteManualPacket(site, prompt, images, options);

            return 3;
        }

        if (!string.IsNullOrWhiteSpace(result.Error) && !wantsJson)
            Ui.Warn(result.Error);

        var reportPath = SaveReport(site, prompt, images, result.Reply, result.PageUrl, options);

        if (wantsJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true,
                site = site.Id,
                reply = result.Reply,
                report = reportPath,
                warning = result.Error,
                elapsedSeconds = Math.Round(result.Elapsed.TotalSeconds, 1),
                pageUrl = result.PageUrl
            }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }

        Ui.Success($"Reply received in {result.Elapsed.TotalSeconds:0} s from {site.DisplayName}.");
        Ui.Line();
        Ui.Line(result.Reply);

        if (reportPath is not null)
        {
            Ui.Line();
            Ui.Success("Saved with the photos and prompt as evidence: " + reportPath);
        }

        Ui.Line();
        Ui.Warn("Treat the analysis as unverified advice. Confirm voltages, pinouts and part numbers on the real board.");
        return 0;
    }

    // ------------------------------------------------------------------ webai

    public static async Task<int> WebAiAsync(string[] args)
    {
        var options = new CommandOptions(args);
        RejectUnknown(options, "site", "profile", "browser");

        var action = options.Positional.Count > 0 ? options.Positional[0].ToLowerInvariant() : "status";
        var site = BrowserCatalog.Find(options.Get("site", BrowserCatalog.Default.Id));
        if (site is null)
        {
            Ui.Error($"Unknown --site. Use one of: {BrowserCatalog.IdList}");
            return 2;
        }

        switch (action)
        {
            case "sites":
            case "list":
                PrintSites();
                return 0;

            case "status":
                return await StatusAsync(site, options.Get("profile")).ConfigureAwait(false);

            case "login":
                return await LoginAsync(site, options.Get("profile"), options.Get("browser")).ConfigureAwait(false);

            default:
                Ui.Error($"Unknown webai action '{action}'. Use: sites, status, login.");
                return 2;
        }
    }

    /// <summary>
    /// Opens the ODT browser profile at the site so the operator can sign in
    /// once. The browser is deliberately left running; closing it would throw
    /// away nothing (the profile persists), but leaving it open shows the state.
    /// </summary>
    private static async Task<int> LoginAsync(BrowserTarget site, string? profile, string? browser)
    {
        Ui.Header($"Sign in to {site.DisplayName}");
        Ui.Detail("URL", site.Url);
        Ui.Detail("Account", site.AccountNote);
        Ui.Info("This opens a separate ODT browser profile, not your normal browser window.");

        try
        {
            using var session = await BrowserSession.LaunchOrConnectAsync(profile, browser, Ui.Info).ConfigureAwait(false);
            var tab = await session.GetPageAsync().ConfigureAwait(false);
            await using var cdp = await CdpClient.ConnectAsync(new Uri(tab.WebSocketUrl)).ConfigureAwait(false);
            await cdp.SendAsync("Page.navigate", new { url = site.Url }).ConfigureAwait(false);

            Ui.Success("Browser opened. Sign in there, then leave it open or close it; the sign-in is saved in the ODT profile.");
            Ui.Info("Next: odt photo board.jpg --site " + site.Id);
            Ui.Info($"Profile: {session.ProfileDirectory}");
            return 0;
        }
        catch (Exception ex)
        {
            Ui.Error("Could not open the browser: " + ex.Message);
            Ui.Info("Install Chrome/Chromium/Edge/Brave, or pass --browser <path>, or use 'odt photo --manual'.");
            return 1;
        }
    }

    private static async Task<int> StatusAsync(BrowserTarget site, string? profile)
    {
        Ui.Header("Free web AI targets");
        foreach (var target in BrowserCatalog.All)
            Ui.Line("  " + target.Describe());
        Ui.Line("  " + new string(' ', 10) + "URL: " + site.Url);

        Ui.Header("Browsers ODT can drive");
        var browsers = BrowserLocator.FindAll();
        if (browsers.Count == 0)
        {
            Ui.Warn("No Chrome, Chromium, Edge or Brave found. Install one, or use 'odt photo --manual'.");
        }
        else
        {
            foreach (var install in browsers)
                Ui.Line($"  {install.Name}: {install.ExecutablePath}");
        }

        var profileDirectory = string.IsNullOrWhiteSpace(profile)
            ? BrowserSession.DefaultProfileDirectory
            : Path.GetFullPath(profile);
        Ui.Detail("ODT profile", profileDirectory);

        var running = await BrowserSession.IsRunningAsync(profile).ConfigureAwait(false);
        Ui.Detail("Browser session", running
            ? "running; a saved sign-in will be reused"
            : "not running; it starts on the first photo request");

        Ui.Line();
        Ui.Info("Sign-in state lives in that profile's cookie store, so ODT cannot report it without opening the site.");
        Ui.Info($"Check it with: odt webai login --site {site.Id}");
        Ui.Info("If a site changes its layout, use 'odt photo --manual' and paste the packet in by hand.");
        return 0;
    }

    private static void PrintSites()
    {
        Ui.Header("Free web AI sites (no API key)");
        foreach (var target in BrowserCatalog.All)
        {
            Ui.Line("  " + target.Describe());
            Ui.Line("      " + target.Url);
        }

        Ui.Line();
        Ui.Info("Sign in once per site: odt webai login --site gemini");
        Ui.Info("Then: odt photo board.jpg --site gemini --ask \"what is this board?\"");
        Ui.Info("These are ordinary free web accounts; ODT never sees or stores your password.");
    }

    // ----------------------------------------------------------------- manual

    private static int WriteManualPacket(BrowserTarget site, string prompt, IReadOnlyList<string> images, CommandOptions options)
    {
        var workspace = Config.Current.Workspace.ToWorkspace();
        workspace.EnsureDirectories();

        var builder = new StringBuilder();
        builder.AppendLine("# ODT photo analysis packet");
        builder.AppendLine();
        builder.AppendLine($"Site: {site.DisplayName} - {site.Url}");
        builder.AppendLine($"Account: {site.AccountNote}");
        builder.AppendLine();
        builder.AppendLine("1. Open the site above in any browser you are already signed into.");
        builder.AppendLine("2. Attach these files:");
        foreach (var image in images)
            builder.AppendLine("   - " + image);
        builder.AppendLine("3. Paste everything between the lines below as the message.");
        builder.AppendLine();
        builder.AppendLine("---");
        builder.AppendLine(prompt.Trim());
        builder.AppendLine("---");
        builder.AppendLine();
        builder.AppendLine("4. Save the reply as a text file, then run:");
        builder.AppendLine($"   odt photo --import reply.txt --site {site.Id}");

        var packetPath = Path.Combine(workspace.Reports, "photo-packet.md");
        File.WriteAllText(packetPath, builder.ToString());

        Ui.Header("Paste-ready photo packet");
        Ui.Detail("Packet", packetPath);
        Ui.Detail("Photos", images.Count.ToString());
        Ui.Detail("Site", site.Url);
        Ui.Info("Attach the photos in the chat, paste the packet text, then bring the answer back with --import.");
        Ui.Info("Nothing was sent anywhere by ODT.");
        return 0;
    }

    private static int ImportReply(CommandOptions options, BrowserTarget site)
    {
        var path = options.Require("import");
        if (!File.Exists(path))
        {
            Ui.Error($"Reply file not found: {Path.GetFullPath(path)}");
            return 1;
        }

        var reply = File.ReadAllText(path).Trim();
        if (reply.Length == 0)
        {
            Ui.Error("The reply file is empty.");
            return 1;
        }

        var saved = SaveReport(
            site,
            "(imported reply; the prompt was pasted by hand)",
            Array.Empty<string>(),
            reply,
            null,
            options,
            "photo-import");

        Ui.Header("Imported photo analysis");
        Ui.Line(reply);
        if (saved is not null)
        {
            Ui.Line();
            Ui.Success("Saved to: " + saved);
        }
        return 0;
    }

    // ---------------------------------------------------------------- reports

    private static string? SaveReport(
        BrowserTarget site,
        string prompt,
        IReadOnlyList<string> images,
        string reply,
        string? pageUrl,
        CommandOptions options,
        string prefix = "photo")
    {
        if (options.Has("no-save"))
            return null;

        var text = new StringBuilder();
        text.AppendLine($"# Photo analysis - {site.DisplayName}");
        text.AppendLine();
        text.AppendLine($"- Date: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        text.AppendLine($"- Site: {site.DisplayName} ({site.Url})");
        if (!string.IsNullOrWhiteSpace(pageUrl))
            text.AppendLine($"- Page: {pageUrl}");
        text.AppendLine("- Provider: operator's free web account through the ODT browser profile");
        text.AppendLine("- API key: none");
        text.AppendLine();
        text.AppendLine("## Photos");
        if (images.Count == 0)
        {
            text.AppendLine("(none recorded)");
        }
        else
        {
            foreach (var image in images)
                text.AppendLine($"- `{image}`");
        }

        text.AppendLine();
        text.AppendLine("## Prompt");
        text.AppendLine();
        text.AppendLine("```text");
        text.AppendLine(prompt.Trim());
        text.AppendLine("```");
        text.AppendLine();
        text.AppendLine("## Reply");
        text.AppendLine();
        text.AppendLine(reply.Trim());
        text.AppendLine();
        text.AppendLine("---");
        text.AppendLine("Unverified model output. Confirm part numbers, voltages and pinouts on the real hardware.");
        text.AppendLine();

        var explicitPath = options.Get("out");
        string path;
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            path = Path.GetFullPath(explicitPath);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
        }
        else
        {
            var workspace = Config.Current.Workspace.ToWorkspace();
            workspace.EnsureDirectories();
            path = Path.Combine(workspace.Reports, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}.md");
        }

        File.WriteAllText(path, text.ToString());
        return path;
    }

    private static void RejectUnknown(CommandOptions options, params string[] allowed)
    {
        var unknown = options.Unknown(allowed);
        if (unknown.Count > 0)
            throw new UsageException("Unknown option(s): " + string.Join(", ", unknown.Select(u => "--" + u)));
    }
}
