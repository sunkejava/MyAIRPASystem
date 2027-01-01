# MyAIRPASystem

面向企业的多租户 AI + RPA 自动化平台，采用 .NET 10 + Vue 3。

## 目标能力
- 租户 -> 企业 -> 自动化系统三级管理
- 文本/语音派单、任务审批、任务状态跟踪
- Agent 规划与工具注册、模型供应商可插拔
- Playwright / Windows UIA / OCR / USB Key 等执行扩展
- 登录、表单申报、查询、报表下载
- 短信、邮箱、验证码、扫码、UKey/CA 与人工接管认证流程
- TraceId、审计、RBAC 和租户隔离

## 本地启动

### Backend
先配置 JWT 签名密钥（至少 32 字节，不要提交到 Git）：

PowerShell:
```powershell
$env:Jwt__SigningKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
```

然后执行：
```powershell
cd src/backend
dotnet restore
dotnet run --project MyAIRPASystem.Api
```

注册接口 POST /api/v1/auth/register 会创建独立租户及其首个 Owner；按来源 IP 限制注册频率
```json
{ "tenantName": "示例租户", "email": "owner@example.com", "password": "至少12位的强密码", "displayName": "系统所有者" }
```

后续登录：POST /api/v1/auth/login，请求体为 JSON：{ "email": "...", "password": "..." }。除 /health、注册和登录外，API 均要求 Bearer Token。企业、系统、任务数据的租户边界来自已验证 JWT，不接受客户端指定 TenantId。Owner/Admin 可通过 /api/v1/users 管理本租户用户。

### Frontend
```bash
cd src/frontend
npm install
npm run dev
```

开发环境由 Vite 将 /api 与 /health 代理到 http://127.0.0.1:5000；生产环境使用同源 API 路径，可通过 VITE_API_BASE_URL 覆盖。

## 当前实现边界
仓库按 P1-P7 路线持续交付。任务目前仍处于入队/运行时建设阶段；未配置的短信、CA/UKey、语音和模型服务不会被假报为已连接。SQLite 启动时执行兼容性幂等升级；生产部署应使用受控密钥、正式迁移流程、TLS、备份和外部密钥管理。

## 安全原则
不绕过 MFA、验证码或 CA 安全控制。密码使用 PBKDF2 哈希；JWT 签名密钥必须通过环境变量或密钥管理服务注入。日志不得记录密码、验证码、私钥或完整令牌。租户 Owner/Admin 可在本租户内创建 Admin、Operator、Viewer 用户；登录和注册接口均启用 IP 速率限制。

## 当前可用的工作流接口

除认证接口外，以下接口均需要 Bearer Token，且只允许访问当前 Token 所属租户的数据：

| 接口 | 用途 | 权限 |
|---|---|---|
| GET/POST /api/v1/auth-challenges | 查看/创建短信、扫码、验证码、UKey/CA 等人工接管挑战 | 登录 / Operator+ |
| POST /api/v1/auth-challenges/{id}/resolve | 人工确认已完成外部认证；不接收 OTP、PIN 或密码 | Operator+ |
| POST /api/v1/auth-challenges/{id}/cancel | 取消待处理认证挑战 | Operator+ |
| POST /api/v1/tasks/{id}/approvals | 为任务申请人工审批 | Operator+ |
| GET /api/v1/approvals | 查询当前租户审批记录 | 登录 |
| POST /api/v1/approvals/{id}/decision | 批准/拒绝任务；申请人不能审批自己的申请 | Owner/Admin |
| POST /api/v1/tasks/{id}/cancel | 取消尚未运行的任务 | Operator+ |
| POST /api/v1/tasks/{id}/retry | 重置失败任务并重新入队 | Operator+ |
| GET/POST /api/v1/credential-references | 管理外部 Vault 凭据引用元数据 | 查询登录 / 写入 Owner/Admin |
| GET /api/v1/audit?take=50&action=user.create&resourceType=User&fromUtc=...&toUtc=... | 按动作、资源类型和 UTC 时间范围查询审计记录；只返回当前租户数据 | Owner/Admin |

认证挑战“人工确认”仅记录用户确认，不代表浏览器会话已经验证成功；执行器仍必须验证目标系统会话。凭据引用接口只保存 Vault URI/引用元数据，不负责创建 Vault，也不会保存或返回秘密值。

## 自动化运行时状态

