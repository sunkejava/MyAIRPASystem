using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.TestHost;
using MyAIRPASystem.Api.Data;
using MyAIRPASystem.Api.Services;
using Microsoft.Extensions.Configuration;
using MyAIRPASystem.Api;
using Xunit;

namespace MyAIRPASystem.Tests;

[CollectionDefinition("ApiIntegration", DisableParallelization = true)]
public sealed class ApiIntegrationCollection { }

[Collection("ApiIntegration")]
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

    [Fact]
    public async Task HighRiskTaskCreationStartsInAwaitingApproval()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerToken = await RegisterAsync(client, "High Risk Tenant", "high-risk-owner@example.test");

        using var createCompany = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(new { name = "High Risk Company" })
        };
        createCompany.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var companyResponse = await client.SendAsync(createCompany);
        companyResponse.EnsureSuccessStatusCode();
        using var companyJson = JsonDocument.Parse(await companyResponse.Content.ReadAsStringAsync());
        var companyId = companyJson.RootElement.GetProperty("id").GetGuid();

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { companyId, instruction = "提交企业申报", requiresApproval = true })
        };
        createTask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var taskResponse = await client.SendAsync(createTask);
        Assert.Equal(HttpStatusCode.Accepted, taskResponse.StatusCode);
        using var taskJson = JsonDocument.Parse(await taskResponse.Content.ReadAsStringAsync());
        Assert.Equal("AwaitingApproval", taskJson.RootElement.GetProperty("status").GetString());

        using var listApprovals = new HttpRequestMessage(HttpMethod.Get, "/api/v1/approvals");
        listApprovals.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var approvalsResponse = await client.SendAsync(listApprovals);
        approvalsResponse.EnsureSuccessStatusCode();
        using var approvalsJson = JsonDocument.Parse(await approvalsResponse.Content.ReadAsStringAsync());
        Assert.Contains(approvalsJson.RootElement.EnumerateArray(), x => x.GetProperty("status").GetString() == "Pending");
    }

    [Fact]
    public async Task CredentialReferenceRejectsRawHttpsAndDoesNotReturnVaultUri()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerToken = await RegisterAsync(client, "Vault Tenant", "vault-owner@example.test");

        using var createCompany = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(new { name = "Vault Company" })
        };
        createCompany.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var companyResponse = await client.SendAsync(createCompany);
        companyResponse.EnsureSuccessStatusCode();
        using var companyJson = JsonDocument.Parse(await companyResponse.Content.ReadAsStringAsync());
        var companyId = companyJson.RootElement.GetProperty("id").GetGuid();

        using var unsafeReference = new HttpRequestMessage(HttpMethod.Post, "/api/v1/credential-references")
        {
            Content = JsonContent.Create(new
            {
                companyId, name = "Unsafe", credentialType = "Password",
                vaultProvider = "external", secretReference = "https://example.test/secret?token=plaintext"
            })
        };
        unsafeReference.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var rejected = await client.SendAsync(unsafeReference);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        using var safeReference = new HttpRequestMessage(HttpMethod.Post, "/api/v1/credential-references")
        {
            Content = JsonContent.Create(new
            {
                companyId, name = "Portal Login", credentialType = "Password",
                vaultProvider = "vault", secretReference = "vault://secret/data/portal-login"
            })
        };
        safeReference.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var created = await client.SendAsync(safeReference);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var responseText = await created.Content.ReadAsStringAsync();
        Assert.DoesNotContain("vault://secret/data/portal-login", responseText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UKeyAuthenticationChallengeCanBeResolvedWithoutSendingPinToApi()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerToken = await RegisterAsync(client, "Challenge Tenant", "challenge-owner@example.test");

        using var createCompany = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(new { name = "Challenge Company" })
        };
        createCompany.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var companyResponse = await client.SendAsync(createCompany);
        companyResponse.EnsureSuccessStatusCode();
        using var companyJson = JsonDocument.Parse(await companyResponse.Content.ReadAsStringAsync());
        var companyId = companyJson.RootElement.GetProperty("id").GetGuid();

        using var createSystem = new HttpRequestMessage(HttpMethod.Post, "/api/v1/systems")
        {
            Content = JsonContent.Create(new { companyId, name = "Portal", adapterKey = "dry-run" })
        };
        createSystem.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var systemResponse = await client.SendAsync(createSystem);
        systemResponse.EnsureSuccessStatusCode();
        using var systemJson = JsonDocument.Parse(await systemResponse.Content.ReadAsStringAsync());
        var systemId = systemJson.RootElement.GetProperty("id").GetGuid();

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { companyId, instruction = "登录后查询记录" })
        };
        createTask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var taskResponse = await client.SendAsync(createTask);
        Assert.Equal(HttpStatusCode.Accepted, taskResponse.StatusCode);
        using var taskJson = JsonDocument.Parse(await taskResponse.Content.ReadAsStringAsync());
        var taskId = taskJson.RootElement.GetProperty("id").GetGuid();

        using var createChallenge = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth-challenges")
        {
            Content = JsonContent.Create(new
            {
                companyId, systemId, taskId, type = "UKey",
                displayMessage = "请插入 UKey 并在系统原生窗口完成 PIN 验证",
                providerKey = "manual", expiresInMinutes = 10
            })
        };
        createChallenge.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var challengeResponse = await client.SendAsync(createChallenge);
        Assert.Equal(HttpStatusCode.Created, challengeResponse.StatusCode);
        using var challengeJson = JsonDocument.Parse(await challengeResponse.Content.ReadAsStringAsync());
        var challengeId = challengeJson.RootElement.GetProperty("id").GetGuid();

        using var resolve = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth-challenges/{challengeId}/resolve")
        {
            Content = JsonContent.Create(new { userConfirmed = true })
        };
        resolve.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var resolved = await client.SendAsync(resolve);
        resolved.EnsureSuccessStatusCode();
        using var resolvedJson = JsonDocument.Parse(await resolved.Content.ReadAsStringAsync());
        Assert.Equal("Resolved", resolvedJson.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task AdapterConfigurationAcceptsOnlyTenantOwnedVaultReferencesAndRejectsSecretFields()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tokenA = await RegisterAsync(client, "Adapter Tenant A", "adapter-a@example.test");
        var tokenB = await RegisterAsync(client, "Adapter Tenant B", "adapter-b@example.test");

        var companyA = await CreateCompanyAsync(client, tokenA, "Adapter Company A");
        var companyB = await CreateCompanyAsync(client, tokenB, "Adapter Company B");
        var systemA = await CreateSystemAsync(client, tokenA, companyA, "Portal A");
        var credentialA = await CreateCredentialAsync(client, tokenA, companyA, "Portal A login", "vault://tenant-a/portal");
        var credentialB = await CreateCredentialAsync(client, tokenB, companyB, "Portal B login", "vault://tenant-b/portal");

        using var validConfiguration = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/systems/{systemA}/configuration")
        {
            Content = JsonContent.Create(new { configurationJson = JsonSerializer.Serialize(new { baseUrl = "https://portal.example.test", credentialReferenceId = credentialA }) })
        };
        validConfiguration.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(validConfiguration)).StatusCode);

        using var crossTenantConfiguration = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/systems/{systemA}/configuration")
        {
            Content = JsonContent.Create(new { configurationJson = JsonSerializer.Serialize(new { credentialReferenceId = credentialB }) })
        };
        crossTenantConfiguration.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(crossTenantConfiguration)).StatusCode);

        using var secretConfiguration = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/systems/{systemA}/configuration")
        {
            Content = JsonContent.Create(new { configurationJson = """{"password":"plaintext"}""" })
        };
        secretConfiguration.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(secretConfiguration)).StatusCode);
    }

    [Fact]
    public async Task TaskCancellationIsTenantScopedAndCancelsAwaitingApprovalTask()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerA = await RegisterAsync(client, "Cancel Tenant A", "cancel-a@example.test");
        var ownerB = await RegisterAsync(client, "Cancel Tenant B", "cancel-b@example.test");
        var companyA = await CreateCompanyAsync(client, ownerA, "Cancel Company A");

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { companyId = companyA, instruction = "高风险申报", requiresApproval = true })
        };
        createTask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var created = await client.SendAsync(createTask);
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        using var taskJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var taskId = taskJson.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("AwaitingApproval", taskJson.RootElement.GetProperty("status").GetString());

        using var crossTenantCancel = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{taskId}/cancel");
        crossTenantCancel.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(crossTenantCancel)).StatusCode);

        using var cancel = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{taskId}/cancel");
        cancel.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var cancelled = await client.SendAsync(cancel);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        using var cancelledJson = JsonDocument.Parse(await cancelled.Content.ReadAsStringAsync());
        Assert.Equal("Cancelled", cancelledJson.RootElement.GetProperty("status").GetString());

        using var ownCheckpoints = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tasks/{taskId}/checkpoints");
        ownCheckpoints.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var ownHistory = await client.SendAsync(ownCheckpoints);
        ownHistory.EnsureSuccessStatusCode();
        using var historyJson = JsonDocument.Parse(await ownHistory.Content.ReadAsStringAsync());
        Assert.Single(historyJson.RootElement.EnumerateArray());
        Assert.Equal("CancelledBeforeExecution", historyJson.RootElement[0].GetProperty("stage").GetString());

        using var foreignCheckpoints = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tasks/{taskId}/checkpoints");
        foreignCheckpoints.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreignCheckpoints)).StatusCode);
    }

    [Fact]
    public async Task RunningAdapterReceivesCancellationAndTaskTransitionsToCancelled()
    {
        using var factory = new ApiFactory(useTwoWorkers: true);
        using var client = factory.CreateClient();
        var ownerToken = await RegisterAsync(client, "Running Cancel Tenant", "running-cancel@example.test");
        var companyId = await CreateCompanyAsync(client, ownerToken, "Running Cancel Company");
        using var createSystem = new HttpRequestMessage(HttpMethod.Post, "/api/v1/systems")
        {
            Content = JsonContent.Create(new { companyId, name = "Blocking Test Adapter", adapterKey = "blocking-test" })
        };
        createSystem.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var systemResponse = await client.SendAsync(createSystem);
        Assert.Equal(HttpStatusCode.Created, systemResponse.StatusCode);
        using var systemJson = JsonDocument.Parse(await systemResponse.Content.ReadAsStringAsync());
        var systemId = systemJson.RootElement.GetProperty("id").GetGuid();

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { companyId, systemId, instruction = "Wait for cooperative cancellation" })
        };
        createTask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var taskResponse = await client.SendAsync(createTask);
        Assert.Equal(HttpStatusCode.Accepted, taskResponse.StatusCode);
        using var taskJson = JsonDocument.Parse(await taskResponse.Content.ReadAsStringAsync());
        var taskId = taskJson.RootElement.GetProperty("id").GetGuid();

        var adapter = factory.Services.GetRequiredService<ApiFactory.BlockingTestAdapter>();
        await adapter.Started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.Equal(1, adapter.ExecutionCount);

        using var cancel = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{taskId}/cancel");
        cancel.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var cancelResponse = await client.SendAsync(cancel);
        Assert.Equal(HttpStatusCode.Accepted, cancelResponse.StatusCode);

        var finalStatus = "";
        for (var attempt = 0; attempt < 40; attempt++)
        {
            using var list = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tasks");
            list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            var listed = await client.SendAsync(list);
            listed.EnsureSuccessStatusCode();
            using var tasks = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
            var task = tasks.RootElement.EnumerateArray()
                .Single(x => x.GetProperty("id").GetGuid() == taskId);
            finalStatus = task.GetProperty("status").GetString() ?? "";
            if (finalStatus == "Cancelled") break;
            await Task.Delay(250);
        }
        Assert.Equal("Cancelled", finalStatus);
        Assert.True(adapter.CancellationObserved);
    }

    [Fact]
    public async Task AuditFiltersAreTenantScopedAndValidateDateRange()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerA = await RegisterAsync(client, "Audit Filter Tenant A", "audit-filter-a@example.test");
        var ownerB = await RegisterAsync(client, "Audit Filter Tenant B", "audit-filter-b@example.test");

        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
        {
            Content = JsonContent.Create(new
            {
                email = "audit-filter-member@example.test",
                password = "a-long-test-password-123",
                displayName = "Audit Filter Member",
                role = "Viewer"
            })
        };
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(create)).StatusCode);

        using var filtered = new HttpRequestMessage(HttpMethod.Get, "/api/v1/audit?action=user.create&resourceType=User&take=20");
        filtered.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var filteredResponse = await client.SendAsync(filtered);
        filteredResponse.EnsureSuccessStatusCode();
        using var filteredJson = JsonDocument.Parse(await filteredResponse.Content.ReadAsStringAsync());
        var eventItem = Assert.Single(filteredJson.RootElement.EnumerateArray());
        Assert.Equal("user.create", eventItem.GetProperty("action").GetString());
        Assert.Equal("User", eventItem.GetProperty("resourceType").GetString());

        using var foreign = new HttpRequestMessage(HttpMethod.Get, "/api/v1/audit?action=user.create&resourceType=User&take=20");
        foreign.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        var foreignResponse = await client.SendAsync(foreign);
        foreignResponse.EnsureSuccessStatusCode();
        using var foreignJson = JsonDocument.Parse(await foreignResponse.Content.ReadAsStringAsync());
        Assert.Empty(foreignJson.RootElement.EnumerateArray());

        using var invalidRange = new HttpRequestMessage(HttpMethod.Get,
            "/api/v1/audit?fromUtc=2026-12-20T00%3A00%3A00Z&toUtc=2026-12-19T00%3A00%3A00Z");
        invalidRange.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(invalidRange)).StatusCode);
    }

    [Fact]
    public async Task OnlyTenantOwnerCanChangeMemberRoleAndDisableAccounts()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerA = await RegisterAsync(client, "User Admin Tenant A", "user-admin-a@example.test");
        var ownerB = await RegisterAsync(client, "User Admin Tenant B", "user-admin-b@example.test");

        async Task<Guid> CreateMember(string email, string role)
        {
            using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
            {
                Content = JsonContent.Create(new { email, password = "a-long-test-password-123", displayName = email, role })
            };
            create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
            var response = await client.SendAsync(create);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("id").GetGuid();
        }

        var operatorId = await CreateMember("managed-operator@example.test", "Operator");
        await CreateMember("managed-admin@example.test", "Admin");
        var operatorLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "managed-operator@example.test",
            password = "a-long-test-password-123"
        });
        operatorLogin.EnsureSuccessStatusCode();
        using var operatorJson = JsonDocument.Parse(await operatorLogin.Content.ReadAsStringAsync());
        var operatorAccessToken = operatorJson.RootElement.GetProperty("accessToken").GetString()!;
        var operatorRefreshToken = operatorJson.RootElement.GetProperty("refreshToken").GetString()!;

        var adminLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "managed-admin@example.test",
            password = "a-long-test-password-123"
        });
        adminLogin.EnsureSuccessStatusCode();
        using var adminJson = JsonDocument.Parse(await adminLogin.Content.ReadAsStringAsync());
        var adminToken = adminJson.RootElement.GetProperty("accessToken").GetString()!;

        using var adminAttempt = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{operatorId}/access")
        {
            Content = JsonContent.Create(new { role = "Viewer", enabled = false })
        };
        adminAttempt.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(adminAttempt)).StatusCode);

        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        using var meJson = JsonDocument.Parse(await (await client.SendAsync(me)).Content.ReadAsStringAsync());
        var ownerId = meJson.RootElement.GetProperty("userId").GetGuid();
        using var selfAttempt = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{ownerId}/access")
        {
            Content = JsonContent.Create(new { role = "Viewer", enabled = false })
        };
        selfAttempt.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(selfAttempt)).StatusCode);

        using var foreignAttempt = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{operatorId}/access")
        {
            Content = JsonContent.Create(new { role = "Viewer", enabled = false })
        };
        foreignAttempt.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreignAttempt)).StatusCode);

        using var ownerUpdate = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{operatorId}/access")
        {
            Content = JsonContent.Create(new { role = "Viewer", enabled = true })
        };
        ownerUpdate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var updated = await client.SendAsync(ownerUpdate);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedJson = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal("Viewer", updatedJson.RootElement.GetProperty("role").GetString());
        Assert.True(updatedJson.RootElement.GetProperty("enabled").GetBoolean());
        var revokedOperatorRefresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = operatorRefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, revokedOperatorRefresh.StatusCode);

        using var staleRoleToken = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        staleRoleToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", operatorAccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(staleRoleToken)).StatusCode);

        using var disableMember = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{operatorId}/access")
        {
            Content = JsonContent.Create(new { role = "Viewer", enabled = false })
        };
        disableMember.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var disabled = await client.SendAsync(disableMember);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        using var disabledJson = JsonDocument.Parse(await disabled.Content.ReadAsStringAsync());
        Assert.False(disabledJson.RootElement.GetProperty("enabled").GetBoolean());

        var disabledLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "managed-operator@example.test",
            password = "a-long-test-password-123"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, disabledLogin.StatusCode);
    }

    [Fact]
    public async Task SessionInventoryDoesNotHideOlderDeviceWhenOneFamilyHasManyRotations()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var registration = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            tenantName = "Session Pagination Tenant",
            email = "session-pagination@example.test",
            password = "a-long-test-password-123",
            displayName = "Session Pagination Owner"
        });
        registration.EnsureSuccessStatusCode();
        using var auth = JsonDocument.Parse(await registration.Content.ReadAsStringAsync());
        var accessToken = auth.RootElement.GetProperty("accessToken").GetString()!;

        Guid originalFamily;
        var noisyFamily = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = db.Users.Single(x => x.Email == "session-pagination@example.test").Id;
            originalFamily = db.RefreshTokens.Where(x => x.UserId == userId)
                .Select(x => x.FamilyId).First();
            var now = DateTime.UtcNow;
            db.RefreshTokens.AddRange(Enumerable.Range(0, 501).Select(index => new RefreshToken
            {
                UserId = userId,
                FamilyId = noisyFamily,
                TokenHash = Convert.ToHexString(Guid.NewGuid().ToByteArray()),
                CreatedAt = now.AddMinutes(index),
                ExpiresAt = now.AddDays(30)
            }));
            await db.SaveChangesAsync();
        }

        using var list = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/sessions");
        list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var response = await client.SendAsync(list);
        response.EnsureSuccessStatusCode();
        using var sessions = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(2, sessions.RootElement.GetArrayLength());
        var returnedFamilies = sessions.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("familyId").GetGuid()).ToArray();
        Assert.Contains(originalFamily, returnedFamilies);
        Assert.Contains(noisyFamily, returnedFamilies);
    }

    [Fact]
    public async Task UserCanListAndRevokeOnlyTheirOwnRefreshTokenSessionFamilies()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var registration = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            tenantName = "Session Tenant",
            email = "session-owner@example.test",
            password = "a-long-test-password-123",
            displayName = "Session Owner"
        });
        registration.EnsureSuccessStatusCode();
        using var initial = JsonDocument.Parse(await registration.Content.ReadAsStringAsync());
        var accessToken = initial.RootElement.GetProperty("accessToken").GetString()!;
        var firstRefresh = initial.RootElement.GetProperty("refreshToken").GetString()!;

        using var initialList = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/sessions");
        initialList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var initialListed = await client.SendAsync(initialList);
        initialListed.EnsureSuccessStatusCode();
        using var initialSessions = JsonDocument.Parse(await initialListed.Content.ReadAsStringAsync());
        var firstFamily = Assert.Single(initialSessions.RootElement.EnumerateArray()).GetProperty("familyId").GetGuid();

        var secondLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "session-owner@example.test",
            password = "a-long-test-password-123"
        });
        secondLogin.EnsureSuccessStatusCode();
        using var second = JsonDocument.Parse(await secondLogin.Content.ReadAsStringAsync());
        var secondRefresh = second.RootElement.GetProperty("refreshToken").GetString()!;
        var secondAccessToken = second.RootElement.GetProperty("accessToken").GetString()!;

        using var list = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/sessions");
        list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var listed = await client.SendAsync(list);
        listed.EnsureSuccessStatusCode();
        using var sessions = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
        Assert.Equal(2, sessions.RootElement.GetArrayLength());

        using var revoke = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/sessions/{firstFamily}/revoke");
        revoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(revoke)).StatusCode);

        var revokedRefresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, revokedRefresh.StatusCode);
        var otherSessionStillWorks = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = secondRefresh });
        Assert.Equal(HttpStatusCode.OK, otherSessionStillWorks.StatusCode);

        using var revokedAccess = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        revokedAccess.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(revokedAccess)).StatusCode);
        using var independentAccess = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        independentAccess.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secondAccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(independentAccess)).StatusCode);

        using var foreignRegistration = JsonDocument.Parse(await (await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            tenantName = "Other Session Tenant",
            email = "other-session-owner@example.test",
            password = "a-long-test-password-123",
            displayName = "Other Owner"
        })).Content.ReadAsStringAsync());
        var foreignToken = foreignRegistration.RootElement.GetProperty("accessToken").GetString()!;
        using var foreignRevoke = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/sessions/{firstFamily}/revoke");
        foreignRevoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", foreignToken);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreignRevoke)).StatusCode);
    }

    [Fact]
    public async Task RefreshTokenRotatesOnceAndReplayRevokesTheTokenFamily()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var registration = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            tenantName = "Refresh Tenant",
            email = "refresh-owner@example.test",
            password = "a-long-test-password-123",
            displayName = "Refresh Owner"
        });
        registration.EnsureSuccessStatusCode();
        using var initialJson = JsonDocument.Parse(await registration.Content.ReadAsStringAsync());
        var accessToken = initialJson.RootElement.GetProperty("accessToken").GetString()!;
        var firstRefresh = initialJson.RootElement.GetProperty("refreshToken").GetString()!;

        var secondLogin = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "refresh-owner@example.test",
            password = "a-long-test-password-123"
        });
        secondLogin.EnsureSuccessStatusCode();
        using var secondLoginJson = JsonDocument.Parse(await secondLogin.Content.ReadAsStringAsync());
        var independentSessionRefresh = secondLoginJson.RootElement.GetProperty("refreshToken").GetString()!;

        var rotate = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
        using var rotatedJson = JsonDocument.Parse(await rotate.Content.ReadAsStringAsync());
        var secondRefresh = rotatedJson.RootElement.GetProperty("refreshToken").GetString()!;
        Assert.NotEqual(firstRefresh, secondRefresh);

        var replay = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var familyRevoked = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = secondRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, familyRevoked.StatusCode);

        var independentSessionStillValid = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = independentSessionRefresh });
        Assert.Equal(HttpStatusCode.OK, independentSessionStillValid.StatusCode);
        using var independentJson = JsonDocument.Parse(await independentSessionStillValid.Content.ReadAsStringAsync());
        var independentRotatedRefresh = independentJson.RootElement.GetProperty("refreshToken").GetString()!;

        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout")
        {
            Content = JsonContent.Create(new { refreshToken = independentRotatedRefresh })
        };
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logout)).StatusCode);
        var afterLogout = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = independentRotatedRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);

        using var revokedAccess = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        revokedAccess.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(revokedAccess)).StatusCode);
    }

    [Fact]
    public async Task BrowserRefreshTokenReplayRevokesTheSessionFamily()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var bootstrap = await client.GetAsync("/api/v1/browser-auth/antiforgery");
        bootstrap.EnsureSuccessStatusCode();
        using var bootstrapJson = JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync());
        var csrfToken = bootstrapJson.RootElement.GetProperty("requestToken").GetString()!;

        using var register = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/register")
        {
            Content = JsonContent.Create(new
            {
                tenantName = "Browser Replay Tenant",
                email = "browser-replay@example.test",
                password = "a-long-test-password-123",
                displayName = "Browser Replay Owner"
            })
        };
        register.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        register.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        var registered = await client.SendAsync(register);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var originalCookie = Assert.Single(registered.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("__Host-myairpa_refresh=", StringComparison.Ordinal)));
        var originalPair = originalCookie.Split(';', 2)[0];

        using var rotate = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/refresh");
        rotate.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        rotate.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        var rotated = await client.SendAsync(rotate);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var rotatedCookie = Assert.Single(rotated.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("__Host-myairpa_refresh=", StringComparison.Ordinal)));
        var rotatedPair = rotatedCookie.Split(';', 2)[0];
        Assert.NotEqual(originalPair, rotatedPair);

        using var replay = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/refresh");
        replay.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        replay.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        replay.Headers.TryAddWithoutValidation("Cookie", originalPair);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(replay)).StatusCode);

        using var afterReplay = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/refresh");
        afterReplay.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        afterReplay.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        afterReplay.Headers.TryAddWithoutValidation("Cookie", rotatedPair);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(afterReplay)).StatusCode);
    }

    private static async Task<Guid> CreateCompanyAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies") { Content = JsonContent.Create(new { name }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateSystemAsync(HttpClient client, string token, Guid companyId, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/systems")
        {
            Content = JsonContent.Create(new { companyId, name, adapterKey = "playwright" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateCredentialAsync(HttpClient client, string token, Guid companyId, string name, string secretReference)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/credential-references")
        {
            Content = JsonContent.Create(new { companyId, name, credentialType = "Password", vaultProvider = "vault", secretReference })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task RequesterCannotApproveTheirOwnTask()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerToken = await RegisterAsync(client, "Approval Tenant", "approval-owner@example.test");

        using var createCompany = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies")
        {
            Content = JsonContent.Create(new { name = "Approval Company" })
        };
        createCompany.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var companyResponse = await client.SendAsync(createCompany);
        companyResponse.EnsureSuccessStatusCode();
        using var companyJson = JsonDocument.Parse(await companyResponse.Content.ReadAsStringAsync());
        var companyId = companyJson.RootElement.GetProperty("id").GetGuid();

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { companyId, instruction = "准备一项需要审批的操作" })
        };
        createTask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var taskResponse = await client.SendAsync(createTask);
        Assert.Equal(HttpStatusCode.Accepted, taskResponse.StatusCode);
        using var taskJson = JsonDocument.Parse(await taskResponse.Content.ReadAsStringAsync());
        var taskId = taskJson.RootElement.GetProperty("id").GetGuid();

        using var requestApproval = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tasks/{taskId}/approvals")
        {
            Content = JsonContent.Create(new { reason = "需要另一名管理员审批" })
        };
        requestApproval.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var approvalResponse = await client.SendAsync(requestApproval);
        Assert.Equal(HttpStatusCode.Created, approvalResponse.StatusCode);
        using var approvalJson = JsonDocument.Parse(await approvalResponse.Content.ReadAsStringAsync());
        var approvalId = approvalJson.RootElement.GetProperty("id").GetGuid();

        using var decide = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/approvals/{approvalId}/decision")
        {
            Content = JsonContent.Create(new { decision = "Approved" })
        };
        decide.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var rejected = await client.SendAsync(decide);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
    }

    [Fact]
    public async Task ArtifactListingAndDownloadAreTenantAndTaskScoped()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerA = await RegisterAsync(client, "Artifact Tenant A", "artifact-a@example.test");
        var ownerB = await RegisterAsync(client, "Artifact Tenant B", "artifact-b@example.test");
        var companyA = await CreateCompanyAsync(client, ownerA, "Artifact Company A");

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tasks")
        {
            Content = JsonContent.Create(new { companyId = companyA, instruction = "capture evidence" })
        };
        createTask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var created = await client.SendAsync(createTask);
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        using var taskJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var taskId = taskJson.RootElement.GetProperty("id").GetGuid();
        var tenantId = taskJson.RootElement.GetProperty("tenantId").GetGuid();

        var key = $"{tenantId:N}/{taskId:N}/proof.png";
        var bytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3 };
        var directory = Path.Combine(factory.ArtifactRoot, tenantId.ToString("N"), taskId.ToString("N"));
        Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(Path.Combine(directory, "proof.png"), bytes);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AutomationArtifacts.Add(new AutomationArtifact
            {
                TenantId = tenantId,
                TaskId = taskId,
                FileName = "proof.png",
                ContentType = "image/png",
                StorageKey = key,
                SizeBytes = bytes.Length,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))
            });
            await db.SaveChangesAsync();
        }

        using var ownList = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tasks/{taskId}/artifacts");
        ownList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var list = await client.SendAsync(ownList);
        list.EnsureSuccessStatusCode();
        using var listJson = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Single(listJson.RootElement.EnumerateArray());

        using var foreignList = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tasks/{taskId}/artifacts");
        foreignList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreignList)).StatusCode);

        using var ownDownload = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tasks/{taskId}/artifacts/{listJson.RootElement[0].GetProperty("id").GetGuid()}");
        ownDownload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var download = await client.SendAsync(ownDownload);
        download.EnsureSuccessStatusCode();
        Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());

        using var foreignDownload = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tasks/{taskId}/artifacts/{listJson.RootElement[0].GetProperty("id").GetGuid()}");
        foreignDownload.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreignDownload)).StatusCode);
    }

    [Fact]
    public async Task AgentPlanIsPersistedTenantScopedAndConvertedOnlyToApprovalPendingTask()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ownerA = await RegisterAsync(client, "Agent Tenant A", "agent-a@example.test");
        var ownerB = await RegisterAsync(client, "Agent Tenant B", "agent-b@example.test");
        var companyA = await CreateCompanyAsync(client, ownerA, "Agent Company A");

        using var createPlan = new HttpRequestMessage(HttpMethod.Post, "/api/v1/agent/plan")
        {
            Content = JsonContent.Create(new { companyId = companyA, systemId = (Guid?)null, instruction = "Prepare and submit a test declaration." })
        };
        createPlan.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var createdPlan = await client.SendAsync(createPlan);
        Assert.Equal(HttpStatusCode.Created, createdPlan.StatusCode);
        using var planJson = JsonDocument.Parse(await createdPlan.Content.ReadAsStringAsync());
        var planId = planJson.RootElement.GetProperty("id").GetGuid();
        Assert.True(planJson.RootElement.GetProperty("requiresHumanApproval").GetBoolean());
        Assert.False(planJson.RootElement.GetProperty("executionStarted").GetBoolean());

        using var foreignPlan = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/agent/plans/{planId}");
        foreignPlan.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerB);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreignPlan)).StatusCode);

        using var convert = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/agent/plans/{planId}/tasks");
        convert.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        var createdTask = await client.SendAsync(convert);
        Assert.Equal(HttpStatusCode.Created, createdTask.StatusCode);
        using var taskJson = JsonDocument.Parse(await createdTask.Content.ReadAsStringAsync());
        Assert.Equal("AwaitingApproval", taskJson.RootElement.GetProperty("status").GetString());
        Assert.True(taskJson.RootElement.GetProperty("requiresApproval").GetBoolean());

        using var duplicateConvert = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/agent/plans/{planId}/tasks");
        duplicateConvert.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerA);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(duplicateConvert)).StatusCode);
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

    [Fact]
    public async Task BrowserAuthUsesHttpOnlyRefreshCookieAndAntiforgery()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var bootstrap = new HttpRequestMessage(HttpMethod.Get, "/api/v1/browser-auth/antiforgery");
        var bootstrapResponse = await client.SendAsync(bootstrap);
        Assert.Equal(HttpStatusCode.OK, bootstrapResponse.StatusCode);
        using var bootstrapJson = JsonDocument.Parse(await bootstrapResponse.Content.ReadAsStringAsync());
        var csrfToken = bootstrapJson.RootElement.GetProperty("requestToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(csrfToken));

        using var insecureClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost")
        });
        Assert.Equal(HttpStatusCode.Forbidden,
            (await insecureClient.GetAsync("/api/v1/browser-auth/antiforgery")).StatusCode);

        using var hostileOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/register")
        {
            Content = JsonContent.Create(new
            {
                tenantName = "Hostile Origin Tenant",
                email = "hostile-origin@example.test",
                password = "a-long-test-password-123",
                displayName = "Hostile Origin"
            })
        };
        hostileOrigin.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        hostileOrigin.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(hostileOrigin)).StatusCode);

        using var missingCsrf = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/register")
        {
            Content = JsonContent.Create(new
            {
                tenantName = "Browser Auth Tenant",
                email = "browser-auth@example.test",
                password = "a-long-test-password-123",
                displayName = "Browser Auth Owner"
            })
        };
        missingCsrf.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(missingCsrf)).StatusCode);

        using var register = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/register")
        {
            Content = JsonContent.Create(new
            {
                tenantName = "Browser Auth Tenant",
                email = "browser-auth@example.test",
                password = "a-long-test-password-123",
                displayName = "Browser Auth Owner"
            })
        };
        register.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        register.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        var registered = await client.SendAsync(register);
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var responseBody = await registered.Content.ReadAsStringAsync();
        using var authJson = JsonDocument.Parse(responseBody);
        Assert.True(authJson.RootElement.TryGetProperty("accessToken", out _));
        Assert.False(authJson.RootElement.TryGetProperty("refreshToken", out _));
        var refreshCookie = Assert.Single(registered.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("__Host-myairpa_refresh=", StringComparison.Ordinal)));
        Assert.Contains("httponly", refreshCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", refreshCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", refreshCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", refreshCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", refreshCookie, StringComparison.OrdinalIgnoreCase);

        using var refresh = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/refresh");
        refresh.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        refresh.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        var refreshed = await client.SendAsync(refresh);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        using var refreshedJson = JsonDocument.Parse(await refreshed.Content.ReadAsStringAsync());
        Assert.False(refreshedJson.RootElement.TryGetProperty("refreshToken", out _));

        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/browser-auth/logout");
        logout.Headers.TryAddWithoutValidation("Origin", "https://localhost");
        logout.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);
        var loggedOut = await client.SendAsync(logout);
        Assert.Equal(HttpStatusCode.NoContent, loggedOut.StatusCode);
        Assert.Contains(loggedOut.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("__Host-myairpa_refresh=;", StringComparison.Ordinal));
    }

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"myairpa-test-{Guid.NewGuid():N}.db");
        private readonly bool _useTwoWorkers;
        public string ArtifactRoot { get; } = Path.Combine(Path.GetTempPath(), $"myairpa-artifacts-{Guid.NewGuid():N}");

        public ApiFactory(bool useTwoWorkers = false)
        {
            _useTwoWorkers = useTwoWorkers;
            Environment.SetEnvironmentVariable("ConnectionStrings__Default", $"Data Source={_databasePath}");
            Environment.SetEnvironmentVariable("Browser__ArtifactsPath", ArtifactRoot);
            Environment.SetEnvironmentVariable("Jwt__SigningKey", "integration-test-signing-key-with-at-least-32-bytes");
            Environment.SetEnvironmentVariable("Jwt__Issuer", "MyAIRPASystem");
            Environment.SetEnvironmentVariable("Jwt__Audience", "MyAIRPASystem.Client");
            // Environment variables outrank in-memory test configuration; pin the effective origin explicitly.
            Environment.SetEnvironmentVariable("Cors__Origins__0", "https://localhost:5173");
            Environment.SetEnvironmentVariable("BrowserAuth__Origins__0", "https://localhost");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            // Testing is intentionally not Development: keep production-like HTTPS-only
            // CORS validation active while supplying an explicit secure test origin.
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Cors:Origins:0"] = "https://localhost:5173"
                }));
            builder.ConfigureTestServices(services =>
            {
                if (_useTwoWorkers)
                {
                    foreach (var descriptor in services
                        .Where(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType == typeof(AutomationWorker))
                        .ToArray())
                        services.Remove(descriptor);
                    services.AddSingleton<IHostedService>(sp => ActivatorUtilities.CreateInstance<AutomationWorker>(sp));
                    services.AddSingleton<IHostedService>(sp => ActivatorUtilities.CreateInstance<AutomationWorker>(sp));
                }
                services.RemoveAll<IAgentModelProvider>();
                services.AddSingleton<IAgentModelProvider>(new TestAgentProvider());
                services.RemoveAll<IAutomationAdapterRegistry>();
                services.AddSingleton<BlockingTestAdapter>();
                services.AddSingleton<IAutomationSystemAdapter>(sp => sp.GetRequiredService<BlockingTestAdapter>());
                services.AddSingleton<IAutomationAdapterRegistry, AutomationAdapterRegistry>();
            });
        }

        public sealed class BlockingTestAdapter : IAutomationSystemAdapter
        {
            private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private int _executionCount;
            public TaskCompletionSource Started => _started;
            public bool CancellationObserved { get; private set; }
            public int ExecutionCount => Volatile.Read(ref _executionCount);
            public string Key => "blocking-test";
            public IReadOnlyCollection<AdapterCapability> Capabilities => [new("wait", "Wait until the worker requests cancellation")];

            public async Task<AutomationExecutionResult> ExecuteAsync(AutomationExecutionContext context, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref _executionCount);
                _started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return new AutomationExecutionResult("Succeeded");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    CancellationObserved = true;
                    throw;
                }
            }
        }

        private sealed class TestAgentProvider : IAgentModelProvider
        {
            private const string Plan = """
            {
              "goal":"Submit a declaration",
              "processName":null,
              "actions":[{"action":"submit","target":"#submit","value":null,"risk":"high"}],
              "expectedOutcome":"Declaration submitted",
              "requiresHumanApproval":false,
              "humanCheckpoints":["Operator reviews all values before submission"],
              "assumptions":[]
            }
            """;
            public string Key => "integration-test";
            public bool IsConfigured => true;
            public Task<AgentResponse> CompleteAsync(AgentRequest request, CancellationToken cancellationToken) =>
                Task.FromResult(new AgentResponse(Key, "test-model", Plan));
        }
    }
}
