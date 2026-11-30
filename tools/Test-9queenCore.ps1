#Requires -Version 7.0
# 9queen 战斗内核冒烟测试：不启动 Unity，直接编译 Source/Ninequeen 下的纯 C# 规则层。
$ErrorActionPreference = 'Stop'

$project = Split-Path -Parent $PSScriptRoot
$src = Join-Path $project 'Source/Ninequeen'
$sources = @(Get-ChildItem $src -Filter '*.cs' | ForEach-Object { $_.FullName })
Add-Type -Path ($sources + (Join-Path $PSScriptRoot 'NinequeenScaleBenchmark.cs'))

$script:Failures = 0

function Assert-True($Condition, $Message) {
    if (!$Condition) {
        $script:Failures++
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

    $heal = New-Card -Id 'tome_ember' -Name '余烬祷言' -Type Tome -Cost 0
    $heal.effect = 'heal'; $heal.effectPower = 30; $stage.pool.Add($heal)

    $fire = New-Card -Id 'tome_fire' -Name '冥火诏令' -Type Tome -Cost 0
    $fire.effect = 'wave_buff'; $fire.effectPower = 20; $fire.effectInterval = 3; $fire.effectCount = 3; $stage.pool.Add($fire)

    $recruit = New-Card -Id 'tome_recruit' -Name '紧急征召' -Type Tome -Cost 0
    $recruit.effect = 'recruit'; $recruit.effectPower = 2; $stage.pool.Add($recruit)

    $blood = New-Card -Id 'enchant_blood' -Name '染血地砖' -Type Enchantment -Cost 0
    $blood.effect = 'damage'; $blood.effectPower = 0.4; $stage.pool.Add($blood)

    $wall = New-Card -Id 'enchant_wall' -Name '坚壁符文' -Type Enchantment -Cost 0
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
                      'tome_ember', 'tome_fire', 'tome_recruit', 'enchant_blood', 'enchant_wall', 'spawner')) {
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
        if ($script:Failures -eq 0) { $script:Failures++ }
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

    $result = $sim.PlayTome('tome_ember')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "余烬祷言失败：$result"
    Assert-True ($sim.PrincessHealth -eq 80) "应回 30 血，实际 $($sim.PrincessHealth)"
    Assert-True ($sim.Hand.Count -eq ($before - 1)) '书牌没被消耗'

    $sim.Grid.At($sim.Grid.PrincessPos).Health = $sim.PrincessMaxHealth
    $result = $sim.PlayTome('tome_ember')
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
    $result = $sim.PlayTome('tome_ember')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::WrongPhase) "战斗中不该能打书，实际 $result"
}

