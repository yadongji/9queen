#Requires -Version 7.0

# Included by the core suite after its normal Add-Type and content loading.
# External clears below isolate progress/save-state transitions; they are not
# gameplay victories and must never be used in campaign win-rate reports.
function Invoke-NinequeenAdventureSnapshotChecks($Content) {
    $state = [pscustomobject]@{ Count = 0 }

    function Assert-AdventureSnapshot($Condition, [string]$Message) {
        $state.Count++
        if (!$Condition) { throw $Message }
    }

    function Restore-AdventureSnapshot([Ninequeen.Battle.BattleSim]$Sim, [Ninequeen.Battle.StageSpec]$Stage) {
        $snapshot = $Sim.CaptureRunSnapshot()
        $json = $snapshot | ConvertTo-Json -Depth 40 | ConvertFrom-Json
        $typed = ConvertTo-NinequeenRecord $json ([Ninequeen.Battle.RunSnapshot])
        $copy = [Ninequeen.Battle.BattleSim]::new($Stage)
        $copy.RegisterEnemies($Content.Enemies)
        Assert-AdventureSnapshot ($copy.RestoreFromSnapshot($typed, $Stage) -eq 'Ok') (
            'Cannot restore adventure phase ' + $snapshot.adventurePhase + ', wave=' + $snapshot.waveIndex)
        $after = $copy.CaptureRunSnapshot()
        Assert-AdventureSnapshot ($copy.Phase -eq $Sim.Phase -and $copy.CurrentWaveIndex -eq $Sim.CurrentWaveIndex) 'Adventure restore changed phase/year.'
        Assert-AdventureSnapshot ($snapshot.rngState -eq $after.rngState -and $snapshot.rngSteps -eq $after.rngSteps) 'Adventure restore consumed RNG.'
        Assert-AdventureSnapshot (($snapshot.hand -join ',') -ceq ($after.hand -join ',') -and
            ($snapshot.drawPile -join ',') -ceq ($after.drawPile -join ',')) 'Adventure restore replayed opening cards or changed a pile.'
        Assert-AdventureSnapshot ($snapshot.totalTemporarySpellsGenerated -eq $after.totalTemporarySpellsGenerated -and
            $snapshot.totalLibraryProcs -eq $after.totalLibraryProcs) 'Adventure restore repeated spell generation or library settlement.'
        return $copy
    }

    foreach ($faction in @('void', 'greed', 'tower')) {
        $stage = New-NinequeenAdventureStage $Content $faction 20261130
        $sim = [Ninequeen.Battle.BattleSim]::new($stage)
        $sim.RegisterEnemies($Content.Enemies)
        Assert-AdventureSnapshot ($sim.NonTemporaryHandCount -eq 4 -and
            $sim.ActualUnitCount([Ninequeen.Battle.GridPos]::new(2, 1)) -eq 5 -and $sim.Gold -eq 20) 'Adventure opening mismatch.'
        for ($year = 1; $year -le 18; $year++) {
            $sim = Restore-AdventureSnapshot $sim $stage
            foreach ($card in @($sim.Hand | Where-Object isTemporarySpell)) {
                Assert-AdventureSnapshot ($sim.PlayTome($card.id, $sim.Grid.PrincessPos) -eq 'Ok') 'Temporary inscription was rejected.'
            }
            Assert-AdventureSnapshot ($sim.StartWave()) 'Cannot start adventure fixture wave.'
            # State-machine fixture only: no damage, kills, survival rate or balance claim.
            $sim.NotifyWaveClearedExternally()
            $sim = Restore-AdventureSnapshot $sim $stage
            if ($year -eq 18) { break }
            Assert-AdventureSnapshot ($sim.Phase -eq 'Reward') 'Adventure intermission must require a reward choice.'
            Assert-AdventureSnapshot ($sim.ChooseReward(0) -eq 'Ok') 'Cannot choose adventure reward.'
            $sim = Restore-AdventureSnapshot $sim $stage
            if ($sim.Phase -eq 'Expand') {
                $position = $null
                for ($y = 0; $y -lt 5 -and !$position; $y++) {
                    for ($x = 0; $x -lt 5; $x++) {
                        $candidate = [Ninequeen.Battle.GridPos]::new($x, $y)
                        if ($sim.Grid.CanUnlock($candidate)) { $position = $candidate; break }
                    }
                }
                Assert-AdventureSnapshot ($sim.Expand($position)) 'Cannot unlock an adventure cell.'
            }
            Assert-AdventureSnapshot ($sim.Phase -eq 'Build') 'Adventure next year did not return to preparation.'
        }
        Assert-AdventureSnapshot ($sim.Phase -eq 'Victory' -and $sim.CurrentWaveIndex -eq 18 -and $sim.Gold -eq 200) 'Adventure year-18 completion/economy mismatch.'
        if ($faction -eq 'tower') {
            Assert-AdventureSnapshot ($sim.TotalTemporarySpellsGenerated -eq 18 -and $sim.TotalSpellsCast -eq 18) 'Adventure free spells were not generated exactly once per preparation.'
        }
        $dead = [Ninequeen.Battle.BattleSim]::new($stage)
        $dead.RegisterEnemies($Content.Enemies)
        [void]$dead.StartWave()
        $dead.SyncPrincessHealth(0)
        $dead.NotifyDefeatExternally()
        $dead = Restore-AdventureSnapshot $dead $stage
        Assert-AdventureSnapshot ($dead.Phase -eq 'Defeat' -and $dead.PrincessHealth -eq 0) 'Adventure restore revived a defeated princess.'
    }
    return $state.Count
}
