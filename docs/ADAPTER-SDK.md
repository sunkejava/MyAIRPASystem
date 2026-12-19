# Automation Adapter SDK

A system adapter is a versioned integration for one target business system (A/B/C). It declares supported capabilities rather than exposing arbitrary browser commands.

## Contracts

- IAutomationSystemAdapter: metadata, capability discovery and execution.
- IAutomationCapability: stable key, input/output schema, risk level, idempotency and timeout policy.
- IAutomationExecutor: execute one approved capability and return structured output plus evidence references.
- IAuthenticationHandler: initiate and complete a typed authentication challenge.
- IHumanHandoffService: pause a task and resume after an authorized user completes a challenge.

Every invocation receives TenantId, CompanyId, TaskId and TraceId from trusted server context. Adapters must never trust tenant identity supplied only by an untrusted task payload or access credentials belonging to another tenant.

## Per-company system configuration

Each AutomationSystem has a tenant-scoped ConfigurationJson object. Update it with:

    PUT /api/v1/systems/{systemId}/configuration
    Authorization: Bearer <access-token>
    Content-Type: application/json

    {
      "configurationJson": "{\"baseUrl\":\"https://portal.example.com\",\"timeoutSeconds\":30,\"credentialReferenceId\":\"<credential-reference-guid>\"}"
    }

The endpoint is Owner/Admin only. Configuration is limited to 16 KiB, must be a JSON object, and common secret-bearing property names (password, secret, token, API key, authorization, cookie, session, PIN, OTP, CAPTCHA, private key and certificate) are rejected recursively. Store secret material in a Vault and reference it by credentialReferenceId/credentialReferenceIds. Every referenced credential must be enabled and belong to the same tenant and company; a system-specific reference must belong to that exact system.

The worker passes the validated ConfigurationJson to the adapter through AutomationExecutionContext. Adapters must treat it as untrusted configuration, validate it against their own schema, and resolve credential references through a future Vault provider contract. The current platform stores credential reference metadata only; it does not resolve or return secret values. The key-name filter is defense in depth, not a substitute for a schema allowlist or Vault.

## Versioning and isolation

The current in-process registry is a development SDK surface, not a signed third-party plugin loader. Do not load arbitrary assemblies or scripts from tenant-provided paths. Production external adapters require signed manifests, explicit operator installation, version compatibility checks, process isolation and per-adapter network/host policy.
