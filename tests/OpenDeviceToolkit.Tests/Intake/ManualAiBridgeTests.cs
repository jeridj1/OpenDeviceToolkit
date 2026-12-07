using OpenDeviceToolkit.Core.Ai;
using OpenDeviceToolkit.Core.Intake;
using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Tests.Intake;

public class ManualAiBridgeTests
{
    [Fact]
    public void BuildPacket_ContainsRulesSchemaAndNextCommand()
    {
        var packet = ManualAiBridge.BuildPacket(new AiRequest
        {
            Objective = "identify the unmarked chip",
            TargetSummary = "unknown board",
            AuthorizedEnvelope = RiskLevel.ReadOnly
        }, "photo: board-top.jpg");

        Assert.Contains("Required JSON schema", packet, StringComparison.Ordinal);
        Assert.Contains("identify the unmarked chip", packet, StringComparison.Ordinal);
        Assert.Contains("ReadOnly", packet, StringComparison.Ordinal);
        Assert.Contains("board-top.jpg", packet, StringComparison.Ordinal);
        Assert.Contains("odt ask --import", packet, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseReply_ValidJson_ProducesValidatedAction()
    {
        var reply = """
            {"summary":"Measure the pin first.","warnings":["Unknown rail"],
             "actions":[{"description":"Listen passively on the header","mode":"LogicAnalyzer","risk":"ReadOnly","parameters":{"pin":"4"}}]}
            """;

        var recommendation = ManualAiBridge.ParseReply(reply);

        Assert.Equal("Measure the pin first.", recommendation.Summary);
        Assert.Single(recommendation.Warnings);
        var action = Assert.Single(recommendation.Actions);
        Assert.Equal(AiActionStatus.Proposed, action.Status);
        Assert.Equal("LogicAnalyzer", action.Mode);
        Assert.Equal(RiskLevel.ReadOnly, action.Risk);
    }

    [Fact]
    public void ParseReply_UnknownMode_IsMarkedMalformed()
    {
        var reply = """{"summary":"x","actions":[{"description":"do it","mode":"Teleport","risk":"ReadOnly"}]}""";

        var recommendation = ManualAiBridge.ParseReply(reply);

        var action = Assert.Single(recommendation.Actions);
        Assert.Equal(AiActionStatus.Malformed, action.Status);
        Assert.Contains("schema validation", action.StatusReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseReply_NotJson_ReturnsWarningsInsteadOfThrowing()
    {
        var recommendation = ManualAiBridge.ParseReply("Sure! Here is a plan: first, measure...");

        Assert.Empty(recommendation.Actions);
        Assert.NotEmpty(recommendation.Warnings);
    }
}
