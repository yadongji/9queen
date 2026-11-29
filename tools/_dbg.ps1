$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$b = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)
$r = [Emberwatch.RunState]::new($b)
$pricey = 0
for ($i = 0; $i -lt $b.units.Length; $i++) { if ($b.units[$i].cost -gt $b.units[$pricey].cost) { $pricey = $i } }
"startingGold=$($b.startingGold) pricey=$($b.units[$pricey].id) cost=$($b.units[$pricey].cost) gold=$($r.Gold)"
$spent = $false
for ($slot = 0; $slot -lt $r.Board.Length -and !$spent; $slot++) {
    if ($r.Gold -ge $b.units[$pricey].cost) {
        $ok = $r.Purchase($slot, $pricey)
        "slot=$slot ok=$ok gold=$($r.Gold) status=$($r.Status)"
    } else { $spent = $true; "stop at slot=$slot gold=$($r.Gold)" }
}
"final gold=$($r.Gold) spent=$spent populated=$(($r.Board | Where-Object {$_}).Count)"
