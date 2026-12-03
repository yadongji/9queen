using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenGreedCombatChecks
    {
        private static int assertions;
        public static long MarkedChainAllocatedBytes { get; private set; }
        public static long DenseChainAllocatedBytes { get; private set; }
        public static double DenseChainMilliseconds { get; private set; }
        public static int DenseChainKills { get; private set; }
        public static long DenseDualExplosionAllocatedBytes { get; private set; }
        public static double DenseDualExplosionMilliseconds { get; private set; }
        public static long DenseChainStepBytes { get; private set; }
        public static long DenseChainViewBytes { get; private set; }
        public static long AllocationCounterControlBytes { get; private set; }

        public static int Run()
        {
            assertions = 0;
            CheckSweep();
            CheckCampCapAndKnockback();
            CheckGlobalGoldCap();
            CheckMarks();
            CheckDenseMarkedCascade();
            CheckBell();
            CheckGoldenPrincesses();
            CheckEliteCleave();
            return assertions;
        }

        private static void Check(bool value, string detail)
        {
            assertions++;
            if (!value) throw new InvalidOperationException("Greed combat regression: " + detail);
        }
        private static bool Near(float a, float b, float error = .002f) => Math.Abs(a - b) <= error;
        private static Battlefield2DConfig Config() => new Battlefield2DConfig
        {
            fieldWidth = 48f, princessMinX = 0f, princessMaxX = 45f, separationRadius = 0f,
            battleGoldCap = 40, reinforceInterval = .1f, reinforceBatchSize = 10
        };
        private static Battle2D Battle(Battlefield2DConfig config = null)
        {
            var battle = new Battle2D(config ?? Config());
            battle.AddPrincess(0f, 1000000);
            Enemy(battle, 47f, 13f, 1000000);
            return battle;
        }
        private static Unit2D Enemy(Battle2D battle, float x, float y, int hp, int killGold = 0)
        {
            return battle.AddUnit(new Unit2D
            {
                CardId = "check_enemy", Side = BattleSide.Enemy, X = x, Y = y,
                Hp = hp, MaxHp = hp, Damage = 0, Range = .1f, Speed = 0f, Interval = 1000f, KillGold = killGold
            });
        }
        private static Unit2D Fighter(Battle2D battle, CardSpec card, float x = 10f, int level = 1,
            GridPos? source = null)
        {
            var state = UnitState.Default;
            state.Card = card; state.CardId = card.id; state.Level = level; state.Side = BattleSide.Player;
            state.X = x; state.Y = 0f; state.Hp = state.MaxHp = card.health;
            state.Damage = card.damage; state.Range = card.range; state.Speed = card.speed;
            state.Interval = BattleCompiler.AtLevel(card.intervalByLevel, level, card.interval);
            state.SourcePos = source;
            state.InnateKillGoldChance = BattleCompiler.AtLevel(card.killGoldChanceByLevel, level, 0f);
            state.InnateKillGoldCap = BattleCompiler.AtLevel(card.killGoldCapByLevel, level, 0);
            state.MarkVulnerability = BattleCompiler.AtLevel(card.vulnerabilityByLevel, level, 0f);
            state.MarkDeathDamage = BattleCompiler.AtLevel(card.markedDeathDamageByLevel, level, 0);
            var unit = new Unit2D();
            unit.Data = state;
            return battle.AddUnit(unit);
        }
        private static int EventCount(Battle2D battle, string kind)
        {
            int count = 0;
            foreach (BattleEvent e in battle.Events) if (e.Kind == kind) count++;
            return count;
        }

        private static void CheckSweep()
        {
            var card = new CardSpec
            {
                id = "greed_princess", health = 135, damage = 16, range = 2.1f, interval = 3.5f,
                sweepRadius = 2.1f, sweepKnockback = 1.8f, sweepGoldByLevel = new[] { 2, 3, 4 },
                sweepGoldMax = 6, sweepExtraGoldEvery = 5, sweepBattleGoldCap = 24
            };
            var battle = Battle();
            Unit2D fighter = Fighter(battle, card);
            var enemies = new List<Unit2D>();
            for (int i = 0; i < 20; i++) enemies.Add(Enemy(battle, 11f + i * .003f, (i % 3 - 1) * .05f, 100000));
            battle.PrepareWaveCapacity();
            battle.Step(Battle2D.TickSeconds);
            Check(battle.GoldEarned == 6 && battle.SweepGoldEarned == 6, "20 knocked enemies must produce the single-sweep maximum of 6G");
            Check(enemies[0].X > 12.7f, "golden club must strongly knock enemies back");
            foreach (Unit2D enemy in enemies) { enemy.X = 11f; enemy.Y = 0f; }
            card.sweepKnockback = 0f;
            fighter.Level = 3;
            int cursor = battle.Events.Count, priorAttack = 1, intervals = 0;
            for (int tick = 0; tick < 850; tick++)
            {
                battle.Step(Battle2D.TickSeconds);
                for (; cursor < battle.Events.Count; cursor++)
                {
                    BattleEvent e = battle.Events[cursor];
                    if (e.Kind != "GoldSweep") continue;
                    Check(e.Amount <= 6, "no sweep may exceed 6G");
                    int gap = battle.TickCount - priorAttack;
                    Check(gap >= 105 && gap <= 106, "sweeps must retain the 3.5 second cadence");
                    priorAttack = battle.TickCount; intervals++;
                }
            }
            Check(intervals >= 6 && battle.SweepGoldEarned == 24 && battle.GoldEarned == 24,
                "the main princess and golden copies share a 24G effect budget per battle");
            Check(BattleCompiler.AtLevel(card.sweepGoldByLevel, 1, 0) == 2 &&
                BattleCompiler.AtLevel(card.sweepGoldByLevel, 2, 0) == 3 &&
                BattleCompiler.AtLevel(card.sweepGoldByLevel, 3, 0) == 4, "sweep 2/3/4 growth");
            Unit2D copy = Fighter(battle, card, level: 3);
            copy.IsGoldenPrincess = true;
            battle.Step(Battle2D.TickSeconds);
            Check(battle.SweepGoldEarned == 24 && battle.GoldEarned == 24,
                "a newly arriving golden princess cannot open a fresh sweep-gold budget");
        }

        private static void CheckCampCapAndKnockback()
        {
            var card = new CardSpec { id = "gold_club_oni", health = 10000, damage = 10, range = 2f,
                interval = .1f, knockbackEveryAttacks = 3, attackKnockback = .35f,
                killGoldChanceByLevel = new[] { 1f, 1f, 1f }, killGoldCapByLevel = new[] { 8, 12, 16 } };
            var pos = new GridPos(2, 1);
            var battle = Battle();
            Fighter(battle, card, source: pos);
            Fighter(battle, card, source: pos);
            for (int i = 0; i < 24; i++) Enemy(battle, 11f + i * .002f, 0f, 1);
            battle.PrepareWaveCapacity();
            for (int i = 0; i < 120; i++) battle.Step(Battle2D.TickSeconds);
            Check(battle.EnemyDeaths == 24 && battle.CampKillGoldEarned(pos) == 8 && battle.GoldEarned == 8,
                "multiple soldiers from one camp share the exact 8G camp limit");
            battle = Battle();
            Fighter(battle, card, source: pos);
            Unit2D target = Enemy(battle, 11f, 0f, 10000);
            battle.PrepareWaveCapacity();
            while (battle.TotalSwings < 2) battle.Step(Battle2D.TickSeconds);
            Check(Near(target.X, 11f), "first and second club attacks must not knock back");
            while (battle.TotalSwings < 3) battle.Step(Battle2D.TickSeconds);
            Check(target.X > 11.3f, "each third club attack must knock back");
        }

        private static void CheckGlobalGoldCap()
        {
            var battle = Battle();
            var card = new CardSpec { id = "old_extra_gold", health = 10000, damage = 100, range = 2f,
                interval = .1f, extraGoldPerKill = 3 };
            Unit2D killer = Fighter(battle, card);
            killer.GoldDropAmount = 2; killer.GoldDropChance = 1f;
            for (int i = 0; i < 20; i++) Enemy(battle, 11f, 0f, 1, killGold: 3);
            battle.PrepareWaveCapacity();
            for (int tick = 0; tick < 120; tick++) battle.Step(Battle2D.TickSeconds);
            int sum = 0; foreach (BattleEvent e in battle.Events) if (e.Kind == "GoldEarned") sum += e.Amount;
            Check(battle.EnemyDeaths == 20 && battle.GoldEarned == 40 && sum == 40,
                "enemy drops, original bonus gold and enchantment drops all obey the shared global cap");
        }

        private static Battle2D MarkChainFixture(out Unit2D survivor, out Unit2D first, out Unit2D second)
        {
            var battle = Battle();
            var card = new CardSpec { id = "curse_gold_miko", health = 100, damage = 4, range = 2.9f,
                interval = 1f, vulnerabilityByLevel = new[] { .25f, .35f, .5f },
                markedDeathDamageByLevel = new[] { 10, 16, 24 }, markedDeathRadius = 1.25f,
                markedDeathGoldChance = 1f, markedDeathGoldCap = 8 };
            Unit2D miko = Fighter(battle, card, source: new GridPos(1, 1));
            first = Enemy(battle, 11f, 0f, 5);
            second = Enemy(battle, 11.2f, 0f, 10);
            second.Data.Vulnerability = .25f; second.Data.MarkedDeathDamage = 10; second.Data.MarkSourceId = miko.Id;
            survivor = Enemy(battle, 11.4f, 0f, 50);
            battle.PrepareWaveCapacity();
            return battle;
        }
        private static void CheckMarks()
        {
            var warm = MarkChainFixture(out _, out _, out _);
            warm.Step(Battle2D.TickSeconds); _ = warm.EntitySpan.Length;
            var battle = MarkChainFixture(out Unit2D survivor, out Unit2D first, out Unit2D second);
            long before = GC.GetAllocatedBytesForCurrentThread();
            battle.Step(Battle2D.TickSeconds); _ = battle.EntitySpan.Length;
            MarkedChainAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(!first.Alive && !second.Alive && survivor.Hp == 30,
                "25% vulnerability must turn 4 into 5 damage, and two marked deaths must chain exactly two 10-damage explosions");
            Check(EventCount(battle, "MarkedDeathExplosion") == 2 && battle.GoldEarned == 2,
                "each marked death must explode and redeem its drop only once");
            Check(MarkedChainAllocatedBytes == 0, "marked death chains and continuous view export must allocate zero bytes after warm-up");
            var card = new CardSpec { id = "curse_gold_miko", health = 100, damage = 100, range = 2.9f,
                interval = .1f, vulnerabilityByLevel = new[] { .25f, .35f, .5f },
                markedDeathDamageByLevel = new[] { 10, 16, 24 }, markedDeathRadius = 0f,
                markedDeathGoldChance = 1f, markedDeathGoldCap = 8 };
            battle = Battle();
            var pos = new GridPos(1, 1);
            Fighter(battle, card, source: pos); Fighter(battle, card, source: pos);
            for (int i = 0; i < 20; i++) Enemy(battle, 11f, 0f, 1);
            battle.PrepareWaveCapacity();
            for (int i = 0; i < 100; i++) battle.Step(Battle2D.TickSeconds);
            Check(battle.CampMarkedGoldEarned(pos) == 8 && battle.GoldEarned == 8,
                "miko marks share one bounded camp drop budget");
            Check(Near(BattleCompiler.AtLevel(card.vulnerabilityByLevel, 2, 0f), .35f) &&
                Near(BattleCompiler.AtLevel(card.vulnerabilityByLevel, 3, 0f), .5f) &&
                BattleCompiler.AtLevel(card.markedDeathDamageByLevel, 2, 0) == 16 &&
                BattleCompiler.AtLevel(card.markedDeathDamageByLevel, 3, 0) == 24, "miko 25/35/50% and 10/16/24 growth");
        }

        private static BattleSession DenseMarkedSession(bool killExplosion = false)
        {
            var config = Config();
            var princess = new CardSpec { id = "greed_princess", type = CardType.Princess,
                health = 1000000, damage = 0, range = .1f };
            var miko = new CardSpec { id = "curse_gold_miko", type = CardType.Troop,
                health = 16, damage = 4, range = 3.4f, interval = 1.1f, baseUnitCount = 5,
                formationBand = "Back", vulnerabilityByLevel = new[] { .25f },
                markedDeathDamageByLevel = new[] { 10 }, markedDeathRadius = 1.25f,
                markedDeathGoldChance = .25f, markedDeathGoldCap = 8 };
            var enemy = new EnemySpec { id = "cascade_enemy", health = 1000000, damage = 0,
                speed = .2f, range = .1f };
            var stage = new StageSpec { startingHand = 4, startGold = 20, handKeepLimit = 2,
                battlefield = config, pool = new List<CardSpec> { princess, miko },
                cardCatalog = new List<CardSpec> { princess, miko },
                deck = new List<string> { miko.id, miko.id, miko.id, miko.id },
                waves = new List<WaveSpec> { new WaveSpec { spawnInterval = 0f,
                    roster = new[] { new WaveEntry { id = enemy.id, count = 500 } } } } };
            var session = new BattleSession(stage, new[] { enemy }, config);
            if (session.Play(princess.id, new GridPos(1, 2)) != ActionResult.Ok ||
                session.Play(miko.id, new GridPos(2, 2)) != ActionResult.Ok ||
                session.Sell(0) != ActionResult.Ok || !session.InCombat)
                throw new InvalidOperationException("The dense cascade fixture must enter through normal BattleSession actions.");
            session.Step(); // The real compiler has already prepared all future enemy actors and AOE work.
            Unit2D source = null;
            int enemyIndex = 0;
            foreach (Unit2D unit in session.Combat.Units)
            {
                if (unit.CardId == miko.id)
                {
                    if (source == null) { source = unit; unit.X = 10f; unit.Y = 0f; unit.Speed = 0f; unit.Cooldown = 0f; }
                    else unit.Hp = 0;
                }
                else if (unit.IsPrincess) unit.X = 0f;
            }
            if (source == null) throw new InvalidOperationException("Missing compiled miko source.");
            if (killExplosion)
            {
                source.ExplosionDamage = 10;
                source.ExplosionRadiusX = source.ExplosionRadiusY = 1.25f;
            }
            // This is a reachable marked-enemy state, compressed into a single hot cell to
            // exercise the worst cascade without spending hundreds of attacks setting it up.
            foreach (Unit2D unit in session.Combat.Units)
            {
                if (unit.Side != BattleSide.Enemy) continue;
                if (enemyIndex++ == 499) { unit.X = 47f; unit.Y = 13f; continue; }
                unit.X = 11f; unit.Y = 0f; unit.Hp = 1; unit.Speed = 0f; unit.Damage = 0;
                unit.Data.Vulnerability = .25f;
                unit.Data.MarkedDeathDamage = 10;
                unit.Data.MarkSourceId = source.Id;
            }
            return session;
        }

        private readonly struct CascadeSample
        {
            public readonly long Bytes;
            public readonly long StepBytes;
            public readonly long ViewBytes;
            public readonly double Milliseconds;
            public CascadeSample(long bytes, long stepBytes, long viewBytes, double milliseconds)
            { Bytes = bytes; StepBytes = stepBytes; ViewBytes = viewBytes; Milliseconds = milliseconds; }
        }

        private static int diagnosticGen0;
        private static int diagnosticGen1;
        private static int diagnosticGen2;

        // Warm and measured fixtures must execute this exact call site, including the
        // allocation/timer intrinsics and the session view path. NoInlining prevents a
        // different JIT expansion at the warm-up and measurement sites.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CascadeSample MeasureCascade(BattleSession session)
        {
            // Fixtures allocate large queues on the LOH. Drain setup collections before
            // the counter starts; an in-flight background GC can retire a thread's
            // allocation context during the sample even when game code allocates nothing.
            // This never filters a result: one fresh session is measured once and any
            // non-zero allocation in Step or its continuous view still fails below.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
            GC.WaitForPendingFinalizers();
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            session.Step();
            long afterStep = GC.GetAllocatedBytesForCurrentThread();
            _ = session.CaptureViewState().EntitySpan.Length;
            long elapsed = Stopwatch.GetTimestamp() - start;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            diagnosticGen0 = GC.CollectionCount(0) - g0;
            diagnosticGen1 = GC.CollectionCount(1) - g1;
            diagnosticGen2 = GC.CollectionCount(2) - g2;
            return new CascadeSample(bytes, afterStep - before, bytes - (afterStep - before),
                elapsed * 1000.0 / Stopwatch.Frequency);
        }

        private static void CheckDenseMarkedCascade()
        {
            for (int i = 0; i < 4; i++) _ = MeasureCascade(DenseMarkedSession());
            BattleSession measured = DenseMarkedSession();
            CascadeSample sample = MeasureCascade(measured);
            DenseChainAllocatedBytes = sample.Bytes;
            DenseChainMilliseconds = sample.Milliseconds;
            DenseChainKills = measured.Combat.EnemyDeaths;
            Check(DenseChainKills == 499 && EventCount(measured.Combat, "MarkedDeathExplosion") == 499,
                "a real prepared BattleSession must resolve all 499 marked deaths without dropping their explosions");
            Check(DenseChainAllocatedBytes == 0, "the worst 499-enemy chain and continuous session view must allocate 0B after preparation; bytes=" +
                sample.Bytes + ", step=" + sample.StepBytes + ", view=" + sample.ViewBytes + ", GC=" +
                diagnosticGen0 + "/" + diagnosticGen1 + "/" + diagnosticGen2);
            Check(DenseChainMilliseconds < 1000.0 / 30.0,
                "the 499-enemy cascade tick must stay within the 30Hz frame budget on the validation host");
            Check(measured.Combat.GoldEarned <= 8 && measured.Combat.GoldEarned == measured.Build.TotalGoldEarned - 10,
                "dense cascade money must stay within its one-camp drop cap and match the build ledger (excluding the sold card)");
            for (int i = 0; i < 4; i++) _ = MeasureCascade(DenseMarkedSession(killExplosion: true));
            measured = DenseMarkedSession(killExplosion: true);
            sample = MeasureCascade(measured);
            DenseChainStepBytes = sample.StepBytes;
            DenseChainViewBytes = sample.ViewBytes;
            DenseDualExplosionAllocatedBytes = sample.Bytes;
            DenseDualExplosionMilliseconds = sample.Milliseconds;
            Check(measured.Combat.EnemyDeaths == 499 && EventCount(measured.Combat, "MarkedDeathExplosion") == 499 &&
                EventCount(measured.Combat, "KillExplosion") == 499,
                "simultaneous marked-death and ordinary kill explosions must preserve every distinct event and its attribution");
            Check(DenseDualExplosionAllocatedBytes == 0 && DenseDualExplosionMilliseconds < 1000.0 / 30.0,
                "the dual-AOE worst case must retain 0B allocation and the 30Hz frame budget; step=" + sample.StepBytes +
                ", view=" + sample.ViewBytes + ", ms=" + sample.Milliseconds);
            // Negative control: an actual battle callback allocation must remain visible
            // after setup collection, proving the benchmark does not suppress allocations.
            BattleSession control = DenseMarkedSession();
            int allocatedCallbacks = 0;
            control.Combat.OnGoldEarned += amount =>
            {
                allocatedCallbacks++;
                GC.KeepAlive(new byte[17]);
            };
            sample = MeasureCascade(control);
            AllocationCounterControlBytes = sample.Bytes;
            Check(allocatedCallbacks > 0 && sample.Bytes >= allocatedCallbacks * 40L,
                "the allocation counter must detect deliberately allocating battle callbacks in the exact measured game path");
        }
        private static void CheckBell()
        {
            var princess = new CardSpec { id = "greed_princess", type = CardType.Princess, health = 135, damage = 0, range = .1f };
            var bell = new CardSpec { id = "daikokuten_bell", type = CardType.Tower, health = 40, damage = 8,
                range = 10f, interval = 6f, intervalByLevel = new[] { 6f, 5f, 4f }, splash = 2f,
                stunDuration = 1.0f, spentDamageFactor = .15f, globalTargeting = true };
            var stage = new StageSpec { startGold = 100, startingHand = 5, rerollBaseCost = 20,
                pool = new List<CardSpec> { princess, bell }, cardCatalog = new List<CardSpec> { princess, bell } };
            var sim = new BattleSim(stage);
            Check(sim.RerollHand() == ActionResult.Ok && sim.TotalGoldSpent == 20, "bell fixture requires an actual tracked 20G expenditure");
            sim.Grid.Place(new GridPos(2, 2), princess);
            GridCell cell = sim.Grid.Place(new GridPos(1, 2), bell);
            for (int level = 1; level <= 3; level++)
            {
                cell.level = level;
                var config = Config(); config.princessStartX = 4f;
                var battle = BattleCompiler.FromBoard(sim.Grid, stage, config, null, null, sim);
                Check(battle.Towers.Count == 1 && battle.Towers[0].GlobalTargeting && battle.Towers[0].Damage == 11 &&
                    Near(battle.Towers[0].Interval, 7f - level), "bell damage must equal 8 + .15*spent and intervals must be 6/5/4");
                Unit2D target = Enemy(battle, 1f, 0f, 10000);
                target.Speed = 1f;
                battle.PrepareWaveCapacity();
                battle.Step(Battle2D.TickSeconds);
                Check(target.Hp == 9989 && Near(target.StunRemaining, 1.0f), "bell must apply exact full damage and 1.0 second stun");
                for (int i = 0; i < 28; i++) battle.Step(Battle2D.TickSeconds);
                Check(Near(target.X, 1f) && target.StunRemaining > Battle2D.TickSeconds,
                    "stunned enemies must remain still before the one-second duration expires");
                for (int i = 0; i < 3; i++) battle.Step(Battle2D.TickSeconds);
                Check(target.StunRemaining == 0f && EventCount(battle, "UnitStunned") == 1,
                    "stun must expire without a permanent lockdown or premature bell repeat");
                Check(!Near(target.X, 1f), "enemy movement must resume after the stun expires");
                while (battle.TickCount < 200 && EventCount(battle, "UnitStunned") < 2) battle.Step(Battle2D.TickSeconds);
                int expectedTick = (7 - level) * 30 + 1;
                Check(Math.Abs(battle.TickCount - expectedTick) <= 1 && EventCount(battle, "UnitStunned") == 2,
                    "the bell must actually repeat at its configured 6/5/4 second cadence");
            }
            // The bell remains a local explosion at a selected remote target.
            // Conventional towers now share the same global target reach.
            var crossRow = new Battle2D(Config());
            crossRow.AddPrincess(0f, 1000000);
            var sourceState = UnitState.Default;
            sourceState.CardId = bell.id; sourceState.Card = bell;
            sourceState.Hp = sourceState.MaxHp = 40;
            sourceState.IsTower = true;
            var global = new TowerEmitter { CardId = bell.id, X = 0f, OriginY = 5.5f,
                Range = 60f, Interval = 6f, Damage = 8, SplashX = 2.25f, SplashY = 2.25f, GlobalTargeting = true };
            crossRow.AddTowerEmitter(global, sourceState);
            Unit2D remote = Enemy(crossRow, 25f, -5.5f, 10000);
            Unit2D nearRemote = Enemy(crossRow, 25.5f, -5.5f, 10000);
            Unit2D farFromRemote = Enemy(crossRow, 25f, 5.5f, 10000);
            crossRow.PrepareWaveCapacity(); crossRow.Step(Battle2D.TickSeconds);
            Check(remote.Hp == 9992 && nearRemote.Hp == 9992 && Near(remote.StunRemaining, 1.0f) &&
                farFromRemote.Hp == 10000 && farFromRemote.StunRemaining == 0f,
                "global bell must select the distant other-row front and affect only its local AOE");
            var ordinary = new Battle2D(Config()); ordinary.AddPrincess(0f, 1000000);
            ordinary.AddTowerEmitter(new TowerEmitter { X = 0f, OriginY = 5.5f, Range = 60f, Damage = 8, Interval = 6f });
            Unit2D blockedRow = Enemy(ordinary, 25f, -5.5f, 10000);
            ordinary.PrepareWaveCapacity(); ordinary.Step(Battle2D.TickSeconds);
            Check(blockedRow.Hp == 9992, "ordinary towers must support an enemy in a different row");
            ordinary = new Battle2D(Config()); ordinary.AddPrincess(0f, 1000000);
            ordinary.AddTowerEmitter(new TowerEmitter { X = 0f, OriginY = -5.5f, Range = 10f, Damage = 8, Interval = 6f });
            Unit2D blockedRange = Enemy(ordinary, 25f, -5.5f, 10000);
            ordinary.PrepareWaveCapacity(); ordinary.Step(Battle2D.TickSeconds);
            Check(blockedRange.Hp == 9992, "ordinary towers must support an enemy beyond their legacy X range");
        }

        private static void CheckGoldenPrincesses()
        {
            var config = Config();
            Check(Near(config.goldenPrincessStatFraction, .6f), "golden inheritance must default to 60 percent");
            var baseBattle = Battle(config);
            baseBattle.Princess.CardId = "greed_princess";
            baseBattle.Princess.Hp = baseBattle.Princess.MaxHp = 135;
            baseBattle.Princess.Damage = 16;
            baseBattle.DeployGoldenPrincesses(baseBattle.Princess.Data, 1);
            Unit2D baseGolden = null;
            foreach (Unit2D u in baseBattle.Units) if (u.IsGoldenPrincess) { baseGolden = u; break; }
            Check(baseGolden != null && baseGolden.Hp == 81 && baseGolden.MaxHp == 81 && baseGolden.Damage == 9,
                "a bare 135HP/16ATK princess must summon an 81HP/9ATK golden copy with floor rounding");
            var configured = Config(); configured.goldenPrincessStatFraction = .5f;
            var configuredBattle = Battle(configured);
            configuredBattle.Princess.CardId = "greed_princess";
            configuredBattle.Princess.Hp = configuredBattle.Princess.MaxHp = 135;
            configuredBattle.Princess.Damage = 16;
            configuredBattle.DeployGoldenPrincesses(configuredBattle.Princess.Data, 1);
            Unit2D configuredGolden = null;
            foreach (Unit2D u in configuredBattle.Units) if (u.IsGoldenPrincess) { configuredGolden = u; break; }
            Check(configuredGolden != null && configuredGolden.Hp == 67 && configuredGolden.MaxHp == 67 &&
                configuredGolden.Damage == 8, "golden inheritance must read the configured ratio instead of a hardcoded 60 percent");
            var woundedBattle = Battle(Config());
            woundedBattle.Princess.Hp = 1; woundedBattle.Princess.MaxHp = 135; woundedBattle.Princess.Damage = 1;
            woundedBattle.DeployGoldenPrincesses(woundedBattle.Princess.Data, 1);
            Unit2D woundedGolden = null;
            foreach (Unit2D u in woundedBattle.Units) if (u.IsGoldenPrincess) { woundedGolden = u; break; }
            Check(woundedGolden != null && woundedGolden.Hp == 1 && woundedGolden.MaxHp == 81 && woundedGolden.Damage == 0,
                "the existing living-entity minimum remains one HP while fractional attack correctly floors to zero");
            var battle = Battle(config);
            Unit2D princess = battle.Princess;
            princess.CardId = "greed_princess"; princess.Card = new CardSpec { id = "greed_princess" };
            princess.X = 2f; princess.Hp = 83; princess.MaxHp = 201; princess.Damage = 41;
            battle.DeployGoldenPrincesses(princess.Data, 2);
            battle.PrepareWaveCapacity();
            Unit2D golden = null;
            foreach (Unit2D u in battle.Units) if (u.IsGoldenPrincess) { golden = u; break; }
            Check(golden != null && golden.Hp == 49 && golden.MaxHp == 120 && golden.Damage == 24 && Near(golden.VisualScale, 1.5f),
                "golden copies must floor 60% of odd current HP, max HP and attack while retaining 1.5x visual scale");
            Check(!golden.IsPrincess && battle.GoldenPrincessSpawned == 2, "golden copies are autonomous secondary heroes");
            bool exported = false;
            foreach (EntityFrame f in battle.EntitySpan) if ((f.Flags & EntityFrameFlags.GoldenPrincess) != 0)
                exported |= Near(f.VisualScale, 1.5f) && (f.Flags & EntityFrameFlags.Princess) == 0;
            Check(exported, "continuous instance frames expose golden identity and scale without marking the main princess");
            float start = golden.X;
            battle.SetPrincessCommand(PrincessCommand.Retreat);
            battle.Step(Battle2D.TickSeconds);
            Check(princess.X < 2f && golden.X > start, "retreat only controls the main princess while golden allies continue advancing");
            golden.Hp = 0;
            battle.Step(Battle2D.TickSeconds);
            Check(!battle.IsOver && princess.Alive, "a golden copy's death must not end the battle");

            config = Config(); config.maxActiveFriendlyUnits = 500;
            battle = Battle(config);
            for (int i = 0; i < 500; i++) Fighter(battle, new CardSpec { id = "cap_guard", health = 1, range = .1f }, x: 2f);
            battle.DeployGoldenPrincesses(battle.Princess.Data, 10);
            Check(battle.GoldenPrincessSpawned == 0 && battle.ArmyStrength.FriendlyReserveUnits == 10 &&
                battle.ArmyStrength.FriendlyActiveUnits == 501, "golden copies must reserve when the existing 500-soldier guard is occupied (main princess separate)");
            int dead = 0;
            foreach (Unit2D u in battle.Units) if (u.Side == BattleSide.Player && !u.IsPrincess && dead++ < 10) u.Hp = 0;
            battle.PrepareWaveCapacity();
            for (int i = 0; i < 4; i++) battle.Step(Battle2D.TickSeconds);
            Check(battle.GoldenPrincessSpawned == 10 && battle.ArmyStrength.FriendlyActiveUnits == 501 &&
                battle.ArmyStrength.FriendlyReserveUnits == 0, "golden reserves fill released slots without exceeding the existing global soldier guard");
        }

        private static void CheckEliteCleave()
        {
            var config = Config(); config.fieldWidth = 3f; config.princessStartX = 0f;
            var enemy = new EnemySpec { id = "giant_elite", health = 145, damage = 16, speed = 0f, range = 3f,
                cleaveRadius = 2f, cleaveMaxTargets = 3, cleaveDamageMultiplier = 1f };
            var wave = new WaveSpec { spawnInterval = 0f, roster = new[] { new WaveEntry { id = enemy.id, count = 1 } } };
            var battle = new Battle2D(config, wave, new List<EnemySpec> { enemy });
            battle.AddPrincess(0f, 1000000);
            var guard = new CardSpec { id = "check_guard", health = 100, damage = 0, range = .1f };
            Unit2D a = Fighter(battle, guard, x: 1f), b = Fighter(battle, guard, x: 1.2f), c = Fighter(battle, guard, x: 1.4f);
            battle.PrepareWaveCapacity();
            battle.Step(Battle2D.TickSeconds);
            int damaged = (a.Hp < 100 ? 1 : 0) + (b.Hp < 100 ? 1 : 0) + (c.Hp < 100 ? 1 : 0);
            Check(damaged >= 2, "enemy giant cleave must hit multiple nearby frontliners");
        }
    }
}
