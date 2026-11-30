#Requires -Version 7.0
<#
.SYNOPSIS
    Emberwatch 一键构建：类型检查 → 生成热更清单 → Unity 批处理出包 → 校验产物。

.DESCRIPTION
    这是出包的唯一入口。步骤：
      1. 用 Unity 自带 Roslyn 做类型检查（秒级，不需要编辑器）
      2. 生成 xLua 热更清单
      3. 以 batchmode 启动 Unity 构建 Windows x64
      4. 校验产物存在、写出 build-info、输出路径

.PARAMETER SkipTypeCheck
    跳过第 1 步（不建议，除非刚刚已经检查过）。

.PARAMETER SkipManifest
    跳过第 2 步热更清单重建。

.EXAMPLE
    pwsh -NoProfile -File tools/Build-Windows.ps1
#>
param(
    [switch]$SkipTypeCheck,
    [switch]$SkipManifest
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'UnityPath.ps1')
$unity = Resolve-UnityEditor -ProjectRoot $project
$configPath = Join-Path $project 'ProjectSettings/build-config.yaml'

if (!(Test-Path $unity)) { throw "找不到 Unity 编辑器：$unity" }
if (!(Test-Path $configPath)) { throw "找不到构建配置：$configPath" }

# 读取版本号（与编辑器内构建共用同一份配置）
$version = (Select-String -Path $configPath -Pattern '^version:\s*(.+)$').Matches[0].Groups[1].Value.Trim()
Write-Host "=== Emberwatch $version Windows x64 ===" -ForegroundColor Cyan

if (!$SkipTypeCheck) {
    Write-Host '`n[1/4] 类型检查' -ForegroundColor Yellow
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Check-Compile.ps1')
    if ($LASTEXITCODE -ne 0) { throw '类型检查未通过，已中止构建。' }
}

if (!$SkipManifest) {
    Write-Host '`n[2/4] 生成热更清单' -ForegroundColor Yellow
    $log = Join-Path $env:TEMP 'emberwatch-manifest.log'
    $args = @(
        '-batchmode', '-quit', '-nographics',
        '-projectPath', $project,
        '-executeMethod', 'Emberwatch.HotfixManifest.Rebuild',
        '-logFile', $log
    )
    & $unity @args | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Get-Content $log -Tail 40 -ErrorAction SilentlyContinue
        throw '热更清单生成失败。'
    }
    Write-Host '  清单已重建。'
}

Write-Host '`n[3/4] Unity 批处理构建' -ForegroundColor Yellow
$buildLog = Join-Path $env:TEMP 'emberwatch-build.log'
$buildArgs = @(
    '-batchmode', '-quit', '-nographics',
    '-projectPath', $project,
    '-executeMethod', 'Emberwatch.EmberwatchBuild.WindowsBatch',
    '-logFile', $buildLog
)
& $unity @buildArgs | Out-Null
$exit = $LASTEXITCODE
if ($exit -ne 0) {
    Write-Host '构建失败，日志尾部：' -ForegroundColor Red
    Get-Content $buildLog -Tail 60 -ErrorAction SilentlyContinue
    throw "Unity 构建失败，退出码 $exit"
}

Write-Host '`n[4/4] 校验产物' -ForegroundColor Yellow
$outDir = Join-Path $project "Builds/Windows-$version"
$exe = Join-Path $outDir 'Emberwatch.exe'
if (!(Test-Path $exe)) { throw "构建声称成功，但找不到 $exe" }
$size = [math]::Round((Get-ChildItem $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)
Write-Host ("  产物：{0}" -f $outDir)
Write-Host ("  体积：{0} MB" -f $size)
Write-Host ("  版本：{0}" -f $version)
if (Test-Path (Join-Path $outDir 'build-info.txt')) {
    Get-Content (Join-Path $outDir 'build-info.txt') | ForEach-Object { "  $_" }
}

Write-Host "`n构建完成。" -ForegroundColor Green
Write-Host $outDir

