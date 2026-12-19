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
