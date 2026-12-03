using System;
using System.Collections.Generic;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenTowerResonanceRulesChecks
    {
        private static int assertions;
        private static void Check(bool condition, string message)
        {
            assertions++;
            if (!condition) throw new InvalidOperationException("Tower resonance rules: " + message);
        }

        private static StageSpec Fixture(StageSpec production, uint seed = 20261130)
        {
            var stage = new StageSpec
            {
                id = "tower-resonance-rules", faction = "tower", seed = seed, startGold = 200,
                startingHand = 1000, drawPerWave = 0, expandEvery = 0, battlefield = production.battlefield
            };
            foreach (CardSpec source in production.cardCatalog) stage.cardCatalog.Add(source.Copy());
            foreach (CardSpec source in production.pool)
                if (source.faction == "tower" && !source.isTemporarySpell) stage.pool.Add(source.Copy());
            foreach (CardSpec card in stage.pool)
                if (card.type != CardType.Princess) for (int i = 0; i < 12; i++) stage.deck.Add(card.id);
            stage.cardCatalog.Add(new CardSpec { id = "resonance_rune", type = CardType.Enchantment,
                faction = "tower", effect = "damage", effectPower = .2f });
            stage.waves.Add(new WaveSpec { clearGold = 0, roster = new[] { new WaveEntry { id = "dummy", count = 1 } } });
            stage.waves.Add(new WaveSpec { clearGold = 0, roster = new[] { new WaveEntry { id = "dummy", count = 1 } } });
            return stage;
        }

        private static BattleSim Build(StageSpec stage)
        {
            var build = new BattleSim(stage);
            Check(build.Place("tower_princess", new GridPos(2, 2)), "principal is placed legally");
            return build;
        }

        private static void Put(BattleSim build, string id, int x, int y) =>
            Check(build.Place(id, new GridPos(x, y)), "legal deployment " + id + " " + build.Status);

        private static void Hand(BattleSim build, params string[] ids)
        {
            RunSnapshot snapshot = build.CaptureRunSnapshot();
            snapshot.hand.Clear(); snapshot.hand.AddRange(ids);
            Check(build.RestoreFromSnapshot(snapshot, build.Stage) == ActionResult.Ok, "controlled hand restores through the production snapshot API");
        }

        private static string[] TemporaryIds(BattleSim build)
        {
            var result = new List<string>();
            foreach (CardSpec card in build.Hand) if (card.isTemporarySpell) result.Add(card.id);
            return result.ToArray();
        }

        private static int Stack(GridCell cell, string id) => cell.enchantStacks.TryGetValue(id, out int n) ? n : 0;
        private static bool Near(float a, float b) => Math.Abs(a - b) < .00001f;
        private static bool Same(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        public static int Run(StageSpec towerStage, EnemySpec[] enemies)
        {
            assertions = 0;
            CheckConfiguration(towerStage);
            CheckFiveWayGeneration(towerStage);
            CheckManualResonance(towerStage);
            CheckDeconstruction(towerStage);
            CheckDeferredThreshold(towerStage);
            CheckLibraryResonance(towerStage);
            return assertions;
        }

        private static void CheckConfiguration(StageSpec stage)
        {
            int ordinary = 0, temporary = 0;
            foreach (CardSpec card in stage.pool) if (card.faction == "tower" && !card.isTemporarySpell) ordinary++;
            foreach (CardSpec card in stage.cardCatalog) if (card.faction == "tower" && card.isTemporarySpell) temporary++;
            CardSpec queen = stage.FindCard("tower_princess"), djinn = stage.FindCard("djinn_attendant");
            Check(ordinary == 9 && temporary == 5 && stage.FindCard("arcane_deconstruct")?.effect == "arcane_deconstruct" &&
                stage.FindCard("chain_lightning") == null, "nine ordinary plus five temporary cards replace the obsolete permanent chain");
            Check(queen.temporarySpellPool.Length == 5 && new HashSet<string>(queen.temporarySpellPool).Count == 5 &&
                Array.IndexOf(queen.temporarySpellPool, "temp_chain_lightning") >= 0, "the configured random pool has five distinct equally weighted entries");
            Check(djinn.health == 18 && djinn.damage == 4 && djinn.baseUnitCount == 5 && Near(djinn.range, 2.2f) && djinn.supportInterval == 0,
                "djinn preserves its locked panel and removes periodic support");
            CardSpec chain = stage.FindCard("temp_chain_lightning");
            Check(chain.isTemporarySpell && chain.effect == "tower_chain_burst" && chain.damage == 8 &&
                chain.effectPower == 6 && chain.effectCount == 3 && chain.splash == 2.5f, "temporary chain panel is explicit and finite");
        }

        private static void CheckFiveWayGeneration(StageSpec production)
        {
            var seen = new HashSet<string>();
            for (uint seed = 1; seed <= 128; seed++)
            {
                StageSpec stage = Fixture(production, seed); stage.deck.Clear();
                stage.initialSetup = new StageInitialSetup
                {
                    placements = new[] { new InitialPlacement { cardId = "tower_princess", x = 2, y = 2 },
                        new InitialPlacement { cardId = "mithril_golem", x = 2, y = 1, actualUnitCount = 5 } },
                    hand = new[] { "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer" }
                };
                var build = new BattleSim(stage);
                string[] generated = TemporaryIds(build);
                var expected = new Rng(seed);
                string id = stage.FindCard("tower_princess").temporarySpellPool[expected.Next(5)];
                Check(generated.Length == 1 && generated[0] == id && build.CaptureRunSnapshot().rngState == expected.State,
                    "free generation uses one uniform five-way RNG choice, without weighting or extra rolls");
                seen.Add(generated[0]);
            }
            Check(seen.Count == 5, "each of the five configured spells is reachable");
        }

        private static void CheckManualResonance(StageSpec production)
        {
            StageSpec stage = Fixture(production); BattleSim build = Build(stage);
            Put(build, "djinn_attendant", 1, 2); Put(build, "djinn_attendant", 3, 2);
            Put(build, "djinn_attendant", 1, 1); Put(build, "djinn_attendant", 1, 3);
            Hand(build, "temp_chain_lightning", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
            GridCell hero = build.Grid.At(new GridPos(2, 2)), left = build.Grid.At(new GridPos(1, 2));
            GridCell right = build.Grid.At(new GridPos(3, 2)), diagonal = build.Grid.At(new GridPos(1, 1));
            int spells = build.TotalSpellsCast;
            Check(build.PlayTome("temp_chain_lightning", new GridPos(1, 2)) == ActionResult.InvalidTarget && build.TotalSpellsCast == spells,
                "temporary cards still reject direct djinn targeting");
            Check(build.PlayTome("temp_chain_lightning", hero.Pos) == ActionResult.Ok &&
                hero.inscribedSpells.Count == 1 && left.inscribedSpells.Count == 1 && right.inscribedSpells.Count == 1 &&
                diagonal.inscribedSpells.Count == 0 && build.Grid.At(new GridPos(1, 3)).inscribedSpells.Count == 0 &&
                build.TotalSpellsCast == spells + 1, "orthogonal copies fan out once, never diagonally, recursively or as extra casts");
            Hand(build, "djinn_attendant", "knowledge_wall", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
            Put(build, "djinn_attendant", 2, 1);
            Check(build.Grid.At(new GridPos(2, 1)).inscribedSpells.Count == 0, "newly deployed djinn does not retrospectively copy stored inscriptions");
            Put(build, "knowledge_wall", 2, 3);
            Hand(build, "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
            hero = build.Grid.At(new GridPos(2, 2)); left = build.Grid.At(new GridPos(1, 2));
            right = build.Grid.At(new GridPos(3, 2)); diagonal = build.Grid.At(new GridPos(1, 1));
            spells = build.TotalSpellsCast; float hpFraction = hero.permanentHealthFraction;
            Check(build.PlayTome("holy_prayer", hero.Pos) == ActionResult.Ok && build.TotalSpellsCast == spells + 1 &&
                Near(hero.permanentHealthFraction - hpFraction, .04f), "one manual prayer triggers knowledge wall exactly once");
            foreach (GridPos pos in new[] { hero.Pos, left.Pos, right.Pos, new GridPos(2, 1) })
            {
                GridCell target = build.Grid.At(pos);
                Check(Stack(target, "holy_prayer") == 1 && Near(target.permanentAttackSpeed, .15f) && Near(target.permanentMoveSpeed, .1f),
                    "prayer records and stat counters gain one copy, with no compiler double application");
            }
            Check(Stack(diagonal, "holy_prayer") == 0 && Near(diagonal.permanentAttackSpeed, 0f), "copied prayer does not bounce into a second djinn");
            Hand(build, "resonance_rune", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
            hero = build.Grid.At(new GridPos(2, 2)); left = build.Grid.At(new GridPos(1, 2));
            right = build.Grid.At(new GridPos(3, 2)); diagonal = build.Grid.At(new GridPos(1, 1));
            Check(build.Place("resonance_rune", hero.Pos) && Stack(hero, "resonance_rune") == 1 && Stack(left, "resonance_rune") == 1 &&
                Stack(right, "resonance_rune") == 1 && Stack(diagonal, "resonance_rune") == 0,
                "ordinary permanent enchantment gains use the same one-hop resonance rule");
            RunSnapshot snapshot = build.CaptureRunSnapshot(); var restored = new BattleSim(stage);
            Check(restored.RestoreFromSnapshot(snapshot, stage) == ActionResult.Ok, "resonated djinn inscriptions and prayer records restore legally");
            foreach (GridPos pos in new[] { hero.Pos, left.Pos, right.Pos, diagonal.Pos, new GridPos(2, 1) })
            {
                GridCell before = build.Grid.At(pos), after = restored.Grid.At(pos);
                Check(Same(before.inscribedSpells, after.inscribedSpells) && Stack(before, "holy_prayer") == Stack(after, "holy_prayer") &&
                    Near(before.permanentAttackSpeed, after.permanentAttackSpeed) && Near(before.permanentMoveSpeed, after.permanentMoveSpeed),
                    "snapshot restore preserves each recipient without replaying resonance or prayer stats");
            }
            Battle2D combat = BattleCompiler.FromBoard(restored.Grid, stage, stage.battlefield, null, null, restored);
            Check(Near(combat.Princess.AttackRate, 1.15f) && Near(combat.Princess.Speed,
                (stage.FindCard("tower_princess").speed > 0 ? stage.FindCard("tower_princess").speed : stage.battlefield.princessSpeed) * 1.1f),
                "prayer persistent record is not counted a second time by unit compilation");
        }

        private static void CheckDeconstruction(StageSpec production)
        {
            StageSpec stage = Fixture(production); BattleSim build = Build(stage);
            Put(build, "djinn_attendant", 1, 1); Put(build, "djinn_attendant", 1, 1);
            GridCell target = build.Grid.At(new GridPos(1, 1));
            target.inscribedSpells.Add("temp_thunder_arrow"); target.AddEnchantment(stage.FindCard("resonance_rune"));
            Hand(build, "arcane_deconstruct", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
            target = build.Grid.At(new GridPos(1, 1));
            foreach (GridPos invalid in new[] { new GridPos(2, 2), new GridPos(3, 3), new GridPos(0, 0), new GridPos(-1, 0) })
            {
                RunSnapshot before = build.CaptureRunSnapshot();
                Check(build.PlayTome("arcane_deconstruct", invalid) == ActionResult.InvalidTarget, "invalid target is rejected before removal");
                RunSnapshot after = build.CaptureRunSnapshot();
                Check(Same(before.hand, after.hand) && Same(before.discardPile, after.discardPile) && before.rngState == after.rngState &&
                    before.rngSteps == after.rngSteps && before.totalSpellsCast == after.totalSpellsCast && target.Occupied,
                    "invalid deconstruction preserves card, grid, spell count and RNG state");
            }
            CardSpec hero = stage.FindCard("tower_princess"); string[] pool = hero.temporarySpellPool;
            hero.temporarySpellPool = new[] { "temp_thunder_arrow", "temp_frost_ring", "temp_arcane_shield", "temp_mana_surge", "missing_spell" };
            RunSnapshot invalidPool = build.CaptureRunSnapshot();
            Check(build.PlayTome("arcane_deconstruct", target.Pos) == ActionResult.InvalidTarget && target.Occupied &&
                Same(invalidPool.hand, build.CaptureRunSnapshot().hand) && build.CaptureRunSnapshot().rngState == invalidPool.rngState,
                "an incomplete configured pool is rejected atomically before sacrificing the camp");
            hero.temporarySpellPool = pool;
            RunSnapshot saved = build.CaptureRunSnapshot(); var expected = new Rng(saved.seed); expected.Reset(saved.seed, saved.rngState, saved.rngSteps);
            var expectedIds = new[] { pool[expected.Next(5)], pool[expected.Next(5)], pool[expected.Next(5)] };
            int spells = build.TotalSpellsCast, totalGenerated = build.TotalTemporarySpellsGenerated;
            Check(build.PlayTome("arcane_deconstruct", target.Pos) == ActionResult.Ok && !target.Occupied && target.level == 0 &&
                target.inscribedSpells.Count == 0 && target.Enchantment == null && target.enchantStacks.Count == 0,
                "deconstruction removes the deployed camp, upgrades, inscriptions and floor enchantments");
            Check(Same(TemporaryIds(build), expectedIds) && build.CaptureRunSnapshot().rngState == expected.State &&
                build.TotalTemporarySpellsGenerated == totalGenerated + 3 && build.TotalSpellsCast == spells + 1,
                "deconstruction creates exactly three independent equal-pool temporary draws and counts one cast");
            RunSnapshot result = build.CaptureRunSnapshot();
            Check(result.discardPile.Contains("arcane_deconstruct") && !result.discardPile.Contains(expectedIds[0]) &&
                !result.drawPile.Contains(expectedIds[0]), "ordinary deconstruction is discarded while generated temporary cards never enter the deck");

            foreach (string id in new[] { "titan_thunder_tower", "arcane_library", "djinn_attendant" })
            {
                stage = Fixture(production); build = Build(stage); Put(build, id, 1, 1);
                Hand(build, "arcane_deconstruct", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
                Check(build.PlayTome("arcane_deconstruct", new GridPos(1, 1)) == ActionResult.Ok && !build.Grid.At(new GridPos(1, 1)).Occupied,
                    "every non-principal deployed card category can be deconstructed: " + id);
            }
        }

        private static void CheckDeferredThreshold(StageSpec production)
        {
            StageSpec stage = Fixture(production); BattleSim build = Build(stage); Put(build, "mithril_golem", 1, 1);
            Hand(build, "arcane_deconstruct", "holy_prayer", "holy_prayer");
            Check(build.PlayTome("arcane_deconstruct", new GridPos(1, 1)) == ActionResult.Ok && build.Phase == BattlePhase.Build &&
                build.NonTemporaryHandCount == 2 && TemporaryIds(build).Length == 3 && build.DeconstructionAutoStartDeferred,
                "three ordinary cards dropping to two preserves the three newly generated playable spells");
            RunSnapshot snapshot = build.CaptureRunSnapshot(); var restored = new BattleSim(stage);
            Check(restored.RestoreFromSnapshot(snapshot, stage) == ActionResult.Ok && restored.DeconstructionAutoStartDeferred &&
                !restored.TryAutoStartCombat(), "the local automatic-start deferral survives saving without redrawing spells");
            string[] ids = TemporaryIds(restored);
            for (int i = 0; i < ids.Length; i++)
                Check(restored.PlayTome(ids[i], restored.Grid.PrincessPos) == ActionResult.Ok &&
                    restored.Phase == (i == ids.Length - 1 ? BattlePhase.Battle : BattlePhase.Build),
                    "all three generated cards can be inscribed before the ordinary threshold starts battle");
            Check(!restored.DeconstructionAutoStartDeferred && TemporaryIds(restored).Length == 0 && restored.TotalSpellsCast == 4,
                "the third inscription clears deferral and returns to the unchanged two-card threshold");
            var force = new BattleSim(stage);
            Check(force.RestoreFromSnapshot(snapshot, stage) == ActionResult.Ok && force.ForceStartWaveIfUnderLimit() &&
                force.Phase == BattlePhase.Battle && TemporaryIds(force).Length == 0 && !force.DeconstructionAutoStartDeferred && force.TotalSpellsCast == 1,
                "explicit ForceStart still discards unplayed temporary cards without casting them");
            build = Build(stage);
            Hand(build, "holy_prayer", "holy_prayer", "holy_prayer", "temp_chain_lightning");
            Check(build.PlayTome("holy_prayer", build.Grid.PrincessPos) == ActionResult.Ok && build.Phase == BattlePhase.Battle &&
                TemporaryIds(build).Length == 0 && !build.DeconstructionAutoStartDeferred,
                "ordinary non-deconstruction plays preserve the original immediate automatic battle behavior");
        }

        private static void CheckLibraryResonance(StageSpec production)
        {
            StageSpec stage = Fixture(production); stage.FindCard("arcane_library").effectChance = 1f;
            BattleSim build = Build(stage); Put(build, "arcane_library", 2, 3); Put(build, "djinn_attendant", 1, 2);
            GridCell hero = build.Grid.At(build.Grid.PrincessPos), djinn = build.Grid.At(new GridPos(1, 2));
            hero.inscribedSpells.Add("temp_chain_lightning");
            Check(build.StartWave() && hero.inscribedSpells.Count == 2 && djinn.inscribedSpells.Count == 1 &&
                build.LastLibraryProcs == 1 && build.TotalLibraryProcs == 1 && build.TotalSpellsCast == 0,
                "one library success adds one source inscription and one orthogonal djinn copy, with no cast or extra library proc");
            stage = Fixture(production); stage.FindCard("arcane_library").effectChance = 1f;
            build = Build(stage); Put(build, "arcane_library", 2, 3); Put(build, "djinn_attendant", 1, 2);
            hero = build.Grid.At(build.Grid.PrincessPos); djinn = build.Grid.At(new GridPos(1, 2));
            Hand(build, "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer", "holy_prayer");
            hero = build.Grid.At(build.Grid.PrincessPos); djinn = build.Grid.At(new GridPos(1, 2));
            Check(build.PlayTome("holy_prayer", hero.Pos) == ActionResult.Ok && build.StartWave() && build.LastLibraryProcs == 0 &&
                Stack(hero, "holy_prayer") == 1 && Stack(djinn, "holy_prayer") == 1 &&
                Near(hero.permanentAttackSpeed, .15f) && Near(djinn.permanentAttackSpeed, .15f),
                "prayer's extra persistent record never enters or perturbs the library's original candidate pool");
            stage = Fixture(production); stage.FindCard("arcane_library").effectChance = 1f;
            build = Build(stage); Put(build, "arcane_library", 2, 3); Put(build, "djinn_attendant", 1, 2);
            hero = build.Grid.At(build.Grid.PrincessPos); djinn = build.Grid.At(new GridPos(1, 2));
            hero.AddEnchantment(stage.FindCard("resonance_rune"));
            Check(build.StartWave() && Stack(hero, "resonance_rune") == 2 && Stack(djinn, "resonance_rune") == 1 && build.LastLibraryProcs == 1,
                "library permanent-enchantment increments resonate just once and retain additive growth");
        }
    }
}
