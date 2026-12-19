using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MyAIRPASystem.Api;
using Xunit;

namespace MyAIRPASystem.Tests;

public sealed class TenantSecurityIntegrationTests
{
    [Fact]
    public async Task TenantCannotReadOrConfigureAnotherTenantsCompany()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tenantAToken = await RegisterAsync(client, "Tenant A", "owner-a@example.test");
        var tenantBToken = await RegisterAsync(client, "Tenant B", "owner-b@example.test");

        using var createCompany = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(new { name = "A Company" })
        };
        createCompany.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tenantAToken);
        var created = await client.SendAsync(createCompany);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var companyJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var companyId = companyJson.RootElement.GetProperty("id").GetGuid();

        using var listCompanies = new HttpRequestMessage(HttpMethod.Get, "/api/v1/companies");
        listCompanies.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tenantBToken);
        var listed = await client.SendAsync(listCompanies);
        listed.EnsureSuccessStatusCode();
        using var listJson = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
        Assert.Equal(0, listJson.RootElement.GetArrayLength());

        using var createForeignSystem = new HttpRequestMessage(HttpMethod.Post, "/api/v1/systems")
        {
            Content = JsonContent.Create(new { companyId, name = "Foreign System", adapterKey = "dry-run" })
        };
        createForeignSystem.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tenantBToken);
        var forbidden = await client.SendAsync(createForeignSystem);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
    }

    [Fact]
    public async Task ViewerCannotCreateCompany()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerToken = await RegisterAsync(client, "Role Tenant", "role-owner@example.test");

        using var createViewer = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
        {
            Content = JsonContent.Create(new
            {
                email = "viewer@example.test",
                password = "a-long-test-password-123",
                displayName = "Read Only",
                role = "Viewer"
            })
        };
        createViewer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var created = await client.SendAsync(createViewer);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var viewerLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "viewer@example.test",
            password = "a-long-test-password-123"
        });
        viewerLogin.EnsureSuccessStatusCode();
        using var loginJson = JsonDocument.Parse(await viewerLogin.Content.ReadAsStringAsync());
        var viewerToken = loginJson.RootElement.GetProperty("accessToken").GetString();

        using var createCompany = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(new { name = "Should Be Forbidden" })
        };
        createCompany.Headers.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        var forbidden = await client.SendAsync(createCompany);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    private static async Task<string> RegisterAsync(HttpClient client, string tenantName, string email)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            tenantName,
            email,
            password = "a-long-test-password-123",
            displayName = "Tenant Owner"
        });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("accessToken").GetString()!;
    }

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"myairpa-test-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = $"Data Source={_databasePath}",
                    ["Jwt:SigningKey"] = "integration-test-signing-key-with-at-least-32-bytes",
                    ["Jwt:Issuer"] = "MyAIRPASystem",
                    ["Jwt:Audience"] = "MyAIRPASystem.Client"
                }));
        }
    }
}
