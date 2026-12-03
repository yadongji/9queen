#Requires -Version 7.0
# 9queen 战斗内核冒烟测试：不启动 Unity，直接编译 Source/Ninequeen 下的纯 C# 规则层。
$ErrorActionPreference = 'Stop'

# .NET's dynamic PGO may allocate profiling metadata inside an otherwise allocation-free
# sample. Run the probe in a fresh process without that runtime instrumentation;
# the Unity/Mono game code is unchanged, and all gameplay assertions still run.
if ($env:DOTNET_TieredPGO -ne '0' -or $env:DOTNET_TieredCompilation -ne '0') {
    $previousPgo = $env:DOTNET_TieredPGO
    $previousTiering = $env:DOTNET_TieredCompilation
    try {
        $env:DOTNET_TieredPGO = '0'
        $env:DOTNET_TieredCompilation = '0'
        & (Join-Path $PSHOME 'pwsh.exe') -NoProfile -File $PSCommandPath
        $probeExitCode = $LASTEXITCODE
    } finally {
        [Environment]::SetEnvironmentVariable('DOTNET_TieredPGO', $previousPgo, 'Process')
        [Environment]::SetEnvironmentVariable('DOTNET_TieredCompilation', $previousTiering, 'Process')
    }
    exit $probeExitCode
}
Write-Host 'Performance context: DOTNET_TieredPGO=0, DOTNET_TieredCompilation=0 (fresh process; excludes runtime profiling metadata).'

$project = Split-Path -Parent $PSScriptRoot
$src = Join-Path $project 'Source/Ninequeen'
$sources = @(Get-ChildItem $src -Filter '*.cs' | ForEach-Object { $_.FullName })
$greedChecks = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'NinequeenGreed*Checks.cs' -File | ForEach-Object FullName)
$towerFactionChecks = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'NinequeenTowerFaction*Checks.cs' -File | ForEach-Object FullName)
$towerResonanceChecks = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'NinequeenTowerResonance*.cs' -File | ForEach-Object FullName)
Add-Type -Path ($sources + (Join-Path $PSScriptRoot 'NinequeenScaleBenchmark.cs') + $greedChecks +
    (Join-Path $PSScriptRoot 'NinequeenTowerChecks.cs') + $towerFactionChecks + $towerResonanceChecks + (Join-Path $PSScriptRoot 'NinequeenAdventure18Checks.cs') +
    (Join-Path $PSScriptRoot 'NinequeenAdventure18Probe.cs') + (Join-Path $PSScriptRoot 'NinequeenAdventureGrowthChecks.cs'))

$script:Failures = 0

function Assert-True($Condition, $Message) {
    if (!$Condition) {
        Write-Host "  FAIL: $Message" -ForegroundColor Red
        throw $Message
    }
}

function New-Card {
    param(
        [string]$Id, [string]$Name, [string]$Type, [int]$Cost,
        [int]$Health = 0, [int]$Damage = 0, [float]$Range = 1, [float]$Interval = 1,
        [string]$Aura = '', [float]$AuraPower = 0, [float]$Splash = 0, [int]$Expand = 0
    )
    $card = [Ninequeen.Battle.CardSpec]::new()
    $card.id = $Id
    $card.name = $Name
    $card.type = [Ninequeen.Battle.CardType]$Type
    $card.cost = $Cost
    $card.health = $Health
    $card.damage = $Damage
    $card.range = $Range
    $card.interval = $Interval
    $card.aura = $Aura
    $card.auraPower = $AuraPower
    $card.splash = $Splash
    $card.expand = $Expand
    return $card
}

function New-Enemy {
    param(
        [string]$Id, [string]$Name, [string]$Faction = 'red',
        [int]$Health = 10, [int]$Damage = 2, [float]$Speed = 0.8,
        [float]$Interval = 1, [float]$Armor = 0
    )
    $enemy = [Ninequeen.Battle.EnemySpec]::new()
    $enemy.id = $Id
    $enemy.name = $Name
    $enemy.faction = $Faction
    $enemy.health = $Health
    $enemy.damage = $Damage
    $enemy.speed = $Speed
    $enemy.interval = $Interval
    $enemy.armor = $Armor
    return $enemy
}

function New-Wave {
    param([string]$Name, [hashtable]$Roster, [float]$SpawnInterval = 0.4, [int]$ClearGold = 5)
    $wave = [Ninequeen.Battle.WaveSpec]::new()
    $wave.name = $Name
    $wave.spawnInterval = $SpawnInterval
    $wave.clearGold = $ClearGold
    $list = [System.Collections.Generic.List[Ninequeen.Battle.WaveEntry]]::new()
    foreach ($key in $Roster.Keys) {
        $entry = [Ninequeen.Battle.WaveEntry]::new()
        $entry.id = $key
        $entry.count = $Roster[$key]
        $list.Add($entry)
    }
    $wave.roster = $list.ToArray()
    return $wave
}

function New-Stage {
    param([int]$Gold = 30, [string]$OnlyFaction = '', [string]$BanType = '', [float]$EnemyScale = 0)
    $stage = [Ninequeen.Battle.StageSpec]::new()
    $stage.id = 'test-stage'
    $stage.title = '测试关'
    $stage.startGold = $Gold

    $stage.pool.Add((New-Card -Id 'princess' -Name '公主' -Type Princess -Cost 0 -Health 100 -Damage 4 -Range 1.5 -Interval 1.0))
    $stage.pool.Add((New-Card -Id 'guard' -Name '守卫' -Type Troop -Cost 3 -Health 50 -Damage 6 -Range 1.5 -Interval 0.5))
    $stage.pool.Add((New-Card -Id 'tower' -Name '箭塔' -Type Tower -Cost 5 -Health 30 -Damage 8 -Range 2.5 -Interval 0.8))
    $stage.pool.Add((New-Card -Id 'banner' -Name '军旗' -Type Building -Cost 4 -Health 40 -Damage 0 -Aura 'damage' -AuraPower 5))
    $stage.pool.Add((New-Card -Id 'camp' -Name '营地' -Type Building -Cost 6 -Health 60 -Damage 0 -Expand 1))

    $heal = New-Card -Id 'test_heal_tome' -Name '测试治疗典籍' -Type Tome -Cost 0
    $heal.effect = 'heal'; $heal.effectPower = 30; $stage.pool.Add($heal)

    $fire = New-Card -Id 'test_fire_tome' -Name '测试预置典籍' -Type Tome -Cost 0
    $fire.effect = 'wave_buff'; $fire.effectPower = 20; $fire.effectInterval = 3; $fire.effectCount = 3; $stage.pool.Add($fire)

    $recruit = New-Card -Id 'tome_recruit' -Name '紧急征召' -Type Tome -Cost 0
    $recruit.effect = 'recruit'; $recruit.effectPower = 2; $stage.pool.Add($recruit)

    $blood = New-Card -Id 'test_damage_enchant' -Name '测试增伤附魔' -Type Enchantment -Cost 0
    $blood.effect = 'damage'; $blood.effectPower = 0.4; $stage.pool.Add($blood)

    $wall = New-Card -Id 'test_armor_enchant' -Name '测试护甲附魔' -Type Enchantment -Cost 0
    $wall.effect = 'armor'; $wall.effectPower = 3; $stage.pool.Add($wall)

    $spawner = New-Card -Id 'spawner' -Name '亡者兵营' -Type Building -Cost 0 -Health 70
    $spawner.effect = 'spawn'; $spawner.effectPower = 5; $spawner.spawnCardId = 'guard'
    $stage.pool.Add($spawner)

    if ($OnlyFaction) {
        $stage.rules.Add([Ninequeen.Battle.StageRule]::new([Ninequeen.Battle.RuleType]::OnlyFaction, $OnlyFaction))
    }
    if ($BanType) {
        $stage.rules.Add([Ninequeen.Battle.StageRule]::new([Ninequeen.Battle.RuleType]::BanCardType, $BanType))
    }
    if ($EnemyScale -gt 0) {
        $stage.rules.Add([Ninequeen.Battle.StageRule]::new([Ninequeen.Battle.RuleType]::EnemyScale, "$EnemyScale"))
    }

    $stage.waves.Add((New-Wave -Name '第一波' -Roster @{ red = 4 }))
    $stage.waves.Add((New-Wave -Name '第二波' -Roster @{ red = 6; blue = 2 }))
    $stage.waves.Add((New-Wave -Name '第三波' -Roster @{ red = 8 }))

    # 测试用牌堆：足够多，保证手牌里什么都有
    foreach ($id in @('guard', 'guard', 'guard', 'guard', 'tower', 'tower', 'banner', 'camp',
                      'test_heal_tome', 'test_fire_tome', 'tome_recruit', 'test_damage_enchant', 'test_armor_enchant', 'spawner')) {
        $stage.deck.Add($id)
    }
    for ($i = 0; $i -lt 16; $i++) { $stage.deck.Add('guard') }
    $stage.startingHand = 40
    $stage.drawPerWave = 2

    return $stage
}

function New-Sim {
    param($Stage, [int]$EnemyHealth = 10, [int]$EnemyDamage = 2)
    $sim = [Ninequeen.Battle.BattleSim]::new($Stage)
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '赤军' -Faction 'red' -Health $EnemyHealth -Damage $EnemyDamage))
    $enemies.Add((New-Enemy -Id 'blue' -Name '蓝军' -Faction 'blue' -Health $EnemyHealth -Damage $EnemyDamage))
    $sim.RegisterEnemies($enemies)
    return $sim
}

function Invoke-Scenario {
    param([string]$Name, [scriptblock]$Body)
    Write-Host "=== $Name" -ForegroundColor Cyan
    try {
        & $Body
        Write-Host '  ok' -ForegroundColor DarkGray
    } catch {
        Write-Host "  scenario failed: $_" -ForegroundColor Red
        Write-Host $_.ScriptStackTrace -ForegroundColor DarkGray
        $script:Failures++
    }
}

# 将测试阵型中的 3×3 局部坐标放入棋盘中央。
$p = { param($x, $y) [Ninequeen.Battle.GridPos]::new(($x + 1), ($y + 1)) }

# ---------------------------------------------------------------- 场景 1 放置规则
Invoke-Scenario '放置规则：公主可以放任意格，且只能放一张' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage
    $reason = ''

    $ok = $sim.CanPlace('guard', (& $p 1 0), [ref]$reason)
    Assert-True (-not $ok) '没放公主就能放部队'
    Assert-True ($reason -like '*公主*') "缺少公主的提示不对：$reason"

    Assert-True ($sim.Place('princess', (& $p 0 0))) '公主放在角落失败'
    Assert-True ($sim.Grid.HasPrincess) '公主没就位'
    Assert-True ($sim.Grid.PrincessPos -eq (& $p 0 0)) '公主位置不对'

    $ok = $sim.CanPlace('princess', (& $p 2 2), [ref]$reason)
    Assert-True (-not $ok) '第二张公主不该能放'
    Assert-True (($reason -like '*已经就位*') -or ($reason -like '*手牌*')) "重复公主的提示不对：$reason"

    Assert-True ($sim.Place('guard', (& $p 2 2))) '空位放部队失败'
    Assert-True ($sim.Gold -eq 30) "放牌不该扣金币，实际 $($sim.Gold)"
    Assert-True ($sim.Hand.Count -eq 29) "手牌应剩 29 张，实际 $($sim.Hand.Count)"
}
# ---------------------------------------------------------------- 场景 2 光环
Invoke-Scenario '光环：相邻军旗给部队加伤害' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Place('guard', (& $p 1 0))) '部队放置失败'

    $unit = $sim.UnitAt((& $p 1 0))
    Assert-True ($unit.BonusDamage -eq 0) '初始不该有加成'

    Assert-True ($sim.Place('banner', (& $p 0 0))) '军旗放置失败'
    $unit = $sim.UnitAt((& $p 1 0))
    Assert-True ($unit.BonusDamage -eq 5) "光环加成应为 5，实际 $($unit.BonusDamage)"
    Assert-True ($unit.AttackDamage -eq 11) "攻击力应为 11，实际 $($unit.AttackDamage)"
}

