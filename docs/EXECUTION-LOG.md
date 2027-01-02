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

## 2026-12-20 — Artifact download integrity enforcement

- Re-read README, ROADMAP, ARCHITECTURE and this execution log at the start of the run; reviewed latest main code and workflow status.
- Latest previously verified baseline: commit `e268e7ae947c67e1c9cef540c224ffd6b993c7c5`, CI run #517 (GitHub run ID `50451172520`), all five jobs green: backend, frontend, Windows desktop, containers and SQLite backup tool.
- P2 security hardening: artifact downloads now open the file once, verify its registered byte length and SHA-256 on that same open stream using constant-time digest comparison, rewind the verified stream and return that stream to ASP.NET rather than reopening the path. Missing, oversized, malformed-hash or tampered artifacts are refused with HTTP 409 and an `artifact.integrity_check_failed` audit event. Cancellation disposes the open stream and propagates.
- Added regression coverage for valid bytes, post-registration tampering, size mismatch and malformed SHA-256 metadata.
- Code commits: `690a174cd0e96d4470282689d2459ef42fd67c3b`, `2502c633c6ba2b1bbf2534a0b1f16b68c5941df0`, `282abe0adbe55109edb9015c8d3eee602a7b6f43`, `9db373d7e19c21269b8270be6e45888f3bee8e27`, `3cee0a43c45bfda9bff23ffc62473fa3553a2da7`. Documentation commits: `1f0394bc33c6b538b56b429ac52729f8b94be405`, `688dd19abc9f2a9bbb5bc9ebb39597a91a39a8a4`, `2cc89dfb670097c8dfc10bbaf177e6b3c5331c43`.
- Verification: CI run #525 (GitHub run ID `50580364963`) was queued on commit `2cc89dfb670097c8dfc10bbaf177e6b3c5331c43`; all five jobs were queued at last observation. Do not mark this item accepted until the complete run is green and failed logs (if any) are resolved.
- Remaining limitations: filesystem permissions and host-level storage integrity remain operational responsibilities; this change detects tampering at download time but does not add object storage, malware scanning or backup replication.
- Exact next task: poll CI #525; inspect and fix any failed backend/Windows/frontend/container/backup job before continuing. Once green, prioritize the P1 opt-in HttpOnly refresh-cookie + CSRF profile with same-origin deployment guidance and integration tests, preserving existing bearer/body-token clients. Continue to leave PostgreSQL/MySQL and managed cloud secret providers open until implemented and CI-tested.


## Automation run — 2026-12-21 (Asia/Shanghai)

### Repository and CI re-validation
- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and this execution log from the current default branch before continuing.
- Latest code commit at start of run: `880f0f59c6867def2c3556cffd292b000edaec35`.
- Latest push workflow for that commit: GitHub Actions Run ID `50580388142`, conclusion **success**. All five jobs passed: backend, Windows desktop, frontend, containers and SQLite backup tool.
- Backend job ID `156072015370`: **58/58 tests passed**. Artifact integrity regression coverage is verified; the previous roadmap note saying CI pending was stale and has been corrected.
- Other push workflows in the same implementation batch (Runs `50580312252`, `50580322189`, `50580330379`, `50580343254`, `50580350832`, `50580360030`, `50580362905`, `50580364963`) also completed successfully; final code checkpoint is Run `50580388142`.
- No code changes were made in this run. An attempted cookie-profile edit was rejected before GitHub accepted it; no partial source change was committed.


