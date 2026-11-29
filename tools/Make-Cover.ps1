#Requires -Version 7.0
<#
.SYNOPSIS
    从战斗截图生成 DLsite 商店用封面（600x400）与主视觉（1200x800）。

.DESCRIPTION
    取一张战斗截图，裁切到目标比例，叠加左侧暗角与标题文字。
    文字使用系统中文字体（微软雅黑），确保中文不出现方块。

.EXAMPLE
    pwsh -NoProfile -File tools/Make-Cover.ps1
#>
param(
    [string]$Source = 'E:\大战僵尸\unity\Emberwatch\Builds\shots-0.3.2\04-battle-mid.png',
    [string]$OutDir = 'E:\大战僵尸\unity\Emberwatch\Builds\release\art'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

if (!(Test-Path $Source)) { throw "找不到源图：$Source" }
if (!(Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

function New-Cover {
    param([string]$SourcePath, [int]$Width, [int]$Height, [string]$OutputPath, [float]$TitleSize)

    $source = [System.Drawing.Image]::FromFile($SourcePath)
    try {
        # 裁掉游戏内左侧信息面板，只保留战场，避免与封面文字打架。
        $cropX = [int]($source.Width * 0.235)
        $cropW = $source.Width - $cropX
        $cropH = $source.Height

        # 等比缩放并居中裁切，填满目标画布
        $scale = [Math]::Max($Width / $cropW, $Height / $cropH)
        $drawW = [int]($cropW * $scale)
        $drawH = [int]($cropH * $scale)
        $offsetX = [int](($Width - $drawW) / 2)
        $offsetY = [int](($Height - $drawH) / 2)

        $bmp = New-Object System.Drawing.Bitmap $Width, $Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $destRect = New-Object System.Drawing.Rectangle $offsetX, $offsetY, $drawW, $drawH
        $srcRect = New-Object System.Drawing.Rectangle $cropX, 0, $cropW, $cropH
        $g.DrawImage($source, $destRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)

        # 左侧到右侧的渐隐暗角，保证文字可读
        $rect = New-Object System.Drawing.Rectangle 0, 0, $Width, $Height
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect,
            [System.Drawing.Color]::FromArgb(238, 8, 16, 20),
            [System.Drawing.Color]::FromArgb(0, 8, 16, 20),
            [System.Drawing.Drawing2D.LinearGradientMode]::Horizontal)
        $g.FillRectangle($brush, $rect)
        $brush.Dispose()

        # 底部压暗
        $bottom = New-Object System.Drawing.Rectangle 0, ([int]($Height * 0.62)), $Width, ([int]($Height * 0.38))
        $bottomBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $bottom,
            [System.Drawing.Color]::FromArgb(0, 0, 0, 0),
            [System.Drawing.Color]::FromArgb(190, 0, 0, 0),
            [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
        $g.FillRectangle($bottomBrush, $bottom)
        $bottomBrush.Dispose()

        # 琥珀色装饰线
        $accent = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(253, 187, 99), [single][Math]::Max(2, $Height * 0.007))
        $g.DrawLine($accent, [int]($Width * 0.055), [int]($Height * 0.285), [int]($Width * 0.20), [int]($Height * 0.285))
        $accent.Dispose()

        $family = New-Object System.Drawing.FontFamily 'Microsoft YaHei'
        $labelFont = [System.Drawing.Font]::new($family, [single]($TitleSize * 0.24), [System.Drawing.FontStyle]::Bold)
        $titleFont = [System.Drawing.Font]::new($family, [single]$TitleSize, [System.Drawing.FontStyle]::Bold)
        $tagFont = [System.Drawing.Font]::new($family, [single]($TitleSize * 0.26), [System.Drawing.FontStyle]::Regular)

        $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(240, 236, 233, 215))
        $amber = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(253, 187, 99))
        $fog = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(225, 214, 222, 218))

        $left = [int]($Width * 0.055)
        $y = [int]($Height * 0.24)
        $g.DrawString('EMBERWATCH', $labelFont, $amber, $left, [single]($y - $TitleSize * 0.46))
        $g.DrawString('余烬渡口', $titleFont, $white, $left, [single]$y)
        $g.DrawString('卡牌 · 塔防 · Roguelite', $tagFont, $fog, $left, [single]($y + $TitleSize * 1.42))

        $bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Png)

        $labelFont.Dispose(); $titleFont.Dispose(); $tagFont.Dispose()
        $white.Dispose(); $amber.Dispose(); $fog.Dispose()
        $g.Dispose(); $bmp.Dispose()
    }
    finally {
        $source.Dispose()
    }
    Write-Host ("  {0}  ({1}x{2})" -f $OutputPath, $Width, $Height)
}

Write-Host '生成商店素材...'
New-Cover -SourcePath $Source -Width 600 -Height 400 `
    -OutputPath (Join-Path $OutDir 'cover-600x400.png') -TitleSize 58
New-Cover -SourcePath $Source -Width 1200 -Height 800 `
    -OutputPath (Join-Path $OutDir 'keyvisual-1200x800.png') -TitleSize 112
Write-Host "完成：$OutDir"

