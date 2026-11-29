$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$b = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)
$b.waves = @()
$b.waves += [Emberwatch.WaveSpec]@{ name='charger probe'; briefing=''; clearGold=0; spawnInterval=0.5; healthScale=6
  roster=@([Emberwatch.RosterEntry]@{ id='charger'; count=4 }) }
$r = [Emberwatch.RunState]::new($b)
$r.GrantGold(200)
[void]$r.Purchase(0, 0)
[void]$r.StartWave()
$seen = @()
for ($s = 0; $s -le 120; $s++) {
  $c = ($r.Enemies | Where-Object { $_.Charging }).Count
  if ($c -gt 0) { $seen += ('{0:F1}s -> {1}' -f ($s*0.05), $c) }
  if ($r.Phase -ne [Emberwatch.RunPhase]::Battle) { break }
  $r.Tick(0.05)
}
"charging frames: $($seen.Count)"
$seen | Select-Object -First 5
$seen | Select-Object -Last 3
