# 免登录反馈配置

官方客户端从 v4.6.0 起已接入免登录文字反馈。普通用户无需配置 Render 或 GitHub 令牌。图片和视频请通过自己的 GitHub 账号或电子邮件提交。

## 维护者自托管

官方服务使用 Render 的免费 Web Service，手动部署。令牌由关联环境组提供。服务自身的 HUB_MANAGED_TLS 保持为 1，令牌仅放在 HUB_ISSUE_TOKEN 或 GITHUB_TOKEN 中。以下步骤适用于另行部署。

1. [创建细粒度令牌](https://github.com/settings/personal-access-tokens/new)。Resource owner 选 `meaning-infinite`，Only select repositories 只选 `COMSOL-Control-Hub`。Repository permissions 中只添加 [Issues → Read and write](https://docs.github.com/en/rest/issues/issues#create-an-issue)，保留必选的 Metadata 只读。设有效期，到期前轮换。
2. [在 Render 部署](https://render.com/deploy?repo=https://github.com/meaning-infinite/COMSOL-Control-Hub)。检查来源为本仓库 master、服务名和套餐。仅在 Render 的 `HUB_ISSUE_TOKEN` 密钥输入框粘贴令牌。勿发到聊天、Issue、客户端、代码或日志。模板关闭自动部署，后续服务端更新请先审查变更。
3. 部署成功后打开服务地址加 `/healthz`，应返回 `ok`。再访问 `/readyz`，已注入令牌时返回 `configured`，缺少令牌时返回 HTTP 503，禁止转发。这两个检查都不发帖，也无法验证 Issues 写权限。
4. 在测试电脑的 PowerShell 中将下方地址换成实际域名，运行后重启中台。

```powershell
[Environment]::SetEnvironmentVariable('COMSOL_HUB_FEEDBACK_URL', 'https://你的服务域名/issues', 'User')
```

5. 打开「反馈」，确认能看到「免登录提交」。如需验证写权限，提交一次标明测试的无敏感信息正文，在仓库核对返回的 Issue 编号。此操作会以维护者名义公开发帖。使用免费实例时首次请求可能因休眠超时，重试前请检查仓库是否已收到。
6. 分发自有客户端时只把公开的 HTTPS 地址（含 `/issues`）填入 `driver/StudioFeedback.cs` 的 `PublishedEndpoint` 并发版。环境变量可覆盖默认值。停用服务时先吊销令牌。

## 维护

只接收文字。每个服务进程每小时最多转发 30 条，同一连接来源地址最多 3 条。反向代理可能使多个用户共享限额。公开地址可能被滥用，请监控 Issue 与服务用量。令牌只限单仓库，仍可管理该仓库的议题。

自托管可使用 Node.js 22 或更高版本。设置 `HUB_TLS_KEY`、`HUB_TLS_CERT` 为私钥和完整证书链的路径，通过服务的密钥管理器注入 `HUB_ISSUE_TOKEN`。托管平台也可将专用于反馈的仓库令牌作为服务端环境变量 `GITHUB_TOKEN` 注入，程序优先读取 `HUB_ISSUE_TOKEN`。执行 `node feedback/server.mjs`，默认 HTTPS 端口 8443。使用 `node feedback/server.test.mjs` 运行离线测试。
