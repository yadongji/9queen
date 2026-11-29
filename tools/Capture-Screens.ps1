#Requires -Version 7.0
<#
.SYNOPSIS
    自动操作 Emberwatch 打一场会战并抓图，用于人工验收与商店素材。

.DESCRIPTION
    通过 Win32 消息向游戏窗口发送鼠标点击：
      1. 依次把前几张部队牌部署到指定格位
      2. 点击「两军出阵」
      3. 等待数秒后抓取战斗画面
      4. 再抓一张战后/奖励画面

    坐标基于 1440x810 的 GUI 逻辑坐标，按窗口实际尺寸等比换算。
#>
param(
    [string]$Exe = 'E:\大战僵尸\unity\Emberwatch\Builds\Windows-0.3.2\Emberwatch.exe',
    [string]$OutDir = 'E:\大战僵尸\unity\Emberwatch\Builds\shots-0.3.2'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace Win32 -Name Input -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
[DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
'@

$MOUSEEVENTF_LEFTDOWN = 0x0002
$MOUSEEVENTF_LEFTUP = 0x0004

function Get-ClientOrigin($hwnd) {
    $point = New-Object Win32.Input+POINT
    [void][Win32.Input]::ClientToScreen($hwnd, [ref]$point)
    return $point
}

function Get-ClientSize($hwnd) {
    $rect = New-Object Win32.Input+RECT
    [void][Win32.Input]::GetClientRect($hwnd, [ref]$rect)
    return @(($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top))
}

function Click-At($hwnd, [int]$x, [int]$y) {
    $origin = Get-ClientOrigin $hwnd
    [void][Win32.Input]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 120
    [void][Win32.Input]::SetCursorPos($origin.X + $x, $origin.Y + $y)
    Start-Sleep -Milliseconds 60
    [Win32.Input]::mouse_event($MOUSEEVENTF_LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 40
    [Win32.Input]::mouse_event($MOUSEEVENTF_LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 220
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

Write-Host '启动游戏...'
$proc = Start-Process -FilePath $Exe -PassThru
for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 500
    $proc.Refresh()
    if (!$proc.HasExited -and $proc.MainWindowHandle -ne 0) { break }
}
if ($proc.HasExited) { throw '游戏启动后立即退出。' }
$hwnd = $proc.MainWindowHandle
Write-Host ("窗口句柄 {0}，标题 '{1}'" -f $hwnd, $proc.MainWindowTitle)
Start-Sleep -Seconds 3

# 格位屏幕坐标由游戏自己打印，镜头或分辨率变化时会自动跟着变。
$slotLine = $null
for ($i = 0; $i -lt 20 -and !$slotLine; $i++) {
    $slotLine = (Select-String -Path $playerLog -Pattern 'Emberwatch slots:' -ErrorAction SilentlyContinue |
        Select-Object -First 1).Line
    if (!$slotLine) { Start-Sleep -Milliseconds 400 }
}
if (!$slotLine) { throw '没能在日志里找到格位坐标。' }

$slots = @{}
foreach ($m in [regex]::Matches($slotLine, '(\d+)=(\d+),(\d+)')) {
    $slots[[int]$m.Groups[1].Value] = @([int]$m.Groups[2].Value, [int]$m.Groups[3].Value)
}
Write-Host ("读取到 {0} 个格位坐标" -f $slots.Count)

# 窗口尺寸换算：GUI 逻辑坐标 1440x810 → 实际客户区
$size = Get-ClientSize $hwnd
$scaleX = $size[0] / 1440.0
$scaleY = $size[1] / 810.0
Write-Host ("客户区 {0}x{1}，缩放 {2:F2}x{3:F2}" -f $size[0], $size[1], $scaleX, $scaleY)
function Gui([int]$x, [int]$y) { return @([int]($x * $scaleX), [int]($y * $scaleY)) }

Save-Shot $hwnd (Join-Path $OutDir '01-build.png')

# 手牌每次出牌后会左移，所以固定点第一张牌的位置即可稳定出牌。
$firstCard = @(440, 704)
$plan = @(
    @{ Slot = 7 },    # 灰槊卫 → 中列前排
    @{ Slot = 12 },   # 灰槊卫 → 中列后排
    @{ Slot = 8 },    # 巡炬手 → 右列中排
    @{ Slot = 11 },   # 鸣炉炮 → 左列后排
    @{ Slot = 13 }    # 巡炬手 → 右列后排
)
foreach ($step in $plan) {
    $pt = (Gui $firstCard[0] $firstCard[1])
    Click-At $hwnd $pt[0] $pt[1]
    Start-Sleep -Milliseconds 280
    $cell = $slots[$step.Slot]
    $tp = (Gui $cell[0] $cell[1])
    Click-At $hwnd $tp[0] $tp[1]
    Start-Sleep -Milliseconds 200
}
Start-Sleep -Milliseconds 400
Save-Shot $hwnd (Join-Path $OutDir '02-deploy.png')

# 两军出阵
Click-At $hwnd (Gui 180 697)[0] (Gui 180 697)[1]
Start-Sleep -Milliseconds 250
Save-Shot $hwnd (Join-Path $OutDir '03-battle-early.png')
Start-Sleep -Milliseconds 550
Save-Shot $hwnd (Join-Path $OutDir '04-battle-mid.png')
Start-Sleep -Milliseconds 900
Save-Shot $hwnd (Join-Path $OutDir '05-battle-late.png')
Start-Sleep -Seconds 3
Save-Shot $hwnd (Join-Path $OutDir '06-after.png')

Write-Host '关闭游戏...'
Get-Process Emberwatch -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Host "截图目录：$OutDir"

