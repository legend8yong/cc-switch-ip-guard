# 参与开发

欢迎通过 [Issues](https://github.com/legend8yong/https-host-selector/issues) 描述问题或提出需求。请提供 Windows 版本、项目版本、安装方式和可复现步骤。用示例域名替换真实服务，不要提交密钥、数据库、原始日志或个人配置。本项目仅限非商业使用。提交代码前请阅读[非商业使用许可](LICENSE.txt)，并确认你有权按照该许可提供改动。

## 在 Windows 上验证

准备 x64 版 Node.js 24.18.0、npm、Windows PowerShell 5.1 和 .NET Framework 4.x 的 csc.exe。默认测试用模拟文件系统及网络结果验证守护逻辑，不修改系统 hosts。

```powershell
node --check guard.js
node network.test.js
.\build-release.ps1
```

需要实测时，使用 `node network.test.js --live <域名>`，将占位符替换为你有权测试的真实域名。此选项会执行 DNS、TLS 和 HTTP 检测。请勿将联网目标写进测试源码。

## 代码位置

| 位置 | 功能 |
| --- | --- |
| `guard.js` | 域名来源、DNS、TLS、地址选择、hosts 和本机面板 |
| `CCSwitchIpGuardUi.cs` | 桌面窗口、设置和托盘 |
| `setup/` | 安装、卸载和应用清单 |
| `network.test.js` | 独立模式、缓存、故障恢复及 hosts 回归测试 |

尽量让每个 PR 只解决一个问题，说明改动前后的行为，附上测试结果。界面改动建议提供脱敏截图。

## 发布检查

1. 同步守护程序、安装器、应用清单和构建脚本中的版本，更新 CHANGELOG。
2. 在干净的工作副本中执行上述命令。构建脚本会临时安装指定版本的 postject，输出到 dist。不可用个人配置代替仓库中的默认文件。
3. 检查便携包内容和主程序的 `--version` 输出。建议在独立 Windows 测试环境验证安装、升级、退出和卸载。
4. 从已通过检查的提交创建版本标签，在 GitHub Release 附上安装程序、便携包和 SHA256SUMS.txt。校验附件后再发布。
