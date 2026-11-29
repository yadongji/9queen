$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$b = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)
# 跑满 7 波的热身局，观察第 7 波
$run = [Emberwatch.RunState]::new($b)
for ($wave = 0; $wave -lt 7; $wave++) {
    $run.GrantGold(40)
    for ($slot = 0; $slot -lt $run.Board.Length; $slot++) {
        if ($null -eq $run.Board[$slot]) {
            foreach ($u in 0,1,2,3,4,5) { if ($run.Gold -ge $b.units[$u].cost) { [void]$run.Purchase($slot, $u); break } }
        }
    }
    if ($wave -eq 7) { break }
    [void]$run.StartWave()
    for ($s = 0; $s -lt 2000 -and $run.Phase -eq [Emberwatch.RunPhase]::Battle; $s++) { $run.Tick(0.1) }
    if ($run.Phase -eq [Emberwatch.RunPhase]::Reward) { [void]$run.ClaimReward(0) }
    if ($run.Phase -eq [Emberwatch.RunPhase]::Defeat) { break }
}
"Squads on board: $(($run.Board | Where-Object { $_ }).Count)  gold=$($run.Gold)  wave=$($run.WaveIndex+1)"
[void]$run.StartWave()
"WaveTotal=$($run.WaveTotal) spawned=$($run.Enemies.Count)"
for ($t = 1; $t -le 30; $t++) {
    $run.Tick(1.0)
    $alive = ($run.Board | Where-Object { $_ -and $_.Health -gt 0 }).Count
    "t={0,2}s phase={1,-7} alive={2,2} enemies={3,2} kills={4,2} morale={5}" -f $t, $run.Phase, $alive, $run.Enemies.Count, $run.WaveKills, $run.Health
    if ($run.Phase -ne [Emberwatch.RunPhase]::Battle) { break }
}
"final: phase=$($run.Phase) kills=$($run.WaveKills)/$($run.WaveTotal) morale=$($run.Health) status=$($run.Status)"
