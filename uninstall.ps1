# 以管理员身份卸载：删除计划任务、停止进程、清掉 hosts 里的自动区块
$ErrorActionPreference = 'SilentlyContinue'
$taskName = 'CCSwitchIpGuard'

Stop-ScheduledTask -TaskName $taskName
Unregister-ScheduledTask -TaskName $taskName -Confirm:$false

Get-CimInstance Win32_Process | Where-Object {
  $_.Name -in @('CCSwitchIpGuard.exe', 'CCSwitchIpGuardUi.exe')
} | ForEach-Object {
  Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
  "已停止进程 $($_.ProcessId)"
}

$hostsPath = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$start = '# >>> cc-switch-ip-guard >>>'
$end = '# <<< cc-switch-ip-guard <<<'
$ErrorActionPreference = 'Stop'
$raw = [Text.Encoding]::GetEncoding(28591)
$original = $raw.GetString([IO.File]::ReadAllBytes($hostsPath))
$out = New-Object Text.StringBuilder
$bom = $raw.GetString([byte[]](239,187,191))
$body = $original
if ($body.StartsWith($bom, [StringComparison]::Ordinal)) {
  [void]$out.Append($bom)
  $body = $body.Substring(3)
}
$inBlock = $false
foreach ($line in [regex]::Matches($body, '[^\n]*\n|[^\n]+$')) {
  $t = $line.Value.Trim()
  if ($t -eq $start) {
    if ($inBlock) { throw 'hosts 标记重复，已取消清理' }
    $inBlock = $true
  } elseif ($t -eq $end) {
    if (!$inBlock) { throw 'hosts 标记不完整，已取消清理' }
    $inBlock = $false
  } elseif (!$inBlock) { [void]$out.Append($line.Value) }
}
if ($inBlock) { throw 'hosts 标记不完整，已取消清理' }
if ($original -cne $out.ToString()) {
  [IO.File]::WriteAllBytes($hostsPath, $raw.GetBytes($out.ToString()))
  ipconfig /flushdns | Out-Null
}
"已卸载。hosts 自动区块已清除，程序文件保留在: $(Split-Path -Parent $MyInvocation.MyCommand.Path)"