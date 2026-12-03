#Requires -Version 7.0
param(
    [ValidateSet('All', 'Prologue', 'Pressure', 'Matchups')]
    [string]$Suite = 'All',
    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$src = Join-Path $project 'Source/Ninequeen'
if (-not ('Ninequeen.Battle.BattleSession' -as [type])) {
    Add-Type -Path @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File | Select-Object -ExpandProperty FullName)
}
. (Join-Path $PSScriptRoot 'Read-9queenConfig.ps1')
$content = Import-NinequeenContent $project
$results = [ordered]@{ prologue = @(); pressure = @(); matchups = @() }

function Complete-Wave($Session) {
    $combat = $Session.Combat
    if ($null -eq $combat) { throw "$($Session.Build.Stage.id) 第 $($Session.WaveNumber) 波未创建 2D 战斗" }
    $wave = $Session.WaveNumber
    $startStrength = $combat.ArmyStrength
    $null = $Session.SetPrincessCommand('Advance')
    $Session.TickUntilWaveEnd()
    if (!$combat.IsOver) { throw "$($Session.Build.Stage.id) 第 $wave 波超时 $($combat.Diagnostics())" }
    [pscustomobject]@{
        wave = $wave; phase = "$($Session.Build.Phase)"
        hp = $Session.Build.PrincessHealth; maxHp = $Session.Build.PrincessMaxHealth
        seconds = [math]::Round($combat.TickCount * [Ninequeen.Battle.Battle2D]::TickSeconds, 2)
        deployed = $startStrength.FriendlyActiveUnits - 1; reserves = $startStrength.FriendlyReserveUnits
        enemies = $startStrength.EnemyPendingUnits; enemyKills = $combat.EnemyDeaths
        friendlyDeaths = $combat.FriendlyDeaths; attacks = $combat.TotalSwings
        gold = $Session.Build.Gold; combatGold = $combat.GoldEarned
    }
}

function Place-PrologueCard($Session) {
    $grid = $Session.Build.Grid
    $choices = foreach ($card in $Session.Build.Hand) {
        if ($card.type -eq 'Troop' -or ($card.type -eq 'Tower' -and $card.damage -gt 0)) {
            $firstRanks = [math]::Min($card.baseUnitCount, [Ninequeen.Battle.Battlefield2DConfig]::MaxActiveTroopsPerCell)
            [pscustomobject]@{ Card = $card; Score = $card.damage * $firstRanks / [math]::Max($card.interval, 0.1) }
        }
    }
    foreach ($choice in ($choices | Sort-Object -Property Score -Descending -Stable)) {
        $reason = ''
        foreach ($cell in $grid.AllCells()) {
            if ($cell.Occupied -or !$Session.Build.CanPlace($choice.Card.id, $cell.Pos, [ref]$reason)) { continue }
            return ($Session.Play($choice.Card.id, $cell.Pos) -eq 'Ok')
        }
        foreach ($cell in $grid.AllCells()) {
            if (!$cell.Occupied -or !$Session.Build.CanPlace($choice.Card.id, $cell.Pos, [ref]$reason)) { continue }
            return ($Session.Play($choice.Card.id, $cell.Pos) -eq 'Ok')
        }
    }
    return $false
}

