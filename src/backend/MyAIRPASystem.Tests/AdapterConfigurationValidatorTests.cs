using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class AdapterConfigurationValidatorTests
{
    [Fact]
    public void AcceptsNonSecretSettingsAndCollectsCredentialReferences()
    {
        var credentialId = Guid.NewGuid();
        var json = $$"""{"baseUrl":"https://portal.example.com","timeoutSeconds":30,"credentialReferenceId":"{{credentialId}}"}""";

        var valid = AdapterConfigurationValidator.TryNormalize(json, out var normalized, out var references, out var error);

        Assert.True(valid, error);
        Assert.Contains(credentialId, references);
        Assert.Contains("baseUrl", normalized);
    }

    [Theory]
    [InlineData("""{"password":"plain-text"}""")]
    [InlineData("""{"browser":{"client_secret":"plain-text"}}""")]
    [InlineData("""{"headers":{"Authorization":"Bearer token"}}""")]
    [InlineData("""{"credentialReferenceId":"not-a-guid"}""")]
    [InlineData("""["not-an-object"]""")]
    [InlineData("""{invalid-json}""")]
    public void RejectsSecretFieldsMalformedReferencesAndInvalidJson(string json)
    {
        var valid = AdapterConfigurationValidator.TryNormalize(json, out _, out _, out var error);

        Assert.False(valid);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void RejectsOversizedConfiguration()
    {
        var json = "{\"value\":\"" + new string('x', 16 * 1024) + "\"}";

        var valid = AdapterConfigurationValidator.TryNormalize(json, out _, out _, out var error);

        Assert.False(valid);
        Assert.Contains("不能超过", error);
    }
}
