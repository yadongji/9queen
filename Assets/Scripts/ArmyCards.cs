using System;
using System.Collections.Generic;

namespace Emberwatch
{
    public enum CardKind
    {
        Recruit,
        Drill,
        Supply,
        Rally
    }

    public enum CardRarity
    {
        Common,
        Uncommon,
        Rare
    }

    public sealed class ArmyCard
    {
        public CardKind Kind { get; }
        public CardRarity Rarity { get; }
        public int UnitIndex { get; }
        public string Title { get; }
        public string Detail { get; }
        public int Cost { get; }

        internal ArmyCard(CardKind kind, string title, string detail, int cost, int unitIndex = -1,
            CardRarity rarity = CardRarity.Common)
        {
            Kind = kind;
            Title = title;
            Detail = detail;
            Cost = cost;
            UnitIndex = unitIndex;
            Rarity = rarity;
        }
    }

    public sealed partial class RunState
    {
        private readonly List<ArmyCard> hand = new List<ArmyCard>();
        private readonly Dictionary<UnitSlot, int> drills = new Dictionary<UnitSlot, int>();
        private readonly Random rewards = new Random(20261129);
        private int DrillPercent => Config.rewardDamagePercent > 0 ? Config.rewardDamagePercent : 25;
        private int SupplyGold => Config.rewardGold > 0 ? Config.rewardGold : 5;
        public IReadOnlyList<ArmyCard> Hand { get; private set; }

        private void InitializeHand()
        {
            Hand = hand.AsReadOnly();
            hand.Add(RecruitCard(0));
            hand.Add(RecruitCard(0));
            hand.Add(RecruitCard(FindUnit("scout")));
            hand.Add(RecruitCard(FindUnit("mortar")));
            hand.Add(DrillCard());
            Status = "选择手牌，再点击战场部署。";
        }

        private int FindUnit(string id)
        {
            for (int index = 0; index < Config.units.Length; index++)
            {
                if (string.Equals(Config.units[index].id, id, StringComparison.Ordinal))
                    return index;
            }
            return 0;
        }

        private ArmyCard RecruitCard(int unitIndex)
        {
            unitIndex = Math.Max(0, Math.Min(Config.units.Length - 1, unitIndex));
            UnitSpec unit = Config.units[unitIndex];
            return new ArmyCard(CardKind.Recruit, unit.name,
                $"伤害 {unit.damage}  ·  生命 {unit.health}", unit.cost, unitIndex,
                unit.cost >= 8 ? CardRarity.Rare : unit.cost >= 6 ? CardRarity.Uncommon : CardRarity.Common);
        }

        private ArmyCard DrillCard(CardRarity rarity = CardRarity.Uncommon)
        {
            return new ArmyCard(CardKind.Drill, "淬火军令", $"所选部队伤害 +{DrillPercent}%", 2,
                rarity: rarity);
        }

        private ArmyCard SupplyCard(CardRarity rarity = CardRarity.Rare)
        {
            return new ArmyCard(CardKind.Supply, "渡口补给", $"金币 +{SupplyGold}  ·  士气 +{RewardHealth()}", 0,
                rarity: rarity);
        }

        private ArmyCard RallyCard(int morale)
        {
            return new ArmyCard(CardKind.Rally, "誓火重燃", $"士气 +{morale}  ·  免费", 0, rarity: CardRarity.Rare);
        }

        public ArmyCard RewardCard(int index)
        {
            int picks = Math.Max(4, Config.units.Length);
            switch (index)
            {
                case 0:
                    return RecruitCard((WaveIndex + 1) % picks);
                case 1:
                    return DrillCard(WaveIndex >= 2 ? CardRarity.Rare : CardRarity.Uncommon);
                case 2:
                    return WaveIndex >= 1 && WaveIndex % 2 == 1
                        ? RallyCard(Math.Max(2, RewardHealth() / 2))
                        : SupplyCard();
                default:
                    return null;
            }
        }

        private int ReinforcementUnit()
        {
            int unit = rewards.Next(Config.units.Length);
            return unit;
        }

        private bool TakeRewardCard(int index)
        {
            ArmyCard card = RewardCard(index);
            if (card == null)
                return false;
            hand.Add(card);
            hand.Add(RecruitCard(ReinforcementUnit()));
            return true;
        }

        public bool CanPlayCard(int handIndex, int target)
        {
            if (Phase != RunPhase.Build || handIndex < 0 || handIndex >= hand.Count)
                return false;
            ArmyCard card = hand[handIndex];
            if (Gold < card.Cost)
                return false;
            if (card.Kind == CardKind.Supply || card.Kind == CardKind.Rally)
                return target == -1;
            if (!ValidSlot(target))
                return false;
            UnitSlot unit = Board[target];
            if (card.Kind == CardKind.Drill)
                return unit != null;
            return unit == null || (unit.UnitIndex == card.UnitIndex && unit.Rank == 1);
        }

        public bool PlayCard(int handIndex, int target)
        {
            if (Phase != RunPhase.Build || handIndex < 0 || handIndex >= hand.Count)
                return false;
            ArmyCard card = hand[handIndex];
            if (Gold < card.Cost)
                return Fail("金币不足，无法打出这张牌。");
            if (!CanPlayCard(handIndex, target))
                return Fail(card.Kind == CardKind.Drill
                    ? "军令需要一支已部署的部队。"
                    : "请选择空位或同类一阶部队。");

            if (card.Kind == CardKind.Recruit)
            {
                UnitSlot unit = Board[target];
                if (unit == null)
                {
                    if (!Purchase(target, card.UnitIndex))
                        return false;
                }
                else
                {
                    Gold -= card.Cost;
                    unit.Rank++;
                    ResetUnit(unit);
                    RecomputeRally();
                    Status = $"同名牌已融合，{card.Title}升到 {unit.Rank} 阶。";
                }
            }
            else if (card.Kind == CardKind.Drill)
            {
                UnitSlot unit = Board[target];
                drills.TryGetValue(unit, out int stacks);
                drills[unit] = stacks + 1;
                Gold -= card.Cost;
                RecomputeRally();
                Status = $"{UnitAt(unit).name}已强化，伤害 {AttackDamage(unit)}。";
            }
            else if (card.Kind == CardKind.Supply)
            {
                int moraleRestored = Math.Min(Config.startingHealth - Health, RewardHealth());
                Gold += SupplyGold;
                Health += moraleRestored;
                Status = $"已使用渡口补给，金币 +{SupplyGold}，士气 +{moraleRestored}。";
            }
            else
            {
                int moraleRestored = Math.Min(Config.startingHealth - Health, Math.Max(1, RewardHealth() / 2));
                Health += moraleRestored;
                Status = $"誓火重燃，士气 +{moraleRestored}。";
            }

            hand.RemoveAt(handIndex);
            return true;
        }

        private float CardDamageBonus(UnitSlot unit)
        {
            return drills.TryGetValue(unit, out int stacks) ? stacks * DrillPercent / 100f : 0f;
        }

        private void MergeCardBonuses(UnitSlot source, UnitSlot target)
        {
            if (!drills.TryGetValue(source, out int sourceStacks))
                return;
            drills.TryGetValue(target, out int targetStacks);
            drills[target] = targetStacks + sourceStacks;
            drills.Remove(source);
        }
    }
}
