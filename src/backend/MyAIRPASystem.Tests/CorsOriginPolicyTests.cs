using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class CorsOriginPolicyTests
{
    [Fact]
    public void AcceptsExplicitHttpsOrigins()
    {
        var origins = CorsOriginPolicy.Validate(
            ["https://app.example.com", "https://admin.example.com:8443"], isDevelopment: false);

        Assert.Equal(2, origins.Length);
        Assert.Contains("https://app.example.com", origins);
    }

    [Fact]
    public void AllowsHttpLoopbackOnlyInDevelopment()
    {
        var origins = CorsOriginPolicy.Validate(["http://localhost:5173"], isDevelopment: true);

        Assert.Single(origins);
        Assert.Throws<InvalidOperationException>(() =>
            CorsOriginPolicy.Validate(["http://localhost:5173"], isDevelopment: false));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("http://app.example.com")]
    [InlineData("https://app.example.com/")]
    [InlineData("https://app.example.com/path")]
    [InlineData("https://user:password@app.example.com")]
    [InlineData("https://app.example.com?tenant=1")]
    [InlineData("https://app.example.com#fragment")]
    public void RejectsWildcardInsecureAndNonOriginValues(string origin)
    {
        Assert.Throws<InvalidOperationException>(() =>
            CorsOriginPolicy.Validate([origin], isDevelopment: false));
    }

    [Fact]
    public void RejectsEmptyOriginList()
    {
        Assert.Throws<InvalidOperationException>(() =>
            CorsOriginPolicy.Validate([], isDevelopment: false));
    }

    [Fact]
    public void RemovesDuplicateOriginsWithoutChangingTheAllowlist()
    {
        var origins = CorsOriginPolicy.Validate(
            ["https://app.example.com", "https://APP.example.com"], isDevelopment: false);

        Assert.Single(origins);
    }
}
