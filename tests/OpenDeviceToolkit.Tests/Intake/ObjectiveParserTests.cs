using OpenDeviceToolkit.Core.Intake;
using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Tests.Intake;

public class ObjectiveParserTests
{
    [Fact]
    public void Parse_EmptyText_AsksForEverything()
    {
        var result = ObjectiveParser.Parse("   ");

        Assert.Equal(ObjectiveKind.Unknown, result.Kind);
        Assert.True(result.NeedsClarification);
        Assert.NotEmpty(result.MissingInformation);
        Assert.Equal(0, result.Confidence);
    }

    [Fact]
    public void Parse_RepurposeWithConstraint_IsRecognisedAndSafetyClassed()
    {
        var result = ObjectiveParser.Parse(
            "repurpose an old wheelchair controller to drive a mower without removing the brake");

        Assert.Equal(ObjectiveKind.Repurpose, result.Kind);
        Assert.Equal("wheelchair controller", result.TargetHint);
        Assert.Equal(RiskLevel.PersistentWrite, result.SafetyClass);
        Assert.True(result.MayModifyDevice);
        Assert.Contains(result.Constraints, c => c.Contains("without removing the brake", StringComparison.OrdinalIgnoreCase));
        Assert.False(result.NeedsClarification);
    }

    [Fact]
    public void Parse_BackupGoal_IsReadOnly()
    {
        var result = ObjectiveParser.Parse("back up the firmware on this esp32 board");

        Assert.Equal(ObjectiveKind.Backup, result.Kind);
        Assert.Equal("esp32", result.TargetHint);
        Assert.Equal(RiskLevel.ReadOnly, result.SafetyClass);
        Assert.False(result.MayModifyDevice);
    }

    [Fact]
    public void Parse_EdlMode_IsAProgrammingGoal()
    {
        var result = ObjectiveParser.Parse("put my qualcomm device into EDL mode");

        Assert.Equal(ObjectiveKind.Program, result.Kind);
        Assert.Equal("qualcomm", result.TargetHint);
    }

    [Fact]
    public void Parse_UnlockWithoutConstraints_AsksForSafetyLimits()
    {
        var result = ObjectiveParser.Parse("unlock my samsung phone");

        Assert.Equal(ObjectiveKind.Unlock, result.Kind);
        Assert.Equal("samsung", result.TargetHint);
        Assert.Contains(result.MissingInformation, m => m.Contains("untouched or safe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_UnknownGoal_KeepsTargetButAsksWhatToDo()
    {
        var result = ObjectiveParser.Parse("there is a chip here");

        Assert.Equal(ObjectiveKind.Unknown, result.Kind);
        Assert.True(result.NeedsClarification);
        Assert.Contains(result.MissingInformation, m => m.Contains("What outcome", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_VoltageLimit_IsCapturedAsConstraint()
    {
        var result = ObjectiveParser.Parse("read the eeprom but stay under 3.3 V");

        Assert.Contains(result.Constraints, c => c.Contains("3.3", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_VoiceSource_IsRecorded()
    {
        var result = ObjectiveParser.Parse("identify this circuit board", IntakeSource.Voice);

        Assert.Equal(IntakeSource.Voice, result.Source);
        Assert.Equal(ObjectiveKind.Identify, result.Kind);
    }
}
