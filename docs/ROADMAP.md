# Roadmap

本路线图以可验证交付为准；“代码已提交”不等于“阶段验收通过”。

## P0 — Repository bootstrap
- [x] .NET 10 API and Vue 3 dashboard skeleton
- [x] Tenant and task persistence model
- [x] Initial API endpoints and architecture notes

## P1 — Secure multi-tenancy (in progress)
- [x] JWT bearer authentication, tenant self-service onboarding and password hashing
- [x] Tenant identity derived from validated JWT claims
- [x] Tenant-scoped Company/System/Task query and command endpoints
- [x] Owner/Admin/Operator/Viewer role gates and tenant user provisioning
- [x] Initial login/register UI and authenticated API client
- [x] Audit event entity, sensitive mutation audit records and SQLite append-only enforcement
- [x] Manual authentication challenge lifecycle (expiry, resolve, cancel) with audit records
- [x] Explicit task approval request/decision lifecycle (approval is opt-in per task; policy-driven automatic gating remains open)
- [x] Vault credential references store metadata/URI references only, never secret values
- [x] Tenant/company/system-scoped runtime credential resolver with disposable secret buffers and environment/mounted-file providers
- [x] HashiCorp Vault KV v2 provider with HTTPS enforcement, token env/file source, namespace support and bounded response parsing
- [x] Audit records for tenant/user, company, system, task, approval, authentication challenge and credential-reference mutations
- [x] SQLite append-only triggers prevent audit event UPDATE/DELETE
- [ ] Extend equivalent append-only enforcement to production database providers
- [x] Idempotent, transactional SQLite DDL upgrade and legacy schema regression test
- [ ] Formal EF Core migration history and PostgreSQL/MySQL provider migrations
- [x] Integration tests for tenant isolation, cross-tenant system creation, role enforcement, registration and login
- [x] Login/register IP rate limiting
- [x] Strict CORS origin configuration validation: exact HTTPS origins in non-Development environments; HTTP loopback only in Development; reject wildcard, paths, credentials, query/fragment and trailing-slash entries. Unit tests and Linux/Windows integration-host validation pass in CI Run #549 (GitHub Actions ID `52222348826`, commit `345d199a`); all five jobs passed. This hardens the existing non-credentialed CORS policy and does not complete the browser cookie/CSRF profile.
- [x] Hashed opaque refresh tokens, single-use rotation, per-session-family replay revocation, logout and immediate Access JWT revocation by jti + session-family `sid`; access tokens are also rejected when the tenant user is disabled or their role changes, and role/disable changes revoke all active refresh-token families (role-change session revocation integration test and full CI Run #481 passed)
- [x] Authenticated session inventory and per-session-family revocation (API + cross-user/session-isolation integration tests; access JWTs carry a session-family claim and are rejected immediately after family revocation, verified by CI Run #474; legacy pre-deployment JWTs without the claim remain valid only until expiry; inventory now selects the newest 100 distinct families before loading each family's full token history, preventing a heavily rotated family from hiding another device; 501-rotation regression and both Linux/Windows builds verified in CI Run #534)
- [x] Multi-tenant self-service onboarding with per-IP registration throttling
- [x] Mounted-secret JWT signing key source, minimum-strength validation and overlapping key-id rotation/verification
- [ ] Managed cloud secret-provider integration, secure HttpOnly refresh-token cookie/CSRF production deployment acceptance and formal rotation runbook
  - Backend cookie/CSRF endpoints and Vue memory-only Access JWT + HttpOnly refresh-cookie client migration are implemented; same-origin HTTPS is required. Trusted-proxy forwarding, production deployment validation and remaining replay/expired-access regression coverage remain open.
  - Backend-only browser-auth preview added: antiforgery bootstrap, exact HTTPS Origin/Host enforcement, `__Host-myairpa_refresh` cookie, refresh-free response DTO, rotation/logout and initial TestServer coverage. This is not accepted as complete: Vue still uses sessionStorage/legacy endpoints; trusted-proxy HTTPS, hostile-Origin/replay/expired-access tests and full CI verification remain.

## P2 — Automation runtime (planned)
- [x] SQLite-backed queue polling and atomic queued-task claiming via BackgroundService
- [x] Per-claim LeaseId fencing, five-minute lease and 30-second heartbeat to prevent stale workers from renewing or completing another worker's task
- [x] Task lifecycle state fields, WaitingForConfiguration and lease metadata
- [x] Metadata-only durable execution checkpoints with sequence, stage, status, payload SHA-256 digest and tenant-scoped history API
- [x] Exponential retry, manual retry, queued-task cancellation, running-task cooperative cancellation polling and expired worker-lease recovery
- [x] Running-adapter cancellation integration test (CI Run #453 passed on Linux and Windows; adapter observed cancellation and task reached Cancelled)
- [x] Multi-worker atomic-claim contention integration test (two concurrent BackgroundService workers contend for one task; adapter executes once and cancellation completes; CI Run #484 passed all five jobs)
- [x] Adapter SDK contract, capability registry and adapter discovery API
- [x] Explicit opt-in dry-run adapter (no external side effects)
- [ ] Signed adapter manifest, versioning and isolation
- [x] Browser session Observe/Act/Verify executor contract
- [x] Playwright browser executor, tenant/task-isolated sessions, host allowlist and approval-aware submit gating
- [x] Conditional Windows UIA3/FlaUI executor with process allowlist and approval-aware desktop adapter
- [ ] Screenshot evidence, accessibility-tree snapshots and Windows interactive-worker deployment hardening
- [x] Plan-only AI endpoint and approval-aware Playwright action loop
- [ ] Full Observe / Plan / Act / Verify orchestration with durable checkpoints
- [x] Playwright screenshot evidence and TraceId correlation
- [x] Playwright per-action metadata-only checkpoints for plan validation, action start/completion, observation and verification; database sink hashes payloads and enforces tenant scope (CI Run #499 passed all five jobs with 56/56 backend tests; automatic resume/replay remains open)
- [x] Tenant/task-scoped artifact catalog and download API with path allowlist, SHA-256 integrity metadata and 25 MiB per-file limit
- [x] Verify registered artifact size and SHA-256 on the same opened stream before download; reject tampered/missing artifacts and audit integrity failures (58 backend tests; all five CI jobs passed on commit 880f0f59, Run 50580388142)
- [ ] Artifact listing pagination, bulk download management and external object storage
- [x] Daily artifact retention worker with bounded 7–3650 day policy and safe file/metadata cleanup
- [ ] Download management, full action replay and artifact retention

## P3 — Authentication orchestration (planned)
- [x] Persisted auth challenge lifecycle with expiry, manual resolve and cancellation
- [x] SMS/email/manual handoff provider contracts and persisted manual challenge lifecycle
- [x] QR, image/slider, TOTP and manual challenge types supported by generic provider contract
- [x] Windows CurrentUser certificate-store enumeration and approval-gated RSA challenge signing
- [ ] Vendor CSP/KSP compatibility matrix, SM2/SM3 and certificate-chain validation
- [x] Tenant-scoped credential reference metadata API and runtime secret resolver (environment, mounted-file and HashiCorp Vault KV v2 providers; other cloud providers remain open)

## P4 — Voice and agent (planned)
- [x] Speech-to-text provider contract and OpenAI-compatible audio transcription adapter (final result; provider-specific streaming partials remain open)
- [x] Text-to-speech provider contract and OpenAI-compatible audio synthesis adapter
- [x] Tenant-scoped LLM structured plan generation endpoint
- [x] Tenant-scoped AgentPlan persistence, JSON/risk validation, 24-hour expiry and approval-gated task creation
- [ ] Intent extraction and plan-to-task frontend UX hardening
- [x] Task-level approval gates and tenant-scoped SignalR progress push
- [x] Agent model provider contract
- [x] OpenAI-compatible HTTP provider and tenant-scoped plan-only API (no tool execution)
- [x] Ordered primary/fallback model routing with per-provider failure cooldown and tenant-authorized provider health-state API
- [ ] Active endpoint health probes, local model warm-up and model-specific failover policy

## P5 — Enterprise integrations (planned)
- [ ] Tenant-configurable enterprise system adapters (A/B/C)
- [x] Tenant-scoped adapter configuration API, secret-field rejection and Vault credential-reference ownership checks; configuration is passed to adapter execution context
- [x] Environment/mounted-file/HashiCorp Vault KV v2 credential resolution; Azure/AWS/GCP/1Password providers remain open
- [ ] Safe login, query, form submission and report download workflows

## P6 — Frontend and operations (in progress)
- [x] JWT login/register screen and tenant-scoped task workspace
- [x] Authenticated session inventory and per-session-family revocation UI (list, status and revoke; self-revocation clears local authentication; explains immediate `sid` access-token revocation and legacy-token expiry caveat; CI Run #511 passed)
- [x] Company listing/creation and task dispatch UI
- [x] System/adapter management UI
- [x] Approval and authentication challenge center; task retry/cancel/approval controls
- [x] Task detail with execution checkpoints, result and artifact downloads; authentication challenge confirmation/cancellation UI (CI Run #461 passed; live challenge push and deterministic action replay remain open)
- [x] Audit and tenant user management UI (list/create users, Owner-only role and enable/disable controls, audit event view with action/resource/UTC time-range filters; CI Runs #468 and #507 passed; user invitation/reset flows remain open)
- [x] Browser microphone capture, transcription-to-task input and TTS playback controls
- [x] Tenant-scoped SignalR task status push and frontend reconnect handling
- [ ] Streaming partial transcription UI

## P7 — Enterprise readiness (planned)
- [ ] PostgreSQL/MySQL providers and formal migration strategy
- [ ] Observability, metrics and distributed tracing
- [ ] Tenant isolation/security regression suite (beyond adapter unit coverage)
- [x] Docker Compose deployment, environment template, health probes and initial operations guide
- [x] SQLite online backup/verification/restore utility, retention and restore runbook (automated restore drills and external artifact-volume backup remain open)
- [x] CI green on commit 611bdd3: 30 backend tests on Linux and Windows, 0 build warnings, NuGet audits on both targets, npm audit, Python backup tests, both Docker images, Nginx and Compose validation
- [ ] Production TLS certificate automation, backup/restore drills and release automation
