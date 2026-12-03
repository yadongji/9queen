using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    internal enum GridChannel { Player, Enemy, Support, EnemyRanged }

    internal sealed class BattleSpatialGrid
    {
        private readonly Layer[] layers;
        private readonly float yMin;

        public BattleSpatialGrid(Battlefield2DConfig config)
        {
            yMin = config.yMin;
            float height = Math.Max(0f, config.yMax - yMin);
            float width = Math.Max(0f, config.fieldWidth);
            float size = Math.Max(0.45f, config.spatialCellSize);
            var grid = new List<Layer>();
            while (true)
            {
                grid.Add(new Layer(size, width, height));
                if (size >= Math.Max(width, height)) break;
                size *= 2f;
            }
            layers = grid.ToArray();
        }

        public void Rebuild(UnitPool units)
        {
            foreach (Layer layer in layers) layer.Rebuild(units, yMin);
        }

        public void Reserve(int actorCount)
        {
            foreach (Layer layer in layers) layer.Reserve(actorCount * 2);
        }

        public Candidates Query(float x, float y, float reach, GridChannel channel, int budget = int.MaxValue, uint seed = 0)
        {
            int index = 0;
            while (index + 1 < layers.Length && layers[index].Size < reach) index++;
            return new Candidates(layers[index], x, y - yMin, channel, budget, seed);
        }

        public int FindNearestEnemy(UnitPool units, float x, float y, float minimumX = float.NegativeInfinity,
            float minimumY = float.NegativeInfinity, float maximumY = float.PositiveInfinity,
            GridChannel channel = GridChannel.Enemy)
        {
            var search = new NearestEnemySearch
            {
                X = x, Y = y, MinimumX = minimumX, MinimumY = minimumY, MaximumY = maximumY,
                DistanceSquared = float.PositiveInfinity, Channel = channel
            };
            int topIndex = layers.Length - 1;
            Layer top = layers[topIndex];
            for (int row = 0; row < top.Height; row++)
                for (int column = 0; column < top.Width; column++)
                    FindNearestEnemyInCell(units, topIndex, column, row, ref search);
            return search.Id;
        }

        private struct NearestEnemySearch
        {
            public float X;
            public float Y;
            public float MinimumX;
            public float MinimumY;
            public float MaximumY;
            public float DistanceSquared;
            public GridChannel Channel;
            public int Id;
        }

        private void FindNearestEnemyInCell(UnitPool units, int layerIndex, int column, int row,
            ref NearestEnemySearch search)
        {
            Layer layer = layers[layerIndex];
            if (column >= layer.Width || row >= layer.Height) return;
            int bucket = layer.Bucket(column, row, search.Channel);
            int count = layer.Counts[bucket];
            if (count == 0) return;

            // Coarser cells reject empty or farther regions before examining exact live candidates.
            const float edgeTolerance = 0.0001f;
            float left = column == 0 ? float.NegativeInfinity : column * layer.Size - edgeTolerance;
            float right = column == layer.Width - 1 ? float.PositiveInfinity : (column + 1) * layer.Size + edgeTolerance;
            float bottom = row == 0 ? float.NegativeInfinity : yMin + row * layer.Size - edgeTolerance;
            float top = row == layer.Height - 1 ? float.PositiveInfinity : yMin + (row + 1) * layer.Size + edgeTolerance;
            left = Math.Max(left, search.MinimumX);
            bottom = Math.Max(bottom, search.MinimumY);
            top = Math.Min(top, search.MaximumY);
            if (left > right || bottom > top) return;
            float dx = Math.Max(0f, Math.Max(left - search.X, search.X - right));
            float dy = Math.Max(0f, Math.Max(bottom - search.Y, search.Y - top));
            if (dx * dx + dy * dy > search.DistanceSquared) return;

            if (layerIndex == 0)
            {
                int end = layer.Offsets[bucket] + count;
                for (int i = layer.Offsets[bucket]; i < end; i++)
                {
                    int id = layer.Items[i];
                    ref UnitState enemy = ref units[id];
                    if (!enemy.Alive || enemy.X < search.MinimumX || enemy.Y < search.MinimumY || enemy.Y > search.MaximumY)
                        continue;
                    dx = enemy.X - search.X;
                    dy = enemy.Y - search.Y;
                    float distanceSquared = dx * dx + dy * dy;
                    if (distanceSquared < search.DistanceSquared ||
                        (distanceSquared == search.DistanceSquared && id < search.Id))
                    {
                        search.DistanceSquared = distanceSquared;
                        search.Id = id;
                    }
                }
                return;
            }

            float childSize = layers[layerIndex - 1].Size;
            int firstColumn = column * 2;
            int firstRow = row * 2;
            int nearColumn = search.X < (firstColumn + 1) * childSize ? firstColumn : firstColumn + 1;
            int nearRow = search.Y - yMin < (firstRow + 1) * childSize ? firstRow : firstRow + 1;
            int farColumn = 2 * firstColumn + 1 - nearColumn;
            int farRow = 2 * firstRow + 1 - nearRow;
            FindNearestEnemyInCell(units, layerIndex - 1, nearColumn, nearRow, ref search);
            FindNearestEnemyInCell(units, layerIndex - 1, farColumn, nearRow, ref search);
            FindNearestEnemyInCell(units, layerIndex - 1, nearColumn, farRow, ref search);
            FindNearestEnemyInCell(units, layerIndex - 1, farColumn, farRow, ref search);
        }

        internal sealed class Layer
        {
            private const int Channels = 4;
            public readonly float Size;
            public readonly int Width;
            public readonly int Height;
            private readonly float inverseSize;
            public readonly int[] Counts;
            public readonly int[] Offsets;
            private readonly int[] cursors;
            public int[] Items = Array.Empty<int>();

            public Layer(float size, float width, float height)
            {
                Size = size;
                inverseSize = 1f / size;
                Width = (int)(width / size) + 1;
                Height = (int)(height / size) + 1;
                Counts = new int[Width * Height * Channels];
                Offsets = new int[Counts.Length];
                cursors = new int[Counts.Length];
            }

            public int Column(float x) => Math.Max(0, Math.Min(Width - 1, (int)(x * inverseSize)));
            public int Row(float y) => Math.Max(0, Math.Min(Height - 1, (int)(y * inverseSize)));
            public int Bucket(int x, int y, GridChannel channel) => (y * Width + x) * Channels + (int)channel;

            public void Reserve(int count)
            {
                if (Items.Length < count) Array.Resize(ref Items, count);
            }

            public void Rebuild(UnitPool units, float yMin)
            {
                Array.Clear(Counts, 0, Counts.Length);
                foreach (int id in units.ActiveIds)
                {
                    ref UnitState unit = ref units[id];
                    if (!unit.Alive || unit.IsSpawner) continue;
                    int bucket = Bucket(Column(unit.X), Row(unit.Y - yMin), (GridChannel)unit.Side);
                    Counts[bucket]++;
                    if (unit.Side == BattleSide.Player && unit.Card?.attackAuraFraction > 0f) Counts[bucket + 2]++;
                    if (unit.Side == BattleSide.Enemy && unit.IsRanged) Counts[bucket + 2]++;
                }
                int total = 0;
                for (int i = 0; i < Counts.Length; i++)
                {
                    cursors[i] = Offsets[i] = total;
                    total += Counts[i];
                }
                if (Items.Length < total) Array.Resize(ref Items, Math.Max(total, Items.Length * 2));
                foreach (int id in units.ActiveIds)
                {
                    ref UnitState unit = ref units[id];
                    if (!unit.Alive || unit.IsSpawner) continue;
                    int bucket = Bucket(Column(unit.X), Row(unit.Y - yMin), (GridChannel)unit.Side);
                    Items[cursors[bucket]++] = id;
                    if (unit.Side == BattleSide.Player && unit.Card?.attackAuraFraction > 0f) Items[cursors[bucket + 2]++] = id;
                    if (unit.Side == BattleSide.Enemy && unit.IsRanged) Items[cursors[bucket + 2]++] = id;
                }
            }
        }

        internal struct Candidates
        {
            private readonly Layer layer;
            private readonly GridChannel channel;
            private readonly int minX;
            private readonly int maxX;
            private readonly int maxY;
            private readonly int budget;
            private readonly uint seed;
            private int x;
            private int y;
            private int offset;
            private int count;
            private int remaining;
            private int sample;
            private int stride;
            private int extraStride;
            private int strideError;
            private int samples;

            public Candidates(Layer layer, float worldX, float localY, GridChannel channel, int budget, uint seed)
            {
                this = default;
                this.layer = layer;
                this.channel = channel;
                this.budget = Math.Max(1, budget);
                this.seed = seed;
                int column = layer.Column(worldX);
                int row = layer.Row(localY);
                minX = Math.Max(0, column - 1);
                maxX = Math.Min(layer.Width - 1, column + 1);
                maxY = Math.Min(layer.Height - 1, row + 1);
                x = minX;
                y = Math.Max(0, row - 1);
            }

            public Candidates GetEnumerator() => this;
            public int Current { get; private set; }

            public bool MoveNext()
            {
                while (remaining == 0)
                {
                    if (y > maxY) return false;
                    int bucket = layer.Bucket(x, y, channel);
                    if (++x > maxX) { x = minX; y++; }
                    count = layer.Counts[bucket];
                    if (count == 0) continue;
                    offset = layer.Offsets[bucket];
                    remaining = samples = Math.Min(count, budget);
                    sample = count <= budget ? 0 : (int)(Mix(seed + (uint)bucket) % (uint)count);
                    stride = count / samples;
                    extraStride = count % samples;
                    strideError = 0;
                }
                Current = layer.Items[offset + sample];
                remaining--;
                sample += stride;
                strideError += extraStride;
                if (strideError >= samples) { sample++; strideError -= samples; }
                if (sample >= count) sample -= count;
                return true;
            }

            private static uint Mix(uint value)
            {
                value ^= value >> 16;
                value *= 0x7feb352du;
                return value ^ (value >> 15);
            }
        }
    }
}
