$ErrorActionPreference = 'Stop'
$project = 'E:\大战僵尸\unity\Emberwatch'
Add-Type -Path @("$project\Assets\Scripts\RunState.cs", "$project\Assets\Scripts\ArmyCards.cs")
$json = Get-Content -LiteralPath "$project\Assets\Resources\emberwatch_balance.json" -Raw -Encoding utf8
$opt = [System.Text.Json.JsonSerializerOptions]::new(); $opt.IncludeFields = $true
$balance = [System.Text.Json.JsonSerializer]::Deserialize($json, [Emberwatch.Balance], $opt)

$warden = 0
$loss = [Emberwatch.RunState]::new($balance)
$pricey = 0
for ($i = 0; $i -lt $balance.units.Length; $i++) { if ($balance.units[$i].cost -gt $balance.units[$pricey].cost) { $pricey = $i } }
$loss.GrantGold(0)
$spent = $false
for ($slot = 0; $slot -lt $loss.Board.Length -and !$spent; $slot++) {
    if ($loss.Gold -ge $balance.units[$pricey].cost) { [void]$loss.Purchase($slot, $pricey) }
    else { $spent = $true }
}
"after loop: gold=$($loss.Gold) spent=$spent cost=$($balance.units[$pricey].cost)"
"test1: $($loss.Gold -lt $balance.units[$pricey].cost)"
$p = $loss.Purchase(0, $pricey)
"test2: purchase returned $p status=$($loss.Status)"
