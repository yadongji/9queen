using System;
using System.Collections.Generic;
using System.Diagnostics;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public sealed class ScaleBenchmarkResult
    {
        public int SoldiersPerSide;
        public int PeakSoldiers;
        public int Ticks;
        public int FriendlyDeaths;
        public int EnemyDeaths;
        public bool Victory;
        public double MeanMilliseconds;
        public double P95Milliseconds;
        public double P99Milliseconds;
        public double MaxMilliseconds;
        public long BytesAllocated;
        public int Gen0Collections;
    }

    public static class NinequeenScaleBenchmark
    {
        private const int MaxTicks = 1800;

        public static ScaleBenchmarkResult Run(int soldiersPerSide)
        {
            // 单独预热编译器、脉冲生成、移动、推斥、命中与视图导出。
            Battle2D warm = CreateBattle(32);
            while (!warm.IsOver && warm.TickCount < MaxTicks)
            {
                warm.Step(Battle2D.TickSeconds);
                _ = warm.EntitySpan.Length;
            }

            Battle2D first = CreateBattle(soldiersPerSide);
            Battle2D second = CreateBattle(soldiersPerSide);
            var samples = new long[MaxTicks];
            var result = new ScaleBenchmarkResult { SoldiersPerSide = soldiersPerSide };
            int eventCursor = 0;
            long elapsed = 0;
            long max = 0;

            while (!first.IsOver && result.Ticks < MaxTicks)
            {
                long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                int beforeCollections = GC.CollectionCount(0);
                long start = Stopwatch.GetTimestamp();
                first.Step(Battle2D.TickSeconds);
                ReadOnlySpan<EntityFrame> frame = first.EntitySpan;
                long duration = Stopwatch.GetTimestamp() - start;
                result.BytesAllocated += GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
                result.Gen0Collections += GC.CollectionCount(0) - beforeCollections;
                samples[result.Ticks++] = duration;
                elapsed += duration;
                max = Math.Max(max, duration);

                second.Step(Battle2D.TickSeconds);
                CompareFrame(first, frame, second, ref eventCursor);
                int friendly = 0;
                int enemy = 0;
                foreach (EntityFrame actor in frame)
                {
                    if ((actor.Flags & EntityFrameFlags.Princess) != 0) continue;
                    if ((actor.Flags & EntityFrameFlags.Enemy) != 0) enemy++;
                    else friendly++;
                }
                if (result.Ticks == 1 && (friendly != soldiersPerSide || enemy != soldiersPerSide))
                    throw new InvalidOperationException("The first tick did not deploy both full armies.");
                result.PeakSoldiers = Math.Max(result.PeakSoldiers, friendly + enemy);
            }

            if (!first.IsOver || !second.IsOver)
                throw new InvalidOperationException("Crowd battle did not resolve: " + first.Diagnostics());
            if (first.FriendlyDeaths == 0 || first.EnemyDeaths == 0)
                throw new InvalidOperationException("Both sides must take battle casualties.");
            result.FriendlyDeaths = first.FriendlyDeaths;
            result.EnemyDeaths = first.EnemyDeaths;
            result.Victory = first.Victory;
            Array.Sort(samples, 0, result.Ticks);
            double milliseconds = 1000.0 / Stopwatch.Frequency;
            result.MeanMilliseconds = elapsed * milliseconds / result.Ticks;
            result.P95Milliseconds = samples[(int)Math.Ceiling(result.Ticks * 0.95) - 1] * milliseconds;
            result.P99Milliseconds = samples[(int)Math.Ceiling(result.Ticks * 0.99) - 1] * milliseconds;
            result.MaxMilliseconds = max * milliseconds;
            return result;
        }

        private static void CompareFrame(Battle2D a, ReadOnlySpan<EntityFrame> frame, Battle2D b, ref int eventCursor)
        {
            ReadOnlyMemory<EntityFrame> memory = a.EntityMemory;
            if (!memory.Equals(a.EntityMemory))
                throw new InvalidOperationException("The same tick must reuse its render view buffer.");
            ReadOnlySpan<EntityFrame> other = b.EntitySpan;
            if (frame.Length != other.Length || a.IsOver != b.IsOver || a.Victory != b.Victory ||
                a.TotalDamage != b.TotalDamage || a.TotalSwings != b.TotalSwings || a.FriendlyDeaths != b.FriendlyDeaths ||
                a.EnemyDeaths != b.EnemyDeaths || a.GoldEarned != b.GoldEarned || a.Events.Count != b.Events.Count)
                throw new InvalidOperationException("Battle totals diverged at tick " + a.TickCount);

            for (int i = 0; i < frame.Length; i++)
            {
                ref readonly EntityFrame x = ref frame[i];
                ref readonly EntityFrame y = ref other[i];
                if (x.Id != y.Id || x.CardIndex != y.CardIndex || x.Flags != y.Flags || x.SourceX != y.SourceX || x.SourceY != y.SourceY ||
                    x.Hp != y.Hp || x.MaxHp != y.MaxHp || x.Shield != y.Shield || !Equal(x.X, y.X) || !Equal(x.Y, y.Y) || !Equal(x.Facing, y.Facing))
                    throw new InvalidOperationException("Actor frame diverged at tick " + a.TickCount + ", id " + x.Id);
            }

            for (; eventCursor < a.Events.Count; eventCursor++)
            {
                BattleEvent x = a.Events[eventCursor];
                BattleEvent y = b.Events[eventCursor];
                if (x.Kind != y.Kind || x.SourceId != y.SourceId || x.TargetId != y.TargetId || x.Amount != y.Amount ||
                    !Equal(x.X, y.X) || !Equal(x.Y, y.Y) || !Equal(x.SourceX, y.SourceX) || !Equal(x.SourceY, y.SourceY) ||
                    !Equal(x.RadiusX, y.RadiusX) || !Equal(x.RadiusY, y.RadiusY))
                    throw new InvalidOperationException("Battle events diverged at tick " + a.TickCount);
            }
        }

        private static bool Equal(float a, float b) =>
            BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        private static Battle2D CreateBattle(int count)
        {
            var config = new Battlefield2DConfig { maxActiveFriendlyUnits = Math.Max(768, count) };
            var grid = new BattleGrid();
            var leader = new CardSpec
            {
                id = "benchmark_princess", type = CardType.Princess, health = 120,
                damage = 12, range = 1.3f, interval = 0.7f
            };
            grid.Place(new GridPos(2, 2), leader);
            int squad = 0;
            foreach (GridCell cell in grid.AllCells())
            {
                if (cell.Occupied || !grid.IsUnlocked(cell.Pos)) continue;
                int members = count / 8 + (squad++ < count % 8 ? 1 : 0);
                grid.Place(cell.Pos, new CardSpec
                {
                    id = "benchmark_guard", type = CardType.Troop, health = 28, damage = 8, range = 1.05f,
                    interval = 0.62f, baseUnitCount = members, initialDeployCount = members,
                    formationShape = FormationShape.Phalanx, unitSpacing = 0.13f, formationBand = "Front"
                });
            }

            var enemy = new EnemySpec
            {
                id = "benchmark_enemy", health = 22, damage = 6, range = 0.95f, speed = 1.8f, interval = 0.58f
            };
            var wave = new WaveSpec
            {
                pulses = new[] { new WavePulse { roster = new[] { new WaveEntry { id = enemy.id, count = count } } } }
            };
            return BattleCompiler.FromBoard(grid, new StageSpec(), config, wave, new List<EnemySpec> { enemy });
        }
    }
}
