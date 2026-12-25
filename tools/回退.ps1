# 回退到历史版本：把 历史版本\v<版本>_* 里的 exe 拷回主程序位置
#   .\tools\回退.ps1 -Ver 7.1              # 回退到 7.1
#   .\tools\回退.ps1 -Ver 7.1 -DryRun      # 只看会做什么，不动文件
#   .\tools\回退.ps1 -Ver 7.1 -FromSource  # 不用存档 exe，用快照里的源码重新编译
param(
    [Parameter(Mandatory = $true)][string]$Ver,
    [switch]$DryRun,
    [switch]$FromSource
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$arch = Join-Path $root '历史版本'
$dstExe = Join-Path $root '动漫批量重命名.exe'

$hit = Get-ChildItem -LiteralPath $arch -Directory |
       Where-Object { $_.Name -like "v$Ver*" } |
       Sort-Object Name -Descending | Select-Object -First 1
if (-not $hit) {
    Write-Host "没找到版本 $Ver 的快照。可用的有："
    Get-ChildItem -LiteralPath $arch -Directory | Where-Object { $_.Name -match '^v' } |
        Select-Object -ExpandProperty Name | Sort-Object | ForEach-Object { Write-Host "  $_" }
    exit 1
}

Write-Host "找到快照：$($hit.Name)"
$srcExe = Join-Path $hit.FullName '动漫批量重命名.exe'
if ($FromSource) { $srcExe = '' }
if (-not $FromSource -and -not (Test-Path -LiteralPath $srcExe)) {
    Write-Host "快照里没有 exe，改为从源码编译"
    $FromSource = $true
}

$curVer = '（无）'
if (Test-Path -LiteralPath $dstExe) { $curVer = (Get-Item $dstExe).VersionInfo.FileVersion }
Write-Host "当前版本：$curVer"

if ($DryRun) {
    Write-Host "[DryRun] 会把 $(if ($FromSource) { '（源码重编译）' } else { $srcExe }) 复制到 $dstExe"
    Write-Host "[DryRun] 会先把当前 exe 备份成 动漫批量重命名.回退前备份_HHmmss.exe"
    exit 0
}

# 程序正在运行就先结束（否则文件被占用）
$running = Get-Process -Name '动漫批量重命名' -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "程序正在运行，先关闭"
    $running | ForEach-Object { try { $_.Kill() } catch { } }
    Start-Sleep -Milliseconds 600
}

# 备份当前 exe
if (Test-Path -LiteralPath $dstExe) {
    $bak = Join-Path $root ('动漫批量重命名.回退前备份_' + (Get-Date -Format 'HHmmss') + '.exe')
    Copy-Item -LiteralPath $dstExe -Destination $bak -Force
    Write-Host "已备份当前版本到：$bak"
}

if ($FromSource) {
    $csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $tmp = Join-Path $env:TEMP ('rn_rebuild_' + (Get-Date -Format 'HHmmss'))
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    Get-ChildItem -LiteralPath $hit.FullName -File |
        Where-Object { $_.Extension -in '.cs', '.ico', '.manifest' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $tmp -Force }
    $files = Get-ChildItem -LiteralPath $tmp -Filter '*.cs' | Select-Object -ExpandProperty FullName
    & $csc /nologo /target:winexe /platform:anycpu /optimize+ `
        /win32icon:"$tmp\app.ico" /win32manifest:"$tmp\app.manifest" /resource:"$tmp\app.ico",app.ico `
        /out:"$tmp\rebuild.exe" `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        $files
    if ($LASTEXITCODE -ne 0) { throw '从源码编译失败' }
    $srcExe = Join-Path $tmp 'rebuild.exe'
}

Remove-Item -LiteralPath $dstExe -Force -ErrorAction SilentlyContinue
Copy-Item -LiteralPath $srcExe -Destination $dstExe -Force

$newVer = (Get-Item $dstExe).VersionInfo.FileVersion
$hash = (Get-FileHash -LiteralPath $dstExe -Algorithm SHA256).Hash
Write-Host ""
Write-Host "已回退到：$newVer"
Write-Host "字节数：$((Get-Item $dstExe).Length)"
Write-Host "SHA256：$hash"

# 跑一次自检确认能跑
$p = Start-Process -FilePath $dstExe -ArgumentList '--selftest' -WorkingDirectory $root -PassThru -NoNewWindow
$null = $p.WaitForExit(60000)
$log = Join-Path $root 'selftest.log'
if (Test-Path -LiteralPath $log) {
    $last = (Get-Content -LiteralPath $log -Encoding UTF8 | Select-Object -Last 1)
    Write-Host "自检：$last"
}
Write-Host ""
Write-Host "注意：settings.ini 和 重命名历史.log 不在快照里，回退不会动它们。"
