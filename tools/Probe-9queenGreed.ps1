#Requires -Version 7.0
param(
    [string]$ReportPath,
    [ValidateRange(0, 1000)][int]$SeedCount = 0,
    [uint32]$RepresentativeSeed = 20261130,
    [switch]$IncludeVoid
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (-not $ReportPath) { $ReportPath = Join-Path $project 'Logs/NinequeenGreedTuning/greed-probe.json' }
$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $project 'Source/Ninequeen') -Filter '*.cs' -File | Select-Object -ExpandProperty FullName)
if (-not ('Ninequeen.Tools.NinequeenGreedProbe' -as [type])) {
    Add-Type -Path ($sourceFiles + (Join-Path $PSScriptRoot 'NinequeenGreedProbe.cs'))
}
. (Join-Path $PSScriptRoot 'Read-9queenConfig.ps1')
$content = Import-NinequeenContent $project
$settings = $content.Factions.greedSimulation
if ($SeedCount -eq 0) { $SeedCount = [int]$settings.seeds }
$faction = $content.Factions.factions | Where-Object id -eq 'greed' | Select-Object -First 1
$stages = [System.Collections.Generic.List[Ninequeen.Battle.StageSpec]]::new()
foreach ($definition in $content.Prologue.stages) {
    $stage = New-NinequeenStage $content $definition
    $stage.faction = 'greed'
    $stage.pool.Clear(); $stage.deck.Clear()
    foreach ($id in $faction.pool) { $stage.pool.Add($content.Cards[$id]) }
    foreach ($id in $faction.startingDeck) { $stage.deck.Add($id) }
    $stage.startingHand = [int]$faction.startingHand
    $stages.Add($stage)
}
$opening = [System.Collections.Generic.List[Ninequeen.Tools.GreedProbePlacement]]::new()
foreach ($placement in $settings.opening) {
    $opening.Add((ConvertTo-NinequeenRecord $placement ([Ninequeen.Tools.GreedProbePlacement])))
}
$result = [Ninequeen.Tools.NinequeenGreedProbe]::Run($stages.ToArray(), $content.Enemies.ToArray(),
    $opening.ToArray(), $SeedCount, $RepresentativeSeed, [int]$settings.years, $IncludeVoid.IsPresent, [int]$settings.referenceInitialTroops)
$result.configuredPressureRatios = [double[]]$settings.pressureRatios
Write-Host '=== 贪婪六年代表样本（固定种子；失败则如实停止）'
Write-Host ($result.representative.years | Format-Table year, startingGold, saleIncome, annualIncome, combatIncome, totalIncome,
    activeSpend, upkeepSpend, endingGold, upkeepSkipped, totalGoldSpent, goldenPlanned, goldenSpawned, princessHp,
    frontlineDeaths, frontlineStarted, victory, ticks -AutoSize | Out-String -Width 260)
Write-Host "第一/二名纯金公主实际参战年：$($result.representative.firstGoldenSpawnYear) / $($result.representative.secondGoldenSpawnYear)（0=尚未召出）"
Write-Host '=== 配对种子压力对照（首年胜率 / 六年通关率 / 首年前排战损 / 全程前排战损）'
Write-Host ($result.comparisons | Select-Object stage, faction, strategy, seeds, firstYearWinRate, sixYearWinRate,
    firstYearFrontlineLossRate, frontlineLossRate, timeouts | Format-Table -AutoSize | Out-String -Width 180)
if ($ReportPath) {
    $fullPath = [IO.Path]::GetFullPath($ReportPath)
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($fullPath)) | Out-Null
    $result | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $fullPath -Encoding utf8
    Write-Host "GREED_PROBE_REPORT $fullPath"
    $reportDirectory = [IO.Path]::GetDirectoryName($fullPath)
    $yearRows = foreach ($year in $result.representative.years) {
        [pscustomobject][ordered]@{
            '年份' = $year.year; '年初金币' = $year.startingGold; '总收入' = $year.totalIncome
            '年度回复' = $year.annualIncome; '战斗收入' = $year.combatIncome; '卖牌收入' = $year.saleIncome
            '典当收入' = $year.pawnIncome; '总支出' = $year.totalSpend; '维持费' = $year.upkeepSpend
            '主动支出' = $year.activeSpend; '维持跳过' = $year.upkeepSkipped; '年末金币' = $year.endingGold
            '累计奉纳' = $year.totalGoldSpent; '金公主参战' = $year.goldenSpawned
        }
    }
    $yearRows | Export-Csv -LiteralPath (Join-Path $reportDirectory 'greed-six-years.csv') -NoTypeInformation -Encoding utf8BOM
    $result.comparisons | Select-Object stage, faction, strategy, seeds, firstYearWins, fullRunWins,
        firstYearWinRate, sixYearWinRate, firstYearFrontlineLossRate, frontlineLossRate, timeouts |
        Export-Csv -LiteralPath (Join-Path $reportDirectory 'greed-pressure-summary.csv') -NoTypeInformation -Encoding utf8BOM
    Write-Host "GREED_PROBE_CSV $reportDirectory"
}
