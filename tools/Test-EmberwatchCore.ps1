#Requires -Version 7.0
# Emberwatch 核心规则冒烟测试：不需要 Unity，直接编译 Assets/Scripts 里的纯 C# 规则层。
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$scripts = Join-Path $project 'Assets/Scripts'
Add-Type -Path @((Join-Path $scripts 'RunState.cs'), (Join-Path $scripts 'ArmyCards.cs'))

$json = Get-Content -LiteralPath (Join-Path $project 'Assets/Resources/emberwatch_balance.json') -Raw -Encoding utf8
$options = [System.Text.Json.JsonSerializerOptions]::new()
$options.IncludeFields = $true
$balance = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $options)

$script:Failures = 0
function Assert-Result($Condition, $Message) {
    if (!$Condition) {
        $script:Failures++
        Write-Host "FAIL: $Message" -ForegroundColor Red
        throw $Message
    }
}

function Find-Card($Run, $Kind, $Unit = -1) {
    for ($index = 0; $index -lt $Run.Hand.Count; $index++) {
        $card = $Run.Hand[$index]
        if ($card.Kind -eq $Kind -and ($Unit -lt 0 -or $card.UnitIndex -eq $Unit)) { return $index }
    }
    return -1
}

function Play-Card($Run, $Kind, $Slot, $Unit = -1) {
    $index = Find-Card $Run $Kind $Unit
    Assert-Result ($index -ge 0) "No $Kind card for unit $Unit in hand."
    $before = $Run.Hand.Count
    Assert-Result ($Run.PlayCard($index, $Slot)) "Card refused for slot ${Slot}. $($Run.Status)"
    Assert-Result ($Run.Hand.Count -eq $before - 1) 'Card remained in hand after being played.'
}

