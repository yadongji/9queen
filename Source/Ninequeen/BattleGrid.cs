// 9queen 战斗内核 · 固定 5×5 棋盘，中央 3×3 起步。

using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public struct GridPos : IEquatable<GridPos>
    {
        public readonly int X;
        public readonly int Y;

        public GridPos(int x, int y)
        {
            X = x;
            Y = y;
        }

        public bool Equals(GridPos other)
        {
            return X == other.X && Y == other.Y;
        }

        public override bool Equals(object obj)
        {
            return obj is GridPos other && Equals(other);
        }

        public override int GetHashCode()
        {
            return (X * 397) ^ Y;
        }

        public static bool operator ==(GridPos a, GridPos b)
        {
            return a.Equals(b);
        }

        public static bool operator !=(GridPos a, GridPos b)
        {
            return !a.Equals(b);
        }

        public float DistanceTo(GridPos other)
        {
            int dx = X - other.X;
            int dy = Y - other.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public override string ToString()
        {
            return "(" + X + "," + Y + ")";
        }
    }

    public sealed class GridCell
    {
        public GridPos Pos;
        public CardSpec Card;
        public int Health;
        public int MaxHealth;

        /// <summary>该地块的附魔（与单位可以共存）。</summary>
        public CardSpec Enchantment;
        public readonly Dictionary<string, int> enchantStacks = new Dictionary<string, int>(StringComparer.Ordinal);
        public int actualUnitCount;
        public int level;
        public int permanentAttack;
        public float permanentAttackFraction;
        public float permanentHealthFraction;
        public float permanentStatFraction;
        public float permanentAttackSpeed;
        public float permanentMoveSpeed;
        public readonly List<string> inscribedSpells = new List<string>();

        public void AddEnchantment(CardSpec card)
        {
            int stacks;
            enchantStacks.TryGetValue(card.id, out stacks);
            enchantStacks[card.id] = checked(stacks + 1);
            Enchantment = card;
        }

        internal IEnumerable<KeyValuePair<CardSpec, int>> Enchantments(Func<string, CardSpec> resolve)
        {
            foreach (var entry in enchantStacks)
            {
                CardSpec card = Enchantment != null && Enchantment.id == entry.Key ? Enchantment : resolve(entry.Key);
                if (card != null && entry.Value > 0)
                    yield return new KeyValuePair<CardSpec, int>(card, entry.Value);
            }
            if (Enchantment != null && !enchantStacks.ContainsKey(Enchantment.id))
                yield return new KeyValuePair<CardSpec, int>(Enchantment, 1);
        }

        internal void MoveCardTo(GridCell destination)
        {
            destination.Card = Card;
            destination.Health = Health;
            destination.MaxHealth = MaxHealth;
            destination.actualUnitCount = actualUnitCount;
            destination.level = level;
            destination.permanentAttack = permanentAttack;
            destination.permanentAttackFraction = permanentAttackFraction;
            destination.permanentHealthFraction = permanentHealthFraction;
            destination.permanentStatFraction = permanentStatFraction;
            destination.permanentAttackSpeed = permanentAttackSpeed;
            destination.permanentMoveSpeed = permanentMoveSpeed;
            destination.inscribedSpells.Clear();
            destination.inscribedSpells.AddRange(inscribedSpells);
            ClearCard();
        }

        internal void ClearCard()
        {
            Card = null;
            Health = MaxHealth = actualUnitCount = permanentAttack = level = 0;
            permanentAttackFraction = permanentHealthFraction = permanentStatFraction = permanentAttackSpeed = permanentMoveSpeed = 0f;
            inscribedSpells.Clear();
        }

        public bool Occupied
        {
            get { return Card != null; }
        }
    }

    public sealed class BattleGrid
    {
        public const int StartSize = 3;
        public const int MaxSize = 5;
        private const uint FullUnlockMask = (1u << (MaxSize * MaxSize)) - 1u;
        private static readonly uint StartUnlockMask = CreateStartUnlockMask();

        public GridPos PrincessPos { get; private set; }
        public bool HasPrincess { get; private set; }
        public uint UnlockMask { get; private set; } = StartUnlockMask;
        public bool HasLockedCells => UnlockMask != FullUnlockMask;

        private readonly GridCell[] cells = new GridCell[MaxSize * MaxSize];

        public int MinX => 0;
        public int MaxX => MaxSize - 1;
        public int MinY => 0;
        public int MaxY => MaxSize - 1;
        public int Width => MaxSize;
        public int Height => MaxSize;

        public BattleGrid()
        {
            for (int y = 0; y < MaxSize; y++)
                for (int x = 0; x < MaxSize; x++)
                    cells[y * MaxSize + x] = new GridCell { Pos = new GridPos(x, y) };
        }

        private static uint CreateStartUnlockMask()
        {
            uint mask = 0u;
            int margin = (MaxSize - StartSize) / 2;
            for (int y = margin; y < margin + StartSize; y++)
                for (int x = margin; x < margin + StartSize; x++)
                    mask |= Bit(new GridPos(x, y));
            return mask;
        }

        internal bool RestoreUnlockMask(uint mask)
        {
            if ((mask & FullUnlockMask) != mask || (mask & StartUnlockMask) != StartUnlockMask)
                return false;

            // 只接受能从中央领地经单格扩张达到的掩码。
            uint initialMask = UnlockMask;
            uint previous;
            do
            {
                previous = UnlockMask;
                foreach (GridCell cell in cells)
                    if ((mask & Bit(cell.Pos)) != 0u)
                        Unlock(cell.Pos);
            } while (UnlockMask != previous && UnlockMask != mask);

            if (UnlockMask == mask) return true;
            UnlockMask = initialMask;
            return false;
        }

        internal static uint Bit(GridPos pos) => 1u << (pos.Y * MaxSize + pos.X);

        public bool InBounds(GridPos pos)
        {
            return pos.X >= 0 && pos.X < MaxSize && pos.Y >= 0 && pos.Y < MaxSize;
        }

        public bool IsUnlocked(GridPos pos) => InBounds(pos) && (UnlockMask & Bit(pos)) != 0u;

        public bool CanUnlock(GridPos pos) => InBounds(pos) && !IsUnlocked(pos) &&
            (IsUnlocked(new GridPos(pos.X - 1, pos.Y)) || IsUnlocked(new GridPos(pos.X + 1, pos.Y)) ||
             IsUnlocked(new GridPos(pos.X, pos.Y - 1)) || IsUnlocked(new GridPos(pos.X, pos.Y + 1)));

        public bool Unlock(GridPos pos)
        {
            if (!CanUnlock(pos)) return false;
            UnlockMask |= Bit(pos);
            return true;
        }

        public GridCell At(GridPos pos)
        {
            return InBounds(pos) ? cells[pos.Y * MaxSize + pos.X] : null;
        }

        public IEnumerable<GridPos> Neighbors(GridPos pos)
        {
            if (!IsUnlocked(pos)) yield break;
            GridPos left = new GridPos(pos.X - 1, pos.Y);
            GridPos right = new GridPos(pos.X + 1, pos.Y);
            GridPos up = new GridPos(pos.X, pos.Y - 1);
            GridPos down = new GridPos(pos.X, pos.Y + 1);
            if (IsUnlocked(left)) yield return left;
            if (IsUnlocked(right)) yield return right;
            if (IsUnlocked(up)) yield return up;
            if (IsUnlocked(down)) yield return down;
        }

        public bool CanStack(GridPos pos, CardSpec card)
        {
            if (!IsUnlocked(pos) || card == null) return false;
            GridCell cell = At(pos);
            return cell.Card != null && cell.Card.id == card.id && cell.Card.type == card.type &&
                (card.type == CardType.Troop || card.type == CardType.Tower || card.type == CardType.Building ||
                 (card.type == CardType.Princess && card.allowPrincessStacking && HasPrincess && pos == PrincessPos)) &&
                cell.level < cell.Card.maxLevel;
        }

        public bool CanPlace(GridPos pos, CardSpec card, out string reason)
        {
            reason = "";
            if (card == null)
            {
                reason = "卡牌不存在。";
                return false;
            }

            if (!InBounds(pos))
            {
                reason = "越出棋盘。";
                return false;
            }

            if (!IsUnlocked(pos))
            {
                reason = "该地块尚未解锁。";
                return false;
            }

            if (card.type != CardType.Princess && !HasPrincess)
            {
                reason = "请先让公主就位。";
                return false;
            }

            if (card.type == CardType.Enchantment)
                return true;

            GridCell cell = At(pos);
            if (cell.Occupied && !CanStack(pos, card))
            {
                reason = cell.Card.id == card.id && cell.level >= cell.Card.maxLevel
                    ? "该卡已达最高等级。" : "该格已有其他卡牌。";
                return false;
            }

            return true;
        }

        public GridCell Place(GridPos pos, CardSpec card)
        {
            GridCell cell = At(pos);
            if (!IsUnlocked(pos) || cell.Occupied)
                throw new InvalidOperationException("只能在已解锁的空白地块部署卡牌。");
            cell.Card = card;
            cell.MaxHealth = Math.Max(1, card.BaseHealthAtLevel(Math.Max(1, card.level)));
            cell.Health = cell.MaxHealth;
            cell.actualUnitCount = card.type == CardType.Troop ? Math.Max(1, card.baseUnitCount) : 0;
            cell.level = Math.Max(1, card.level);

            if (card.type == CardType.Princess)
            {
                PrincessPos = pos;
                HasPrincess = true;
            }

            return cell;
        }

        /// <summary>战地整备移动公主时更新位置。</summary>
        public void SetPrincessPosition(GridPos pos)
        {
            PrincessPos = pos;
            HasPrincess = true;
        }

        public int CellCount => cells.Length;

        public IEnumerable<GridCell> AllCells()
        {
            foreach (GridCell cell in cells)
                yield return cell;
        }
    }
}
