#Requires -Version 7.0
<#
.SYNOPSIS
    验证卡牌拖拽：按住卡牌拖到战场上、在拖拽过程中截图（应看到可放置格位发光、
    不可放置格位变灰、以及跟随鼠标的卡牌残影），松手后再截一张确认部署成功。
#>
param(
    [string]$Exe = 'E:\大战僵尸\unity\Emberwatch\Builds\Windows-0.3.2\Emberwatch.exe',
    [string]$OutDir = 'E:\大战僵尸\unity\Emberwatch\Builds\shots-drag'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Win32 -Name Drag -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
[DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
'@

function Get-ClientOrigin($hwnd) {
    $point = New-Object Win32.Drag+POINT
    [void][Win32.Drag]::ClientToScreen($hwnd, [ref]$point)
    return $point
}
function Get-ClientSize($hwnd) {
    $rect = New-Object Win32.Drag+RECT
    [void][Win32.Drag]::GetClientRect($hwnd, [ref]$rect)
    return @(($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top))
}
function Move-To($hwnd, [int]$x, [int]$y) {
    $origin = Get-ClientOrigin $hwnd
    [void][Win32.Drag]::SetCursorPos($origin.X + $x, $origin.Y + $y)
}
function Save-Shot($hwnd, [string]$path) {
    $origin = Get-ClientOrigin $hwnd
    $size = Get-ClientSize $hwnd
    $bmp = New-Object System.Drawing.Bitmap $size[0], $size[1]
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($origin.X, $origin.Y, 0, 0, $bmp.Size)
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "  saved $path"
}

if (!(Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
Get-Process Emberwatch -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

$playerLog = "$env:USERPROFILE\AppData\LocalLow\Emberwatch\Emberwatch\Player.log"
Remove-Item $playerLog -ErrorAction SilentlyContinue

$proc = Start-Process -FilePath $Exe -PassThru
for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 500
    $proc.Refresh()
    if (!$proc.HasExited -and $proc.MainWindowHandle -ne 0) { break }
}
if ($proc.HasExited) { throw '游戏启动失败。' }
$hwnd = $proc.MainWindowHandle
Start-Sleep -Seconds 3

$slotLine = $null
for ($i = 0; $i -lt 20 -and !$slotLine; $i++) {
    $slotLine = (Select-String -Path $playerLog -Pattern 'Emberwatch slots:' -ErrorAction SilentlyContinue | Select-Object -First 1).Line
    if (!$slotLine) { Start-Sleep -Milliseconds 400 }
}
if (!$slotLine) { throw '没找到格位坐标。' }
$slots = @{}
foreach ($m in [regex]::Matches($slotLine, '(\d+)=(\d+),(\d+)')) {
    $slots[[int]$m.Groups[1].Value] = @([int]$m.Groups[2].Value, [int]$m.Groups[3].Value)
}

$size = Get-ClientSize $hwnd
function Gui([int]$x, [int]$y) { return @([int]($x * ($size[0] / 1440.0)), [int]($y * ($size[1] / 810.0))) }
$cardStart = Gui 440 704
$targetSlot = $slots[7]

[void][Win32.Drag]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 300
Move-To $hwnd $cardStart[0] $cardStart[1]
Start-Sleep -Milliseconds 300
Save-Shot $hwnd (Join-Path $OutDir '01-before-drag.png')

# 按下并拖到战场上，途中分几步移动，让 IMGUI 收到 MouseDrag 事件
[Win32.Drag]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 200
for ($step = 1; $step -le 10; $step++) {
    $x = [int]($cardStart[0] + ($targetSlot[0] - $cardStart[0]) * $step / 10)
    $y = [int]($cardStart[1] + ($targetSlot[1] - $cardStart[1]) * $step / 10)
    Move-To $hwnd $x $y
    Start-Sleep -Milliseconds 70
}
Start-Sleep -Milliseconds 300
Save-Shot $hwnd (Join-Path $OutDir '02-drag-hover-valid.png')

# 再拖到一个已占用/无效的思路：先看有效态，然后松手
[Win32.Drag]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 700
Save-Shot $hwnd (Join-Path $OutDir '03-after-drop.png')

Get-Process Emberwatch -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Host "截图目录：$OutDir"
