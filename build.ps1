# 重新编译。默认行为：编译 → 自检 → 存档到 历史版本\ → 追加版本历史 → 同步 NAS
#   .\build.ps1                 一条龙（每版都存档）
#   .\build.ps1 -Note "改了什么"  同上，并把说明写进版本历史
#   .\build.ps1 -NoSnapshot      只编译 + 自检，不存档（临时调试用）
#   .\build.ps1 -NoSync          不往 NAS 同步
#   【转正式版时】删掉整个 历史版本\beta\ 目录，正式版只走普通存档（不带 -beta）
#   .\build.ps1 -Beta            beta 版：exe 名为「动漫批量重命名.<版本>.exe」（版本号自带 -beta），
#                                快照单独放进 历史版本\beta\，不写版本历史、不同步 NAS（转正式版时整个目录删掉）
param(
    [switch]$NoSnapshot,
    [switch]$NoSync,
    [string]$Note = "",
    [switch]$Test,
    [switch]$Beta
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src  = Join-Path $root 'src'
$out  = Join-Path $root 'build'
$csc  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$arch = Join-Path $root '历史版本'
$nas  = ''   # 想同步到自己的共享目录时填路径；留空不同步
$wpf  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
$clr  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

$verText = ([regex]::Match([System.IO.File]::ReadAllText((Join-Path $src 'NamingEngine.cs'), [System.Text.Encoding]::UTF8), 'const\s+string\s+Version\s*=\s*"([^"]+)"')).Groups[1].Value
if (-not $verText) { throw '读不到版本号' }
$exeName = '动漫批量重命名.exe'
if ($Test -or $Beta) { $exeName = '动漫批量重命名.' + $verText + '.exe' }

New-Item -ItemType Directory -Force -Path $out, $arch | Out-Null

& $csc /nologo /target:winexe /platform:anycpu /optimize+ `
    /win32icon:"$src\app.ico" /win32manifest:"$src\app.manifest" `
    /resource:"$src\app.ico",app.ico /resource:"$src\RenameDesktop.xaml",RenameDesktop.xaml `
    /out:"$out\$exeName" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:"$wpf\PresentationFramework.dll" /r:"$wpf\PresentationCore.dll" /r:"$wpf\WindowsBase.dll" /r:"$clr\System.Xaml.dll" `
    "$src\AssemblyInfo.cs" "$src\AppIdentity.cs" "$src\NamingEngine.cs" "$src\MovieNaming.cs" "$src\ChineseConverter.cs" "$src\Tmdb.cs" "$src\Store.cs" `
    "$src\WindowsFolderPicker.cs" "$src\Ui.cs" "$src\RenameDesktop.cs" "$src\SelfTest.cs" "$src\Program.cs"

if ($LASTEXITCODE -ne 0) { throw '编译失败' }

# 覆盖根目录的 exe（正在运行时先改名挪开）
$dstExe = Join-Path $root $exeName
try {
    if (Test-Path -LiteralPath $dstExe) { Remove-Item -LiteralPath $dstExe -Force -ErrorAction Stop }
    Copy-Item -LiteralPath (Join-Path $out $exeName) -Destination $dstExe -Force
} catch {
    $aside = Join-Path $root ('动漫批量重命名.运行时备份_' + (Get-Date -Format 'HHmmss') + '.exe')
    Move-Item -LiteralPath $dstExe -Destination $aside -Force
    Copy-Item -LiteralPath (Join-Path $out $exeName) -Destination $dstExe -Force
    Write-Host "旧 exe 正在运行，已挪到：$aside （重开程序后可以删）"
}

$iniPath = Join-Path $root 'settings.ini'
if (-not (Test-Path $iniPath)) {
    $lines = @(
        'settingsversion=2', 'folder=', 'template={title}.{se}{tags}.{group}',
        'season=0', 'epwidth=2', 'reorder=0', 'dropcontainer=1', 'usefolder=0',
        'simp=1', 'subdirs=1', 'tmdbseason=1', 'tmdbttitle=1', 'tmdbauto=1',
        'seasonbyname=0', 'tmdbkey=', 'tmdbapi=', 'winsize=1194x708', 'winpos='
    )
    Set-Content -LiteralPath $iniPath -Value $lines -Encoding UTF8
}

# 自检
$p = Start-Process -FilePath $dstExe -ArgumentList '--selftest' -WorkingDirectory $root -PassThru -NoNewWindow
$null = $p.WaitForExit(60000)
$log = @(Get-Content -LiteralPath (Join-Path $root 'selftest.log') -Encoding UTF8)
$log | Select-Object -Last 2
if (($log -join "`n").IndexOf('全部通过') -lt 0) { throw '自检没通过，先别发布' }

# ---------- 存档（默认做，每版都存）----------
if (-not $NoSnapshot) {
    $ver = $verText
    $stamp = Get-Date -Format 'yyyyMMdd-HHmm'
    $name = 'v' + $ver + '_' + $stamp
    if ($Test -or $Beta) {
        $testArch = Join-Path $arch 'beta'
        New-Item -ItemType Directory -Force -Path $testArch | Out-Null
        $snap = Join-Path $testArch $name
    } else {
        $snap = Join-Path $arch $name
    }
    New-Item -ItemType Directory -Force -Path $snap | Out-Null

    Copy-Item -LiteralPath $dstExe -Destination $snap -Force
    foreach ($f in @('更新说明.txt', '说明.md')) {
        if (Test-Path (Join-Path $root $f)) { Copy-Item -LiteralPath (Join-Path $root $f) -Destination $snap -Force }
    }
    foreach ($f in @('NamingEngine.cs', 'MovieNaming.cs', 'ChineseConverter.cs', 'Tmdb.cs', 'Store.cs', 'WindowsFolderPicker.cs', 'Ui.cs', 'RenameDesktop.cs', 'RenameDesktop.xaml', 'SelfTest.cs', 'Program.cs', 'AssemblyInfo.cs', 'AppIdentity.cs', 'app.manifest', 'app.ico')) {
        Copy-Item -LiteralPath (Join-Path $src $f) -Destination $snap -Force
    }
    Copy-Item -LiteralPath (Join-Path $root 'build.ps1') -Destination $snap -Force

    $hash = (Get-FileHash -LiteralPath $dstExe -Algorithm SHA256).Hash
    Set-Content -LiteralPath (Join-Path $snap '版本信息.txt') -Encoding UTF8 -Value @(
        ("版本：" + $ver),
        ("时间：" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')),
        ("SHA256：" + $hash),
        ("说明：" + $Note)
    )

    # 版本历史.md 追加一行（测试版不写）
    $md = Join-Path $root '版本历史.md'
    if ((-not $Test) -and (-not $Beta) -and (Test-Path $md)) {
        $text = [System.IO.File]::ReadAllText($md, [System.Text.Encoding]::UTF8)
        $size = (Get-Item $dstExe).Length
        $row = '| v' + $ver + ' | `' + $name + '\动漫批量重命名.exe` | ' +
               $size.ToString('N0') + ' | ' + (Get-Date -Format 'yyyy-MM-dd HH:mm') + ' | `' + $hash.Substring(0, 16) + '` | ' +
               ($(if ($Note) { $Note } else { '（未填写说明）' })) + ' |'
        if ($text.IndexOf($name) -lt 0) {
            # 直接在"最后一行表格"后面插入（原来靠匹配 "`n`n完整 SHA-256："，
            # 文件是 CRLF 时匹配不到，所以 9.1.6.5 之后一直没写进表里）
            $lines = [System.IO.File]::ReadAllLines($md, [System.Text.Encoding]::UTF8)
            $lastRow = -1
            for ($k = 0; $k -lt $lines.Count; $k++) { if ($lines[$k] -match '^\|\s*v\d') { $lastRow = $k } }
            $outLines = New-Object System.Collections.Generic.List[string]
            if ($lastRow -lt 0) {
                foreach ($ln in $lines) { $outLines.Add($ln) }
                $outLines.Add($row)
            } else {
                for ($k = 0; $k -le $lastRow; $k++) { $outLines.Add($lines[$k]) }
                $outLines.Add($row)
                for ($k = $lastRow + 1; $k -lt $lines.Count; $k++) { $outLines.Add($lines[$k]) }
            }
            [System.IO.File]::WriteAllLines($md, $outLines.ToArray(), (New-Object System.Text.UTF8Encoding($true)))
        }
        Copy-Item -LiteralPath $md -Destination (Join-Path $arch '版本历史.md') -Force
    }

    Write-Host ("历史版本已存档：" + $snap)
    Write-Host ("SHA256：" + $hash)
}

# ---------- 同步 NAS ----------
if ((-not $NoSync) -and (-not $Test) -and (-not $Beta) -and $nas) {
    try {
        Copy-Item -LiteralPath $dstExe -Destination (Join-Path $nas '动漫批量重命名.exe') -Force -ErrorAction Stop
        # 只同步"最新版本"这一套文档；历史版本快照只留在本机，不往 NAS 放
        foreach ($doc in @('版本历史.md', '说明.md', '更新说明.txt')) {
            $p0 = Join-Path $root $doc
            if (Test-Path $p0) { Copy-Item -LiteralPath $p0 -Destination (Join-Path $nas $doc) -Force -ErrorAction SilentlyContinue }
        }
        Write-Host 'NAS 已同步'
    } catch {
        Write-Host ("NAS 未同步（可能那边程序正开着）：" + $_.Exception.Message.Split([char]10)[0])
    }
}
