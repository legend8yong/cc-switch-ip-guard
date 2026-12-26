$ErrorActionPreference = 'SilentlyContinue'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$sf = Join-Path $dir 'guard-state.json'
if (-not (Test-Path $sf)) { Write-Host '还没有状态文件：守护进程可能未运行'; exit 0 }
$st = Get-Content $sf -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Host ("HTTPS 域名选路助手 v{0}  上次更新: {1}  管理员权限: {2}" -f $st.version, $st.updatedAt, $st.elevated)
foreach ($p in $st.domains.PSObject.Properties) {
  $d = $p.Value
  $pin = if ($d.pinnedIp) { "$($d.pinnedIp) ($($d.pinnedMs)ms)" } elseif ($d.systemRoute) { $d.note } else { '未固定' }
  Write-Host ("`n[{0}] {1}  健康 {2}/{3}  固定IP: {4}" -f $(if ($d.active) { '当前使用' } else { '备用' }), $p.Name, $d.healthyCount, $d.candidateCount, $pin)
  $d.candidates | ForEach-Object { Write-Host ("    {0,-16} {1}" -f $_.ip, $(if ($_.ok) { "OK  $($_.ms)ms" } else { "不可用(连续失败 $($_.failStreak))" })) }
}
Write-Host "`nhosts 区块:"
$st.hostsBlock | ForEach-Object { Write-Host "    $_" }