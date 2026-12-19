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

默认前端 API 地址为 http://localhost:5000，可通过 VITE_API_BASE_URL 覆盖。

## 当前实现边界
仓库按 P1-P7 路线持续交付。任务目前仍处于入队/运行时建设阶段；未配置的短信、CA/UKey、语音和模型服务不会被假报为已连接。SQLite 启动时执行兼容性幂等升级；生产部署应使用受控密钥、正式迁移流程、TLS、备份和外部密钥管理。

## 安全原则
不绕过 MFA、验证码或 CA 安全控制。密码使用 PBKDF2 哈希；JWT 签名密钥必须通过环境变量或密钥管理服务注入。日志不得记录密码、验证码、私钥或完整令牌。租户 Owner/Admin 可在本租户内创建 Admin、Operator、Viewer 用户；登录和注册接口均启用 IP 速率限制。
