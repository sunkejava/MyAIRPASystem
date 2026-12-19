# Execution Log — MyAIRPASystem

Last updated: 2026-12-19 (Asia/Shanghai)
Repository: https://github.com/sunkejava/MyAIRPASystem
Branch: main

## Latest repository state

- Latest code checkpoint: task detail, session and admin UI, owner-only member role/enable management, session-family access-token revocation, and account-role invalidation tests (code checkpoint 7311743d7b91462295b2932564ea72a911f65056; later roadmap/log updates are documentation-only).
- Verified delivery: CI Run #453 on commit 397dd8047e3dae9b7a77d0ca0be603b4addbeda6 completed all five jobs successfully (Linux backend build + 53 tests, Windows build/regression tests, frontend build, containers and SQLite backup tool). The running-adapter cancellation integration test passed; it verified cooperative cancellation and final `Cancelled` state.
- P1 session inventory/revocation API and cross-session/tenant integration tests passed CI Run #445 (commit 9695d1c5b4bd1ef7dc32402aa8783e0c1d4f7989). New access JWTs carry a session-family `sid`; family revocation immediately rejects the matching access JWT while leaving another device's session valid. CI Run #474 (commit a4f11d09174f2f1f9f98793311aecc7ed31108c8) completed all five jobs successfully with 54/54 backend tests.
- P6 session UI, tenant user/audit UI, and human-authentication handoff controls passed full CI Runs #456, #457 and #468; task detail/checkpoint/artifact UI passed full CI Run #461. Owner-only user role/enable editing has a new integration test; immediate invalidation of access JWTs after role changes/account disablement is in code checkpoint b1a6427725a19a7ad9c602c11fc309da888c669c and passed full CI Run #476 (all five jobs green; 54/54 backend tests).
- P1 owner-only member role/enable changes now transactionally revoke all active refresh-token sessions. Integration coverage verifies a prior refresh token cannot rotate after a role change; CI Run #481 (commit 99488e612f448ff450234cc30fa1b06ab0f38a97) completed all five jobs successfully.
- P2 multi-worker atomic-claim test runs two concurrent AutomationWorker instances against one shared SQLite queue and verifies the blocking adapter is invoked only once while cooperative cancellation still completes; CI Run #484 (commit 75ac4bd2b41731e1ea11148b720ee6d927966883) passed all five jobs with 54/54 backend tests.
- P2 Playwright adapter now writes hash-only checkpoints for plan validation, each action start/completion, page observation and final verification. The database sink test verifies payload SHA-256 persistence and tenant scoping. CI Run #499 (commit a87004d0d7a80b6f99d713c5dc42365798abc097) completed all five jobs successfully with 56/56 backend tests; automatic checkpoint resume/replay remains open.
- P6 audit API supports tenant-scoped action, resource type and UTC date-range filters; admin UI exposes all three. CI Run #507 (commit d392c4e3188e0602140634ca30b49c6d1a893c6a) passed all five jobs with 57/57 backend tests. Session management UI now detects when the user revokes their own current `sid` and clears local auth instead of attempting another authenticated refresh. The self-revocation frontend change passed all five jobs in CI Run #511 (commit 7311743d7b91462295b2932564ea72a911f65056).
- Resume automation: `Continue MyAIRPA development` remains enabled with a daily schedule; next scheduled run is 2026-12-20 11:37:20 Asia/Shanghai. Hourly recurrence was rejected by the current plan, and there is no event-triggered immediate restart guarantee; `run_now` in this turn supplied an inline continuation prompt, not an independently running daemon.
- Last known green baseline before this work: commit 2724a1a55685e13113eb6c52878b1f5d81c74a7f, CI run #247 (30 backend tests, Linux/Windows builds, frontend build, Docker/Compose checks and SQLite backup tests).
- CI for subsequent changes: runs #253, #263 and #272/#276 failed before reaching current main because their checked-out commits contained a malformed SQLite schema-upgrade table list and/or unescaped raw-SQL JSON braces. The source fixes are now committed as c70ce0de628337e491cfb09f43f306ddce6af1ec, 3921358d3c0a3ca075fcf1e1de39c28206cb2fca and 06f31e2b7594d2c6315f3d4503424090d142a624. CI run #319 (commit c6c053255e4e12abf40e17921e9c50ba4078715c) completed: frontend, containers and SQLite backup jobs passed; backend and Windows each failed the same integration test because task cancellation was registered twice. The duplicate Program.cs route has been removed and the existing WorkflowEndpoints route now supports cooperative running-task cancellation, transactionally writes audit/checkpoint state and cancels pending challenges/approvals. A new full CI run is required for the current main; do not claim green until all jobs complete. The latest main now also includes immediate Access JWT revocation by jti (96a92cf84d960f04b4eeab1f54c8c64a6360066a, 37a24f4384c2f8af99f72a29a36dd9809aabc35c, ad4e64505986b5932e7a484d2e2fdc25b0c75038). Do not treat current changes as CI-verified until a run checks out a commit at or after 739787ee07d050891b0369b973b685d560347084.

