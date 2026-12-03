#Requires -Version 7.0
param(
 [string]$ReportPath,
 [ValidateRange(1,1000)][int]$SeedCount=24,
 [uint32]$RepresentativeSeed=20261130
)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
if(!$ReportPath){$ReportPath=Join-Path $project 'Logs/NinequeenTowerFaction/tower-faction-probe.json'}
$sources=@(Get-ChildItem -LiteralPath (Join-Path $project 'Source/Ninequeen') -Filter '*.cs' -File|Select-Object -ExpandProperty FullName)
Add-Type -Path ($sources+(Join-Path $PSScriptRoot 'NinequeenTowerResonanceBotPolicy.cs')+(Join-Path $PSScriptRoot 'NinequeenTowerFactionProbe.cs'))
. (Join-Path $PSScriptRoot 'Read-9queenConfig.ps1')
$content=Import-NinequeenContent $project
$profile=$content.Factions.factions|Where-Object id -eq 'tower'|Select-Object -First 1
$settings=$content.Factions.towerSimulation
$stages=[System.Collections.Generic.List[Ninequeen.Battle.StageSpec]]::new()
foreach($definition in $content.Prologue.stages){
 $stage=New-NinequeenStage $content $definition
 $stage.faction='tower';$stage.pool.Clear();$stage.deck.Clear()
 foreach($id in $profile.pool){$stage.pool.Add($content.Cards[$id])}
 foreach($id in $profile.startingDeck){$stage.deck.Add($id)}
 $stage.startingHand=[int]$profile.startingHand
 $stages.Add($stage)
}
$opening=[System.Collections.Generic.List[Ninequeen.Tools.TowerFactionPlacement]]::new()
foreach($placement in $settings.opening){$opening.Add((ConvertTo-NinequeenRecord $placement ([Ninequeen.Tools.TowerFactionPlacement])))}
$result=[Ninequeen.Tools.NinequeenTowerFactionProbe]::Run($stages.ToArray(),$content.Enemies.ToArray(),$opening.ToArray(),$SeedCount,$RepresentativeSeed,[int]$settings.years)
$fullPath=[IO.Path]::GetFullPath($ReportPath)
$directory=[IO.Path]::GetDirectoryName($fullPath)
New-Item -Path $directory -ItemType Directory -Force|Out-Null
$result|ConvertTo-Json -Depth 40|Set-Content -LiteralPath $fullPath -Encoding utf8
$result.representative.years|Select-Object year,princessLevel,temporaryGenerated,inscriptions,libraryProcs,totalLibraryProcs,totalSpellsCast,
 princessInscriptions,djinnInscriptions,totalInscriptions,djinnCamps,princessSpellsReleased,djinnSpellsReleased,djinnInscriptionCasters,
 spellsCastThisYear,chainStacks,golemStartingShieldMin,golemStartingShieldMax,spellsReleased,princessHp,princessMaxHp,victory|
 Export-Csv -LiteralPath (Join-Path $directory 'tower-six-years.csv') -NoTypeInformation -Encoding utf8BOM
$result.comparisons|Select-Object stage,strategy,seeds,firstYearWins,fullRunWins,firstYearWinRate,sixYearWinRate,
 firstYearFrontlineLossRate,frontlineLossRate,firstYearPrincessSurvivalRate,princessSurvivalRate,firstYearPrincessHpRatio,princessDeaths,timeouts|
 Export-Csv -LiteralPath (Join-Path $directory 'tower-pressure-summary.csv') -NoTypeInformation -Encoding utf8BOM
# Mean counts describe the first battle of every seed; survival ratios retain the pressure-summary definitions.
$titanObservations=foreach($comparison in $result.comparisons){
 $firstYears=@($comparison.runs|ForEach-Object {$_.years[0]})
 [pscustomobject][ordered]@{
  stage=$comparison.stage;strategy=$comparison.strategy
  meanKills=($firstYears|Measure-Object -Property enemyKills -Average).Average
  meanTitanShots=($firstYears|Measure-Object -Property titanShots -Average).Average
  meanHeavyShots=($firstYears|Measure-Object -Property titanHeavyShots -Average).Average
  meanEliteShots=($firstYears|Measure-Object -Property titanEliteShots -Average).Average
  meanTitanKills=($firstYears|Measure-Object -Property titanKills -Average).Average
  frontLoss=$comparison.firstYearFrontlineLossRate
  firstSurvival=$comparison.firstYearPrincessSurvivalRate
  allSurvival=$comparison.princessSurvivalRate
 }
}
$titanObservations|Export-Csv -LiteralPath (Join-Path $directory 'tower-titan-observations.csv') -NoTypeInformation -Encoding utf8BOM
$result.representative.years|Format-Table year,princessLevel,temporaryGenerated,inscriptions,libraryProcs,totalSpellsCast,spellsReleased,princessHp,victory -AutoSize
$result.comparisons|Format-Table stage,strategy,firstYearWins,fullRunWins,firstYearFrontlineLossRate,frontlineLossRate,princessDeaths,timeouts -AutoSize
"TOWER_FACTION_PROBE_REPORT $fullPath"
