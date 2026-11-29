$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$b = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)
$b.waves = @()
$b.waves += [Emberwatch.WaveSpec]@{ name='charger probe'; briefing=''; clearGold=0; spawnInterval=0.5; healthScale=3
  roster=@([Emberwatch.RosterEntry]@{ id='charger'; count=4 }) }
$r = [Emberwatch.RunState]::new($b)
$r.GrantGold(200)
[void]$r.Purchase(6, 0)
[void]$r.StartWave()
"spawned=$($r.Enemies.Count) kinds=$(($r.Enemies | ForEach-Object { $_.Kind }) -join ',')"
for ($s = 0; $s -le 40; $s++) {
  $state = ($r.Enemies | ForEach-Object { "$($_.Kind):$($_.Charging):$([math]::Round($_.ChargeTime,2))" }) -join ' '
  "t={0:F1} n={1} {2}" -f ($s*0.05), $r.Enemies.Count, $state
  if ($r.Phase -ne [Emberwatch.RunPhase]::Battle) { break }
  $r.Tick(0.05)
}
