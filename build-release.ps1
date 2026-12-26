# HTTPS 域名选路助手 - 发布打包脚本（v1.11.0，普通用户可打包）
#   1) 生成应用图标 app.ico
#   2) 编译原生界面 CCSwitchIpGuardUi.exe（带图标）
#   3) Node SEA 打包守护主程序 CCSwitchIpGuard.exe
#   4) 编译 Uninstall.exe（安装态卸载器）与 Setup 安装程序（内嵌全部组件）
#   5) 产出 dist\HTTPSHostSelector-Setup-1.11.0.exe 与 dist\HTTPSHostSelector-1.11.0-portable.zip
# 日志写入同目录 release-build.log
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$logFile = Join-Path $dir 'release-build.log'
$ver = '1.11.0'

function Log($msg) {
  $line = "$(Get-Date -Format o)  $msg"
  Add-Content -Path $logFile -Value $line -Encoding UTF8
  Write-Host $line
}
Set-Content $logFile "===== release build $(Get-Date -Format o) =====" -Encoding UTF8

function New-AppIcon([string]$outPath) {
  Add-Type -AssemblyName System.Drawing
  $sizes = @(16, 24, 32, 48, 64, 128, 256)
  $pngs = @()
  foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $r = [float]($s * 0.22)
    $w = [float]($s - 1)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc(0.5, 0.5, $d, $d, 180, 90)
    $path.AddArc($w - $d, 0.5, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90)
    $path.AddArc(0.5, $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0x2B, 0x2A, 0x26))
    $g.FillPath($bg, $path)
    # 右上角低饱和绿圆点（呼应界面的“有效”绿）
    $acc = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0x4A, 0x7C, 0x59))
    $dot = [float]($s * 0.20)
    $g.FillEllipse($acc, [float]($s * 0.62), [float]($s * 0.16), $dot, $dot)
    # 白色对勾（就绪/有效）
    $penW = [float][Math]::Max(1.4, $s * 0.11)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $pts = @(
      (New-Object System.Drawing.PointF([float]($s * 0.24), [float]($s * 0.54))),
      (New-Object System.Drawing.PointF([float]($s * 0.43), [float]($s * 0.72))),
      (New-Object System.Drawing.PointF([float]($s * 0.77), [float]($s * 0.32)))
    )
    $g.DrawLines($pen, [System.Drawing.PointF[]]$pts)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += ,$ms.ToArray()
    $ms.Dispose(); $bmp.Dispose()
  }
  $fs = [System.IO.File]::Create($outPath)
  $bw = New-Object System.IO.BinaryWriter($fs)
  $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
  $offset = 6 + 16 * $sizes.Count
  for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = [Byte]0
    if ($s -lt 256) { $dim = [Byte]$s }
    $bw.Write($dim); $bw.Write($dim)
    $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length)
    $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
  }
  foreach ($p in $pngs) { $bw.Write($p) }
  $bw.Flush(); $bw.Dispose(); $fs.Dispose()
}

