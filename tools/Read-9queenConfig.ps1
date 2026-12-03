#Requires -Version 7.0

function ConvertTo-NinequeenRecord($InputObject, [type]$RecordType) {
    $options = [System.Text.Json.JsonSerializerOptions]::new()
    $options.IncludeFields = $true
    $options.Converters.Add([System.Text.Json.Serialization.JsonStringEnumConverter]::new())
    $json = ConvertTo-Json -InputObject $InputObject -Depth 30 -Compress
    return [System.Text.Json.JsonSerializer]::Deserialize($json, $RecordType, $options)
}

function Import-NinequeenContent([string]$ProjectRoot) {
    $dir = Join-Path $ProjectRoot 'Assets/Resources/9queen'
    $prologue = Get-Content -LiteralPath (Join-Path $dir 'demo_prologue.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $factions = Get-Content -LiteralPath (Join-Path $dir 'factions.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $cards = [ordered]@{}
    foreach ($entry in @($factions.cards) + @($prologue.cards)) {
        if ($cards.Contains($entry.id)) { throw "重复的卡牌 id $($entry.id)" }
        $cards[$entry.id] = ConvertTo-NinequeenRecord $entry ([Ninequeen.Battle.CardSpec])
    }
    $enemies = [System.Collections.Generic.List[Ninequeen.Battle.EnemySpec]]::new()
    foreach ($entry in $prologue.enemies) {
        $enemies.Add((ConvertTo-NinequeenRecord $entry ([Ninequeen.Battle.EnemySpec])))
    }
    [pscustomobject]@{
        ProjectRoot = $ProjectRoot
        Cards = $cards; Enemies = $enemies; Factions = $factions; Prologue = $prologue
        Battlefield = ConvertTo-NinequeenRecord $factions.battlefield ([Ninequeen.Battle.Battlefield2DConfig])
    }
}

function New-NinequeenAdventureStage($Content, [string]$Faction, [uint32]$Seed = 20261130) {
    if (!$Content.PSObject.Properties['Adventure18Definition']) {
        $definitionPath = Join-Path $Content.ProjectRoot 'Assets/Resources/9queen/adventure_18y.json'
        $definition = ConvertTo-NinequeenRecord (Get-Content -LiteralPath $definitionPath -Raw -Encoding utf8 | ConvertFrom-Json) ([Ninequeen.Battle.Adventure18Config])
        $Content | Add-Member -MemberType NoteProperty -Name Adventure18Definition -Value $definition
    }
    $template = New-NinequeenStage $Content $Content.Prologue.stages[0]
    return [Ninequeen.Battle.Adventure18Factory]::CreateStage($Content.Adventure18Definition, $template, $Faction, $Seed)
}

function New-NinequeenStage($Content, $Definition) {
    $stage = [Ninequeen.Battle.StageSpec]::new()
    $stage.battlefield = $Content.Battlefield
    foreach ($setting in $Content.Factions.economy.PSObject.Properties) {
        $stage.($setting.Name) = $setting.Value
    }
    foreach ($name in 'id', 'title', 'brief', 'startGold', 'intro', 'outro', 'expandEvery', 'startingHand',
                      'drawPerWave', 'handKeepLimit', 'faction', 'bossId', 'seed') {
        if ($null -ne $Definition.$name) { $stage.$name = $Definition.$name }
    }
    foreach ($card in $Content.Cards.Values) { $stage.cardCatalog.Add($card) }
    foreach ($faction in $Content.Factions.factions) {
        $stage.factions.Add((ConvertTo-NinequeenRecord $faction ([Ninequeen.Battle.FactionConfig])))
    }
    foreach ($id in $Definition.pool) {
        if (!$Content.Cards.Contains($id)) { throw "关卡 $($stage.id) 引用了未知卡牌 $id" }
        $stage.pool.Add($Content.Cards[$id])
    }
    foreach ($id in $Definition.deck) {
        if (!$Content.Cards.Contains($id)) { throw "关卡 $($stage.id) 牌堆引用了未知卡牌 $id" }
        $stage.deck.Add($id)
    }
    foreach ($rule in $Definition.rules) {
        $stage.rules.Add([Ninequeen.Battle.StageRule]::new([Ninequeen.Battle.RuleType]$rule.type, [string]$rule.value))
    }
    foreach ($wave in $Definition.waves) {
        $spec = ConvertTo-NinequeenRecord $wave ([Ninequeen.Battle.WaveSpec])
        foreach ($entry in @($wave.roster) + @($wave.pulses | ForEach-Object { $_.roster })) {
            if ($null -ne $entry -and !$Content.Enemies.Find([Predicate[Ninequeen.Battle.EnemySpec]] { param($e) $e.id -eq $entry.id })) {
                throw "关卡 $($stage.id) 的波次引用了未知敌军 $($entry.id)"
            }
        }
        $stage.waves.Add($spec)
    }
    return $stage
}
