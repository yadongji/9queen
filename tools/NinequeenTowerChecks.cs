using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenTowerChecks
    {
        private static int assertions;
        public static long SingleStepAllocatedBytes { get; private set; }
        public static long SustainedAllocatedBytes { get; private set; }
        public static double SustainedMilliseconds { get; private set; }
        public static long PeakAllocatedBytes { get; private set; }
        public static double PeakMilliseconds { get; private set; }
        public static int PeakDamageEvents { get; private set; }
        private static int measuredFrameChecksum;

        public static int Run(CardSpec productionBeacon)
        {
            assertions = 0;
            Check(productionBeacon != null, "the production beacon config is required");
            CheckDefaultSupport();
            CheckBacklinePriority();
            CheckProductionVolley(productionBeacon);
            CheckFewTargets();
            CheckSimultaneousSelection();
            CheckHealing();
            CheckSteadyStateAllocation();
            CheckDenseTowerPeak();
            return assertions;
        }

        private static void Check(bool value, string detail)
        {
            assertions++;
            if (!value) throw new InvalidOperationException("Tower regression: " + detail);
        }

        private static bool Near(float left, float right) => Math.Abs(left - right) < .001f;

        private static Battlefield2DConfig Config() => new Battlefield2DConfig
        {
            fieldWidth = 48f, princessStartX = 0f, princessMinX = 0f, princessMaxX = 46f,
            separationRadius = 0f, targetCandidatesPerCell = 64
        };

        private static CardSpec Princess() => new CardSpec
        {
            id = "tower_check_princess", type = CardType.Princess,
            health = 1000000, damage = 0, range = .01f, interval = 1000f
        };

        private static CardSpec Tower(string id = "anonymous_support") => new CardSpec
        {
            id = id, type = CardType.Tower, health = 40, damage = 16,
            range = .01f, interval = 10f
        };

        private static Battle2D Compile(CardSpec tower, int level = 1)
        {
            var queen = Princess();
            var grid = new BattleGrid();
            grid.Place(new GridPos(2, 2), queen);
            GridCell cell = grid.Place(new GridPos(1, 1), tower);
            cell.level = level;
            var stage = new StageSpec { pool = new List<CardSpec> { queen, tower } };
            Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config());
            Check(battle.Towers.Count == 1, "a deployed Tower card must compile to one emitter");
            return battle;
        }

        private static Unit2D Enemy(Battle2D battle, float x, float y, bool ranged = false, int hp = 1000)
        {
            return battle.AddUnit(new Unit2D
            {
                CardId = "check_target", Side = BattleSide.Enemy, X = x, Y = y,
                Hp = hp, MaxHp = Math.Max(1, hp), IsRanged = ranged,
                Range = .01f, Damage = 0, Speed = 0f, Interval = 1000f
            });
        }

        private static Unit2D Ally(Battle2D battle, float x, float y, int hp, int maximum)
        {
            return battle.AddUnit(new Unit2D
            {
                CardId = "check_wounded", Side = BattleSide.Player, X = x, Y = y,
                Hp = hp, MaxHp = maximum, Range = .01f, Damage = 0,
                Speed = 0f, Interval = 1000f
            });
        }

        private static int Count(Battle2D battle, string kind)
        {
            int count = 0;
            foreach (BattleEvent item in battle.Events) if (item.Kind == kind) count++;
            return count;
        }

        private static BattleEvent Fired(Battle2D battle, int index)
        {
            foreach (BattleEvent item in battle.Events)
                if (item.Kind == "OffscreenTowerFired" && index-- == 0) return item;
            throw new InvalidOperationException("Expected tower impact event was not emitted.");
        }

        private static void Step(Battle2D battle)
        {
            battle.PrepareWaveCapacity();
            battle.Step(Battle2D.TickSeconds);
        }

        private static void CheckDefaultSupport()
        {
            CardSpec card = Tower();
            var battle = Compile(card);
            float originY = battle.Towers[0].OriginY;
            Unit2D first = Enemy(battle, 40f, -13f);
            Unit2D tie = Enemy(battle, 40f, 13f);
            Unit2D rear = Enemy(battle, 47f, 0f, true);
            Step(battle);
            Check(first.Hp == 984 && tie.Hp == 1000 && rear.Hp == 1000,
                "a generic compiled tower must globally select the frontmost enemy with stable ID ties");
            Check(Near(card.range, .01f) && !card.globalTargeting,
                "global support must be a shared core rule even when old range and flag remain unchanged");
            BattleEvent fired = Fired(battle, 0);
            Check(fired.TargetId == first.Id && Near(fired.X, 40f) && Near(fired.Y, -13f) && fired.Amount == 16,
                "the first fixed step must emit the exact distant impact and apply its damage immediately");
            Check(fired.CardId == card.id && fired.SourceId == battle.Towers[0].Id,
                "tower impact events must retain their source card and emitter identity");
            Check(Near(battle.Towers[0].OriginY, originY) && Near(fired.SourceY, originY) && !Near(originY, -13f),
                "global support must not relocate the logical tower into the target row");
            for (int i = 0; i < 20; i++) battle.Step(Battle2D.TickSeconds);
            Check(first.Hp == 984 && Count(battle, "OffscreenTowerFired") == 1,
                "instant impact must not create delayed duplicate hits or bypass the attack interval");
        }

        private static void CheckBacklinePriority()
        {
            CardSpec card = Tower("anonymous_priority");
            card.towerTargetPriority = "Backline";
            var battle = Compile(card);
            Unit2D melee = Enemy(battle, 47f, 0f);
            Unit2D rearRanged = Enemy(battle, 43f, 12f, true);
            Unit2D equalRanged = Enemy(battle, 43f, -12f, true);
            Unit2D nearerRanged = Enemy(battle, 39f, 0f, true);
            Enemy(battle, 47f, 8f, true, 0);
            Step(battle);
            Check(rearRanged.Hp == 984 && equalRanged.Hp == 1000 && nearerRanged.Hp == 1000 && melee.Hp == 1000,
                "Backline must prefer live ranged enemies, then maximum X, then lower ID; dead targets are ignored");
            rearRanged.Hp = 0;
            equalRanged.Hp = 0;
            nearerRanged.Hp = 0;
            battle.Towers[0].Cooldown = 0f;
            battle.Step(Battle2D.TickSeconds);
            Check(melee.Hp == 984 && Fired(battle, 1).TargetId == melee.Id,
                "when ranged enemies disappear a backline tower must immediately fall back to a surviving melee target");

            battle = Compile(card);
            Unit2D lowerIdRear = Enemy(battle, 46f, -11f);
            Unit2D higherIdRear = Enemy(battle, 46f, 11f);
            Unit2D front = Enemy(battle, 33f, 0f);
            Step(battle);
            Check(lowerIdRear.Hp == 984 && higherIdRear.Hp == 1000 && front.Hp == 1000,
                "a melee-only wave must use maximum X with deterministic lower-ID tie-breaking");
        }

        private static void CheckProductionVolley(CardSpec beacon)
        {
            int[][] expected = { new[] { 8, 8 }, new[] { 7, 6, 6 }, new[] { 6, 6, 5, 5 } };
            for (int level = 1; level <= 3; level++)
            {
                Battle2D battle = Compile(beacon, level);
                Unit2D melee = Enemy(battle, 47f, -4f);
                var ranked = new[]
                {
                    Enemy(battle, 44f, -12f, true), Enemy(battle, 42f, 10f, true),
                    Enemy(battle, 40f, -9f, true), Enemy(battle, 38f, 7f, true)
                };
                Step(battle);
                int count = level + 1, total = 0;
                Check(battle.Towers[0].Damage == 16 + (level - 1) * 3 &&
                    battle.Towers[0].ProjectileCount == count && battle.Towers[0].SplitDamage &&
                    battle.Towers[0].TargetPriority == "Backline",
                    "the production card's level, projectile count, damage budget and priority must reach its compiled emitter");
                Check(Count(battle, "OffscreenTowerFired") == count,
                    "each beacon level must emit exactly its configured number of simultaneous impact events");
                for (int i = 0; i < ranked.Length; i++)
                {
                    int damage = i < count ? expected[level - 1][i] : 0;
                    Check(ranked[i].Hp == 1000 - damage,
                        "levelled beacon impacts must split the original damage budget among separate ranged targets");
                    total += damage;
                    if (i >= count) continue;
                    BattleEvent fired = Fired(battle, i);
                    Check(fired.TargetId == ranked[i].Id && fired.Amount == damage && fired.CardId == beacon.id &&
                        Near(fired.X, ranked[i].X) && Near(fired.Y, ranked[i].Y),
                        "impact ordering, positions and per-arrow damage must match the preselected target ranking");
                }
                Check(total == battle.Towers[0].Damage && melee.Hp == 1000,
                    "multiple arrows must preserve the complete direct damage budget and avoid the armored frontline when ranged enemies live");
                int pendingImpacts = count, damageEvents = 0;
                foreach (BattleEvent item in battle.Events)
                {
                    if (item.Kind == "OffscreenTowerFired") pendingImpacts--;
                    if (item.Kind == "DamageDealt")
                    {
                        damageEvents++;
                        Check(pendingImpacts == 0, "the entire volley must be announced before any impact changes its targets");
                    }
                }
                Check(damageEvents == count, "every distinct nonlethal impact must generate one immediate damage event");
            }
        }

        private static void CheckFewTargets()
        {
            CardSpec card = Tower("anonymous_split");
            card.damage = 22; card.towerTargetPriority = "Backline";
            card.towerProjectilesByLevel = new[] { 4 }; card.towerSplitDamage = true;
            var battle = Compile(card);
            Unit2D a = Enemy(battle, 47f, -12f, true), b = Enemy(battle, 43f, 12f, true);
            Step(battle);
            Check(Count(battle, "OffscreenTowerFired") == 2 && a.Hp == 989 && b.Hp == 989,
                "fewer live enemies than arrows must receive distinct impacts sharing the full damage budget");
            battle = Compile(card);
            Unit2D lone = Enemy(battle, 47f, 13f);
            Step(battle);
            Check(Count(battle, "OffscreenTowerFired") == 1 && lone.Hp == 978,
                "one surviving enemy must receive the full direct budget once rather than duplicate splash-producing impacts");
        }

        private static void CheckSimultaneousSelection()
        {
            for (int arrows = 2; arrows <= 3; arrows++)
            {
                CardSpec card = Tower("anonymous_simultaneous");
                card.damage = 30;
                card.towerTargetPriority = "Backline";
                card.towerProjectilesByLevel = new[] { arrows }; card.towerSplitDamage = true; card.splash = 1f;
                var battle = Compile(card);
                Unit2D first = Enemy(battle, 44f, 0f, true, 3), second = Enemy(battle, 43.5f, 0f, true, 3);
                Unit2D third = arrows == 3 ? Enemy(battle, 43.25f, 0f, true, 3) : null;
                // Outside the first target's splash, inside the later dead targets' splashes.
                Unit2D witness = Enemy(battle, 42.75f, 0f);
                Unit2D thirdWitness = arrows == 3 ? Enemy(battle, 42.4f, 0f) : null;
                Step(battle);
                Check(!first.Alive && !second.Alive && (third == null || !third.Alive) && witness.Hp == 1000 &&
                    (thirdWitness == null || thirdWitness.Hp == 1000),
                    "later preselected targets killed by the first splash must not create duplicate splash damage outside that first blast");
                Check(Count(battle, "OffscreenTowerFired") == arrows && Fired(battle, 0).TargetId == first.Id &&
                    Fired(battle, 1).TargetId == second.Id && (third == null || Fired(battle, 2).TargetId == third.Id),
                    "a simultaneous volley must retain its original distinct target events even when two later targets already died");
            }

            CardSpec chained = Tower("anonymous_chain");
            chained.towerTargetPriority = "Backline";
            chained.towerProjectilesByLevel = new[] { 2 }; chained.towerSplitDamage = true;
            chained.chainTargets = 1; chained.chainRadius = 1f; chained.chainDamage = 4;
            Battle2D chainBattle = Compile(chained);
            Unit2D primary = Enemy(chainBattle, 44f, 0f, true, 3);
            Unit2D secondary = Enemy(chainBattle, 43.5f, 0f, true, 3);
            Unit2D chainWitness = Enemy(chainBattle, 42.75f, 0f);
            Step(chainBattle);
            Check(!primary.Alive && !secondary.Alive && chainWitness.Hp == 1000 && Count(chainBattle, "ChainLightning") == 1,
                "a later target killed by the first arrow's one-hop chain must not start a second chain toward its own neighbor");
            Check(Count(chainBattle, "OffscreenTowerFired") == 2 && Fired(chainBattle, 1).TargetId == secondary.Id,
                "a preannounced impact killed by chain must retain its visual event without retargeting");
        }

        private static void CheckHealing()
        {
            CardSpec card = Tower("anonymous_healer");
            card.damage = 0; card.healAmount = 7;
            Battle2D battle = Compile(card);
            Unit2D first = Ally(battle, 45f, -12f, 100, 1000);
            Unit2D equalRatio = Ally(battle, 46f, 12f, 50, 500);
            Unit2D higherRatio = Ally(battle, 35f, 0f, 20, 100);
            Enemy(battle, 47f, 0f);
            Step(battle);
            Check(first.Hp == 107 && equalRatio.Hp == 50 && higherRatio.Hp == 20,
                "a healing tower must globally select the lowest health ratio, with a stable lower-ID tie");
            Check(Count(battle, "OffscreenTowerHealed") == 1 && Count(battle, "OffscreenTowerFired") == 0,
                "global healing must remain an immediate heal instead of damaging enemies");
            bool found = false;
            foreach (BattleEvent item in battle.Events)
                if (item.Kind == "OffscreenTowerHealed")
                    found = item.TargetId == first.Id && item.Amount == 7 && item.CardId == card.id && Near(item.X, 45f) && Near(item.Y, -12f);
            Check(found, "global heal events must carry the chosen distant target and actual restored HP");
        }

        private static BattleSession PerformanceFixture()
        {
            CardSpec queen = Princess(), generic = Tower("perf_front"), multi = Tower("perf_back"), healer = Tower("perf_heal");
            generic.damage = 3; generic.interval = multi.interval = healer.interval = .1f;
            multi.towerTargetPriority = "Backline"; multi.towerProjectilesByLevel = new[] { 4 }; multi.towerSplitDamage = true;
            healer.damage = 0; healer.healAmount = 5;
            var ally = new CardSpec { id = "perf_ally", type = CardType.Troop, health = 1000000, damage = 0,
                range = .01f, interval = 1000f, speed = .001f, baseUnitCount = 1, initialDeployCount = 20 };
            var filler = new CardSpec { id = "perf_filler", type = CardType.Troop, health = 1 };
            var stage = new StageSpec
            {
                id = "global-tower-performance", seed = 20261203, startingHand = 6,
                pool = new List<CardSpec> { queen, generic, multi, healer, ally, filler },
                deck = new List<string> { generic.id, multi.id, healer.id, ally.id, filler.id, filler.id }
            };
            stage.waves.Add(new WaveSpec { spawnInterval = 0f,
                roster = new[] { new WaveEntry { id = "perf_enemy", count = 500 } } });
            var enemy = new EnemySpec { id = "perf_enemy", health = 1000000, damage = 0, speed = 0f,
                ranged = true, range = .01f, interval = 1000f };
            var session = new BattleSession(stage, new[] { enemy }, Config());
            if (session.Play(queen.id, new GridPos(2, 2)) != ActionResult.Ok ||
                session.Play(generic.id, new GridPos(1, 1)) != ActionResult.Ok ||
                session.Play(multi.id, new GridPos(1, 2)) != ActionResult.Ok ||
                session.Play(healer.id, new GridPos(1, 3)) != ActionResult.Ok ||
                session.Play(ally.id, new GridPos(2, 1)) != ActionResult.Ok || !session.InCombat)
                throw new InvalidOperationException("Performance fixture could not auto-start through real card plays.");
            session.Step(); // Scheduled 500 enemies and card-index buffers are populated before measurement.
            foreach (Unit2D unit in session.Combat.Units)
                if (unit.Side == BattleSide.Player && !unit.IsTower && !unit.IsPrincess) unit.Hp = 10000;
            foreach (TowerEmitter tower in session.Combat.Towers) tower.Cooldown = 0f;
            session.CaptureViewState();
            return session;
        }

        private readonly struct AllocationSample
        {
            public readonly long Bytes;
            public readonly double Milliseconds;
            public AllocationSample(long bytes, long ticks)
            {
                Bytes = bytes;
                Milliseconds = ticks * 1000.0 / Stopwatch.Frequency;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static AllocationSample Measure(BattleSession session, int steps)
        {
            int checksum = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int tick = 0; tick < steps; tick++)
            {
                session.Step();
                BattleViewState view = session.CaptureViewState();
                checksum += view.EntitySpan.Length;
            }
            long elapsed = Stopwatch.GetTimestamp() - start;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            measuredFrameChecksum = checksum;
            return new AllocationSample(allocated, elapsed);
        }

        private static void CheckSteadyStateAllocation()
        {
            // The same helper is warmed on independent fixtures. Preparation collections occur
            // outside both counters; no retry, overhead subtraction or sample rejection is used.
            for (int warmup = 0; warmup < 4; warmup++) Measure(PerformanceFixture(), 300);
            BattleSession single = PerformanceFixture();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            int beforeArrows = Count(single.Combat, "OffscreenTowerFired");
            int beforeHeals = Count(single.Combat, "OffscreenTowerHealed");
            AllocationSample one = Measure(single, 1);
            SingleStepAllocatedBytes = one.Bytes;
            Check(one.Bytes == 0 && Count(single.Combat, "OffscreenTowerFired") - beforeArrows == 5 &&
                Count(single.Combat, "OffscreenTowerHealed") - beforeHeals == 1,
                "one real step plus ViewState must cast ordinary, four-target and healing support with zero managed allocation");

            BattleSession sustained = PerformanceFixture();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            beforeArrows = Count(sustained.Combat, "OffscreenTowerFired");
            beforeHeals = Count(sustained.Combat, "OffscreenTowerHealed");
            AllocationSample sample = Measure(sustained, 300);
            SustainedAllocatedBytes = sample.Bytes;
            SustainedMilliseconds = sample.Milliseconds;
            Check(sample.Bytes == 0 && measuredFrameChecksum == 502 * 300,
                "500-enemy support must sustain 300 Step+ViewState exports with zero managed allocation");
            Check(Count(sustained.Combat, "OffscreenTowerFired") - beforeArrows >= 250 &&
                Count(sustained.Combat, "OffscreenTowerHealed") - beforeHeals >= 50 && sustained.InCombat,
                "the allocation sample must repeatedly execute both targeting/impact and healing instead of measuring an idle or finished battle");
        }

        private static BattleSession DenseTowerFixture()
        {
            CardSpec queen = Princess(), tower = Tower("dense_four_impact");
            tower.damage = 4; tower.splash = 1f; tower.level = 3;
            tower.towerTargetPriority = "Backline";
            tower.towerProjectilesByLevel = new[] { 2, 3, 4 }; tower.towerSplitDamage = true;
            var stage = new StageSpec
            {
                id = "dense-tower-peak", seed = 20261203, startingHand = 26,
                pool = new List<CardSpec> { queen, tower }, battlefield = Config()
            };
            for (int i = 0; i < 26; i++) stage.deck.Add(tower.id);
            stage.waves.Add(new WaveSpec { spawnInterval = 0f,
                roster = new[] { new WaveEntry { id = "dense_enemy", count = 500 } } });
            var enemy = new EnemySpec { id = "dense_enemy", health = 1000000, damage = 0, speed = 0f,
                ranged = true, range = .01f, interval = 1000f };
            var session = new BattleSession(stage, new[] { enemy });
            bool progressed;
            do
            {
                progressed = false;
                for (int y = 0; y < BattleGrid.MaxSize; y++)
                    for (int x = 0; x < BattleGrid.MaxSize; x++)
                    {
                        var pos = new GridPos(x, y);
                        if (session.Build.Grid.CanUnlock(pos)) progressed |= session.Build.Grid.Unlock(pos);
                    }
            } while (progressed);
            if (session.Play(queen.id, new GridPos(2, 2)) != ActionResult.Ok)
                throw new InvalidOperationException("Dense fixture queen placement failed.");
            for (int y = 0; y < BattleGrid.MaxSize; y++)
                for (int x = 0; x < BattleGrid.MaxSize; x++)
                {
                    if (x == 2 && y == 2) continue;
                    if (session.Play(tower.id, new GridPos(x, y)) != ActionResult.Ok)
                        throw new InvalidOperationException("Dense fixture tower placement failed.");
                }
            if (!session.InCombat || session.Combat.Towers.Count != 24)
                throw new InvalidOperationException("Dense fixture must auto-start with all 24 compiled emitters.");
            session.Step();
            int index = 0;
            foreach (Unit2D unit in session.Combat.Units)
                if (unit.Side == BattleSide.Enemy)
                {
                    unit.X = 44f + index * .0001f;
                    unit.Y = (index++ % 25) * .0001f;
                }
            if (index != 500) throw new InvalidOperationException("Dense fixture must contain 500 live enemies.");
            foreach (TowerEmitter emitter in session.Combat.Towers) emitter.Cooldown = 0f;
            // Reset fixture history only; capacity comes from the real compiler/session
            // preparation. The measured step retains its complete 48k-event volley.
            ((List<BattleEvent>)session.Combat.Events).Clear();
            session.CaptureViewState();
            return session;
        }

        private static void CheckDenseTowerPeak()
        {
            for (int warmup = 0; warmup < 4; warmup++) Measure(DenseTowerFixture(), 1);
            BattleSession session = DenseTowerFixture();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            AllocationSample sample = Measure(session, 1);
            PeakAllocatedBytes = sample.Bytes;
            PeakMilliseconds = sample.Milliseconds;
            PeakDamageEvents = Count(session.Combat, "DamageDealt");
            Check(session.Combat.Towers.Count == 24 && Count(session.Combat, "OffscreenTowerFired") == 96 &&
                PeakDamageEvents == 48000 && session.Combat.EnemyDeaths == 0,
                "24 four-arrow towers must actually execute 96 local impacts over 500 clustered living enemies");
            Check(sample.Bytes == 0,
                "the real preparation path must reserve enough space for a dense 48k-damage-event Step+Capture peak");
            Check(sample.Milliseconds < 1000.0 / 30.0,
                "the complete dense tower volley must fit the 30Hz step budget; no slow samples are filtered or retried");
        }
    }
}
