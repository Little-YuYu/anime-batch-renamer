# 改版本号（四段式：a.b.c.d，越靠右改动越小；每一位 0~10，满 11 往左进 1）
#   .\tools\版本号.ps1                     # 只看当前版本
#   .\tools\版本号.ps1 -Bump p             # 小改：第 4 位 +1    8.9.1.0 → 8.9.1.1
#   .\tools\版本号.ps1 -Bump b             # 稍大：第 3 位 +1    8.9.1.0 → 8.9.2.0
#   .\tools\版本号.ps1 -Bump m             # 中等：第 2 位 +1    8.9.1.0 → 8.10.0.0
#   .\tools\版本号.ps1 -Bump M             # 大改：第 1 位 +1    8.9.1.0 → 9.0.0.0
#   .\tools\版本号.ps1 -Bump p -DryRun     # 只看会变成什么，不写文件
#   .\tools\版本号.ps1 -Ver 9.0.0.0        # 直接指定版本号
#   .\tools\版本号.ps1 -Beta               # beta 版：只动第 4 位（满 11 进位），并加 -beta 后缀
#                                          #   9.1.10.4-beta → 9.1.10.5-beta；9.1.8.10-beta → 9.1.9.0-beta
param([string]$Ver = '', [string]$Bump = '', [switch]$DryRun, [string]$From = '', [switch]$Test, [switch]$Beta)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$engine = Join-Path $root 'src\NamingEngine.cs'
$asm = Join-Path $root 'src\AssemblyInfo.cs'

$e = [System.IO.File]::ReadAllText($engine, [System.Text.Encoding]::UTF8)
# ---- 按"改动大小"自动进位：-Bump p|b|m|M ----
#   p = 小改（第 4 位 +1）
#   b = 稍大（第 3 位 +1，第 4 位归零）
#   m = 中等（第 2 位 +1，第 3、4 位归零）
#   M = 大改（第 1 位 +1，第 2、3、4 位归零）
if (($Test -or $Beta) -and -not $Bump) { $Bump = 'p' }
if ($Bump) {
    $cur = $From
    if (-not $cur) {
        $cur = ([regex]::Match([System.IO.File]::ReadAllText($engine, [System.Text.Encoding]::UTF8),
            'const\s+string\s+Version\s*=\s*"([^"]+)"')).Groups[1].Value
    }
    $cur = $cur -replace '-(test|beta)$', ''
    if ($cur -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "当前版本号不是四段式：$cur" }
    $v = @($cur.Split('.') | ForEach-Object { [int]$_ })

    # 位数：p=第4位 b=第3位 m=第2位 M=第1位
    if ($Bump -ceq 'p') { $idx = 3 }
    elseif ($Bump -ceq 'b') { $idx = 2 }
    elseif ($Bump -ceq 'm') { $idx = 1 }
    elseif ($Bump -ceq 'M') { $idx = 0 }
    else { throw "-Bump 只能是 p（小改）/ b（稍大）/ m（中等）/ M（大改），收到：$Bump" }

    # 该位 +1，低位（更靠右的）归零
    $v[$idx]++
    for ($j = $idx + 1; $j -lt 4; $j++) { $v[$j] = 0 }

    # 每一位是 11 进制：满 11 就往左进 1
    $k = $idx
    while ($k -gt 0 -and $v[$k] -ge 11) {
        $v[$k] = 0
        $k--
        $v[$k]++
    }

    $newVer = ($v -join '.')
    if ($Test -or $Beta) { $newVer = $newVer + '-beta' }
    if ($DryRun) { Write-Host "当前 $cur → 建议 $newVer（$Bump）"; exit 0 }
    $Ver = $newVer
    Write-Host "自动进位：$cur → $Ver"
}
$current = ([regex]::Match($e, 'const\s+string\s+Version\s*=\s*"([^"]+)"')).Groups[1].Value

if (-not $Ver) {
    Write-Host "当前版本：$current"
    Write-Host "AssemblyInfo：$((Get-Item $asm).VersionInfo.FileVersion)"
    exit 0
}

if ($Ver -notmatch '^\d+\.\d+\.\d+\.\d+(-test|-beta)?$') {
    throw "版本号必须四段：主.次.修订.构建，例如 8.7.1.0（收到：$Ver）"
}

# NamingEngine.cs：AppInfo.Version 与 UA
$e2 = [regex]::Replace($e, '(const\s+string\s+Version\s*=\s*")[^"]+(")', '${1}' + $Ver + '${2}')
$e2 = [regex]::Replace($e2, '(const\s+string\s+UserAgent\s*=\s*"AnimeRenamer/)[^"]+(")', '${1}' + $Ver + '${2}')
[System.IO.File]::WriteAllText($engine, $e2, (New-Object System.Text.UTF8Encoding($false)))

# AssemblyInfo.cs：AssemblyVersion / AssemblyFileVersion
$a = [System.IO.File]::ReadAllText($asm, [System.Text.Encoding]::UTF8)
$numVer = $Ver -replace '-(test|beta)$', ''
$a = [regex]::Replace($a, 'AssemblyVersion\("[^"]+"\)', 'AssemblyVersion("' + $numVer + '")')
$a = [regex]::Replace($a, 'AssemblyFileVersion\("[^"]+"\)', 'AssemblyFileVersion("' + $numVer + '")')
[System.IO.File]::WriteAllText($asm, $a, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "版本号：$current → $Ver"
Write-Host "已更新：src\NamingEngine.cs（AppInfo.Version / UserAgent）、src\AssemblyInfo.cs（AssemblyVersion / AssemblyFileVersion）"
