#Requires -Version 7.0
<#
.SYNOPSIS
    把 Windows 构建打成可直接投稿 DLsite 的 ZIP。

.DESCRIPTION
    结构：
      Emberwatch_v<version>_Windows_x64.zip
        Emberwatch/
          Emberwatch.exe
          Emberwatch_Data/ ...
          README_ja.txt
          README_zh.txt
          Third-Party-xLua.txt
          version.txt

    会先做完整性检查（exe、数据目录、xLua 许可、说明文件），
    打包后再解压到临时目录启动一次做冒烟测试。

.PARAMETER NoSmokeTest
    跳过解压后的启动测试。

.EXAMPLE
    pwsh -NoProfile -File tools/Package-DLsite.ps1
#>
param(
    [switch]$NoSmokeTest
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$configPath = Join-Path $project 'ProjectSettings/build-config.yaml'
$version = (Select-String -Path $configPath -Pattern '^version:\s*(.+)$').Matches[0].Groups[1].Value.Trim()
$source = Join-Path $project "Builds/Windows-$version"
$outDir = Join-Path $project 'Builds/release'
$zipPath = Join-Path $outDir "Emberwatch_v${version}_Windows_x64.zip"

if (!(Test-Path $source)) { throw "找不到构建目录：$source（先跑 tools/Build-Windows.ps1）" }

Write-Host "=== 打包 Emberwatch v$version ===" -ForegroundColor Cyan

# 1. 完整性检查
$required = @(
    'Emberwatch.exe',
    'UnityPlayer.dll',
    'Emberwatch_Data',
    'Third-Party-xLua.txt'
)
foreach ($item in $required) {
    if (!(Test-Path (Join-Path $source $item))) { throw "构建缺少必需项：$item" }
}
Write-Host '  必需文件检查通过。'

# 2. 准备暂存目录
if (!(Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("emberwatch-pkg-" + [guid]::NewGuid().ToString('N'))
$gameDir = Join-Path $staging 'Emberwatch'
New-Item -ItemType Directory -Path $gameDir -Force | Out-Null

try {
    # 3. 复制构建产物
    Copy-Item (Join-Path $source '*') $gameDir -Recurse -Force

    # 4. 放入说明与许可
    Copy-Item (Join-Path $project 'docs/DLsite/README_ja.txt') $gameDir -Force
    Copy-Item (Join-Path $project 'docs/DLsite/README_zh.txt') $gameDir -Force
    $info = @(
        "Emberwatch v$version",
        "Windows x64 / single player / offline",
        "Built with Unity 6000.3.29f1",
        "Includes xLua (MIT). See Third-Party-xLua.txt."
    ) -join "`r`n"
    Set-Content -LiteralPath (Join-Path $gameDir 'version.txt') -Value $info -Encoding utf8

    # 5. 压缩
    Compress-Archive -Path $gameDir -DestinationPath $zipPath -CompressionLevel Optimal
    $size = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
    Write-Host ("  已生成：{0}（{1} MB）" -f $zipPath, $size) -ForegroundColor Green

    # 6. 解压冒烟测试
    if (!$NoSmokeTest) {
        Write-Host '  解压并启动测试...'
        $verify = Join-Path ([System.IO.Path]::GetTempPath()) ("emberwatch-verify-" + [guid]::NewGuid().ToString('N'))
        Expand-Archive -Path $zipPath -DestinationPath $verify
        $exe = Join-Path $verify 'Emberwatch/Emberwatch.exe'
        if (!(Test-Path $exe)) { throw '解压后找不到 Emberwatch.exe' }
        $proc = Start-Process -FilePath $exe -PassThru
        Start-Sleep -Seconds 8
        $proc.Refresh()
        if ($proc.HasExited) { throw "解压后的游戏启动失败（退出码 $($proc.ExitCode)）" }
        Write-Host ("  启动正常，进程 {0}" -f $proc.Id) -ForegroundColor Green
        Get-Process Emberwatch -ErrorAction SilentlyContinue | Stop-Process -Force
        Remove-Item $verify -Recurse -Force -ErrorAction SilentlyContinue
    }
}
finally {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "`n完成：$zipPath"
