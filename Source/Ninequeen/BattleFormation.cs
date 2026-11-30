using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public struct ArmyStrengthSummary
    {
        public int FriendlyActiveUnits { get; internal set; }
        public int FriendlyReserveUnits { get; internal set; }
        public int EnemyActiveUnits { get; internal set; }
        public int EnemyPendingUnits { get; internal set; }
        public long FriendlyActiveHp { get; internal set; }
        public long FriendlyReserveHp { get; internal set; }
        public long EnemyActiveHp { get; internal set; }
        public long EnemyPendingHp { get; internal set; }
        public string FriendlyColor { get; internal set; }
        public string EnemyColor { get; internal set; }
        public long FriendlyHp { get { return FriendlyActiveHp + FriendlyReserveHp; } }
        public long EnemyHp { get { return EnemyActiveHp + EnemyPendingHp; } }
        public float Ratio { get { return FriendlyHp + EnemyHp == 0 ? 0.5f : (float)FriendlyHp / (FriendlyHp + EnemyHp); } }
    }

    public sealed class ReserveQueue
    {
        public GridPos? SourcePos { get { return Template.SourcePos; } }
        public float AnchorY { get { return Template.Y; } }
        public int Remaining { get; internal set; }
        internal UnitState Template;
        internal int Deployed;
    }

    public struct CellView
    {
        public GridPos Pos { get; internal set; }
        public string CardId { get; internal set; }
        public string Name { get; internal set; }
        public CardType Type { get; internal set; }
        public int ActualUnitCount { get; internal set; }
        public int Level { get; internal set; }
        public int MaxLevel { get; internal set; }
        public int EnchantCount { get; internal set; }
        public bool IsUnlocked { get; internal set; }
        public bool CanUnlock { get; internal set; }
    }

    public sealed partial class Battle2D
    {
        private readonly List<ReserveQueue> reserves = new List<ReserveQueue>();
        private int reserveCursor;
        private double reinforceElapsed;

        public IReadOnlyList<ReserveQueue> Reserves { get { return reserves; } }
        public string FriendlyThemeColor { get; internal set; } = "";
        public string EnemyThemeColor { get; internal set; } = "";
        public string EnemyMirrorColor { get; internal set; } = "";

        internal void PrepareWaveCapacity()
        {
            int futureUnits = pendingEnemies.Count;
            foreach (ReserveQueue reserve in reserves) futureUnits += reserve.Remaining;
            int actorCount = units.Count + futureUnits;
            int lastId = nextId - 1 + futureUnits;
            units.Reserve(lastId, actorCount);
            spatial.Reserve(actorCount);
            separationOffsets = new float[lastId + 1];
            viewBuffer = new EntityFrame[actorCount];
            events.Capacity = Math.Max(events.Capacity, actorCount * 8);
        }

        public ArmyStrengthSummary ArmyStrength
        {
            get
            {
                var summary = new ArmyStrengthSummary
                {
                    FriendlyColor = FriendlyThemeColor,
                    EnemyColor = IsMirrorMatch && EnemyMirrorColor.Length > 0 ? EnemyMirrorColor : EnemyThemeColor
                };
                foreach (int id in units.ActiveIds)
                {
                    ref UnitState unit = ref units[id];
                    if (!unit.Alive || unit.IsSpawner) continue;
                    if (unit.Side == BattleSide.Player)
                    {
                        summary.FriendlyActiveUnits++;
                        summary.FriendlyActiveHp += unit.Hp;
                    }
                    else
                    {
                        summary.EnemyActiveUnits++;
                        summary.EnemyActiveHp += unit.Hp;
                    }
                }
                foreach (ReserveQueue reserve in reserves)
                {
                    summary.FriendlyReserveUnits += reserve.Remaining;
                    summary.FriendlyReserveHp += (long)reserve.Remaining * reserve.Template.Hp;
                }
                for (int i = pendingIndex; i < pendingEnemies.Count; i++)
                {
                    summary.EnemyPendingUnits++;
                    summary.EnemyPendingHp += pendingEnemies[i].Spec.health;
                }
                return summary;
            }
        }

        private int LivingSoldiers()
        {
            int count = 0;
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (unit.Alive && unit.Side == BattleSide.Player && !unit.IsPrincess && !unit.IsSpawner && !unit.IsTower)
                    count++;
            }
            return count;
        }

        internal void DeploySquad(in UnitState template, int count, int initial, int formationIndex)
        {
            int deployed = Math.Min(Math.Min(count, Math.Max(0, initial)), Math.Max(0, cfg.maxActiveFriendlyUnits - LivingSoldiers()));
            FormationShape shape = template.Card.formationShape;
            float spacing = Math.Max(0f, template.Card.unitSpacing);
            int lanes = shape == FormationShape.Column ? 1 : Math.Min(shape == FormationShape.Phalanx ? 4 : 3, deployed);
            for (int i = 0; i < deployed; i++)
            {
                UnitState unit = template;
                int rank = i / lanes;
                int lane = i % lanes;
                unit.X = Math.Max(0f, Math.Min(cfg.fieldWidth, template.X - rank * spacing));
                if (shape == FormationShape.Skirmish)
                    unit.X = Math.Max(0f, unit.X - (lane % 2) * spacing * 0.5f);
                float formationY = (lane - (lanes - 1) * 0.5f) * spacing;
                if (lanes > 1)
                {
                    float halfWidth = (lanes - 1) * spacing * 0.5f;
                    float center = Math.Max(cfg.yMin + halfWidth, Math.Min(cfg.yMax - halfWidth, template.Y));
                    unit.Y = center + formationY;
                }
                else
                    unit.Y = template.Y + BattleCompiler.Jitter(formationIndex) * (deployed == 1 ? 1f : 0f);
                unit.Y = ClampGroundY(unit.Y);
                AddUnit(unit);
            }
            if (count > deployed) reserves.Add(new ReserveQueue { Template = template, Remaining = count - deployed });
        }

        private float ClampGroundY(float y)
        {
            return Math.Max(cfg.yMin, Math.Min(cfg.yMax, y));
        }

        private void TickReinforcements(float dt)
        {
            reinforceElapsed += dt;
            float interval = Math.Max(TickSeconds, cfg.reinforceInterval);
            while (reinforceElapsed + 0.000001 >= interval)
            {
                reinforceElapsed -= interval;
                int capacity = cfg.maxActiveFriendlyUnits - LivingSoldiers();
                for (int offset = 0; offset < reserves.Count && capacity > 0; offset++)
                {
                    int index = (reserveCursor + offset) % reserves.Count;
                    ReserveQueue reserve = reserves[index];
                    if (reserve.Remaining <= 0) continue;
                    int count = Math.Min(capacity, Math.Min(reserve.Remaining, Math.Max(1, cfg.reinforceBatchSize)));
                    for (int i = 0; i < count; i++)
                    {
                        UnitState unit = reserve.Template;
                        unit.X = Math.Max(0f, Math.Min(cfg.fieldWidth, cfg.leftSpawnX));
                        unit.Y = ClampGroundY(reserve.AnchorY + BattleCompiler.Jitter(reserve.Deployed++) * 0.35f);
                        unit.IsApproaching = true;
                        int id = AddUnit(unit);
                        events.Add(new BattleEvent { Kind = "UnitSpawned", TargetId = id, X = unit.X, Y = unit.Y });
                    }
                    reserve.Remaining -= count;
                    reserveCursor = (index + 1) % reserves.Count;
                    break;
                }
            }
        }

        internal void AddSpawner(UnitState emitter, in UnitState template)
        {
            emitter.SpawnQueueIndex = reserves.Count;
            reserves.Add(new ReserveQueue { Template = template });
            AddUnit(emitter);
        }

        private void TickSpawners(float dt)
        {
            foreach (int id in units.ActiveIds)
            {
                ref UnitState emitter = ref units[id];
                if (!emitter.Alive || !emitter.IsSpawner || emitter.SpawnQueueIndex < 0) continue;
                emitter.SpawnTimer += dt;
                if (emitter.SpawnTimer + 0.000001f < emitter.SpawnInterval) continue;
                emitter.SpawnTimer -= emitter.SpawnInterval;
                reserves[emitter.SpawnQueueIndex].Remaining += Math.Max(1, emitter.Card.effectCount);
            }
        }
    }
}
