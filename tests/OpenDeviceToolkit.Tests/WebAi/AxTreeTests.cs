using System.Text.Json;
using OpenDeviceToolkit.Core.Ai.Web;

namespace OpenDeviceToolkit.Tests.WebAi;

public class AxTreeTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string Node(
        string role,
        string name,
        int backendId,
        bool ignored = false,
        bool disabled = false,
        bool readOnly = false)
    {
        var properties = new List<string>();
        if (disabled)
            properties.Add("{\"name\":\"disabled\",\"value\":{\"type\":\"boolean\",\"value\":true}}");
        if (readOnly)
            properties.Add("{\"name\":\"readonly\",\"value\":{\"type\":\"boolean\",\"value\":true}}");

        return $$"""
        {
          "role": {"value": "{{role}}"},
          "name": {"value": "{{name}}"},
          "ignored": {{(ignored ? "true" : "false")}},
          "backendDOMNodeId": {{backendId}},
          "properties": [{{string.Join(",", properties)}}]
        }
        """;
    }

    private static JsonElement Tree(params string[] nodes) =>
        Parse("{\"nodes\":[" + string.Join(",", nodes) + "]}");

    [Fact]
    public void Find_PicksTheTextboxNamedLikeAComposer()
    {
        var tree = Tree(
            Node("textbox", "Search", 1),
            Node("textbox", "Message Gemini", 2),
            Node("button", "Send", 3));

        var node = AxTree.Find(tree, "textbox", new[] { "message", "prompt" });

        Assert.NotNull(node);
        Assert.Equal(2, node!.BackendNodeId);
        Assert.Equal("Message Gemini", node.Name);
    }

    [Fact]
    public void Find_PrefersTheEarliestListedTerm()
    {
        var tree = Tree(
            Node("button", "Send", 1),
            Node("button", "Send message", 2));

        var node = AxTree.Find(tree, "button", new[] { "send message", "send" });

        Assert.Equal(2, node!.BackendNodeId);
    }

    [Fact]
    public void Find_IgnoresHiddenDisabledAndReadOnlyNodes()
    {
        var tree = Tree(
            Node("textbox", "Message", 1, ignored: true),
            Node("textbox", "Message", 2, disabled: true),
            Node("textbox", "Message", 3, readOnly: true),
            Node("textbox", "Message", 4));

        var node = AxTree.Find(tree, "textbox", new[] { "message" });

        Assert.Equal(4, node!.BackendNodeId);
    }

    [Fact]
    public void Find_WithNoTermsReturnsTheLastTextbox()
    {
        var tree = Tree(
            Node("textbox", "Search", 1),
            Node("textbox", "Unlabelled", 2));

        Assert.Equal(2, AxTree.Find(tree, "textbox", null)!.BackendNodeId);
    }

    [Fact]
    public void Find_ReturnsNullWhenNoTermMatches()
    {
        var tree = Tree(Node("button", "Settings", 1));

        Assert.Null(AxTree.Find(tree, "button", new[] { "send" }));
    }

    [Fact]
    public void Find_ReturnsNullForWrongRoleAndMalformedTrees()
    {
        var tree = Tree(Node("textbox", "Message", 1));

        Assert.Null(AxTree.Find(tree, "button", null));
        Assert.Null(AxTree.Find(Parse("{}"), "textbox", null));
        Assert.Null(AxTree.Find(Parse("[]"), "textbox", null));
    }
}
