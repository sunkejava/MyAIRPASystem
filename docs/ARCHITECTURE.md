# 架构与演进路线

## 分层边界
1. API Host：HTTP、SignalR、认证授权、租户上下文。
2. Domain：Tenant、Company、AutomationSystem、AutomationTask、CredentialReference、AuthChallenge、AuditEvent。
3. Application：命令/查询、任务规划、审批策略、能力路由、重试与补偿。
4. Infrastructure：EF Core、消息队列、对象存储、密钥管理、模型客户端。
5. Adapters：每个业务系统独立适配器包，实现统一登录、页面观察、动作执行、结果验证接口。
6. Frontend：租户/企业/系统配置、任务工作台、流程监控、人工认证接管、审计。

## 多租户隔离
所有租户拥有的数据必须带 TenantId；应用层从已验证身份的 TenantContext 获取租户，不允许信任客户端传入的 TenantId 作为授权依据。数据库查询统一施加租户过滤，跨租户操作要求显式平台级权限。企业与系统外键必须在同一租户边界内校验。

## 插件契约
建议定义 IAutomationSystemAdapter（Capabilities、ConnectAsync、ObserveAsync、ExecuteAsync、VerifyAsync）、IAuthenticationHandler（CanHandle、BeginAsync、CompleteAsync）、IAgentModelProvider、ITaskApprovalPolicy。适配器按 manifest 注册能力，禁止插件直接访问其他租户的凭据。

## 任务状态机
Draft -> AwaitingApproval -> Queued -> Running -> WaitingForHuman -> Succeeded / Failed / Cancelled。每次状态迁移写入 AuditEvent，动作具备幂等键；超时、重试和补偿策略由能力声明。

## 认证扩展
认证处理器覆盖 Password、SmsOtp、EmailOtp、ImageCaptcha、SliderChallenge、QrCode、Totp、ClientCertificate、UsbKey、SmartCard、ManualHandoff。验证码和 MFA 必须由合法授权渠道取得；私钥和口令不进入日志或模型上下文。

## 安全控制
- 高风险动作（申报提交、付款、删除、批量变更）必须审批。
- 凭据只存 Secret Vault，数据库存引用。
- 浏览器上下文按租户隔离，任务完成销毁临时会话。
- 所有外部操作保留 TraceId、截图引用、请求摘要和结果摘要。
- 下载文件进行类型/大小/恶意内容检查，并按租户隔离存储。


## 已落地的认证挑战与审批边界
- AuthChallenge 按租户、企业、系统和可选任务关联，支持等待人工处理、解决、取消和过期。
- 人工解决接口只接受确认标志，不接收 OTP、密码、PIN、证书私钥或验证码内容；实际登录状态仍必须由执行器二次验证。
- TaskApproval 将任务置于 AwaitingApproval；只有 Owner/Admin 明确批准后才重新进入 Queued，拒绝则进入 Failed。
- CredentialReference 仅保存 Vault URI/引用元数据；凭据明文不进入数据库、日志或模型上下文。

## 可插拔 Provider 契约
- IAgentModelProvider：统一模型请求/响应接口。
- ISpeechToTextProvider / ITextToSpeechProvider：流式语音输入和语音输出接口。
- IAuthenticationChallengeProvider：短信、邮件、扫码、UKey/CA 等挑战处理器扩展点。
- IBrowserSessionExecutor：Observe / Act / Verify 浏览器执行器扩展点。
这些接口是扩展契约，不代表供应商已连接或真实执行器已实现。

## Agent 规划 API
- OpenAiCompatibleAgentProvider 支持标准 /v1/chat/completions 兼容服务，可连接本地 llama.cpp 等服务。
- Agent:BaseUrl 只允许 HTTPS 或本机回环 HTTP；API Key 通过环境变量 Agent__ApiKey 注入。
- POST /api/v1/agent/plan 只生成结构化计划，不调用工具、不登录系统、不提交数据；模型输出始终是不可信计划，执行前仍需策略校验和审批。
- 模型请求仅包含用户任务描述、企业/系统标识，不包含密码、OTP、PIN、私钥或 Vault 凭据内容。

## Playwright 执行边界
- Playwright 仅在 Browser:EnablePlaywright=true 且 Browser:AllowedHosts 非空时注册。
- 浏览器 Context 按 TenantId + TaskId 隔离；每次请求均通过精确 host allowlist，拒绝不在白名单的跳转和子资源。
- 普通 fill 禁止 password、PIN、OTP、验证码、secret、token、certificate 等敏感字段；这些认证必须由独立认证提供方或人工接管。
- submit、显式高风险动作和检测到的 submit 按钮必须有任务审批记录；审批通过后执行上下文才会带 Approved=true。
- 任务结束时关闭 Browser Context；截图以租户/任务路径保存在 artifacts 目录。
- 产物下载在同一个已打开文件句柄上验证文件大小与 SHA-256，再将该句柄交给 HTTP 响应，避免校验后按路径重新打开导致的替换窗口；不匹配或文件不可读时拒绝下载并记录完整性失败审计事件。
- 适配器接受 JSON actions 计划；模型生成的计划仍是不可信数据，不能绕过 allowlist、字段检查或审批。

