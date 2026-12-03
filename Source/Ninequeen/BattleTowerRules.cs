using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed partial class BattleSim
    {
        private int towerPreparationWaveIndex = -1;
        private int librarySettledWaveIndex = -1;
        public int TotalSpellsCast => TomesPlayed;
        public int SpellsCastThisYear { get; private set; }
        public int TotalLibraryProcs { get; private set; }
        public int LastLibraryProcs { get; private set; }
        public int TemporarySpellsGeneratedThisYear { get; private set; }
        public int TotalTemporarySpellsGenerated { get; private set; }
        internal bool DeconstructionAutoStartDeferred { get; private set; }
        public int NonTemporaryHandCount
        {
            get { int count = 0; foreach (CardSpec card in hand) if (!card.isTemporarySpell) count++; return count; }
        }

        private static bool IsTowerPrincipal(CardSpec card) => card?.type == CardType.Princess &&
            card.id == "tower_princess" && card.faction == "tower";
        private static bool IsTowerTemporarySpell(CardSpec card) => card?.type == CardType.Tome &&
            card.isTemporarySpell && card.faction == "tower" &&
            (card.effect == "tower_thunder" || card.effect == "tower_frost" ||
             card.effect == "tower_shield" || card.effect == "tower_mana" || card.effect == "tower_chain_burst");
        private static bool IsLibraryEnchantment(CardSpec card) => card != null && !card.isTemporarySpell &&
            (card.type == CardType.Enchantment || (card.type == CardType.Tome && card.effect == "tower_chain"));
        // Prayer keeps its original permanent stat counters. This extra record enables
        // resonance/save restoration, without adding prayer to the library's old roll pool.
        private static bool IsPersistentEnchantment(CardSpec card) => IsLibraryEnchantment(card) ||
            (card?.type == CardType.Tome && !card.isTemporarySpell && card.effect == "holy_prayer");

        private List<CardSpec> TowerTemporaryPool(CardSpec princess)
        {
            var pool = new List<CardSpec>();
            foreach (string id in princess?.temporarySpellPool ?? Array.Empty<string>())
            {
                CardSpec card = ResolveCard(id);
                if (IsTowerTemporarySpell(card)) pool.Add(card);
            }
            return pool;
        }

        private void GenerateTemporarySpells(List<CardSpec> pool, int count)
        {
            for (int i = 0; i < count; i++)
            {
                hand.Add(pool[rng.Next(pool.Count)]);
                TemporarySpellsGeneratedThisYear = SaturatingAdd(TemporarySpellsGeneratedThisYear, 1);
                TotalTemporarySpellsGenerated = SaturatingAdd(TotalTemporarySpellsGenerated, 1);
            }
        }

        private void AddInscription(GridCell target, string spellId)
        {
            target.inscribedSpells.Add(spellId);
            // Only the direct gain fans out. A replicated gain never re-enters this method.
            foreach (GridPos pos in Grid.Neighbors(target.Pos))
            {
                GridCell djinn = Grid.At(pos);
                if (djinn.Card?.id == "djinn_attendant") djinn.inscribedSpells.Add(spellId);
            }
        }

        private static void ApplyPermanentEnchantment(GridCell target, CardSpec card)
        {
            target.AddEnchantment(card);
            if (card.effect != "holy_prayer") return;
            target.permanentAttackSpeed += card.effectPower;
            target.permanentMoveSpeed += card.secondaryPower;
        }

        private void AddPermanentEnchantment(GridCell target, CardSpec card)
        {
            ApplyPermanentEnchantment(target, card);
            foreach (GridPos pos in Grid.Neighbors(target.Pos))
            {
                GridCell djinn = Grid.At(pos);
                if (djinn.Card?.id == "djinn_attendant") ApplyPermanentEnchantment(djinn, card);
            }
        }

        /// <summary>Free spells use the level at preparation entry, independently of pre-battle library rolls.</summary>
        private void BeginTowerPreparation()
        {
            if (Phase != BattlePhase.Build || towerPreparationWaveIndex == WaveIndex) return;
            towerPreparationWaveIndex = WaveIndex;
            SpellsCastThisYear = 0;
            LastLibraryProcs = 0;
            TemporarySpellsGeneratedThisYear = 0;
            DeconstructionAutoStartDeferred = false;
            ClearTemporaryHand();

            GridCell heroCell = Grid.HasPrincess ? Grid.At(Grid.PrincessPos) : null;
            CardSpec hero = heroCell?.Card ?? hand.Find(card => card.type == CardType.Princess);
            if (IsTowerPrincipal(hero))
            {
                int level = heroCell?.level ?? Math.Max(1, hero.level);
                List<CardSpec> pool = TowerTemporaryPool(hero);
                int count = Math.Max(0, AtLevel(hero.generatedSpellsByLevel, level, level));
                if (pool.Count > 0) GenerateTemporarySpells(pool, count);
            }
        }

        private void ClearTemporaryHand() => hand.RemoveAll(card => card.isTemporarySpell);

        private readonly struct LibraryChoice
        {
            internal readonly string Id;
            internal readonly bool Inscription;
            internal LibraryChoice(string id, bool inscription) { Id = id; Inscription = inscription; }
        }

        private void SettleArcaneLibraries()
        {
            if (librarySettledWaveIndex == WaveIndex) return;
            librarySettledWaveIndex = WaveIndex;
            LastLibraryProcs = 0;
            // Libraries, then their neighbors, are both ordered top-to-bottom and left-to-right.
            for (int row = 0; row < BattleGrid.MaxSize; row++)
                for (int column = 0; column < BattleGrid.MaxSize; column++)
                {
                    var source = new GridPos(column, row);
                    if (!Grid.IsUnlocked(source)) continue;
                    GridCell library = Grid.At(source);
                    if (library.Card?.effect != "arcane_library") continue;
                    int rolls = Math.Max(0, AtLevel(library.Card.libraryRollsByLevel, library.level, library.level));
                    float chance = Math.Max(0f, Math.Min(1f, library.Card.effectChance));
                    for (int y = Math.Max(0, row - 1); y <= Math.Min(BattleGrid.MaxSize - 1, row + 1); y++)
                        for (int x = Math.Max(0, column - 1); x <= Math.Min(BattleGrid.MaxSize - 1, column + 1); x++)
                        {
                            if (Math.Abs(x - column) + Math.Abs(y - row) != 1) continue;
                            var pos = new GridPos(x, y);
                            if (!Grid.IsUnlocked(pos)) continue;
                            GridCell target = Grid.At(pos);
                            var choices = new List<LibraryChoice>();
                            foreach (string id in target.inscribedSpells)
                                if (IsTowerTemporarySpell(ResolveCard(id))) choices.Add(new LibraryChoice(id, true));
                            var enchantmentIds = new List<string>();
                            foreach (var effect in target.Enchantments(ResolveCard))
                                if (IsLibraryEnchantment(effect.Key)) enchantmentIds.Add(effect.Key.id);
                            enchantmentIds.Sort(StringComparer.Ordinal);
                            foreach (string id in enchantmentIds) choices.Add(new LibraryChoice(id, false));
                            if (choices.Count == 0) continue;
                            // The candidate snapshot is fixed for these rolls. Each success adds exactly one copy.
                            for (int roll = 0; roll < rolls; roll++)
                            {
                                if (rng.NextUInt() / 4294967296.0 >= chance) continue;
                                LibraryChoice choice = choices[rng.Next(choices.Count)];
                                if (choice.Inscription) AddInscription(target, choice.Id);
                                else AddPermanentEnchantment(target, ResolveCard(choice.Id));
                                LastLibraryProcs++;
                                TotalLibraryProcs = SaturatingAdd(TotalLibraryProcs, 1);
                            }
                        }
                }
            RecomputeAuras();
        }

        private ActionResult PlayTowerTome(CardSpec card, GridPos pos)
        {
            if (!Grid.IsUnlocked(pos)) return ActionResult.InvalidTarget;
            GridCell target = Grid.At(pos);
            if (card.isTemporarySpell)
            {
                if (!IsTowerTemporarySpell(card) || !Grid.HasPrincess || pos != Grid.PrincessPos || !IsTowerPrincipal(target.Card))
                    return ActionResult.InvalidTarget;
                AddInscription(target, card.id);
                return ActionResult.Ok;
            }
            if (card.effect == "arcane_deconstruct")
            {
                if (!target.Occupied || target.Card.type == CardType.Princess) return ActionResult.InvalidTarget;
                GridCell hero = Grid.HasPrincess ? Grid.At(Grid.PrincessPos) : null;
                if (!IsTowerPrincipal(hero?.Card)) return ActionResult.InvalidTarget;
                List<CardSpec> pool = TowerTemporaryPool(hero.Card);
                // Validate the complete configured pool before removing anything or drawing RNG.
                if (pool.Count != 5 || new HashSet<string>(hero.Card.temporarySpellPool, StringComparer.Ordinal).Count != 5)
                    return ActionResult.InvalidTarget;
                RemoveCard(target);
                target.Enchantment = null;
                target.enchantStacks.Clear();
                GenerateTemporarySpells(pool, 3);
                DeconstructionAutoStartDeferred = true;
                return ActionResult.Ok;
            }
            if (card.effect == "holy_prayer")
            {
                if (target.Card?.type != CardType.Troop && target.Card?.type != CardType.Tower && target.Card?.type != CardType.Princess)
                    return ActionResult.InvalidTarget;
                AddPermanentEnchantment(target, card);
                RecomputeAuras();
                return ActionResult.Ok;
            }
            if (card.effect == "tower_chain")
            {
                if (target.Card?.type != CardType.Troop && !(Grid.HasPrincess && pos == Grid.PrincessPos && IsTowerPrincipal(target.Card)))
                    return ActionResult.InvalidTarget;
                AddPermanentEnchantment(target, card);
                RecomputeAuras();
                return ActionResult.Ok;
            }
            return ActionResult.InvalidTarget;
        }

        private void RegisterSpellPlayed()
        {
            TomesPlayed = SaturatingAdd(TomesPlayed, 1);
            SpellsCastThisYear = SaturatingAdd(SpellsCastThisYear, 1);
            foreach (GridCell wall in Grid.AllCells())
            {
                if (wall.Card?.effect != "knowledge_wall") continue;
                float growth = AtLevel(wall.Card.permanentStatBonuses, wall.level, wall.Card.effectPower);
                foreach (GridPos pos in Grid.Neighbors(wall.Pos))
                {
                    GridCell target = Grid.At(pos);
                    if (IsFightingCard(target.Card) || target.Card?.type == CardType.Princess)
                        AddPermanentHealthAndAttack(target, growth);
                }
            }
            RecomputeAuras();
        }

        internal int ChainCount(GridCell cell)
        {
            int count = 0;
            foreach (var entry in cell.enchantStacks)
            {
                CardSpec card = cell.Enchantment?.id == entry.Key ? cell.Enchantment : ResolveCard(entry.Key);
                if (card?.effect == "tower_chain") count = SaturatingAdd(count, entry.Value);
            }
            if (cell.Enchantment?.effect == "tower_chain" && !cell.enchantStacks.ContainsKey(cell.Enchantment.id))
                count = SaturatingAdd(count, 1);
            return count;
        }
    }
}