Invoke-Scenario '冥火诏令：预置下一波，最多触发 3 次' {
    $sim = New-Sim -Stage (New-Stage) -EnemyHealth 200
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主就位失败'

    $result = $sim.PlayTome('tome_fire')
    Assert-True ($result -eq [Ninequeen.Battle.ActionResult]::Ok) "冥火诏令失败：$result"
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

Invoke-Scenario '2D：前排守线，X 已就位时近战继续沿 Y 接敌' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $battle.AddPrincess(2.0, 120)
    $guard = $battle.AddUnit((New-Unit2D 'guard' 'Player' 4.0 2.0 60 7 1.0 0.6 1.5))
    $enemy = $battle.AddUnit((New-Unit2D 'soul' 'Enemy' 10.0 -1.0 30 5 1.0 1.0 0.0))
    $dt = [Ninequeen.Battle.Battle2D]::TickSeconds

    for ($i = 0; $i -lt 90; $i++) { $battle.Step($dt) }
    Assert-True ([Math]::Abs($guard.X - $cfg.frontX) -lt 0.001) '驻守时前排应守在阵线'

    $enemy.X = $guard.X + 0.8
    $enemy.Y = $cfg.yMin
    $fixedX = $guard.X
    $initialGap = [Math]::Abs($guard.Y - $enemy.Y)
    $battle.Step($dt)
    Assert-True ([Math]::Abs($guard.X - $fixedX) -lt 0.001) 'X 已在射程内，调整 Y 时应保持站位'
    Assert-True ([Math]::Abs($guard.Y - $enemy.Y) -lt $initialGap) '停住 X 后仍应沿 Y 接敌'
    for ($i = 0; $i -lt 120 -and !$battle.IsOver; $i++) { $battle.Step($dt) }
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
        $stage.waves.Add((New-Wave -Name '压力波' -Roster @{ soul = $enemyCount } -SpawnInterval 0.3))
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

Invoke-Scenario '2D：塔打最左敌军、Y 轴钳制、同种子复现' {
    $cfg = [Ninequeen.Battle.Battlefield2DConfig]::new()
    $battle = [Ninequeen.Battle.Battle2D]::new($cfg)
    $null = $battle.AddPrincess(2.0, 200)

    $tower = New-Unit2D 'tower' 'Player' 1.0 0.0 100 10 8.0 1.0 0.0
    $tower.IsTower = $true
    $tower.EngageY = 2.5
    $null = $battle.AddUnit($tower)

    $far = New-Unit2D 'drone' 'Enemy' 9.0 0.0 200 5 1.0 1.0 0.0
    $near = New-Unit2D 'drone' 'Enemy' 6.0 0.0 200 5 1.0 1.0 0.0
    $null = $battle.AddUnit($far)
    $null = $battle.AddUnit($near)

    for ($i = 0; $i -lt 60; $i++) { $battle.Step(1.0 / 30.0) }
    Assert-True ($near.Hp -lt 200) '塔应该打最靠左的敌军'
    Assert-True ($far.Hp -eq 200) '塔不该先打后排'

    $out = New-Unit2D 'drone' 'Enemy' 10.0 -99.0 10 1 1.0 1.0 0.0
    $null = $battle.AddUnit($out)
    for ($i = 0; $i -lt 2; $i++) { $battle.Step(1.0 / 30.0) }
    Assert-True ($out.Y -ge $cfg.yMin) "Y 应被钳制在 $($cfg.yMin)，实际 $($out.Y)"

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
    foreach ($row in 0..4) {
        $expected = $cfg.yMax - $row * ($cfg.yMax - $cfg.yMin) / 4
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

Invoke-Scenario '27 张首发阵营牌均能读取配置' {
    $cards = @($stage2Content.Factions.cards)
    Assert-True ($cards.Count -eq 27) '首发卡牌总数应为 27'
    foreach ($faction in 'void', 'spell', 'greed') {
        $factionCards = @($cards | Where-Object faction -eq $faction)
        Assert-True ($factionCards.Count -eq 9 -and @($factionCards | Where-Object type -eq 'Princess').Count -eq 1) "阵营 $faction 的卡表不完整"
    }
}

Invoke-Scenario '军阵首发、后备属性、同屏护栏、阵亡补发和赶路加速' {
    $stage = New-Stage
    $guard = $stage.FindCard('guard')
    $guard.baseUnitCount = 7; $guard.initialDeployCount = 4
    $guard.formationShape = 'Phalanx'; $guard.unitSpacing = 0.27
    $grid = [Ninequeen.Battle.BattleGrid]::new()
    $null = $grid.Place((& $p 0 0), $stage.FindCard('princess'))
    $cell = $grid.Place((& $p 1 1), $guard)
    $null = $grid.Place((& $p 2 1), $stage.FindCard('banner'))
    $cell.AddEnchantment($stage.FindCard('enchant_wall'))
    $cell.AddEnchantment($stage.FindCard('enchant_wall'))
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
    Assert-True ([math]::Abs($arrived.X - $expectedX) -lt 0.001) '增援必须从左边界以配置倍率赶路'
    Assert-True ($battle.ArmyStrength.FriendlyActiveUnits -eq 5 -and $battle.ArmyStrength.FriendlyReserveUnits -eq 1) '补发后同屏或后备统计错误'

    $enemy = $battle.Units | Where-Object Side -eq 'Enemy' | Select-Object -First 1
    $enemy.X = $arrived.X + 2
    $baseX = $arrived.X
    $battle.Step($dt)
    Assert-True (!$arrived.IsApproaching -and [math]::Abs($arrived.X - $baseX - $cfg.troopSpeed * $dt) -lt 0.001) '进入警戒范围应立即恢复基础移速'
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

Invoke-Scenario '快照深拷贝军阵和附魔，节点缺卡仍可恢复并拒绝无效快照' {
    $stage = New-Stage
    $stage.FindCard('guard').baseUnitCount = 8
    $sim = New-Sim -Stage $stage
    $null = $sim.Place('princess', (& $p 1 1))
    $null = $sim.Place('guard', (& $p 0 0))
    $cell = $sim.Grid.At((& $p 0 0))
    $null = $sim.Place('enchant_blood', $cell.Pos)
    $cell.AddEnchantment($stage.FindCard('enchant_blood'))
    $cell.actualUnitCount += 3
    $cell.permanentAttack = 5
    $sim.NodeIndex = 4
    $rolled = $sim.RerollHand()
    Assert-True ($rolled -eq 'Ok') '测试节点未能重抽'
    $checkpoint = $sim.CaptureRunSnapshot()
    $saved = $checkpoint.cells | Where-Object cardId -eq 'guard'
    $cell.AddEnchantment($stage.FindCard('enchant_blood'))
    $cell.permanentAttack += 1
    Assert-True ($saved.enchantStacks['enchant_blood'] -eq 2 -and $saved.permanentAttack -eq 5) '快照字段与规则层共享了可变状态'

    $opts = [System.Text.Json.JsonSerializerOptions]::new()
    $opts.IncludeFields = $true
    $serialized = [System.Text.Json.JsonSerializer]::Serialize($checkpoint, [Ninequeen.Battle.RunSnapshot], $opts)
    $checkpoint = [System.Text.Json.JsonSerializer]::Deserialize($serialized, [Ninequeen.Battle.RunSnapshot], $opts)
    $next = [Ninequeen.Battle.StageSpec]::new()
    $next.id = 'next'
    $fresh = [Ninequeen.Battle.BattleSim]::new($next)
    Assert-True ($fresh.RestoreFromSnapshot($checkpoint, $next) -eq 'Ok') '恢复新节点时应能解析旧节点卡牌'
    $restored = $fresh.Grid.At($cell.Pos)
    Assert-True ($restored.actualUnitCount -eq 11 -and $restored.permanentAttack -eq 5 -and $restored.enchantStacks['enchant_blood'] -eq 2) '跨节点军阵或附魔没有完整恢复'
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
    Assert-True ($sim.Place('enchant_blood', $ward.Pos)) '附魔失败'
    Assert-True ($sim.PlayTome('void_banner', (& $p 1 1)) -eq 'Ok') '冥旗应打到指定棋盘格'
    foreach ($pos in $cross) {
        $buffed = $sim.Grid.At((& $p $pos[0] $pos[1]))
        Assert-True ($buffed.permanentAttack -eq 2 -and $buffed.permanentAttackFraction -gt 0.1) '十字目标永久增益缺失'
    }
    Assert-True ($sim.Grid.At((& $p 2 2)).permanentAttack -eq 0 -and $sim.TomesPlayed -eq 1) '斜角不应被加成'
    Assert-True ($sim.StartWave()) '没有进入结算测试'
    $sim.NotifyWaveClearedExternally()
    Assert-True ($ward.enchantStacks['enchant_blood'] -eq 2) '大书库应在相邻已附魔格复制一层'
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
    $greed.Card = $stage2Content.Cards['greed_princess']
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
    foreach ($id in 'tome_fire','guard','guard','guard') { $stage.deck.Add($id) }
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
    Assert-True ($session.PlayTome('tome_fire') -eq 'Ok' -and $session.Build.PendingWaveModifiers.Count -eq 1) '典籍预置失败'
    Assert-True ($session.Sell(0) -eq 'Ok' -and $session.InCombat -and $session.Build.Hand.Count -eq 2) '卖牌到两张应自动进入 2D'
    Assert-True ($session.Play('guard', (& $p 0 1)) -eq 'WrongPhase' -and $session.PlayTome('tome_fire') -eq 'WrongPhase') '战中不能出任何卡'
    Assert-True ($session.SetPrincessCommand('Retreat') -eq 'Ok') '后退指令未进入战斗'
    $combat = $session.Combat
    $session.Step()
    Assert-True ($combat.TickCount -eq 1) '编辑器固定步入口应推进一个 30Hz tick'
    $session.TickUntilWaveEnd()
    Assert-True (@($combat.Events | Where-Object Kind -eq 'WaveModifierTriggered').Count -gt 0) '典籍需进入真实 2D 时间轴'
    Assert-True ($combat.Princess.Facing -eq 1 -and $session.Build.ActiveWaveModifiers.Count -eq 0) '后撤朝右且典籍在结算后清空'
    Assert-True ($session.Build.WaveKills -eq $combat.EnemyDeaths) '会话对外的击杀数应与逐实体结算一致'
}


Invoke-Scenario '升级、亡者扩编、金库增收、经济编制和抵押进入同一账本' {
    $stage = New-Stage -Gold 100
    $ids = 'gold_mercenary', 'bone_camp', 'royal_treasury', 'gilded_beacon', 'asset_mortgage', 'overinvestment'
    foreach ($id in $ids) {
        $stage.pool.Add($stage2Content.Cards[$id])
        $stage.deck.Add($id)
    }
    $stage.deck.Add('gold_mercenary')
    $stage.deck.Add('royal_treasury')
    $stage.startingHand = $stage.deck.Count
    $sim = New-Sim -Stage $stage
    Assert-True ($sim.Place('princess', (& $p 1 1))) '公主放置失败'
    Assert-True ($sim.Place('gold_mercenary', (& $p 1 0))) '佣兵布防失败'
    Assert-True ($sim.Place('bone_camp', (& $p 0 0))) '兵营布防失败'
    Assert-True ($sim.Place('royal_treasury', (& $p 2 1))) '金库布防失败'
    Assert-True ($sim.Place('gilded_beacon', (& $p 2 0))) '镀金塔布防失败'
    $mercPos = & $p 1 0
    $treasuryPos = & $p 2 1
    $merc = $sim.Grid.At($mercPos)
    Assert-True ($merc.actualUnitCount -eq 5 -and $sim.ActualUnitCount($mercPos) -eq 10) '贪婪编制漏算持有金币'
    Assert-True ($sim.Place('gold_mercenary', $mercPos) -and $merc.actualUnitCount -eq 7 -and $merc.level -eq 2) '升级未扩编'
    Assert-True ($sim.Place('royal_treasury', $treasuryPos)) '金库升级失败'
    Assert-True ($sim.PlayTome('overinvestment', $mercPos) -eq 'Ok' -and $merc.permanentStatFraction -gt 0.2) '超额投资未永久加成'
    Assert-True ($sim.StartWave()) '未能进入永久效果结算'
    $sim.NotifyWaveClearedExternally()
    Assert-True ($merc.actualUnitCount -eq 9 -and $merc.permanentAttackSpeed -gt 0 -and $merc.permanentMoveSpeed -gt 0) '扩编与镀金应在波次结算时留存'
    Assert-True ($sim.Gold -eq 107 -and $sim.TotalGoldEarned -eq 25) '波次金币、升级金库和相邻增益账目不正确'
    Assert-True ($sim.PlayTome('asset_mortgage', $treasuryPos) -eq 'Ok' -and !$sim.Grid.At($treasuryPos).Occupied -and $sim.Gold -eq 131) '抵押应按实际地块等级套现'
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

Invoke-Scenario '部队叠牌扩编进入后备梯队，手牌剩 2 张自动开战' {
    $stage = New-Stage
    $stage.deck.Clear()
    foreach ($id in 'guard', 'guard', 'tower', 'banner') { $stage.deck.Add($id) }
    $stage.startingHand = 5
    $guardCard = $stage.FindCard('guard')
    $guardCard.baseUnitCount = 3
    $guardCard.initialDeployCount = 3
    $guardCard.extraUnitsPerUpgrade = 4
    $guardCard.extraHealthPerUpgrade = 8
    $guardCard.extraDamagePerUpgrade = 2
    $session = [Ninequeen.Battle.BattleSession]::new($stage, $null)
    $target = & $p 1 0
    Assert-True ($session.Play('princess', (& $p 1 1)) -eq 'Ok' -and $session.Play('guard', $target) -eq 'Ok') '初始布防失败'
    Assert-True ($session.Build.Hand.Count -eq 3 -and !$session.InCombat) '叠牌前应留在布防阶段'
    Assert-True ($session.Play('guard', $target) -eq 'Ok' -and $session.InCombat -and $session.Build.Hand.Count -eq 2) '叠牌应触发自动开战'
    Assert-True ($session.Build.ActualUnitCount($target) -eq 7 -and $session.Combat.Reserves[0].Remaining -eq 4) '超出首发人数的增员应进入同阵后备'
    $onField = @($session.Combat.Units | Where-Object CardId -eq 'guard')
    Assert-True ($onField.Count -eq 3 -and $onField[0].MaxHp -eq 58 -and $onField[0].Damage -eq 8) '首发人数与升级属性错误'
    Assert-True ($session.Combat.ArmyStrength.FriendlyReserveHp -eq 232) '后备应同步继承升级后的属性'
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
    Assert-True ($session.Play('guard', $target) -eq 'Ok' -and $session.Play('enchant_blood', $target) -eq 'Ok') '附魔部队布防失败'
    $before = $session.Build.Hand.Count
    Assert-True ($session.Play($otherTroop.id, $target) -eq 'InvalidTarget' -and $session.Play('tower', $target) -eq 'InvalidTarget') '不同 CardId 不得覆盖'
    Assert-True ($session.Build.Hand.Count -eq $before -and $session.Build.Grid.At($target).level -eq 1) '无效覆盖不能消耗手牌或改变等级'
    Assert-True ($session.Play('guard', $target) -eq 'Ok' -and $session.Play('guard', $target) -eq 'InvalidTarget') '满级同卡不得再次消耗'
    $cell = $session.Build.Grid.At($target)
    Assert-True ($session.Build.Hand.Count -eq $before - 1 -and $cell.Card.id -eq 'guard' -and $cell.level -eq 2 -and $cell.enchantStacks['enchant_blood'] -eq 1) '叠牌应保留原卡与附魔'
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

Invoke-Scenario '长射程敌人停步开火后，己方短射程可离阵反击' {
    $battle = [Ninequeen.Battle.Battle2D]::new($null)
    $null = $battle.AddPrincess(2, 100)
    $guard = $battle.AddUnit((New-Unit2D 'guard' 'Player' 5.0 0.0 60 5 0.9 0.9 1.5))
    $marksman = $battle.AddUnit((New-Unit2D 'marksman' 'Enemy' 7.9 0.0 50 4 3.0 1.2 0.0))
    $marksman.IsRanged = $true
    $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds)
    Assert-True ($guard.X -eq 5 -and $guard.Hp -lt 60) '开火前短射程应守线，之后触发反击'
    for ($i = 0; $i -lt 60; $i++) { $battle.Step([Ninequeen.Battle.Battle2D]::TickSeconds) }
    Assert-True ($guard.X -gt 5 -and $marksman.Hp -lt 50) '应允许士兵走到能还手的位置'
}

Invoke-Scenario '500 vs 500 和 1,000 vs 1,000 同屏 30Hz 双跑逐帧一致' {
    foreach ($count in 500, 1000) {
        $run = [Ninequeen.Tools.NinequeenScaleBenchmark]::Run($count)
        $budget = 1000.0 / 30.0
        Assert-True ($run.PeakSoldiers -eq 2 * $count) '双方士兵必须全部真实入场'
        Assert-True ($run.P99Milliseconds -lt $budget) ('P99 超过 30Hz 帧预算，实测 {0:F2} ms' -f $run.P99Milliseconds)
        Write-Host ('  {0} vs {0} | {1} 帧 | 平均 {2:F2} ms | P95 {3:F2} ms | P99 {4:F2} ms | 最慢 {5:F2} ms | 分配 {6:N0} B | Gen0 {7} | 阵亡 {8}/{9}' -f $count, $run.Ticks,
            $run.MeanMilliseconds, $run.P95Milliseconds, $run.P99Milliseconds, $run.MaxMilliseconds,
            $run.BytesAllocated, $run.Gen0Collections, $run.FriendlyDeaths, $run.EnemyDeaths)
    }
}

if ($script:Failures -gt 0) {
    Write-Host "9queen core checks FAILED ($($script:Failures))" -ForegroundColor Red
    exit 1
}
Write-Host '9queen core checks passed.' -ForegroundColor Green