- Worker 使用数据库条件更新领取任务，具有 5 分钟执行租约。
- 异常重试采用指数退避，默认最多 3 次；Worker 崩溃后通过过期租约恢复任务。
- 失败任务可由有权限的用户手动重试；Queued、WaitingForConfiguration、AwaitingApproval、WaitingForHuman 状态可直接取消。运行中的任务使用持久化取消请求，由 Worker 轮询并传递 CancellationToken 给适配器；双 Worker 集成测试验证同一任务只会被一个执行器领取。
- 默认不注册真实企业系统执行器。只有显式启用 Automation:EnableDryRun 才会注册无外部副作用的 dry-run 适配器。

## CI 与测试

    dotnet build src/backend/MyAIRPASystem.sln --configuration Release
    dotnet test src/backend/MyAIRPASystem.sln --configuration Release
    cd src/frontend && npm install && npm run build

GitHub Actions 会执行后端构建、单元/集成测试和前端 TypeScript/Vite 构建。

## AI 任务规划（可选）

可配置 OpenAI-compatible 模型服务（本地 llama.cpp 或兼容 API）：

PowerShell:
    $env:Agent__BaseUrl = "http://127.0.0.1:PORT/v1"
    $env:Agent__Model = "your-local-model"
    # 如果服务要求认证，再设置 Agent__ApiKey；不要写入 appsettings.json 或提交到 Git。

POST /api/v1/agent/plan 接收 CompanyId、可选 SystemId 和 Instruction，只返回结构化执行计划，不会自动执行任何步骤。创建高风险任务时，POST /api/v1/tasks 可设置 requiresApproval=true，使任务在 AwaitingApproval 状态等待审批；Playwright 适配器也会在检测到 submit/high-risk 动作时自动挂起并创建审批。远程模型地址必须使用 HTTPS；HTTP 仅允许本机回环地址。模型输出是不可信数据，后续执行前仍须做能力校验、审批和人工认证。

## 浏览器语音输入与播报（可选）

配置 OpenAI-compatible 音频服务：

PowerShell:
    $env:Speech__BaseUrl = "http://127.0.0.1:PORT/v1"
    $env:Speech__SttModel = "whisper-1"
    $env:Speech__TtsModel = "tts-1"
    $env:Speech__ApiKey = "仅在服务需要认证时设置"

前端语音输入通过浏览器麦克风录制 WebM 音频并调用 POST /api/v1/voice/transcriptions；识别文本只填入任务输入框，不会自动派发。朗读按钮调用 POST /api/v1/voice/speech。音频不持久化，上传大小上限 20 MB；生产环境应通过 HTTPS 提供远程服务。

## Docker Compose 部署

1. 复制环境模板并生成独立 JWT 签名密钥：

       cp .env.example .env
       openssl rand -base64 48

   将生成值填入 .env 的 JWT_SIGNING_KEY。不要将 .env 提交到 Git。
2. 构建并启动：

       docker compose up --build -d
3. 浏览器访问 http://localhost:8080；健康状态可通过 /health/live 和 /health/ready 检查。
4. 查看日志和停止服务：

       docker compose logs -f
       docker compose down

SQLite 数据库和自动化产物分别保存在 Docker named volumes。默认仅暴露前端端口；后端由容器网络内部访问。生产环境应在入口反向代理配置 TLS、访问控制、备份和日志保留策略。当前 Compose 部署默认使用 SQLite，尚未提供 PostgreSQL/MySQL 生产切换配置。

## Playwright 企业系统适配器（显式启用）

Playwright 适配器默认关闭。Windows 本机部署时：

1. 构建后安装 Chromium：

       pwsh src/backend/MyAIRPASystem.Api/bin/Release/net10.0/playwright.ps1 install chromium

2. 配置环境变量，显式开启并填写精确域名白名单：

       $env:Browser__EnablePlaywright = "true"
       $env:Browser__AllowedHosts__0 = "portal.example.com"

3. 在企业系统配置中将 AdapterKey 设置为 playwright。

任务 Instruction 必须是 Agent 规划器输出的 JSON actions 结构。页面请求会被限制到 AllowedHosts；密码、PIN、OTP、验证码、私钥等敏感字段禁止通过普通 fill 动作填写。submit、风险等级 high 的动作会自动进入 AwaitingApproval，申请人不能批准自己的任务。Playwright 浏览器会话按租户/任务隔离，任务结束后关闭。