# ---------------------------------------------------------------- 场景 3 通关
Invoke-Scenario '三波全清：公主 + 两支部队' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Place('guard', (& $p 1 0))) '部队 1 放置失败'
    Assert-True ($sim.Place('guard', (& $p 1 2))) '部队 2 放置失败'

    for ($wave = 0; $wave -lt 3; $wave++) {
        Assert-True ($sim.StartWave()) "第 $($wave + 1) 波没能开始：$($sim.Status)"
        $sim.Advance(3600)
        Assert-True ($sim.Phase -ne [Ninequeen.Battle.BattlePhase]::Battle) "第 $($wave + 1) 波超时"
        Write-Host ("  第 {0} 波 | {1} | 击杀 {2}/{3} | 公主 {4}/{5} | 金币 {6}" -f `
            ($wave + 1), $sim.Phase, $sim.WaveKills, $sim.WaveTotal, $sim.PrincessHealth, $sim.PrincessMaxHealth, $sim.Gold)
        if ($sim.Phase -eq 'Reward') { Assert-True ($sim.ChooseReward(0) -eq 'Ok') '未能加入波次奖励' }
    }

    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Victory) "应通关，实际 $($sim.Phase)"
}

# ---------------------------------------------------------------- 场景 4 失败
Invoke-Scenario '不布防：公主被击败' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage -EnemyDamage 20
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.StartWave()) '开波失败'
    $sim.Advance(3600)
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Defeat) "应判负，实际 $($sim.Phase)"
    Assert-True ($sim.PrincessHealth -le 0) '公主还有血却判负'
}

# ---------------------------------------------------------------- 场景 4.5 公主牌
Invoke-Scenario '公主牌：被围攻不等于判负，血量归零才判负' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage -EnemyHealth 200 -EnemyDamage 1
    $maxHealth = 0
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    $maxHealth = $sim.PrincessMaxHealth
    Assert-True ($sim.StartWave()) '开波失败'

    $sim.Advance(360)
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Battle) '敌人已到公主格但公主还活着，不该判负'
    Assert-True ($sim.PrincessHealth -lt $maxHealth) "公主应该已经在挨打：$($sim.PrincessHealth)/$maxHealth"

    $sim.Grid.At($sim.Grid.PrincessPos).Health = 1
    $sim.Advance(360)
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Defeat) '公主血量归零应判负'
}

# ---------------------------------------------------------------- 场景 5 规则
Invoke-Scenario '规则：仅与赤军交战 / 禁用塔' {
    $stage = New-Stage -OnlyFaction 'red' -BanType 'Tower'
    $sim = New-Sim -Stage $stage -EnemyHealth 100
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'

    $reason = ''
    $ok = $sim.CanPlace('tower', (& $p 1 0), [ref]$reason)
    Assert-True (-not $ok) '禁塔规则没生效'
    Assert-True ($reason -like '*禁用*') "理由不对：$reason"

    Assert-True ($sim.StartWave()) '开波失败'
    $sim.Advance(600)
    Assert-True ($sim.Enemies.Count -gt 0) '没有生成敌军'
    foreach ($enemy in $sim.Enemies) {
        Assert-True ($enemy.Spec.faction -eq 'red') "出现了非赤军：$($enemy.Spec.faction)"
    }
}

# ---------------------------------------------------------------- 场景 6 扩张回合
Invoke-Scenario '扩张回合：5×5 棋盘每次只解锁一个四向相邻格' {
    $stage = New-Stage
    $stage.expandEvery = 1
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Place('guard', (& $p 1 0))) '部队放置失败'
    Assert-True ($sim.StartWave()) '开波失败'
    $sim.Advance(3600)
    Assert-True ($sim.Phase -eq 'Reward' -and !$sim.Expand([Ninequeen.Battle.GridPos]::new(4, 1))) '必须先选牌，才能扩张'
    Assert-True ($sim.ChooseReward(0) -eq 'Ok') '未能加入波次奖励'
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Expand) "清波后应进入扩张回合，实际 $($sim.Phase)"
    Assert-True ($sim.Grid.Width -eq 5 -and $sim.Grid.Height -eq 5 -and $sim.Grid.CellCount -eq 25) '棋盘应固定为 5×5'
    $unlocked = @($sim.Grid.AllCells() | Where-Object { $sim.Grid.IsUnlocked($_.Pos) })
    $eligible = @($sim.Grid.AllCells() | Where-Object { $sim.Grid.CanUnlock($_.Pos) })
    Assert-True ($unlocked.Count -eq 9 -and $eligible.Count -eq 12) '扩张前应只解锁中央 9 格，外圈 12 格可选'

    $ok = $sim.Place('guard', (& $p 0 0))
    Assert-True (-not $ok) '扩张回合不能放牌'

    $corner = [Ninequeen.Battle.GridPos]::new(4, 0)
    $edge = [Ninequeen.Battle.GridPos]::new(4, 1)
    Assert-True (!$sim.Expand($corner) -and $sim.Phase -eq 'Expand') '仅对角相邻的角格不能提前解锁'
    Assert-True ($sim.Expand($edge)) '相邻格解锁失败'
    $unlocked = @($sim.Grid.AllCells() | Where-Object { $sim.Grid.IsUnlocked($_.Pos) })
    Assert-True ($sim.Grid.CellCount -eq 25 -and $unlocked.Count -eq 10) '棋盘尺寸应固定且只能增加一个可用格'
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Build) '扩张后应回到布防'

    Assert-True ($sim.Grid.CanUnlock($corner) -and !$sim.Expand($corner)) '新相邻格必须等下一次扩张'
    Assert-True (!$sim.Place('guard', $corner) -and $sim.Place('guard', $edge)) '只能在刚解锁的格子放牌'
}
# ---------------------------------------------------------------- 场景 8 金币消费
Invoke-Scenario '重抽：等差递增、保护公主牌、金币不足' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage

    Assert-True ($sim.GetRerollCost() -eq 10) "首次重抽应为 10，实际 $($sim.GetRerollCost())"
    $before = $sim.Gold
    $result = $sim.RerollHand()
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "重抽失败：$result $($sim.Status)"
    Assert-True ($sim.Gold -eq ($before - 10)) "重抽应扣 10，实际 $($before - $sim.Gold)"
    Assert-True ($sim.GetRerollCost() -eq 20) "第二次重抽应为 20，实际 $($sim.GetRerollCost())"

    $hasPrincess = $false
    foreach ($card in $sim.Hand) { if ($card.type -eq [Ninequeen.Battle.CardType]::Princess) { $hasPrincess = $true } }
    Assert-True $hasPrincess '重抽把公主牌洗回牌堆了'

    $poor = New-Sim -Stage (New-Stage -Gold 5)
    $result = $poor.RerollHand()
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::NotEnoughGold) "金币不足应拒绝，实际 $result"
}

Invoke-Scenario '整备：回血 20%、满血拒绝、移动与铲除' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'

    $cell = $sim.Grid.At($sim.Grid.PrincessPos)
    $cell.Health = 50
    $expectedHeal = [int][math]::Round($cell.MaxHealth * 0.2)
    $before = $sim.Gold
    $result = $sim.RefitHealPrincess()
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "回血失败：$result"
    Assert-True ($cell.Health -eq (50 + $expectedHeal)) "应回复 $expectedHeal 点（20%），实际 $($cell.Health)"
    Assert-True ($sim.Gold -eq ($before - 10)) '整备应扣 10 金'

    $cell.Health = $cell.MaxHealth
    $before = $sim.Gold
    $result = $sim.RefitHealPrincess()
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '满血应拒绝'
    Assert-True ($sim.Gold -eq $before) '满血拒绝时不该扣钱'

    Assert-True ($sim.Place('guard', (& $p 0 0))) '部队放置失败'
    $result = $sim.RefitMoveCard((& $p 1 1), (& $p 0 0))
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '移到非空格应拒绝'

    $result = $sim.RefitMoveCard((& $p 2 2), (& $p 2 1))
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '移空格应拒绝'

    $result = $sim.RefitMoveCard((& $p 1 1), (& $p 2 2))
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "移动公主失败：$result"
    Assert-True ($sim.Grid.PrincessPos -eq (& $p 2 2)) '公主位置没更新'
    Assert-True ($sim.Grid.At((& $p 1 1)).Card -eq $null) '原格没清空'

    $result = $sim.RefitRemoveCard($sim.Grid.PrincessPos)
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '不该允许铲除公主'

    $before = $sim.Gold
    $result = $sim.RefitRemoveCard((& $p 0 0))
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "铲除失败：$result"
    Assert-True ($sim.Grid.At((& $p 0 0)).Card -eq $null) '铲除后格子没清空'
    Assert-True ($sim.Gold -eq ($before - 10)) '铲除应扣 10 金'
}

# ---------------------------------------------------------------- 场景 9 快照
Invoke-Scenario '快照：跨节点恢复棋盘、血量、金币与牌库' {
    $stage = New-Stage
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Place('guard', (& $p 0 0))) '部队放置失败'
    Assert-True ($sim.Place('banner', (& $p 1 0))) '光环放置失败'
    $sim.Grid.At($sim.Grid.PrincessPos).Health = 77
    $sim.Grid.At((& $p 0 0)).Health = 30
    $edge = [Ninequeen.Battle.GridPos]::new(4, 2)
    Assert-True ($sim.Grid.Unlock($edge)) '快照测试棋盘解锁失败'

    $snap = $sim.CaptureRunSnapshot()
    $snap.gold = 42
    Assert-True ($snap.cells.Count -eq 3) "快照应含 3 张牌，实际 $($snap.cells.Count)"
    Assert-True ($snap.unlockMask -eq $sim.Grid.UnlockMask) '快照应保存 25 格解锁掩码'

    # JSON 往返，验证 DTO 可序列化
    $options = [System.Text.Json.JsonSerializerOptions]::new()
    $options.IncludeFields = $true
    $json = [System.Text.Json.JsonSerializer]::Serialize($snap, [Ninequeen.Battle.RunSnapshot], $options)
    $back = [System.Text.Json.JsonSerializer]::Deserialize($json, [Ninequeen.Battle.RunSnapshot], $options)
    Assert-True ($null -ne $back) 'JSON 反序列化失败'

    $next = New-Stage
    $next.id = 'node-2'
    $restored = New-Sim -Stage $next
    $result = $restored.RestoreFromSnapshot($back, $next)
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "恢复失败：$result"

    Assert-True ($restored.Grid.Width -eq 5 -and $restored.Grid.IsUnlocked($edge) -and $restored.Grid.UnlockMask -eq $snap.unlockMask) '恢复后应完整保留 25 格解锁状态'
    Assert-True ($restored.Grid.HasPrincess) '恢复后公主不见了'
    Assert-True ($restored.PrincessHealth -eq 77) "公主血量应恢复为 77，实际 $($restored.PrincessHealth)"
    Assert-True ($restored.Gold -eq 42) "金币应恢复为 42，实际 $($restored.Gold)"
    Assert-True ($restored.Units.Count -eq 3) "应恢复 3 张牌，实际 $($restored.Units.Count)"
    Assert-True ($restored.Enemies.Count -eq 0) '恢复后不该有敌军'
    Assert-True ($restored.Phase -eq [Ninequeen.Battle.BattlePhase]::Build) '恢复后应处于布防阶段'
    Assert-True ($restored.GetRerollCost() -eq 10) "新节点重抽计数应归零，实际 $($restored.GetRerollCost())"
    Assert-True ($restored.Hand.Count -eq $back.hand.Count) '手牌数量没恢复'

    # 旧版存档以矩形和从 0 开始的地块坐标保存。
    $back.unlockMask = 0
    $back.minX = 0; $back.maxX = 3; $back.minY = 0; $back.maxY = 2
    foreach ($cell in $back.cells) { $cell.x--; $cell.y-- }
    Assert-True ($restored.RestoreFromSnapshot($back, $next) -eq 'Ok') '旧矩形存档迁移失败'
    Assert-True ($restored.Grid.IsUnlocked($edge) -and !$restored.Grid.IsUnlocked([Ninequeen.Battle.GridPos]::new(4, 0)) -and
        $restored.Grid.PrincessPos -eq (& $p 1 1) -and $restored.PrincessHealth -eq 77) '旧档领地和公主状态迁移错误'
}
# ---------------------------------------------------------------- 场景 10 书与附魔
Invoke-Scenario '书：布防期回血与过牌，开战后锁定' {
    $sim = New-Sim -Stage (New-Stage)
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    $sim.Grid.At($sim.Grid.PrincessPos).Health = 50
    $before = $sim.Hand.Count

    $result = $sim.PlayTome('test_heal_tome')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "测试治疗典籍失败：$result"
    Assert-True ($sim.PrincessHealth -eq 80) "应回 30 血，实际 $($sim.PrincessHealth)"
    Assert-True ($sim.Hand.Count -eq ($before - 1)) '书牌没被消耗'

    $sim.Grid.At($sim.Grid.PrincessPos).Health = $sim.PrincessMaxHealth
    $result = $sim.PlayTome('test_heal_tome')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '满血应拒绝'

    # 紧急征召需要牌堆里还有牌：单独造一副全是书牌的牌堆
    $recruitStage = New-Stage
    $recruitStage.deck.Clear()
    for ($i = 0; $i -lt 10; $i++) { $recruitStage.deck.Add('tome_recruit') }
    $recruitStage.startingHand = 5
    $recruitSim = New-Sim -Stage $recruitStage
    Assert-True ($recruitSim.PlayTome('tome_recruit') -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '公主未落盘不能打书'
    Assert-True ($recruitSim.Place('princess', (& $p 1 1))) '征召测试无法部署公主'
    $before = $recruitSim.Hand.Count
    $result = $recruitSim.PlayTome('tome_recruit')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "紧急征召失败：$result"
    Assert-True ($recruitSim.Hand.Count -eq ($before + 1)) "摸 2 张消耗 1 张，应净 +1，实际 $($recruitSim.Hand.Count - $before)"

    # 开战后手牌锁定
    Assert-True ($sim.StartWave()) '开波失败'
    $result = $sim.PlayTome('test_heal_tome')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::WrongPhase) "战斗中不该能打书，实际 $result"
}

Invoke-Scenario '测试预置典籍：预置下一波，最多触发 3 次' {
    $sim = New-Sim -Stage (New-Stage) -EnemyHealth 200
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'

    $result = $sim.PlayTome('test_fire_tome')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "测试预置典籍失败：$result"
    Assert-True ($sim.PendingWaveModifiers.Count -eq 1) '没有挂上预置效果'

    Assert-True ($sim.StartWave()) '开波失败'
    Assert-True ($sim.PendingWaveModifiers.Count -eq 0) '开波后预置应被清空'
    Assert-True ($sim.ActiveWaveModifiers.Count -eq 1) '预置效果没生效'

    $sim.Advance(100)
    $burned = $false
    foreach ($enemy in $sim.Enemies) {
        if (($enemy.MaxHealth - $enemy.Health) -ge 18) { $burned = $true }
    }
    Assert-True $burned '冥火没有烧到敌军'

    $sim.Advance(300)
    Assert-True ($sim.ActiveWaveModifiers.Count -eq 0) '冥火应在 3 次后结束'
}
# ---------------------------------------------------------------- 场景 10.5 产兵建筑
Invoke-Scenario '旧网格推演：战斗中禁止兵营向手牌发兵' {
    $sim = New-Sim -Stage (New-Stage)
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Place('spawner', (& $p 1 0))) '兵营放置失败'
    Assert-True ($sim.StartWave()) '开波失败'
    $before = $sim.Hand.Count
    $sim.Advance(5 * 30 + 30)
    Assert-True ($sim.Hand.Count -eq $before) '战中产兵只经过 2D 梯队，不进入手牌'
}
# ---------------------------------------------------------------- 场景 11 Boss
Invoke-Scenario '敌方女王：击败即通关' {
    $stage = New-Stage
    $stage.bossId = 'queen'
    $entries = [System.Collections.Generic.List[Ninequeen.Battle.WaveEntry]]::new()
    $entry = [Ninequeen.Battle.WaveEntry]::new(); $entry.id = 'red'; $entry.count = 2; $entries.Add($entry)
    $entry = [Ninequeen.Battle.WaveEntry]::new(); $entry.id = 'queen'; $entry.count = 1; $entries.Add($entry)
    $stage.waves[0].roster = $entries.ToArray()
    $sim = [Ninequeen.Battle.BattleSim]::new($stage)
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '赤军' -Faction 'red' -Health 10 -Damage 2))
    $queen = New-Enemy -Id 'queen' -Name '腐化女王' -Faction 'red' -Health 6 -Damage 2
    $queen.isBoss = $true
    $enemies.Add($queen)
    $sim.RegisterEnemies($enemies)

    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Place('guard', (& $p 1 0))) '部队放置失败'
    $sim.StartWave()
    $sim.Advance(1200)
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Victory) "击败女王应通关，实际 $($sim.Phase)"
}
# ---------------------------------------------------------------- 场景 12 2D 横板
function New-Unit2D([string]$CardId, [string]$Side, [float]$X, [float]$Y, [int]$Hp = 100, [int]$Damage = 10, [float]$Range = 1.0, [float]$Interval = 1.0, [float]$Speed = 1.5) {
    $u = [Ninequeen.Battle.Unit2D]::new()
    $u.CardId = $CardId
    $u.Side = [Ninequeen.Battle.BattleSide]$Side
    $u.X = $X; $u.Y = $Y
    $u.Hp = $Hp; $u.MaxHp = $Hp
    $u.Damage = $Damage
    $u.Range = $Range
    $u.Interval = $Interval
    $u.Speed = $Speed
    $u.EngageY = 0.8
    return $u
}

Invoke-Scenario '2D 部署：公主中轴、部队分排、塔在后方' {
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $stage = New-Stage
    $null = $grid.Place((& $p 1 1), $stage.FindCard('princess'))
    $null = $grid.Place((& $p 1 0), $stage.FindCard('guard'))
    $null = $grid.Place((& $p 0 1), $stage.FindCard('tower'))

    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg, $null, $null)

    $princess = $battle.Princess
    Assert-True ($null -ne $princess) '没有编译出公主'
    Assert-True ($princess.X -eq 2.0) "公主应在 X=2，实际 $($princess.X)"
    Assert-True ($princess.Y -eq 0.0) '公主应在中轴'

    $troops = @($battle.Units | Where-Object { $_.Side -eq [Ninequeen.Battle.BattleSide]::Player -and -not $_.IsPrincess -and -not $_.IsTower })
    Assert-True ($troops.Count -eq 1) '部队数量不对'
    Assert-True ($troops[0].X -ge 2.5) "部队应在防线前方，实际 $($troops[0].X)"

    Assert-True ($battle.Towers.Count -eq 1) '塔应该编译成离屏炮台'
    Assert-True ($battle.Towers[0].OriginY -le $cfg.yMax -and $battle.Towers[0].OriginY -ge $cfg.yMin) '炮台 Y 越界'
}

Invoke-Scenario '公主三态：前进停步攻击、后退脱离、贴墙反击' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $princess = $battle.AddPrincess(2.0, 200)

    $enemy = New-Unit2D 'brute' 'Enemy' 8.0 0.0 500 5 1.0 1.0 0.5
    $null = $battle.AddUnit($enemy)

    $null = $battle.SetPrincessCommand([Ninequeen.Battle.PrincessCommand]::Advance)
    $battle.Step(0.0)
    for ($i = 0; $i -lt 90; $i++) { $battle.Step(1.0 / 30.0) }
    $movedTo = $princess.X
    Assert-True ($movedTo -gt 2.0) "前进指令下公主应右移，实际 $($princess.X)"

    # 前进到接敌距离后就该停下打人
    $battle2 = [Ninequeen.Battle.Battle2D]::new($cfg)
    $p2 = $battle2.AddPrincess(2.0, 200)
    $near = New-Unit2D 'brute' 'Enemy' 3.0 0.0 500 5 1.0 1.0 0.0
    $null = $battle2.AddUnit($near)
    $null = $battle2.SetPrincessCommand([Ninequeen.Battle.PrincessCommand]::Advance)
    for ($i = 0; $i -lt 60; $i++) { $battle2.Step(1.0 / 30.0) }
    Assert-True ($near.Hp -lt 500) '前进时接敌应停步攻击'

    # 后退：无视射程内的敌人，先拉开
    $battle3 = [Ninequeen.Battle.Battle2D]::new($cfg)
    $p3 = $battle3.AddPrincess(4.0, 200)
    $melee = New-Unit2D 'brute' 'Enemy' 4.6 0.0 500 5 1.0 1.0 0.0
    $null = $battle3.AddUnit($melee)
    $null = $battle3.SetPrincessCommand([Ninequeen.Battle.PrincessCommand]::Retreat)
    for ($i = 0; $i -lt 30; $i++) { $battle3.Step(1.0 / 30.0) }
    Assert-True ($p3.X -lt 4.0) "后退指令下公主应左移，实际 $($p3.X)"
    Assert-True ($melee.Hp -eq 500) '后退时不该停下来打人'

    # 退到底线后恢复反击
    $battle4 = [Ninequeen.Battle.Battle2D]::new($cfg)
    $p4 = $battle4.AddPrincess(1.5, 200)
    $chaser = New-Unit2D 'brute' 'Enemy' 2.0 0.0 500 5 1.0 1.0 0.0
    $null = $battle4.AddUnit($chaser)
    $null = $battle4.SetPrincessCommand([Ninequeen.Battle.PrincessCommand]::Retreat)
    for ($i = 0; $i -lt 60; $i++) { $battle4.Step(1.0 / 30.0) }
    Assert-True ($chaser.Hp -lt 500) '退到底线后应恢复攻击'
}

Invoke-Scenario '2D：公主快照输出实际移动、横扫和原地阵亡结算' {
    $stage = New-Stage
    $card = $stage.FindCard('princess')
    $card.cleaveMaxTargets = 2
    $card.cleaveRadius = 1
    $card.cleaveDamageMultiplier = 0.5
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    Assert-True ($null -eq $session.CaptureViewState().Princess) '未部署公主时不应导出公主快照'
    Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok') '公主布防失败'
    $initial = $session.CaptureViewState().Princess
    $moving = [Ninequeen.Battle.EntityFrameFlags]::Moving
    $retreating = [Ninequeen.Battle.EntityFrameFlags]::Retreating
    $attacking = [Ninequeen.Battle.EntityFrameFlags]::Attacking
    Assert-True ($initial.Hp -eq 100 -and $initial.X -eq $session.Config.princessStartX -and
        -not ($initial.Flags -band $moving)) '布防快照应在起始站位静止'
    Assert-True ($session.Build.StartWave()) '公主快照测试无法开战'
    $session.BeginCombat()
    $combat = $session.Combat
    $null = $combat.AddUnit((New-Unit2D 'observer' 'Enemy' 16.0 0.0 500 0 1.0 1.0 0.0))

    $null = $session.SetPrincessCommand('Advance')
    $session.Step()
    $advance = $session.CaptureViewState().Princess
    Assert-True ($advance.X -gt $initial.X -and ($advance.Flags -band $moving) -and
        -not ($advance.Flags -band $retreating)) '前进快照必须反映公主真实位移'
    $null = $session.SetPrincessCommand('Retreat')
    $session.Step()
    $retreat = $session.CaptureViewState().Princess
    Assert-True ($retreat.X -lt $advance.X -and $retreat.Facing -eq 1 -and
        ($retreat.Flags -band $moving) -and ($retreat.Flags -band $retreating)) '后退快照必须左移且继续朝右'

    $near = $combat.AddUnit((New-Unit2D 'primary' 'Enemy' ($retreat.X + 0.35) 0.0 50 0 1.0 1.0 0.0))
    $cleaved = $combat.AddUnit((New-Unit2D 'secondary' 'Enemy' ($retreat.X + 0.65) 0.5 50 0 1.0 1.0 0.0))
    $null = $session.SetPrincessCommand('Advance')
    $session.Step()
    $strike = $session.CaptureViewState().Princess
    $attackEvents = @($combat.Events | Where-Object { $_.Kind -eq 'Attack' -and $_.IsPrincess })
    Assert-True ($strike.X -eq $retreat.X -and -not ($strike.Flags -band $moving) -and
        ($strike.Flags -band $attacking) -and $attackEvents.Count -eq 1 -and $attackEvents[0].TargetId -eq $near.Id -and
        $cleaved.Hp -lt 50) '射程内应停步横扫且仅发出一次公主攻击事件'

    $null = $session.SetPrincessCommand('Retreat')
    for ($i = 0; $i -lt 30; $i++) { $session.Step() }
    $atWall = $session.CaptureViewState().Princess
    Assert-True ($atWall.X -eq $session.Config.princessMinX -and -not ($atWall.Flags -band $moving)) '到底线时后退指令不能产生移动姿态'
    $near.Cooldown = 0
    $near.Damage = 1000
    $near.Range = 2
    $session.Step()
    $settlement = $session.CaptureViewState($combat)
    $fallen = $settlement.Princess
    $motion = $moving -bor $retreating -bor $attacking
    Assert-True ($settlement.Phase -eq 'Defeat' -and $fallen.Hp -eq 0 -and $fallen.Id -eq $initial.Id -and
        $fallen.X -eq $atWall.X -and $fallen.Y -eq $atWall.Y -and $fallen.Facing -eq 1 -and
        -not ($fallen.Flags -band $motion)) '阵亡快照必须保留最终站位、朝向和静止姿态'
    Assert-True (@($settlement.Entities.ToArray() | Where-Object Id -eq $fallen.Id).Count -eq 0) '阵亡公主不应进入活动实体缓冲'
}

Invoke-Scenario '2D：公主后退、停止、前进时，同一军阵自主推进且位置一致' {
    $stage = New-Stage
    $card = $stage.FindCard('guard')
    $card.baseUnitCount = 8
    $card.formationShape = 'Phalanx'
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place((& $p 1 1), $stage.FindCard('princess'))
    $pos = & $p 1 0
    $null = $grid.Place($pos, $card)
    $rowY = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $pos.Y, $cfg)
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    $holdPositions = $null
    foreach ($command in 'Hold', 'Retreat', 'Advance') {
        $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg)
        $first = $battle.AddUnit((New-Unit2D 'sentry' 'Enemy' 6.4 $rowY 1 0 0.7 1.0 0.0))
        $null = $battle.AddUnit((New-Unit2D 'observer' 'Enemy' 15.5 $rowY 1000 0 0.7 1.0 0.0))
        Assert-True ($battle.SetPrincessCommand($command) -eq 'Ok') "错误的公主指令 $command"
        for ($i = 0; $i -lt 90; $i++) { $battle.Step($dt) }
        $squad = @($battle.Units | Where-Object CardId -eq 'guard')
        $positions = @($squad | ForEach-Object { '{0:R},{1:R}' -f $_.X, $_.Y }) -join '/'
        if ($command -eq 'Hold') { $holdPositions = $positions }
        Assert-True ($positions -eq $holdPositions -and $squad.Count -eq 8) "士兵坐标或人数受公主 $command 指令影响"
        $bounds = $squad.X | Measure-Object -Minimum
        Assert-True (!$first.Alive -and $bounds.Minimum -gt 6.4) '士兵击杀目标后应继续向右推进'
        if ($command -eq 'Retreat') {
            Assert-True ($battle.Princess.X -lt $cfg.princessStartX) '公主后退指令没有实际执行'
        } elseif ($command -eq 'Advance') {
            Assert-True ($battle.Princess.X -gt $cfg.princessStartX) '公主前进指令没有实际执行'
        }
    }
}

Invoke-Scenario '2D：28 名近远程士兵接敌后保持行带、纵深及两两间距' {
    $stage = New-Stage
    $guard = $stage.FindCard('guard')
    $guard.baseUnitCount = 12
    $guard.formationShape = 'Phalanx'
    $ranged = New-Card -Id 'test_crossbow' -Name '测试弩手' -Type Troop -Health 80 -Damage 4 -Range 2.6 -Interval 0.7
    $ranged.baseUnitCount = 16
    $ranged.formationBand = 'Back'
    $ranged.formationShape = 'Skirmish'
    $ranged.unitSpacing = 0.34
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place((& $p 1 1), $stage.FindCard('princess'))
    $null = $grid.Place((& $p 1 0), $guard)
    $null = $grid.Place((& $p 1 2), $ranged)
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg)
    $width = [Ninequeen.Battle.BattleCompiler]::RowBandWidth($cfg)
    foreach ($row in 1, 3) {
        $center = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $row, $cfg)
        $null = $battle.AddUnit((New-Unit2D "target_$row" 'Enemy' 10.0 $center 10000 0 2.8 1.0 0.0))
    }
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    $squad = @($battle.Units | Where-Object { $null -ne $_.SourcePos -and !$_.IsPrincess -and $_.Side -eq 'Player' })
    Assert-True ($squad.Count -eq 28) '接敌测试未达到 20+ 人规模'
    for ($i = 0; $i -lt 240; $i++) { $battle.Step($dt) }
    foreach ($id in 'guard', 'test_crossbow') {
        Assert-True (@($battle.Events | Where-Object { $_.Kind -eq 'Attack' -and $_.CardId -eq $id }).Count -gt 0) "$id 未接敌"
        $members = @($squad | Where-Object CardId -eq $id)
        $x = $members.X | Measure-Object -Minimum -Maximum
        $minimumDepth = $cfg.separationRadius * 0.8
        $depth = $x.Maximum - $x.Minimum
        Assert-True ($depth -ge $minimumDepth) "$id 的阵型失去纵深 ($depth)"
        $row = $members[0].SourcePos.Y
        $center = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $row, $cfg)
        Assert-True (@($members | Where-Object { [math]::Abs($_.Y - $center) -gt $width * 0.5 + 0.001 }).Count -eq 0) "$id 已离开所属行带"
    }
    $nearest = [double]::PositiveInfinity
    for ($a = 0; $a -lt $squad.Count; $a++) {
        for ($b = $a + 1; $b -lt $squad.Count; $b++) {
            $dx = $squad[$a].X - $squad[$b].X
            $dy = $squad[$a].Y - $squad[$b].Y
            $nearest = [math]::Min($nearest, [math]::Sqrt($dx * $dx + $dy * $dy))
        }
    }
    Assert-True ($nearest -ge $cfg.separationRadius * 0.9) "接敌后最近两名士兵距离过小 ($nearest)"
    Write-Host ('  28 名士兵接敌后最近间距 {0:F3}' -f $nearest)

    $idleBattle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $idleBattle.AddPrincess(2, 100)
    $a = $idleBattle.AddUnit((New-Unit2D 'guard' 'Player' 5 0 60 5 1 1 0))
    $b = $idleBattle.AddUnit((New-Unit2D 'guard' 'Player' 5 0 60 5 1 1 0))
    $null = $idleBattle.AddUnit((New-Unit2D 'observer' 'Enemy' 15 0 1000 0 1 1 0))
    for ($i = 0; $i -lt 30; $i++) { $idleBattle.Step($dt) }
    $dx = $a.X - $b.X
    $dy = $a.Y - $b.Y
    Assert-True ($a.State -eq 'Hold' -and $b.State -eq 'Hold' -and
        [math]::Sqrt($dx * $dx + $dy * $dy) -ge $cfg.separationRadius * 0.8) '静止的重叠士兵也必须分开'
}

Invoke-Scenario '2D：第 1–3 行撤离右侧边界，跨行围剿第 0 行最后一名敌人' {
    $stage = New-Stage
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place([Ninequeen.Battle.GridPos]::new(1, 2), $stage.FindCard('princess'))
    foreach ($row in 1..3) {
        $null = $grid.Place([Ninequeen.Battle.GridPos]::new(2, $row), $stage.FindCard('guard'))
    }
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg)
    $squad = @($battle.Units | Where-Object CardId -eq 'guard')
    $edge = $cfg.fieldWidth - 0.1
    foreach ($guard in $squad) { $guard.X = $edge }
    $targetY = [Ninequeen.Battle.BattleCompiler]::RowY($grid, 0, $cfg)
    $survivor = $battle.AddUnit((New-Unit2D 'last_enemy' 'Enemy' ($edge - 1.2) $targetY 90 0 0.35 1.0 0.0))
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    for ($i = 0; $i -lt 12; $i++) { $battle.Step($dt) }
    Assert-True ($squad.Count -eq 3) '回归阵容需要覆盖第 1–3 行'
    foreach ($guard in $squad) {
        $rowCenter = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $guard.SourcePos.Y, $cfg)
        $rowGap = $targetY - $rowCenter
        $horizontalTravel = 12 * $dt * $guard.Speed * 1.2 / [math]::Sqrt(1.2 * 1.2 + $rowGap * $rowGap)
        Assert-True ($guard.TargetId -eq $survivor.Id -and $edge - $guard.X -ge $horizontalTravel * 0.8 -and
            $guard.Y -gt $rowCenter + 0.1) '士兵必须立即转向跨行追击'
    }
    for ($i = 0; $i -lt 330 -and !$battle.IsOver; $i++) { $battle.Step($dt) }
    Assert-True ($battle.Victory -and !$survivor.Alive -and $battle.EnemyDeaths -eq 1) '最后一名敌人必须被击杀并结算'
}

Invoke-Scenario '2D：敌军整列同步入场并以配置的高速向中场推进' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $wave = New-Wave -Name '整列压境' -Roster @{ red = 10 } -SpawnInterval 0
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '先锋' -Speed 0.6))
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg, $wave, $enemies)
    $null = $battle.AddPrincess(2, 120)
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    $battle.Step($dt)
    $spawn = @($battle.Events | Where-Object Kind -eq 'EnemySpawned')
    Assert-True ($spawn.Count -eq 10 -and $battle.ArmyStrength.EnemyPendingUnits -eq 0) '小队全员应在同一 tick 入场'
    $positions = @($spawn | ForEach-Object { '{0:R},{1:R}' -f $_.X, $_.Y } | Sort-Object -Unique)
    $rankGroups = @($spawn | Group-Object X)
    Assert-True ($positions.Count -eq 10 -and @($rankGroups | Where-Object Count -gt 1).Count -gt 0 -and
        ($spawn.X | Measure-Object -Minimum).Minimum -ge $cfg.fieldWidth - 2) '敌军应在右侧按间距编成队列'
    $unitFrames = @($battle.Units | Where-Object Side -eq 'Enemy')
    $entryX = ($spawn.X | Measure-Object -Average).Average
    $movedX = $entryX - ($unitFrames.X | Measure-Object -Average).Average
    Assert-True ([math]::Abs($movedX / $dt - $cfg.troopSpeed * $cfg.enemyApproachSpeedMult) -lt 0.03) '进场速度应使用我方常规移速倍率'
    $vanguard = $battle.AddUnit((New-Unit2D 'vanguard' 'Player' 5.0 0 100 8 1.0 0.5 $cfg.troopSpeed))
    $firstAttack = $null
    for ($i = 0; $i -lt 150 -and $null -eq $firstAttack; $i++) {
        $battle.Step($dt)
        $firstAttack = $battle.Events | Where-Object { $_.Kind -eq 'Attack' -and $_.SourceId -eq $vanguard.Id } | Select-Object -First 1
    }
    Assert-True ($null -ne $firstAttack -and $firstAttack.X -ge $cfg.fieldWidth * 0.30 -and
        $firstAttack.X -le $cfg.fieldWidth * 0.70) '典型交火点应位于战场中段'
}

Invoke-Scenario '2D：自主推进，X 已就位时近战继续沿 Y 接敌' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $battle.AddPrincess(2.0, 120)
    $guard = $battle.AddUnit((New-Unit2D 'guard' 'Player' 4.0 2.0 60 7 1.0 0.6 1.5))
    $enemy = $battle.AddUnit((New-Unit2D 'soul' 'Enemy' 10.0 -1.0 30 5 1.0 1.0 0.0))
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds

    for ($i = 0; $i -lt 90; $i++) { $battle.Step($dt) }
    Assert-True ($guard.X -gt $cfg.frontX) '部队应主动经过部署前线'

    $enemy.X = $guard.X + 0.8
    $enemy.Y = $cfg.yMin
    $fixedX = $guard.X
    $initialGap = [Math]::Abs($guard.Y - $enemy.Y)
    $battle.Step($dt)
    Assert-True ([Math]::Abs($guard.X - $fixedX) -lt 0.001) 'X 已在射程内，调整 Y 时应保持站位'
    Assert-True ([Math]::Abs($guard.Y - $enemy.Y) -lt $initialGap) '停住 X 后仍应沿 Y 接敌'
    $tickLimit = [math]::Ceiling($initialGap / ($guard.Speed * $dt)) + 150
    for ($i = 0; $i -lt $tickLimit -and !$battle.IsOver; $i++) { $battle.Step($dt) }
    Assert-True $battle.Victory '敌军进入阵线后应正常接敌并结算'
}

Invoke-Scenario '2D：公主锁住中轴，并攻击实际在射程内的敌人' {
    $battle = [Ninequeen.Battle.Battle2D]::new($null)
    $princess = $battle.AddPrincess(2.0, 120)
    $null = $battle.AddUnit((New-Unit2D 'guard' 'Player' 2.15 0.0 60 7 1.0 0.6 1.5))
    $outside = $battle.AddUnit((New-Unit2D 'soul' 'Enemy' 0.7 0.0 30 5 1.0 1.0 0.0))
    $inside = $battle.AddUnit((New-Unit2D 'soul' 'Enemy' 3.1 2.4 30 5 1.0 1.0 0.0))

    $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds)
    Assert-True ($princess.Y -eq 0.0) '友军分离不能把公主推离中轴'
    Assert-True ($princess.TargetId -eq $inside.Id -and $inside.Hp -lt 30) '驻守公主应选中并攻击在射程内的敌人'
    Assert-True ($outside.Hp -eq 30) '公主不能隔着射程攻击'
}

Invoke-Scenario '2D：8 支部队对 24、40、60 名敌人均能结算' {
    foreach ($enemyCount in 24, 40, 60) {
        $stage = [Ninequeen.Battle.StageSpec]::new()
        $stage.startingHand = 20
        $stage.handKeepLimit = 2
        $stage.pool.Add((New-Card -Id 'princess' -Name '公主' -Type Princess -Cost 0 -Health 120 -Damage 6 -Range 1.2))
        $stage.pool.Add((New-Card -Id 'guard' -Name '侍从' -Type Troop -Cost 0 -Health 60 -Damage 7 -Interval 0.6))
        foreach ($i in 1..20) { $stage.deck.Add('guard') }
        $stage.waves.Add((New-Wave -Name '压力波' -Roster @{ soul = $enemyCount } -SpawnInterval 0))
        $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
        $enemies.Add((New-Enemy -Id 'soul' -Name '游魂' -Health 30 -Damage 5 -Speed 1.0))
        $session = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
        $session.BeginCombat()
        Assert-True ($null -eq $session.Combat) '布防期不能提前创建战斗'

        $null = $session.Play('princess', (& $p 1 1))
        foreach ($cell in @(@(1,0), @(1,2), @(0,0), @(2,0), @(0,1), @(2,1), @(0,2), @(2,2))) {
            $placed = $session.Play('guard', (& $p $cell[0] $cell[1]))
            Assert-True ($placed -eq [Ninequeen.Battle.ActionResult]::Ok) "侍从布防失败：$placed"
        }

        # 重现旧探针直接通过 Build 开战的调用方式。
        Assert-True ($session.Build.ForceStartWaveIfUnderLimit()) '强制开战失败'
        $session.TickUntilWaveEnd(1)
        $combat = $session.Combat
        Assert-True ($null -ne $combat -and $combat.TickCount -eq 1) '2D 推演没有执行第一帧'

        $session.TickUntilWaveEnd(1800)
        Assert-True ($session.Finished -and $combat.TotalSwings -gt 0) "8 对 $enemyCount 未在 60 秒内结算：$($combat.Diagnostics())"
        $spawned = @($combat.Units | Where-Object { $_.Side -eq [Ninequeen.Battle.BattleSide]::Enemy }).Count
        Assert-True ($spawned -eq $enemyCount) "预期 $enemyCount 名敌人实际入场，得到 $spawned 名"
        Assert-True ($session.Build.PrincessHealth -eq $combat.Princess.Hp) '战后公主血量应同步回棋盘'
        $seconds = $combat.TickCount * [Ninequeen.Battle.Battle2D]::TickSeconds
        Write-Host ('  8 对 {0} | {1} | {2:F1} 秒 | 公主 {3}/120' -f $enemyCount, $session.Build.Phase, $seconds, $session.Build.PrincessHealth)
    }
}

Invoke-Scenario '2D：直接单位塔跨图跨行打最左敌军、Y 轴钳制、同种子复现' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $battle.AddPrincess(2.0, 200)

    $tower = New-Unit2D 'tower' 'Player' 1.0 11.0 100 10 0.1 1.0 0.0
    $tower.IsTower = $true
    $tower.EngageY = 2.5
    $null = $battle.AddUnit($tower)

    $far = New-Unit2D 'drone' 'Enemy' 15.0 -11.0 200 5 1.0 1.0 0.0
    $near = New-Unit2D 'drone' 'Enemy' 13.0 -11.0 200 5 1.0 1.0 0.0
    $null = $battle.AddUnit($far)
    $null = $battle.AddUnit($near)

    for ($i = 0; $i -lt 60; $i++) { $battle.Step(1.0 / 30.0) }
    Assert-True ($near.Hp -lt 200) '直接单位塔应跨旧射程和行带打最靠左敌军'
    Assert-True ($far.Hp -eq 200) '塔不该先打后排'

    $out = New-Unit2D 'drone' 'Enemy' 10.0 -99.0 1000 1 1.0 1.0 0.0
    $null = $battle.AddUnit($out)
    for ($i = 0; $i -lt 2; $i++) { $battle.Step(1.0 / 30.0) }
    Assert-True ($out.Alive -and $out.Y -ge $cfg.yMin) "存活单位 Y 应被钳制在 $($cfg.yMin)，实际 $($out.Y)"

    # 同种子同指令，结果一致
    $runA = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $runA.AddPrincess(2.0, 300)
    $e = New-Unit2D 'brute' 'Enemy' 7.0 0.0 300 8 1.0 1.0 1.0
    $null = $runA.AddUnit($e)
    for ($i = 0; $i -lt 120; $i++) { $runA.Step(1.0 / 30.0) }

    $runB = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $runB.AddPrincess(2.0, 300)
    $e2 = New-Unit2D 'brute' 'Enemy' 7.0 0.0 300 8 1.0 1.0 1.0
    $null = $runB.AddUnit($e2)
    for ($i = 0; $i -lt 120; $i++) { $runB.Step(1.0 / 30.0) }

    Assert-True ($runA.Princess.Hp -eq $runB.Princess.Hp) '同输入结果不一致'
}
# ---------------------------------------------------------------- 场景 13 水井与自动开战
Invoke-Scenario '水井：卖牌换金、公主不可卖' {
    $sim = New-Sim -Stage (New-Stage)
    $goldBefore = $sim.Gold
    $handBefore = $sim.Hand.Count

    $index = -1
    for ($i = 0; $i -lt $sim.Hand.Count; $i++) {
        if ($sim.Hand[$i].type -ne [Ninequeen.Battle.CardType]::Princess) { $index = $i; break }
    }
    Assert-True ($index -ge 0) '手牌里没有可卖的牌'
    $result = $sim.SellCardToWell($index)
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "卖牌失败：$result"
    Assert-True ($sim.Gold -eq ($goldBefore + 10)) "应得 10 金，实际 $($sim.Gold - $goldBefore)"
    Assert-True ($sim.Hand.Count -eq ($handBefore - 1)) '卖牌后手牌没减少'

    $princessIndex = -1
    for ($i = 0; $i -lt $sim.Hand.Count; $i++) {
        if ($sim.Hand[$i].type -eq [Ninequeen.Battle.CardType]::Princess) { $princessIndex = $i; break }
    }
    if ($princessIndex -ge 0) {
        $result = $sim.SellCardToWell($princessIndex)
        Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::InvalidTarget) '公主不该能卖'
    }
}

Invoke-Scenario '自动开战：手牌降到 2 张且公主已落盘' {
    $stage = New-Stage
    $stage.deck.Clear()
    $stage.deck.Add('guard'); $stage.deck.Add('guard')
    $stage.startingHand = 2
    $sim = New-Sim -Stage $stage

    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Build) '初始应在布防'
    Assert-True ($sim.Hand.Count -eq 3) "手牌应为 3（公主 + 2），实际 $($sim.Hand.Count)"

    # 公主未落盘时，手牌降到 2 也不能开战
    $index = -1
    for ($i = 0; $i -lt $sim.Hand.Count; $i++) {
        if ($sim.Hand[$i].type -ne [Ninequeen.Battle.CardType]::Princess) { $index = $i; break }
    }
    $null = $sim.SellCardToWell($index)
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Build) '公主没落盘不该开战'

    # 公主落盘后立刻开战
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'
    Assert-True ($sim.Phase -eq [Ninequeen.Battle.BattlePhase]::Battle) "手牌到 2 张应自动开战，实际 $($sim.Phase)"
}

Invoke-Scenario '行映射：5 行固定映射到地面带，解锁外圈时原阵位不动' {
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $stage = New-Stage
    $null = $grid.Place((& $p 1 1), $stage.FindCard('princess'))
    $null = $grid.Place((& $p 1 0), $stage.FindCard('guard'))
    $null = $grid.Place((& $p 1 2), $stage.FindCard('guard'))

    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    Assert-True ($cfg.yMin -eq -13.75 -and $cfg.yMax -eq 13.75) '默认地面带应扩展到 ±13.75'
    foreach ($row in 0..4) {
        $expected = (2 - $row) * 5.5
        $mapped = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $row, $cfg)
        Assert-True ([math]::Abs($mapped - $expected) -lt 0.001) "第 $row 行地面带映射错误"
    }
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg, $null, $null)
    $troops = @($battle.Units | Where-Object { -not $_.IsPrincess -and -not $_.IsTower -and -not $_.IsSpawner })
    Assert-True ($troops.Count -eq 2) '部队数量不对'
    Assert-True ($troops[0].Y -gt $troops[1].Y) "上排 Y 应大于下排：$($troops[0].Y) vs $($troops[1].Y)"
    Assert-True ($battle.Princess.Y -eq 0.0) '公主必须锁在中轴'

    Assert-True ($grid.Unlock([Ninequeen.Battle.GridPos]::new(2, 4))) '底行格解锁失败'
    $battle2 = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg, $null, $null)
    $troops2 = @($battle2.Units | Where-Object { -not $_.IsPrincess -and -not $_.IsTower -and -not $_.IsSpawner })
    Assert-True ($troops2[0].Y -eq $troops[0].Y -and $troops2[1].Y -eq $troops[1].Y) '解锁新行后原军阵的 Y 不能改变'
}

Invoke-Scenario '五条行带统一排为 2 列 × 10 人，同排不同军阵互不重叠' {
    $stage = New-Stage
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $null = $grid.Place([Ninequeen.Battle.GridPos]::new(1, 2), $stage.FindCard('princess'))
    $troop = $stage.FindCard('guard')
    $troop.baseUnitCount = 20
    $troop.unitSpacing = 0.46
    $troop.formationBand = 'Back'
    foreach ($row in 0..4) {
        $pos = [Ninequeen.Battle.GridPos]::new(2, $row)
        if (!$grid.IsUnlocked($pos)) { Assert-True ($grid.Unlock($pos)) "第 $row 行解锁失败" }
        $null = $grid.Place($pos, $troop)
    }
    $adjacentPos = [Ninequeen.Battle.GridPos]::new(3, 2)
    $null = $grid.Place($adjacentPos, $troop)
    foreach ($shape in 'Phalanx', 'Column', 'Skirmish') {
        $troop.formationShape = $shape
        $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg)
        $previousMin = $cfg.yMax
        foreach ($row in 0..4) {
            $formation = @($battle.Units | Where-Object { !$_.IsPrincess -and $_.SourcePos.Y -eq $row -and $_.SourcePos.X -eq 2 })
            $bounds = $formation.Y | Measure-Object -Minimum -Maximum
            $uniquePositions = @($formation | ForEach-Object { "$($_.X),$($_.Y)" } | Sort-Object -Unique)
            Assert-True ($formation.Count -eq 20 -and $uniquePositions.Count -eq 20) "$shape 第 ${row} 行应有 20 个独立站位"
            $columns = @($formation | Group-Object X)
            Assert-True ($columns.Count -eq 2 -and $columns[0].Count -eq 10 -and $columns[1].Count -eq 10 -and
                @($formation.Y | Sort-Object -Unique).Count -eq 10) "$shape 满编应排为 X 轴 2 列 × Y 轴 10 人"
            $lanes = @($formation.Y | Sort-Object -Unique)
            for ($i = 1; $i -lt $lanes.Count; $i++) {
                Assert-True ($lanes[$i] - $lanes[$i - 1] -ge $cfg.separationRadius * 0.99) "$shape 同列相邻士兵的 Y 间距不足"
            }
            $minimumGap = if ($row -eq 0) { 0.25 } else { 0.5 }
            Assert-True ($previousMin - $bounds.Maximum -ge $minimumGap -and $bounds.Minimum -ge $cfg.yMin + 0.25) "$shape 相邻行或地面边缘间距不足"
            $previousMin = $bounds.Minimum
        }
        $centerRanks = @($battle.Units | Where-Object { !$_.IsPrincess -and $_.SourcePos.Y -eq 2 } |
            Select-Object -ExpandProperty X | Sort-Object -Unique)
        Assert-True ($centerRanks.Count -eq 4) "$shape 同行的两个军阵占用了相同的 X 位置"
        for ($i = 1; $i -lt $centerRanks.Count; $i++) {
            Assert-True ($centerRanks[$i] - $centerRanks[$i - 1] -ge $cfg.separationRadius * 0.99) "$shape 同行军阵 X 间距不足"
        }
    }
    $grid.At([Ninequeen.Battle.GridPos]::new(2, 2)).actualUnitCount = 13
    $troop.initialDeployCount = 4
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg)
    Assert-True ($battle.ArmyStrength.FriendlyActiveUnits -eq 114 -and $battle.ArmyStrength.FriendlyReserveUnits -eq 0) '13 人编制应全员首发'
    $partial = @($battle.Units | Where-Object { !$_.IsPrincess -and $_.SourcePos.X -eq 2 -and $_.SourcePos.Y -eq 2 })
    $columns = @($partial | Group-Object X | Sort-Object { [float]$_.Name } -Descending)
    Assert-True ($columns.Count -eq 2 -and $columns[0].Count -eq 10 -and $columns[1].Count -eq 3) '13 人应先填满前列的 10 人，再在后列放 3 人'
}

Invoke-Scenario '离屏炮台：不占位、不承伤、能输出；镜像局标记' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $battle.AddPrincess(2.0, 200)

    $emitter = [Ninequeen.Battle.TowerEmitter]::new()
    $emitter.CardId = 'tower'; $emitter.OriginY = 0.0; $emitter.Damage = 10
    $emitter.Range = 9.0; $emitter.Interval = 1.0
    $null = $battle.AddTowerEmitter($emitter)

    $enemy = New-Unit2D 'drone' 'Enemy' 6.0 0.0 200 5 1.0 1.0 0.0
    $null = $battle.AddUnit($enemy)

    for ($i = 0; $i -lt 90; $i++) { $battle.Step(1.0 / 30.0) }
    Assert-True ($enemy.Hp -lt 200) '离屏炮台没有输出'
    Assert-True (($battle.Units | Where-Object { $_.IsTower }).Count -eq 0) '塔不该出现在实体列表'

    $battle.FriendlyFaction = 'void'
    $battle.EnemyFaction = 'void'
    Assert-True ($battle.IsMirrorMatch) '同阵营内战应标记镜像局'
    Assert-True ($battle.StrengthRatio -gt 0 -and $battle.StrengthRatio -lt 1) '兵力比应在 0~1 之间'
}
# ---------------------------------------------------------------- 场景 7 战役结构
function New-DemoCampaign {
    $campaign = [Ninequeen.Battle.CampaignSpec]::new()
    $campaign.title = '测试大陆'
    for ($i = 1; $i -le 9; $i++) {
        $region = [Ninequeen.Battle.RegionSpec]::new()
        $region.id = "r$i"
        $region.name = "第 $i 领"
        $region.isStart = ($i -eq 1)
        $region.mapX = ($i - 1) % 3
        $region.mapY = [math]::Floor(($i - 1) / 3)
        for ($s = 1; $s -le 9; $s++) {
            $stage = [Ninequeen.Battle.StageSpec]::new()
            $stage.id = "r$i-$s"
            $stage.title = "第 $i 领 · 第 $s 关"
            $stage.startGold = 20
            $region.stages.Add($stage)
        }
        $campaign.regions.Add($region)
    }
    for ($i = 1; $i -lt 9; $i++) {
        $campaign.regions[$i - 1].neighbors.Add("r$($i + 1)")
        $campaign.regions[$i].neighbors.Add("r$i")
    }
    return $campaign
}

Invoke-Scenario '战役结构：9 领 × 9 关 = 81 关' {
    $campaign = New-DemoCampaign
    $errors = $campaign.Validate()
    Assert-True ($errors.Count -eq 0) "内容自检失败：$($errors -join '; ')"

    $state = [Ninequeen.Battle.CampaignState]::new($campaign)
    Assert-True ($state.TotalStageCount -eq 81) "总关卡应为 81，实际 $($state.TotalStageCount)"
    Assert-True ($state.IsRegionUnlocked('r1')) '起始领没开放'
    Assert-True (-not $state.IsRegionUnlocked('r2')) '相邻领不该一开始就开放'
    Assert-True ($state.IsStageUnlocked('r1', 0)) '起始领第一关没开放'
    Assert-True (-not $state.IsStageUnlocked('r1', 1)) '第二关不该一开始就开放'
    Assert-True ($state.NextStage().id -eq 'r1-1') "下一关应为 r1-1，实际 $($state.NextStage().id)"
}

Invoke-Scenario '地域压制：清空起始领后解锁相邻领' {
    $campaign = New-DemoCampaign
    $state = [Ninequeen.Battle.CampaignState]::new($campaign)

    for ($s = 1; $s -le 9; $s++) {
        Assert-True ($state.IsStageUnlocked('r1', $s - 1)) "第 $s 关没按顺序开放"
        $done = $state.Complete("r1-$s")
        Assert-True $done "第 $s 关结算失败"
    }

    Assert-True ($state.IsRegionConquered('r1')) '清空 9 关后应压制 r1'
    Assert-True ($state.ConqueredRegionCount -eq 1) "压制数应为 1，实际 $($state.ConqueredRegionCount)"
    Assert-True ($state.ClearedStageCount -eq 9) "已通关卡应为 9，实际 $($state.ClearedStageCount)"
    Assert-True ($state.IsRegionUnlocked('r2')) '压制 r1 后应解锁 r2'
    Assert-True (-not $state.IsRegionUnlocked('r3')) 'r3 不该被隔空解锁'
    Assert-True ($state.NextStage().id -eq 'r2-1') "下一关应为 r2-1，实际 $($state.NextStage().id)"
}

Invoke-Scenario '内容自检：重复关卡 id 与不对称邻接会被抓出来' {
    $campaign = New-DemoCampaign
    $campaign.regions[1].stages[0].id = 'r1-1'
    $errors = $campaign.Validate()
    Assert-True ($errors.Count -gt 0) '重复关卡 id 没被抓到'

    $campaign = New-DemoCampaign
    $null = $campaign.regions[2].neighbors.Remove('r2')
    $errors = $campaign.Validate()
    Assert-True ($errors.Count -gt 0) '不对称邻接没被抓到'
}
Write-Host ''

# ---------------------------------------------------------------- 第二阶段军阵、进度与三阵营机制
. (Join-Path $PSScriptRoot 'Read-9queenConfig.ps1')
$stage2Content = Import-NinequeenContent $project

Invoke-Scenario '四阵营36张常驻牌与5张临时法术均能读取配置' {
    $cards = @($stage2Content.Factions.cards)
    Assert-True ($cards.Count -eq 41 -and @($cards | Where-Object isTemporarySpell).Count -eq 5) '卡表应为36张常驻牌加5张临时法术'
    $limits = $stage2Content.Factions.battlefield
    Assert-True ($limits.maxActiveFriendlyUnits -eq 500 -and $limits.maxActiveEnemyUnits -eq 500) '配置必须限制双方各 500 名士兵'
    Assert-True (@($cards | Where-Object { $_.type -eq 'Troop' -and $_.initialDeployCount -ne 20 }).Count -eq 0) '部队卡的首发上限都应为 20'
    foreach ($faction in 'void', 'spell', 'greed', 'tower') {
        $factionCards = @($cards | Where-Object { $_.faction -eq $faction -and !$_.isTemporarySpell })
        Assert-True ($factionCards.Count -eq 9 -and @($factionCards | Where-Object type -eq 'Princess').Count -eq 1) "阵营 $faction 的卡表不完整"
    }
}

Invoke-Scenario '常驻与临时卡池隔离，旧阵营奖励和10G重抽不生成遗留或临时牌' {
    $removed = @('tome_ember', 'tome_fire', 'enchant_blood', 'enchant_wall', 'chain_lightning')
    $cards = @($stage2Content.Cards.Values)
    Assert-True ($cards.Count -eq 41 -and @($cards | Where-Object isTemporarySpell).Count -eq 5 -and
        @($stage2Content.Prologue.cards).Count -eq 0) '合并卡表应为36常驻+5临时，序章不追加遗留牌'
    foreach ($faction in 'void', 'spell', 'greed', 'tower') {
        Assert-True (@($cards | Where-Object { $_.faction -eq $faction -and !$_.isTemporarySpell }).Count -eq 9) "阵营 $faction 应恰有9张常驻生产卡"
    }
    foreach ($id in $removed) {
        Assert-True (!$stage2Content.Cards.Contains($id)) "已删除的卡 $id 仍在合并卡表中"
    }

    $verifyChoices = {
        param($sim, $stage, $context)
        $offers = @($sim.RewardChoices)
        $ban = $stage.RuleText([Ninequeen.Battle.RuleType]::BanCardType)
        Assert-True ($sim.Phase -eq 'Reward' -and $offers.Count -eq 3 -and
            @($offers.id | Sort-Object -Unique).Count -eq 3) "$context 应提供三张去重候选"
        foreach ($card in $offers) {
            Assert-True ($stage2Content.Cards.Contains($card.id) -and $removed -notcontains $card.id -and
                $card.faction -eq $stage.faction -and !$card.isTemporarySpell -and
                ($card.type -ne 'Princess' -or ($card.allowPrincessStacking -and $sim.Grid.HasPrincess -and $sim.Grid.CanStack($sim.Grid.PrincessPos,$card))) -and
                "$($card.type)" -ne $ban) "$context 候选 $($card.id) 不属于当前合法生产卡表"
        }
    }

    $rewardRuns = 0
    $rerolls = 0
    foreach ($definition in $stage2Content.Prologue.stages) {
        foreach ($id in @($definition.pool) + @($definition.deck)) {
            Assert-True ($stage2Content.Cards.Contains($id) -and $removed -notcontains $id) "关卡 $($definition.id) 的卡池或牌组仍引用旧牌 $id"
        }
        foreach ($seed in 1..16) {
            $stage = New-NinequeenStage $stage2Content $definition
            $stage.seed = [uint32]$seed
            $sim = [Ninequeen.Battle.BattleSim]::new($stage)
            $sim.RegisterEnemies($stage2Content.Enemies)
            Assert-True ($sim.Place('princess', (& $p 1 1)) -and $sim.StartWave()) "真实关卡 $($definition.id) 无法进入奖励测试"
            $sim.NotifyWaveClearedExternally()
            & $verifyChoices $sim $stage "$($definition.id) seed=$seed 首次奖励"
            $rewardRuns++
            while ($sim.Gold -ge $sim.GetRewardRerollCost()) {
                $before = $sim.CaptureRunSnapshot()
                Assert-True ($sim.GetRewardRerollCost() -eq 10 -and $sim.RerollRewards() -eq 'Ok' -and
                    $sim.Gold -eq $before.gold - 10) '真实生产卡池重抽应恰好花费 10G'
                & $verifyChoices $sim $stage "$($definition.id) seed=$seed 重抽"
                $after = $sim.CaptureRunSnapshot()
                Assert-True (($after.hand -join ',') -eq ($before.hand -join ',') -and
                    ($after.drawPile -join ',') -eq ($before.drawPile -join ',') -and
                    ($after.discardPile -join ',') -eq ($before.discardPile -join ',')) '生产奖励重抽不能改变手牌或牌堆'
                $rerolls++
            }

            $offers = @($sim.RewardChoices.id)
            $choice = $seed % 3
            $unpicked = @($offers | Where-Object { $_ -ne $offers[$choice] })
            $before = $sim.CaptureRunSnapshot()
            Assert-True ($sim.ChooseReward($choice) -eq 'Ok') '生产候选应能正常选牌'
            $after = $sim.CaptureRunSnapshot()
            $addedDiscards = @($after.discardPile | Select-Object -Skip $before.discardPile.Count)
            Assert-True ($after.hand.Count -eq $before.hand.Count + 1 -and $after.hand[$after.hand.Count - 1] -eq $offers[$choice] -and
                ($addedDiscards -join ',') -eq ($unpicked -join ',') -and
                ($after.drawPile -join ',') -eq ($before.drawPile -join ',')) '生产奖励只应让所选一张入手，另外两张进入弃牌堆'
        }
    }
    Assert-True ($rewardRuns -eq 48 -and $rerolls -ge 48) '必须覆盖三关各 16 个种子的首次奖励与可支付的重抽'
    Write-Host "  真实配置奖励 $rewardRuns 次，10G 重抽 $rerolls 次"
}

Invoke-Scenario '骸骨枪骑从第二列隔着灰烬侍从突刺' {
    $stage = New-Stage
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $shield = $stage2Content.Cards['ash_squire']
    $lancer = $stage2Content.Cards['bone_lancer']
    $null = $grid.Place((& $p 0 1), $stage.FindCard('princess'))
    $guardCell = $grid.Place((& $p 1 1), $shield)
    $lancerCell = $grid.Place((& $p 2 1), $lancer)
    $guardCell.actualUnitCount = 1
    $lancerCell.actualUnitCount = 20

    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg)
    $guard = $battle.Units | Where-Object CardId -eq 'ash_squire' | Select-Object -First 1
    $lancers = @($battle.Units | Where-Object CardId -eq 'bone_lancer')
    $rearX = ($lancers.X | Measure-Object -Minimum).Minimum
    $rear = $lancers | Where-Object { $_.X -eq $rearX } |
        Sort-Object { [math]::Abs($_.Y - $guard.Y) } | Select-Object -First 1
    $targetX = $guard.X + $guard.Range * 0.55
    $target = $battle.AddUnit((New-Unit2D 'lance_target' 'Enemy' $targetX $guard.Y 10000 0 1 1 0))
    Assert-True ($rear.Range -ge 2.2 * $guard.Range -and $rear.Range -le 2.5 * $guard.Range) '枪骑射程应为盾兵的 2.2 到 2.5 倍'
    Assert-True ($rearX -lt $guard.X -and $targetX - $rearX -gt $guard.Range + $cfg.separationRadius) '场景必须让盾兵挡在第二列枪骑与敌军之间'

    $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds)
    $strikes = @($battle.Events | Where-Object { $_.Kind -eq 'Attack' -and $_.TargetId -eq $target.Id })
    Assert-True ($strikes.SourceId -contains $guard.Id -and $strikes.SourceId -contains $rear.Id -and
        [math]::Abs($rear.X - $rearX) -lt 0.001) '第二列枪骑应原地出手，与前排盾兵同时命中同一目标'
}

Invoke-Scenario '军阵首发、后备属性、同屏护栏、阵亡补发和赶路加速' {
    $stage = New-Stage
    $guard = $stage.FindCard('guard')
    $guard.baseUnitCount = 7
    $guard.formationShape = 'Phalanx'; $guard.unitSpacing = 0.27
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place((& $p 0 0), $stage.FindCard('princess'))
    $cell = $grid.Place((& $p 1 1), $guard)
    $null = $grid.Place((& $p 2 1), $stage.FindCard('banner'))
    $cell.AddEnchantment($stage.FindCard('test_armor_enchant'))
    $cell.AddEnchantment($stage.FindCard('test_armor_enchant'))
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $cfg.maxActiveFriendlyUnits = 4; $cfg.reinforceInterval = 0.5; $cfg.reinforceBatchSize = 2
    $cfg.leftSpawnX = 0.1; $cfg.reinforceApproachSpeedMult = 1.5; $cfg.targetAlertRange = 3
    $wave = New-Wave -Name '军阵' -Roster @{ red = 3 } -SpawnInterval 8
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '赤军' -Health 200 -Damage 2 -Speed 0.2))
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg, $wave, $enemies)
    $first = @($battle.Units | Where-Object CardId -eq 'guard')
    Assert-True ($first.Count -eq 4 -and $battle.Reserves[0].Remaining -eq 3) '应有四个首发实体和三个后备'
    Assert-True (@($first.Y | Select-Object -Unique).Count -eq 4) '盾墙应按 Y 展开'
    Assert-True ($first[0].Damage -eq 11 -and $first[0].DamageReduction -eq 6) '首发遗漏光环或叠层护甲'
    $strength = $battle.ArmyStrength
    Assert-True ($strength.FriendlyActiveUnits -eq 5 -and $strength.FriendlyReserveUnits -eq 3 -and $strength.FriendlyHp -eq 450) '我方兵力统计没有包含公主和梯队'
    Assert-True ($strength.EnemyPendingUnits -eq 3 -and $strength.EnemyHp -eq 600) '敌方兵力统计遗漏未入场敌军'

    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    for ($i = 0; $i -lt 15; $i++) { $battle.Step($dt) }
    Assert-True ($battle.Reserves[0].Remaining -eq 3 -and $battle.ArmyStrength.EnemyPendingUnits -eq 2) '同屏满员应停发，敌军应完成入场转移'
    $enemy = $battle.Units | Where-Object Side -eq 'Enemy' | Select-Object -First 1
    $enemy.Y = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $cell.Pos.Y, $cfg)
    $first[0].Hp = 0
    $first[1].Hp = 0
    for ($i = 0; $i -lt 14; $i++) { $battle.Step($dt) }
    Assert-True ($battle.Reserves[0].Remaining -eq 3) '梯队不应提前补发'
    $battle.Step($dt)
    $reinforcements = @($battle.Units | Where-Object IsApproaching)
    Assert-True ($reinforcements.Count -eq 2 -and $battle.Reserves[0].Remaining -eq 1) '下一周期应定量补发'
    $arrived = $reinforcements[0]
    Assert-True ($arrived.SourcePos -eq $cell.Pos -and $arrived.Damage -eq 11 -and $arrived.DamageReduction -eq 6) '梯队没有继承来源、光环或叠层'
    $expectedX = $cfg.leftSpawnX + $cfg.troopSpeed * $cfg.reinforceApproachSpeedMult * $dt
    $spawnEvents = @($battle.Events | Where-Object Kind -eq 'UnitSpawned')
    $centroidX = ($reinforcements.X | Measure-Object -Average).Average
    Assert-True ($spawnEvents.Count -eq 2 -and $spawnEvents[0].X -eq $cfg.leftSpawnX -and
        $spawnEvents[1].X -eq $cfg.leftSpawnX -and [math]::Abs($centroidX - $expectedX) -lt 0.001) '增援必须从左边界以配置倍率赶路'
    Assert-True ($battle.ArmyStrength.FriendlyActiveUnits -eq 5 -and $battle.ArmyStrength.FriendlyReserveUnits -eq 1) '补发后同屏或后备统计错误'

    $enemy.X = $arrived.X + 2
    $battle.Step($dt)
    $afterX = ($reinforcements.X | Measure-Object -Average).Average
    Assert-True (@($reinforcements | Where-Object IsApproaching).Count -eq 0 -and
        [math]::Abs($afterX - $centroidX - $cfg.troopSpeed * $dt) -lt 0.001) '进入警戒范围应立即恢复基础移速'
}

Invoke-Scenario '额外产兵排入左边界军阵护栏，分组敌人按配置脉冲刷新' {
    $stage = New-Stage
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place((& $p 1 1), $stage.FindCard('princess'))
    $spawner = $stage.FindCard('spawner')
    $spawner.effectPower = 0.5
    $spawner.effectCount = 2
    $null = $grid.Place((& $p 0 0), $spawner)
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '敌军' -Health 200))
    $wave = ConvertTo-NinequeenRecord @{
        pulses = @(
            @{ delay = 0; interval = 0; roster = @(@{ id = 'red'; count = 2 }) },
            @{ delay = 1; interval = 0; roster = @(@{ id = 'red'; count = 1 }) }
        )
    } ([Ninequeen.Battle.WaveSpec])
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $cfg.maxActiveFriendlyUnits = 1
    $cfg.reinforceInterval = 0.5
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg, $wave, $enemies)
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    $battle.Step($dt)
    Assert-True ($battle.ArmyStrength.EnemyActiveUnits -eq 2 -and $battle.ArmyStrength.EnemyPendingUnits -eq 1) '首批敌军应同时进场'
    for ($i = 0; $i -lt 16; $i++) { $battle.Step($dt) }
    Assert-True ($battle.ArmyStrength.FriendlyActiveUnits -eq 2 -and $battle.ArmyStrength.FriendlyReserveUnits -eq 1) '战中产兵也应使用同一梯队与同屏上限'
    Assert-True (@($battle.Snapshot() | Where-Object CardId -eq 'spawner').Count -eq 0) '兵营不得生成战场实体视图'
    for ($i = 0; $i -lt 14; $i++) { $battle.Step($dt) }
    Assert-True ($battle.ArmyStrength.EnemyActiveUnits -eq 3 -and $battle.ArmyStrength.EnemyPendingUnits -eq 0) '脉冲间歇后应刷出下一批'
}

Invoke-Scenario '单格后备凑齐空位后按整列从左侧增援，敌军满员时保留待刷单位' {
    $stage = New-Stage
    $guard = $stage.FindCard('guard')
    $guard.baseUnitCount = 35
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place((& $p 1 1), $stage.FindCard('princess'))
    $pos = & $p 0 0
    $null = $grid.Place($pos, $guard)
    $wave = ConvertTo-NinequeenRecord @{
        pulses = @(@{ delay = 0; interval = 0; roster = @(@{ id = 'red'; count = 3 }) })
    } ([Ninequeen.Battle.WaveSpec])
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '敌军' -Health 200 -Speed 0.1))
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $cfg.reinforceInterval = 0.5
    $cfg.maxActiveEnemyUnits = 2
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $cfg, $wave, $enemies)
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    for ($i = 0; $i -lt 15; $i++) { $battle.Step($dt) }
    $summary = $battle.ArmyStrength
    Assert-True ($summary.FriendlyActiveUnits -eq 21 -and $summary.FriendlyReserveUnits -eq 15) '满编地块必须等待本格空位，即使全局有余量'
    Assert-True ($summary.EnemyActiveUnits -eq 2 -and $summary.EnemyPendingUnits -eq 1) '敌方满员时不得丢弃待刷单位'
    $friendly = $battle.Units | Where-Object CardId -eq 'guard' | Select-Object -First 1
    $enemy = $battle.Units | Where-Object Side -eq 'Enemy' | Select-Object -First 1
    $friendly.Hp = 0
    $enemy.Hp = 0
    $battle.Step($dt)
    $summary = $battle.ArmyStrength
    Assert-True ($summary.EnemyActiveUnits -eq 2 -and $summary.EnemyPendingUnits -eq 0) '空位出现后应继续刷出到期敌军'
    Assert-True ($summary.FriendlyActiveUnits -eq 20 -and $summary.FriendlyReserveUnits -eq 15) '己方应等待下次补兵周期'
    for ($i = 0; $i -lt 14; $i++) { $battle.Step($dt) }
    $summary = $battle.ArmyStrength
    Assert-True ($summary.FriendlyActiveUnits -eq 20 -and $summary.FriendlyReserveUnits -eq 15) '空出一个身位时，后备不应零散地补发'
    $rowY = [Ninequeen.Battle.BattleCompiler]::RowY($grid, $pos.Y, $cfg)
    foreach ($column in @( @{ Deaths = 9; Size = 10; Remaining = 5 }, @{ Deaths = 5; Size = 5; Remaining = 0 } )) {
        $eventStart = $battle.Events.Count
        $battle.Units | Where-Object { $_.CardId -eq 'guard' -and $_.Hp -gt 0 } |
            Select-Object -First $column.Deaths | ForEach-Object { $_.Hp = 0 }
        for ($i = 0; $i -lt 15; $i++) { $battle.Step($dt) }
        $events = @($battle.Events | Select-Object -Skip $eventStart | Where-Object Kind -eq 'UnitSpawned')
        $lanes = @($events.Y | Sort-Object -Unique)
        Assert-True ($events.Count -eq $column.Size -and $lanes.Count -eq $column.Size -and
            @($events | Where-Object X -ne $cfg.leftSpawnX).Count -eq 0 -and
            [math]::Abs(($lanes[0] + $lanes[-1]) * 0.5 - $rowY) -lt 0.001) '整列后备须在左边界同一刻按 Y 对称刷出'
        for ($i = 1; $i -lt $lanes.Count; $i++) {
            Assert-True ($lanes[$i] - $lanes[$i - 1] -ge $cfg.separationRadius * 0.99) '后备同列相邻士兵间距不足'
        }
        $arrivals = @($battle.Units | Where-Object { $events.TargetId -contains $_.Id -and $_.SourcePos -eq $pos })
        $strength = $battle.ArmyStrength
        Assert-True ($arrivals.Count -eq $column.Size -and $strength.FriendlyReserveUnits -eq $column.Remaining -and
            $strength.FriendlyActiveUnits -eq 21) '增援应保留地块归属、消耗对应后备且不突破单格上限'
    }
}

Invoke-Scenario '快照深拷贝军阵和附魔，节点缺卡仍可恢复并拒绝无效快照' {
    $stage = New-Stage
    $stage.FindCard('guard').baseUnitCount = 8
    $sim = New-Sim -Stage $stage
    $null = $sim.Place('princess', (& $p 1 1))
    $null = $sim.Place('guard', (& $p 0 0))
    $cell = $sim.Grid.At((& $p 0 0))
    $null = $sim.Place('test_damage_enchant', $cell.Pos)
    $cell.AddEnchantment($stage.FindCard('test_damage_enchant'))
    $cell.actualUnitCount += 3
    $cell.permanentAttack = 5
    $sim.NodeIndex = 4
    $rolled = $sim.RerollHand()
    Assert-True ($rolled -eq 'Ok') '测试节点未能重抽'
    $checkpoint = $sim.CaptureRunSnapshot()
    $saved = $checkpoint.cells | Where-Object cardId -eq 'guard'
    $cell.AddEnchantment($stage.FindCard('test_damage_enchant'))
    $cell.permanentAttack += 1
    Assert-True ($saved.enchantStacks['test_damage_enchant'] -eq 2 -and $saved.permanentAttack -eq 5) '快照字段与规则层共享了可变状态'

    $opts = [System.Text.Json.JsonSerializerOptions]::new()
    $opts.IncludeFields = $true
    $serialized = [System.Text.Json.JsonSerializer]::Serialize($checkpoint, [Ninequeen.Battle.RunSnapshot], $opts)
    $checkpoint = [System.Text.Json.JsonSerializer]::Deserialize($serialized, [Ninequeen.Battle.RunSnapshot], $opts)
    $next = [Ninequeen.Battle.StageSpec]::new()
    $next.id = 'next'
    $fresh = [Ninequeen.Battle.BattleSim]::new($next)
    Assert-True ($fresh.RestoreFromSnapshot($checkpoint, $next) -eq 'Ok') '恢复新节点时应能解析旧节点卡牌'
    $restored = $fresh.Grid.At($cell.Pos)
    Assert-True ($restored.actualUnitCount -eq 11 -and $restored.permanentAttack -eq 5 -and $restored.enchantStacks['test_damage_enchant'] -eq 2) '跨节点军阵或附魔没有完整恢复'
    $checkpoint.cells[1].x = 100
    Assert-True ($fresh.RestoreFromSnapshot($checkpoint, $next) -eq 'InvalidTarget' -and $fresh.Grid.At($cell.Pos) -eq $restored) '坏快照不应改动当前运行状态'
    Assert-True ($fresh.GetRerollCost() -eq 10 -and $fresh.NodeIndex -eq 4 -and $fresh.CaptureRunSnapshot().rngSteps -eq $checkpoint.rngSteps) '新节点重抽归零，但 RNG 步数与节点索引应保留'

    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    $null = $session.Play('princess', (& $p 1 1))
    $beforeWave = $session.Build.CaptureRunSnapshot()
    $session.ForceStart()
    Assert-True $session.InCombat '快照测试未创建战斗'
    Assert-True ($session.Build.RestoreFromSnapshot($beforeWave, $next) -eq 'Ok' -and $null -eq $session.Combat) '底座跨节点恢复时也应清掉会话里旧的 2D 战斗'
}

Invoke-Scenario '冥旗只加成十字五格的士兵与塔，大书库复制已有附魔层' {
    $stage = New-Stage
    $stage.pool.Add($stage2Content.Cards['void_banner'])
    $stage.deck.Add('void_banner')
    $library = New-Card -Id 'test_library' -Name '大书库' -Type Building -Cost 0 -Health 40
    $library.effect = 'copy_enchant'; $library.effectChance = 1
    $stage.pool.Add($library)
    $stage.deck.Add($library.id)
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 0 0))) '公主布防失败'

    $cross = @(@(1,1), @(1,0), @(0,1), @(2,1), @(1,2))
    foreach ($pos in $cross) {
        $cardId = if ($pos[0] -eq 2) { 'tower' } else { 'guard' }
        Assert-True ($sim.Place($cardId, (& $p $pos[0] $pos[1]))) '冥旗测试十字未布满'
    }
    Assert-True ($sim.Place('tower', (& $p 2 2))) '边角对照塔布防失败'
    Assert-True ($sim.Place($library.id, (& $p 0 2))) '大书库布防失败'
    $ward = $sim.Grid.At((& $p 1 2))
    Assert-True ($sim.Place('test_damage_enchant', $ward.Pos)) '附魔失败'
    Assert-True ($sim.PlayTome('void_banner', (& $p 1 1)) -eq 'Ok') '冥旗应打到指定棋盘格'
    foreach ($pos in $cross) {
        $buffed = $sim.Grid.At((& $p $pos[0] $pos[1]))
        Assert-True ($buffed.permanentAttack -eq 2 -and $buffed.permanentAttackFraction -gt 0.1) '十字目标永久增益缺失'
    }
    Assert-True ($sim.Grid.At((& $p 2 2)).permanentAttack -eq 0 -and $sim.TomesPlayed -eq 1) '斜角不应被加成'
    Assert-True ($sim.StartWave()) '没有进入结算测试'
    $sim.NotifyWaveClearedExternally()
    Assert-True ($ward.enchantStacks['test_damage_enchant'] -eq 2) '大书库应在相邻已附魔格复制一层'
}

Invoke-Scenario '阵亡、复生、护盾、击杀和额外掉金各走一次真实事件' {
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds
    $battle = [Ninequeen.Battle.Battle2D]::new($null)
    $princess = $battle.AddPrincess(2, 120)
    $princeSpec = New-Card -Id 'test_princess' -Name '虚无' -Type Princess -Cost 0
    $princeSpec.friendlyDeathsPerTrigger = 1; $princeSpec.deathShield = 3
    $princeSpec.shieldDuration = 2; $princeSpec.deathAttackBonus = 2
    $princess.Card = $princeSpec
    $guard = $battle.AddUnit((New-Unit2D 'guard' 'Player' 5.0 0.0 6 1 1.0 1.0 0.0))
    $guard.ReviveFraction = 0.5
    $null = $battle.AddUnit((New-Unit2D 'enemy' 'Enemy' 5.8 0.0 200 20 1.0 0.1 0.0))
    $script:friendlyDeathsObserved = 0
    $script:killsObserved = 0
    $battle.add_OnFriendlyUnitDied([Action[Ninequeen.Battle.Unit2D]]{ param($victim) $script:friendlyDeathsObserved++ })
    $battle.add_OnEntityKilled([Action[Ninequeen.Battle.Unit2D,Ninequeen.Battle.Unit2D]]{ param($killer, $victim) $script:killsObserved++ })
    $battle.Step($dt)
    Assert-True ($guard.Hp -eq 3 -and $guard.HasRevived -and $battle.FriendlyDeaths -eq 1) '首次阵亡复生应保留真实阵亡计数'
    for ($i = 0; $i -lt 7; $i++) { $battle.Step($dt) }
    Assert-True (!$guard.Alive -and $script:friendlyDeathsObserved -eq 2 -and $script:killsObserved -eq 2) '复生后的阵亡只能再次触发一次'
    Assert-True ($princess.WaveBonusDamage -eq 4 -and $princess.Shield -eq 6) '每次达标都应为公主加护盾与本波输出'

    $goldFight = [Ninequeen.Battle.Battle2D]::new($null)
    $greed = $goldFight.AddPrincess(2, 100)
    $greed.Card = New-Card -Id 'test_gold_princess' -Name '处刑掉金测试' -Type Princess -Cost 0
    $greed.Card.extraGoldPerKill = 3
    $greed.GoldDropChance = 1; $greed.GoldDropAmount = 2
    $marked = $goldFight.AddUnit((New-Unit2D 'reward' 'Enemy' 2.8 0.0 1 1 1.0 1.0 0.0))
    $marked.KillGold = 1
    $script:goldObserved = 0
    $goldFight.add_OnGoldEarned([Action[int]]{ param($amount) $script:goldObserved += $amount })
    $goldFight.Step($dt)
    $goldFight.Step($dt)
    Assert-True ($goldFight.EnemyDeaths -eq 1 -and $goldFight.GoldEarned -eq 6 -and $script:goldObserved -eq 6) '基础掉金、公主处刑与点金叠加应只入账一次'
}

Invoke-Scenario '离屏治疗塔按血量百分比治疗公主，镜像计量条取备用色' {
    $stage = New-Stage
    $stage.faction = 'spell'
    $stage.factions.Add((ConvertTo-NinequeenRecord $stage2Content.Factions.factions[1] ([Ninequeen.Battle.FactionConfig])))
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $princess = $grid.Place((& $p 1 1), $stage2Content.Cards['arcane_princess'])
    $princess.Health = 24
    $null = $grid.Place((& $p 0 1), $stage2Content.Cards['salvation_spire'])
    $null = $grid.Place((& $p 1 0), $stage.FindCard('guard'))
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '镜像' -Faction 'spell'))
    $battle = [Ninequeen.Battle.BattleCompiler]::FromBoard($grid, $stage, $null, $stage.waves[0], $enemies)
    $guard = $battle.Units | Where-Object CardId -eq 'guard'
    $guard.Hp = 20
    $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds)
    Assert-True ($battle.Princess.Hp -eq 34 -and $guard.Hp -eq 20) '应按血量比例给公主治疗'
    Assert-True ($battle.Towers.Count -eq 1 -and $battle.ArmyStrength.FriendlyColor -ne $battle.ArmyStrength.EnemyColor) '塔应保持离屏，镜像应换色'
    Assert-True (@($battle.Events | Where-Object Kind -eq 'OffscreenTowerHealed').Count -eq 1) '应提供离屏治疗事件'
}

Invoke-Scenario '水井卖牌自动进入 2D，本波唯三操作，典籍真实生效且战后清空' {
    $stage = New-Stage
    $stage.deck.Clear()
    foreach ($id in 'test_fire_tome','guard','guard','guard') { $stage.deck.Add($id) }
    $stage.startingHand = 4
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '红军' -Health 30 -Damage 1))
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    Assert-True ($session.SetPrincessCommand('Retreat') -eq 'WrongPhase') '布防期不能下达战中指令'
    $prep = $session.CaptureViewState()
    Assert-True ($prep.Phase -eq 'Build' -and $prep.Cells.Length -eq 25 -and $prep.Hand.Length -eq 5 -and !$prep.HasPrincess) '可玩场景所需的布防快照不完整'
    Assert-True ($session.PlayHand(0, (& $p 1 1)) -eq 'Ok') '按手牌索引部署公主失败'
    $prep = $session.CaptureViewState()
    Assert-True ($prep.HasPrincess -and $prep.Entities.Length -eq 1 -and $prep.RerollCost -eq 10) '布防快照未同步公主、预览或经济状态'
    Assert-True ($session.PlayTome('test_fire_tome') -eq 'Ok' -and $session.Build.PendingWaveModifiers.Count -eq 1) '典籍预置失败'
    Assert-True ($session.Sell(0) -eq 'Ok' -and $session.InCombat -and $session.Build.Hand.Count -eq 2) '卖牌到两张应自动进入 2D'
    Assert-True ($session.Play('guard', (& $p 0 1)) -eq 'WrongPhase' -and $session.PlayTome('test_fire_tome') -eq 'WrongPhase') '战中不能出任何卡'
    Assert-True ($session.SetPrincessCommand('Retreat') -eq 'Ok') '后退指令未进入战斗'
    $combat = $session.Combat
    $session.Step()
    Assert-True ($combat.TickCount -eq 1) '编辑器固定步入口应推进一个 30Hz tick'
    $session.TickUntilWaveEnd()
    Assert-True (@($combat.Events | Where-Object Kind -eq 'WaveModifierTriggered').Count -gt 0) '典籍需进入真实 2D 时间轴'
    Assert-True ($combat.Princess.Facing -eq 1 -and $session.Build.ActiveWaveModifiers.Count -eq 0) '后撤朝右且典籍在结算后清空'
    Assert-True ($session.Build.WaveKills -eq $combat.EnemyDeaths) '会话对外的击杀数应与逐实体结算一致'
}

Invoke-Scenario '波次结算三选一，所选进手牌，其余两张进弃牌堆' {
    $stage = New-Stage
    $stage.startingHand = 5
    $stage.drawPerWave = 2
    $stage.deck.Clear()
    foreach ($i in 1..12) { $stage.deck.Add('guard') }
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '游魂' -Health 4 -Damage 1))
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok' -and
        $session.Play('guard', (& $p 1 0)) -eq 'Ok' -and $session.Build.StartWave()) '奖励场景无法开战'
    $deckBefore = $session.Build.DeckCount
    $handBefore = $session.Build.Hand.Count
    $session.TickUntilWaveEnd()
    $offers = @($session.Build.RewardChoices)
    Assert-True ($session.Build.Phase -eq 'Reward' -and $session.CaptureViewState().RewardChoices.Length -eq 3 -and
        @($offers.id | Sort-Object -Unique).Count -eq 3 -and @($offers | Where-Object type -eq 'Princess').Count -eq 0) '胜利后必须有三张可选奖励'
    Assert-True ($session.Build.DeckCount -eq $deckBefore -and $session.Build.Hand.Count -eq $handBefore) '仅展示奖励不能改变牌库或手牌'
    Assert-True (!$session.Build.StartWave() -and !$session.TryStartPreparedWave() -and
        $session.ChooseReward(-1) -eq 'InvalidTarget' -and $session.Build.Phase -eq 'Reward') '未选中有效奖励不能跳过'

    $pending = $session.Build.CaptureRunSnapshot()
    $opts = [System.Text.Json.JsonSerializerOptions]::new()
    $opts.IncludeFields = $true
    $json = [System.Text.Json.JsonSerializer]::Serialize($pending, [Ninequeen.Battle.RunSnapshot], $opts)
    $checkpoint = [System.Text.Json.JsonSerializer]::Deserialize($json, [Ninequeen.Battle.RunSnapshot], $opts)
    $resumed = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    Assert-True ($resumed.RestoreFromSnapshot($checkpoint, $stage) -eq 'Ok' -and $resumed.Build.Phase -eq 'Reward' -and
        ($resumed.Build.RewardChoices.id -join ',') -eq ($offers.id -join ',')) '待选奖励存档应恢复相同的选择顺序'

    $picked = $offers[1].id
    Assert-True ($session.ChooseReward(1) -eq 'Ok' -and $resumed.ChooseReward(1) -eq 'Ok' -and
        $session.Build.Phase -eq 'Build' -and $session.Build.RewardChoices.Count -eq 0) '选择一张后应进入下一年布防'
    $after = $session.Build.CaptureRunSnapshot()
    $unpicked = @($offers | Where-Object id -ne $picked | Select-Object -ExpandProperty id)
    $addedToHand = @($after.hand | Select-Object -Skip $handBefore)
    $addedToDiscard = @($after.discardPile | Select-Object -Skip $pending.discardPile.Count)
    Assert-True ($session.Build.DeckCount -eq $deckBefore + 3 -and $addedToHand.Count -eq 1 -and
        $addedToHand[0] -eq $picked -and ($after.drawPile -join ',') -eq ($pending.drawPile -join ',') -and
        $after.rngSteps -eq $pending.rngSteps -and
        ($addedToDiscard -join ',') -eq ($unpicked -join ',')) '选牌结算只能让所选的一张入手，两张未选牌进入弃牌堆，不能额外摸牌'
    foreach ($offer in $offers) {
        $before = @((@($pending.hand) + @($pending.drawPile) + @($pending.discardPile)) | Where-Object { $_ -eq $offer.id }).Count
        $now = @((@($after.hand) + @($after.drawPile) + @($after.discardPile)) | Where-Object { $_ -eq $offer.id }).Count
        Assert-True ($now -eq $before + 1) "候选牌 $($offer.id) 应仅增加一份"
    }
    Assert-True (($resumed.Build.Hand.id -join ',') -eq ($session.Build.Hand.id -join ',') -and
        $session.ChooseReward(0) -eq 'WrongPhase' -and $session.Build.DeckCount -eq $deckBefore + 3) '存档恢复后的抽牌应一致，且不能重复领取'

    foreach ($index in 0..2) {
        $stage.expandEvery = if ($index -eq 1) { 1 } else { 0 }
        $duplicateCards = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
        $sameIds = [System.Text.Json.JsonSerializer]::Deserialize($json, [Ninequeen.Battle.RunSnapshot], $opts)
        $sameIds.drawPile.Clear()
        $sameIds.discardPile.Clear()
        foreach ($offer in $offers) { $sameIds.discardPile.Add($offer.id) }
        Assert-True ($duplicateCards.RestoreFromSnapshot($sameIds, $stage) -eq 'Ok') '相同 CardId 的弃牌场景无法恢复'
        Assert-True ($duplicateCards.ChooseReward($index) -eq 'Ok') '三个选牌槽均应可单独选择'
        $result = $duplicateCards.Build.CaptureRunSnapshot()
        $delta = @($result.hand | Select-Object -Skip $sameIds.hand.Count)
        $oldDiscards = @($result.discardPile | Select-Object -First 3)
        $newDiscards = @($result.discardPile | Select-Object -Skip 3)
        $expectedDiscards = @($offers | Where-Object id -ne $offers[$index].id | Select-Object -ExpandProperty id)
        $expectedPhase = if ($index -eq 1) { 'Expand' } else { 'Build' }
        Assert-True ($delta.Count -eq 1 -and $delta[0] -eq $offers[$index].id -and $result.drawPile.Count -eq 0 -and
            $result.discardPile.Count -eq 5 -and ($oldDiscards -join ',') -eq ($offers.id -join ',') -and
            ($newDiscards -join ',') -eq ($expectedDiscards -join ',') -and $duplicateCards.Build.Phase -eq $expectedPhase) '即使旧弃牌与候选同名，也不能在选牌时全部洗回手牌'
    }

    $checkpoint.drawPile.Clear()
    $checkpoint.discardPile.Clear()
    $empty = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    Assert-True ($empty.RestoreFromSnapshot($checkpoint, $stage) -eq 'Ok') '空牌堆的结算状态应能恢复'
    $emptyDeck = $empty.Build.DeckCount
    $emptyHand = $empty.Build.Hand.Count
    Assert-True ($empty.ChooseReward(2) -eq 'Ok' -and $empty.Build.DeckCount -eq $emptyDeck + 3 -and
        $empty.Build.Hand.Count -eq $emptyHand + 1 -and $empty.Build.Hand[$emptyHand].id -eq $offers[2].id -and
        ($empty.Build.CaptureRunSnapshot().discardPile -join ',') -eq ($offers[0..1].id -join ',')) '牌堆耗尽时，仍需让所选直接入手并留下两张弃牌'
    $empty.Build.Draw(2)
    $reshuffled = @($empty.Build.Hand | Select-Object -Skip ($emptyHand + 1) | Select-Object -ExpandProperty id | Sort-Object)
    $expectedReshuffle = @($offers[0..1].id | Sort-Object)
    Assert-True ($empty.Build.DiscardPileCount -eq 0 -and ($reshuffled -join ',') -eq ($expectedReshuffle -join ',')) '后续抽牌应能正常洗回未选的两张'
}


Invoke-Scenario '结算候选固定 10G 重抽，存档复现且不改变手牌和牌堆' {
    $stage = New-Stage -Gold 100
    $stage.startingHand = 5
    $stage.deck.Clear()
    foreach ($i in 1..12) { $stage.deck.Add('guard') }
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemies.Add((New-Enemy -Id 'red' -Name '游魂' -Health 4 -Damage 1))
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    $prepGold = $session.Build.Gold
    $prep = $session.Build.CaptureRunSnapshot()
    Assert-True ($session.Build.GetRewardRerollCost() -eq 10 -and $session.RerollRewards() -eq 'WrongPhase' -and
        $session.Build.Gold -eq $prepGold -and $session.Build.CaptureRunSnapshot().rngSteps -eq $prep.rngSteps) '布防期不能刷新结算候选或扣款'
    Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok' -and
        $session.Play('guard', (& $p 1 0)) -eq 'Ok' -and $session.Build.StartWave()) '候选重抽场景无法开战'
    Assert-True ($session.RerollRewards() -eq 'WrongPhase') '战斗期间不能刷新候选'
    $session.TickUntilWaveEnd()
    $before = $session.Build.CaptureRunSnapshot()
    Assert-True ($session.Build.Phase -eq 'Reward' -and $before.rewardChoices.Count -eq 3) '重抽前必须处于三选一结算'
    $restored = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    Assert-True ($restored.RestoreFromSnapshot($before, $stage) -eq 'Ok') '待选快照无法恢复'
    foreach ($attempt in 1..3) {
        $oldChoices = @($session.Build.RewardChoices.id)
        Assert-True ($session.RerollRewards() -eq 'Ok' -and $restored.RerollRewards() -eq 'Ok') '足够金币时应能刷新候选'
        $after = $session.Build.CaptureRunSnapshot()
        Assert-True ($session.Build.Phase -eq 'Reward' -and $after.gold -eq $before.gold - 10 * $attempt -and
            $session.Build.GetRewardRerollCost() -eq 10 -and $session.Build.GetRerollCost() -eq 10) '结算重抽每次只扣 10G，并与旧手牌重抽费用独立'
        Assert-True ($after.rewardChoices.Count -eq 3 -and @($after.rewardChoices | Sort-Object -Unique).Count -eq 3 -and
            @($session.Build.RewardChoices | Where-Object type -eq 'Princess').Count -eq 0 -and
            @($after.rewardChoices | Where-Object { $oldChoices -notcontains $_ }).Count -gt 0) '刷新必须提供三张去重非公主候选，并至少替换一张'
        Assert-True (($after.hand -join ',') -eq ($before.hand -join ',') -and
            ($after.drawPile -join ',') -eq ($before.drawPile -join ',') -and
            ($after.discardPile -join ',') -eq ($before.discardPile -join ',') -and
            $after.waveIndex -eq $before.waveIndex -and $after.rerollCount -eq $before.rerollCount -and
            $after.totalGoldEarned -eq $before.totalGoldEarned) '刷新只能改候选、当前金币与随机状态'
        Assert-True (($restored.Build.RewardChoices.id -join ',') -eq ($after.rewardChoices -join ',') -and
            $restored.Build.Gold -eq $session.Build.Gold -and $restored.Build.CaptureRunSnapshot().rngState -eq $after.rngState) '同种子快照恢复后重抽必须完全复现'
    }
    $offered = @($session.Build.RewardChoices.id)
    $handCount = $session.Build.Hand.Count
    $discardCount = $session.Build.DiscardPileCount
    Assert-True ($session.ChooseReward(1) -eq 'Ok' -and $session.Build.Hand.Count -eq $handCount + 1 -and
        $session.Build.Hand[$handCount].id -eq $offered[1] -and $session.Build.DiscardPileCount -eq $discardCount + 2 -and
        $session.RerollRewards() -eq 'WrongPhase') '刷新后仍应只让选中的一张入手，其他两张入弃牌堆'

    $before.gold = 9
    $poor = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
    Assert-True ($poor.RestoreFromSnapshot($before, $stage) -eq 'Ok') '低金币候选快照无法恢复'
    Assert-True ($poor.RerollRewards() -eq 'NotEnoughGold' -and $poor.Build.Gold -eq 9 -and
        ($poor.Build.RewardChoices.id -join ',') -eq ($before.rewardChoices -join ',') -and
        $poor.Build.CaptureRunSnapshot().rngSteps -eq $before.rngSteps) '金币不足不得扣款、洗牌或更改随机状态'
}

Invoke-Scenario '奖励卡池不足替换时拒绝重抽且不收费' {
    foreach ($count in 1..3) {
        $stage = New-Stage -Gold 40
        $choices = @($stage.FindCard('guard'), $stage.FindCard('tower'), $stage.FindCard('banner'))
        $princess = $stage.FindCard('princess')
        $stage.pool.Clear()
        $stage.pool.Add($princess)
        foreach ($card in $choices[0..($count - 1)]) { $stage.pool.Add($card) }
        $stage.startingHand = 5
        $stage.deck.Clear()
        foreach ($i in 1..12) { $stage.deck.Add('guard') }
        $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
        $enemies.Add((New-Enemy -Id 'red' -Name '游魂' -Health 4 -Damage 1))
        $session = [Ninequeen.Battle.BattleSession]::new($stage, $enemies)
        Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok' -and
            $session.Play('guard', (& $p 1 0)) -eq 'Ok' -and $session.Build.StartWave()) '小卡池场景无法开战'
        $session.TickUntilWaveEnd()
        $before = $session.Build.CaptureRunSnapshot()
        Assert-True ($before.rewardChoices.Count -eq $count -and $session.RerollRewards() -eq 'DeckEmpty' -and
            $session.Build.Gold -eq $before.gold -and $session.Build.Phase -eq 'Reward' -and
            ($session.Build.RewardChoices.id -join ',') -eq ($before.rewardChoices -join ',') -and
            $session.Build.CaptureRunSnapshot().rngSteps -eq $before.rngSteps) '没有可替换的候选时，原有选择与金币必须保留'
    }
}

Invoke-Scenario '烧钱引擎：维持费、法术、全支出奉纳与年度存档结算' {
    Write-Host ('  ' + [Ninequeen.Tools.NinequeenGreedEconomyChecks]::Run())
}

Invoke-Scenario '贪婪战斗：金棒、买命符、金钟、金身与全场掉金护栏' {
    $count = [Ninequeen.Tools.NinequeenGreedCombatChecks]::Run()
    Assert-True ($count -ge 50) '贪婪机制的独立断言数量不足'
    Write-Host "  $count combat assertions passed"
    Write-Host ('  499敌连爆: {0} B / {1:F2} ms; 标记与击杀双爆: {2} B / {3:F2} ms' -f
        [Ninequeen.Tools.NinequeenGreedCombatChecks]::DenseChainAllocatedBytes,
        [Ninequeen.Tools.NinequeenGreedCombatChecks]::DenseChainMilliseconds,
        [Ninequeen.Tools.NinequeenGreedCombatChecks]::DenseDualExplosionAllocatedBytes,
        [Ninequeen.Tools.NinequeenGreedCombatChecks]::DenseDualExplosionMilliseconds)
}

Invoke-Scenario '防御塔：全图即时支援、后排优先、多箭分摊与稳定0B路径' {
    $count = [Ninequeen.Tools.NinequeenTowerChecks]::Run($stage2Content.Cards['wraith_beacon'])
    Assert-True ($count -ge 30) '防御塔专项断言数量不足'
    Write-Host "  $count tower assertions passed"
    Write-Host ('  500敌三塔: 单步 {0} B；连续300步 {1} B / {2:F2} ms' -f
        [Ninequeen.Tools.NinequeenTowerChecks]::SingleStepAllocatedBytes,
        [Ninequeen.Tools.NinequeenTowerChecks]::SustainedAllocatedBytes,
        [Ninequeen.Tools.NinequeenTowerChecks]::SustainedMilliseconds)
    Write-Host ('  24塔×4落点×500密集敌: {0}伤害事件 / {1} B / {2:F2} ms' -f
        [Ninequeen.Tools.NinequeenTowerChecks]::PeakDamageEvents,
        [Ninequeen.Tools.NinequeenTowerChecks]::PeakAllocatedBytes,
        [Ninequeen.Tools.NinequeenTowerChecks]::PeakMilliseconds)
}

Invoke-Scenario '高塔规则：临时牌、铭刻、图书馆、知识之墙与存档防重入' {
    $count = [Ninequeen.Tools.NinequeenTowerFactionRulesChecks]::Run()
    Write-Host "  $count tower faction rules assertions passed"
}

Invoke-Scenario '高塔战斗：铭刻连发、弹射穿透、护盾与无视护甲雷塔' {
    $count = [Ninequeen.Tools.NinequeenTowerFactionCombatChecks]::Run()
    Write-Host "  $count tower faction combat assertions passed"
    Write-Host ('  高塔混合500v500: {0} B / 300帧 {1:F2} ms / 铭刻{2}发' -f
        [Ninequeen.Tools.NinequeenTowerFactionCombatChecks]::AllocatedBytes,
        [Ninequeen.Tools.NinequeenTowerFactionCombatChecks]::SimulatedMilliseconds,
        [Ninequeen.Tools.NinequeenTowerFactionCombatChecks]::SpellEventsMeasured)
}

Invoke-Scenario '高塔九张常驻与五种临时牌生产配置完整' {
    $cards = $stage2Content.Cards
    $baseline = @(@('tower_princess',115,12),@('mithril_golem',30,4),@('tower_archmage',14,5),
        @('djinn_attendant',18,4),@('titan_thunder_tower',40,24),@('arcane_library',70,0),@('knowledge_wall',70,0))
    foreach($row in $baseline){Assert-True ($cards[$row[0]].health -eq $row[1] -and $cards[$row[0]].damage -eq $row[2]) "高塔基准错误 $($row[0])"}
    $profile = $stage2Content.Factions.factions | Where-Object id -eq 'tower'
    Assert-True ($profile.pool.Count -eq 9 -and @($profile.pool | Where-Object {$cards[$_].isTemporarySpell}).Count -eq 0 -and
        @($profile.startingDeck | Where-Object {$cards[$_].isTemporarySpell}).Count -eq 0) '临时法术不得进入常规卡池或初始牌库'
    $principal = $cards['tower_princess']; $titan = $cards['titan_thunder_tower']
    Assert-True (($principal.generatedSpellsByLevel -join ',') -eq '1,2,3' -and
        ($principal.bounceTargetsByLevel -join ',') -eq '1,2,3' -and $principal.temporarySpellPool.Length -eq 5 -and
        $principal.allowPrincessStacking -and $principal.inscriptionInterval -eq 0.25) '公主等级产牌/弹射/铭刻间隔配置错误'
    Assert-True (($titan.damageByLevel -join ',') -eq '24,32,42' -and ($titan.intervalByLevel -join ',') -eq '2.8,2.5,2.2' -and
        $titan.towerTargetPriority -eq 'HighestMaxHealthFocus' -and $titan.ignoresArmor) '泰坦雷塔必须最大HP优先、同最大HP集火残血且忽略护甲'
    Assert-True ($cards['mithril_golem'].armor -eq 1 -and $cards['mithril_golem'].startingShieldBase -eq 6 -and $cards['mithril_golem'].startingShieldPerSpell -eq 2 -and
        $cards['mithril_golem'].startingShieldCap -eq 24 -and [Math]::Abs($cards['tower_archmage'].damageFractionPerSpell - 0.05) -lt 0.00001) '魔像护盾或法师施法成长配置错误'
    Assert-True (($cards['arcane_library'].libraryRollsByLevel -join ',') -eq '1,2,3' -and $cards['arcane_library'].effectChance -eq 0.5 -and
        $cards['holy_prayer'].effect -eq 'holy_prayer' -and $cards['arcane_deconstruct'].effect -eq 'arcane_deconstruct' -and
        !$cards.Contains('chain_lightning') -and $cards['temp_chain_lightning'].isTemporarySpell) '高塔常驻法术替换或五张临时池配置缺失'
    foreach($id in $principal.temporarySpellPool){Assert-True ($cards[$id].isTemporarySpell -and $cards[$id].type -eq 'Tome' -and $cards[$id].faction -eq 'tower') "临时法术配置错误 $id"}

    # Production configuration and a real JSON round-trip must retain ordered
    # inscriptions, tome-enchantment stacks and both independent checkpoints.
    $stage = New-NinequeenStage $stage2Content $stage2Content.Prologue.stages[0]
    $stage.faction = 'tower'; $stage.pool.Clear(); $stage.deck.Clear(); $stage.startingHand = $profile.startingHand
    foreach($id in $profile.pool){$stage.pool.Add($cards[$id])}
    foreach($id in $profile.startingDeck){$stage.deck.Add($id)}
    $session = [Ninequeen.Battle.BattleSession]::new($stage,$stage2Content.Enemies)
    $heroPos = [Ninequeen.Battle.GridPos]::new(2,2)
    Assert-True ($session.Play('tower_princess',$heroPos) -eq 'Ok' -and
        $session.Play('knowledge_wall',[Ninequeen.Battle.GridPos]::new(1,2)) -eq 'Ok' -and
        $session.Play('arcane_library',[Ninequeen.Battle.GridPos]::new(3,2)) -eq 'Ok' -and
        $session.Play('djinn_attendant',[Ninequeen.Battle.GridPos]::new(2,3)) -eq 'Ok') '生产高塔存档夹具布防失败'
    $temporaryIndex = 0
    while(!$session.Build.Hand[$temporaryIndex].isTemporarySpell){$temporaryIndex++}
    Assert-True ($session.PlayHand($temporaryIndex,$heroPos) -eq 'Ok' -and
        $session.PlayTome('holy_prayer',$heroPos) -eq 'Ok') '生产临时法术或祈祷未能铭刻/复制'
    $saved = $session.Build.CaptureRunSnapshot()
    $jsonObject = $saved | ConvertTo-Json -Depth 40 | ConvertFrom-Json
    $roundTrip = ConvertTo-NinequeenRecord $jsonObject ([Ninequeen.Battle.RunSnapshot])
    $restored = [Ninequeen.Battle.BattleSession]::new($stage,$stage2Content.Enemies)
    Assert-True ($restored.RestoreFromSnapshot($roundTrip,$stage) -eq 'Ok' -and
        $restored.Build.TotalSpellsCast -eq 2 -and $restored.Build.TemporarySpellsGeneratedThisYear -eq 1 -and
        @($restored.Build.Hand | Where-Object isTemporarySpell).Count -eq 0 -and
        ($restored.Build.Grid.At($heroPos).inscribedSpells -join ',') -eq ($session.Build.Grid.At($heroPos).inscribedSpells -join ',') -and
        $restored.Build.Grid.At($heroPos).enchantStacks['holy_prayer'] -eq 1 -and
        ($restored.Build.Grid.At([Ninequeen.Battle.GridPos]::new(2,3)).inscribedSpells -join ',') -eq
            ($session.Build.Grid.At([Ninequeen.Battle.GridPos]::new(2,3)).inscribedSpells -join ',') -and
        [Math]::Abs($restored.Build.Grid.At([Ninequeen.Battle.GridPos]::new(2,3)).permanentAttackSpeed-0.15) -lt 0.00001 -and
        $restored.Build.Grid.At([Ninequeen.Battle.GridPos]::new(2,3)).enchantStacks['holy_prayer'] -eq 1) 'JSON读档必须保留公主/灯神铭刻与祈祷且不能重复应用或产牌'
    $session.ForceStart(); $restored.ForceStart()
    Assert-True ($session.InCombat -and $restored.InCombat -and
        $session.Build.TotalLibraryProcs -eq $restored.Build.TotalLibraryProcs -and
        $session.Build.TotalSpellsCast -eq $restored.Build.TotalSpellsCast -and
        $session.Build.CaptureRunSnapshot().rngState -eq $restored.Build.CaptureRunSnapshot().rngState -and
        ($session.Build.Grid.At($heroPos).inscribedSpells -join ',') -eq ($restored.Build.Grid.At($heroPos).inscribedSpells -join ',')) 'JSON恢复后开战前图书馆应严格复现一次结算'
}

Invoke-Scenario '生产贪婪九卡基准与六年增压配置完整' {
    $cards = $stage2Content.Cards
    $expected = @(@('greed_princess',135,16),@('gold_club_oni',28,5),@('curse_gold_miko',16,4),
        @('alms_shikigami',14,3),@('daikokuten_bell',40,8),@('golden_offering_box',70,0),@('golden_shrine',70,0))
    foreach ($row in $expected) {
        Assert-True ($cards[$row[0]].health -eq $row[1] -and $cards[$row[0]].damage -eq $row[2]) "基准数值不符 $($row[0])"
    }
    Assert-True (@($cards.Values | Where-Object faction -eq 'greed').Count -eq 9 -and
        $cards['pawn'].type -eq 'Tome' -and $cards['gold_splash'].cost -eq 15) '贪婪应精确九牌'
    Assert-True ($stage2Content.Factions.economy.annualGoldIncome -eq 10 -and
        $stage2Content.Battlefield.battleGoldCap -eq 40) '年度收入与单场经济护栏缺失'
    Assert-True (($cards['golden_shrine'].offeringThresholds -join ',') -eq '40,35,30' -and
        ($cards['golden_offering_box'].upkeepCosts -join ',') -eq '10,15,22') '奉纳阈值与维持费应使用收紧后的三级配置'
    Assert-True ([Math]::Abs($stage2Content.Battlefield.goldenPrincessStatFraction - 0.6) -lt 0.00001) '金身继承比例应从配置读为60%'
    $bell = $cards['daikokuten_bell']
    Assert-True ($bell.stunDuration -eq 1.0 -and $bell.splash -eq 2.25 -and [Math]::Abs($bell.spentDamageFactor - 0.15) -lt 0.00001 -and
        ($bell.intervalByLevel -join ',') -eq '6,5,4' -and $bell.globalTargeting) '金钟仅缩短眩晕至1秒，范围与伤害公式、频率和全图索敌保持一致'
    $beacon = $cards['wraith_beacon']
    Assert-True ($beacon.towerTargetPriority -eq 'Backline' -and
        ($beacon.towerProjectilesByLevel -join ',') -eq '2,3,4' -and $beacon.towerSplitDamage -and
        $beacon.damage -eq 16 -and $beacon.extraDamagePerUpgrade -eq 3 -and
        [Math]::Abs($beacon.interval - 1.45) -lt 0.00001 -and [Math]::Abs($beacon.splash - 0.88) -lt 0.00001) '灯塔应优先后排、每级2/3/4落点分摊原16/19/22直接伤害，间隔与溅射保持原配置'
    foreach ($s in $stage2Content.Prologue.stages) {
        Assert-True ($s.startGold -eq 20 -and $s.waves.Count -eq 6 -and @($s.waves | Where-Object clearGold -ne 0).Count -eq 0) '每关应为20G起始、6年、年度回复不与旧通关奖励重复'
    }
    $firstCounts = @($stage2Content.Prologue.stages | ForEach-Object {($_.waves[0].roster | Measure-Object count -Sum).Sum})
    Assert-True (($firstCounts -join ',') -eq '30,36,44') '20名初始军阵的首年密度应为1.5/1.8/2.2倍'
    $elite = $stage2Content.Enemies | Where-Object id -eq 'giant_elite'
    Assert-True ($elite.health -eq 145 -and $elite.damage -eq 16 -and $elite.cleaveMaxTargets -eq 4 -and
        [Math]::Abs($elite.cleaveRadius - 1.35) -lt 0.00001 -and $elite.cleaveDamageMultiplier -eq 0.75) '巨型精英应回调至145HP，攻击与范围顺劈保持不变'
    $heavy = $stage2Content.Enemies | Where-Object id -eq 'colossus'
    $archer = $stage2Content.Enemies | Where-Object id -eq 'deadeye'
    Assert-True ($heavy.health -eq 36 -and $heavy.damage -eq 5 -and $heavy.armor -eq 1 -and
        $archer.health -eq 14 -and $archer.damage -eq 4 -and [Math]::Abs($archer.range - 3.6) -lt 0.00001 -and
        [Math]::Abs($archer.interval - 1.1) -lt 0.00001) '1-2应为36HP/5攻/护甲1重甲与14HP/4攻弓手，弓手射程和攻速保持不变'
}

Invoke-Scenario '贪婪公主副本三选一入手并叠牌升至三级，主公主保持唯一' {
    $stage = [Ninequeen.Battle.StageSpec]::new()
    $stage.id = 'greed-princess-stacking'; $stage.faction = 'greed'; $stage.startingHand = 6
    $stage.pool.Add($stage2Content.Cards['greed_princess'])
    $stage.pool.Add((New-Card -Id 'upgrade_guard' -Name '升级测试兵' -Type Troop -Health 100 -Damage 20 -Range 3))
    $stage.pool.Add((New-Card -Id 'upgrade_tower' -Name '升级测试塔' -Type Tower -Health 30 -Damage 20 -Range 16))
    $stage.cardCatalog.Add($stage2Content.Cards['gold_splash'])
    foreach ($i in 1..5) { $stage.deck.Add('upgrade_guard') }
    $stage.deck.Add('gold_splash')
    foreach ($i in 1..4) { $stage.waves.Add((New-Wave -Name "升级年$i" -Roster @{ dummy=1 } -SpawnInterval 0)) }
    $enemy = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    $enemy.Add((New-Enemy -Id 'dummy' -Name '测试靶' -Health 1 -Damage 0 -Speed 2))
    $session = [Ninequeen.Battle.BattleSession]::new($stage,$enemy)
    $pos = [Ninequeen.Battle.GridPos]::new(2,2)
    Assert-True ($session.Play('greed_princess',$pos) -eq 'Ok') '贪婪公主初次落盘失败'
    Assert-True ($session.PlayTome('gold_splash',$pos) -eq 'Ok') '永久强化公主失败'
    foreach ($i in 1..3) { Assert-True ($session.Play('upgrade_guard',[Ninequeen.Battle.GridPos]::new(2,1)) -eq 'Ok') '前排布防失败' }
    foreach ($level in 2..3) {
        $session.TickUntilWaveEnd()
        Assert-True ($session.Build.Phase -eq 'Reward') '升级奖励未出现'
        $saved = $session.Build.CaptureRunSnapshot()
        $reloaded = [Ninequeen.Battle.BattleSession]::new($stage,$enemy)
        Assert-True ($reloaded.RestoreFromSnapshot($saved,$stage) -eq 'Ok' -and
            ($reloaded.Build.RewardChoices.id -join ',') -eq ($session.Build.RewardChoices.id -join ',')) '带公主升级候选的存档必须可还原'
        $choice = -1
        for ($i=0;$i -lt $session.Build.RewardChoices.Count;$i++) {
            if($session.Build.RewardChoices[$i].id -eq 'greed_princess') {$choice=$i}
        }
        $deckBefore = $session.Build.DeckCount
        Assert-True ($choice -ge 0 -and $session.ChooseReward($choice) -eq 'Ok') '主公主未满级时应能选到升级副本'
        Assert-True ($session.Build.DeckCount -eq $deckBefore + 3) '公主升级副本和另外两张弃牌都应计入牌库'
        $copySnapshot = $session.Build.CaptureRunSnapshot()
        $copyRestored = [Ninequeen.Battle.BattleSession]::new($stage,$enemy)
        Assert-True ($copyRestored.RestoreFromSnapshot($copySnapshot,$stage) -eq 'Ok' -and
            $copyRestored.Build.DeckCount -eq $session.Build.DeckCount -and
            @($copyRestored.Build.Hand | Where-Object id -eq 'greed_princess').Count -eq 1) '手牌升级副本必须完整进入存档'
        $before=$session.Build.Hand.Count
        Assert-True ($session.Play('greed_princess',[Ninequeen.Battle.GridPos]::new(1,1)) -eq 'InvalidTarget' -and
            $session.Build.Hand.Count -eq $before) '副本不能生成第二个主公主'
        $discardBefore = $session.Build.DiscardPileCount
        Assert-True ($session.Play('greed_princess',$pos) -eq 'Ok' -and $session.Build.Grid.At($pos).level -eq $level -and
            $session.Build.Hand.Count -eq $before-1 -and $session.InCombat) '选中副本必须正常叠牌升级并参与两牌开战'
        Assert-True ($session.Build.DiscardPileCount -eq $discardBefore + 1) '用于升级的公主副本应按普通叠牌规则进入弃牌堆'
        Assert-True (@($session.Combat.Units | Where-Object IsPrincess).Count -eq 1) '战场主公主数量必须为1'
        Assert-True ($session.Build.PrincessMaxHealth -ge 175 -and $session.Combat.Princess.MaxHp -ge 175) '叠牌不能丢失永久血量成长'
    }
    $session.TickUntilWaveEnd()
    Assert-True (@($session.Build.RewardChoices | Where-Object id -eq 'greed_princess').Count -eq 0) '满级后不再发无效升级副本'
}

Invoke-Scenario '同卡叠牌升级：消耗一张副本，提升炮塔和建筑光环' {
    $stage = New-Stage
    $stage.FindCard('tower').extraDamagePerUpgrade = 4
    $stage.FindCard('banner').effectFractionPerUpgrade = 1
    $stage.deck.Add('banner')
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    $tower = & $p 0 0
    $banner = & $p 2 0
    foreach ($entry in @(@('princess', (& $p 1 1)), @('guard', (& $p 1 0)), @('tower', $tower), @('banner', $banner))) {
        Assert-True ($session.Play($entry[0], $entry[1]) -eq 'Ok') '初始布防失败'
    }
    $beforeCount = $session.Build.Hand.Count
    $beforeGold = $session.Build.Gold
    $beforeUnits = $session.Build.Units.Count
    foreach ($entry in @(@('tower', $tower), @('banner', $banner))) {
        $index = $session.Build.Hand.Count - 1
        while ($index -ge 0 -and $session.Build.Hand[$index].id -ne $entry[0]) { $index-- }
        $remaining = @(
            for ($i = 0; $i -lt $session.Build.Hand.Count; $i++) {
                if ($i -ne $index) { $session.Build.Hand[$i].id }
            }
        ) -join ','
        Assert-True ($session.PlayHand($index, $entry[1]) -eq 'Ok') '同卡叠放失败'
        Assert-True (($session.Build.Hand.id -join ',') -eq $remaining) '必须消耗所选手牌，保留其他卡的顺序'
        Assert-True ($session.Build.Grid.At($entry[1]).level -eq 2) '叠牌后应提升一级'
    }
    Assert-True ($session.Build.Hand.Count -eq $beforeCount - 2 -and $session.Build.Gold -eq $beforeGold -and $session.Build.Units.Count -eq $beforeUnits) '每次升级只消耗一张手牌'
    $board = [Ninequeen.Battle.BattleCompiler]::FromBoard($session.Build.Grid, $stage, $session.Config)
    $compiledTower = $board.Towers[0]
    $compiledGuard = $board.Units | Where-Object CardId -eq 'guard' | Select-Object -First 1
    Assert-True ($compiledTower.Damage -eq 12 -and $compiledGuard.Damage -eq 16) '2D 编译器未使用升级后的炮塔和建筑光环'
}

Invoke-Scenario '幽魂弩手每次叠牌增加一队基础编制，从 5 人增至 15 人' {
    $stage = New-Stage
    $stage.pool.Add($stage2Content.Cards['ghost_crossbow'])
    $stage.deck.Clear()
    foreach ($id in 'ghost_crossbow', 'ghost_crossbow', 'ghost_crossbow', 'tower', 'banner') { $stage.deck.Add($id) }
    $stage.startingHand = $stage.deck.Count
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    $target = & $p 1 0
    Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok') '公主布防失败'
    foreach ($expectedCount in 5, 10, 15) {
        Assert-True ($session.Play('ghost_crossbow', $target) -eq 'Ok' -and
            $session.Build.ActualUnitCount($target) -eq $expectedCount) "幽魂弩手编制应为 $expectedCount"
    }
    $onField = @($session.Combat.Units | Where-Object CardId -eq 'ghost_crossbow')
    Assert-True ($onField.Count -eq 15 -and $session.Combat.ArmyStrength.FriendlyReserveUnits -eq 0) '20 人以内应全部首发'
}

Invoke-Scenario '部队叠牌扩编进入后备梯队，手牌剩 2 张自动开战' {
    $stage = New-Stage
    $stage.deck.Clear()
    foreach ($id in 'guard', 'guard', 'tower', 'banner') { $stage.deck.Add($id) }
    $stage.startingHand = 5
    $guardCard = $stage.FindCard('guard')
    $guardCard.baseUnitCount = 20
    $guardCard.extraHealthPerUpgrade = 8
    $guardCard.extraDamagePerUpgrade = 2
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    $target = & $p 1 0
    Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok' -and $session.Play('guard', $target) -eq 'Ok') '初始布防失败'
    Assert-True ($session.Build.Hand.Count -eq 3 -and !$session.InCombat) '叠牌前应留在布防阶段'
    Assert-True ($session.Play('guard', $target) -eq 'Ok' -and $session.InCombat -and $session.Build.Hand.Count -eq 2) '叠牌应触发自动开战'
    Assert-True ($session.Build.ActualUnitCount($target) -eq 40 -and $session.Combat.Reserves[0].Remaining -eq 20) '超出首发人数的增员应进入同阵后备'
    $onField = @($session.Combat.Units | Where-Object CardId -eq 'guard')
    Assert-True ($onField.Count -eq 20 -and $onField[0].MaxHp -eq 58 -and $onField[0].Damage -eq 8) '首发人数与升级属性错误'
    Assert-True ($session.Combat.ArmyStrength.FriendlyReserveHp -eq 1160) '后备应同步继承升级后的属性'
}

Invoke-Scenario '不同卡与满级同卡拒绝覆盖，并保留手牌和附魔' {
    $stage = New-Stage
    $stage.FindCard('guard').maxLevel = 2
    $otherTroop = New-Card -Id 'other_guard' -Name '另一种守卫' -Type Troop -Health 50
    $stage.pool.Add($otherTroop)
    $stage.deck.Add($otherTroop.id)
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    $target = & $p 1 0
    $null = $session.Play('princess', (& $p 1 1))
    Assert-True ($session.Play('guard', $target) -eq 'Ok' -and $session.Play('test_damage_enchant', $target) -eq 'Ok') '附魔部队布防失败'
    $before = $session.Build.Hand.Count
    Assert-True ($session.Play($otherTroop.id, $target) -eq 'InvalidTarget' -and $session.Play('tower', $target) -eq 'InvalidTarget') '不同 CardId 不得覆盖'
    Assert-True ($session.Build.Hand.Count -eq $before -and $session.Build.Grid.At($target).level -eq 1) '无效覆盖不能消耗手牌或改变等级'
    Assert-True ($session.Play('guard', $target) -eq 'Ok' -and $session.Play('guard', $target) -eq 'InvalidTarget') '满级同卡不得再次消耗'
    $cell = $session.Build.Grid.At($target)
    Assert-True ($session.Build.Hand.Count -eq $before - 1 -and $cell.Card.id -eq 'guard' -and $cell.level -eq 2 -and $cell.enchantStacks['test_damage_enchant'] -eq 1) '叠牌应保留原卡与附魔'
}

Invoke-Scenario '护甲、破甲、连锁和扁平击杀爆炸精确结算' {
    $battle = [Ninequeen.Battle.Battle2D]::new($null)
    $caster = $battle.AddPrincess(2, 100)
    $caster.Damage = 8; $caster.ArmorPierce = 2
    $caster.ChainTargets = 1; $caster.ChainDamage = 5; $caster.ChainRadius = 2
    $caster.ExplosionDamage = 4; $caster.ExplosionRadiusX = 0.9; $caster.ExplosionRadiusY = 0.5
    $primary = $battle.AddUnit((New-Unit2D 'armored' 'Enemy' 3.0 0.0 6 1 1.0 1.0 0.0))
    $primary.DamageReduction = 4
    $exploded = $battle.AddUnit((New-Unit2D 'near' 'Enemy' 3.4 0.2 4 1 1.0 1.0 0.0))
    $chained = $battle.AddUnit((New-Unit2D 'chain' 'Enemy' 3.4 1.1 10 1 1.0 1.0 0.0))
    $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds)
    Assert-True (!$primary.Alive -and !$exploded.Alive -and $chained.Hp -eq 5) '6 伤破甲击杀后，只应在椭圆内爆炸并对外侧连锁'
    Assert-True ($battle.EnemyDeaths -eq 2 -and @($battle.Events | Where-Object Kind -eq 'EntityKilled').Count -eq 2) '击杀或爆炸链重复记账'
}

Invoke-Scenario '己方短射程部队主动接近长射程敌人并反击' {
    $battle = [Ninequeen.Battle.Battle2D]::new($null)
    $null = $battle.AddPrincess(2, 100)
    $guard = $battle.AddUnit((New-Unit2D 'guard' 'Player' 5.0 0.0 60 5 0.9 0.9 1.5))
    $marksman = $battle.AddUnit((New-Unit2D 'marksman' 'Enemy' 7.9 0.0 50 4 3.0 1.2 0.0))
    $marksman.IsRanged = $true
    $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds)
    Assert-True ($guard.X -gt 5 -and $guard.Hp -lt 60) '即使敌人已开火，短射程部队仍应自主接近'
    for ($i = 0; $i -lt 60; $i++) { $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds) }
    Assert-True ($guard.X -gt 5 -and $marksman.Hp -lt 50) '应允许士兵走到能还手的位置'
}

Invoke-Scenario '500 vs 500 同屏 30Hz 双跑逐帧一致' {
    $count = 500
    $run = [Ninequeen.Tools.NinequeenScaleBenchmark]::Run($count)
    $budget = 1000.0 / 30.0
    Assert-True ($run.PeakSoldiers -eq 2 * $count) '双方士兵必须全部真实入场'
    Assert-True ($run.P99Milliseconds -lt $budget) ('P99 超过 30Hz 帧预算，实测 {0:F2} ms' -f $run.P99Milliseconds)
    Write-Host ('  {0} vs {0} | {1} 帧 | 平均 {2:F2} ms | P95 {3:F2} ms | P99 {4:F2} ms | 最慢 {5:F2} ms | 分配 {6:N0} B | Gen0 {7} | 阵亡 {8}/{9}' -f $count, $run.Ticks,
        $run.MeanMilliseconds, $run.P95Milliseconds, $run.P99Milliseconds, $run.MaxMilliseconds,
        $run.BytesAllocated, $run.Gen0Collections, $run.FriendlyDeaths, $run.EnemyDeaths)
}

Invoke-Scenario '冒险18年：独立配置、三阵营与逐年精确混编加载' {
    $script:adventureStages = @('void','greed','tower' | ForEach-Object { New-NinequeenAdventureStage $stage2Content $_ 20261130 })
    $expected = @(
        @{soul=10}, @{soul=12;spear=2}, @{soul=14;spear=4}, @{soul=12;spear=6;deadeye=4},
        @{soul=12;spear=6;deadeye=8}, @{colossus=8;soul=10;deadeye=12},
        @{swarm_raider=14;colossus=8;deadeye=12}, @{swarm_raider=16;colossus=10;deadeye=12},
        @{swarm_raider=21;colossus=8;deadeye=12;giant_elite=1}, @{swarm_raider=23;colossus=10;deadeye=12;giant_elite=1},
        @{swarm_raider=25;colossus=10;deadeye=14;giant_elite=1}, @{swarm_raider=26;colossus=12;deadeye=14;giant_elite=2},
        @{swarm_raider=28;colossus=14;deadeye=16;giant_elite=2}, @{swarm_raider=32;colossus=14;deadeye=18;giant_elite=2},
        @{swarm_raider=33;colossus=16;deadeye=20;giant_elite=3}, @{swarm_raider=37;colossus=16;deadeye=22;giant_elite=3},
        @{swarm_raider=41;colossus=18;deadeye=22;giant_elite=3}, @{swarm_raider=42;colossus=20;deadeye=26;giant_elite=4}
    )
    $expectedHealth = @(1,1,1,1,1,1.30,1.45,1.60,1.75,1.90,2.05,2.40,2.70,3.00,3.35,3.70,4.10,4.50)
    $expectedDamage = @(1,1,1,1,1,1.15,1.20,1.25,1.30,1.35,1.40,1.60,1.72,1.85,1.98,2.12,2.26,2.40)
    foreach($stage in $script:adventureStages){
        Assert-True ($stage.waves.Count -eq 18 -and $stage.startGold -eq 20 -and $stage.annualGoldIncome -eq 10 -and
            $stage.startingHand -eq 4 -and $stage.handKeepLimit -eq 2 -and $stage.initialSetup -ne $null -and $stage.pool.Count -eq 9) '冒险模式标准开局/经济配置不符'
        for($year=0;$year -lt 18;$year++){
            $wave=$stage.waves[$year];$entries=@($wave.roster)
            Assert-True ($entries.Count -eq $expected[$year].Count -and $wave.pulses.Length -eq 0 -and $wave.clearGold -eq 0 -and
                [Math]::Abs($wave.healthScale-$expectedHealth[$year]) -lt 0.00001 -and
                [Math]::Abs($wave.damageScale-$expectedDamage[$year]) -lt 0.00001) ('冒险年份混编或HP/ATK成长倍率不符 '+($year+1))
            foreach($entry in $entries){Assert-True ($expected[$year].ContainsKey($entry.id) -and $expected[$year][$entry.id] -eq $entry.count) ('冒险编制错误 '+($year+1)+'/'+$entry.id)}
        }
    }
    Assert-True ($stage2Content.Cards['princess'].health -eq 120 -and $stage2Content.Cards['princess'].damage -eq 14 -and
        ($stage2Content.Cards['princess'].healthByLevel -join ',') -eq '120,150,185' -and
        ($stage2Content.Cards['princess'].damageByLevel -join ',') -eq '14,18,22' -and
        ($stage2Content.Cards['princess'].princessSkillScaleByLevel -join ',') -eq '1,1.25,1.5') '虚无公主仅补齐指定升级档位，Lv1保持120/14'
}

Invoke-Scenario '冒险标准初盘与4牌自动开战；虚无公主三级、技能与满级奖励过滤' {
    $count=[Ninequeen.Tools.NinequeenAdventure18Checks]::Openings($script:adventureStages,$stage2Content.Enemies.ToArray())
    Write-Host "  $count adventure opening/tier assertions passed"
}

Invoke-Scenario '高塔重构规则：五法术、原子解构、灯神一跳复制与持久化' {
    $count=[Ninequeen.Tools.NinequeenTowerResonanceRulesChecks]::Run($script:adventureStages[2],$stage2Content.Enemies.ToArray())
    Write-Host "  $count resonance rules assertions passed"
}

Invoke-Scenario '高塔重构战斗：单跳闪电、营级吟唱、阵亡停止与密集0B' {
    $count=[Ninequeen.Tools.NinequeenTowerResonanceCombatChecks]::Run()
    Write-Host ('  {0} resonance combat assertions passed | {1} B | {2:F2} ms | {3} spells' -f $count,
        [Ninequeen.Tools.NinequeenTowerResonanceCombatChecks]::AllocatedBytes,
        [Ninequeen.Tools.NinequeenTowerResonanceCombatChecks]::SimulatedMilliseconds,
        [Ninequeen.Tools.NinequeenTowerResonanceCombatChecks]::MeasuredSpellCasts)
}

Invoke-Scenario '高塔Bot：灯神保留邻位、合法冗余解构且3临时均可铭刻' {
    $count=[Ninequeen.Tools.NinequeenTowerResonanceBotChecks]::Run($script:adventureStages[2],$stage2Content.Enemies.ToArray())
    Write-Host "  $count resonance bot assertions passed"
}

Invoke-Scenario '高塔解构延迟窗口JSON存档：恢复不产牌、不复播复制且可完成自动开战' {
    $stage=$script:adventureStages[2]
    Assert-True ($stage.deck.Contains('arcane_deconstruct') -and !$stage.deck.Contains('chain_lightning')) '锁定旧JSON应在工厂映射新常驻牌'
    $session=[Ninequeen.Battle.BattleSession]::new($stage,$stage2Content.Enemies)
    $saved=$session.Build.CaptureRunSnapshot()
    $saved.hand.Clear()
    foreach($id in @('arcane_deconstruct','holy_prayer','tower_princess')){$saved.hand.Add($id)}
    Assert-True ($session.RestoreFromSnapshot($saved,$stage) -eq 'Ok') '解构三张常驻夹具恢复失败'
    Assert-True ($session.PlayHand(0,[Ninequeen.Battle.GridPos]::new(2,1)) -eq 'Ok' -and !$session.InCombat -and
        $session.Build.NonTemporaryHandCount -eq 2 -and @($session.Build.Hand | Where-Object isTemporarySpell).Count -eq 3) '解构生成临时不得被2牌门槛当场销毁'
    $snapshot=$session.Build.CaptureRunSnapshot()
    $record=ConvertTo-NinequeenRecord ($snapshot | ConvertTo-Json -Depth 40 | ConvertFrom-Json) ([Ninequeen.Battle.RunSnapshot])
    $copy=[Ninequeen.Battle.BattleSession]::new($stage,$stage2Content.Enemies)
    Assert-True ($record.deconstructionAutoStartDeferred -and $copy.RestoreFromSnapshot($record,$stage) -eq 'Ok' -and
        $copy.Build.CaptureRunSnapshot().rngState -eq $snapshot.rngState -and
        $copy.Build.TotalTemporarySpellsGenerated -eq $snapshot.totalTemporarySpellsGenerated) 'JSON恢复不能丢延迟窗口或重复产临时法术'
    for($cast=0;$cast -lt 3;$cast++){
        $id=@($copy.Build.Hand | Where-Object isTemporarySpell)[0].id
        Assert-True ($copy.PlayTome($id,$copy.Build.Grid.PrincessPos) -eq 'Ok') '恢复后生成临时法术无法铭刻'
        Assert-True ($copy.InCombat -eq ($cast -eq 2)) '须第三张生成法术完成铭刻后才自动开战'
    }
    Assert-True ($copy.Build.TotalSpellsCast -eq 4 -and !$copy.Build.CaptureRunSnapshot().deconstructionAutoStartDeferred) '解构与三临时应仅计4次施法并清除延迟标记'
}

Invoke-Scenario '波次HP/ATK独立成长：默认兼容、脉冲、面板隔离与原取整规则' {
    $count=[Ninequeen.Tools.NinequeenAdventureGrowthChecks]::Run($script:adventureStages,$stage2Content.Enemies.ToArray())
    Write-Host "  $count independent wave-scaling assertions passed"
}

Invoke-Scenario '冒险跨18年JSON存档：Build/Reward/Expand/Defeat/Victory不重复开局或产牌' {
    . (Join-Path $PSScriptRoot 'Test-9queenAdventureSnapshots.ps1')
    $count=Invoke-NinequeenAdventureSnapshotChecks $stage2Content
    Write-Host "  $count adventure snapshot assertions passed (state-machine fixture, not gameplay wins)"
}

Invoke-Scenario '冒险Bot奖励评分：新兵/塔/引擎不受当前手牌与Reward阶段门槛误判' {
    $count=[Ninequeen.Tools.NinequeenAdventure18Checks]::RewardScoring($script:adventureStages[1],$stage2Content.Enemies.ToArray())
    Write-Host "  $count reward-scoring assertions passed; actual placement remains phase/hand guarded"
}

Invoke-Scenario '冒险末年性能：67铭刻/100兵/92混编，双跑一致、无超时与0B' {
    $count=[Ninequeen.Tools.NinequeenAdventure18Checks]::LatePerformance($script:adventureStages[2],$stage2Content.Enemies.ToArray())
    Write-Host ('  {0} assertions | {1} frames | {2} B | {3:F2} ms | {4} spell casts | peak {5} entities' -f $count,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LateFrames,[Ninequeen.Tools.NinequeenAdventure18Checks]::LateAllocatedBytes,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LateMilliseconds,[Ninequeen.Tools.NinequeenAdventure18Checks]::LateSpellCasts,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LatePeakEntities)
}

Invoke-Scenario '冒险末年多核齐射：公主+3灯神共268铭刻/100兵/92混编，0B' {
    $count=[Ninequeen.Tools.NinequeenAdventure18Checks]::MultiCorePerformance($script:adventureStages[2],$stage2Content.Enemies.ToArray())
    Write-Host ('  {0} assertions | {1} frames | {2} B | {3:F2} ms | {4} total casts (princess {5}, djinn {6}) | peak {7} entities' -f $count,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LateFrames,[Ninequeen.Tools.NinequeenAdventure18Checks]::LateAllocatedBytes,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LateMilliseconds,[Ninequeen.Tools.NinequeenAdventure18Checks]::LateSpellCasts,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LatePrincessCasts,[Ninequeen.Tools.NinequeenAdventure18Checks]::LateDjinnCasts,
        [Ninequeen.Tools.NinequeenAdventure18Checks]::LatePeakEntities)
}

if ($script:Failures -gt 0) {
    Write-Host "9queen core checks FAILED ($($script:Failures))" -ForegroundColor Red
    exit 1
}
Write-Host '9queen core checks passed.' -ForegroundColor Green