function Resolve-Battle($Run) {
    Assert-Result ($Run.StartWave()) "Could not start battle. $($Run.Status)"
    Assert-Result ($Run.Enemies.Count -eq $Run.WaveTotal) 'Enemy formation was incomplete at battle start.'
    for ($step = 0; $step -lt 1500 -and $Run.Phase -eq [Emberwatch.RunPhase]::Battle; $step++) {
        $Run.Tick(0.1)
    }
    Assert-Result ($Run.Phase -ne [Emberwatch.RunPhase]::Battle) 'Battle exceeded 150 seconds.'
    '  Wave {0}/{1} | {2} | morale {3} | kills {4}/{5} | gold {6} | {7:F1}s | {8}' -f `
        ($Run.WaveIndex + 1), $balance.waves.Length, $Run.Phase, $Run.Health, $Run.WaveKills,
        $Run.WaveTotal, $Run.Gold, ($step / 10.0), $Run.Status
}

Write-Host "=== 配置自检 ===" -ForegroundColor Cyan
Assert-Result ($balance.units.Length -eq 6) 'Expected six units.'
Assert-Result ($balance.enemies.Length -eq 6) 'Expected six enemy types.'
Assert-Result ($balance.waves.Length -eq 8) 'Expected eight waves.'
foreach ($unit in $balance.units) {
    Assert-Result ([Emberwatch.UnitRules]::IsBody($unit.body)) "Unit $($unit.id) has an unknown body."
    Assert-Result ($null -ne [Emberwatch.UnitRules]::TraitOf($unit.trait)) "Unit $($unit.id) has an unknown trait."
}
foreach ($enemy in $balance.enemies) {
    Assert-Result ([Emberwatch.EnemyRules]::KindOf($enemy.id) -ne $null) "Enemy $($enemy.id) unmapped."
}
$kinds = @{}
foreach ($wave in $balance.waves) {
    $sum = 0
    foreach ($entry in $wave.roster) {
        Assert-Result ($null -ne ($balance.enemies | Where-Object { $_.id -eq $entry.id })) "Wave $($wave.name) references missing enemy $($entry.id)."
        $sum += $entry.count
        $kinds[$entry.id] = $true
    }
    Assert-Result ($sum -ge 5) "Wave $($wave.name) is too small."
}
Assert-Result ($kinds.Count -eq 6) 'All six enemy types should appear in the campaign.'
'  6 units, 6 enemies, 8 waves, all roster ids valid.'

Write-Host "=== 开局与手牌 ===" -ForegroundColor Cyan
$run = [Emberwatch.RunState]::new($balance)
Assert-Result (!$run.StartWave()) 'An empty army started a battle.'
Assert-Result (!$run.PlayCard(0, -1) -and $run.Hand.Count -eq 5 -and $run.Gold -eq $balance.startingGold) 'Invalid target consumed a card or gold.'
$warden = ($balance.units | ForEach-Object { $_.id }) | ForEach-Object -Begin { $i = 0 } -Process { if ($_ -eq 'warden') { return $i }; $i++ } | Select-Object -First 1
'  Hand: ' + (($run.Hand | ForEach-Object { $_.Title }) -join ', ')

Write-Host "=== 融合、军令与特性 ===" -ForegroundColor Cyan
Play-Card $run Recruit 1 $warden
Play-Card $run Recruit 1 $warden
Assert-Result ($run.Board[1].Rank -eq 2) 'A matching unit card did not fuse.'
$damage = $run.AttackDamage($run.Board[1])
Play-Card $run Drill 1
Assert-Result ($run.AttackDamage($run.Board[1]) -gt $damage) 'A drill card did not increase the chosen unit damage.'

# 誓火吟者的相邻增益
$chanterIndex = [Array]::FindIndex($balance.units, [Predicate[object]] { param($u) $u.id -eq 'chanter' })
$healerIndex = [Array]::FindIndex($balance.units, [Predicate[object]] { param($u) $u.id -eq 'healer' })
$run.GrantGold(999)
Assert-Result ($run.Purchase(5, $chanterIndex)) "Could not purchase chanter: $($run.Status)"
Assert-Result ($run.Purchase(6, $healerIndex)) "Could not purchase healer: $($run.Status)"
Assert-Result ($run.RallyBonus($run.Board[1]) -gt 0) 'Chanter did not project a rally bonus onto an adjacent ally.'
'  Rally bonus on warden: {0:P0}' -f $run.RallyBonus($run.Board[1])

Write-Host "=== 首战推进 ===" -ForegroundColor Cyan
Assert-Result ($run.StartWave() -and $run.Enemies.Count -eq $run.WaveTotal) 'Both formations should be ready at battle start.'
$enemy = $run.Enemies[0]
$beforeEnemy = $enemy.Progress
$beforeFriendly = $run.Board[1].Progress
$run.Tick(0.5)
Assert-Result ($enemy.Progress -gt $beforeEnemy -and $run.Board[1].Progress -lt $beforeFriendly) 'Both armies must advance simultaneously.'
while ($run.Phase -eq [Emberwatch.RunPhase]::Battle) { $run.Tick(0.25) }
Assert-Result ($run.Phase -eq [Emberwatch.RunPhase]::Reward) 'The opening battle should allow drafting.'
$handCount = $run.Hand.Count
$draftTitle = $run.RewardCard(2).Title
Assert-Result ($run.ClaimReward(2) -and !$run.ClaimReward(2)) 'Draft choice must be claimable exactly once.'
Assert-Result ($run.Hand.Count -eq $handCount + 2 -and $run.Hand[$handCount].Title -eq $draftTitle) 'The draft or reinforcement card was missing.'

$beforeSupply = $run.Gold
Play-Card $run Supply -1
Assert-Result ($run.Gold -gt $beforeSupply) 'The supply card did not grant gold.'

Write-Host "=== 八波全通（含治愈、誓火、穿刺）===" -ForegroundColor Cyan
$campaign = [Emberwatch.RunState]::new($balance)
$campaign.GrantGold(400)
# 有意识构筑：前排抗线，后排输出，辅以一名医者与一名吟者。
$plan = @(
    'spearman','warden','warden','scout','scout',
    'warden','warden','warden','healer','mortar',
    'mortar','warden','chanter','mortar','mortar'
)
for ($slot = 14; $slot -ge 0; $slot--) {
    $unitId = $plan[$slot]
    $unitIndex = [Array]::FindIndex($balance.units, [Predicate[object]] { param($u) $u.id -eq $unitId })
    Assert-Result ($unitIndex -ge 0) "Unknown unit id $unitId"
    Assert-Result ($campaign.Purchase($slot, $unitIndex)) "setup $unitId at $slot failed: $($campaign.Status)"
}
Assert-Result (($campaign.Board | Where-Object { $_ }).Count -eq 15) 'The curated army should fill the whole board.'
for ($round = 0; $round -lt $balance.waves.Length; $round++) {
    Resolve-Battle $campaign
    if ($campaign.Phase -eq [Emberwatch.RunPhase]::Victory) { break }
    Assert-Result ($campaign.Phase -eq [Emberwatch.RunPhase]::Reward) "Unexpected phase after battle $round"
    Assert-Result ($campaign.ClaimReward(0)) 'Expected a reinforcement after this battle.'
}
Assert-Result ($campaign.Phase -eq [Emberwatch.RunPhase]::Victory) 'A well-built army did not clear the campaign.'

Write-Host "=== 失败路线 ===" -ForegroundColor Cyan
$loss = [Emberwatch.RunState]::new($balance)
$pricey = 0
for ($i = 0; $i -lt $balance.units.Length; $i++) { if ($balance.units[$i].cost -gt $balance.units[$pricey].cost) { $pricey = $i } }
# 用一张当前买不起的牌验证拒绝路径：先把钱花到不够为止
$loss.GrantGold(0)
$spent = $false
for ($slot = 0; $slot -lt $loss.Board.Length -and !$spent; $slot++) {
    if ($loss.Gold -ge $balance.units[$pricey].cost) { [void]$loss.Purchase($slot, $pricey) }
    else { $spent = $true }
}
if (!$spent) {
    # 棋盘铺满仍未花完，则把便宜兵种铺满后继续
    for ($slot = 0; $slot -lt $loss.Board.Length -and !$spent; $slot++) {
        if ($null -eq $loss.Board[$slot]) { [void]$loss.Purchase($slot, $warden) }
        if ($loss.Gold -lt $balance.units[$pricey].cost) { $spent = $true }
    }
}
Assert-Result ($loss.Gold -lt $balance.units[$pricey].cost) "Test setup failed to exhaust gold (gold=$($loss.Gold), cost=$($balance.units[$pricey].cost))."
Assert-Result ($loss.Purchase(0, $pricey) -eq $false) 'Purchase should fail when gold is short.'
$loss.GrantGold(200)
$empty = -1
for ($slot = 0; $slot -lt $loss.Board.Length; $slot++) { if ($null -eq $loss.Board[$slot]) { $empty = $slot; break } }
Assert-Result ($empty -ge 0) 'No empty slot left for the defeat-path squad.'
Assert-Result ($loss.Purchase($empty, $warden)) "Could not buy warden after refill: $($loss.Status)"
for ($round = 0; $round -lt 20 -and $loss.Phase -ne [Emberwatch.RunPhase]::Defeat; $round++) {
    Resolve-Battle $loss
    if ($loss.Phase -eq [Emberwatch.RunPhase]::Reward) { [void]$loss.ClaimReward(0) }
}
Assert-Result ($loss.Phase -eq [Emberwatch.RunPhase]::Defeat) "A single squad should eventually be overwhelmed but ended as $($loss.Phase)."

Write-Host "=== 敌人行为 ===" -ForegroundColor Cyan
$probe = [Emberwatch.RunState]::new($balance)
$probe.GrantGold(200)
Assert-Result ($probe.Purchase(6, $warden))
$probe.StartWave()
for ($step = 0; $step -lt 300 -and $probe.Phase -eq [Emberwatch.RunPhase]::Battle; $step++) { $probe.Tick(0.05) }
'  Wave 1 probe reached {0} in {1}' -f $probe.Phase, '15s'
Assert-Result ($probe.WaveKills -gt 0) 'Defenders never killed anything in the probe.'

# 单独验证第二种敌人的冲刺标记：直接构造只含骑手的波次
$chargeBalance = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $options)
$chargeBalance.waves = @()
$chargeBalance.waves += [Emberwatch.WaveSpec]@{
    name = 'charger probe'; briefing = ''; clearGold = 0; spawnInterval = 0.5; healthScale = 1
    roster = @([Emberwatch.RosterEntry]@{ id = 'charger'; count = 4 })
}
$chargeRun = [Emberwatch.RunState]::new($chargeBalance)
$chargeRun.GrantGold(200)
Assert-Result ($chargeRun.Purchase(6, $warden))
Assert-Result ($chargeRun.StartWave())
$chargeSeen = $false
for ($step = 0; $step -lt 300 -and $chargeRun.Phase -eq [Emberwatch.RunPhase]::Battle; $step++) {
    $chargeRun.Tick(0.05)
    foreach ($foe in $chargeRun.Enemies) {
        if ($foe.Kind -eq [Emberwatch.EnemyKind]::Charger -and $foe.Charging) { $chargeSeen = $true }
    }
}
Assert-Result ($chargeSeen) 'Chargers never entered their charge window.'

Write-Host "=== 分裂与自爆 ===" -ForegroundColor Cyan
$splitBalance = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $options)
$splitBalance.waves = @()
$splitBalance.waves += [Emberwatch.WaveSpec]@{
    name = 'split probe'; briefing = ''; clearGold = 0; spawnInterval = 0.5; healthScale = 1
    roster = @([Emberwatch.RosterEntry]@{ id = 'splitter'; count = 3 })
}
$splitRun = [Emberwatch.RunState]::new($splitBalance)
$splitRun.GrantGold(200)
foreach ($slot in @(5, 6, 7, 8, 9)) { [void]$splitRun.Purchase($slot, $warden) }
Assert-Result ($splitRun.StartWave())
$maxSeen = $splitRun.Enemies.Count
for ($step = 0; $step -lt 900 -and $splitRun.Phase -eq [Emberwatch.RunPhase]::Battle; $step++) {
    $splitRun.Tick(0.05)
    if ($splitRun.Enemies.Count -gt $maxSeen) { $maxSeen = $splitRun.Enemies.Count }
}
Assert-Result ($maxSeen -ge 3) 'Splitters never divided into children.'
'  Split probe peaked at {0} live enemies from 3 parents.' -f $maxSeen

Assert-Result ($script:Failures -eq 0) "$($script:Failures) assertion(s) failed."
'Emberwatch core checks passed.'