function Run-Prologue($Stage) {
    $session = [Ninequeen.Battle.BattleSession]::new($Stage, $content.Enemies)
    $waves = [System.Collections.Generic.List[object]]::new()
    if ($session.Play('princess', [Ninequeen.Battle.GridPos]::new(2, 2)) -ne 'Ok') { throw "公主布防失败 $($Stage.id)" }
    $grid = $session.Build.Grid
    while (!$session.Finished) {
        if ($session.Build.Phase -eq 'Reward' -and $session.ChooseReward(0) -ne 'Ok') { throw "无法领取波次奖励 $($Stage.id)" }
        if ($session.Build.Phase -eq 'Expand') {
            $next = $grid.AllCells() | Where-Object { $grid.CanUnlock($_.Pos) } | Select-Object -First 1
            $before = @($grid.AllCells() | Where-Object { $grid.IsUnlocked($_.Pos) }).Count
            if (!$next -or !$session.Build.Expand($next.Pos)) { throw "无法扩张 $($Stage.id)" }
            $after = @($grid.AllCells() | Where-Object { $grid.IsUnlocked($_.Pos) }).Count
            if ($after -ne $before + 1 -or $grid.CellCount -ne 25) { throw "扩张必须只增加一个已解锁格 $($Stage.id)" }
        }
        while ($session.Build.Phase -eq 'Build') {
            if (Place-PrologueCard $session) { continue }
            if ($session.Build.Hand.Count -le $Stage.handKeepLimit) {
                $session.ForceStart()
                break
            }
            if ($session.Sell(0) -ne 'Ok') { throw "无法卖牌 $($Stage.id)" }
        }
        $waves.Add((Complete-Wave $session))
    }
    # Pressure tuning deliberately permits a build to lose; settling deterministically is mandatory.
    [pscustomobject]@{ id = $Stage.id; phase = "$($session.Build.Phase)"; waves = $waves.ToArray() }
}

function New-PulsedWave([int]$Count, [string[]]$EnemyIds, $Scenario) {
    $pulses = for ($offset = 0; $offset -lt $Count; $offset += $Scenario.pulseSize) {
        $size = [math]::Min($Scenario.pulseSize, $Count - $offset)
        $roster = for ($i = 0; $i -lt $size; $i++) {
            @{ id = $EnemyIds[($offset + $i) % $EnemyIds.Count]; count = 1 }
        }
        @{
            delay = $(if ($offset -eq 0) { 0 } else { $Scenario.pulseDelay })
            interval = $Scenario.withinPulseInterval
            roster = @($roster)
        }
    }
    @{ name = "压力 $Count"; pulses = @($pulses); clearGold = 0 }
}

function Run-Board($Build, $Scenario, [int[]]$WaveSizes, [string[]]$EnemyIds) {
    $deck = [System.Collections.Generic.List[string]]::new()
    foreach ($placement in $Build.placements) {
        if ($content.Cards[$placement.card].type -ne 'Princess') { $deck.Add($placement.card) }
    }
    $leftover = [int]$content.Factions.economy.handKeepLimit
    if ($deck.Count -eq 0) { throw "构筑 $($Build.id) 缺少非公主卡" }
    for ($i = 0; $i -lt $leftover; $i++) { $deck.Add($deck[0]) }
    $definition = [pscustomobject]@{
        id = $Build.id; faction = $Build.faction; startGold = $Scenario.startGold
        startingHand = $deck.Count; drawPerWave = 0; expandEvery = 0
        pool = @($Build.placements.card | Select-Object -Unique); deck = $deck.ToArray()
        waves = @($WaveSizes | ForEach-Object { New-PulsedWave $_ $EnemyIds $Scenario })
    }
    $stage = New-NinequeenStage $content $definition
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $content.Enemies)
    foreach ($placement in $Build.placements) {
        $pos = [Ninequeen.Battle.GridPos]::new($placement.x, $placement.y)
        $card = $content.Cards[$placement.card]
        $played = if ($card.type -eq 'Tome') { $session.PlayTome($card.id, $pos) } else { $session.Play($card.id, $pos) }
        if ($played -ne 'Ok') { throw "构筑 $($Build.id) 无法放置 $($placement.card) 于 $pos，$played" }
    }

    $waves = [System.Collections.Generic.List[object]]::new()
    while (!$session.Finished) {
        if ($session.Build.Phase -eq 'Reward' -and $session.ChooseReward(0) -ne 'Ok') { throw "无法领取波次奖励 $($Build.id)" }
        while ($session.Build.Phase -eq 'Build' -and $session.Build.Hand.Count -gt $stage.handKeepLimit) {
            if (Place-PrologueCard $session) { continue }
            $sell = -1
            for ($index=0; $index -lt $session.Build.Hand.Count; $index++) {
                if ($session.Build.Hand[$index].type -ne 'Princess' -or
                    ($session.Build.Hand[$index].allowPrincessStacking -and $session.Build.Grid.HasPrincess)) { $sell=$index; break }
            }
            if ($sell -lt 0 -or $session.Sell($sell) -ne 'Ok') { throw "构筑 $($Build.id) 无法处理下一年手牌" }
        }
        if ($session.Build.Phase -eq 'Build') { $session.ForceStart() }
        $waves.Add((Complete-Wave $session))
    }
    $last = $waves[$waves.Count - 1]
    [pscustomobject]@{
        id = $Build.id; phase = "$($session.Build.Phase)"; hp = $last.hp; maxHp = $last.maxHp
        gold = $last.gold
        enemyKills = ($waves | Measure-Object -Property enemyKills -Sum).Sum
        friendlyDeaths = ($waves | Measure-Object -Property friendlyDeaths -Sum).Sum
        totalSeconds = [math]::Round(($waves | Measure-Object -Property seconds -Sum).Sum, 2)
        waves = $waves.ToArray()
    }
}

