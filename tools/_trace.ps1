$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$b = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)
$run = [Emberwatch.RunState]::new($b)
$run.GrantGold(60)
[void]$run.Purchase(6, 0)
[void]$run.Purchase(7, 0)
[void]$run.Purchase(11, 2)
"Board: " + (($run.Board | ForEach-Object { if ($_) { $b.units[$_.UnitIndex].name } else { '.' } }) -join ' ')
"Gold: $($run.Gold)  WaveTotal: $($run.WaveTotal)"
[void]$run.StartWave()
"After start: phase=$($run.Phase) enemies=$($run.Enemies.Count) WaveTotal=$($run.WaveTotal) allies=$($run.AlliesAlive)"
$run.Tick(0.5)
"t=0.5 allies=$($run.AlliesAlive) enemies=$($run.Enemies.Count) firstEnemyProgress=$([math]::Round($run.Enemies[0].Progress,3))"
$run.Tick(1.0)
"t=1.5 allies=$($run.AlliesAlive) enemies=$($run.Enemies.Count) morale=$($run.Health) kills=$($run.WaveKills)"
$run.Tick(2.0)
"t=3.5 phase=$($run.Phase) allies=$($run.AlliesAlive) enemies=$($run.Enemies.Count) morale=$($run.Health) kills=$($run.WaveKills)"
