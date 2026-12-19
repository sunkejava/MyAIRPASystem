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


## Credential resolution at execution time

Adapters receive an optional scoped ICredentialResolver in AutomationExecutionContext. Resolve a credential only by its CredentialReference ID and the trusted TenantId/CompanyId/SystemId already present in the execution context; never accept a raw secret from task instructions or ConfigurationJson. Use the returned SecretValue in a using scope and do not log, serialize, persist or return its Value. SecretValue.ToString() is redacted and Dispose clears its backing character buffer.

Built-in development/deployment providers:

- VaultProvider=environment with SecretReference=env://VARIABLE_NAME reads a process environment secret. Use only where the deployment platform injects secrets securely.
- VaultProvider=mounted-file with SecretReference=file:///relative/path reads a file beneath Secrets:MountedFilesRoot (default /run/secrets), rejects traversal/symlinks outside that root and limits files to 1 MiB.

The resolver re-checks that the credential reference is enabled and belongs to the exact tenant/company and either the requested system or all systems in that company. HashiCorp Vault KV v2 is also built in: configure Secrets:HashicorpVault:Address (HTTPS except loopback development), TokenEnvironmentVariable or TokenFile, and optional Namespace; use VaultProvider=hashicorp-vault with SecretReference=vault://mount/path/to/secret/field. The provider reads only the requested field, limits responses to 1 MiB and never logs the Vault token. Azure Key Vault, AWS Secrets Manager, GCP Secret Manager and 1Password references still require their own provider implementations.
