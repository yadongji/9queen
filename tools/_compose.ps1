$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$b = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)
function Idx([string]$id) { for($i=0;$i -lt $b.units.Length;$i++){ if($b.units[$i].id -eq $id){return $i} }; -1 }

# 有意识构筑：前排灰槊卫/矛手，后排鸣炉炮/巡炬手，中间医者与吟者各一。
$plan = @{
  0 = @('spearman','warden'); 1 = @('warden','spearman'); 2 = @('warden','spearman')
  3 = @('scout','mortar');    4 = @('scout','mortar')
  5 = @('warden','spearman'); 6 = @('warden','spearman'); 7 = @('warden','spearman')
  8 = @('healer','chanter');  9 = @('scout','mortar');   10 = @('scout','mortar')
  11 = @('warden','spearman'); 12 = @('chanter','healer'); 13 = @('mortar','scout'); 14 = @('mortar','scout')
}
$run = [Emberwatch.RunState]::new($b)
$run.GrantGold(400)
$slots = 0..14
foreach ($slot in 14..0) {
    $ids = $plan[$slot]
    foreach ($id in $ids) {
        if ($null -ne $run.Board[$slot]) { continue }
        $i = Idx $id
        if ($run.Gold -ge $b.units[$i].cost) { [void]$run.Purchase($slot, $i) }
    }
}
"Squads: $(($run.Board | Where-Object {$_}).Count)"
$run.Board | ForEach-Object { if($_){ $b.units[$_.UnitIndex].name } } | Group-Object | ForEach-Object { "  $($_.Name) x$($_.Count)" }
for ($wave = 0; $wave -lt $b.waves.Length; $wave++) {
    [void]$run.StartWave()
    for ($s = 0; $s -lt 2000 -and $run.Phase -eq [Emberwatch.RunPhase]::Battle; $s++) { $run.Tick(0.1) }
    "Wave $($wave+1): $($run.Phase) kills=$($run.WaveKills)/$($run.WaveTotal) morale=$($run.Health) time=$([math]::Round($s/10.0,1))s"
    if ($run.Phase -eq [Emberwatch.RunPhase]::Reward) { [void]$run.ClaimReward(0) }
    if ($run.Phase -eq [Emberwatch.RunPhase]::Defeat -or $run.Phase -eq [Emberwatch.RunPhase]::Victory) { break }
}
