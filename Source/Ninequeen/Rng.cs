// 9queen 战斗内核 · 可保存状态的小型伪随机数（xorshift32）
// 用自带的 RNG 而不是 System.Random，因为后者的内部状态无法安全序列化。

namespace Ninequeen.Battle
{
    public sealed class Rng
    {
        private uint state;
        public uint Seed { get; private set; }
        public ulong Steps { get; private set; }

        public Rng(uint seed)
        {
            Reset(seed, 0u);
        }

        /// <summary>当前内部状态，用于快照。</summary>
        public uint State
        {
            get { return state; }
        }

        public void Reset(uint seed, uint stateValue, ulong steps = 0)
        {
            Seed = seed;
            Steps = steps;
            state = stateValue == 0u ? (seed == 0u ? 0x9E3779B9u : seed) : stateValue;
        }

        public uint NextUInt()
        {
            Steps++;
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        public int Next(int maxExclusive)
        {
            if (maxExclusive <= 0)
                return 0;
            return (int)(NextUInt() % (uint)maxExclusive);
        }
    }
}
