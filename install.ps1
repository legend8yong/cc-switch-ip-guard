# 以管理员身份注册计划任务：登录时以最高权限启动 CC Switch IP Guard
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$vbs = Join-Path $dir 'run-hidden.vbs'
$taskName = 'CCSwitchIpGuard'
$user = "$env:USERDOMAIN\$env:USERNAME"

# 按当前目录重新生成隐藏启动脚本（便携安装到其它目录时也能正确指向）
$exePath = Join-Path $dir 'CCSwitchIpGuard.exe'
$vbsText = "Set ws = CreateObject(""WScript.Shell"")`r`nws.Run """"""$exePath"""" --silent"", 0, False`r`n"
Set-Content -Path $vbs -Value $vbsText -Encoding Default

# 先停掉旧实例（旧版 node 脚本 或 旧版 exe）
Get-CimInstance Win32_Process | Where-Object {
  $_.Name -in @('CCSwitchIpGuard.exe', 'CCSwitchIpGuardUi.exe')
} | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 1200

$action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\wscript.exe" -Argument "//nologo `"$vbs`"" -WorkingDirectory $dir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -StartWhenAvailable
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'CC Switch IP Guard - 监控 HTTPS 域名并自动更新 hosts 里的 IP' -Force | Out-Null

Start-ScheduledTask -TaskName $taskName
Start-Sleep -Seconds 8
$st = Get-ScheduledTask -TaskName $taskName
$info = Get-ScheduledTaskInfo -TaskName $taskName
"任务状态: $($st.State)  上次运行结果: $($info.LastTaskResult)"
try {
  $r = Invoke-WebRequest -UseBasicParsing 'http://127.0.0.1:17891/api/state' -TimeoutSec 3
  $j = $r.Content | ConvertFrom-Json
  "守护进程在线: 监控域名 = $((($j.domains | Get-Member -MemberType NoteProperty).Name) -join ', ')"
} catch { "守护进程未响应: $($_.Exception.Message)" }