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
- [x] Audit event entity and login/user-provisioning audit records
- [ ] Complete audit coverage for all sensitive mutations and immutable audit policy
- [ ] Formal EF Core migrations and upgrade tests (current SQLite compatibility DDL is an interim bridge)
- [ ] Integration tests for cross-tenant access, role enforcement, login and registration
- [ ] Production secret management, refresh/revocation and rate limiting
- [x] Multi-tenant self-service onboarding with per-IP registration throttling

## P2 — Automation runtime (planned)
- [x] SQLite-backed queue polling and atomic queued-task claiming via BackgroundService
- [x] Task lifecycle state fields and WaitingForConfiguration state
- [ ] Retry/backoff, cancellation and worker lease recovery
- [x] Adapter SDK contract, capability registry and adapter discovery API
- [x] Explicit opt-in dry-run adapter (no external side effects)
- [ ] Signed adapter manifest, versioning and isolation
- [ ] Playwright browser executor and Windows UIA worker
- [ ] Observe / Plan / Act / Verify orchestration
- [ ] Screenshots, downloads, trace and replay

## P3 — Authentication orchestration (planned)
- [ ] Auth challenge state machine and expiry policy
- [ ] SMS/email/manual handoff provider contracts
- [ ] QR and image/slider challenge provider contracts
- [ ] UKey, smart card and certificate adapter contracts
- [ ] Secret vault integration and credential references

## P4 — Voice and agent (planned)
- [ ] Streaming speech-to-text provider
- [ ] Text-to-speech response provider
- [ ] Intent extraction and structured task plan
- [ ] Approval gates and SignalR progress
- [ ] Model/provider routing and local model support

## P5 — Enterprise integrations (planned)
- [ ] Tenant-configurable enterprise system adapters (A/B/C)
- [ ] Provider credentials and per-company adapter configuration
- [ ] Safe login, query, form submission and report download workflows

## P6 — Frontend and operations (in progress)
- [x] JWT login/register screen and tenant-scoped task workspace
- [x] Company listing/creation and task dispatch UI
- [ ] System/adapter management UI
- [ ] Task detail, approval and human handoff screens
- [ ] Audit, user/role and authentication challenge management UI
- [ ] Voice interaction and realtime progress UI

## P7 — Enterprise readiness (planned)
- [ ] PostgreSQL/MySQL providers and formal migration strategy
- [ ] Observability, metrics and distributed tracing
- [ ] Tenant isolation/security regression suite
- [ ] Deployment, backup, restore, upgrade and operations docs
- [ ] CI build/test gates and release process
