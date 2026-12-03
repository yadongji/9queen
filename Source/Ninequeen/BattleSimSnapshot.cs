using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed partial class BattleSim
    {
        internal event Action SnapshotRestored;

        public RunSnapshot CaptureRunSnapshot()
        {
            var snap = new RunSnapshot
            {
                unlockMask = Grid.UnlockMask, pendingExpansion = Phase == BattlePhase.Expand,
                stageId = stage.id, waveIndex = WaveIndex, rerollCount = rerollCount,
                hasAdventurePhase = stage.initialSetup != null, adventurePhase = stage.initialSetup != null ? Phase : BattlePhase.Build,
                nodeIndex = nodeIndex, gold = Gold, rngState = rng.State, seed = rng.Seed,
                rngSteps = rng.Steps, totalGoldEarned = TotalGoldEarned, tomesPlayed = TomesPlayed,
                totalSpellsCast = TotalSpellsCast, spellsCastThisYear = SpellsCastThisYear,
                totalLibraryProcs = TotalLibraryProcs, lastLibraryProcs = LastLibraryProcs,
                temporarySpellsGeneratedThisYear = TemporarySpellsGeneratedThisYear,
                totalTemporarySpellsGenerated = TotalTemporarySpellsGenerated,
                deconstructionAutoStartDeferred = DeconstructionAutoStartDeferred,
                hasTowerPreparation = towerPreparationWaveIndex >= 0, towerPreparationWaveIndex = towerPreparationWaveIndex,
                hasLibrarySettlement = librarySettledWaveIndex >= 0, librarySettledWaveIndex = librarySettledWaveIndex,
                totalGoldSpent = TotalGoldSpent, hasUpkeepSettlement = upkeepSettledWaveIndex >= 0,
                upkeepSettledWaveIndex = upkeepSettledWaveIndex, lastUpkeepPaid = LastUpkeepPaid,
                lastUpkeepSkipped = LastUpkeepSkipped, totalUpkeepSkipped = TotalUpkeepSkipped,
                lastAnnualIncome = LastAnnualIncome, yearsStarted = YearsStarted,
                goldenPrincessUnlockedTotal = GoldenPrincessUnlockedTotal,
                firstGoldenPrincessYear = FirstGoldenPrincessYear, secondGoldenPrincessYear = SecondGoldenPrincessYear
            };
            if (Grid.HasPrincess)
            {
                snap.princessX = Grid.PrincessPos.X;
                snap.princessY = Grid.PrincessPos.Y;
                snap.princessHealth = PrincessHealth;
            }

            foreach (CardSpec card in hand) snap.hand.Add(card.id);
            foreach (CardSpec card in drawPile) snap.drawPile.Add(card.id);
            foreach (CardSpec card in discardPile) snap.discardPile.Add(card.id);
            foreach (CardSpec card in rewardChoices) snap.rewardChoices.Add(card.id);
            var ids = new HashSet<string>(snap.hand, StringComparer.Ordinal);
            ids.UnionWith(snap.drawPile);
            ids.UnionWith(snap.discardPile);
            ids.UnionWith(snap.rewardChoices);

            foreach (GridCell cell in Grid.AllCells())
            {
                if (!cell.Occupied && cell.Enchantment == null && cell.enchantStacks.Count == 0 && cell.inscribedSpells.Count == 0) continue;
                var saved = new CellSnapshot
                {
                    x = cell.Pos.X, y = cell.Pos.Y, cardId = cell.Card?.id ?? "",
                    enchantmentId = cell.Enchantment?.id ?? "",
                    enchantStacks = new Dictionary<string, int>(cell.enchantStacks),
                    health = cell.Health, maxHealth = cell.MaxHealth, actualUnitCount = cell.actualUnitCount, level = cell.level,
                    permanentAttack = cell.permanentAttack, permanentAttackFraction = cell.permanentAttackFraction,
                    permanentHealthFraction = cell.permanentHealthFraction,
                    permanentStatFraction = cell.permanentStatFraction, permanentAttackSpeed = cell.permanentAttackSpeed,
                    permanentMoveSpeed = cell.permanentMoveSpeed, inscribedSpells = new List<string>(cell.inscribedSpells)
                };
                snap.cells.Add(saved);
                ids.Add(saved.cardId);
                ids.Add(saved.enchantmentId);
                ids.UnionWith(saved.enchantStacks.Keys);
                ids.UnionWith(saved.inscribedSpells);
            }

            foreach (string id in ids)
            {
                CardSpec card = ResolveCard(id);
                if (card != null) snap.cardCatalog.Add(card.Copy());
            }
            return snap;
        }

        public ActionResult RestoreFromSnapshot(RunSnapshot snap, StageSpec nextNodeConfig)
        {
            if (snap == null || nextNodeConfig == null || snap.cells == null)
                return ActionResult.InvalidTarget;
            if (!ValidAdventureSnapshot(snap, nextNodeConfig)) return ActionResult.InvalidTarget;
            if (snap.totalGoldSpent < 0 || snap.lastUpkeepPaid < 0 || snap.lastUpkeepSkipped < 0 ||
                snap.totalUpkeepSkipped < 0 || snap.lastAnnualIncome < 0 || snap.yearsStarted < 0 ||
                snap.goldenPrincessUnlockedTotal < 0 || snap.firstGoldenPrincessYear < 0 || snap.secondGoldenPrincessYear < 0)
                return ActionResult.InvalidTarget;
            if (snap.totalSpellsCast < 0 || snap.spellsCastThisYear < 0 || snap.totalLibraryProcs < 0 || snap.lastLibraryProcs < 0 ||
                snap.temporarySpellsGeneratedThisYear < 0 || snap.totalTemporarySpellsGenerated < 0)
                return ActionResult.InvalidTarget;
            if (snap.spellsCastThisYear > Math.Max(snap.totalSpellsCast, snap.tomesPlayed) ||
                snap.lastLibraryProcs > snap.totalLibraryProcs || snap.temporarySpellsGeneratedThisYear > snap.totalTemporarySpellsGenerated)
                return ActionResult.InvalidTarget;

            bool sameStage = string.Equals(snap.stageId, nextNodeConfig.id, StringComparison.Ordinal);
            bool resumeWave = sameStage && snap.waveIndex > 0 && snap.waveIndex < nextNodeConfig.waves.Count;
            int pendingRewardCount = snap.rewardChoices?.Count ?? 0;
            if (pendingRewardCount > MaxRewardChoices || (pendingRewardCount > 0 && (!resumeWave || snap.pendingExpansion)))
                return ActionResult.InvalidTarget;

            var grid = new BattleGrid();
            int xOffset = 0;
            int yOffset = 0;
            uint unlockMask = snap.unlockMask;
            if (unlockMask == 0u)
            {
                if (!ValidLegacyBounds(snap.minX, snap.maxX) || !ValidLegacyBounds(snap.minY, snap.maxY))
                    return ActionResult.InvalidTarget;

                // 尽量将旧版初始 0..2 平移到新版中央 1..3，同时容纳已扩出的边界。
                xOffset = Math.Max(-snap.minX, Math.Min(1, BattleGrid.MaxSize - 1 - snap.maxX));
                yOffset = Math.Max(-snap.minY, Math.Min(1, BattleGrid.MaxSize - 1 - snap.maxY));
                for (int y = snap.minY; y <= snap.maxY; y++)
                    for (int x = snap.minX; x <= snap.maxX; x++)
                        unlockMask |= BattleGrid.Bit(new GridPos(x + xOffset, y + yOffset));
            }
            if (!grid.RestoreUnlockMask(unlockMask)) return ActionResult.InvalidTarget;

            var catalog = new Dictionary<string, CardSpec>(StringComparer.Ordinal);
            if (snap.cardCatalog != null)
                foreach (CardSpec card in snap.cardCatalog)
                    if (card != null && !string.IsNullOrEmpty(card.id)) catalog[card.id] = card.Copy();

            CardSpec Find(string id)
            {
                if (string.IsNullOrEmpty(id)) return null;
                CardSpec card;
                card = nextNodeConfig.FindCard(id) ?? (catalog.TryGetValue(id, out card) ? card : ResolveCard(id));
                if (card != null) catalog[id] = card;
                return card;
            }

            var restoredUnits = new List<FriendlyUnit>();
            var positions = new HashSet<GridPos>();
            foreach (CellSnapshot saved in snap.cells)
            {
                if (saved == null || float.IsNaN(saved.permanentHealthFraction) ||
                    float.IsInfinity(saved.permanentHealthFraction) || saved.permanentHealthFraction < 0f)
                    return ActionResult.InvalidTarget;
                var pos = new GridPos(saved.x + xOffset, saved.y + yOffset);
                if (!grid.IsUnlocked(pos) || !positions.Add(pos)) return ActionResult.InvalidTarget;
                GridCell cell = grid.At(pos);

                if (!string.IsNullOrEmpty(saved.cardId))
                {
                    CardSpec card = Find(saved.cardId);
                    if (card == null || card.type == CardType.Enchantment || card.type == CardType.Tome ||
                        (card.type == CardType.Princess && grid.HasPrincess))
                        return ActionResult.InvalidTarget;
                    grid.Place(pos, card);
                    cell.MaxHealth = Math.Max(1, saved.maxHealth);
                    cell.Health = Math.Max(0, Math.Min(cell.MaxHealth, saved.health));
                    if (saved.level > 0) cell.level = saved.level;
                    if (card.type == CardType.Troop && saved.actualUnitCount > 0)
                        cell.actualUnitCount = saved.actualUnitCount;
                    cell.permanentAttack = saved.permanentAttack;
                    cell.permanentAttackFraction = saved.permanentAttackFraction;
                    cell.permanentHealthFraction = saved.permanentHealthFraction;
                    cell.permanentStatFraction = saved.permanentStatFraction;
                    cell.permanentAttackSpeed = saved.permanentAttackSpeed;
                    cell.permanentMoveSpeed = saved.permanentMoveSpeed;
                    restoredUnits.Add(new FriendlyUnit { Card = card, Pos = pos, Cell = cell, Cooldown = card.interval });
                }

                var stacks = saved.enchantStacks == null
                    ? new Dictionary<string, int>() : new Dictionary<string, int>(saved.enchantStacks);
                if (!string.IsNullOrEmpty(saved.enchantmentId) && !stacks.ContainsKey(saved.enchantmentId))
                    stacks.Add(saved.enchantmentId, 1);
                foreach (var entry in stacks)
                {
                    CardSpec enchant = Find(entry.Key);
                    if (!IsPersistentEnchantment(enchant) || entry.Value <= 0)
                        return ActionResult.InvalidTarget;
                    cell.enchantStacks.Add(entry.Key, entry.Value);
                    cell.Enchantment = enchant;
                }
                if (saved.inscribedSpells != null && saved.inscribedSpells.Count > 0)
                {
                    if (!IsTowerPrincipal(cell.Card) && !(cell.Card?.id == "djinn_attendant" &&
                        cell.Card.faction == "tower" && cell.Card.type == CardType.Troop)) return ActionResult.InvalidTarget;
                    foreach (string id in saved.inscribedSpells)
                    {
                        if (!IsTowerTemporarySpell(Find(id))) return ActionResult.InvalidTarget;
                        cell.inscribedSpells.Add(id);
                    }
                }
            }

            var restoredHand = new List<CardSpec>();
            var restoredDraw = new List<CardSpec>();
            var restoredDiscard = new List<CardSpec>();
            bool RestorePile(List<string> ids, List<CardSpec> cards, bool allowPrincess, bool allowTemporary = false)
            {
                if (ids == null) return false;
                foreach (string id in ids)
                {
                    CardSpec card = Find(id);
                    if (card == null) return false;
                    if (card.isTemporarySpell && (!allowTemporary || !IsTowerTemporarySpell(card))) return false;
                    if (card.type == CardType.Princess && !allowPrincess &&
                        !(card.allowPrincessStacking && grid.HasPrincess &&
                          grid.At(grid.PrincessPos).Card.id == card.id)) continue;
                    cards.Add(card);
                }
                return true;
            }

            if (!RestorePile(snap.hand, restoredHand, !grid.HasPrincess, allowTemporary: true) ||
                !RestorePile(snap.drawPile, restoredDraw, false) ||
                !RestorePile(snap.discardPile ?? new List<string>(), restoredDiscard, false))
                return ActionResult.InvalidTarget;

            var restoredRewards = new List<CardSpec>(pendingRewardCount);
            if (pendingRewardCount > 0)
            {
                if (!grid.HasPrincess) return ActionResult.InvalidTarget;
                var rewardIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in snap.rewardChoices)
                {
                    CardSpec card = Find(id);
                    if (!IsRewardCard(nextNodeConfig, card, grid) || !rewardIds.Add(id))
                        return ActionResult.InvalidTarget;
                    restoredRewards.Add(card);
                }
            }

            if (grid.HasPrincess)
            {
                GridCell princess = grid.At(grid.PrincessPos);
                princess.Health = Math.Max(0, Math.Min(princess.MaxHealth, snap.princessHealth));
            }
            else if (!restoredHand.Exists(card => card.type == CardType.Princess))
            {
                CardSpec princess = nextNodeConfig.pool.Find(card => card.type == CardType.Princess);
                if (princess != null) restoredHand.Insert(0, princess);
            }

            if (snap.deconstructionAutoStartDeferred && (!sameStage || !grid.HasPrincess ||
                !IsTowerPrincipal(grid.At(grid.PrincessPos).Card) ||
                !restoredHand.Exists(card => card.isTemporarySpell) ||
                (snap.hasAdventurePhase && snap.adventurePhase != BattlePhase.Build)))
                return ActionResult.InvalidTarget;

            stage = nextNodeConfig;
            RegisterDefaultEnemies();
            Grid = grid;
            Units = restoredUnits;
            Enemies.Clear();
            pending.Clear();
            pendingWaveModifiers.Clear();
            activeWaveModifiers.Clear();
            pendingIndex = spawnSeq = waveTotal = waveKills = 0;
            rerollCount = sameStage ? Math.Max(0, snap.rerollCount) : 0;
            spawnTimer = accumulator = elapsed = 0f;
            bossDefeated = false;
            WaveIndex = snap.hasAdventurePhase ? snap.waveIndex : resumeWave ? snap.waveIndex : 0;
            Gold = snap.gold;
            TotalGoldEarned = snap.totalGoldEarned;
            TotalGoldSpent = snap.totalGoldSpent;
            upkeepSettledWaveIndex = sameStage && snap.hasUpkeepSettlement ? snap.upkeepSettledWaveIndex : -1;
            LastUpkeepPaid = snap.lastUpkeepPaid;
            LastUpkeepSkipped = snap.lastUpkeepSkipped;
            TotalUpkeepSkipped = snap.totalUpkeepSkipped;
            LastAnnualIncome = snap.lastAnnualIncome;
            YearsStarted = snap.yearsStarted;
            GoldenPrincessUnlockedTotal = snap.goldenPrincessUnlockedTotal;
            FirstGoldenPrincessYear = snap.firstGoldenPrincessYear;
            SecondGoldenPrincessYear = snap.secondGoldenPrincessYear;
            TomesPlayed = Math.Max(snap.totalSpellsCast, snap.tomesPlayed);
            SpellsCastThisYear = sameStage ? snap.spellsCastThisYear : 0;
            TotalLibraryProcs = snap.totalLibraryProcs;
            LastLibraryProcs = snap.lastLibraryProcs;
            TemporarySpellsGeneratedThisYear = snap.temporarySpellsGeneratedThisYear;
            TotalTemporarySpellsGenerated = snap.totalTemporarySpellsGenerated;
            DeconstructionAutoStartDeferred = snap.deconstructionAutoStartDeferred;
            towerPreparationWaveIndex = sameStage && snap.hasTowerPreparation ? snap.towerPreparationWaveIndex : -1;
            librarySettledWaveIndex = sameStage && snap.hasLibrarySettlement ? snap.librarySettledWaveIndex : -1;
            nodeIndex = snap.nodeIndex;
            rng.Reset(snap.seed == 0u ? stage.seed : snap.seed, snap.rngState, snap.rngSteps);
            carriedCards.Clear();
            foreach (var entry in catalog) carriedCards.Add(entry.Key, entry.Value);

            hand.Clear();
            hand.AddRange(restoredHand);
            drawPile.Clear();
            drawPile.AddRange(restoredDraw);
            discardPile.Clear();
            discardPile.AddRange(restoredDiscard);
            rewardChoices.Clear();
            rewardChoices.AddRange(restoredRewards);
            RecomputeAuras();
            if (snap.hasAdventurePhase && (snap.adventurePhase == BattlePhase.Victory || snap.adventurePhase == BattlePhase.Defeat))
            {
                Phase = snap.adventurePhase;
                Status = Phase == BattlePhase.Victory ? "十八年冒险已通关。" : "冒险已结束：公主被击败。";
            }
            else if (rewardChoices.Count > 0)
            {
                Phase = BattlePhase.Reward;
                Status = RewardPrompt;
            }
            else
            {
                bool resumeExpansion = resumeWave && snap.pendingExpansion && Grid.HasLockedCells;
                Phase = resumeExpansion ? BattlePhase.Expand : BattlePhase.Build;
                Status = resumeExpansion ? "扩张回合：点击一块相邻的锁定地块。" : "已恢复上一节点的战场。";
            }
            BeginTowerPreparation();
            SnapshotRestored?.Invoke();
            return ActionResult.Ok;
        }

        private static bool ValidLegacyBounds(int min, int max)
        {
            return min <= 0 && max >= BattleGrid.StartSize - 1 && (long)max - min < BattleGrid.MaxSize;
        }

        internal CardSpec ResolveCard(string cardId)
        {
            CardSpec card;
            return stage.FindCard(cardId) ?? (cardId != null && carriedCards.TryGetValue(cardId, out card) ? card : null);
        }
    }
}