Docker Compose 默认不启用 Playwright，也不预装浏览器二进制；需要浏览器执行时应在已安装 Chromium 的专用 Worker 主机启用，或单独构建带浏览器依赖的 Worker 镜像。

## 实时任务状态
任务状态通过租户隔离的 SignalR Hub 推送到已登录前端；连接失败时仍可使用手动刷新。WebSocket 认证使用短期 JWT，请勿在自定义代理或访问日志中记录 access_token 查询参数。

## Windows UKey / CA 证书访问（受限能力）

在安装了厂商 CSP/KSP 驱动、并以交互式 Windows 用户运行 API/Worker 的主机上，可通过 Windows CurrentUser 证书存储访问带私钥的证书：

- GET /api/v1/smartcards/certificates 仅返回证书摘要，不导出证书私钥。
- POST /api/v1/smartcards/sign 仅允许对已审批任务中处于 WaitingForUser 的 UKey/CA 挑战签名；挑战长度限制 4096 字节。
- RSA 私钥操作交由 Windows CSP/KSP 完成，硬件令牌可显示厂商原生 PIN 提示框；应用不接收、不保存、不记录 PIN。
- Linux/Docker 默认返回 503，不会模拟或绕过硬件认证。

当前实现覆盖 Windows 证书枚举和 RSA 挑战签名；具体厂商驱动兼容性、国密算法、证书链校验及业务系统签名协议仍需按目标 UKey/CA 厂商验证。

## Windows 桌面 UI Automation（可选）

Windows 构建会按条件引入 FlaUI UIA3；Linux/Docker 构建不会携带 Windows UIA 依赖。以交互式 Windows 用户运行 API/Worker，配置：

    $env:Desktop__EnableUIA = "true"
    $env:Desktop__AllowedProcessNames__0 = "notepad"
    $env:Desktop__AllowedProcessPaths__0 = "C:\Windows\System32\notepad.exe"

在企业系统配置中选择 AdapterKey=windows-uia。执行计划需要指定 processName、AutomationId/Name 目标和 actions。执行器同时校验进程名、唯一运行实例和可执行文件绝对路径，只附加到白名单中已经运行的进程，不会自行启动任意程序；密码类字段禁止普通填充，高风险操作必须审批。Windows 服务若运行在 Session 0，通常无法操作用户桌面，请使用交互式 Worker 会话。

数据库升级和回滚约束见 [docs/DATABASE-MIGRATIONS.md](docs/DATABASE-MIGRATIONS.md)。当前只支持 SQLite 的幂等增量升级；上线前必须备份，暂不支持 PostgreSQL/MySQL。


## SQLite backup and restore

Use scripts/sqlite_backup.py for online-consistent SQLite backups. It uses the SQLite backup API (safe while the database is active), verifies the snapshot with PRAGMA integrity_check, applies local retention, and supports guarded restore with an automatic pre-restore copy. See docs/BACKUP-RESTORE.md. Back up the artifacts volume separately; the database backup does not include screenshots or downloaded reports.

## SQLite 备份与恢复

Docker Compose 部署可在仓库根目录执行 `bash scripts/backup-sqlite.sh` 生成在线一致性备份并输出 SHA-256；恢复执行 `bash scripts/restore-sqlite.sh backups/备份文件.db`，脚本会停止后端、检查 SQLite `integrity_check`，并要求输入 `RESTORE` 才替换数据库。Windows 可在 Git Bash 或 WSL 中运行。正式上线前仍需定期演练恢复并将备份复制到独立存储。


## 企业系统适配器配置

Owner/Admin 可调用 `PUT /api/v1/systems/{systemId}/configuration` 为企业系统设置非敏感 JSON 配置；系统配置会随执行上下文传递给适配器。配置中的常见密码、Token、PIN、OTP、Cookie、私钥等字段会被拒绝。凭据必须保存在外部 Vault，并通过同租户/企业的 credentialReferenceId 引用。字段约束和 SDK 说明见 [docs/ADAPTER-SDK.md](docs/ADAPTER-SDK.md)。

如果直接管理宿主机上的 SQLite 文件，也可使用 `python scripts/sqlite_backup.py backup --database <db-file> --output-dir backups --keep-days 30`、`verify --backup-file <backup-file>` 和 `restore --backup-file <backup-file> --database <db-file> --force`。恢复会先保留原数据库快照；Docker 命名卷部署优先使用上面的 Compose 包装脚本。


## 任务取消

