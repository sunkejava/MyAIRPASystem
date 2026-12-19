# Roadmap

## Milestone 0 — Repository bootstrap
- [x] .NET 10 API and Vue 3 dashboard skeleton
- [x] Tenant and task persistence model
- [x] Initial API endpoints and architecture notes

## Milestone 1 — Secure multi-tenancy
- [ ] Identity, JWT, RBAC and TenantContext
- [ ] Tenant-safe Company and System CRUD
- [ ] EF Core migrations and integration tests
- [ ] Secret references and audit trail

## Milestone 2 — Automation runtime
- [ ] Durable queue and background workers
- [ ] Adapter SDK and capability registry
- [ ] Playwright browser executor and Windows UIA worker
- [ ] Observe / Plan / Act / Verify loop
- [ ] Screenshots, downloads, trace and replay

## Milestone 3 — Authentication orchestration
- [ ] Auth challenge state machine
- [ ] SMS/email/manual handoff
- [ ] QR and image/slider challenge adapters
- [ ] UKey, smart card and certificate adapter contracts
- [ ] Secure secret vault integration

## Milestone 4 — Voice and agent
- [ ] Streaming speech-to-text provider
- [ ] Text-to-speech response provider
- [ ] Intent extraction and structured task plan
- [ ] Approval gates and SignalR progress
- [ ] Model/provider routing and local model support

## Milestone 5 — Enterprise readiness
- [ ] PostgreSQL/MySQL providers
- [ ] Observability, metrics and distributed tracing
- [ ] Tenant isolation/security test suite
- [ ] Deployment, backup, upgrade and operations docs
