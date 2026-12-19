# MyAIRPASystem

面向企业的多租户 AI + RPA 自动化平台。当前仓库为可运行的 MVP 起始骨架，采用 .NET 10 + Vue 3。

## 目标能力
- 租户 -> 企业 -> 自动化系统（A/B/C）三级管理模型
- 语音/文本派单、任务确认、任务状态跟踪
- Agent 规划与工具注册接口（模型供应商可插拔）
- Playwright / Windows UIA / OCR / USB Key 等执行适配器扩展点
- 登录、表单申报、查询、报表下载等任务类型
- 短信、邮箱、图片验证码、滑块、扫码、UKey/CA、人工接管等认证挑战扩展点
- 审计事件、TraceId、截图/附件引用
- RBAC 与租户边界

## 仓库结构
- `src/backend`: .NET 10 Web API，模块化分层
- `src/frontend`: Vue 3 + TypeScript + Vite
- `docs`: 架构、领域模型、安全及扩展指南

## 本地启动
### Backend
```bash
cd src/backend
dotnet restore
dotnet run --project MyAIRPASystem.Api
```
默认监听地址由 ASP.NET Core 输出；Swagger 在开发环境启用。

### Frontend
```bash
cd src/frontend
npm install
npm run dev
```

## 安全原则
认证挑战采用合规的用户授权/人工接管流程，不绕过 MFA、验证码或 CA 安全控制。敏感凭据必须使用密钥管理服务加密保存，日志不得记录密码、验证码、私钥或完整令牌。生产环境须配置真实身份认证、持久化数据库、队列和密钥管理服务。
