using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Reflection;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenAdventure18Checks
    {
        private static int assertions;
        public static long LateAllocatedBytes { get; private set; }
        public static double LateMilliseconds { get; private set; }
        public static int LateFrames { get; private set; }
        public static int LateSpellCasts { get; private set; }
        public static int LatePeakEntities { get; private set; }
        public static int LatePrincessCasts { get; private set; }
        public static int LateDjinnCasts { get; private set; }
        private static void Check(bool value, string message) { assertions++; if (!value) throw new InvalidOperationException(message); }

        public static int Openings(StageSpec[] stages, EnemySpec[] enemies)
        {
            assertions = 0;
            string[][] expected = {
                new[] { "ghost_crossbow", "bone_camp", "wraith_beacon", "bone_lancer" },
                new[] { "curse_gold_miko", "golden_offering_box", "daikokuten_bell", "golden_shrine" },
                new[] { "tower_archmage", "arcane_library", "titan_thunder_tower", "knowledge_wall" }
            };
            Check(stages.Length == 3, "All three adventure loadouts must be checked.");
            for (int f = 0; f < stages.Length; f++)
            {
                var session = new BattleSession(stages[f], enemies);
                BattleSim build = session.Build;
                Check(build.Phase == BattlePhase.Build && !session.InCombat && build.Gold == 20 && build.CurrentWaveIndex == 0,
                    "Atomic opening must remain in first preparation with 20G.");
                Check(build.Grid.PrincessPos == new GridPos(2, 2) && build.Grid.At(new GridPos(2, 2)).level == 1,
                    "The only principal princess is predeployed at the center at level one.");
                int occupied = 0, principals = 0;
                foreach (GridCell cell in build.Grid.AllCells()) if (cell.Card != null) { occupied++; if (cell.Card.type == CardType.Princess) principals++; }
                Check(occupied == 2 && principals == 1 && build.ActualUnitCount(new GridPos(2, 1)) == 5,
                    "Exactly one five-soldier camp accompanies the single principal princess.");
                Check(build.NonTemporaryHandCount == 4 && build.DrawPileCount == 4, "The four fixed cards and four remaining draw cards stay separate.");
                int ordinary = 0, temporary = 0;
                foreach (CardSpec card in build.Hand)
                {
                    if (card.isTemporarySpell) { temporary++; continue; }
                    Check(card.id == expected[f][ordinary++], "Fixed hand contents/order must match the faction's adventure loadout.");
                }
                Check(temporary == (stages[f].faction == "tower" ? 1 : 0), "Only Tower receives its normal first-year free temporary spell.");
                if (temporary > 0)
                    Check(session.PlayTome(build.Hand[build.Hand.Count - 1].id, build.Grid.PrincessPos) == ActionResult.Ok,
                        "The generated temporary spell can be inscribed before consuming an ordinary card.");
                Check(session.Play(expected[f][0], new GridPos(3, 1)) == ActionResult.Ok && !session.InCombat && build.NonTemporaryHandCount == 3,
                    "One of four ordinary plays cannot start battle prematurely.");
                Check(session.Play(expected[f][1], new GridPos(1, 1)) == ActionResult.Ok && session.InCombat && build.NonTemporaryHandCount == 2,
                    "The second ordinary play follows the existing two-card automatic battle threshold.");
            }
            CheckVoidPrincess(stages[0], enemies);
            return assertions;
        }

        private static void CheckVoidPrincess(StageSpec stage, EnemySpec[] enemies)
        {
            var build = new BattleSim(stage); build.RegisterEnemies(enemies);
            RunSnapshot snapshot = build.CaptureRunSnapshot();
            snapshot.hand.Add("princess"); snapshot.hand.Add("princess");
            Check(build.RestoreFromSnapshot(snapshot, stage) == ActionResult.Ok, "A legal same-princess upgrade hand restores without replaying the opening.");
            int[] hp = { 120, 150, 185 }, damage = { 14, 18, 22 };
            for (int level = 1; level <= 3; level++)
            {
                if (level > 1) Check(build.Place("princess", build.Grid.PrincessPos), "A princess copy upgrades its principal cell.");
                GridCell cell = build.Grid.At(build.Grid.PrincessPos);
                Check(cell.level == level && cell.MaxHealth == hp[level - 1] && cell.Health == hp[level - 1], "Void upgrade HP is 120/150/185 and keeps existing damage rather than healing to an unrelated base.");
                Battle2D battle = BattleCompiler.FromBoard(build.Grid, stage, stage.battlefield, null, null, build);
                Unit2D queen = battle.Princess;
                Check(queen.MaxHp == hp[level - 1] && queen.Damage == damage[level - 1], "Void compiled base tiers must be 120/14,150/18,185/22.");
                Check(Math.Abs(queen.Data.CleaveDamageMultiplier - .68f * (1f + .25f * (level - 1))) < .00001f &&
                    Math.Abs(queen.Data.CleaveRadius - 1.45f) < .00001f && queen.Data.CleaveMaxTargets == 3,
                    "Only existing cleave strength scales; its area and target count remain fixed.");
                battle.AddUnit(new Unit2D { CardId = "rally_enemy", Side = BattleSide.Enemy, X = 46f, Y = 0f,
                    Hp = 1000000, MaxHp = 1000000, Damage = 1, Range = 2f, Interval = .1f, Speed = 0f });
                for (int i = 0; i < 12; i++)
                    battle.AddUnit(new Unit2D { CardId = "rally_test", Side = BattleSide.Player, X = 45f, Y = 0f,
                        Hp = 1, MaxHp = 1, Damage = 0, Range = .01f, Interval = 1000f, Speed = 0f });
                battle.PrepareWaveCapacity();
                for (int tick = 0; tick < 65 && !battle.IsOver; tick++) battle.Step(Battle2D.TickSeconds);
                int rallies = 0;
                foreach (BattleEvent item in battle.Events) if (item.Kind == "PrincessRallied")
                {
                    rallies++;
                    Check(item.Amount == (int)Math.Round(10f * (1f + .25f * (level - 1)), MidpointRounding.AwayFromZero),
                        "Existing death shield scales by 1/1.25/1.5, with integer shield rounding at application.");
                }
                Check(rallies == 4 && Math.Abs(queen.WaveBonusDamage + queen.Data.WaveBonusDamageFraction -
                    4f * (1f + .25f * (level - 1))) < .00001f, "Rally attack scaling accumulates fractional strength without losing the level-two quarter points.");
            }
            Check(!build.Grid.CanStack(build.Grid.PrincessPos, stage.FindCard("princess")), "A level-three principal rejects further stacking.");
            Check(build.StartWave(), "The maximum-level reward fixture starts normally.");
            build.NotifyWaveClearedExternally();
            Check(build.Phase == BattlePhase.Reward, "A victory still requires the existing three-choice reward flow.");
            foreach (CardSpec reward in build.RewardChoices) Check(reward.id != "princess", "A max-level principal is absent from the reward pool.");
        }

        public static int RewardScoring(StageSpec stage, EnemySpec[] enemies)
        {
            assertions = 0;
            var build = new BattleSim(stage); build.RegisterEnemies(enemies);
            Check(build.StartWave(), "Reward-scoring fixture starts a legal wave.");
            build.NotifyWaveClearedExternally();
            RunSnapshot snapshot = build.CaptureRunSnapshot();
            snapshot.hand.Clear();
            snapshot.rewardChoices = new List<string> { "alms_shikigami", "golden_offering_box", "daikokuten_bell" };
            Check(build.RestoreFromSnapshot(snapshot, stage) == ActionResult.Ok && build.Phase == BattlePhase.Reward,
                "Three real eligible reward candidates restore while none is in hand.");
            MethodInfo priority = typeof(NinequeenAdventure18Probe).GetMethod("Priority", BindingFlags.Static | BindingFlags.NonPublic);
            Check(priority != null, "The production bot priority implementation must be exercised.");
            int[] expected = { 820, 1100, 1150 };
            for (int i = 0; i < build.RewardChoices.Count; i++)
            {
                CardSpec card = build.RewardChoices[i];
                Check(build.Hand.Count == 0, "Hypothetical reward scoring must not inject cards into the hand.");
                int score = (int)priority.Invoke(null, new object[] { card, build });
                Check(score == expected[i], "Missing troop/growth/tower reward priorities must survive the Reward phase and absent-hand checks: " + card.id);
                Check(!build.Place(card.id, new GridPos(1, 1)) && build.Hand.Count == 0,
                    "Scoring a candidate never bypasses real phase/hand placement authorization.");
            }
            return assertions;
        }

        private static BattleSession LateFixture(StageSpec stage, EnemySpec[] enemies, out Battle2D battle, bool multiCore)
        {
            var session = new BattleSession(stage, enemies);
            BattleGrid grid = session.Build.Grid;
            grid.At(new GridPos(2, 1)).actualUnitCount = 20;
            var troopPositions = multiCore
                ? new[] { new GridPos(1, 2), new GridPos(3, 2), new GridPos(2, 3), new GridPos(1, 1) }
                : new[] { new GridPos(1, 1), new GridPos(3, 1), new GridPos(1, 3), new GridPos(2, 3) };
            string[] troopIds = multiCore
                ? new[] { "djinn_attendant", "djinn_attendant", "djinn_attendant", "tower_archmage" }
                : new[] { "tower_archmage", "djinn_attendant", "mithril_golem", "tower_archmage" };
            for (int i = 0; i < troopPositions.Length; i++)
            {
                GridCell cell = grid.Place(troopPositions[i], stage.FindCard(troopIds[i]));
                cell.actualUnitCount = 20; cell.level = 3;
            }
            grid.Place(multiCore ? new GridPos(3, 1) : new GridPos(3, 3), stage.FindCard("titan_thunder_tower")).level = 3;
            grid.Place(multiCore ? new GridPos(1, 3) : new GridPos(1, 2), stage.FindCard("knowledge_wall")).level = 3;
            grid.Place(multiCore ? new GridPos(3, 3) : new GridPos(3, 2), stage.FindCard("arcane_library")).level = 3;
            GridCell hero = grid.At(grid.PrincessPos); hero.level = 3;
            string[] spells = { "temp_thunder_arrow", "temp_frost_ring", "temp_arcane_shield", "temp_mana_surge", "temp_chain_lightning" };
            for (int i = 0; i < 67; i++) hero.inscribedSpells.Add(spells[i % 4]);
            if (multiCore)
            {
                hero.inscribedSpells.Clear();
                for (int i = 0; i < 67; i++) hero.inscribedSpells.Add(spells[i % spells.Length]);
                foreach (GridCell cell in grid.AllCells())
                    if (cell.Card?.id == "djinn_attendant") cell.inscribedSpells.AddRange(hero.inscribedSpells);
            }
            RunSnapshot snapshot = session.Build.CaptureRunSnapshot();
            snapshot.waveIndex = 17; snapshot.adventurePhase = BattlePhase.Build;
            snapshot.hand.Clear(); snapshot.totalSpellsCast = snapshot.tomesPlayed = 48; snapshot.spellsCastThisYear = 3;
            snapshot.hasTowerPreparation = true; snapshot.towerPreparationWaveIndex = 17;
            snapshot.totalTemporarySpellsGenerated = 48; snapshot.temporarySpellsGeneratedThisYear = 3;
            if (session.RestoreFromSnapshot(snapshot, stage) != ActionResult.Ok) throw new InvalidOperationException("Late stress fixture cannot restore its explicit synthetic preparation snapshot.");
            battle = BattleCompiler.FromBoard(session.Build.Grid, stage, stage.battlefield, stage.waves[17], new List<EnemySpec>(enemies), session.Build);
            return session;
        }

        private readonly struct Sample
        {
            internal readonly long Bytes, Hash; internal readonly int Frames, Casts, Peak; internal readonly double Milliseconds; internal readonly bool Finished;
            internal Sample(long bytes, long hash, int frames, int casts, int peak, double milliseconds, bool finished)
            { Bytes = bytes; Hash = hash; Frames = frames; Casts = casts; Peak = peak; Milliseconds = milliseconds; Finished = finished; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sample Measure(BattleSession session, Battle2D battle)
        {
            long hash = 1; int frames = 0, casts = 0, peak = 0;
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            while (!battle.IsOver && frames < 9000)
            {
                battle.Step(Battle2D.TickSeconds);
                BattleViewState view = session.CaptureViewState(battle);
                ReadOnlySpan<EntityFrame> entities = view.EntitySpan;
                peak = Math.Max(peak, entities.Length);
                foreach (ref readonly EntityFrame entity in entities)
                    hash = unchecked(hash * 31 + entity.Id + entity.Hp + entity.Shield + BitConverter.SingleToInt32Bits(entity.X) + BitConverter.SingleToInt32Bits(entity.Y));
                IReadOnlyList<BattleEvent> events = battle.Events;
                for (int i = 0; i < events.Count; i++)
                {
                    BattleEvent item = events[i];
                    if (item.Kind == "TowerSpellCast") casts++;
                    hash = unchecked(hash * 31 + item.SourceId + item.TargetId + item.Amount + (item.Kind?.Length ?? 0));
                }
                battle.ClearEvents(); frames++;
            }
            return new Sample(GC.GetAllocatedBytesForCurrentThread() - before, hash, frames, casts, peak,
                (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency, battle.IsOver);
        }

        public static int LatePerformance(StageSpec stage, EnemySpec[] enemies)
            => RunLatePerformance(stage, enemies, false);

        public static int MultiCorePerformance(StageSpec stage, EnemySpec[] enemies)
            => RunLatePerformance(stage, enemies, true);

        private static int RunLatePerformance(StageSpec stage, EnemySpec[] enemies, bool multiCore)
        {
            assertions = 0;
            for (int i = 0; i < 4; i++) { BattleSession warm = LateFixture(stage, enemies, out Battle2D warmBattle, multiCore); Measure(warm, warmBattle); }
            BattleSession first = LateFixture(stage, enemies, out Battle2D firstBattle, multiCore), second = LateFixture(stage, enemies, out Battle2D secondBattle, multiCore);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Sample a = Measure(first, firstBattle), b = Measure(second, secondBattle);
            LateAllocatedBytes = a.Bytes + b.Bytes; LateMilliseconds = a.Milliseconds; LateFrames = a.Frames; LateSpellCasts = a.Casts; LatePeakEntities = a.Peak;
            LatePrincessCasts = firstBattle.PrincessInscribedSpellsReleased;
            LateDjinnCasts = firstBattle.DjinnInscribedSpellsReleased;
            Check(a.Finished && b.Finished && a.Frames < 9000, "The actual 92-enemy final roster must settle within 300 simulation seconds.");
            Check(a.Casts >= 30 && a.Peak >= 190, "The late stress fixture must actually execute 30+ inscriptions alongside the 92-enemy mixed army.");
            Check(a.Hash == b.Hash && a.Frames == b.Frames && a.Casts == b.Casts, "Late entity/event frames must be deterministic across two full battles.");
            Check(LateAllocatedBytes == 0, "Prewarmed late battle Step+View+Span/indexed events must allocate 0B; got " + LateAllocatedBytes);
            if (multiCore) Check(LatePrincessCasts >= 10 && LateDjinnCasts >= 30 &&
                LateSpellCasts == LatePrincessCasts + LateDjinnCasts,
                "The four-core fixture must actually cast from the princess and three independent djinn camps.");
            return assertions;
        }
    }
}