## 实时任务状态
- Playwright 执行时由 Worker 注入租户/任务作用域的数据库 checkpoint sink；计划校验、动作开始/完成、观察和结果验证均追加顺序检查点。检查点仅持久化 SHA-256 摘要，不保存原始计划、表单值或页面观察内容。
- 检查点用于审计和故障定位，目前尚不等同于自动断点续跑：外部动作成功后、完成检查点落库前发生进程崩溃时，仍需适配器提供幂等键或人工核对，禁止盲目重放提交动作。
- TaskHub 仅从已验证 JWT 的 tenant_id 声明加入租户组，不接受客户端指定 group。
- Worker 状态变化推送 taskUpdated 事件；前端自动重连并刷新任务列表。
- SignalR 浏览器 WebSocket 使用 access_token 查询参数，JWT 只在 /hubs/tasks 路径读取；Nginx access log 使用 $uri 而非 $request，避免记录 query token，ASP.NET Hosting Diagnostics 请求日志降为 Warning。

## Windows UKey / CA 边界
- WindowsSmartCardCertificateProvider 只枚举 CurrentUser 证书摘要，并通过系统 RSA 私钥句柄签名，不读取或导出私钥。
- 签名必须关联已审批任务和当前租户的 WaitingForUser UKey/CA 挑战；challenge bytes 不写日志或审计字段。
- CSP/KSP 可触发厂商原生 PIN 提示框；PIN 不通过 HTTP API 传输，也不进入模型上下文。
- 当前仅支持 RSA/SHA-256/PKCS#1 v1.5；国密和厂商专用协议仍未实现。


## CORS origin configuration validation (implemented; cookie profile still open)

- Startup validates `Cors:Origins` as explicit serialized origins. Non-Development environments require HTTPS; Development may use HTTP loopback only.
- Wildcard origins, URL paths, user-info, query strings, fragments and trailing-slash values are rejected at startup. This is configuration hardening for the existing non-credentialed CORS policy; it does not enable credentials or provide CSRF protection.
- Cookie-authenticated browser endpoints are isolated in the separate refresh-cookie/antiforgery profile below; production acceptance remains gated on trusted-proxy configuration and the remaining security regression/deployment tests.

## Browser refresh-cookie security profile (same-origin client migration implemented; deployment acceptance incomplete)

The API now exposes a separate `/api/v1/browser-auth` backend profile with an antiforgery bootstrap, exact HTTPS Origin/Host checks, Secure/HttpOnly/SameSite=Strict `__Host-myairpa_refresh` cookie issuance, refresh-free response DTOs, rotation and logout clearing. The Vue client now uses the browser-auth route group, keeps Access JWT only in memory, and relies on the HttpOnly refresh cookie plus an in-memory antiforgery request token. The current server policy intentionally requires the request Host and Origin to resolve to the same configured HTTPS origin; deploy UI and API same-origin. Proxy-aware HTTPS forwarding and an explicit trusted-proxy allowlist are not configured, so production proxy deployment remains unaccepted.

- Keep the existing Bearer + JSON-body contract for native/service clients. The separate `/api/v1/browser-auth` route group now prevents browser requests from silently falling back to accepting a refresh token from JSON.
- Browser login/register must issue an opaque refresh token only as a cookie named `__Host-myairpa_refresh`; attributes are Secure, HttpOnly, Path=/, SameSite=Strict, with no Domain attribute. Cookie mode must fail closed unless the request is HTTPS (including correctly configured forwarded-proto handling behind a trusted proxy).
- Access tokens may be returned in the response body, but RefreshToken must be omitted entirely from browser JSON responses. Vue must keep Access JWT only in memory and use credentials: include for browser-auth requests.
- Implemented: anonymous antiforgery bootstrap issues the antiforgery cookie and returns only the request token. Browser login/register, refresh and logout validate the antiforgery header and enforce an exact configured same-origin HTTPS allowlist; missing Origin is rejected for cookie-auth mutation endpoints. Vue has migrated to these endpoints, with the Access JWT memory-only.
- Enable CORS credentials only for explicit HTTPS origins configured for the browser profile. Never combine AllowCredentials with wildcard origins. Do not use SameSite=None as a workaround.
- Refresh rotates the server-side token family and replaces the cookie atomically from the caller's perspective. Logout revokes the cookie token and clears the cookie with identical attributes even when the token is expired/unknown. Responses, logs, audit and telemetry must never contain the cookie value.
- Tests must prove cookie flags, no JSON refresh-token leakage, CSRF rejection for missing/invalid token and hostile Origin, successful rotation, replay family revocation, logout after access expiry, cross-origin credential policy, HTTPS fail-closed behavior and preservation of the legacy non-browser contract.
- Deployment must document trusted reverse-proxy forwarded-header configuration and ensure proxy logs redact Cookie, Set-Cookie and Authorization headers.

The backend endpoints and Vue client migration described above are implemented, but the P1 acceptance item remains open until trusted-proxy handling, replay/expired-access regression coverage, production proxy validation and a full green CI run are complete.
