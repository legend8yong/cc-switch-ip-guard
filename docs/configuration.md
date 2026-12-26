# 配置与排查

[返回项目首页](../README.md) · [默认配置](../config.json) · [独立模式模板](../examples/standalone.json)

## 如何选择域名

桌面端的「+ 添加域名」适合临时增删。需要复制到其他设备时，把固定清单写入 `config.json` 的 `domains`。程序会合并自动发现、配置清单和手动添加的域名，忽略大小写并去重。取消勾选优先于所有来源。

手动添加和勾选偏好保存在 `domains.json`。若一个域名来自多个来源，移除手动来源后可能仍在列表里。取消勾选即可停用。

| 设置 | 默认值 | 说明 |
| --- | --- | --- |
| `smartMode` | `true` | 以网卡 DNS 候选为基准。连续两轮明显更慢或不可用时接管，连续三轮恢复时释放。关闭后恢复旧版自动固定 |
| `ipv6` | `true` | 在有可用 IPv6 网卡地址时加入 AAAA 候选，并支持手动固定 IPv6 |
| `autoDiscover` | `true` | 读取 CC Switch 的供应商数据库、Claude Code 的设置文件和 Codex 的 config.toml。关闭后不再读取这些来源 |
| `domains` | `[]` | 仅填完整域名。示例为 `["api.example.com"]`，不含协议、端口或路径 |
| `skipDomains` | 见默认配置 | 排除指定后缀及其子域名，对三个来源都生效。程序也会过滤裸 IP、单标签名称、.local 和 .localhost |
| `intervalMs` / `fastRetryMs` | 10000 / 3000 | 常规探测间隔和无健康 IP 时的重试间隔，单位为毫秒 |
| `hysteresisMs` / `hysteresisRatio` | 60 / 0.35 | 当前 IP 健康时更换地址所需的最低绝对改善和相对改善 |
| `autoNetworkSwitch` | `true` | 切换网卡或网络后重新验证地址 |
| `dnsServers` / `extraDnsServers` | 空数组 / 两个公共 DNS | 两组地址均与当前网卡 DNS 合并。只用网卡 DNS 时将两组都设为空数组，并关闭下项 |
| `dohFallback` | `true` | 常规 DNS 无结果时向阿里 DNS 或 DNSPod 的公共 DoH 服务查询 |
| `apiDiagnostics` / `proxyDiagnostics` | `true` / `true` | 执行不携带 API 密钥的 HTTPS GET，并在检测到可用本机代理时对照测试 |
| `apiPath` / `apiPaths` | `/v1/models` / `{}` | 全局路径和逐域名覆盖值。仅使用允许读取的路径，不填令牌、查询串或完整网址 |

桌面设置保存后即时生效。直接修改文件时请先从托盘完全退出，使用 UTF-8 和标准 JSON 保存，再重新启动。安装到 Program Files 时可能需要管理员权限。桌面端连接本机 17891 端口，请保留默认值。

## 检查自有服务的健康接口

将下面字段合并到配置文件。替换示例域名，确认对应路径支持无凭据的 GET。HTTP 状态仅用于诊断，地址选择仍取决于 TLS 检测。

```json
{
  "autoDiscover": false,
  "domains": ["api.example.com", "status.example.org"],
  "extraDnsServers": [],
  "dohFallback": false,
  "apiDiagnostics": true,
  "proxyDiagnostics": false,
  "apiPath": "/health",
  "apiPaths": { "status.example.org": "/ready" }
}
```

## 排查问题

| 现象 | 建议 |
| --- | --- |
| 列表为空 | 检查域名拼写和排除列表。只用独立模式时手动添加，或在 domains 中指定 |
| 有候选但未写入 | 若显示“使用系统解析”，说明智能模式暂时无需接管。其他情况检查管理员权限、同名 hosts 记录以及是否有其他程序正在管理它。遇到区块标记损坏时，备份 hosts 后再人工核对 |
| 没有健康 IP | 检查网络登录状态、DNS 和 TLS 证书。仅有代理可用时，直连检测可能全部失败 |
| 401、403 或 404 | 检查是否需要认证或使用其他路径。无需在此工具中填写 API 密钥 |
| 不希望进行额外 HTTP 请求 | 在设置里关闭 API 响应检测。DNS 和 TLS 检测会继续 |

`guard.log` 和 `guard-state.json` 可能包含域名、IP、网络标识、提供商名称和本地路径。不要直接上传。关闭自动发现不会删除已保存的历史记录。处理内部域名之前，请先确认网卡 DNS 设置和公共 DNS 选项符合所在网络的要求。
