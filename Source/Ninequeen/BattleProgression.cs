using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed partial class BattleSim
    {
        private readonly Dictionary<string, CardSpec> carriedCards = new Dictionary<string, CardSpec>(StringComparer.Ordinal);

        public int TotalGoldEarned { get; private set; }
        public int TomesPlayed { get; private set; }
        public event Action<int> OnGoldEarned;

        internal void EarnGold(int amount)
        {
            if (amount <= 0) return;
            Gold += amount;
            TotalGoldEarned += amount;
            OnGoldEarned?.Invoke(amount);
        }

        internal uint NextBattleSeed() { return rng.NextUInt(); }

        public int ActualUnitCount(GridPos pos)
        {
            GridCell cell = Grid.At(pos);
            if (cell?.Card?.type != CardType.Troop) return 0;
            int threshold = cell.Card.goldPerExtraUnit;
            return cell.actualUnitCount + (threshold > 0 ? Math.Max(0, Gold) / threshold : 0);
        }

        private static void StackCard(GridCell cell)
        {
            CardSpec card = cell.Card;
            cell.level++;
            int maxHealth = Math.Max(1, card.health + card.extraHealthPerUpgrade * card.UpgradeCount(cell.level));
            if (cell.Health > 0) cell.Health = Math.Max(1, Math.Min(maxHealth, cell.Health + maxHealth - cell.MaxHealth));
            cell.MaxHealth = maxHealth;
            if (card.type == CardType.Troop) cell.actualUnitCount += Math.Max(0, card.extraUnitsPerUpgrade);
        }

        private IEnumerable<GridCell> AdjacentAndCenter(GridPos pos)
        {
            yield return Grid.At(pos);
            foreach (GridPos neighbor in Grid.Neighbors(pos))
                yield return Grid.At(neighbor);
        }

        private static bool IsFightingCard(CardSpec card)
        {
            return card != null && (card.type == CardType.Troop || card.type == CardType.Tower);
        }

        private void RemoveCard(GridCell cell)
        {
            Units.RemoveAll(unit => unit.Pos == cell.Pos);
            cell.ClearCard();
            RecomputeAuras();
        }

        private bool CanBindTome(CardSpec card)
        {
            if (!stage.HasRule(RuleType.BanCardType)) return true;
            CardType banned;
            return !Enum.TryParse(stage.RuleText(RuleType.BanCardType), out banned) || banned != card.type;
        }

        private ActionResult PlayTargetedTome(CardSpec card, GridPos pos)
        {
            if (!Grid.IsUnlocked(pos)) return ActionResult.InvalidTarget;
            GridCell cell = Grid.At(pos);
            int count = Math.Max(0, (int)card.effectPower);

            switch (card.effect)
            {
                case "cross_banner":
                    bool applied = false;
                    foreach (GridCell target in AdjacentAndCenter(pos))
                    {
                        if (!IsFightingCard(target.Card)) continue;
                        target.permanentAttack += count;
                        target.permanentAttackFraction += card.secondaryPower;
                        applied = true;
                    }
                    if (!applied) return ActionResult.InvalidTarget;
                    break;
                case "sacrifice_tomes":
                    if (!cell.Occupied || cell.Card.type == CardType.Princess)
                        return ActionResult.InvalidTarget;
                    var tomes = stage.pool.FindAll(candidate => candidate.type == CardType.Tome && CanBindTome(candidate));
                    if (tomes.Count == 0 || count == 0) return ActionResult.DeckEmpty;
                    RemoveCard(cell);
                    for (int i = 0; i < count; i++) hand.Add(tomes[rng.Next(tomes.Count)]);
                    break;
                case "investment":
                    if (!IsFightingCard(cell.Card) && cell.Card?.type != CardType.Princess)
                        return ActionResult.InvalidTarget;
                    int cost = Math.Max(0, card.cost);
                    if (Gold < cost) return ActionResult.NotEnoughGold;
                    Gold -= cost;
                    cell.permanentStatFraction += card.effectPower;
                    break;
                case "mortgage":
                    if (!cell.Occupied || cell.Card.type == CardType.Princess)
                        return ActionResult.InvalidTarget;
                    int gold = count * cell.level;
                    RemoveCard(cell);
                    EarnGold(gold);
                    break;
                default:
                    return ActionResult.InvalidTarget;
            }
            return ActionResult.Ok;
        }

        private void ApplyWaveIncome(int clearGold)
        {
            EarnGold(clearGold);
            var copies = new List<KeyValuePair<GridCell, CardSpec>>();
            foreach (GridCell building in Grid.AllCells())
            {
                CardSpec card = building.Card;
                if (card?.type != CardType.Building) continue;
                float multiplier = card.EffectMultiplier(building.level);

                switch (card.effect)
                {
                    case "expand_squad":
                        foreach (GridPos pos in Grid.Neighbors(building.Pos))
                        {
                            GridCell target = Grid.At(pos);
                            if (target.Card?.type == CardType.Troop)
                                target.actualUnitCount += Math.Max(0, (int)(card.effectPower * multiplier));
                        }
                        break;
                    case "copy_enchant":
                        if (rng.NextUInt() / 4294967296.0 >= card.effectChance * multiplier) break;
                        var candidates = new List<KeyValuePair<GridCell, CardSpec>>();
                        foreach (GridPos pos in Grid.Neighbors(building.Pos))
                        {
                            GridCell target = Grid.At(pos);
                            foreach (var enchant in target.Enchantments(ResolveCard))
                                candidates.Add(new KeyValuePair<GridCell, CardSpec>(target, enchant.Key));
                        }
                        if (candidates.Count > 0)
                            copies.Add(candidates[rng.Next(candidates.Count)]);
                        break;
                    case "treasury":
                        float gold = card.effectPower * multiplier;
                        foreach (GridPos pos in Grid.Neighbors(building.Pos))
                        {
                            GridCell neighbor = Grid.At(pos);
                            if (neighbor.Card?.aura == "income")
                                gold += neighbor.Card.auraPower * neighbor.Card.EffectMultiplier(neighbor.level);
                        }
                        EarnGold((int)Math.Round(gold * (1f + building.permanentStatFraction)));
                        break;
                    case "gild_neighbors":
                        foreach (GridPos pos in Grid.Neighbors(building.Pos))
                        {
                            GridCell target = Grid.At(pos);
                            if (!IsFightingCard(target.Card) && target.Card?.type != CardType.Princess) continue;
                            target.permanentAttackSpeed += card.effectPower * multiplier;
                            target.permanentMoveSpeed += card.secondaryPower * multiplier;
                        }
                        break;
                }
            }
            foreach (var copy in copies) copy.Key.AddEnchantment(copy.Value);
            RecomputeAuras();
        }
    }
}
