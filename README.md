# HTTPS 域名选路助手

**HTTPS Host Selector** 是独立开发的 Windows 工具，与 CC Switch 项目、Anthropic 和 OpenAI 没有隶属或赞助关系，也未获其官方背书。文中的第三方名称仅用于说明兼容性。

> **仅限非商业使用，禁止商用。** 允许个人非商业使用、学习和研究。企业内部业务、商业产品集成和收费服务均不在授权范围内。详见[非商业使用许可](LICENSE.txt)。

Windows 上的 HTTPS 域名监控工具。支持 IPv4 和 IPv6，默认由系统解析。只有连续检测到明显更好的线路，或系统候选持续不可用且存在健康替代地址时，才自动写入本机 `hosts`。换网后重新检测，当前地址失效时自动切换。

**[下载最新版](https://github.com/legend8yong/https-host-selector/releases/latest)** · [配置说明](docs/configuration.md) · [版本记录](CHANGELOG.md) · [参与开发](CONTRIBUTING.md) · [English](README.en.md)

![Windows 桌面界面示例。左侧选择域名，右侧显示当前 IP、握手耗时和候选地址](docs/desktop.png)

*界面使用示例域名和模拟数据。绿色行标出已固定地址。“系统候选”来自网卡 DNS，供选路时比较。点击 IPv4 或 IPv6 只会筛选列表，不会更改网络配置。*

## 开始使用

在 [Releases](https://github.com/legend8yong/https-host-selector/releases/latest) 的 **Assets** 中选一个文件。面向 Windows 10/11 x64，已包含运行时，无需安装 Node.js。修改系统 `hosts` 需要管理员权限。

| 下载文件 | 适用场景 | 第一步 |
| --- | --- | --- |
| `HTTPSHostSelector-Setup-*.exe` | 长期使用 | 运行安装程序，选择安装目录和自启选项 |
| `HTTPSHostSelector-*-portable.zip` | 先试用，或在首次运行前配置域名 | 解压至独立目录，双击 `CCSwitchIpGuard.exe` |
| `SHA256SUMS.txt` | 核对下载是否完整 | 在 PowerShell 运行 `Get-FileHash .\文件名 -Algorithm SHA256`，对比对应行 |

**首次启动前请留意**，默认会从 CC Switch、Claude Code 和 Codex 的本地配置中发现域名，符合条件的域名会自动启用。默认会使用系统及公共 DNS，并向目标发起不带 API 密钥的 HTTPS 检测。只想监控指定服务时，建议先按下方方法配置便携版。

1. 打开主窗口，点击 **+ 添加域名**，输入自己的 HTTPS 域名。无需安装 CC Switch。
2. 在左侧勾选需要监控的域名，点击 **立即检测**。右侧显示“已写入 HOSTS”表示映射已生效。手工维护的同名映射优先，程序会跳过冲突域名。
3. 想固定某个可用地址时点击 **设为固定**，需要自动切换时点击 **恢复自动选路**。取消勾选会移除程序为该域名写入的映射。

## 只监控自己的服务

解压便携版后，在第一次启动前编辑同目录的 `config.json`。下面是可单独使用的最小配置。将示例域名换成你管理的服务，保留数组引号。也可以直接使用[空白模板](examples/standalone.json)，启动后手动添加。

```json
{
  "autoDiscover": false,
  "domains": ["api.example.com", "status.example.org"],
  "extraDnsServers": [],
  "dohFallback": false,
  "apiDiagnostics": false
}
```

这套配置仅使用系统网卡的 DNS 服务器查询候选地址，保留 TLS 检测，关闭额外的 HTTP 请求。已手动添加的域名仍会保留。运行中也可在 **设置** 关闭自动发现。编辑文件后请从托盘选择 **完全退出** 并重新启动。

## 智能接管与 IPv6

在 **设置** 中可以分别切换 **智能接管** 和 **启用 IPv6 候选地址**。两项默认开启。关闭智能接管后，恢复旧版自动固定行为。手动固定始终优先。

- **系统解析**。直接向网卡 DNS 查询，绕过本程序的 hosts 条目，取本轮健康地址中综合耗时最低的作为基准。它是估算值，应用实际使用的地址可能不同。
- **智能接管**。连续两轮满足改善阈值，或网卡 DNS 无结果、所有系统地址握手失败持续两轮，并且有其他健康候选，才自动固定。连续三轮不再需要接管时清除映射。没有健康候选时立即清除。外部手工记录优先。
- **双栈选路**。检测到非回环、非链路本地的 IPv6 地址时，查询 AAAA 记录并验证 TLS。IPv4 与 IPv6 参与同一评分，每个域名最多写入一个地址。若特定客户端只支持 IPv4，可关闭 IPv6 候选。关闭后不会改变 Windows 的 IPv6 设置。

## 地址是怎么选的

- 通过 DNS 获取 A 和 AAAA 记录。逐个执行 TLS 握手，校验证书与域名，综合最近的延迟、波动和失败情况排序。
- 当前地址健康时，新地址的综合耗时默认需同时改善至少 60 毫秒和 35% 才切换。没有可用地址时移除程序写入的映射。
- 可选的 HTTP 诊断默认请求 `/v1/models`。普通站点可以关闭诊断，或[配置只读健康检查路径](docs/configuration.md)。HTTP 401 表示需要认证，不会直接触发切换。
- 支持 IPv4 和 IPv6 的 TLS 服务。使用远端 DNS 的代理可能忽略本机 `hosts`。网络必须能直连目标才能选出可用地址。

## 暂停、升级与卸载

从 v1.8.1 升级时请选择原安装目录。为兼容旧版，程序文件、安装目录、计划任务和 hosts 标记保留原有内部名称。旧桌面快捷方式仍可使用。

| 想做什么 | 操作 |
| --- | --- |
| 暂时停止探测 | 托盘菜单选 **暂停守护**，保留当前映射。关闭窗口只会隐藏到托盘 |
| 恢复系统解析 | 托盘菜单选 **完全退出**。清理程序标记的区块，保留配置和自启设置 |
| 升级 | 安装版覆盖安装会保留配置。便携版先完全退出，再将旧的 `config.json` 和 `domains.json` 复制到新版目录 |
| 卸载 | 安装版用 Windows“已安装的应用”。便携版先关闭自启并完全退出，若运行过 `install.ps1`，再以管理员身份运行 `uninstall.ps1`，最后移除便携目录 |

程序在安装目录保存域名偏好、网络状态和日志。诊断面板只监听本机 `127.0.0.1:17891`。反馈问题时请先隐藏域名、IP、代理地址及用户名。详见[隐私与问题排查](docs/configuration.md#排查问题)。

## 本地开发

在 Windows x64 上准备 Node.js 24、npm、Windows PowerShell 和 .NET Framework 4.x 编译器。在仓库根目录运行以下命令。测试不需要管理员权限，也不会改写系统 `hosts`。

```powershell
node network.test.js
.\build-release.ps1
```

构建结果位于 `dist\`。请查看[贡献指南](CONTRIBUTING.md)了解测试范围和发布检查。

## 许可

本项目公开源码，采用[非商业使用许可](LICENSE.txt)。可为非商业目的修改、在 GitHub 上 Fork 和提交改进。复制和修改时须保留版权声明与完整许可，修改时请标明改动。第三方组件沿用各自的许可，详见 [Node.js 许可及依赖声明](LICENSE-Node.txt)。