## Implemented in this work (verification pending)

### P1 — Authentication/session security
- JWT signing-key ring supports mounted secret files, 32-byte minimum strength, active kid selection and overlapping previous-key validation for rotation.
- Persisted opaque refresh tokens; only SHA-256 token hashes are stored.
- Single-use refresh rotation, independent session-family identifiers, replay detection and family-scoped revocation.
- Refresh-token issuance, rotation, replay and revocation audit events; no raw refresh token is written to audit logs.
- Access JWT jti revocation table plus session-family `sid` validation; logout revokes the current access token, per-family session revocation invalidates every access JWT in that family, and current account role/enabled state is checked during JWT validation. Owner changes to a member's role/enabled state transactionally revoke that member's active refresh-token sessions. The session-family test passed full CI Run #474; role/disable + refresh-session revocation regression coverage passed full CI Run #476 (54 backend tests).
- Refresh endpoint and logout-by-refresh-token endpoint (logout works after the access JWT expires).
- Frontend sessionStorage persistence, automatic refresh/retry on HTTP 401 and refresh-token revocation on logout.
- Remaining: Azure Key Vault/AWS/GCP/1Password providers, secure HttpOnly refresh-token cookie/CSRF deployment profile, formal key-rotation runbook, security review and broader auth tests.

### P2 — Runtime reliability
- Per-claim LeaseId fencing, 30-second lease heartbeat, metadata-only lifecycle checkpoints and atomic sequence allocation.
- Tenant/task-scoped artifact catalog and authenticated downloads; path/extension/size checks and SHA-256 metadata.
- Tenant/task-scoped artifact catalog and authenticated download API; metadata includes SHA-256 and path/extension/size checks; browser evidence files remain on the artifacts volume.
- Daily retention worker removes expired artifact files and metadata with a bounded configurable policy.
- Metadata-only durable task lifecycle checkpoints and tenant-scoped checkpoint history API; payloads are represented only by SHA-256 digests.
- Tenant-scoped task cancellation endpoint.
- Persisted cancellation request timestamp and additive SQLite upgrade.
- Worker polls cancellation state and passes a task-scoped CancellationToken to adapters.
- Worker renews the five-minute lease every 30 seconds during long-running execution; a per-claim LeaseId fences stale workers from renewing or finalizing work owned by a newer worker.
- Worker rechecks cancellation at the adapter-completion boundary.
- Verified: integration test of a genuinely running cancellable adapter passed CI Run #453 on Linux and Windows.
- Remaining: multi-process lease contention tests, full Observe/Plan/Act/Verify checkpoint recovery and deterministic replay.

### P5 — Adapter configuration
- Tenant/company/system scoped JSON configuration, secret-key rejection and ownership validation for credential-reference IDs.
- Configuration is passed into adapter execution context.
- Remaining: provider-backed Vault resolution, schema allowlists/versioning, signed adapter manifests and actual business-system adapters.

