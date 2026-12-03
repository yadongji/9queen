using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    /// <summary>Optional atomic opening. Null on every legacy stage.</summary>
    public sealed class StageInitialSetup
    {
        public InitialPlacement[] placements = Array.Empty<InitialPlacement>();
        public string[] hand = Array.Empty<string>();
    }

    public sealed class InitialPlacement
    {
        public string cardId = "";
        public int x, y;
        public int actualUnitCount;
    }

    public sealed class Adventure18Loadout
    {
        public string faction = "", princess = "", troop = "";
        public string[] hand = Array.Empty<string>();
        public string[] deck = Array.Empty<string>();
    }

    /// <summary>Mode data only. Enemy/card panels always come from the existing catalog.</summary>
    public sealed class Adventure18Config
    {
        public string id = "adventure-18y";
        public string title = "18年冒险";
        public int startGold = 20, annualGoldIncome = 10, expandEvery = 1;
        public int drawPerWave = 2, handKeepLimit = 2, initialTroopCount = 5;
        public Adventure18Loadout[] loadouts = Array.Empty<Adventure18Loadout>();
        public WaveSpec[] waves = Array.Empty<WaveSpec>();
    }

    public static class Adventure18Factory
    {
        public static StageSpec CreateStage(Adventure18Config config, StageSpec contentTemplate, string factionId, uint seed)
        {
            if (config == null || contentTemplate == null) throw new ArgumentNullException("Adventure content is missing.");
            if (string.IsNullOrEmpty(config.id) || config.waves == null || config.waves.Length != 18 ||
                config.startGold != 20 || config.annualGoldIncome != 10 || config.initialTroopCount != 5 || config.handKeepLimit != 2)
                throw new ArgumentException("Adventure 18Y requires eighteen waves and the standard opening/economy.");
            if (factionId != "void" && factionId != "greed" && factionId != "tower")
                throw new ArgumentException("Adventure 18Y supports Void, Greed and Tower.", nameof(factionId));
            Adventure18Loadout loadout = null;
            foreach (Adventure18Loadout candidate in config.loadouts)
                if (candidate != null && candidate.faction == factionId)
                {
                    if (loadout != null) throw new ArgumentException("Duplicate adventure faction loadout.");
                    loadout = candidate;
                }
            if (loadout == null || loadout.hand == null || loadout.hand.Length != 4 || loadout.deck == null)
                throw new ArgumentException("Adventure loadout requires four fixed ordinary hand cards.");

            var stage = new StageSpec
            {
                id = config.id + "-" + factionId, title = config.title,
                brief = "前五年发育；第6、12、18年迎接节点考题。", faction = factionId, seed = seed,
                startGold = config.startGold, annualGoldIncome = config.annualGoldIncome,
                expandEvery = config.expandEvery, startingHand = 4, drawPerWave = config.drawPerWave,
                handKeepLimit = config.handKeepLimit, battlefield = contentTemplate.battlefield,
                rerollBaseCost = contentTemplate.rerollBaseCost, rerollStepCost = contentTemplate.rerollStepCost,
                refitCost = contentTemplate.refitCost, refitHealFraction = contentTemplate.refitHealFraction,
                wellSellGold = contentTemplate.wellSellGold,
                intro = "公主与一营守军已就位，十八年的冒险即将开始。", outro = "第十八年决战告捷。"
            };
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (CardSpec card in contentTemplate.cardCatalog)
                if (card != null && ids.Add(card.id)) stage.cardCatalog.Add(card);
            foreach (CardSpec card in contentTemplate.pool)
                if (card != null && ids.Add(card.id)) stage.cardCatalog.Add(card);
            stage.factions.AddRange(contentTemplate.factions);
            foreach (CardSpec card in stage.cardCatalog)
                if (card.faction == factionId && !card.isTemporarySpell) stage.pool.Add(card);
            if (stage.pool.Count != 9) throw new ArgumentException("Adventure faction must have exactly nine ordinary cards.");

            CardSpec princess = Required(stage, loadout.princess, factionId);
            CardSpec troop = Required(stage, loadout.troop, factionId);
            if (princess.type != CardType.Princess || troop.type != CardType.Troop)
                throw new ArgumentException("Adventure opening requires a princess and a troop camp.");
            var fixedIds = new HashSet<string>(StringComparer.Ordinal) { princess.id, troop.id };
            foreach (string id in loadout.hand)
            {
                CardSpec card = Required(stage, id, factionId);
                if (card.type == CardType.Princess || !fixedIds.Add(id)) throw new ArgumentException("Opening hand cards must be distinct non-princess cards.");
            }
            var deckIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string configuredId in loadout.deck)
            {
                // Keep the shipped adventure roster/curve file unchanged when a
                // faction's ninth ordinary card is replaced by its new version.
                string id = factionId == "tower" && configuredId == "chain_lightning"
                    ? "arcane_deconstruct" : configuredId;
                CardSpec card = Required(stage, id, factionId);
                // One extra upgrade copy may be in the draw pile; no second main princess is created.
                if (card.type == CardType.Princess && (id != princess.id || !card.allowPrincessStacking))
                    throw new ArgumentException("Princess draw copies require the existing stacking rule.");
                if (!deckIds.Add(id) || (fixedIds.Contains(id) && card.type != CardType.Princess))
                    throw new ArgumentException("Adventure remaining deck must not duplicate free opening cards.");
                stage.deck.Add(id);
            }
            foreach (CardSpec card in stage.pool)
                if (card.type != CardType.Princess && !fixedIds.Contains(card.id) && !deckIds.Contains(card.id))
                    throw new ArgumentException("A remaining faction card is absent from the adventure deck.");
            stage.initialSetup = new StageInitialSetup
            {
                placements = new[]
                {
                    new InitialPlacement { cardId = princess.id, x = 2, y = 2 },
                    new InitialPlacement { cardId = troop.id, x = 2, y = 1, actualUnitCount = config.initialTroopCount }
                },
                hand = (string[])loadout.hand.Clone()
            };
            foreach (WaveSpec wave in config.waves)
            {
                if (wave == null || wave.clearGold != 0 || !PositiveFiniteScale(wave.healthScale) || !PositiveFiniteScale(wave.damageScale))
                    throw new ArgumentException("Adventure waves require positive finite HP/attack multipliers and cannot override annual income.");
                int total = 0;
                foreach (WaveEntry entry in wave.Entries())
                {
                    if (entry == null || entry.count <= 0 || !AllowedEnemy(entry.id)) throw new ArgumentException("Invalid adventure roster.");
                    total += entry.count;
                }
                if (total <= 0) throw new ArgumentException("Adventure wave is empty.");
                stage.waves.Add(wave);
            }
            return stage;
        }

        private static CardSpec Required(StageSpec stage, string id, string faction)
        {
            CardSpec card = stage.FindCard(id);
            if (card == null || card.faction != faction || card.isTemporarySpell) throw new ArgumentException("Invalid adventure loadout card: " + id);
            return card;
        }

        private static bool PositiveFiniteScale(float scale) => scale > 0f && !float.IsNaN(scale) && !float.IsInfinity(scale);

        private static bool AllowedEnemy(string id) => id == "soul" || id == "spear" || id == "swarm_raider" ||
            id == "colossus" || id == "deadeye" || id == "giant_elite";
    }

    public sealed partial class BattleSim
    {
        private void InitializePreparedOpening(StageInitialSetup setup)
        {
            if (setup.placements == null || setup.hand == null || setup.placements.Length != 2 || setup.hand.Length != 4)
                throw new ArgumentException("A standard opening requires two occupied cells and four ordinary cards.");
            foreach (InitialPlacement placement in setup.placements)
            {
                CardSpec card = stage.FindCard(placement.cardId);
                if (card == null || card.isTemporarySpell || card.faction != stage.faction ||
                    (card.type != CardType.Princess && card.type != CardType.Troop)) throw new ArgumentException("Invalid initial placement.");
                var pos = new GridPos(placement.x, placement.y);
                if (!Grid.CanPlace(pos, card, out string reason)) throw new ArgumentException(reason);
                GridCell cell = Grid.Place(pos, card);
                cell.level = 1;
                cell.Health = cell.MaxHealth = Math.Max(1, card.BaseHealthAtLevel(1));
                if (card.type == CardType.Troop)
                {
                    if (placement.actualUnitCount != 5) throw new ArgumentException("The initial troop camp has exactly five soldiers.");
                    cell.actualUnitCount = placement.actualUnitCount;
                }
                Units.Add(new FriendlyUnit { Card = card, Pos = pos, Cell = cell, Cooldown = card.interval });
            }
            if (!Grid.HasPrincess) throw new ArgumentException("The prepared opening must contain its main princess.");
            foreach (string id in setup.hand)
            {
                CardSpec card = stage.FindCard(id);
                if (card == null || card.isTemporarySpell || card.type == CardType.Princess || card.faction != stage.faction)
                    throw new ArgumentException("Invalid fixed opening hand.");
                hand.Add(card);
            }
            foreach (string id in stage.deck)
            {
                CardSpec card = stage.FindCard(id);
                if (card == null || card.isTemporarySpell || card.faction != stage.faction ||
                    (card.type == CardType.Princess && (!card.allowPrincessStacking || Grid.At(Grid.PrincessPos).Card.id != card.id)))
                    throw new ArgumentException("Invalid prepared draw pile.");
                drawPile.Add(card);
            }
            ShuffleDrawPile();
            RecomputeAuras();
            Status = "冒险布防：公主与五人守军已就位，选择四张起手牌的部署顺序。";
        }

        private static bool ValidAdventureSnapshot(RunSnapshot snap, StageSpec config)
        {
            if (config.initialSetup == null) return !snap.hasAdventurePhase;
            if (!snap.hasAdventurePhase || snap.stageId != config.id || snap.waveIndex < 0 || snap.waveIndex > config.waves.Count)
                return false;
            int rewards = snap.rewardChoices?.Count ?? 0;
            switch (snap.adventurePhase)
            {
                case BattlePhase.Build:
                    return snap.waveIndex < config.waves.Count && !snap.pendingExpansion && rewards == 0 && snap.princessHealth > 0;
                case BattlePhase.Expand:
                    return snap.waveIndex > 0 && snap.waveIndex < config.waves.Count && snap.pendingExpansion && rewards == 0 && snap.princessHealth > 0;
                case BattlePhase.Reward:
                    return snap.waveIndex > 0 && snap.waveIndex < config.waves.Count && !snap.pendingExpansion && rewards > 0 && snap.princessHealth > 0;
                case BattlePhase.Victory:
                    return snap.waveIndex == config.waves.Count && !snap.pendingExpansion && rewards == 0 && snap.princessHealth > 0;
                case BattlePhase.Defeat:
                    return snap.waveIndex < config.waves.Count && !snap.pendingExpansion && rewards == 0 && snap.princessHealth <= 0;
                default: return false; // A battle needs the full live simulator; progress snapshots are intermission-only.
            }
        }
    }
}
