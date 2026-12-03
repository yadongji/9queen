using System;

namespace Ninequeen.Battle
{
    public sealed partial class BattleSim
    {
        private int upkeepSettledWaveIndex = -1;

        /// <summary>All actually paid gold, including voluntary actions and automatic upkeep.</summary>
        public int TotalGoldSpent { get; private set; }
        public int LastUpkeepPaid { get; private set; }
        public int LastUpkeepSkipped { get; private set; }
        public int UpkeepSkippedLastWave => LastUpkeepSkipped;
        public int TotalUpkeepSkipped { get; private set; }
        public int LastAnnualIncome { get; private set; }
        public int YearsStarted { get; private set; }
        public int GoldenPrincessUnlockedTotal { get; private set; }
        public int GoldenPrincessCount => GoldenPrincessUnlockedTotal;
        public int FirstGoldenPrincessYear { get; private set; }
        public int SecondGoldenPrincessYear { get; private set; }
        public event Action<int> OnGoldSpent;

        private bool TrySpendGold(int amount)
        {
            if (amount < 0 || Gold < amount) return false;
            Gold -= amount;
            if (amount == 0) return true;
            TotalGoldSpent = SaturatingAdd(TotalGoldSpent, amount);
            OnGoldSpent?.Invoke(amount);
            return true;
        }

        private static int SaturatingAdd(int current, int amount) =>
            (int)Math.Min(int.MaxValue, (long)Math.Max(0, current) + Math.Max(0, amount));

        private static int AtLevel(int[] values, int level, int fallback)
        {
            return values != null && values.Length > 0
                ? values[Math.Max(0, Math.Min(values.Length - 1, level - 1))] : fallback;
        }

        private static float AtLevel(float[] values, int level, float fallback)
        {
            return values != null && values.Length > 0
                ? values[Math.Max(0, Math.Min(values.Length - 1, level - 1))] : fallback;
        }

        /// <summary>Only HP and attack grow; range, cadence and walking speed are unchanged.</summary>
        private static void AddPermanentHealthAndAttack(GridCell target, float fraction)
        {
            if (target?.Card == null || fraction <= 0f) return;
            target.permanentAttackFraction += fraction;
            target.permanentHealthFraction += fraction;
            int baseHealth = target.Card.BaseHealthAtLevel(target.level);
            int maxHealth = Math.Max(1, (int)Math.Round(baseHealth *
                (1f + target.permanentHealthFraction) * (1f + target.permanentStatFraction)));
            if (target.Health > 0)
                target.Health = Math.Max(1, Math.Min(maxHealth, target.Health + maxHealth - target.MaxHealth));
            target.MaxHealth = maxHealth;
        }

        /// <summary>Run once after wave validation, before the first combat template is compiled.</summary>
        private void SettleAnnualUpkeep()
        {
            if (upkeepSettledWaveIndex == WaveIndex) return;
            upkeepSettledWaveIndex = WaveIndex;
            YearsStarted = SaturatingAdd(YearsStarted, 1);
            LastUpkeepPaid = 0;
            LastUpkeepSkipped = 0;

            // Explicit row-major order is a gameplay rule: top row first, then left to right.
            for (int row = 0; row < BattleGrid.MaxSize; row++)
                for (int column = 0; column < BattleGrid.MaxSize; column++)
                {
                    var position = new GridPos(column, row);
                    if (!Grid.IsUnlocked(position)) continue;
                    GridCell box = Grid.At(position);
                    CardSpec card = box.Card;
                    if (card?.type != CardType.Building || card.effect != "upkeep_growth") continue;
                    int fee = Math.Max(0, AtLevel(card.upkeepCosts, box.level, card.cost));
                    if (!TrySpendGold(fee))
                    {
                        LastUpkeepSkipped++;
                        TotalUpkeepSkipped = SaturatingAdd(TotalUpkeepSkipped, 1);
                        continue;
                    }
                    LastUpkeepPaid = SaturatingAdd(LastUpkeepPaid, fee);
                    float fraction = AtLevel(card.permanentStatBonuses, box.level, card.effectPower);
                    foreach (GridPos neighbor in Grid.Neighbors(position))
                        AddPermanentHealthAndAttack(Grid.At(neighbor), fraction);
                }

            // Offerings belong to the run. Multiple shrines do not duplicate historical expenditure;
            // the best active threshold upgrades the one global entitlement, which never shrinks.
            int threshold = int.MaxValue;
            foreach (GridCell cell in Grid.AllCells())
            {
                CardSpec shrine = cell.Card;
                if (shrine?.type != CardType.Building || shrine.effect != "golden_shrine") continue;
                int candidate = AtLevel(shrine.offeringThresholds, cell.level, (int)shrine.effectPower);
                if (candidate > 0) threshold = Math.Min(threshold, candidate);
            }
            if (threshold < int.MaxValue)
                GoldenPrincessUnlockedTotal = Math.Max(GoldenPrincessUnlockedTotal, TotalGoldSpent / threshold);
            if (GoldenPrincessUnlockedTotal >= 1 && FirstGoldenPrincessYear == 0) FirstGoldenPrincessYear = YearsStarted;
            if (GoldenPrincessUnlockedTotal >= 2 && SecondGoldenPrincessYear == 0) SecondGoldenPrincessYear = YearsStarted;
            RecomputeAuras();
        }
    }
}