try {
  $csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  $setupDir = Join-Path $dir 'setup'
  $icon = Join-Path $setupDir 'app.ico'

  # ---------- 1) 图标 ----------
  New-AppIcon $icon
  Log "图标生成完成: $icon ($((Get-Item $icon).Length) 字节)"

  # ---------- 2) 界面 ----------
  $uiOut = Join-Path $dir 'CCSwitchIpGuardUi.exe'
  $uiTmp = Join-Path $env:TEMP ('CCSwitchIpGuardUi.' + [guid]::NewGuid().ToString('N') + '.exe')
  & $csc /nologo /target:winexe /codepage:65001 /optimize+ "/win32icon:$icon" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/out:$uiTmp" (Join-Path $dir 'CCSwitchIpGuardUi.cs') 2>&1 | ForEach-Object { Log "$_" }
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path $uiTmp)) { throw "csc 编译界面失败 (exit $LASTEXITCODE)" }
  Log "界面编译完成: $((Get-Item $uiTmp).Length) 字节"

  # ---------- 3) SEA 守护主程序（PS5.1 下外部命令的 stderr 会被当成终止错误，这里改回 Continue 并靠退出码判断） ----------
  $ErrorActionPreference = 'Stop'
  $node = (Get-Command node.exe -ErrorAction Stop).Source
  if ((& $node -p "process.arch") -ne 'x64') { throw '请使用 Windows x64 版 Node.js' }
  $stage = Join-Path $env:TEMP ('ccguard_build_' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $stage | Out-Null
  $guardText = [IO.File]::ReadAllText((Join-Path $dir 'guard.js')) -replace '^#![^\n]*\n',''
  $quotaText = [IO.File]::ReadAllText((Join-Path $dir 'quota.js'))
  $bundle = "'use strict';`nif (process.argv.includes('--quota-json')) {`n" + $quotaText + "`n} else {`n" + $guardText + "`n}"
  [IO.File]::WriteAllText((Join-Path $stage 'guard.js'), $bundle, [Text.UTF8Encoding]::new($false))
  Set-Content (Join-Path $stage 'sea-config.json') '{"main":"guard.js","output":"sea-prep.blob","disableExperimentalSEAWarning":true,"useSnapshot":false,"useCodeCache":false}' -Encoding ascii
  Push-Location $stage
  $ErrorActionPreference = 'Continue'
  & $node --experimental-sea-config sea-config.json 2>&1 | ForEach-Object { Log "$_" }
  if ($LASTEXITCODE -ne 0) { throw 'Node SEA 生成失败' }
  Copy-Item $node (Join-Path $stage 'CCSwitchIpGuard.exe')
  if (-not (Test-Path (Join-Path $stage 'node_modules\postject'))) {
    & npm.cmd install --prefer-offline --ignore-scripts postject@1.0.0-alpha.6 --no-audit --no-fund --loglevel=error 2>&1 | ForEach-Object { Log "$_" }
  }
  $ErrorActionPreference = 'Stop'
  $pkg = Get-Content (Join-Path $stage 'node_modules\postject\package.json') -Raw | ConvertFrom-Json
  $binRel = if ($pkg.bin -is [string]) { $pkg.bin } else { $pkg.bin.postject }
  $ErrorActionPreference = 'Continue'
  & $node (Join-Path $stage ("node_modules\postject\" + $binRel)) CCSwitchIpGuard.exe NODE_SEA_BLOB sea-prep.blob --sentinel-fuse NODE_SEA_FUSE_fce680ab2cc467b6e072b8b5df1996b2 2>&1 | ForEach-Object { Log "$_" }
  if ($LASTEXITCODE -ne 0) { throw 'postject 注入失败' }
  $ErrorActionPreference = 'Stop'
  $verOut = (& (Join-Path $stage 'CCSwitchIpGuard.exe') --version 2>&1 | Out-String).Trim()
  Log "new guard exe: $verOut"
  if ($verOut.Trim() -ne "https-host-selector $ver") { throw "SEA 打包版本校验失败: $verOut" }
  Pop-Location
  $guardBuilt = Join-Path $stage 'CCSwitchIpGuard.exe'
  Log "SEA 打包完成: $((Get-Item $guardBuilt).Length) 字节"

  # ---------- 4) staging ----------
  $rel = Join-Path $dir 'dist'
  $stg = Join-Path $rel 'staging'
  Remove-Item $stg -Recurse -Force -ErrorAction SilentlyContinue
  New-Item -ItemType Directory -Path $stg -Force | Out-Null
  Copy-Item $guardBuilt (Join-Path $stg 'CCSwitchIpGuard.exe') -Force
  Copy-Item $uiTmp (Join-Path $stg 'CCSwitchIpGuardUi.exe') -Force
  Copy-Item (Join-Path $dir 'dashboard.html') (Join-Path $stg 'dashboard.html') -Force
  Copy-Item (Join-Path $dir 'config.json') (Join-Path $stg 'config.json') -Force
  Copy-Item (Join-Path $dir 'README.md') (Join-Path $stg 'README.md') -Force
  Copy-Item (Join-Path $dir 'LICENSE-Node.txt') (Join-Path $stg 'LICENSE-Node.txt') -Force
  Copy-Item (Join-Path $dir 'LICENSE.txt') (Join-Path $stg 'LICENSE.txt') -Force

  # ---------- 5) 卸载器 ----------
  $unOut = Join-Path $stg 'Uninstall.exe'
  $ErrorActionPreference = 'Continue'
  & $csc /nologo /target:winexe /codepage:65001 /optimize+ "/win32manifest:$setupDir\app.manifest" "/win32icon:$icon" /main:CCGuardSetup.Program /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$unOut" "$setupDir\Uninstall.cs" "$setupDir\Installer.cs" 2>&1 | ForEach-Object { Log "$_" }
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path $unOut)) { throw "csc 编译卸载器失败 (exit $LASTEXITCODE)" }
  Log "卸载器编译完成: $((Get-Item $unOut).Length) 字节"

  # ---------- 6) 便携 zip ----------
  $portableDir = Join-Path $rel "HTTPSHostSelector-$ver-portable"
  Remove-Item $portableDir -Recurse -Force -ErrorAction SilentlyContinue
  New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
  $ErrorActionPreference = 'Stop'
  Copy-Item (Join-Path $stg '*') $portableDir -Exclude 'Uninstall.exe' -Force
  Copy-Item (Join-Path $dir 'install.ps1') $portableDir -Force
  Copy-Item (Join-Path $dir 'uninstall.ps1') $portableDir -Force
  Copy-Item (Join-Path $dir 'status.ps1') $portableDir -Force -ErrorAction SilentlyContinue
  Copy-Item (Join-Path $dir 'dashboard.cmd') $portableDir -Force -ErrorAction SilentlyContinue
  Copy-Item (Join-Path $dir 'status.cmd') $portableDir -Force -ErrorAction SilentlyContinue
  Copy-Item (Join-Path $dir 'CHANGELOG.md') $portableDir -Force
  $zip = Join-Path $rel "HTTPSHostSelector-$ver-portable.zip"
  Remove-Item $zip -Force -ErrorAction SilentlyContinue
  Compress-Archive -Path (Join-Path $portableDir '*') -DestinationPath $zip -CompressionLevel Optimal
  if (-not (Test-Path $zip)) { throw "便携 zip 未生成" }
  Log "便携包: $zip ($((Get-Item $zip).Length) 字节)"

  # ---------- 7) Setup 安装程序（内嵌组件） ----------
  $setupOut = Join-Path $rel "HTTPSHostSelector-Setup-$ver.exe"
  Remove-Item $setupOut -Force -ErrorAction SilentlyContinue
  $resArgs = @(
    "/resource:$stg\CCSwitchIpGuard.exe,payload.guard.exe",
    "/resource:$stg\CCSwitchIpGuardUi.exe,payload.ui.exe",
    "/resource:$unOut,payload.Uninstall.exe",
    "/resource:$stg\dashboard.html,payload.dashboard.html",
    "/resource:$stg\config.json,payload.config.json",
    "/resource:$stg\README.md,payload.README.md",
    "/resource:$stg\LICENSE-Node.txt,payload.LICENSE-Node.txt",
    "/resource:$stg\LICENSE.txt,payload.LICENSE.txt"
  )
  & $csc /nologo /target:winexe /codepage:65001 /optimize+ "/win32manifest:$setupDir\app.manifest" "/win32icon:$icon" /main:CCGuardSetup.SetupProgram /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$setupOut" @resArgs "$setupDir\Uninstall.cs" "$setupDir\Installer.cs" 2>&1 | ForEach-Object { Log "$_" }
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path $setupOut)) { throw "csc 编译安装程序失败 (exit $LASTEXITCODE)" }
  Log "安装程序: $setupOut ($((Get-Item $setupOut).Length) 字节)"

  # ---------- 8) 回写开发目录并清理 ----------
  try { Copy-Item $guardBuilt (Join-Path $dir 'CCSwitchIpGuard.exe') -Force -ErrorAction Stop } catch { Log "跳过回写主程序（旧实例可能仍在运行，安装包内已是新版）" }
  try { Copy-Item $uiTmp $uiOut -Force -ErrorAction Stop } catch { Log "跳过回写界面" }
  Remove-Item $uiTmp -Force -ErrorAction SilentlyContinue
  Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
  $hashes = foreach ($file in @($setupOut, $zip)) {
    '{0}  {1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash.ToLowerInvariant(), (Split-Path $file -Leaf)
  }
  $hashes | Set-Content -LiteralPath (Join-Path $rel 'SHA256SUMS.txt') -Encoding ascii
  Log 'RELEASE_DONE'
} catch {
  Log ("RELEASE_ERR: " + $_.Exception.Message)
  exit 1
}