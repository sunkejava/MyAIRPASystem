using Microsoft.Extensions.Configuration;
using MyAIRPASystem.Api.Services;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class JwtSigningKeyRingTests
{
    [Fact]
    public void ActiveKeyIsSelectedAndPreviousKeysRemainAvailableForValidation()
    {
        var values = new Dictionary<string, string?>
        {
            ["Jwt:ActiveKeyId"] = "2026-12",
            ["Jwt:SigningKeys:2026-09"] = "previous-signing-key-material-32-bytes-minimum",
            ["Jwt:SigningKeys:2026-12"] = "current-signing-key-material-32-bytes-minimum"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var ring = new JwtSigningKeyRing(configuration);

        Assert.Equal("2026-12", ring.ActiveKeyId);
        Assert.Equal("2026-12", ring.ActiveKey.KeyId);
        Assert.Equal(2, ring.ValidationKeys.Count);
        Assert.Contains(ring.ValidationKeys, key => key.KeyId == "2026-09");
    }

    [Fact]
    public void MountedSecretFileCanProvideTheSigningKey()
    {
        using var temp = new TemporaryFile("mounted-secret-key-material-with-at-least-32-bytes");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKeyFile"] = temp.Path })
            .Build();

        var ring = new JwtSigningKeyRing(configuration);

        Assert.Equal("primary", ring.ActiveKeyId);
        Assert.True(ring.ActiveKey.KeySize >= 256);
    }

    [Fact]
    public void RejectsWeakSigningKeys()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = "too-short" })
            .Build();

        Assert.Throws<InvalidOperationException>(() => new JwtSigningKeyRing(configuration));
    }

    private sealed class TemporaryFile : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public TemporaryFile(string value) => File.WriteAllText(Path, value);
        public void Dispose() { try { File.Delete(Path); } catch (IOException) { } }
    }
}
