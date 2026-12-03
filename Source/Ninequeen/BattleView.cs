using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Ninequeen.Battle
{
    [Flags]
    public enum EntityFrameFlags { None = 0, Enemy = 1, Princess = 2, HasSource = 4, Moving = 8, Attacking = 16, Retreating = 32, GoldenPrincess = 64, Stunned = 128 }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct EntityFrame
    {
        public readonly int Id;
        public readonly int CardIndex;
        public readonly float X;
        public readonly float Y;
        public readonly float Facing;
        public readonly int Hp;
        public readonly int MaxHp;
        public readonly int Shield;
        public readonly int SourceX;
        public readonly int SourceY;
        public readonly EntityFrameFlags Flags;
        public readonly float VisualScale;

        internal EntityFrame(in UnitState unit)
        {
            Id = unit.Id;
            CardIndex = unit.CardIndex;
            X = unit.X;
            Y = unit.Y;
            Facing = unit.Facing;
            Hp = unit.Hp;
            MaxHp = unit.MaxHp;
            Shield = unit.Shield;
            VisualScale = unit.VisualScale > 0f ? unit.VisualScale : 1f;
            SourceX = unit.SourcePos.GetValueOrDefault().X;
            SourceY = unit.SourcePos.GetValueOrDefault().Y;
            bool retreating = unit.Alive && unit.State == "Retreat";
            Flags = (unit.Side == BattleSide.Enemy ? EntityFrameFlags.Enemy : EntityFrameFlags.None) |
                (unit.IsPrincess ? EntityFrameFlags.Princess : EntityFrameFlags.None) |
                (unit.SourcePos.HasValue ? EntityFrameFlags.HasSource : EntityFrameFlags.None) |
                (unit.Alive && (unit.State == "Move" || retreating) ? EntityFrameFlags.Moving : EntityFrameFlags.None) |
                (unit.Alive && unit.State == "Attack" ? EntityFrameFlags.Attacking : EntityFrameFlags.None) |
                (retreating ? EntityFrameFlags.Retreating : EntityFrameFlags.None) |
                (unit.IsGoldenPrincess ? EntityFrameFlags.GoldenPrincess : EntityFrameFlags.None) |
                (unit.StunRemaining > 0f ? EntityFrameFlags.Stunned : EntityFrameFlags.None);
        }
    }

    public readonly struct HandCardView
    {
        public readonly string Id;
        public readonly string Name;
        public readonly CardType Type;
        public readonly string Effect;
        public readonly int Cost;
        public readonly bool IsTemporarySpell;
        public readonly bool AllowPrincessStacking;

        internal HandCardView(CardSpec card)
        {
            Id = card.id;
            Name = card.name;
            Type = card.type;
            Effect = card.effect;
            Cost = card.cost;
            IsTemporarySpell = card.isTemporarySpell;
            AllowPrincessStacking = card.allowPrincessStacking;
        }
    }

    /// <summary>借用规则层的连续缓冲。长久保存某一帧时，由调用方显式复制。</summary>
    public readonly struct BattleViewState
    {
        private readonly Battle2D battle;
        public ReadOnlyMemory<CellView> Cells { get; }
        public ReadOnlySpan<CellView> CellSpan => Cells.Span;
        public ReadOnlyMemory<HandCardView> Hand { get; }
        public ReadOnlySpan<HandCardView> HandSpan => Hand.Span;
        public ReadOnlyMemory<HandCardView> RewardChoices { get; }
        public ReadOnlySpan<HandCardView> RewardChoicesSpan => RewardChoices.Span;
        public ReadOnlyMemory<EntityFrame> Entities { get; }
        public ReadOnlySpan<EntityFrame> EntitySpan => Entities.Span;
        /// <summary>结算时仍保留公主的最终站位，阵亡公主不计入活动单位。</summary>
        public EntityFrame? Princess { get; }
        public ArmyStrengthSummary ArmyStrength { get; }
        public BattlePhase Phase { get; }
        public int WaveNumber { get; }
        public int WaveCount { get; }
        public int Gold { get; }
        public int OrdinaryHandCount { get; }
        public int PrincessInscribedSpellCount { get; }
        public int RerollCost { get; }
        public int RefitCost { get; }
        public int WellSellGold { get; }
        public bool CanHeal { get; }
        public bool HasPrincess { get; }
        public string Status { get; }
        public string StageTitle { get; }
        public int MinX { get; }
        public int MaxX { get; }
        public int MinY { get; }
        public int MaxY { get; }

        internal BattleViewState(ReadOnlyMemory<CellView> cells, ReadOnlyMemory<HandCardView> hand,
            ReadOnlyMemory<HandCardView> rewardChoices, Battle2D battle, BattleSim build)
        {
            this.battle = battle;
            Cells = cells;
            Hand = hand;
            RewardChoices = rewardChoices;
            Entities = battle.EntityMemory;
            Princess = battle.PrincessFrame;
            ArmyStrength = battle.ArmyStrength;
            Phase = build.Phase;
            WaveCount = build.WaveCount;
            WaveNumber = Math.Min(build.CurrentWaveIndex + (Phase == BattlePhase.Reward ? 0 : 1), WaveCount);
            Gold = build.Gold;
            OrdinaryHandCount = build.NonTemporaryHandCount;
            PrincessInscribedSpellCount = build.Grid.HasPrincess ? build.Grid.At(build.Grid.PrincessPos).inscribedSpells.Count : 0;
            RerollCost = build.GetRerollCost();
            RefitCost = build.GetRefitCost(RefitKind.HealPrincess);
            WellSellGold = build.StageConfig.wellSellGold;
            HasPrincess = build.Grid.HasPrincess;
            CanHeal = HasPrincess && build.PrincessHealth < build.PrincessMaxHealth;
            Status = build.Status;
            StageTitle = build.StageConfig.title;
            MinX = build.Grid.MinX;
            MaxX = build.Grid.MaxX;
            MinY = build.Grid.MinY;
            MaxY = build.Grid.MaxY;
        }

        public string GetCardId(int index) => battle.GetCardId(index);
    }

    public sealed partial class Battle2D
    {
        private readonly Dictionary<string, int> cardIndices = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> cardIds = new List<string>();
        private EntityFrame[] viewBuffer = Array.Empty<EntityFrame>();
        private int viewCount;
        private int exportedTick = -1;
        private int exportedVersion = -1;

        /// <summary>同一逻辑帧共享一块只读连续缓冲，下次导出可覆盖原内容。</summary>
        public ReadOnlyMemory<EntityFrame> EntityMemory
        {
            get
            {
                if (exportedTick != TickCount || exportedVersion != units.EditVersion)
                    RefreshEntityMemory();
                return new ReadOnlyMemory<EntityFrame>(viewBuffer, 0, viewCount);
            }
        }

        public ReadOnlySpan<EntityFrame> EntitySpan => EntityMemory.Span;
        internal EntityFrame? PrincessFrame => princessId == 0 ? (EntityFrame?)null : new EntityFrame(units[princessId]);
        public string GetCardId(int index) => cardIds[index];

        private int RegisterCard(string cardId)
        {
            int index;
            if (cardIndices.TryGetValue(cardId, out index)) return index;
            index = cardIds.Count;
            cardIds.Add(cardId);
            cardIndices.Add(cardId, index);
            return index;
        }

        private void RefreshEntityMemory()
        {
            if (viewBuffer.Length < units.ActiveIds.Count)
                Array.Resize(ref viewBuffer, Math.Max(units.ActiveIds.Count, viewBuffer.Length * 2));
            viewCount = 0;
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsSpawner) continue;
                string cardId = unit.CardId ?? "";
                if (cardIds[unit.CardIndex] != cardId) unit.CardIndex = RegisterCard(cardId);
                viewBuffer[viewCount++] = new EntityFrame(unit);
            }
            exportedTick = TickCount;
            exportedVersion = units.EditVersion;
        }

        /// <summary>需要独立拷贝或 PowerShell 诊断时使用。实时渲染读取 EntitySpan。</summary>
        public List<EntityView> Snapshot()
        {
            var copied = new List<EntityView>(units.ActiveIds.Count);
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsSpawner) continue;
                copied.Add(new EntityView
                {
                    Id = id, CardId = unit.CardId, Side = unit.Side, X = unit.X, Y = unit.Y,
                    Hp = unit.Hp, MaxHp = unit.MaxHp, Shield = unit.Shield, Facing = unit.Facing,
                    IsPrincess = unit.IsPrincess, IsGoldenPrincess = unit.IsGoldenPrincess, SourcePos = unit.SourcePos
                });
            }
            return copied;
        }
    }
}
