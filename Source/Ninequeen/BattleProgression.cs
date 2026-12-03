using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed partial class BattleSim
    {
        internal const int MaxRewardChoices = 3;
        private const int RewardRerollCost = 10;
        private const string RewardPrompt = "选择一张卡加入手牌，其余进入弃牌堆。";

        private readonly Dictionary<string, CardSpec> carriedCards = new Dictionary<string, CardSpec>(StringComparer.Ordinal);
        private readonly List<CardSpec> rewardChoices = new List<CardSpec>(MaxRewardChoices);

        public int TotalGoldEarned { get; private set; }
        public int TomesPlayed { get; private set; }
        public IReadOnlyList<CardSpec> RewardChoices { get; }
        public event Action<int> OnGoldEarned;

        public int DeckCount
        {
            get
            {
                int count = drawPile.Count + discardPile.Count;
                foreach (CardSpec card in hand)
                    if (!card.isTemporarySpell && (card.type != CardType.Princess || (card.allowPrincessStacking && Grid.HasPrincess))) count++;
                return count;
            }
        }

        internal void EarnGold(int amount)
        {
            if (amount <= 0) return;
            int previous = Gold;
            Gold = SaturatingAdd(Gold, amount);
            int received = Gold - previous;
            TotalGoldEarned = SaturatingAdd(TotalGoldEarned, received);
            if (received > 0) OnGoldEarned?.Invoke(received);
        }

        internal uint NextBattleSeed() { return rng.NextUInt(); }

        private bool OfferRewards()
        {
            rewardChoices.Clear();
            var candidates = new List<CardSpec>();
            var ids = new HashSet<string>(StringComparer.Ordinal);

            void PickFrom(List<CardSpec> cards, bool sameFactionOnly)
            {
                AddRewardCandidates(candidates, ids, cards, sameFactionOnly);
                candidates.Sort((left, right) => string.CompareOrdinal(left.id, right.id));
                while (candidates.Count > 0 && rewardChoices.Count < MaxRewardChoices)
                {
                    int pick = rng.Next(candidates.Count);
                    rewardChoices.Add(candidates[pick]);
                    candidates.RemoveAt(pick);
                }
            }

            PickFrom(stage.pool, false);
            if (rewardChoices.Count < MaxRewardChoices) PickFrom(stage.cardCatalog, true);
            if (rewardChoices.Count == 0) return false;

            Phase = BattlePhase.Reward;
            Status = RewardPrompt;
            return true;
        }

        private bool IsRewardCard(StageSpec config, CardSpec card, BattleGrid board = null)
        {
            if (card == null || card.isTemporarySpell || string.IsNullOrEmpty(card.id) || !IsCardTypeAllowed(config, card.type)) return false;
            if (card.type != CardType.Princess) return true;
            board = board ?? Grid;
            return card.allowPrincessStacking && board.HasPrincess && board.CanStack(board.PrincessPos, card);
        }

        private void AddRewardCandidates(List<CardSpec> candidates, HashSet<string> ids, List<CardSpec> cards,
            bool sameFactionOnly)
        {
            foreach (CardSpec card in cards)
            {
                if (!IsRewardCard(stage, card)) continue;
                if (sameFactionOnly && !string.Equals(card.faction, stage.faction, StringComparison.Ordinal)) continue;
                if (ids.Add(card.id)) candidates.Add(card);
            }
        }

        public int GetRewardRerollCost() => RewardRerollCost;

        public ActionResult RerollRewards()
        {
            if (Phase != BattlePhase.Reward) return ActionResult.WrongPhase;
            if (Gold < RewardRerollCost) return ActionResult.NotEnoughGold;

            var candidates = new List<CardSpec>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            AddRewardCandidates(candidates, ids, stage.pool, sameFactionOnly: false);
            AddRewardCandidates(candidates, ids, stage.cardCatalog, sameFactionOnly: true);
            candidates.Sort((left, right) => string.CompareOrdinal(left.id, right.id));
            var alternatives = candidates.FindAll(candidate => !rewardChoices.Exists(offered => offered.id == candidate.id));
            if (alternatives.Count == 0) return ActionResult.DeckEmpty;

            CardSpec replacement = alternatives[rng.Next(alternatives.Count)];
            OfferRewards();
            if (!rewardChoices.Exists(offered => offered.id == replacement.id))
                rewardChoices[rng.Next(rewardChoices.Count)] = replacement;
            TrySpendGold(RewardRerollCost);
            return ActionResult.Ok;
        }

        public ActionResult ChooseReward(int choiceIndex)
        {
            if (Phase != BattlePhase.Reward) return ActionResult.WrongPhase;
            if (choiceIndex < 0 || choiceIndex >= rewardChoices.Count) return ActionResult.InvalidTarget;

            // The selected reward is this transition's single hand gain.
            PrepareNextWave(drawCount: 0);
            hand.Add(rewardChoices[choiceIndex]);
            for (int i = 0; i < rewardChoices.Count; i++)
                if (i != choiceIndex) discardPile.Add(rewardChoices[i]);
            rewardChoices.Clear();
            return ActionResult.Ok;
        }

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
            int maxHealth = Math.Max(1, (int)Math.Round(card.BaseHealthAtLevel(cell.level) *
                (1f + cell.permanentHealthFraction) * (1f + cell.permanentStatFraction)));
            if (cell.Health > 0) cell.Health = Math.Max(1, Math.Min(maxHealth, cell.Health + maxHealth - cell.MaxHealth));
            cell.MaxHealth = maxHealth;
            if (card.type == CardType.Troop) cell.actualUnitCount += Math.Max(1, card.baseUnitCount);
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

        private static bool IsCardTypeAllowed(StageSpec config, CardType type)
        {
            return !Enum.TryParse(config.RuleText(RuleType.BanCardType), out CardType banned) || banned != type;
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
                    var tomes = stage.pool.FindAll(candidate =>
                        candidate.type == CardType.Tome && !candidate.isTemporarySpell && IsCardTypeAllowed(stage, candidate.type));
                    if (tomes.Count == 0 || count == 0) return ActionResult.DeckEmpty;
                    RemoveCard(cell);
                    for (int i = 0; i < count; i++) hand.Add(tomes[rng.Next(tomes.Count)]);
                    break;
                case "investment":
                    if (!IsFightingCard(cell.Card) && cell.Card?.type != CardType.Princess)
                        return ActionResult.InvalidTarget;
                    int cost = Math.Max(0, card.cost);
                    if (Gold < cost) return ActionResult.NotEnoughGold;
                    TrySpendGold(cost);
                    cell.permanentStatFraction += card.effectPower;
                    break;
                case "mortgage":
                    if (!cell.Occupied || cell.Card.type == CardType.Princess)
                        return ActionResult.InvalidTarget;
                    int gold = count * cell.level;
                    RemoveCard(cell);
                    EarnGold(gold);
                    break;
                case "pawn":
                    // The campaign requires one living player-controlled princess at all times.
                    if (!cell.Occupied || cell.Card.type == CardType.Princess)
                        return ActionResult.InvalidTarget;
                    int refund = Math.Max(0, AtLevel(card.pawnReturns, cell.level,
                        cell.level <= 1 ? 12 : cell.level == 2 ? 25 : 45));
                    RemoveCard(cell);
                    cell.Enchantment = null;
                    cell.enchantStacks.Clear();
                    EarnGold(refund);
                    break;
                case "gold_splash":
                    if (!cell.Occupied) return ActionResult.InvalidTarget;
                    int offering = Math.Max(0, card.cost);
                    if (!TrySpendGold(offering)) return ActionResult.NotEnoughGold;
                    AddPermanentHealthAndAttack(cell, card.effectPower);
                    RecomputeAuras();
                    break;
                default:
                    return ActionResult.InvalidTarget;
            }
            return ActionResult.Ok;
        }

        private void ApplyWaveIncome(int clearGold)
        {
            EarnGold(clearGold);
            LastAnnualIncome = Math.Max(0, stage.annualGoldIncome);
            EarnGold(LastAnnualIncome);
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
            foreach (var copy in copies) AddPermanentEnchantment(copy.Key, copy.Value);
            RecomputeAuras();
        }
    }
}
