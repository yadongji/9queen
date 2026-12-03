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
        public int InscribedSpellCount { get; internal set; }
        public int ChainCount { get; internal set; }
        public bool IsUnlocked { get; internal set; }
        public bool CanUnlock { get; internal set; }
    }

    public sealed partial class Battle2D
    {
        internal const int TroopsPerColumn = Battlefield2DConfig.MaxActiveTroopsPerCell / 2;
        private const float PreferredFormationSpacing = 0.52f;

        private readonly List<ReserveQueue> reserves = new List<ReserveQueue>();
        private readonly Dictionary<GridPos, int> livingFromCell = new Dictionary<GridPos, int>(BattleGrid.MaxSize * BattleGrid.MaxSize);
        private int livingFriendlyTroops;
        private int livingEnemyTroops;
        private int troopCountVersion = -1;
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
            // Each arrival and reserve template can introduce at most one CardId.
            // Include empty spawner queues; golden copies reuse their principal's ID.
            // Reserve containers only, preserving the original first-use registration order.
            int cardCapacity = cardIds.Count + pendingEnemies.Count + reserves.Count;
            cardIds.Capacity = Math.Max(cardIds.Capacity, cardCapacity);
            cardIndices.EnsureCapacity(cardCapacity);
            separationOffsets = new SeparationOffset[lastId + 1];
            viewBuffer = new EntityFrame[actorCount];
            events.Capacity = Math.Max(events.Capacity, actorCount * 32);
            greedTargets.Capacity = Math.Max(greedTargets.Capacity, actorCount);
            cleaveCandidates.Capacity = Math.Max(cleaveCandidates.Capacity, actorCount);
            if (chainVisits.Length < lastId + 1) chainVisits = new int[lastId + 1];
            PrepareCascadeHitBuffer();
            PrepareTowerEventCapacity(actorCount);
            PrepareTowerFactionRuntime(lastId);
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

        private static bool CountsAsActiveTroop(in UnitState unit) =>
            unit.Alive && !unit.IsPrincess && !unit.IsSpawner && !unit.IsTower;

        private void CountActiveTroop(in UnitState unit)
        {
            if (!CountsAsActiveTroop(unit)) return;
            if (unit.Side == BattleSide.Enemy)
            {
                livingEnemyTroops++;
                return;
            }
            livingFriendlyTroops++;
            if (unit.SourcePos is GridPos pos)
            {
                livingFromCell.TryGetValue(pos, out int count);
                livingFromCell[pos] = count + 1;
            }
        }

        // Deaths are removed from the pool in one pass after each tick. New arrivals
        // increment the cached counts directly, so spawning a full wave stays linear.
        private void UpdateTroopCounts()
        {
            if (troopCountVersion == units.EditVersion) return;
            livingFriendlyTroops = 0;
            livingEnemyTroops = 0;
            livingFromCell.Clear();
            foreach (int id in units.ActiveIds)
                CountActiveTroop(units[id]);
            troopCountVersion = units.EditVersion;
        }

        private int AvailableTroopSlots(BattleSide side, GridPos? source = null)
        {
            UpdateTroopCounts();
            int configured = side == BattleSide.Player ? cfg.maxActiveFriendlyUnits : cfg.maxActiveEnemyUnits;
            int occupied = side == BattleSide.Player ? livingFriendlyTroops : livingEnemyTroops;
            int slots = Math.Min(configured, Battlefield2DConfig.MaxActiveTroopsPerSide) - occupied;
            if (side == BattleSide.Player && source is GridPos pos)
            {
                livingFromCell.TryGetValue(pos, out int cellCount);
                slots = Math.Min(slots, Battlefield2DConfig.MaxActiveTroopsPerCell - cellCount);
            }
            return Math.Max(0, slots);
        }

        internal void DeploySquad(in UnitState template, int count)
        {
            int deployed = Math.Min(Math.Min(count, Battlefield2DConfig.MaxActiveTroopsPerCell),
                AvailableTroopSlots(BattleSide.Player, template.SourcePos));
            int frontCount = Math.Min(deployed, TroopsPerColumn);
            DeployColumn(template, template.X, frontCount, approaching: false);
            if (deployed > frontCount)
                DeployColumn(template, template.X - FormationColumnSpacing(cfg), deployed - frontCount,
                    approaching: false, alignWithFront: true);
            if (count > deployed) reserves.Add(new ReserveQueue { Template = template, Remaining = count - deployed });
        }

        internal static float FormationColumnSpacing(Battlefield2DConfig config) =>
            Math.Min(PreferredFormationSpacing, Math.Max(0f, config.fieldWidth) / (2 * BattleGrid.MaxSize - 1));

        private void DeployColumn(in UnitState template, float x, int count, bool approaching, bool alignWithFront = false)
        {
            float laneSpacing = Math.Min(PreferredFormationSpacing, 2f * formationHalfWidth / (TroopsPerColumn - 1));
            float laneCenter = alignWithFront ? (TroopsPerColumn - 1) * 0.5f - (TroopsPerColumn - count) / 2 :
                (count - 1) * 0.5f;
            x = Math.Max(0f, Math.Min(cfg.fieldWidth, x));
            for (int lane = 0; lane < count; lane++)
            {
                UnitState unit = template;
                unit.X = x;
                unit.Y = ClampGroundY(template.Y + (lane - laneCenter) * laneSpacing);
                unit.HasFormation = true;
                unit.FormationY = unit.Y;
                unit.FormationRowY = template.Y;
                unit.FormationRankOffset = approaching ? 0f : Math.Max(0f, template.X - x);
                unit.IsApproaching = approaching;
                int id = AddUnit(unit);
                if (approaching)
                    events.Add(new BattleEvent { Kind = "UnitSpawned", TargetId = id, X = unit.X, Y = unit.Y });
            }
        }

        private float ClampGroundY(float y)
        {
            return Math.Max(cfg.yMin, Math.Min(cfg.yMax, y));
        }

        private void TickReinforcements(float dt)
        {
            reinforceElapsed += dt;
            float interval = Math.Max(TickSeconds, cfg.reinforceInterval);
            int maxColumn = Math.Min(TroopsPerColumn, Math.Max(1, cfg.reinforceBatchSize));
            maxColumn = Math.Min(maxColumn, cfg.maxActiveFriendlyUnits);
            while (reinforceElapsed + 0.000001 >= interval)
            {
                reinforceElapsed -= interval;
                int capacity = AvailableTroopSlots(BattleSide.Player);
                for (int offset = 0; offset < reserves.Count && capacity > 0; offset++)
                {
                    int index = (reserveCursor + offset) % reserves.Count;
                    ReserveQueue reserve = reserves[index];
                    if (reserve.Remaining <= 0) continue;
                    int slots = AvailableTroopSlots(BattleSide.Player, reserve.SourcePos);
                    int count = Math.Min(reserve.Remaining, maxColumn);
                    if (slots < count) continue;
                    DeployColumn(reserve.Template, cfg.leftSpawnX, count, approaching: true);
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