- Documentation synchronization commits: `7dc4734eacc39212fb3a65be7d0b5d6b25c7d56b` (roadmap acceptance correction) and `81d398b0083a741af3fd766ccbdcf4f6cbd8f595` (this run's execution log). CI Runs `50726574745` and `50726577732` were queued at the time of recording; they are documentation-only changes. The last fully verified code commit remains `880f0f59c6867def2c3556cffd292b000edaec35` (Run `50580388142`, all five jobs green).

### Verified work and remaining limitations
- P2 artifact integrity: download verifies registered length and SHA-256 against the same opened file stream before streaming; missing or tampered content is rejected and integrity failures are audited. Covered by the 58-test backend suite and all-five-job CI.
- P1 remains the highest-priority incomplete acceptance area: secure HttpOnly refresh-cookie + CSRF profile, cloud-managed signing/credential secret providers, and formal key rotation/incident runbook are not implemented. Existing bearer/body refresh-token mode remains the only supported browser flow; do not claim cookie mode.
- P2 automatic checkpoint recovery/replay and object storage remain open; checkpoint payloads are intentionally hashes only, and external actions must not be blindly replayed.
- P3 vendor CSP/KSP, SM2/SM3 and certificate-chain validation require vendor/hardware test environments.
- P5 real enterprise adapters require tenant-owned target-system specs, authorized test accounts and non-production environments. No MFA/CAPTCHA/UKey bypass and no real filing/transaction without explicit approval.
- P7 PostgreSQL migrations, production TLS automation, external artifact backup and restore drills remain open.

### Exact next task
1. Implement the opt-in P1 refresh-token cookie profile: Secure, HttpOnly, SameSite=Strict, __Host- cookie constraints, HTTPS-only enforcement, ASP.NET antiforgery validation on refresh/logout, and strict CORS credential origins.
2. Add integration tests for cookie issuance/flags, CSRF rejection, successful rotation with valid antiforgery token, cookie clearing on logout, and backward-compatible bearer/body-token mode. Update frontend auth transport only after backend contract tests pass.
3. Run all five CI jobs; inspect and repair any failures before marking the roadmap item complete.


## Automation run — 2026-12-22 — Refresh-session inventory correctness

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and docs/EXECUTION-LOG.md, inspected the current auth/session endpoint and queried the latest GitHub Actions runs before editing.
- CI baseline at start: artifact-integrity code commit `3cee0a43c45bfda9bff23ffc62473fa3553a2da7`, Run #522 (GitHub run ID `50580350832`) completed successfully. Five-job baseline Run #517 (`50580388142`) also remained green.
- Found a P1 session inventory correctness issue: the endpoint limited the newest 500 refresh-token *rows* before grouping by session family. A frequently rotated device family could consume that entire window and hide another device's active session, even though revocation APIs still worked.
- Changed the query to select the newest 100 distinct session families by their latest rotation timestamp, then load the complete token history for only those families. This bounds the inventory by device/session families rather than truncating a family's rotation history.
- Added a regression test seeding 501 rotations in one family plus the original independent family, then asserting both families remain visible.
- Implementation commits: `b95df8fe43f262a9f52bfcdd87910fc3a6033f35` (query), `9b8397e94e91bc1f099110a5d28cc9e84ece80e0` (initial regression), `fa1493fdd65745214f22227e85ba6410474579f5` (assert both families).
- CI for the new regression has not yet been observed. Do not mark this hardening accepted until Linux and Windows backend tests and all other CI jobs pass.
- Known limitation: inventory intentionally returns the newest 100 session families; UI pagination and revocation of all sessions are separate future work. The selected family histories are complete.
- Exact next task: observe CI for the current main commit; inspect and repair any failed job. Then continue the P1 HttpOnly refresh-cookie + antiforgery profile, with backward compatibility and explicit HTTPS/CORS deployment constraints.


### CI checkpoint after the inventory regression push
- Latest source commit under test: `fa1493fdd65745214f22227e85ba6410474579f5`; Run #532 / GitHub ID `50973589573` is in progress.
- Earlier source commits are also being checked: Run #530 / `50973553679` for `b95df8fe43f262a9f52bfcdd87910fc3a6033f35`, and Run #531 / `50973572812` for `9b8397e94e91bc1f099110a5d28cc9e84ece80e0`.
- Run #530 backend Release build completed successfully; dependency audit was still running and the test step had not started at last poll. The SQLite backup job passed. Frontend, Windows and container jobs remained in progress.
- Documentation synchronization commit: `c6a72bb7068d3094954fd7a9c897ebff9df8f54e`; its documentation-only Run #533 / `50973612611` was queued.
- No full CI run for the session inventory regression is green yet. Do not mark it verified. Exact next action remains: poll #532 (and preceding runs for failures); inspect failed logs, correct root cause, and verify Linux + Windows tests and all five jobs.


## Automation run — 2026-12-23 — Session inventory regression CI closure

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and this execution log from main. Inspected current Program.cs authentication/session routes, the session inventory query, TenantSecurityIntegrationTests.cs, and frontend App.vue authentication transport before making changes.
- Current code baseline at start: `d6e6640cd4334f8342070417ab927fee3659ee2d`.
- Queried the latest Actions runs. Run #534 / GitHub ID `50973682229` on `d6e6640cd4334f8342070417ab927fee3659ee2d` completed successfully with all five jobs green: backend, Windows desktop, frontend, containers and SQLite backup tool. This is the current verified code checkpoint.
- Inspected the prior failed Run #531 / ID `50973572812`: Linux and Windows builds failed at TenantSecurityIntegrationTests.cs line 540 with CS0411 (ambiguous/inferential call to SingleAsync). The subsequent test correction and explicit two-family assertion were included in later commits; Run #532 / ID `50973589573`, Run #533 / ID `50973612611`, and final Run #534 all completed successfully. The failed run was not ignored; its compile failure is closed by the later green commit.
- P1 session inventory query now selects up to 100 distinct session families ordered by latest token creation/rotation, then retrieves complete token history for those families. Regression test seeds 501 rows in one family plus an independent family and asserts both appear. The test and Linux/Windows builds are covered by Run #534.
- Roadmap updated to record this precise acceptance evidence in commit `4ae1da669630064a6b09fb5720994db9958dc14f`. This is documentation-only; the verified code commit remains `d6e6640cd4334f8342070417ab927fee3659ee2d`, Run #534.
- No cookie/CSRF implementation was attempted in this run: the current API and frontend still use body-carried refresh tokens with sessionStorage. Avoid marking that item complete or introducing an untested partial cookie mode.
- Known limitations remain: only the newest 100 session families are listed (complete history per selected family); cookie/CSRF profile is not implemented; cloud-managed secret providers and formal rotation runbook remain open; PostgreSQL/MySQL migrations, checkpoint replay, vendor-specific CSP/KSP and SM2/SM3, production enterprise adapters, and production TLS/restore drills remain open.
- Exact next task: implement an opt-in P1 refresh-token cookie profile end-to-end. First define a server-side cookie policy (Secure + HttpOnly + SameSite=Strict + Path=/ + no Domain with __Host- prefix; reject non-HTTPS outside Development), an antiforgery bootstrap endpoint and mandatory CSRF header validation for cookie-mode refresh/logout, and strict allowlisted CORS with credentials only for explicitly configured origins. Preserve body-token mode for non-browser clients. Add TestServer integration tests for cookie flags/issuance, missing and invalid CSRF rejection, valid antiforgery rotation, logout cookie clearing, HTTPS enforcement and bearer/body compatibility. Only then migrate Vue auth transport and run all five CI jobs; inspect every failure log before acceptance.


## 2026-12-24 — Repository re-baseline and P1 continuation

- Re-read `README.md`, `docs/ROADMAP.md`, `docs/ARCHITECTURE.md`, and this execution log from the current default branch before inspecting implementation.
- Current `main` baseline at start of this run: `3220b3892b0e1fdf8369100fca0107a948750a21`.
- Latest Actions run for that commit: CI run ID `51245740345`, conclusion `success`; all five jobs completed successfully: backend, Windows desktop, frontend, containers, and SQLite backup tool. Job IDs: `158292775036`, `158292775745`, `158292775458`, `158292775549`, `158292775555`.
- Re-inspected current authentication implementation in `src/backend/MyAIRPASystem.Api/Program.cs` and `src/frontend/src/App.vue`. Browser refresh tokens are still returned in JSON and persisted in `sessionStorage`; refresh/logout accept a JSON body. CORS currently allows configured origins but does not enable credentials. No HttpOnly refresh-cookie/CSRF profile is implemented. The existing bearer/body-token flow remains the compatibility baseline.
- No authentication code was changed in this run: adding cookie issuance without end-to-end CSRF validation, credentialed-origin policy, HTTPS enforcement, logout/revocation coverage, and frontend migration would create a partially secured profile. The cookie/CSRF roadmap item remains unchecked.
- Current verified baseline is the above commit and CI run only; no new functional claim is made by this execution-log update.
- Exact next task: implement an opt-in browser-cookie authentication profile end-to-end. Add a strongly validated configuration switch that refuses insecure non-loopback HTTP; configure a host-only `__Host-` Secure/HttpOnly/SameSite cookie with Path=/ and no Domain; add antiforgery cookie/request-token issuance and require antiforgery validation on cookie-authenticated refresh/logout; keep body-token endpoints for native clients; ensure cookie mode never serializes refresh-token plaintext in response bodies; enable credentialed CORS only for explicit exact origins; add integration tests for login/register cookie issuance, rotation, missing/invalid CSRF rejection, logout revocation, cookie flags, origin rejection, and legacy bearer/body compatibility; migrate Vue to `credentials: include` and memory-only access tokens; update operator docs and only then run/fix full Linux + Windows + frontend + container CI.
- Remaining external blockers: managed cloud secret providers need deployment identities; vendor UKey/CSP/KSP and SM2/SM3 need hardware/vendor SDK validation; real enterprise adapters need approved sandbox accounts. Keep those items open and dry-run as default.


## 2026-12-25 — Fresh baseline and browser-cookie security contract

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and docs/EXECUTION-LOG.md from main; inspected current Program.cs authentication/CORS pipeline and src/frontend/src/App.vue auth persistence/refresh/logout code rather than relying on prior run notes.
- Current code baseline before this documentation update: `8712c360dc11b8767e7cbd3e521bbe16e79dd93e`. GitHub Actions Run #537 (ID `51506183091`, push event, 2026-12-24) completed successfully: backend, Windows desktop, frontend, containers and SQLite backup tool all passed. Run #536 (ID `51245740345`) also passed all five jobs.
- Confirmed the browser still persists Access and Refresh tokens in sessionStorage. Program.cs still exposes legacy JSON-body /auth/refresh and /auth/logout, and the default CORS policy does not enable credentials. Therefore the secure browser-cookie profile remains unimplemented; no P1 completion claim is made.
- Inspected current auth flow: login/register issue the shared token response; refresh rotates through IRefreshTokenService; logout revokes the supplied opaque refresh token and optional current access JWT. Any browser profile must be separated from the legacy service-client contract so browser requests cannot downgrade to JSON-body refresh tokens.
- Added a detailed browser refresh-cookie + CSRF acceptance contract to docs/ARCHITECTURE.md (commit `d07f6564fb6389d46cbe61d6d8f61c8ef49f7c93`). It specifies __Host cookie attributes, HTTPS fail-closed behavior, antiforgery bootstrap/header, exact Origin allowlist, credentials CORS, token rotation/replay/logout behavior, proxy header trust/redaction and required integration tests. This is design documentation, not implementation.
- Known blockers remain unchanged: no live vendor UKey/CA matrix or SM2/SM3 validation, approved enterprise test portals/accounts, production Vault credentials, or PostgreSQL production environment. No external business action was attempted.
- Exact next task: implement a dedicated opt-in browser-auth endpoint group with antiforgery bootstrap and strict Origin/HTTPS enforcement; issue/rotate/revoke the refresh cookie without ever serializing its value; enable credentialed CORS only for the configured exact HTTPS origin list; migrate Vue to in-memory Access JWT + credentials:include; add integration tests for cookie flags, token leakage, CSRF/Origin rejection, rotation/replay/logout, HTTPS fail-closed and legacy-client compatibility. Run Linux + Windows + frontend + container CI, fix failures from logs, then update ROADMAP only for criteria actually proven.


## 2026-12-26 — Strict CORS origin configuration hardening

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md, and this execution log from the current default branch before implementation. Inspected the latest Program.cs, App.vue, tenant/security integration tests, and test project configuration.
- Starting code baseline: ff87b5793bff3f7b9280d0afd09f2574aed74ec6. Latest completed Actions run at start: CI Run #539 / ID 51718865912, push event, completed successfully on 2026-12-25. All five jobs passed: frontend, SQLite backup tool, containers, backend and Windows desktop. Prior Run #538 / ID 51718850964 also completed successfully.
- Confirmed the browser still persists Access and Refresh tokens in sessionStorage; legacy refresh/logout endpoints accept JSON-body Refresh Tokens; CORS does not enable credentials; no HttpOnly cookie/CSRF browser profile exists. This remains an explicit P1 blocker and was not misrepresented as implemented.
- Implemented CorsOriginPolicy and wired it into startup before CORS middleware registration. It requires a non-empty explicit origin allowlist; only HTTPS origins are accepted outside Development; Development may additionally use HTTP loopback. Wildcard, URL path, user-info, query, fragment and trailing-slash values fail startup. Existing CORS remains non-credentialed; this change does not enable cookie authentication.
- Added unit tests for HTTPS acceptance, Development-only loopback, wildcard/insecure/path/credential/query/fragment/trailing-slash rejection, empty allowlist rejection and duplicate normalization.
- Code commits: f75fabe37add8b20790abbde0296385d2c2393c0 (policy class), 442cd12c2ed01cb0f684688790028aa04a65a25c (startup wiring), 5483baca02b9a8b6a6b0fd894557a78f362ccd60 (unit tests).
- Documentation commits: e143a5c6eb08fa3c66608c11cd9562b6519dc14b (roadmap scope), 03abf9a459134912a1cc1da22b0feeaebcc41ec3 (architecture boundary), 35855ded57a50f4c04be8c7d7bdb8e2718a96765 (operator README).
- CI triggered by implementation commits: Run #540 / ID 51893300412, Run #541 / ID 51893308383, Run #542 / ID 51893316635. At the last poll all three were queued; no test or CI pass is claimed for these changes yet. Documentation commits also trigger push workflows; inspect latest Actions state before accepting.
- Known limitations: cookie/CSRF browser profile remains unimplemented; current CORS remains non-credentialed. No PostgreSQL/MySQL migration, production cloud-secret identity, real enterprise sandbox accounts, vendor CSP/KSP matrix, SM2/SM3, or physical UKey hardware validation was available in this run.
- Exact next task: poll Runs #540–#542 and all newer push runs; if any job fails, fetch its logs and repair the root cause, then rerun CI. If green, continue P1 with a dedicated opt-in browser-auth profile (antiforgery bootstrap, strict Origin check, HTTPS fail-closed, Secure/HttpOnly/SameSite=Strict __Host refresh cookie, no refresh-token JSON leakage, refresh rotation/replay/logout clearing, strict credentialed CORS for exact HTTPS origins), preserving the native Bearer/body-token contract and adding end-to-end TestServer coverage before Vue migration.


## 2026-12-27 — CORS CI regression diagnosis and test-host correction

- Freshly re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and this execution log from main; inspected Program.cs, CorsOriginPolicy.cs, appsettings.json, Vue authentication storage and the current integration-test ApiFactory.
- Latest source before this fix was commit 07607e32a2234b7c51e3f8a08eb68f5999d19334. Latest Actions were queried live: Run #540 (51893300412) passed; Runs #541–#546 (IDs 51893308383, 51893316635, 51893335532, 51893338930, 51893342742, 51893364364) failed in backend and Windows integration tests. Frontend, container and SQLite backup jobs passed in the later runs.
- Inspected failed backend and Windows logs. Root cause: ApiFactory explicitly sets environment to Testing, while the new strict CORS policy allows HTTP loopback only in Development. The appsettings test origin was http://localhost:5173, so application startup correctly failed closed; 16 integration tests failed before test execution. This was a test-host configuration regression, not a reason to weaken production CORS validation.
- Fixed ApiFactory to retain Testing (and therefore production-like strict validation) while overriding Cors:Origins with the explicit HTTPS test origin https://localhost:5173. No production policy was relaxed. Commit: 643097e784a2c0fb91b1ce7316f89c801e8e204a.
- Verification status: source change pushed to main. A push workflow run was not yet visible when queried immediately after commit; do not claim CI pass until the new run completes on this commit. Earlier Runs #541–#546 remain failed and must not be treated as current verification.
- Exact next task: check the workflow triggered by 643097e; inspect backend and Windows results. If green, implement the opt-in browser refresh-cookie + antiforgery profile end-to-end as specified in docs/ARCHITECTURE.md. If any CI job fails, inspect its logs and fix the root cause before starting cookie work.
- Known blockers remain: no live managed cloud secret-provider identity, no vendor UKey/CSP/KSP or SM2/SM3 hardware validation, and no approved enterprise sandbox accounts. Dry-run remains the default; no MFA/CAPTCHA/UKey bypass or real business transaction is permitted.


## 2026-12-28 — CORS regression follow-up

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and current Actions state at run start; inspected the current ApiFactory, CORS validator and Program startup configuration.
- Latest prior verified baseline remains CI Run #537 on commit `8712c360dc11b8767e7cbd3e521bbe16e79dd93e` (all five jobs green). The newer CORS change is not accepted yet.
- Inspected failed CI Runs #547 (GitHub ID `52053169499`) and #548 (`52053184263`). Both fail identically on Linux and Windows: 16 integration tests fail during host startup because `Cors:Origins` resolves to `http://localhost:5173` while the host is intentionally `Testing`, not `Development`. Frontend, containers and SQLite backup jobs passed. This is a test-host configuration precedence issue, not a reason to weaken the production HTTPS policy.
- The test factory already supplied an in-memory HTTPS origin, but the effective configuration still selected the HTTP default. Added an explicit highest-precedence process environment override `Cors__Origins__0=https://localhost:5173` in the serialized integration-test host. This keeps `Testing` non-Development and retains HTTPS-only validation.
- Code commit: `345d199ac28b4b161b497b041e7538f76c66840b`. CI Run #549 (GitHub ID `52222348826`) is queued at the time of this log update; no pass is claimed.
- Roadmap CORS item was returned to unchecked until both Linux and Windows integration suites pass on the corrected commit.
- Exact next task: inspect Run #549 and its Linux/Windows test logs. If the same HTTP origin remains, inspect all configuration providers and eliminate the conflicting source (do not loosen policy); if it passes, verify all five jobs and then resume P1 browser refresh-cookie + antiforgery implementation.
- Known limitation: browser Access/Refresh tokens still use sessionStorage and legacy JSON-body refresh/logout; no HttpOnly cookie/CSRF profile is shipped. Managed cloud secret providers, P2 recovery/replay, vendor-specific UKey/SM2/SM3, real enterprise adapters, PostgreSQL and production restore/TLS drills remain open.


## 2026-12-29 — Verify and accept strict CORS origin validation

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and docs/EXECUTION-LOG.md from main; inspected the current API startup/CORS registration, Vue authentication storage and tenant-security integration test host. Current source confirms CORS remains non-credentialed and the browser still stores Access/Refresh tokens in sessionStorage; the HttpOnly cookie + CSRF profile is not implemented.
- Starting main commit: `143815d5ff7ef2d5b5f187cbda0358e8f933f9bb`. Latest Actions at run start: Run #551 / ID `52222390671`, completed successfully on this commit. Runs #550 and #549 also completed successfully.
- Inspected Run #549 jobs individually. All five jobs passed: backend, Windows desktop, frontend, containers and SQLite backup. In particular, Linux backend integration tests and Windows regression tests passed after the test host explicitly set `Cors__Origins__0=https://localhost:5173` while retaining the Testing environment. This confirms the strict non-Development HTTPS policy was not weakened.
- Accepted the strict CORS origin configuration validation item in docs/ROADMAP.md based on Run #549 (commit `345d199a`, Actions ID `52222348826`). This acceptance is limited to origin validation for the existing non-credentialed CORS policy; it does not imply credentialed CORS, browser cookie authentication or CSRF protection.
- The subsequent documentation-only commits Run #550 (ID `52222372484`) and Run #551 (ID `52222390671`) also completed successfully. Run #551 is the latest verified Actions run at the time of this update.
- Known P1 gap: browser Access and Refresh tokens remain in `sessionStorage`; browser login/register/refresh/logout still use the legacy JSON-body token contract. No browser-only cookie endpoints, antiforgery bootstrap, strict mutation Origin checks, or credentialed CORS profile are shipped.
- Other known blockers: no managed production cloud-secret identity, no approved enterprise sandbox accounts, no vendor CSP/KSP compatibility matrix or physical UKey validation, no SM2/SM3 and certificate-chain validation, and no PostgreSQL production environment. Dry-run remains the safe default; no external transaction was attempted.
- Exact next task: implement the separately routed opt-in browser authentication profile described in docs/ARCHITECTURE.md: antiforgery bootstrap; fail-closed HTTPS and exact Origin enforcement; `__Host-myairpa_refresh` Secure/HttpOnly/SameSite=Strict cookie with Path=/ and no Domain; browser login/register/refresh/logout responses that never serialize RefreshToken; atomic refresh rotation/replay-family revocation and cookie clearing; credentialed CORS restricted to exact configured HTTPS browser origins; Vue migration to in-memory Access JWT and `credentials: include`; retain legacy Bearer/JSON-body endpoints for native/service clients. Add TestServer integration coverage for cookie flags, token non-leakage, missing/invalid CSRF, hostile/missing Origin, rotation/replay/logout, expired access logout, HTTPS/proxy behavior and legacy compatibility. Do not mark this P1 item complete until Linux and Windows CI plus frontend/container checks pass.



## 2026-12-30 — Fresh baseline verification and browser-auth implementation checkpoint

- Re-read `README.md`, `docs/ROADMAP.md`, `docs/ARCHITECTURE.md` and this execution log from the live `main` branch. Inspected current `Program.cs`, `AuthServices.cs`, `RefreshTokenService.cs`, the Vue `App.vue` authentication flow, API/test project references, and the existing CORS tests.
- Live main head at run start: `c45f06927517332ab555473fb2dc62456bc02e5c` (commit message: record verified CORS CI acceptance and next browser-auth task).
- Latest push workflow found for that commit: CI Run #553, GitHub Actions ID `52444572453`, completed successfully. Inspected all five jobs individually: backend (restore, Release build, vulnerable-package audit and backend regression suite), Windows desktop (UIA/smart-card build and Windows regression tests), frontend (npm audit and Vite build), containers (backend/frontend image builds, nginx and Compose validation), and SQLite backup tool (online backup/verify/restore). Every job and relevant step concluded success.
- Confirmed current P1 browser-auth gap from live source: Vue still persists Access and Refresh tokens in `sessionStorage`; API login/register serialize `TokenResponse.RefreshToken`; legacy refresh/logout accept `RefreshRequest` JSON bodies; CORS is non-credentialed. No browser-specific cookie endpoint or antiforgery bootstrap is currently shipped. The architecture section remains an acceptance design, not implementation.
- Reviewed existing server contracts: `IRefreshTokenService.IssueAsync/RotateAsync/RevokeAsync` already provide opaque hashed refresh-token storage, single-use family rotation, replay-family revocation and logout revocation. `TokenResponse` currently contains nullable `RefreshToken`, so browser endpoints must explicitly return a refresh-free response DTO rather than reusing the legacy serialized response.
- No application code was changed in this run. The browser cookie change spans authentication endpoint composition, antiforgery middleware, trusted proxy/HTTPS handling, CORS credentials, and Vue session bootstrap; applying a partial cookie-only patch without end-to-end TestServer coverage would create a false security boundary. The live GitHub connector in this run exposed file/commit operations but no local build/test execution, so no uncompiled endpoint implementation was pushed.
- Current verified CI baseline: Run #553 / `52444572453`, all five jobs successful on `c45f069`.
- Known limitations remain: cookie/CSRF browser profile not implemented; sessionStorage tokens remain; managed cloud secret identity and production rotation drill unavailable; PostgreSQL/MySQL migrations absent; full action recovery/replay incomplete; vendor CSP/KSP, SM2/SM3 and physical UKey matrix not validated; enterprise sandbox accounts unavailable. Dry-run and explicit human approval remain required for external transactions.
- Exact next task: implement a separate `/api/v1/browser-auth` route group with an anonymous antiforgery bootstrap, strict configured Origin validation on every mutation, HTTPS fail-closed cookie issuance, `__Host-myairpa_refresh` Secure/HttpOnly/SameSite=Strict/Path=/ cookie (no Domain), and refresh-free browser response DTOs. Preserve existing native/service `/api/v1/auth` JSON/Bearer contract. Add TestServer coverage for cookie attributes, no refresh-token JSON leakage, missing/invalid antiforgery, hostile/missing Origin, HTTPS/forwarded-proto trust, successful rotation, replay-family revocation, logout cookie clearing including expired/unknown tokens, and legacy endpoint compatibility. Only then migrate Vue to in-memory Access JWT plus `credentials: include`, run Linux/Windows/frontend/container CI, and update the roadmap after all checks pass.


## 2026-12-31 — Browser-auth backend preview and CI handoff

- Re-read the live README, ROADMAP, ARCHITECTURE and execution log at run start. Inspected the current API auth endpoints, token DTO/service, refresh-token service, Vue auth flow and integration-test factory. Main head at run start: `44443b939cf71eb5b7c2c2114041e53af20c08f6`.
- Latest verified baseline at run start: CI Run #554, Actions ID `52676860788`, success on `44443b9`; Run #553 also green on `c45f069`.
- Added an opt-in `/api/v1/browser-auth` backend route group. It exposes an antiforgery bootstrap, validates HTTPS plus exact configured Origin/Host on mutations, validates `X-CSRF-TOKEN`, issues `__Host-myairpa_refresh` with Secure/HttpOnly/SameSite=Strict/Path=/ and no Domain, returns a refresh-free browser DTO, rotates the existing opaque refresh-token family, and clears the cookie on logout/invalid refresh. Existing `/api/v1/auth` JSON/Bearer endpoints remain unchanged for native/service clients.
- Added a TestServer integration test covering HTTPS antiforgery bootstrap, missing-CSRF rejection, browser registration, absence of RefreshToken in JSON, cookie flags, refresh rotation and logout clearing. Test host explicitly configures `BrowserAuth:Origins=https://localhost`.
- Updated README and architecture docs to describe the backend-only preview and its limitations. ROADMAP P1 remains unchecked; this is not end-to-end browser auth acceptance.
- Commits pushed to main during this run: `aa873322` (route group), `09bc2c85` (antiforgery namespace/cookie policy and response DTO fix), `45ea24fa` (same-origin GET bootstrap behavior), `93e8dc5a` (initial TestServer integration coverage), `d0f587f8` (architecture status), `f43138ee` (README status), followed by the README/ROADMAP/log commits recorded by subsequent updates.
- Current risks requiring CI confirmation: no local .NET execution was available in the connected GitHub workflow tools; the newly pushed API/test changes are therefore not yet proven to compile. The TestServer cookie persistence and antiforgery behavior must be confirmed from CI logs. BrowserAuth remains opt-in and the Vue app still persists both tokens in sessionStorage. API currently requires direct HTTPS; trusted proxy forwarding is not configured. Invalid-CSRF, hostile/missing Origin, HTTP downgrade, replay-family revocation and logout-after-access-expiry cases still need explicit tests.
- Latest CI observations before this log update: Run #555 (Actions ID `52899463034`, code commit `aa873322`), #556 (`52899477423`, `09bc2c85`), #557 (`52899492053`, `45ea24fa`) were in progress; Run #558 (`52899515327`, `93e8dc5a`) was queued. These runs must be inspected individually; no success is claimed for them here.
- Exact next task: inspect Runs #555–#558 and their backend/Windows job logs. Fix compilation or TestServer failures at root cause and rerun CI. Then add invalid-token, hostile/missing-Origin, HTTP-fail-closed, replay-family and expired-access logout tests; implement trusted-proxy configuration with explicit KnownProxies/KnownNetworks and HTTPS enforcement; migrate Vue to memory-only Access JWT + antiforgery bootstrap + `credentials: include`; run the full five-job matrix. Only after those pass may the P1 browser-cookie/CSRF item be checked off.


### CI failure and root-cause correction — 2026-12-31

- Inspected Run #555 (Actions ID `52899463034`) backend job `163770433988` and container job `163770434046`. Both failed during API compilation/publish; frontend and SQLite backup passed. Compiler diagnostics at `Program.cs(711)` reported literal backslash characters and malformed top-level declarations.
- Root cause: the first GitHub Contents API edit inserted escaped line-separator text (`\\n`) into the three browser-auth DTO declarations instead of actual newlines. This was a source-generation/editing defect, not an antiforgery or runtime issue.
- Corrected the DTO declarations to real C# lines and pushed commit `5aadea4abd4c4340dbf3c077427824c1162f9988`. This correction must be verified by fresh backend, Windows and container builds; no green result is claimed yet.
- Runs #556–#558 were triggered from intermediate commits that still contained the malformed declaration and may independently fail; inspect their final conclusions/logs, but use the run for `5aadea4` and later as the corrected source of truth.
- Exact next task: inspect CI for commit `5aadea4`; fix any remaining compiler/API/test failures, especially TestServer antiforgery cookie handling. Do not proceed with Vue migration until the backend contract compiles and the browser-auth integration test passes.


### 2026-12-31 — Follow-up hardening after compiler fix

- Follow-up source edits after the initial malformed-line correction: `84730969` pins the antiforgery cookie to Secure + SameSite=Strict + Path=/; `b387aa7f` adds explicit HTTP-scheme and hostile-Origin rejection assertions to the TestServer browser-auth test.
- Latest known source commit at this checkpoint: `b387aa7f3fdb126489b405e33e25d13f261fa7f2` (main). The execution-log update itself will create a later docs-only commit.
- CI Runs #555–#558 were triggered on intermediate source revisions. Run #555 backend and container jobs were inspected and failed on the literal escaped line separators in Program.cs; commit `5aadea4` corrected that exact cause. Runs #556–#558 remain to be inspected to their final conclusions, and Runs #559–#566 are queued/in progress for subsequent commits. Latest run listing at this checkpoint: #566 / `52899607953` (queued, commit `84730969`); #565 / `52899596478` (queued, commit `7c1b3690`); #564 / `52899581956` (queued, commit `5aadea4`); #563 / `52899562904` (queued, docs); #562 / `52899558376` (queued, docs); #561 / `52899554426` (in progress, docs); #560 / `52899532219` (in progress, README); #559 / `52899527361` (in progress, architecture).
- No successful CI result exists yet for the corrected browser-auth implementation. Do not mark this backend preview accepted until a clean run for a corrected source commit completes backend + Windows + frontend + containers + SQLite backup.
- Next task remains: inspect the corrected run and repair compile/test issues. Then implement Vue migration and trusted proxy handling. Existing `/api/v1/auth` contract remains unchanged; no external business action or real UKey operation was performed.


### 2027-01-01 — Browser client migration and cookie lifetime consistency

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md, this execution log, current main source, and GitHub Actions. Main baseline before this run was `62dcfa649fd49b2d910ea5bce06ff63bf1e01cee`.
- Verified corrected browser-auth backend CI: Run #568 / Actions ID `52899642943`, commit `62dcfa649fd49b2d910ea5bce06ff63bf1e01cee`, completed 2026-12-31 04:18:43Z, success. Backend build, package vulnerability scan and unit/integration tests passed; frontend npm audit/build passed; SQLite backup/restore passed; container images and nginx validation passed. Windows job also completed successfully (see run job list).
- Migrated `src/frontend/src/App.vue` from legacy `/api/v1/auth` JSON refresh-token handling and sessionStorage to `/api/v1/browser-auth`: antiforgery bootstrap, CSRF header on mutations, credentials include, memory-only Access JWT, HttpOnly cookie-based refresh and logout. Startup bootstraps CSRF then attempts cookie refresh; no refresh credential is readable or persisted by JavaScript.
- Fixed browser refresh-cookie expiry to use the same clamped `RefreshToken:ExpiresDays` policy (1–90 days) for register, login and refresh instead of hard-coded 30-day login/rotation values.
- Updated README and architecture notes to state the new same-origin HTTPS browser flow and remaining deployment limitations. ROADMAP P1 remains open: trusted reverse-proxy forwarding/allowlist, production proxy validation, replay and expired-access logout tests, and a full CI run on the new client code are still required.
- Safety boundary: no secrets, MFA/OTP/PIN/CAPTCHA values or external business transactions were handled. Cookie auth is intended for same-origin HTTPS deployment; do not configure arbitrary forwarded headers or trust client-supplied X-Forwarded-Proto.
- Exact next task: inspect the CI triggered by these commits. Add a narrowly configured ASP.NET ForwardedHeaders policy using explicit KnownProxies/KnownNetworks (fail closed, no broad trust), test spoofed forwarded headers and legitimate configured proxy behavior, and add browser-auth integration tests for refresh-token replay-family revocation and logout when the Access JWT has expired. Then validate frontend bootstrap/refresh/logout against TestServer and all five CI jobs before marking any P1 browser-auth acceptance item complete.


## 2027-01-02 — Browser refresh replay regression coverage

- Re-read README.md, docs/ROADMAP.md, docs/ARCHITECTURE.md and docs/EXECUTION-LOG.md from main; inspected the current browser-auth endpoint implementation, Vue client migration and TestServer factory.
- Verified the prior full CI baseline for commit `c2cb433679b1535321bc871afab2b935d13cf2b0`: GitHub Actions Run #574 / ID `53084415191`, all five jobs successful (backend, Windows desktop, frontend, containers and SQLite backup tool).
- Added `BrowserRefreshTokenReplayRevokesTheSessionFamily` integration coverage. It captures the original opaque refresh cookie, rotates it, replays the original cookie, and asserts both the replay and subsequent use of the rotated cookie are rejected. This verifies family-level replay revocation through the browser cookie boundary, not only the legacy JSON refresh endpoint.
- Updated ROADMAP and ARCHITECTURE wording to remove the obsolete claim that Vue still uses sessionStorage; the production acceptance item remains open.
- Code commit: `ace325761a534daefd8e741994c8a382181f81f8`. Documentation commits follow sequentially; the final main HEAD and CI must be checked before claiming verification.
- Known limitation: explicit trusted reverse-proxy forwarding configuration is not implemented. Do not trust arbitrary `X-Forwarded-Proto`; browser auth remains same-origin HTTPS only. Logout-after-expired-access, production proxy deployment and browser-level end-to-end validation remain outstanding.
- Exact next task: inspect CI for the latest documentation/code commit, fix any failing job and rerun. Then implement an explicit ForwardedHeaders policy using only configured KnownProxies (no wildcard trust), add spoofed/legitimate proxy integration tests, and add logout-after-access-expiry coverage before advancing to the remaining P1 secret-provider/migration work.


- Follow-up documentation correction: `docs/ARCHITECTURE.md` no longer says browser-cookie endpoints are prohibited; it now distinguishes implemented same-origin browser auth from the still-open production acceptance gate. Architecture doc commit: `dcc1e58f3d2b21b73d122d0b2909c4f98429a436`.
- CI Run #575 / ID `53244840222` for code commit `ace325761a534daefd8e741994c8a382181f81f8` is active: SQLite backup job passed; backend, Windows, frontend are in progress and containers queued at last inspection. Do not treat this as green until all five jobs complete. The documentation-only follow-up commit may not trigger another run; Run #575 contains the code under test.
- Latest documentation follow-up is commit `dcc1e58f3d2b21b73d122d0b2909c4f98429a436`; this entry is appended after that commit and will become the next main commit.
