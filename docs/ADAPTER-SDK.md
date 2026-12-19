# Automation Adapter SDK

A system adapter is a versioned integration for one target business system (A/B/C). It declares supported capabilities rather than exposing arbitrary browser commands.

Recommended contracts:
- IAutomationSystemAdapter: metadata, health check and capability discovery.
- IAutomationCapability: stable key, input/output schema, risk level, idempotency and timeout policy.
- IAutomationExecutor: execute one approved capability and return structured output plus evidence references.
- IAuthenticationHandler: initiate and complete a typed authentication challenge.
- IHumanHandoffService: pause a task and resume after an authorized user completes a challenge.

Every invocation receives TenantId, CompanyId, TaskId and TraceId from trusted server context. Adapters must never trust tenant identity supplied only by an untrusted task payload or access credentials belonging to another tenant.
