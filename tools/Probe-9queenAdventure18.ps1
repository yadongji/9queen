#Requires -Version 7.0
param(
 [string]$ReportPath,
 [ValidateRange(1,1000)][int]$SeedCount=24,
 [uint32]$RepresentativeSeed=20261130,
 [switch]$AllowHealing
)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
if(!$ReportPath){
 $folder=if($AllowHealing){'Logs/NinequeenAdventure18/WithHealing'}else{'Logs/NinequeenAdventure18'}
 $ReportPath=Join-Path $project ($folder+'/adventure18-probe.json')
}
$sources=@(Get-ChildItem -LiteralPath (Join-Path $project 'Source/Ninequeen') -Filter '*.cs' -File|ForEach-Object FullName)
Add-Type -Path ($sources+(Join-Path $PSScriptRoot 'NinequeenTowerResonanceBotPolicy.cs')+(Join-Path $PSScriptRoot 'NinequeenAdventure18Probe.cs'))
. (Join-Path $PSScriptRoot 'Read-9queenConfig.ps1')
$content=Import-NinequeenContent $project
$stages=[Collections.Generic.List[Ninequeen.Battle.StageSpec]]::new()
foreach($faction in @('void','greed','tower')){$stages.Add((New-NinequeenAdventureStage $content $faction $RepresentativeSeed))}
$result=[Ninequeen.Tools.NinequeenAdventure18Probe]::Run($stages.ToArray(),$content.Enemies.ToArray(),$SeedCount,$RepresentativeSeed,$AllowHealing.IsPresent)
$fullPath=[IO.Path]::GetFullPath($ReportPath)
$directory=[IO.Path]::GetDirectoryName($fullPath)
New-Item -Path $directory -ItemType Directory -Force|Out-Null
$result|ConvertTo-Json -Depth 40|Set-Content -LiteralPath $fullPath -Encoding utf8

$summary=foreach($group in $result.comparisons){
 [pscustomobject][ordered]@{
  faction=$group.faction;strategy=$group.strategy;seeds=$group.seeds;allowHealing=$result.allowHealing
  year1Passed=$group.survival[0].passed;year1Survival=$group.survival[0].survivalRate
  year2Passed=$group.survival[1].passed;year2Survival=$group.survival[1].survivalRate
  year3Passed=$group.survival[2].passed;year3Survival=$group.survival[2].survivalRate
  year4Passed=$group.survival[3].passed;year4Survival=$group.survival[3].survivalRate
  year5Passed=$group.survival[4].passed;year5Survival=$group.survival[4].survivalRate
  year6Passed=$group.survival[5].passed;year6Survival=$group.survival[5].survivalRate
  year12Passed=$group.survival[11].passed;year12Survival=$group.survival[11].survivalRate
  year18Passed=$group.fullWins;year18WinRate=$group.fullWinRate
  averageDownYear=$group.averageDownYear;failedCampaigns=$group.failures;averageCompletedYears=$group.averageCompletedYears
  attemptedWaves=$group.attemptedWaves;princessDeaths=$group.princessDeaths
  allAttemptedWavePrincessSurvival=$group.allAttemptedWavePrincessSurvival;timeouts=$group.timeouts
 }
}
$summary|Export-Csv -LiteralPath (Join-Path $directory 'adventure18-summary.csv') -NoTypeInformation -Encoding utf8BOM
$curve=foreach($group in $result.comparisons){foreach($point in $group.survival){
 [pscustomobject][ordered]@{faction=$group.faction;strategy=$group.strategy;year=$point.year;seeds=$point.seeds
  reached=$point.reached;passed=$point.passed;reachedRate=$point.reachedRate;survivalRate=$point.survivalRate;conditionalPassRate=$point.conditionalPassRate}
}}
$curve|Export-Csv -LiteralPath (Join-Path $directory 'adventure18-survival.csv') -NoTypeInformation -Encoding utf8BOM

$yearColumns=@('initialOrdinaryHand','initialTroops','ordinaryHandAfterPrep','startingGold','combatStartingGold','endingGold','income','spending','healingActions',
 'totalGoldSpent','totalGoldEarned','upkeepPaid','upkeepSkipped','totalUpkeepSkipped','goldenPrincesses',
 'princessLevel','princessHp','princessMaxHp','actualTroops','actualTroopsAfterSettlement','frontlineStarted','frontlineDeaths','friendlyDeaths',
 'enemies','enemyKills','ticks','totalEvents','peakFrameEvents','peakEntities','activeFriendlyStart','reservesStart',
 'inscriptions','totalLibraryProcs','libraryProcs','totalSpellsCast','chainStacks','spellsReleased','golemStartingShield',
 'princessInscriptions','djinnInscriptions','totalInscriptions','djinnCamps','temporaryGenerated','deconstructionPlays',
 'princessSpellsReleased','djinnSpellsReleased','djinnInscriptionCasters',
 'boneCampCount','beaconCount','beaconMaxLevel','beaconAttacksPerSecondStart','beaconAttacksPerSecondEnd','formationCounts','formationCountsAfterSettlement','princessMaxX','victory','timeout','phase','diagnostics')
$checkpoints=[Collections.Generic.List[object]]::new()
foreach($run in $result.representatives){
 $rows=for($year=1;$year -le 18;$year++){
  $actual=$run.years|Where-Object year -eq $year|Select-Object -First 1
  $record=[ordered]@{faction=$run.faction;strategy=$run.strategy;seed=$run.seed;year=$year;reached=[bool]$actual
   state=if(!$actual){'NotReached'}elseif($actual.timeout){'Timeout'}elseif($actual.victory){'Passed'}else{'Defeated'}}
  foreach($column in $yearColumns){$record[$column]=if($actual){$actual.$column}else{$null}}
  $record['preparation']=if($actual){$actual.preparation -join ' | '}else{$null}
  $row=[pscustomobject]$record
  if($year -in @(6,12,18)){$checkpoints.Add($row)}
  $row
 }
 $rows|Export-Csv -LiteralPath (Join-Path $directory ('adventure18-'+$run.faction+'.csv')) -NoTypeInformation -Encoding utf8BOM
}
$checkpoints|Export-Csv -LiteralPath (Join-Path $directory 'adventure18-checkpoints.csv') -NoTypeInformation -Encoding utf8BOM
$summary|Format-Table faction,strategy,year1Passed,year5Passed,year6Passed,year12Passed,year18Passed,averageDownYear,timeouts -AutoSize
Write-Output ('Healing policy: '+$(if($AllowHealing){'At most one legal paid refit per preparation, only below 70% HP; normal cost and offering accounting.'}else{'No paid refit healing; no hand or reward rerolls.'}))
Write-Output "ADVENTURE18_PROBE_REPORT $fullPath"