### P7 — Operations
- SQLite online backup, integrity verification, guarded restore, retention and runbook are present.
- Remaining: restore drills, off-host artifact backup, production TLS, release automation and PostgreSQL migration.

## Exact next actions

1. Observe CI Run #511 for the current self-session-revocation UI change; all runs through #507 were green. Inspect and fix any Windows, container, backend or frontend failure before advancing.
2. Highest-priority P1: implement an opt-in secure HttpOnly refresh-token cookie + CSRF deployment profile, with integration tests and a migration path that preserves the current bearer/body-token mode.
3. Continue P1 with managed cloud secret-provider support, production-database audit append-only enforcement, and a formal EF Core migration history/provider strategy. Keep PostgreSQL/MySQL unmarked until migrations and provider CI actually run.
4. Continue P2 with safe checkpoint recovery/replay semantics and idempotency protection; never blindly replay submit/high-risk external actions.
5. P3 vendor CSP/KSP, SM2/SM3 and certificate-chain work requires vendor SDK/device validation; P5 real business adapters require approved test portals/accounts and must remain dry-run until then.
6. P7: add telemetry/exporters, production TLS/release deployment, off-host backups and a tested restore drill.
7. Update this file after every substantial verified delivery with commit SHA, CI run and the next action. Never mark interface-only work complete.

## Safety constraints

- Do not log or return secret values; only pass Vault reference IDs/URIs through approved interfaces.
- Do not bypass CAPTCHA, MFA, UKey PIN prompts or human verification.
- Never submit real social-insurance, medical-insurance, housing-fund or other external filings without explicit task-level human approval.
- Use dry-run by default for external systems.


## 2026-12-19 — Authenticated refresh-session management

- Implemented `GET /api/v1/auth/sessions`: lists only the authenticated user's refresh-token session families; response omits raw tokens and hashes.
- Implemented `POST /api/v1/auth/sessions/{familyId}/revoke`: transactionally revokes the selected user's session family and writes an append-only audit event. A foreign user's family ID returns 404.
- Added integration coverage for multiple devices, per-family revocation, continued validity of an independent session, and cross-user revocation denial.
- Commits: `cd9a1364c9345037b689045eaf46267122129458` (API), `9ab14ecbdc4be64051bef5c0b5b34c9528e261f2` (test), `9934d7e735b260560f118fc83e380fc6ab449e2e` (deterministic test selection).
- Previous verified CI: run #438 on `be0e48cd35ae15884a8f7f0739436c591d794391`, all 5 jobs successful (backend, Windows, frontend, containers, SQLite backup). The current session-management commits still require a fresh CI run.
- Next: observe the current commit's CI; fix any failure. Then add a running-adapter cancellation integration test and multi-worker lease contention tests before continuing P1/P2.


## 2026-12-19 — Running task cancellation integration coverage

- Added a test-only blocking adapter registered only in the integration-test host.
- New integration test waits until the BackgroundService has claimed and started a real task, invokes the tenant-authenticated cancellation API, and verifies that the adapter observes CancellationToken cancellation and the persisted task reaches Cancelled.
- Commit: `899c8cd913b1a9c2a3c294903cd412366aba516b`.
- CI run #445 was queued for the session-management changes; this new cancellation test commit requires its own CI run. Do not mark the roadmap item complete until Linux and Windows test jobs pass.
- Next: validate CI, then add concurrent lease contention coverage using independent service scopes/DbContexts and a shared SQLite database.


- Follow-up test-host DI fix: register the blocking adapter as a concrete singleton and expose the same instance through IAutomationSystemAdapter so the test can observe cancellation; commit `3a14ff5e1a4ae00ddc8d376bede709964a0a669e`.
- CI run #449 (`3a14ff5e1a4ae00ddc8d376bede709964a0a669e`) is queued. Earlier run #446 tests the first version of the new cancellation test and may not include this DI correction. Validate #449, not just #446, before accepting the test.
