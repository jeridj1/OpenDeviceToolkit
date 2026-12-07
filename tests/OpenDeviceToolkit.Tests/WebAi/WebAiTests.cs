using OpenDeviceToolkit.Core.Ai.Web;

namespace OpenDeviceToolkit.Tests.WebAi;

public class BrowserCatalogTests
{
    [Fact]
    public void EveryTargetHasUniqueIdAndHttpsUrl()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in BrowserCatalog.All)
        {
            Assert.True(ids.Add(target.Id), "Duplicate browser target id: " + target.Id);
            Assert.StartsWith("https://", target.Url, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(target.DisplayName));
            Assert.NotEmpty(target.ComposerSelectors);
            Assert.NotEmpty(target.SendSelectors);
            Assert.NotEmpty(target.ReplySelectors);
        }
    }

    [Fact]
    public void DefaultTargetIsInTheCatalog()
    {
        Assert.Contains(BrowserCatalog.Default, BrowserCatalog.All);
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        Assert.NotNull(BrowserCatalog.Find("GEMINI"));
        Assert.Equal("gemini", BrowserCatalog.Find("Gemini")!.Id);
    }

    [Fact]
    public void Find_ReturnsNullForUnknownAndEmpty()
    {
        Assert.Null(BrowserCatalog.Find("nope"));
        Assert.Null(BrowserCatalog.Find(null));
        Assert.Null(BrowserCatalog.Find("  "));
    }

    [Fact]
    public void EveryTargetAcceptsImages()
    {
        // The whole photo pipeline depends on this; a target that cannot take
        // an image must not be offered for photo analysis.
        Assert.All(BrowserCatalog.All, target => Assert.True(target.AcceptsImages, target.Id));
    }

    [Fact]
    public void IdList_ListsEveryId()
    {
        foreach (var target in BrowserCatalog.All)
            Assert.Contains(target.Id, BrowserCatalog.IdList, StringComparison.Ordinal);
    }
}

public class PhotoPromptTests
{
    [Fact]
    public void Build_IncludesTheQuestionAndImageNames()
    {
        var prompt = PhotoPrompt.Build(
            "Which pads are UART?",
            new[] { "board-top.jpg", "board-bottom.jpg" },
            "STM32 board from a wheelchair joystick");

        Assert.Contains("Which pads are UART?", prompt, StringComparison.Ordinal);
        Assert.Contains("board-top.jpg", prompt, StringComparison.Ordinal);
        Assert.Contains("board-bottom.jpg", prompt, StringComparison.Ordinal);
        Assert.Contains("wheelchair joystick", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_AlwaysAsksForFindingsUnknownsAndChecks()
    {
        var prompt = PhotoPrompt.Build(null, Array.Empty<string>());
        Assert.Contains("FINDINGS", prompt, StringComparison.Ordinal);
        Assert.Contains("UNKNOWNS", prompt, StringComparison.Ordinal);
        Assert.Contains("NEXT CHECKS", prompt, StringComparison.Ordinal);
        Assert.Contains("SAFETY", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_UsesTheDefaultQuestionWhenNoneIsGiven()
    {
        var prompt = PhotoPrompt.Build("  ", new[] { "a.png" });
        Assert.Contains(PhotoPrompt.DefaultQuestion, prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_WarnsAgainstInventingPartNumbers()
    {
        var prompt = PhotoPrompt.Build("identify", new[] { "a.png" });
        Assert.Contains("never guess a part number", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("illegible", prompt, StringComparison.OrdinalIgnoreCase);
    }
}

public class WebAiRequestTests
{
    [Fact]
    public void Request_DefaultsToAThreeMinuteTimeout()
    {
        var request = new WebAiRequest
        {
            Target = BrowserCatalog.Default,
            Prompt = "analyse"
        };

        Assert.Equal(TimeSpan.FromMinutes(3), request.Timeout);
        Assert.Empty(request.Images);
    }
}
