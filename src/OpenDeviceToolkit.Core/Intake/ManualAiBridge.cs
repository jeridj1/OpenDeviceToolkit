using System.Text;
using OpenDeviceToolkit.Core.Ai;

namespace OpenDeviceToolkit.Core.Intake;

/// <summary>
/// The no-key, no-account path to language-model help.
///
/// ODT writes a self-contained packet (system rules + objective + evidence +
/// the exact JSON schema). The operator pastes it into any chat they already
/// use, then pastes the reply back with <c>odt ask --import</c>. Nothing is
/// sent anywhere by ODT, no key is stored, and the reply is validated by the
/// same strict parser used for cloud providers.
/// </summary>
public static class ManualAiBridge
{
    public const string DefaultFileName = "ai-packet.md";

    /// <summary>
    /// Builds the paste-ready packet. Ends with the exact command to bring the
    /// answer back, so a user who reads nothing else still knows the next step.
    /// </summary>
    public static string BuildPacket(AiRequest request, string? attachmentNote = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# ODT analysis packet");
        builder.AppendLine();
        builder.AppendLine("Copy everything below the line into any AI chat, then paste its reply back into ODT.");
        builder.AppendLine("No account, key or network call is required from Open Device Toolkit itself.");
        builder.AppendLine();
        builder.AppendLine("---");
        builder.AppendLine();
        builder.AppendLine(AiPrompts.BuildSystemPrompt());
        builder.AppendLine();
        builder.AppendLine(AiPrompts.BuildUserPrompt(request));

        if (!string.IsNullOrWhiteSpace(attachmentNote))
        {
            builder.AppendLine();
            builder.AppendLine("ATTACHMENT:");
            builder.AppendLine(attachmentNote.Trim());
            builder.AppendLine("If the chat supports images, attach the photo named above together with this text.");
        }

        builder.AppendLine();
        builder.AppendLine("REMINDER: reply with the single JSON object only.");
        builder.AppendLine();
        builder.AppendLine("---");
        builder.AppendLine("Next step: save the reply as reply.json, then run:");
        builder.AppendLine("  odt ask --import reply.json");
        return builder.ToString();
    }

    /// <summary>
    /// Turns a pasted model reply into a validated recommendation. Never
    /// throws: malformed input yields a recommendation carrying warnings.
    /// </summary>
    public static AiRecommendation ParseReply(string raw) =>
        AiPrompts.ParseRecommendation(raw, AiProviderKind.None);

    /// <summary>Writes a packet into the workspace and returns the file path.</summary>
    public static string WritePacket(string directory, string packet, string fileName = DefaultFileName)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, packet);
        return path;
    }
}
