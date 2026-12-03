using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenTowerResonanceCombatChecks
    {
        private static int assertions;
        public static long AllocatedBytes { get; private set; }
        public static int MeasuredSpellCasts { get; private set; }
        public static double SimulatedMilliseconds { get; private set; }
        public static int Run()
        {
            assertions = 0;
            CheckChainBurst(); CheckOneQueuePerCamp(); CheckIndependentCamps();
            CheckWipedCamp(); CheckDelayedCamp(); CheckNoTargetBacklog(); CheckAllocation();
            return assertions;
        }
        private static void Check(bool condition, string message)
        {
            assertions++;
            if (!condition) throw new InvalidOperationException("Tower resonance combat: " + message);
        }
        private static Battlefield2DConfig Config() => new Battlefield2DConfig
        {
            fieldWidth = 48f, princessStartX = 0f, princessMinX = 0f, princessMaxX = 46f,
            frontX = 5f, midX = 4f, backX = 3f, separationRadius = 0f,
            reinforceInterval = .1f, enemyApproachSpeedMult = 0f
        };
        private static CardSpec Queen() => new CardSpec
        {
            id = "tower_princess", faction = "tower", type = CardType.Princess,
            health = 1000000, damage = 0, range = .01f, interval = 1000f,
            inscriptionInterval = .25f
        };
        private static CardSpec Djinn() => new CardSpec
        {
            id = "djinn_attendant", faction = "tower", type = CardType.Troop,
            health = 1000000, damage = 0, range = .01f, interval = 1000f,
            baseUnitCount = 5, inscriptionInterval = .25f
        };
        private static CardSpec Spell(string effect = "tower_chain_burst") => new CardSpec
        {
            id = "test_" + effect, faction = "tower", type = CardType.Tome,
            effect = effect, isTemporarySpell = true,
            damage = effect == "tower_chain_burst" ? 8 : 10,
            effectPower = effect == "tower_chain_burst" ? 6f : effect == "tower_mana" ? .1f : 10f,
            effectCount = effect == "tower_chain_burst" ? 3 : 4,
            splash = 2.5f, effectInterval = 4f, secondaryPower = .6f
        };
        private static Unit2D Enemy(Battle2D battle, float x, float y, int hp = 1000000) =>
            battle.AddUnit(new Unit2D { CardId = "resonance_enemy", Side = BattleSide.Enemy,
                X = x, Y = y, Hp = hp, MaxHp = hp, Damage = 0, Speed = 0f, Range = .01f, Interval = 1000f });
        private static void Steps(Battle2D battle, int ticks)
        {
            for (int i = 0; i < ticks; i++) battle.Step(Battle2D.TickSeconds);
        }
        private static Battle2D CampBattle(int soldiers, int spellCount, out BattleGrid grid,
            out StageSpec stage, Battlefield2DConfig config = null, bool addEnemy = true)
        {
            var queen = Queen(); var djinn = Djinn(); var spell = Spell("tower_thunder");
            stage = new StageSpec { pool = new List<CardSpec> { queen, djinn, spell } };
            grid = new BattleGrid(); grid.Place(new GridPos(2, 2), queen);
            GridCell camp = grid.Place(new GridPos(1, 1), djinn); camp.actualUnitCount = soldiers;
            for (int i = 0; i < spellCount; i++) camp.inscribedSpells.Add(spell.id);
            Battle2D battle = BattleCompiler.FromBoard(grid, stage, config ?? Config());
            battle.Princess.Speed = 0f;
            foreach (Unit2D unit in battle.Units) unit.Speed = 0f;
            if (addEnemy) Enemy(battle, 47f, 13f);
            battle.PrepareWaveCapacity();
            return battle;
        }
        private static void CheckChainBurst()
        {
            var battle = new Battle2D(Config()); battle.AddPrincess(0f, 1000000).Damage = 0;
            Unit2D primary = Enemy(battle, 20f, 10f, 1000);
            Unit2D a = Enemy(battle, 20.5f, 10f, 1000), b = Enemy(battle, 21f, 10f, 1000),
                c = Enemy(battle, 22f, 10f, 1000), fourth = Enemy(battle, 22.4f, 10f, 1000),
                relayOnly = Enemy(battle, 23f, 10f, 1000), otherRow = Enemy(battle, 30f, -12f, 1000);
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds); battle.ClearEvents();
            Check(battle.CastTowerSpell(Spell(), battle.Princess.Id), "global chain burst must find the frontmost enemy in any row");
            Check(primary.Hp == 992 && a.Hp == 994 && b.Hp == 994 && c.Hp == 994,
                "chain burst deals 8 to its main target and 6 to exactly three nearest extras");
            Check(fourth.Hp == 1000 && relayOnly.Hp == 1000 && otherRow.Hp == 1000,
                "chain burst is capped at three extras and never relays beyond the original 2.5 radius");
            int chains = 0;
            foreach (BattleEvent e in battle.Events)
                if (e.Kind == "ChainLightning") { chains++; Check(e.SourceId == primary.Id && e.Amount == 6, "all lightning segments originate at the first impact"); }
            Check(chains == 3, "chain burst reuses exactly three ChainLightning impact events");
        }
        private static void CheckOneQueuePerCamp()
        {
            foreach (int count in new[] { 5, 20 })
            {
                Battle2D battle = CampBattle(count, 3, out BattleGrid grid, out StageSpec stage);
                Check(battle.DjinnInscriptionCasterCount == 1, "5/20 soldiers compile only one chant caster for their source cell");
                Steps(battle, 7); Check(battle.DjinnInscribedSpellsReleased == 0, "a camp cannot chant before its first 0.25-second interval");
                Steps(battle, 1); Check(battle.DjinnInscribedSpellsReleased == 1, "first camp chant is independent of soldier count");
                Steps(battle, 22);
                Check(battle.DjinnInscribedSpellsReleased == 3 && battle.InscribedSpellsReleased == 3 &&
                    battle.PrincessInscribedSpellsReleased == 0 && battle.PendingInscribedSpells == 0,
                    "one camp releases its three stored spells once, with consistent total/source diagnostics");
                Steps(battle, 90); Check(battle.DjinnInscribedSpellsReleased == 3, "a finite camp queue never restarts after five seconds");
                Check(grid.At(new GridPos(1, 1)).inscribedSpells.Count == 3, "battle cursors do not consume permanent inscriptions");
            }
        }
        private static void CheckIndependentCamps()
        {
            Battle2D initial = CampBattle(5, 2, out BattleGrid grid, out StageSpec stage);
            CardSpec djinn = stage.FindCard("djinn_attendant"), spell = stage.FindCard("test_tower_thunder");
            GridCell other = grid.Place(new GridPos(3, 1), djinn); other.actualUnitCount = 20;
            other.inscribedSpells.Add(spell.id); other.inscribedSpells.Add(spell.id);
            grid.At(new GridPos(2, 2)).inscribedSpells.Add(spell.id);
            Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config()); Enemy(battle, 47f, 13f);
            foreach (Unit2D unit in battle.Units) unit.Speed = 0f;
            battle.PrepareWaveCapacity(); Steps(battle, 8);
            Check(battle.DjinnInscriptionCasterCount == 2 && battle.DjinnInscribedSpellsReleased == 2 &&
                battle.PrincessInscribedSpellsReleased == 1 && battle.InscribedSpellsReleased == 3,
                "two camps and the princess each own an independent chant timeline");
            Steps(battle, 22);
            Check(battle.DjinnInscribedSpellsReleased == 4 && battle.InscribedSpellsReleased == 5,
                "two camps release two spells each, rather than sharing or duplicating a queue");
        }
        private static void CheckWipedCamp()
        {
            Battle2D battle = CampBattle(25, 6, out BattleGrid grid, out StageSpec stage);
            GridPos pos = new GridPos(1, 1);
            Steps(battle, 8); Check(battle.DjinnInscribedSpellsReleased == 1, "wipe fixture starts after its first chant");
            Unit2D survivor = null;
            foreach (Unit2D unit in battle.Units) if (unit.SourcePos == pos) { if (survivor == null) survivor = unit; else unit.Hp = 0; }
            Steps(battle, 7); Check(battle.DjinnInscribedSpellsReleased == 2, "one surviving camp member sustains the camp queue");
            // New reserve soldiers may have joined: wipe every currently deployed member.
            foreach (Unit2D unit in battle.Units) if (unit.SourcePos == pos) unit.Hp = 0;
            Steps(battle, 90);
            Check(battle.DjinnInscribedSpellsReleased == 2 && grid.At(pos).inscribedSpells.Count == 6,
                "a wiped camp stops the current battle without deleting its permanent inscriptions");
            Battle2D next = BattleCompiler.FromBoard(grid, stage, Config()); Enemy(next, 47f, 13f); next.PrepareWaveCapacity(); Steps(next, 8);
            Check(next.DjinnInscribedSpellsReleased == 1, "a new wave rebuilds a previously wiped camp's permanent queue");
            // A fresh camp with pending reserves must stop before a replacement column can arrive.
            battle = CampBattle(25, 6, out grid, out stage); Steps(battle, 8);
            foreach (Unit2D unit in battle.Units) if (unit.SourcePos == pos) unit.Hp = 0;
            Steps(battle, 40); int alive = 0;
            foreach (Unit2D unit in battle.Units) if (unit.SourcePos == pos && unit.Alive) alive++;
            Check(alive == 5 && battle.DjinnInscribedSpellsReleased == 1,
                "five reserves still enter, but cannot reactivate chanting after the original twenty are all dead");
        }
        private static void CheckDelayedCamp()
        {
            Battlefield2DConfig config = Config(); config.maxActiveFriendlyUnits = 0;
            Battle2D battle = CampBattle(5, 2, out BattleGrid grid, out StageSpec stage, config);
            Steps(battle, 20); Check(battle.DjinnInscribedSpellsReleased == 0, "a camp with no deployed members cannot conjure casts");
            config.maxActiveFriendlyUnits = 500;
            Steps(battle, 6); Check(battle.DjinnInscribedSpellsReleased == 0, "a never-deployed camp starts timing only after its first arrival");
            Steps(battle, 25); Check(battle.DjinnInscribedSpellsReleased == 2, "initial active-unit guard delays rather than permanently cancels a new camp");
        }
        private static void CheckNoTargetBacklog()
        {
            Battle2D unused = CampBattle(5, 3, out BattleGrid grid, out StageSpec stage);
            var wave = new WaveSpec { pulses = new[] { new WavePulse { delay = 1f, roster = new[] { new WaveEntry { id = "scheduled", count = 1 } } } } };
            var enemies = new[] { new EnemySpec { id = "scheduled", health = 1000000, damage = 0, speed = 0f, range = .01f, interval = 1000f } };
            Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config(), wave, enemies);
            Steps(battle, 28);
            Check(battle.DjinnInscribedSpellsReleased == 0 && battle.PendingInscribedSpells == 3,
                "offensive camp inscriptions wait on an empty map without consuming entries");
            int previous = 0, previousTick = -1000, firstTick = 0;
            for (int i = 0; i < 65; i++)
            {
                battle.Step(Battle2D.TickSeconds); int current = battle.DjinnInscribedSpellsReleased;
                Check(current - previous <= 1, "a late enemy arrival cannot release several stored spells in one frame");
                if (current > previous)
                {
                    if (firstTick == 0) firstTick = battle.TickCount;
                    else Check(battle.TickCount - previousTick >= 7, "a target wait must not bank overdue cast intervals");
                    previousTick = battle.TickCount; previous = current;
                }
            }
            Check(firstTick >= 30 && battle.DjinnInscribedSpellsReleased == 3, "all three queued spells eventually release in order after arrival");
        }
        private static Battle2D PerformanceFixture()
        {
            CardSpec queen = Queen(), djinn = Djinn();
            var spells = new[] { Spell(), Spell("tower_thunder"), Spell("tower_shield"), Spell("tower_mana") };
            var stage = new StageSpec { pool = new List<CardSpec> { queen, djinn, spells[0], spells[1], spells[2], spells[3] } };
            var grid = new BattleGrid(); grid.RestoreUnlockMask((1u << 25) - 1u);
            grid.Place(new GridPos(2, 2), queen);
            foreach (GridCell cell in grid.AllCells())
            {
                if (cell.Card == null) { grid.Place(cell.Pos, djinn); cell.actualUnitCount = 20; }
                for (int i = 0; i < 40; i++) cell.inscribedSpells.Add(spells[i % spells.Length].id);
            }
            var wave = new WaveSpec { roster = new[] { new WaveEntry { id = "perf_enemy", count = 500 } } };
            Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config(), wave,
                new[] { new EnemySpec { id = "perf_enemy", health = 1000000, damage = 0, speed = 0f, range = .01f, interval = 1000f } });
            for (int i = 0; i < 20; i++) battle.AddUnit(new Unit2D { CardId = "perf_filler", X = 5f, Y = 0f,
                Hp = 1000000, MaxHp = 1000000, Damage = 0, Speed = 0f, Range = .01f, Interval = 1000f });
            battle.PrepareWaveCapacity();
            battle.Step(Battle2D.TickSeconds);
            int index = 0;
            foreach (Unit2D unit in battle.Units)
            {
                unit.Speed = 0f;
                unit.X = unit.Side == BattleSide.Enemy ? 12.5f + index % 4 * .2f : 10f + index % 5 * .1f;
                unit.Y = index % 5 * .15f;
                unit.Data.IsEntering = false;
                index++;
            }
            battle.PrepareWaveCapacity();
            _ = battle.EntitySpan.Length;
            battle.ClearEvents();
            return battle;
        }
        private readonly struct Sample
        {
            internal readonly long Bytes, Hash, Ticks;
            internal readonly int Casts;
            internal Sample(long bytes, long hash, long ticks, int casts) { Bytes = bytes; Hash = hash; Ticks = ticks; Casts = casts; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sample Measure(Battle2D battle)
        {
            int casts = 0; long hash = 17, before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int tick = 0; tick < 300; tick++)
            {
                battle.Step(Battle2D.TickSeconds);
                foreach (EntityFrame frame in battle.EntitySpan)
                    hash = unchecked(hash * 31 + frame.Id + frame.Hp + frame.Shield + (int)(frame.Y * 1000f));
                for (int e = 0; e < battle.Events.Count; e++)
                {
                    BattleEvent item = battle.Events[e]; if (item.Kind == "TowerSpellCast") casts++;
                    hash = unchecked(hash * 31 + item.SourceId + item.TargetId + item.Amount);
                }
                battle.ClearEvents();
            }
            return new Sample(GC.GetAllocatedBytesForCurrentThread() - before, hash, Stopwatch.GetTimestamp() - start, casts);
        }
        private static void CheckAllocation()
        {
            for (int i = 0; i < 3; i++) Measure(PerformanceFixture());
            Battle2D a = PerformanceFixture(), b = PerformanceFixture();
            Sample left = Measure(a), right = Measure(b);
            AllocatedBytes = left.Bytes + right.Bytes; MeasuredSpellCasts = left.Casts;
            SimulatedMilliseconds = left.Ticks * 1000d / Stopwatch.Frequency;
            Check(a.EntitySpan.Length == 1001 && a.DjinnInscriptionCasterCount == 24 && left.Casts == 1000,
                "allocation fixture actually simulates 500+princess vs 500 with 25 independent forty-spell queues");
            Check(left.Bytes == 0 && right.Bytes == 0, "500v500 camp chanting and full EntitySpan must allocate 0B after preparation: " + AllocatedBytes);
            Check(left.Hash == right.Hash && left.Casts == right.Casts, "paired camp runs must agree on every frame's entities and ordered events");
        }
    }
}
