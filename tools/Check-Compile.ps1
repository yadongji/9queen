#Requires -Version 7.0
<#
.SYNOPSIS
    在不启动 Unity 编辑器的情况下，用 Unity 自带的 Roslyn 编译器对工程做类型检查。

.DESCRIPTION
    读取 Emberwatch 的 Assets/Scripts 与 Assets/Editor 源码，引用 Unity 6 的引擎程序集、
    UnityEditor 程序集以及工程里的插件 DLL，编译成内存中的临时程序集。
    这样可以在批处理构建之前快速发现语法和类型错误，避免每次都要等编辑器导入。

.PARAMETER Editor
    是否连 Assets/Editor 的编辑器脚本一起检查。默认 $true。

.EXAMPLE
    pwsh -NoProfile -File tools/Check-Compile.ps1
#>
param(
    [bool]$Editor = $true
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'UnityPath.ps1')
$unity = Resolve-UnityEditor -ProjectRoot $project
$unityData = Get-UnityDataPath -UnityExe $unity
$csc = Join-Path $unityData 'MonoBleedingEdge\lib\mono\4.5\csc.exe'
if (!(Test-Path $csc)) { throw "找不到 Unity Roslyn 编译器：$csc" }

$ninequeenRuntime = (Join-Path $project 'Assets\Scripts\Ninequeen') + [IO.Path]::DirectorySeparatorChar
$sources = @(Get-ChildItem (Join-Path $project 'Assets/Scripts') -Filter '*.cs' -Recurse |
    Where-Object { !$_.FullName.StartsWith($ninequeenRuntime, [StringComparison]::OrdinalIgnoreCase) } |
    ForEach-Object { $_.FullName })
$sources += @(Get-ChildItem (Join-Path $project 'Assets/ThirdParty') -Filter '*.cs' -Recurse |
    ForEach-Object { $_.FullName })
if ($Editor) {
    $sources += @(Get-ChildItem (Join-Path $project 'Assets/Editor') -Filter '*.cs' -Recurse |
        Where-Object Name -notlike 'NinequeenGreyboxValidation*.cs' |
        ForEach-Object { $_.FullName })
}
if ($sources.Count -eq 0) { throw '没有找到要编译的 C# 源码。' }

function New-ResponseFile {
    param([string[]]$SourceFiles, [string]$OutputName, [bool]$WithEditor)

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('-target:library')
    $lines.Add('-langversion:9.0')
    $lines.Add('-nowarn:1591,0618,0414,0169,0433')
    $lines.Add('-define:UNITY_EDITOR,UNITY_EDITOR_WIN,UNITY_STANDALONE_WIN,UNITY_2021_2_OR_NEWER,UNITY_6000_0_OR_NEWER,UNITY_6000_3_OR_NEWER,NET_STANDARD,NET_STANDARD_2_1,NET5_0_OR_GREATER')
    $lines.Add('-out:"' + (Join-Path $env:TEMP $OutputName) + '"')
    $lines.Add('-reference:"' + (Join-Path $unityData 'NetStandard\ref\2.1.0\netstandard.dll') + '"')

    $engineDir = Join-Path $unityData 'Managed\UnityEngine'
    Get-ChildItem $engineDir -Filter '*.dll' | ForEach-Object {
        if (!$WithEditor -and $_.Name -like 'UnityEditor*') { return }
        $lines.Add('-reference:"' + $_.FullName + '"')
    }
    $lines.Add('-reference:"' + (Join-Path $unityData 'Managed\UnityEngine\UnityEngine.dll') + '"')

    # 工程插件：只引用托管 DLL。xLua 的运行时是原生 xlua.dll，C# 存根在 ThirdParty 里以源码形式参与编译。
    $plugins = Join-Path $project 'Assets/Plugins'
    if (Test-Path $plugins) {
        Get-ChildItem $plugins -Filter '*.dll' -Recurse | ForEach-Object {
            try {
                $null = [System.Reflection.AssemblyName]::GetAssemblyName($_.FullName)
                $lines.Add('-reference:"' + $_.FullName + '"')
            } catch {
                # 原生 DLL，跳过
            }
        }
    }

    $sourceListFile = Join-Path $env:TEMP ($OutputName + '.sources')
    Set-Content -LiteralPath $sourceListFile -Value $SourceFiles -Encoding utf8
    $lines.Add('@' + $sourceListFile)

    $rsp = Join-Path $env:TEMP ($OutputName + '.rsp')
    Set-Content -LiteralPath $rsp -Value $lines -Encoding utf8
    return $rsp
}

Write-Host '=== Emberwatch 类型检查 ===' -ForegroundColor Cyan
Write-Host ("源码 {0} 个（含编辑器脚本：{1}）" -f $sources.Count, $Editor)

$rsp = New-ResponseFile -SourceFiles $sources -OutputName 'Emberwatch-check' -WithEditor $Editor
$output = & (Join-Path $unityData 'MonoBleedingEdge\bin\mono.exe') $csc -noconfig -nostdlib+ "@$rsp" 2>&1
$exit = $LASTEXITCODE
$output | ForEach-Object { $_ }

if ($exit -eq 0) {
    Write-Host '编译通过。' -ForegroundColor Green
} else {
    Write-Host ("编译失败，退出码 {0}" -f $exit) -ForegroundColor Red
}
exit $exit

