# HTTPS Host Selector

**Platform quotas** — The desktop 平台额度 button reads local CC Switch Claude, Claude Desktop and Codex HTTPS profiles, including inactive ones. It sends each configured Bearer key only to its own origin at `/api/usage/token/` and reads public unit metadata at `/api/status`. Verify trusted origins before use. No redirects, background polling or dashboard storage. Unlimited keys do not imply unlimited account funds.

An independent Windows utility, unaffiliated with and not endorsed by the CC Switch project, Anthropic or OpenAI. Third-party names describe compatibility only. Existing executable names, scheduled task identifiers and hosts markers are retained for upgrades.

> **Non-commercial use only.** This includes personal study and non-commercial research. Internal business use, integration into commercial products and paid services are prohibited under the [license](LICENSE.txt).

[简体中文](README.md) · [Download for Windows](https://github.com/legend8yong/https-host-selector/releases/latest) · [Changelog](CHANGELOG.md)

When a hostname has multiple IPv4 or IPv6 addresses, HTTPS Host Selector tests TLS handshakes, checks the certificate against the hostname and ranks candidates by latency, jitter and failures. It maintains a marked section of the Windows hosts file. The desktop interface is in Chinese. Use the IPv4 and IPv6 tabs to filter candidates without changing routing. The highlighted row indicates a pinned address.

![Desktop showing the selected IP and TLS times for six sample addresses](docs/desktop.png)

## Adaptive checks and bounded address pools

Each domain starts with a 5-second follow-up. Normal checks run every 30 seconds, then every 60 or 180 seconds after 10 minutes or an hour of stability. A detected failure triggers a faster retry (3 seconds by default). Longer intervals can delay fault detection. Secondary addresses are sampled less often and revalidated before failover. Use **立即检测** to refresh all candidates.

The combined IPv4 and IPv6 pool defaults to 32 addresses per domain. Change the limit (4–128) or disable adaptive checks under **设置**.

## Smart mode and IPv6

Both settings default to on. The best healthy result from the network adapters’ DNS servers is an estimate of the system route. Two consecutive rounds with no usable system candidate or a gain of at least 60 ms and 35% trigger takeover if an alternative is healthy. Three recovery rounds release the mapping. Manual pins take priority. Disable smart mode to restore automatic pinning. Disable IPv6 candidates for IPv4-only clients.

## Quick start

1. On Windows 10 or 11 x64, download the installer or extract the portable ZIP into its own folder. Node.js is bundled. The binaries are unsigned. Compare the SHA-256 digest from `Get-FileHash` with the one in `SHA256SUMS.txt`.
2. By default, the app scans local CC Switch, Claude Code and Codex configurations for hostnames. It uses system and public DNS servers, with public DNS over HTTPS as a fallback. It also makes unauthenticated GET requests to `/v1/models`. To skip all of these optional features, **before starting the portable build**, replace `config.json` with [the standalone template](examples/standalone.json). System DNS and TLS probes remain active.
3. Run `CCSwitchIpGuard.exe`. Administrator rights are required to change hosts. Click **+ 添加域名** to add a hostname you manage. Tick its checkbox and select **立即检测** to check it. Existing manual hosts entries take precedence.
4. Use **设为固定** to select a healthy IP or **恢复自动选路** to resume automatic selection. When no address passes validation, the app removes its own mapping for the hostname.

Closing the window hides it in the system tray. **暂停守护** pauses checks and retains mappings. **完全退出** stops the guard and removes its marked entries. Disable startup separately under **设置**. To uninstall, use Windows Installed apps. For a portable install, exit fully and run `uninstall.ps1` as administrator if you used `install.ps1`.

## Development

Use Node.js 24 x64, npm, Windows PowerShell and the .NET Framework 4.x compiler on Windows. Run `node network.test.js` for offline tests and `.\build-release.ps1` to build the installer, portable archive and checksums under `dist\`. See [contributing](CONTRIBUTING.md) for the release checklist.

Logs and state files may contain hostnames, IPs and local paths. Redact them before sharing. This project uses a [non-commercial license](LICENSE.txt). Third-party code retains its [own licenses](LICENSE-Node.txt).
