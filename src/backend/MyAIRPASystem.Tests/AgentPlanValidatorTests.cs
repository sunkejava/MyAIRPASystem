using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class AgentPlanValidatorTests
{
    [Fact]
    public void ForcesHumanApprovalForHighRiskOrSubmitActions()
    {
        const string json = """
        {
          "goal":"Submit an approved declaration",
          "processName":null,
          "actions":[{"action":"submit","target":"#submit","value":null,"risk":"low"}],
          "expectedOutcome":"Declaration submitted",
          "requiresHumanApproval":false,
          "humanCheckpoints":[],
          "assumptions":[]
        }
        """;

        var valid = AgentPlanValidator.TryNormalize(json, [], out var normalized, out var requiresApproval, out var error);

        Assert.True(valid, error);
        Assert.True(requiresApproval);
        Assert.Contains("\"requiresHumanApproval\":true", normalized);
    }

    [Theory]
    [InlineData("""{"goal":"x","expectedOutcome":"y","actions":[{"action":"fill","target":"#p","value":"x","risk":"low","password":"plain"}],"requiresHumanApproval":false}""")]
    [InlineData("""{"goal":"x","expectedOutcome":"y","actions":[{"action":"fill","target":"#p","value":"password=plain","risk":"low"}],"requiresHumanApproval":false}""")]
    [InlineData("""{"goal":"x","expectedOutcome":"y","actions":[{"action":"fill","target":"#p","value":"x"}],"requiresHumanApproval":false}""")]
    public void RejectsSecretFieldsAssignmentsAndMissingRisk(string json)
    {
        var valid = AgentPlanValidator.TryNormalize(json, [], out _, out _, out var error);
        Assert.False(valid);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void RejectsWindowsProcessOutsideConfiguredAllowlist()
    {
        const string json = """
        {
          "goal":"Open portal",
          "processName":"notepad.exe",
          "actions":[{"action":"observe","target":"main-window","value":null,"risk":"low"}],
          "expectedOutcome":"Window observed",
          "requiresHumanApproval":false,
          "humanCheckpoints":[],
          "assumptions":[]
        }
        """;

        var valid = AgentPlanValidator.TryNormalize(json, ["msedge.exe"], out _, out _, out var error);

        Assert.False(valid);
        Assert.Contains("allowlist", error);
    }
}