已创建但尚未运行的任务可通过 POST /api/v1/tasks/{taskId}/cancel 取消；运行中的任务会记录取消请求，Worker 每秒轮询并向适配器传递取消令牌。实际停止速度取决于适配器是否正确响应 CancellationToken。任务取消按租户隔离并写入审计日志。


## CORS 来源配置

`Cors:Origins` 必须配置为精确来源（scheme + host + optional port），不得包含路径、用户名/密码、查询、片段或末尾斜杠。非 Development 环境只接受 HTTPS；Development 环境允许 HTTP loopback（例如 `http://localhost:5173`）。通配符和空白来源列表会导致应用启动失败。当前默认 CORS 不启用 credentials。另有独立 `/api/v1/browser-auth` 后端接口，配置 `BrowserAuth:Origins` 精确 HTTPS 来源后可启用 HttpOnly Refresh Cookie + Antiforgery；Vue 已迁移到该浏览器专用接口：Access Token 仅保存在内存，Refresh Token 由 HttpOnly Cookie 管理，并通过 Antiforgery Request Token 保护变更请求。当前部署要求前端与 API 同源且通过 HTTPS；尚未配置可信反向代理转发策略，也未完成跨浏览器/生产代理验收，因此不能宣称生产部署验收完成。

## Refresh Token 安全机制

注册和登录返回短期 Access Token 与不透明 Refresh Token。Refresh Token 仅以 SHA-256 哈希保存，刷新时单次轮换；检测到旧 Token 重放只会撤销该设备会话族的 Refresh Token。退出接口 POST /api/v1/auth/logout 只需提交当前 Refresh Token，因此即使 Access JWT 已过期也能撤销 Refresh Token 会话；如果同时提供仍有效的 Access JWT，服务端还会立即按 jti 撤销该 JWT。


Refresh Token 默认有效期为 30 天，可通过 RefreshToken:ExpiresDays 配置（服务端限制为 1–90 天）。每次刷新会轮换当前会话族的 Token；旧 Token 被重放时只撤销该会话族，不影响同一用户的其他设备会话。所有 Refresh Token 生命周期事件均写入审计日志，日志不记录 Token 原文。


Access JWT 的 jti 会在服务端签发时生成。退出登录时，服务端将当前 JWT 的 jti 写入撤销表，后续请求在认证阶段会被拒绝；撤销记录只保存 token 标识、用户/租户归属和过期时间，不保存 JWT 原文。


## 任务执行检查点

每次 Worker 执行会追加带序号的阶段检查点（开始、配置等待、适配器不可用、取消、重试或适配器结果）。检查点只保存阶段、状态和可选结果摘要 SHA-256，不复制原始指令、凭据或响应内容。可通过 GET /api/v1/tasks/{taskId}/checkpoints 查看当前租户任务的执行历史；该能力是可审计的生命周期记录，完整 Observe/Plan/Act/Verify 中间态恢复仍在开发中。


Worker lease safety now uses a unique LeaseId per atomic task claim. Heartbeats and completion checks are conditional on the same lease ID, so a delayed/stale worker cannot renew or overwrite a task that has been reclaimed by another worker. The SQLite upgrade adds LeaseId to existing task tables.


## 执行产物

Worker 会从适配器结果中的受控证据引用登记截图等产物元数据。产物存储在配置的 Browser:ArtifactsPath 下的 tenant/task 隔离目录；API 提供 GET /api/v1/tasks/{taskId}/artifacts 列表和 GET /api/v1/tasks/{taskId}/artifacts/{artifactId} 下载。登记时校验租户/任务目录前缀、扩展名、路径边界和文件大小，并保存 SHA-256；每次下载均对实际打开的同一文件句柄重新校验长度与 SHA-256，校验失败返回冲突并写入审计事件；数据库不存储文件内容。当前还未实现产物保留期限、自动清理和外部对象存储。


产物默认保留 90 天，可通过 Automation:ArtifactRetentionDays 调整（允许 7–3650 天）。后台清理任务按批次删除过期文件及对应元数据；无法安全解析的路径不会被用于文件删除。


## JWT 签名密钥管理

生产环境不要把 Jwt:SigningKey 写入 appsettings.json 或代码仓库。可使用部署平台注入的秘密配置，或挂载 Docker/Kubernetes Secret 文件并设置 MYAIRPA_JWT_SIGNING_KEY_FILE（或 Jwt:SigningKeyFile）。密钥至少 32 UTF-8 字节。支持 Jwt:SigningKeys:{keyId} 多密钥重叠验证和 Jwt:ActiveKeyId 指定当前签发密钥；轮换时先同时部署新旧密钥并将 ActiveKeyId 指向新密钥，等待最长 Access JWT 有效期后再移除旧密钥。服务不会输出密钥内容。


