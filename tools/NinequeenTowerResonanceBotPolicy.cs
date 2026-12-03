using System;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    /// <summary>Probe-only legal placement policy. Never modifies board state directly.</summary>
    public static class NinequeenTowerResonanceBotPolicy
    {
        public static bool IsTower(BattleSim build) => build.StageConfig.faction == "tower";

        public static int CountCamps(BattleSim build, string id)
        {
            int count = 0;
            foreach (GridCell cell in build.Grid.AllCells()) if (cell.Card?.id == id) count++;
            return count;
        }

        public static bool ReservePrincessNeighbor(CardSpec card, BattleSim build, GridPos pos)
        {
            if (!IsTower(build) || card.id == "djinn_attendant" || CountCamps(build, "djinn_attendant") > 0 ||
                Distance(pos, build.Grid.PrincessPos) != 1) return false;
            int freeNeighbors = 0;
            foreach (GridPos neighbor in build.Grid.Neighbors(build.Grid.PrincessPos))
                if (!build.Grid.At(neighbor).Occupied) freeNeighbors++;
            return freeNeighbors == 1;
        }

        public static int PlacementBonus(CardSpec card, BattleSim build, GridPos pos) =>
            IsTower(build) && card.id == "djinn_attendant" && Distance(pos, build.Grid.PrincessPos) == 1 ? 2000 : 0;

        public static GridPos? DeconstructionTarget(BattleSim build)
        {
            if (!IsTower(build)) return null;
            GridPos? target = null;
            long bestScore = long.MinValue;
            foreach (GridCell cell in build.Grid.AllCells())
            {
                CardSpec card = cell.Card;
                if (card == null || card.type == CardType.Princess) continue;
                int copies = CountCamps(build, card.id);
                // Keep the only front, tower, growth engines and resonance receiver.
                if (Core(card.id) && (copies <= 1 || RetainedCore(build, card.id) == cell.Pos)) continue;
                // Do not consume the inscription investment or an enchanted camp.
                if (cell.inscribedSpells.Count > 0 || cell.enchantStacks.Count > 0 || cell.Enchantment != null) continue;
                // Prefer duplicates, low-tier camps, and small unbuffed formations.
                long score = (copies > 1 ? 100000L : 0L) - 1000L * Math.Max(1, cell.level);
                if (card.type == CardType.Troop) score -= Math.Min(10000, build.ActualUnitCount(cell.Pos)) * 20L;
                if (card.type == CardType.Tower) score -= 2000;
                score -= (long)Math.Round(Math.Max(0, cell.permanentStatFraction + cell.permanentHealthFraction +
                    cell.permanentAttackFraction + cell.permanentAttackSpeed + cell.permanentMoveSpeed) * 10000);
                if (card.id == "djinn_attendant" && Distance(cell.Pos, build.Grid.PrincessPos) == 1) score -= 5000;
                if (score > bestScore) { bestScore = score; target = cell.Pos; }
            }
            return target;
        }

        private static bool Core(string id) => id == "mithril_golem" || id == "titan_thunder_tower" ||
            id == "arcane_library" || id == "knowledge_wall" || id == "djinn_attendant";
        private static GridPos? RetainedCore(BattleSim build, string id)
        {
            GridPos? keep = null; long best = long.MinValue;
            foreach (GridCell cell in build.Grid.AllCells())
            {
                if (cell.Card?.id != id) continue;
                long score = Math.Max(1, cell.level) * 100000L + cell.inscribedSpells.Count * 10000L;
                if (cell.Card.type == CardType.Troop) score += Math.Min(100000, build.ActualUnitCount(cell.Pos)) * 100L;
                if ((id == "djinn_attendant" || id == "arcane_library" || id == "knowledge_wall") &&
                    Distance(cell.Pos, build.Grid.PrincessPos) == 1) score += 10000000L;
                if (score > best) { best = score; keep = cell.Pos; }
            }
            return keep;
        }
        private static int Distance(GridPos left, GridPos right) => Math.Abs(left.X - right.X) + Math.Abs(left.Y - right.Y);
    }
}
