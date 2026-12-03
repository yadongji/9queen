using System;
using System.Collections;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    internal struct UnitState
    {
        public int Id;
        public string CardId;
        public BattleSide Side;
        public float X;
        public float Y;
        public float Speed;
        public float Facing;
        public int Hp;
        public int MaxHp;
        public int Damage;
        public float Range;
        public float Interval;
        public float Cooldown;
        public float EngageY;
        public float SplashX;
        public float SplashY;
        public int DamageReduction;
        public GridPos? SourcePos;
        public CardSpec Card;
        public int ArmorPierce;
        public int Shield;
        public float ShieldRemaining;
        public int WaveBonusDamage;
        // Preserve fractional tier-scaled rally strength until final hit rounding.
        public float WaveBonusDamageFraction;
        public float AttackRate;
        public int ChainTargets;
        public int ChainDamage;
        public float ChainRadius;
        public int ExplosionDamage;
        public float ExplosionRadiusX;
        public float ExplosionRadiusY;
        public float ReviveFraction;
        public bool HasRevived;
        public float GoldDropChance;
        public int GoldDropAmount;
        public int KillGold;
        public bool IsRanged;
        public bool IsBoss;
        public bool IsApproaching;
        public bool IsEntering;
        public bool HasFormation;
        public bool IsSweeping;
        public float FormationY;
        public float FormationRowY;
        public float FormationRankOffset;
        public int TargetId;
        public string State;
        public bool IsPrincess;
        public bool IsTower;
        public bool IsSpawner;
        public string SpawnCardId;
        public float SpawnInterval;
        public float SpawnTimer;
        public int SpawnQueueIndex;
        public int CardIndex;
        public int Level;
        public bool IsGoldenPrincess;
        public float VisualScale;
        public int AttackSequence;
        public float StunRemaining;
        public float CleaveRadius;
        public int CleaveMaxTargets;
        public float CleaveDamageMultiplier;
        public float InnateKillGoldChance;
        public int InnateKillGoldCap;
        public float MarkVulnerability;
        public int MarkDeathDamage;
        public int MarkSourceId;
        public float Vulnerability;
        public int MarkedDeathDamage;
        public bool IgnoresArmor;
        public int PersistentShield;
        public float SlowFraction;
        public float SlowRemaining;
        public float TemporaryAttackFraction;
        public float TemporaryAttackRemaining;
        public float TemporarySpeedFraction;
        public float TemporarySpeedRemaining;
        public float ManaFraction;
        public float ManaStackPower;
        public float ManaExpiry0, ManaExpiry1, ManaExpiry2, ManaExpiry3, ManaExpiry4, ManaExpiry5;
        public float SupportTimer;
        public int ChainLightningStacks;

        public bool Alive => Hp > 0;

        public static UnitState Default => new UnitState
        {
            CardId = "",
            Facing = 1f,
            Range = 0.7f,
            Interval = 1f,
            EngageY = 0.8f,
            AttackRate = 1f,
            State = "Idle",
            Level = 1,
            VisualScale = 1f,
            SpawnCardId = "",
            SpawnQueueIndex = -1
        };
    }

    /// <summary>调试和规则事件的实体句柄。战斗本身直接访问池内结构体。</summary>
    public sealed class Unit2D
    {
        private UnitState draft = UnitState.Default;
        private UnitPool pool;
        private int id;

        internal ref UnitState Data
        {
            get
            {
                if (pool != null) return ref pool[id];
                return ref draft;
            }
        }

        internal bool IsAttached => pool != null;

        internal void Attach(UnitPool owner, int unitId)
        {
            if (pool != null) throw new InvalidOperationException("The unit already belongs to a battle.");
            pool = owner;
            id = unitId;
        }

        public int Id
        {
            get => Data.Id;
            set
            {
                if (pool != null) throw new InvalidOperationException("A deployed unit has a stable ID.");
                draft.Id = value;
            }
        }
        public string CardId { get => Data.CardId; set { Data.CardId = value; pool?.MarkEdited(); } }
        public BattleSide Side { get => Data.Side; set { Data.Side = value; pool?.MarkEdited(); } }
        public float X { get => Data.X; set { Data.X = value; pool?.MarkEdited(); } }
        public float Y { get => Data.Y; set { Data.Y = value; pool?.MarkEdited(); } }
        public float Speed { get => Data.Speed; set { Data.Speed = value; pool?.MarkEdited(); } }
        public float Facing { get => Data.Facing; set { Data.Facing = value; pool?.MarkEdited(); } }
        public int Hp { get => Data.Hp; set { if (pool != null) pool.SetHealth(id, value); else draft.Hp = value; } }
        public int MaxHp { get => Data.MaxHp; set { Data.MaxHp = value; pool?.MarkEdited(); } }
        public int Damage { get => Data.Damage; set { Data.Damage = value; pool?.MarkEdited(); } }
        public float Range { get => Data.Range; set { Data.Range = value; pool?.MarkEdited(); } }
        public float Interval { get => Data.Interval; set { Data.Interval = value; pool?.MarkEdited(); } }
        public float Cooldown { get => Data.Cooldown; set { Data.Cooldown = value; pool?.MarkEdited(); } }
        public float EngageY { get => Data.EngageY; set { Data.EngageY = value; pool?.MarkEdited(); } }
        public float SplashX { get => Data.SplashX; set { Data.SplashX = value; pool?.MarkEdited(); } }
        public float SplashY { get => Data.SplashY; set { Data.SplashY = value; pool?.MarkEdited(); } }
        public int DamageReduction { get => Data.DamageReduction; set { Data.DamageReduction = value; pool?.MarkEdited(); } }
        public GridPos? SourcePos { get => Data.SourcePos; set { Data.SourcePos = value; pool?.MarkEdited(); } }
        public CardSpec Card { get => Data.Card; set { Data.Card = value; pool?.MarkEdited(); } }
        public int ArmorPierce { get => Data.ArmorPierce; set { Data.ArmorPierce = value; pool?.MarkEdited(); } }
        public int Shield { get => Data.Shield; set { Data.Shield = value; pool?.MarkEdited(); } }
        public float ShieldRemaining { get => Data.ShieldRemaining; set { Data.ShieldRemaining = value; pool?.MarkEdited(); } }
        public int WaveBonusDamage { get => Data.WaveBonusDamage; set { Data.WaveBonusDamage = value; pool?.MarkEdited(); } }
        public float AttackRate { get => Data.AttackRate; set { Data.AttackRate = value; pool?.MarkEdited(); } }
        public int ChainTargets { get => Data.ChainTargets; set { Data.ChainTargets = value; pool?.MarkEdited(); } }
        public int ChainDamage { get => Data.ChainDamage; set { Data.ChainDamage = value; pool?.MarkEdited(); } }
        public float ChainRadius { get => Data.ChainRadius; set { Data.ChainRadius = value; pool?.MarkEdited(); } }
        public int ExplosionDamage { get => Data.ExplosionDamage; set { Data.ExplosionDamage = value; pool?.MarkEdited(); } }
        public float ExplosionRadiusX { get => Data.ExplosionRadiusX; set { Data.ExplosionRadiusX = value; pool?.MarkEdited(); } }
        public float ExplosionRadiusY { get => Data.ExplosionRadiusY; set { Data.ExplosionRadiusY = value; pool?.MarkEdited(); } }
        public float ReviveFraction { get => Data.ReviveFraction; set { Data.ReviveFraction = value; pool?.MarkEdited(); } }
        public bool HasRevived { get => Data.HasRevived; set { Data.HasRevived = value; pool?.MarkEdited(); } }
        public float GoldDropChance { get => Data.GoldDropChance; set { Data.GoldDropChance = value; pool?.MarkEdited(); } }
        public int GoldDropAmount { get => Data.GoldDropAmount; set { Data.GoldDropAmount = value; pool?.MarkEdited(); } }
        public int KillGold { get => Data.KillGold; set { Data.KillGold = value; pool?.MarkEdited(); } }
        public bool IsRanged { get => Data.IsRanged; set { Data.IsRanged = value; pool?.MarkEdited(); } }
        public bool IsBoss { get => Data.IsBoss; set { Data.IsBoss = value; pool?.MarkEdited(); } }
        public bool IsApproaching { get => Data.IsApproaching; set { Data.IsApproaching = value; pool?.MarkEdited(); } }
        public int TargetId { get => Data.TargetId; set { Data.TargetId = value; pool?.MarkEdited(); } }
        public string State { get => Data.State; set { Data.State = value; pool?.MarkEdited(); } }
        public bool IsPrincess { get => Data.IsPrincess; set { Data.IsPrincess = value; pool?.MarkEdited(); } }
        public bool IsGoldenPrincess { get => Data.IsGoldenPrincess; set { Data.IsGoldenPrincess = value; pool?.MarkEdited(); } }
        public float VisualScale { get => Data.VisualScale > 0f ? Data.VisualScale : 1f; set { Data.VisualScale = value; pool?.MarkEdited(); } }
        public float SlowFraction => Data.SlowFraction;
        public float SlowRemaining => Data.SlowRemaining;
        public float TemporaryAttackFraction => Data.TemporaryAttackFraction;
        public float TemporarySpeedFraction => Data.TemporarySpeedFraction;
        public float ManaFraction => Data.ManaFraction;
        public int ChainLightningStacks => Data.ChainLightningStacks;
        public float StunRemaining { get => Data.StunRemaining; set { Data.StunRemaining = value; pool?.MarkEdited(); } }
        public float Vulnerability => Data.Vulnerability;
        public int Level { get => Data.Level; set { Data.Level = value; pool?.MarkEdited(); } }
        public bool IsTower { get => Data.IsTower; set { Data.IsTower = value; pool?.MarkEdited(); } }
        public bool IsSpawner { get => Data.IsSpawner; set { Data.IsSpawner = value; pool?.MarkEdited(); } }
        public string SpawnCardId { get => Data.SpawnCardId; set { Data.SpawnCardId = value; pool?.MarkEdited(); } }
        public float SpawnInterval { get => Data.SpawnInterval; set { Data.SpawnInterval = value; pool?.MarkEdited(); } }
        public float SpawnTimer { get => Data.SpawnTimer; set { Data.SpawnTimer = value; pool?.MarkEdited(); } }
        public bool Alive => Data.Alive;
    }

    internal sealed class UnitPool : IReadOnlyList<Unit2D>
    {
        private const int BlockShift = 8;
        private const int BlockSize = 1 << BlockShift;
        private UnitState[][] states = new UnitState[4][];
        private Unit2D[][] handles = new Unit2D[4][];
        private readonly List<int> ids = new List<int>();
        private readonly List<int> activeIds = new List<int>();

        public int Count => ids.Count;
        public int EditVersion { get; private set; }
        public List<int> ActiveIds => activeIds;

        public ref UnitState this[int id] => ref states[id >> BlockShift][id & (BlockSize - 1)];
        Unit2D IReadOnlyList<Unit2D>.this[int index] => Handle(ids[index]);

        public void MarkEdited() { EditVersion++; }

        public void Add(int id, in UnitState state, bool actor, Unit2D handle = null)
        {
            int block = id >> BlockShift;
            GrowBlockTable(block);
            if (states[block] == null) states[block] = new UnitState[BlockSize];
            this[id] = state;
            this[id].Id = id;
            if (actor)
            {
                ids.Add(id);
                if (state.Alive) activeIds.Add(id);
            }
            if (handle != null) RegisterHandle(id, handle);
            MarkEdited();
        }

        public void Reserve(int lastId, int actorCount)
        {
            int lastBlock = lastId >> BlockShift;
            GrowBlockTable(lastBlock);
            for (int block = 0; block <= lastBlock; block++)
                if (states[block] == null) states[block] = new UnitState[BlockSize];
            ids.Capacity = Math.Max(ids.Capacity, actorCount);
            activeIds.Capacity = Math.Max(activeIds.Capacity, actorCount);
        }

        private void GrowBlockTable(int block)
        {
            if (block < states.Length) return;
            Array.Resize(ref states, Math.Max(block + 1, states.Length * 2));
            Array.Resize(ref handles, states.Length);
        }

        public Unit2D Handle(int id)
        {
            if (id == 0) return null;
            int block = id >> BlockShift;
            Unit2D handle = handles[block]?[id & (BlockSize - 1)];
            if (handle != null) return handle;
            handle = new Unit2D();
            RegisterHandle(id, handle);
            return handle;
        }

        private void RegisterHandle(int id, Unit2D handle)
        {
            int block = id >> BlockShift;
            if (handles[block] == null) handles[block] = new Unit2D[BlockSize];
            handles[block][id & (BlockSize - 1)] = handle;
            handle.Attach(this, id);
        }

        public void SetHealth(int id, int hp)
        {
            ref UnitState unit = ref this[id];
            bool reviving = !unit.Alive && hp > 0;
            unit.Hp = hp;
            if (reviving && ids.BinarySearch(id) >= 0)
            {
                int index = activeIds.BinarySearch(id);
                if (index < 0) activeIds.Insert(~index, id);
            }
            MarkEdited();
        }

        public void PruneDead()
        {
            int alive = 0;
            for (int index = 0; index < activeIds.Count; index++)
            {
                int id = activeIds[index];
                if (this[id].Alive) activeIds[alive++] = id;
            }
            if (alive < activeIds.Count)
            {
                activeIds.RemoveRange(alive, activeIds.Count - alive);
                MarkEdited();
            }
        }

        public IEnumerator<Unit2D> GetEnumerator()
        {
            for (int i = 0; i < ids.Count; i++) yield return Handle(ids[i]);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
