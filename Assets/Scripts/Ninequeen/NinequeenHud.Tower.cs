using Ninequeen.Battle;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenHud
    {
        private void RefreshTowerEconomy()
        {
            if (towerEconomy == null || towerEconomyLabel == null) return;
            bool visible = controller.SelectedFaction == "tower" && !controller.IsStressTest;
            if (towerEconomy.gameObject.activeSelf != visible) towerEconomy.gameObject.SetActive(visible);
            if (!visible) return;
            BattleSim build = controller.Session.Build;
            int total = build.TotalSpellsCast, yearly = build.SpellsCastThisYear;
            int library = build.TotalLibraryProcs, last = build.LastLibraryProcs;
            if (shownSpells == total && shownYearSpells == yearly && shownLibrary == library && shownLastLibrary == last) return;
            shownSpells = total; shownYearSpells = yearly; shownLibrary = library; shownLastLibrary = last;
            towerEconomyLabel.SetText(L("施法 {0} · 本年 {1}\n图书馆 {2} · 上次 {3}",
                "Casts {0} · Year {1}\nLibrary {2} · Last {3}"), total, yearly, library, last);
        }

        private void RefreshTowerCardDetail()
        {
            if (controller.SelectedFaction != "tower" || !IsPrep) return;
            if (TryGetHand(selectedHand, out HandCardView selected))
            {
                if (selected.IsTemporarySpell)
                    statusLabel.text = L("临时牌请先铭刻，常规剩2自动开战；仅可放到高塔公主格，不可回收。",
                        "Inscribe temporary cards first. Battle starts at 2 normal cards. Princess cell only; cannot sell.");
                else if (selected.Effect == "arcane_deconstruct")
                    statusLabel.text = L("奥术解构：拆除一个非主公主营地，获得3张临时法术；请先完成铭刻。",
                        "Deconstruct an occupied non-princess cell for 3 temporary spells. Inscribe them before battle.");
                return;
            }
            GridPos? detail = hovered ?? picked;
            if (!detail.HasValue || !TryGetCell(detail.Value, out CellView cell) || string.IsNullOrEmpty(cell.CardId)) return;
            string title = CardName(cell.Name, cell.CardId);
            BattleSim build = controller.Session.Build;
            if (cell.Type == CardType.Princess)
                statusLabel.text = title + L($" · 铭刻 {cell.InscribedSpellCount} 份 · 施法 {build.TotalSpellsCast} · 本年 {build.SpellsCastThisYear}",
                    $" · Inscriptions {cell.InscribedSpellCount} · Casts {build.TotalSpellsCast} · Year {build.SpellsCastThisYear}");
            else if (cell.Type == CardType.Troop)
                statusLabel.text = title + L($" · 铭刻 {cell.InscribedSpellCount} 份 · 附魔 {cell.EnchantCount}",
                    $" · Inscriptions {cell.InscribedSpellCount} · Enchantments {cell.EnchantCount}");
            else if (cell.CardId == "arcane_library")
                statusLabel.text = title + L($" · 图书馆累计 {build.TotalLibraryProcs} · 上次 {build.LastLibraryProcs}",
                    $" · Library total {build.TotalLibraryProcs} · Last {build.LastLibraryProcs}");
        }
    }
}
