namespace OpenDeviceToolkit.Core.Ai.Web;

/// <summary>
/// A free web chat that ODT can drive through the operator's own signed-in
/// browser. No API key is involved: ODT opens a dedicated Chrome profile, the
/// operator signs in once, and later runs reuse that session.
///
/// Selectors are ordered best-first and are re-checked on every run, because
/// these sites change their markup without notice. A selector list is a
/// best-effort locator, not a contract.
/// </summary>
public sealed record BrowserTarget(
    string Id,
    string DisplayName,
    string Url,
    string AccountNote,
    IReadOnlyList<string> ComposerSelectors,
    IReadOnlyList<string> SendSelectors,
    IReadOnlyList<string> ReplySelectors,
    IReadOnlyList<string> LoginMarkers,
    bool AcceptsImages)
{
    public string Describe() => $"{Id,-9} {DisplayName} - {AccountNote}";
}

/// <summary>
/// The sites ODT knows how to drive. All of them have a free tier and accept
/// image attachments, which is what makes photo analysis possible without a key.
/// </summary>
public static class BrowserCatalog
{
    private static readonly string[] SignInMarkers = { "sign in", "sign-in", "log in", "log-in", "continue with google" };

    public static IReadOnlyList<BrowserTarget> All { get; } = new[]
    {
        new BrowserTarget(
            "aistudio",
            "Google AI Studio",
            "https://aistudio.google.com/prompts/new_chat",
            "free with a Google account; best for long, detailed photo analysis",
            new[]
            {
                "textarea",
                "div[contenteditable=\"true\"][role=\"textbox\"]",
                "div[contenteditable=\"true\"]"
            },
            new[]
            {
                "button[aria-label*=\"Run\" i]",
                "button[aria-label*=\"Send\" i]",
                "button[type=\"submit\"]"
            },
            new[]
            {
                "ms-chat-turn .text-chunk",
                "ms-chat-turn ms-markdown",
                ".model-response-text",
                "ms-markdown"
            },
            SignInMarkers,
            AcceptsImages: true),

        new BrowserTarget(
            "gemini",
            "Gemini",
            "https://gemini.google.com/app",
            "free with a Google account; good general vision model",
            new[]
            {
                "rich-textarea div[contenteditable=\"true\"]",
                "div[contenteditable=\"true\"][role=\"textbox\"]",
                "textarea"
            },
            new[]
            {
                "button[aria-label*=\"Send message\" i]",
                "button[aria-label*=\"Send\" i]",
                "button.send-button"
            },
            new[]
            {
                "message-content",
                ".model-response-text",
                "div.markdown"
            },
            SignInMarkers,
            AcceptsImages: true),

        new BrowserTarget(
            "chatgpt",
            "ChatGPT",
            "https://chatgpt.com/",
            "free account; strong general reasoning, image upload supported",
            new[]
            {
                "#prompt-textarea",
                "div[contenteditable=\"true\"][id=\"prompt-textarea\"]",
                "div[contenteditable=\"true\"]"
            },
            new[]
            {
                "button[data-testid=\"send-button\"]",
                "button[aria-label*=\"Send\" i]"
            },
            new[]
            {
                "[data-message-author-role=\"assistant\"] .markdown",
                "[data-message-author-role=\"assistant\"]"
            },
            SignInMarkers,
            AcceptsImages: true),

        new BrowserTarget(
            "copilot",
            "Microsoft Copilot",
            "https://copilot.microsoft.com/",
            "free with a Microsoft account; uses GPT-class vision models",
            new[]
            {
                "textarea#userInput",
                "textarea",
                "div[contenteditable=\"true\"]"
            },
            new[]
            {
                "button[aria-label*=\"Submit\" i]",
                "button[title*=\"Send\" i]",
                "button[aria-label*=\"Send\" i]"
            },
            new[]
            {
                "[data-content=\"ai-message\"]",
                ".ac-textBlock"
            },
            SignInMarkers,
            AcceptsImages: true),

        new BrowserTarget(
            "claude",
            "Claude",
            "https://claude.ai/new",
            "free account; careful, conservative hardware descriptions",
            new[]
            {
                "div[contenteditable=\"true\"].ProseMirror",
                "div[contenteditable=\"true\"]",
                "textarea"
            },
            new[]
            {
                "button[aria-label*=\"Send\" i]",
                "button[aria-label*=\"send\" i]"
            },
            new[]
            {
                "div.font-claude-message",
                ".font-claude-message"
            },
            SignInMarkers,
            AcceptsImages: true)
    };

    public static BrowserTarget Default => All[0];

    public static BrowserTarget? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return All.FirstOrDefault(t => t.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static string IdList => string.Join(", ", All.Select(t => t.Id));
}
