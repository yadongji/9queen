using System;
using System.Collections.Generic;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenTowerFactionRulesChecks
    {
        private static int assertions;
        private static void Check(bool value, string message)
        { assertions++; if (!value) throw new InvalidOperationException("Tower rules: " + message); }
        private static StageSpec Fixture(int level = 1, float libraryChance = .5f)
        {
            var stage = new StageSpec { id = "tower-rules", faction = "tower", startGold = 200,
                startingHand = 1000, annualGoldIncome = 10, drawPerWave = 0, expandEvery = 0 };
            string[] ids = { "temp_thunder_arrow", "temp_frost_ring", "temp_arcane_shield", "temp_mana_surge", "temp_chain_lightning" };
            string[] effects = { "tower_thunder", "tower_frost", "tower_shield", "tower_mana", "tower_chain_burst" };
            stage.pool.Add(new CardSpec { id = "tower_princess", faction = "tower", type = CardType.Princess,
                level = level, maxLevel = 3, allowPrincessStacking = true, health = 120, damage = 10,
                generatedSpellsByLevel = new[] { 1, 2, 3 }, temporarySpellPool = ids });
            stage.pool.Add(new CardSpec { id = "scribe", faction = "tower", type = CardType.Troop, health = 30, damage = 5, baseUnitCount = 5 });
            stage.pool.Add(new CardSpec { id = "bolt_tower", faction = "tower", type = CardType.Tower, health = 40, damage = 8 });
            stage.pool.Add(new CardSpec { id = "knowledge_wall", faction = "tower", type = CardType.Building, health = 70,
                effect = "knowledge_wall", permanentStatBonuses = new[] { .04f, .06f, .09f } });
            stage.pool.Add(new CardSpec { id = "arcane_library", faction = "tower", type = CardType.Building, health = 70,
                effect = "arcane_library", effectChance = libraryChance, libraryRollsByLevel = new[] { 1, 2, 3 } });
            stage.pool.Add(new CardSpec { id = "holy_prayer", faction = "tower", type = CardType.Tome,
                effect = "holy_prayer", effectPower = .15f, secondaryPower = .10f });
            stage.pool.Add(new CardSpec { id = "arcane_deconstruct", faction = "tower", type = CardType.Tome,
                effect = "arcane_deconstruct", effectCount = 3 });
            stage.pool.Add(new CardSpec { id = "rune", faction = "tower", type = CardType.Enchantment, effect = "damage", effectPower = .2f });
            stage.pool.Add(new CardSpec { id = "extra_rune", faction = "tower", type = CardType.Enchantment, effect = "armor", effectPower = 1 });
            for (int i = 0; i < ids.Length; i++) stage.cardCatalog.Add(new CardSpec { id = ids[i], faction = "tower",
                type = CardType.Tome, isTemporarySpell = true, effect = effects[i] });
            stage.cardCatalog.AddRange(stage.pool);
            for (int i = 0; i < 12; i++) foreach (CardSpec card in stage.pool)
                if (card.type != CardType.Princess) stage.deck.Add(card.id);
            for (int i = 0; i < 4; i++) stage.waves.Add(new WaveSpec { roster = new[] { new WaveEntry { id = "dummy", count = 1 } } });
            return stage;
        }
        private static void Put(BattleSim build, string id, int x, int y) =>
            Check(build.Place(id, new GridPos(x, y)), "place " + id + ": " + build.Status);
        private static int TemporaryIndex(BattleSim build)
        { for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].isTemporarySpell) return i; return -1; }
        private static int TemporaryCount(BattleSim build)
        { int n = 0; foreach (CardSpec card in build.Hand) if (card.isTemporarySpell) n++; return n; }
        private static void NextYear(BattleSim build)
        {
            build.NotifyWaveClearedExternally();
            Check(build.Phase == BattlePhase.Reward && build.ChooseReward(0) == ActionResult.Ok, "normal reward enters next preparation");
        }
        private static bool Equal(IReadOnlyList<string> a, IReadOnlyList<string> b)
        { if (a.Count != b.Count) return false; for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false; return true; }

        public static string Run()
        {
            assertions = 0;
            for (int level = 1; level <= 3; level++)
            {
                StageSpec stage = Fixture(level); var b = new BattleSim(stage);
                Check(TemporaryCount(b) == level && b.TemporarySpellsGeneratedThisYear == level && b.TotalTemporarySpellsGenerated == level,
                    "free generation follows preparation-entry level " + level);
                Check(b.Hand.Count == b.NonTemporaryHandCount + level && b.DeckCount == stage.deck.Count, "temporary spells are excluded from permanent deck count");
                int index = TemporaryIndex(b), gold = b.Gold, count = b.Hand.Count;
                Check(b.SellCardToWell(index) == ActionResult.InvalidTarget && b.Gold == gold && b.Hand.Count == count, "temporary spells cannot be sold");
                string[] before = TempIds(b);
                Check(b.RerollHand() == ActionResult.Ok && TemporaryCount(b) == level && Equal(before, TempIds(b)) &&
                    b.TotalTemporarySpellsGenerated == level && b.DeckCount == stage.deck.Count, "reroll preserves temporary instances without farming or redrawing them");
                var snap = b.CaptureRunSnapshot(); var restored = new BattleSim(stage);
                Check(restored.RestoreFromSnapshot(snap, stage) == ActionResult.Ok && Equal(TempIds(b), TempIds(restored)) &&
                    restored.TotalTemporarySpellsGenerated == level && restored.TemporarySpellsGeneratedThisYear == level,
                    "preparation snapshot does not regenerate free spells");
            }

            var s = Fixture(); var session = new BattleSession(s, new[] { new EnemySpec { id = "dummy", health = 1000, damage = 1 } });
            var build = session.Build; Put(build, "tower_princess", 2, 2); Put(build, "scribe", 1, 1);
            int temp = TemporaryIndex(build), ordinary = build.NonTemporaryHandCount;
            Check(session.PlayHand(temp, new GridPos(1, 1)) == ActionResult.InvalidTarget && build.TotalSpellsCast == 0 && TemporaryCount(build) == 1,
                "temporary spell only targets the main tower princess, invalid cast has no side effects");
            string inscription = build.Hand[temp].id;
            Check(session.PlayHand(temp, new GridPos(2, 2)) == ActionResult.Ok && build.TotalSpellsCast == 1 && build.SpellsCastThisYear == 1 &&
                build.NonTemporaryHandCount == ordinary && build.Grid.At(new GridPos(2, 2)).inscribedSpells.Count == 1 &&
                build.Grid.At(new GridPos(2, 2)).inscribedSpells[0] == inscription, "one successful temporary card creates exactly one ordered permanent inscription");
            var snapshot = build.CaptureRunSnapshot();
            Check(!snapshot.discardPile.Contains(inscription) && !snapshot.drawPile.Contains(inscription), "played temporary card never enters draw or discard piles");

            // Successful ordinary tomes count; wall growth is additive, orthogonal and cannot modify cadence/range.
            Put(build, "knowledge_wall", 1, 2);
            Check(build.PlayTome("holy_prayer", new GridPos(1, 1)) == ActionResult.Ok && build.PlayTome("holy_prayer", new GridPos(1, 1)) == ActionResult.Ok,
                "prayer may repeatedly target an occupied friendly troop");
            GridCell troop = build.Grid.At(new GridPos(1, 1)), hero = build.Grid.At(new GridPos(2, 2));
            Check(Math.Abs(troop.permanentAttackSpeed - .30f) < .00001 && Math.Abs(troop.permanentMoveSpeed - .20f) < .00001 &&
                Math.Abs(troop.permanentHealthFraction - .08f) < .00001 && Math.Abs(troop.permanentAttackFraction - .08f) < .00001 &&
                Math.Abs(hero.permanentHealthFraction - .08f) < .00001, "prayer buffs and wall gains add linearly");
            int spells = build.TotalSpellsCast;
            Check(build.PlayTome("holy_prayer", new GridPos(1, 2)) == ActionResult.InvalidTarget && build.TotalSpellsCast == spells,
                "prayer rejects noncombat support buildings without counting a spell");
            Put(build, "bolt_tower", 3, 1);
            Check(build.PlayTome("holy_prayer", new GridPos(3, 1)) == ActionResult.Ok && build.PlayTome("holy_prayer", new GridPos(2, 2)) == ActionResult.Ok,
                "prayer accepts tower and princess consistently");
            for (int i = 0; i < 5; i++) Check(build.Place("rune", new GridPos(1, 1)), "permanent enchantment layer placement");
            Check(troop.enchantStacks["rune"] == 5 && build.Place("rune", new GridPos(2, 2)),
                "ordinary permanent enchantments retain additive stacks on troops and the tower princess");
            var view = session.CaptureViewState();
            Check(view.OrdinaryHandCount == build.NonTemporaryHandCount && view.PrincessInscribedSpellCount == 1 &&
                FindCell(view, new GridPos(1, 1)).EnchantCount >= 5 && FindCell(view, new GridPos(1, 1)).ChainCount == 0 &&
                FindCell(view, new GridPos(2, 2)).InscribedSpellCount == 1,
                "read-only view exports inscriptions and permanent enchantments without obsolete chain stacks");
            snapshot = build.CaptureRunSnapshot(); var restore = new BattleSim(s);
            Check(restore.RestoreFromSnapshot(snapshot, s) == ActionResult.Ok && restore.TotalSpellsCast == build.TotalSpellsCast &&
                restore.SpellsCastThisYear == build.SpellsCastThisYear && restore.Grid.At(new GridPos(1, 1)).enchantStacks["rune"] == 5 &&
                Equal(restore.Grid.At(new GridPos(2, 2)).inscribedSpells, hero.inscribedSpells), "snapshot preserves tome enchantment layers, ordered inscriptions and manual-cast counters");
            var invalid = build.CaptureRunSnapshot(); invalid.drawPile.Add(inscription);
            Check(restore.RestoreFromSnapshot(invalid, s) == ActionResult.InvalidTarget, "snapshot rejects temporary spells in permanent deck");

            // Newly built and upgraded library copies this year's newly played inscription, exactly once.
            s = Fixture(1, 1f); build = new BattleSim(s); Put(build, "tower_princess", 1, 2);
            temp = TemporaryIndex(build); string id = build.Hand[temp].id;
            Check(build.PlayTome(id, new GridPos(1, 2)) == ActionResult.Ok, "newly played inscription setup");
            Put(build, "arcane_library", 2, 2); Put(build, "arcane_library", 2, 2);
            Check(build.LastLibraryProcs == 0 && build.Grid.At(new GridPos(1, 2)).inscribedSpells.Count == 1, "library waits until battle start");
            Check(build.StartWave() && build.LastLibraryProcs == 2 && build.TotalLibraryProcs == 2 &&
                build.Grid.At(new GridPos(1, 2)).inscribedSpells.Count == 3 && build.TotalSpellsCast == 1,
                "this-year library upgrade and new inscription participate in this-year pre-battle rolls");
            snapshot = build.CaptureRunSnapshot(); restore = new BattleSim(s);
            Check(restore.RestoreFromSnapshot(snapshot, s) == ActionResult.Ok && restore.StartWave() && restore.TotalLibraryProcs == 2 &&
                restore.Grid.At(new GridPos(1, 2)).inscribedSpells.Count == 3 && restore.TotalTemporarySpellsGenerated == 1,
                "separate battle library and preparation checkpoints survive replay without duplicate copies or free cards");

            // Four eligible neighbors receive three independent additions each, never a whole-stack copy.
            s = Fixture(1, 1f); build = new BattleSim(s); Put(build, "tower_princess", 1, 2);
            Put(build, "scribe", 2, 1); Put(build, "scribe", 3, 2); Put(build, "scribe", 2, 3);
            Put(build, "arcane_library", 2, 2); Put(build, "arcane_library", 2, 2); Put(build, "arcane_library", 2, 2);
            hero = build.Grid.At(new GridPos(1, 2));
            for (int i = 0; i < 10; i++) hero.inscribedSpells.Add("temp_thunder_arrow");
            foreach (GridPos pos in new[] { new GridPos(2, 1), new GridPos(3, 2), new GridPos(2, 3) })
                for (int i = 0; i < 10; i++) build.Grid.At(pos).AddEnchantment(s.FindCard("rune"));
            Check(build.StartWave() && build.LastLibraryProcs == 12 && hero.inscribedSpells.Count == 13 &&
                build.Grid.At(new GridPos(2, 1)).enchantStacks["rune"] == 13 &&
                build.Grid.At(new GridPos(3, 2)).enchantStacks["rune"] == 13 &&
                build.Grid.At(new GridPos(2, 3)).enchantStacks["rune"] == 13 && build.TotalSpellsCast == 0,
                "four-neighbor Lv3 library adds twelve copies; 10 becomes 13, never 20 or 80");

            CheckLibraryReplay(); CheckGenerationUpgrade(); CheckOrdinaryThreshold(); CheckOrderedAutoCasts(); CheckWallLevels();
            return "TOWER_FACTION_RULES_OK " + assertions + " assertions; generation, targets, additive walls/library/enchantments, independent checkpoints, no temporary-card farming";
        }

        private static string[] TempIds(BattleSim build)
        { var ids = new List<string>(); foreach (CardSpec c in build.Hand) if (c.isTemporarySpell) ids.Add(c.id); return ids.ToArray(); }
        private static CellView FindCell(BattleViewState view, GridPos pos)
        { foreach (ref readonly CellView cell in view.CellSpan) if (cell.Pos == pos) return cell; throw new InvalidOperationException("Missing cell"); }

        private static void CheckLibraryReplay()
        {
            var s = Fixture(); var b = new BattleSim(s); Put(b, "tower_princess", 1, 2); Put(b, "arcane_library", 2, 2);
            Put(b, "arcane_library", 2, 2); Put(b, "arcane_library", 2, 2); Put(b, "scribe", 2, 1);
            b.Grid.At(new GridPos(1, 2)).inscribedSpells.AddRange(new[] { "temp_thunder_arrow", "temp_frost_ring", "temp_arcane_shield", "temp_mana_surge" });
            b.Grid.At(new GridPos(2, 1)).AddEnchantment(s.FindCard("rune")); b.Grid.At(new GridPos(2, 1)).AddEnchantment(s.FindCard("extra_rune"));
            var saved = b.CaptureRunSnapshot(); var twin = new BattleSim(s); Check(twin.RestoreFromSnapshot(saved, s) == ActionResult.Ok, "50% library snapshot setup");
            Check(b.StartWave() && twin.StartWave() && b.LastLibraryProcs == twin.LastLibraryProcs &&
                Equal(b.Grid.At(new GridPos(1, 2)).inscribedSpells, twin.Grid.At(new GridPos(1, 2)).inscribedSpells) &&
                b.Grid.At(new GridPos(2, 1)).enchantStacks["extra_rune"] == twin.Grid.At(new GridPos(2, 1)).enchantStacks["extra_rune"] &&
                b.CaptureRunSnapshot().rngState == twin.CaptureRunSnapshot().rngState,
                "50% independent stable-order rolls replay with the same RNG state and exact copies");
        }
        private static void CheckGenerationUpgrade()
        {
            var s = Fixture(); var b = new BattleSim(s); Put(b, "tower_princess", 2, 2);
            var snap = b.CaptureRunSnapshot(); snap.hand.Add("tower_princess");
            var upgraded = new BattleSim(s); Check(upgraded.RestoreFromSnapshot(snap, s) == ActionResult.Ok, "upgrade hand setup");
            Put(upgraded, "tower_princess", 2, 2);
            Check(upgraded.Grid.At(new GridPos(2, 2)).level == 2 && upgraded.TemporarySpellsGeneratedThisYear == 1 &&
                TemporaryCount(upgraded) == 1, "mid-preparation princess upgrade does not retroactively generate cards");
            Check(upgraded.StartWave() && TemporaryCount(upgraded) == 0, "unplayed temporary cards vanish at battle start");
            NextYear(upgraded);
            Check(upgraded.SpellsCastThisYear == 0 && upgraded.TemporarySpellsGeneratedThisYear == 2 &&
                upgraded.TotalTemporarySpellsGenerated == 3 && TemporaryCount(upgraded) == 2, "next preparation uses upgraded level exactly once");
        }
        private static void CheckOrdinaryThreshold()
        {
            var s = Fixture(); s.deck.Clear(); s.deck.AddRange(new[] { "scribe", "holy_prayer", "arcane_deconstruct" });
            s.startingHand = 3;
            var session = new BattleSession(s, new[] { new EnemySpec { id = "dummy", health = 1000, damage = 1 } });
            Check(session.Play("tower_princess", new GridPos(2, 2)) == ActionResult.Ok && !session.InCombat, "three ordinary cards remain after princess placement");
            Check(session.Play("scribe", new GridPos(1, 1)) == ActionResult.Ok && session.InCombat && session.Build.NonTemporaryHandCount == 2 &&
                TemporaryCount(session.Build) == 0 && session.Build.DiscardPileCount == 1 && session.Build.TotalSpellsCast == 0,
                "ordinary two-card threshold auto-starts and destroys unplayed temporary cards without selling, counting or discarding them");
        }
        private static void CheckOrderedAutoCasts()
        {
            var s = Fixture(); s.pool[0].generatedSpellsByLevel = new[] { 4, 4, 4 };
            var b = new BattleSim(s); Put(b, "tower_princess", 2, 2);
            var expected = new List<string>();
            while (TemporaryIndex(b) >= 0)
            {
                string id = b.Hand[TemporaryIndex(b)].id; expected.Add(id);
                Check(b.PlayTome(id, b.Grid.PrincessPos) == ActionResult.Ok, "ordered inscription placement");
            }
            Check(Equal(expected, b.Grid.At(b.Grid.PrincessPos).inscribedSpells) && b.TotalSpellsCast == 4,
                "duplicate IDs keep their exact manual inscription order");
            Check(b.RefitMoveCard(new GridPos(2, 2), new GridPos(3, 3)) == ActionResult.Ok &&
                Equal(expected, b.Grid.At(new GridPos(3, 3)).inscribedSpells) && b.Grid.At(new GridPos(2, 2)).inscribedSpells.Count == 0,
                "princess movement carries her ordered inscriptions without leaving copies behind");

            s = Fixture(); s.pool[0].temporarySpellPool = new[] { "temp_arcane_shield" };
            var session = new BattleSession(s, new[] { new EnemySpec { id = "dummy", health = 1000, damage = 1 } });
            Put(session.Build, "tower_princess", 2, 2);
            Check(session.PlayTome("temp_arcane_shield", new GridPos(2, 2)) == ActionResult.Ok, "manual spell records one play");
            session.ForceStart(); var combat = session.Combat;
            for (int i = 0; i < 20 && session.InCombat; i++) session.Step();
            int casts = 0; foreach (BattleEvent e in combat.Events) if (e.Kind == "TowerSpellCast") casts++;
            Check(casts == 1 && session.Build.TotalSpellsCast == 1 && session.Build.SpellsCastThisYear == 1,
                "battle auto-chant executes its single inscription once without counting another played card");
        }
        private static void CheckWallLevels()
        {
            for (int level = 1; level <= 3; level++)
            {
                var s = Fixture(); var b = new BattleSim(s); Put(b, "tower_princess", 2, 2); Put(b, "scribe", 1, 1); Put(b, "scribe", 3, 1);
                for (int i = 0; i < level; i++) Put(b, "knowledge_wall", 1, 2);
                for (int i = 0; i < 3; i++) Check(b.PlayTome("holy_prayer", new GridPos(3, 1)) == ActionResult.Ok, "wall trigger is each successful tome globally");
                float fraction = new[] { .04f, .06f, .09f }[level - 1] * 3f;
                Check(Math.Abs(b.Grid.At(new GridPos(1, 1)).permanentHealthFraction - fraction) < .00001 &&
                    Math.Abs(b.Grid.At(new GridPos(2, 2)).permanentAttackFraction - fraction) < .00001 &&
                    b.Grid.At(new GridPos(3, 1)).permanentHealthFraction == 0f && b.TotalSpellsCast == 3,
                    "wall Lv" + level + " only adds its base fraction to four orthogonal neighbors");
            }
        }
    }
}
