#Requires -Version 7.0
<#
.SYNOPSIS
    定位本机的 Unity 编辑器。供其他脚本 dot-source 使用。

.DESCRIPTION
    查找顺序：
      1. 环境变量 UNITY_EDITOR_PATH
      2. 工程 ProjectVersion.txt 里记录的版本，在常见安装目录下找
      3. 常见安装目录下任意可用版本（兜底，并在控制台给出提示）

    换电脑开发时只要把 UNITY_EDITOR_PATH 指向新机器的 Unity.exe 即可，
    不需要改脚本。
#>

function Get-ProjectUnityVersion {
    param([string]$ProjectRoot)

    $versionFile = Join-Path $ProjectRoot 'ProjectSettings/ProjectVersion.txt'
    if (Test-Path $versionFile) {
        $match = Select-String -Path $versionFile -Pattern '^m_EditorVersion:\s*(.+)$'
        if ($match) { return $match.Matches[0].Groups[1].Value.Trim() }
    }
    return '6000.3.29f1'
}

function Resolve-UnityEditor {
    param(
        [string]$ProjectRoot,
        [string]$PreferredVersion
    )

    if (!$PreferredVersion) { $PreferredVersion = Get-ProjectUnityVersion -ProjectRoot $ProjectRoot }

    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($env:UNITY_EDITOR_PATH) { $candidates.Add($env:UNITY_EDITOR_PATH) }

    $roots = @(
        'E:\Unity',
        'D:\Unity',
        'C:\Unity',
        'C:\Program Files\Unity\Hub\Editor',
        'C:\Program Files\Unity',
        "$env:LOCALAPPDATA\Unity\Hub\Editor",
        "$env:ProgramFiles\Unity\Hub\Editor"
    )
    foreach ($root in $roots) {
        $candidates.Add((Join-Path $root "$PreferredVersion\Editor\Unity.exe"))
    }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) {
            return (Resolve-Path $candidate).Path
        }
    }

    # 兜底：任意已安装版本
    foreach ($root in $roots) {
        if (!(Test-Path $root)) { continue }
        $found = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
            ForEach-Object { Join-Path $_.FullName 'Editor\Unity.exe' } |
            Where-Object { Test-Path $_ } |
            Select-Object -First 1
        if ($found) {
            Write-Warning "未找到 Unity $PreferredVersion，改用 $found"
            return (Resolve-Path $found).Path
        }
    }

    throw @"
找不到 Unity 编辑器。
请安装 Unity $PreferredVersion，或设置环境变量指向已有的编辑器：
  `$env:UNITY_EDITOR_PATH = 'C:\Program Files\Unity\Hub\Editor\$PreferredVersion\Editor\Unity.exe'
"@
}

function Get-UnityDataPath {
    param([string]$UnityExe)
    return Join-Path (Split-Path $UnityExe) 'Data'
}