## 适配器凭据解析

适配器执行上下文提供可选 ICredentialResolver。解析时必须使用服务端上下文中的 TenantId/CompanyId/SystemId 和 CredentialReferenceId；凭据值仅以可释放的 SecretValue 返回，禁止写日志、结果 JSON 或任务检查点。内置 environment（env://变量名）和 mounted-file（file:///相对路径，根目录 Secrets:MountedFilesRoot，默认 /run/secrets）提供方；云端 Vault URI 目前仅支持保存引用元数据，必须安装相应 provider 后才能实际解析。


### HashiCorp Vault KV v2

已内置 HashiCorp Vault KV v2 provider。配置 `Secrets:HashicorpVault:Address`（生产必须 HTTPS）、`TokenEnvironmentVariable`（默认 `VAULT_TOKEN`）或 `TokenFile`，可选配置 Namespace。凭据引用示例：`VaultProvider=hashicorp-vault`，`SecretReference=vault://secret/tenant/company/portal/password`。服务端仅读取指定字段，限制响应大小为 1 MiB，并且不会记录 Vault Token。


## Agent 计划持久化与审批

`POST /api/v1/agent/plan` 会校验模型输出的结构化 JSON、动作风险、Windows 进程白名单和敏感字段，并将计划保存 24 小时。可通过 `GET /api/v1/agent/plans` 与 `GET /api/v1/agent/plans/{planId}` 查看。`POST /api/v1/agent/plans/{planId}/tasks` 将计划转换为 `AwaitingApproval` 任务并创建待审批记录；不会自动执行。必须由有权限的人员显式审批后，Worker 才能领取任务。


## Agent 模型主备路由

可配置主模型 `Agent:BaseUrl` / `Agent:Model`，以及备用模型 `Agent:Fallback:BaseUrl` / `Agent:Fallback:Model`。`Agent:ProviderOrder` 控制尝试顺序；网络错误、超时和无效响应会触发 30 秒 provider 冷却并切换到下一个已配置提供方。`GET /api/v1/agent/providers`（Owner/Admin/Operator）返回配置状态与冷却状态，不暴露 URL、API Key 或其他秘密。当前健康状态是配置/失败冷却状态，主动模型健康探测和预热仍未完成。


## Refresh Token 会话管理

已登录用户可调用 `GET /api/v1/auth/sessions` 查看自己的 Refresh Token 会话族（仅返回创建/轮换时间、过期时间、最近 IP 和有效状态，不返回 Token 或哈希）；调用 `POST /api/v1/auth/sessions/{familyId}/revoke` 可撤销指定设备会话族。撤销操作仅作用于当前用户，且写入审计事件。新签发的 Access JWT 带有会话族 `sid`，撤销会话族后该会话的 Access JWT 也会在下一次请求验证时立即失效；用户被禁用或角色发生变化时，旧 Access JWT 同样会被拒绝，且角色/启用状态发生变化时会在同一事务中撤销该成员的全部有效 Refresh Token 会话。部署前签发、尚未包含 `sid` 的旧 JWT 不受会话族撤销检查影响，但仍受自身过期时间和 jti 撤销机制约束。


### Browser authentication (same-origin HTTPS client flow; deployment hardening still open)

The opt-in backend profile uses `BrowserAuth:Origins` as an exact HTTPS origin allowlist, for example:

```powershell
$env:BrowserAuth__Origins__0 = "https://app.example.com"
```

The browser client must first call `GET /api/v1/browser-auth/antiforgery`, then send the returned request token in `X-CSRF-TOKEN` and the exact `Origin` header on browser-auth POST requests. Refresh credentials are issued only as the `__Host-myairpa_refresh` Secure/HttpOnly/SameSite=Strict/Path=/ cookie; the browser response DTO excludes RefreshToken. The legacy `/api/v1/auth` JSON/Bearer endpoints remain for native/service clients.

This backend profile currently requires the API to observe HTTPS directly. Trusted reverse-proxy forwarded-header configuration, complete hostile-origin/replay/expiry tests, and Vue migration to in-memory access tokens plus `credentials: include` remain outstanding. Do not enable it as the production browser flow until those items and all CI jobs pass.
