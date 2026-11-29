#Requires -Version 7.0
# 平衡探测：用"贪婪构筑"策略反复推演，统计每波存活与通关率。
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$scripts = Join-Path $project 'Assets/Scripts'
Add-Type -Path @((Join-Path $scripts 'RunState.cs'), (Join-Path $scripts 'ArmyCards.cs'))

$json = Get-Content -LiteralPath (Join-Path $project 'Assets/Resources/emberwatch_balance.json') -Raw -Encoding utf8
$options = [System.Text.Json.JsonSerializerOptions]::new()
$options.IncludeFields = $true
$balance = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $options)

function Get-UnitIndex([string] $Id) {
    for ($i = 0; $i -lt $balance.units.Length; $i++) { if ($balance.units[$i].id -eq $Id) { return $i } }
    return -1
}

# 贪婪策略：先补空位并尽量融合升阶，有余钱再用军令强化。
function Build-Army($Run) {
    $guard = 0
    while ($Run.Phase -eq [Emberwatch.RunPhase]::Build -and $guard -lt 60) {
        $guard++
        $played = $false
        for ($i = 0; $i -lt $Run.Hand.Count; $i++) {
            $card = $Run.Hand[$i]
            if ($card.Kind -eq [Emberwatch.CardKind]::Supply -or $card.Kind -eq [Emberwatch.CardKind]::Rally) {
                if ($Run.CanPlayCard($i, -1)) { [void]$Run.PlayCard($i, -1); $played = $true; break }
                continue
            }
            if ($card.Kind -eq [Emberwatch.CardKind]::Drill) {
                for ($slot = 0; $slot -lt $Run.Board.Length; $slot++) {
                    if ($Run.CanPlayCard($i, $slot)) { [void]$Run.PlayCard($i, $slot); $played = $true; break }
                }
                if ($played) { break }
                continue
            }
            # 先找能融合的目标（升阶比铺开更划算），再补空位。
            for ($slot = 0; $slot -lt $Run.Board.Length; $slot++) {
                if ($Run.CanPlayCard($i, $slot) -and $null -ne $Run.Board[$slot]) {
                    [void]$Run.PlayCard($i, $slot); $played = $true; break
                }
            }
            if ($played) { break }
            for ($slot = 0; $slot -lt $Run.Board.Length; $slot++) {
                if ($Run.CanPlayCard($i, $slot)) {
                    [void]$Run.PlayCard($i, $slot); $played = $true; break
                }
            }
            if ($played) { break }
        }
        if (!$played) { break }
    }
}

$results = @()
$waveStats = @{}
for ($trial = 0; $trial -lt 40; $trial++) {
    $run = [Emberwatch.RunState]::new($balance)
    $row = [ordered]@{ Trial = $trial; Reached = 0; Won = $false; Morale = 0 }
    for ($wave = 0; $wave -lt $balance.waves.Length; $wave++) {
        Build-Army $run
        if ($run.Phase -ne [Emberwatch.RunPhase]::Build) { break }
        [void]$run.StartWave()
        for ($step = 0; $step -lt 2000 -and $run.Phase -eq [Emberwatch.RunPhase]::Battle; $step++) { $run.Tick(0.1) }
        $row.Reached = $wave + 1
        $row.Morale = $run.Health
        if (!$waveStats.ContainsKey($wave + 1)) { $waveStats[$wave + 1] = @{ Loss = 0; Kills = 0; Trials = 0 } }
        $waveStats[$wave + 1].Trials++
        $waveStats[$wave + 1].Kills += $run.WaveKills
        if ($run.Phase -eq [Emberwatch.RunPhase]::Victory) { $row.Won = $true; break }
        if ($run.Phase -eq [Emberwatch.RunPhase]::Defeat) { break }
        if ($run.Phase -eq [Emberwatch.RunPhase]::Reward) { [void]$run.ClaimReward(0) }
    }
    $results += [pscustomobject]$row
}

Write-Host "=== 40 次贪婪推演 ===" -ForegroundColor Cyan
$results | Group-Object Reached | Sort-Object { [int]$_.Name } | ForEach-Object {
    '  止步第 {0} 波：{1} 次' -f $_.Name, $_.Count
}
$wins = ($results | Where-Object { $_.Won }).Count
$avgReached = ($results | Measure-Object Reached -Average).Average
'Won: {0}/{1}   Avg reached: {2:F2}   Final morale avg: {3:F1}' -f
    $wins, $results.Count, $avgReached, ($results | Measure-Object Morale -Average).Average
''
'Per-wave average kills (of total):'
foreach ($key in ($waveStats.Keys | Sort-Object)) {
    $stat = $waveStats[$key]
    $spec = $balance.waves[$key - 1]
    $total = ($spec.roster | Measure-Object -Property count -Sum).Sum
    '  Wave {0} {1,-6} kills {2,5:F1} / {3,3}   reached {4,2}/{5}' -f
        $key, $spec.name, ($stat.Kills / $stat.Trials), $total, $stat.Trials, $results.Count
}