if ($Suite -in 'All', 'Prologue') {
    $results.prologue = @(foreach ($definition in $content.Prologue.stages) {
        Run-Prologue (New-NinequeenStage $content $definition)
    })
    foreach ($stage in $results.prologue) {
        Write-Host "=== $($stage.id) | $($stage.phase)"
        Write-Host ($stage.waves | Format-Table wave, phase, hp, seconds, deployed, reserves, enemies, enemyKills, friendlyDeaths, gold | Out-String)
    }
}

if ($Suite -in 'All', 'Pressure') {
    $scenario = $content.Factions.pressure
    $build = [pscustomobject]@{ id = 'pressure'; faction = 'void'; placements = $scenario.placements }
    $results.pressure = @(foreach ($count in $scenario.firstEnemyCount..$scenario.lastEnemyCount) {
        $run = Run-Board $build $scenario @($count) @($scenario.enemyId)
        $run.waves[0]
    })
    Write-Host '=== 固定阵容压力扫描'
    Write-Host ($results.pressure | Format-Table enemies, phase, hp, seconds, enemyKills, friendlyDeaths | Out-String)
    $damagedWins = @($results.pressure | Where-Object { $_.phase -eq 'Victory' -and $_.hp -lt $_.maxHp })
    $biggestDrop = 0
    for ($i = 1; $i -lt $results.pressure.Count; $i++) {
        $biggestDrop = [math]::Max($biggestDrop, $results.pressure[$i - 1].hp - $results.pressure[$i].hp)
    }
    $results.pressureSummary = [ordered]@{
        damagedWins = $damagedWins.Count; maximumAdjacentHpDrop = $biggestDrop
        firstDefeat = ($results.pressure | Where-Object phase -eq 'Defeat' | Select-Object -First 1).enemies
    }
    # The old residual-HP thresholds belonged to the previous enemy stats. Retain raw
    # outcomes here; paired Greed probes report pressure and frontline losses explicitly.
    foreach ($run in $results.pressure) {
        if ($run.combatGold -gt $content.Battlefield.battleGoldCap -or $run.hp -lt 0) {
            throw "压力推演违反经济/生命护栏：$($run.enemies)名敌人"
        }
    }
}

if ($Suite -in 'All', 'Matchups') {
    $scenario = $content.Factions.matchup
    $results.matchups = @(foreach ($build in $scenario.builds) {
        Run-Board $build $scenario $scenario.waveSizes $scenario.enemyIds
    })
    foreach ($run in $results.matchups) {
        Write-Host "=== $($run.id) | $($run.phase) | HP $($run.hp)/$($run.maxHp) | 金币 $($run.gold)"
        Write-Host ($run.waves | Format-Table wave, phase, hp, seconds, deployed, reserves, enemies, enemyKills, friendlyDeaths, gold | Out-String)
    }
    Write-Host ($results.matchups | Format-Table id, phase, hp, maxHp, gold, enemyKills, friendlyDeaths, totalSeconds | Out-String)
}

if ($ReportPath) {
    $results | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $ReportPath -Encoding utf8
}
