// 9queen 战斗内核 · 2D 横板对推（带 Y 轴景深）
// 棋盘负责构筑（光环/附魔/手牌），这里负责演出：单位自动部署、自动索敌、自动对推。
// 战斗内唯一的玩家输入是公主三态指令。纯 C#，零 UnityEngine 依赖。

using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public enum BattleSide
    {
        Player,
        Enemy
    }

    public enum PrincessCommand
    {
        Hold = 0,
        Advance = 1,
        Retreat = 2
    }

    public enum FormationBand
    {
        Princess,
        Tower,
        Front,
        Mid,
        Back
    }

    public sealed class Battlefield2DConfig
    {
        public const int MaxActiveTroopsPerSide = 500;
        public const int MaxActiveTroopsPerCell = 20;

        public float fieldWidth = 16f;
        public float yMin = -13.75f;
        public float yMax = 13.75f;

        public float princessStartX = 2f;
        public float princessMinX = 1.5f;
        public float princessMaxX = 13.5f;

        public float separationRadius = 0.36f;
        public float yWeight = 0.65f;

        public float princessSpeed = 2.2f;
        public float troopSpeed = 1.5f;
        public float enemyApproachSpeedMult = 1.8f;

        public float towerX = 0.0f;
        public float spawnX = 1.5f;

        public float frontX = 5.0f;
        public float midX = 4.0f;
        public float backX = 3.0f;

        public float meleeEngageY = 0.8f;
        public float rangedEngageY = 2.5f;
        public float leftSpawnX = 0f;
        public float reinforceInterval = 1.5f;
        public int reinforceBatchSize = Battle2D.TroopsPerColumn;
        public int maxActiveFriendlyUnits = MaxActiveTroopsPerSide;
        public int maxActiveEnemyUnits = MaxActiveTroopsPerSide;
        public float spatialCellSize = 1f;
        public int targetCandidatesPerCell = 64;
        public int separationCandidatesPerCell = 32;
        public float reinforceApproachSpeedMult = 1.5f;
        public float targetAlertRange = 6f;
        public int battleGoldCap = 40;
        public float goldenPrincessStatFraction = 0.6f;
    }

    public sealed class TowerEmitter
    {
        public int Id;
        public string CardId = "";
        public float OriginY;
        public int Damage;
        public float Range;
        public float Interval;
        public float Cooldown;
        public float SplashX;
        public float SplashY;
        public Unit2D Source;
        public float X;
        public int HealAmount;
        public bool GlobalTargeting;
        public string TargetPriority = "Frontmost";
        public int ProjectileCount = 1;
        public bool SplitDamage;
    }

    /// <summary>给表现层的只读快照。</summary>
    public struct EntityView
    {
        public int Id;
        public string CardId;
        public BattleSide Side;
        public float X;
        public float Y;
        public int Hp;
        public int MaxHp;
        public bool IsPrincess;
        public bool IsGoldenPrincess;
        public float Facing;
        public GridPos? SourcePos;
        public int Shield;
    }

    public struct BattleEvent
    {
        public string Kind;
        public string CardId;
        public int SourceId;
        public int TargetId;
        public float X;
        public float Y;
        public float SourceX;
        public float SourceY;
        public float RadiusX;
        public float RadiusY;
        public int Amount;
        public float Facing;
        public bool IsEnemy;
        public bool IsPrincess;
        public bool IsGoldenPrincess;
        public float VisualScale;
    }

    public sealed partial class Battle2D
    {
        public const float TickSeconds = 1f / 30f;

        private readonly Battlefield2DConfig cfg;
        private readonly float formationHalfWidth;
        private readonly float rowHalfWidth;
        private readonly UnitPool units = new UnitPool();
        private readonly BattleSpatialGrid spatial;
        private int princessId;
        private float supportRadius;
        private readonly List<BattleEvent> events = new List<BattleEvent>();
        private readonly List<WaveModifier> waveModifiers = new List<WaveModifier>();
        private readonly List<TowerEmitter> towers = new List<TowerEmitter>();
        private SeparationOffset[] separationOffsets = new SeparationOffset[16];

        private struct SeparationOffset
        {
            public float X;
            public float Y;
        }

        private readonly List<EnemyArrival> pendingEnemies = new List<EnemyArrival>();

        private struct EnemyArrival
        {
            public EnemySpec Spec;
            public double At;
            public bool Staggered;
            public float X;
            public float Y;
        }
        private int pendingIndex;
        private double battleElapsed;
        private int nextId = 1;
        public long TotalDamage { get; private set; }
        public int TotalSwings { get; private set; }

        public PrincessCommand Command { get; private set; }
        public int TickCount { get; private set; }
        public bool IsOver { get; private set; }
        public bool Victory { get; private set; }
        public Battlefield2DConfig Config { get { return cfg; } }
        public IReadOnlyList<Unit2D> Units { get { return units; } }
        public IReadOnlyList<TowerEmitter> Towers { get { return towers; } }
        public string FriendlyFaction { get; set; } = "";
        public string EnemyFaction { get; set; } = "";

        public bool IsMirrorMatch
        {
            get { return !string.IsNullOrEmpty(FriendlyFaction) && FriendlyFaction == EnemyFaction; }
        }

        public float StrengthRatio { get { return ArmyStrength.Ratio; } }

        public TowerEmitter AddTowerEmitter(TowerEmitter emitter)
        {
            if (emitter.Source == null)
                emitter.Source = new Unit2D { CardId = emitter.CardId, IsTower = true, Damage = emitter.Damage, X = emitter.X, Y = emitter.OriginY };
            if (emitter.Source.IsAttached) throw new InvalidOperationException("The emitter already belongs to a battle.");
            return AddTowerEmitter(emitter, emitter.Source.Data);
        }

        internal TowerEmitter AddTowerEmitter(TowerEmitter emitter, in UnitState source)
        {
            emitter.Id = nextId++;
            if (emitter.Source == null) emitter.Source = new Unit2D();
            units.Add(emitter.Id, source, actor: false, handle: emitter.Source);
            towers.Add(emitter);
            return emitter;
        }
        public IReadOnlyList<BattleEvent> Events { get { return events; } }

        public Battle2D(Battlefield2DConfig config)
        {
            cfg = config ?? new Battlefield2DConfig();
            rowHalfWidth = BattleCompiler.RowBandWidth(cfg) * 0.5f;
            formationHalfWidth = rowHalfWidth * 0.9f;
            spatial = new BattleSpatialGrid(cfg);
            Command = PrincessCommand.Hold;
        }

        public Battle2D(Battlefield2DConfig config, WaveSpec wave, IList<EnemySpec> roster)
            : this(config, wave, roster, "", 1f) { }

        internal Battle2D(Battlefield2DConfig config, WaveSpec wave, IList<EnemySpec> roster, string faction, float scale)
            : this(config)
        {
            if (wave == null) return;
            double at = 0;
            void Schedule(WaveEntry[] entries, float interval)
            {
                foreach (WaveEntry entry in entries)
                {
                    EnemySpec enemy = FindSpec(roster, entry.id);
                    if (enemy == null || (!string.IsNullOrEmpty(faction) && enemy.faction != faction)) continue;
                    EnemySpec spec = enemy.Copy();
                    spec.health = Math.Max(1, (int)Math.Round(spec.health * wave.healthScale * scale));
                    spec.damage = Math.Max(1, (int)Math.Round(spec.damage * wave.damageScale * scale));
                    if (EnemyFaction.Length == 0 && entry.count > 0) EnemyFaction = spec.faction;
                    for (int count = 0; count < entry.count; count++)
                    {
                        pendingEnemies.Add(new EnemyArrival { Spec = spec, At = at, Staggered = interval > 0f });
                        at += interval;
                    }
                }
            }

            if (wave.pulses.Length == 0)
                Schedule(wave.roster, wave.spawnInterval > 0f ? Math.Max(0.2f, wave.spawnInterval) : 0f);
            else
            {
                foreach (WavePulse pulse in wave.pulses)
                {
                    double lastArrival = pendingEnemies.Count == 0 ? at : pendingEnemies[pendingEnemies.Count - 1].At;
                    at = lastArrival + Math.Max(0f, pulse.delay);
                    Schedule(pulse.roster, Math.Max(0f, pulse.interval));
                }
            }
            PositionEnemyArrivals();
        }

        private void PositionEnemyArrivals()
        {
            float spacing = Math.Max(0.35f, cfg.separationRadius * 1.02f);
            float centerY = (cfg.yMax + cfg.yMin) * 0.5f;
            float border = Math.Min(spacing * 0.5f, cfg.fieldWidth * 0.05f);
            float rowWidth = Math.Max(0f, cfg.yMax - cfg.yMin - 2f * border);
            int maxFiles = Math.Max(1, (int)(rowWidth / spacing) + 1);
            float right = cfg.fieldWidth - border;

            int first = 0;
            while (first < pendingEnemies.Count)
            {
                int end = first + 1;
                double at = pendingEnemies[first].At;
                while (end < pendingEnemies.Count && pendingEnemies[end].At == at) end++;

                int count = end - first;
                int files = Math.Min(maxFiles, Math.Min(count, (int)Math.Ceiling(Math.Sqrt(count * 2.0))));
                int ranks = (count + files - 1) / files;
                float rankSpacing = ranks > 1 ? Math.Min(spacing, (right - cfg.fieldWidth * 0.5f) / (ranks - 1)) : 0f;
                for (int offset = 0; offset < count; offset++)
                {
                    int rank = offset / files;
                    int file = offset % files;
                    int filesInRank = Math.Min(files, count - rank * files);
                    EnemyArrival arrival = pendingEnemies[first + offset];
                    arrival.X = right - (ranks - rank - 1) * rankSpacing;
                    arrival.Y = centerY + (file - (filesInRank - 1) * 0.5f) * spacing;
                    // Only explicitly staggered singleton arrivals use the legacy lateral spawn sequence.
                    arrival.Staggered = count == 1 && arrival.Staggered;
                    pendingEnemies[first + offset] = arrival;
                }
                first = end;
            }
        }

        private static EnemySpec FindSpec(IList<EnemySpec> roster, string id)
        {
            if (roster == null)
                return null;
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i] != null && roster[i].id == id)
                    return roster[i];
            }
            return null;
        }

        public Unit2D Princess => units.Handle(princessId);

        public Unit2D AddUnit(Unit2D unit)
        {
            if (unit == null) throw new ArgumentNullException(nameof(unit));
            if (unit.IsAttached) throw new InvalidOperationException("The unit already belongs to a battle.");
            AddUnit(unit.Data, unit);
            return unit;
        }

        internal int AddUnit(in UnitState state, Unit2D handle = null)
        {
            // Older probes deploy IsTower units directly. Register them through the same
            // offscreen emitter path so they never inherit soldier range or movement rules.
            if (state.IsTower)
            {
                CardSpec card = state.Card;
                return AddTowerEmitter(new TowerEmitter
                {
                    Source = handle, CardId = state.CardId, X = state.X, OriginY = state.Y,
                    Damage = state.Damage, Range = state.Range, Interval = state.Interval,
                    Cooldown = state.Cooldown, SplashX = state.SplashX, SplashY = state.SplashY,
                    GlobalTargeting = true, TargetPriority = card?.towerTargetPriority ?? "Frontmost",
                    ProjectileCount = BattleCompiler.AtLevel(card?.towerProjectilesByLevel, state.Level, 1),
                    SplitDamage = card?.towerSplitDamage == true,
                    HealAmount = card == null ? 0 : (int)Math.Round(card.healAmount * card.EffectMultiplier(state.Level))
                }, state).Id;
            }
            UpdateTroopCounts();
            if (CountsAsActiveTroop(state) && AvailableTroopSlots(state.Side, state.SourcePos) == 0)
                throw new InvalidOperationException("The soldier must wait for an active battle slot.");

            int id = nextId++;
            units.Add(id, state, actor: true, handle: handle);
            units[id].CardIndex = RegisterCard(state.CardId ?? "");
            if (state.IsPrincess && princessId == 0) princessId = id;
            if (state.IsGoldenPrincess) GoldenPrincessSpawned++;
            CountActiveTroop(state);
            troopCountVersion = units.EditVersion;
            return id;
        }

        public Unit2D AddPrincess(float x, int hp)
        {
            UnitState unit = UnitState.Default;
            unit.CardId = "princess";
            unit.X = x;
            unit.Hp = unit.MaxHp = hp;
            unit.Damage = 6;
            unit.Range = 1.2f;
            unit.EngageY = cfg.rangedEngageY;
            unit.IsPrincess = true;
            unit.Speed = cfg.princessSpeed;
            return units.Handle(AddUnit(unit));
        }

        public void AddWaveModifier(WaveModifier modifier)
        {
            if (modifier == null)
                return;

            waveModifiers.Add(new WaveModifier
            {
                effect = modifier.effect,
                power = modifier.power,
                interval = Math.Max(0.2f, modifier.interval),
                maxTriggers = Math.Max(1, modifier.maxTriggers),
                triggersLeft = Math.Max(1, modifier.maxTriggers),
                timer = 0f
            });
        }

        public ActionResult SetPrincessCommand(PrincessCommand command)
        {
            if (IsOver)
                return ActionResult.WrongPhase;
            if (command != PrincessCommand.Hold && command != PrincessCommand.Advance && command != PrincessCommand.Retreat)
                return ActionResult.InvalidTarget;
            Command = command;
            return ActionResult.Ok;
        }

        public void Step(float dt)
        {
            if (IsOver)
                return;

            TickCount++;
            StopDefeatedInscriptionCasters();
            TickSpawners(dt);
            TickReinforcements(dt);
            TickSpawns(dt);
            TickCombatTimers(dt);
            spatial.Rebuild(units);
            TickTowerFaction(dt);
            TickTowers(dt);
            TickPrincess(dt);
            TickSide(BattleSide.Player, dt);
            spatial.Rebuild(units);
            TickSide(BattleSide.Enemy, dt);
            spatial.Rebuild(units);
            Separate(dt);
            ClampY();
            TickWaveModifiers(dt);
            units.PruneDead();
            CheckEnd();
        }

        private bool LowerHealthRatio(int id, int other)
        {
            long lhs = (long)units[id].Hp * units[other].MaxHp;
            long rhs = (long)units[other].Hp * units[id].MaxHp;
            return lhs < rhs || (lhs == rhs && id < other);
        }

        private void TickPrincess(float dt)
        {
            if (princessId == 0 || !units[princessId].Alive) return;
            ref UnitState princess = ref units[princessId];
            if (princess.StunRemaining > 0f) { princess.State = "Hold"; return; }
            int target = ResolveTarget(ref princess, inRangeOnly: true);
            princess.State = "Hold";
            float previousX = princess.X;

            if (Command == PrincessCommand.Advance && target == 0)
            {
                princess.X = Math.Min(cfg.princessMaxX, princess.X + EffectiveMoveSpeed(princess) * dt);
                princess.Facing = 1f;
                if (princess.X != previousX) princess.State = "Move";
                return;
            }

            if (Command == PrincessCommand.Retreat && princess.X > cfg.princessMinX + 0.001f)
            {
                princess.X = Math.Max(cfg.princessMinX, princess.X - EffectiveMoveSpeed(princess) * dt);
                princess.Facing = 1f;
                if (princess.X != previousX) princess.State = "Retreat";
                return;
            }

            if (target != 0) Attack(princessId, target);
        }

        private void TickSide(BattleSide side, float dt)
        {
            List<int> active = units.ActiveIds;
            for (int i = 0; i < active.Count; i++)
            {
                int id = active[i];
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsPrincess || unit.IsSpawner || unit.Side != side) continue;
                if (unit.StunRemaining > 0f) { unit.State = "Hold"; continue; }

                int targetId = unit.HasFormation
                    ? ResolveFormationTarget(ref unit)
                    : ResolveTarget(ref unit, inRangeOnly: unit.IsEntering);
                if (targetId != 0)
                {
                    ref UnitState target = ref units[targetId];
                    if (unit.IsApproaching && Math.Abs(target.X - unit.X) <= cfg.targetAlertRange)
                        unit.IsApproaching = false;
                    if (InRange(unit, target))
                    {
                        unit.IsEntering = false;
                        if (target.X != unit.X) unit.Facing = Math.Sign(target.X - unit.X);
                        Attack(id, targetId);
                        continue;
                    }
                }

                float previousX = unit.X;
                float previousY = unit.Y;
                MoveTowards(ref unit, targetId, dt);
                unit.State = unit.X != previousX || unit.Y != previousY ? "Move" : "Hold";
            }
        }

        private bool IsAlive(int id) => id > 0 && id < nextId && units[id].Alive;

        private int ResolveFormationTarget(ref UnitState unit)
        {
            int current = unit.TargetId;
            bool trackingEnemy = IsAlive(current) && units[current].Side == BattleSide.Enemy;
            if (unit.IsSweeping && trackingEnemy) return current;

            float edgeDistance = Math.Max(cfg.separationRadius, 0.5f);
            if (unit.X < cfg.fieldWidth - edgeDistance)
            {
                float bottom = unit.FormationRowY - rowHalfWidth;
                float top = unit.FormationRowY + rowHalfWidth;
                bool huntsRanged = unit.Card?.huntRanged == true;
                int ahead = 0;
                if (trackingEnemy)
                {
                    ref UnitState target = ref units[current];
                    if (target.X >= unit.X && target.Y >= bottom && target.Y <= top && (!huntsRanged || target.IsRanged))
                        ahead = current;
                }
                if (ahead == 0 && huntsRanged)
                    ahead = spatial.FindNearestEnemy(units, unit.X, unit.Y, unit.X, bottom, top, GridChannel.EnemyRanged);
                if (ahead == 0)
                    ahead = spatial.FindNearestEnemy(units, unit.X, unit.Y, unit.X, bottom, top);

                if (ahead != 0 && Math.Abs(units[ahead].Y - ClampToHomeRow(unit, units[ahead].Y)) <= unit.EngageY)
                {
                    unit.IsSweeping = false;
                    if (trackingEnemy && InRange(unit, units[current])) return current;
                    int nearby = units[ahead].X - unit.X <= cfg.targetAlertRange
                        ? AcquirePlayerTarget(unit, inRangeOnly: true) : 0;
                    unit.TargetId = nearby != 0 ? nearby : ahead;
                    return unit.TargetId;
                }
            }

            unit.TargetId = spatial.FindNearestEnemy(units, unit.X, unit.Y);
            unit.IsSweeping = unit.TargetId != 0;
            return unit.TargetId;
        }

        private int ResolveTarget(ref UnitState unit, bool inRangeOnly = false)
        {
            int currentId = unit.TargetId;
            if (IsAlive(currentId))
            {
                ref UnitState current = ref units[currentId];
                if (current.Side != unit.Side && (unit.Card?.huntRanged != true || current.IsRanged))
                {
                    if (InRange(unit, current)) return currentId;
                    float gap = Math.Abs(current.X - unit.X);
                    bool canPursue = !inRangeOnly && (unit.Side == BattleSide.Player
                        ? CanAdvanceToward(unit, current)
                        : !current.IsPrincess && gap <= cfg.targetAlertRange);
                    if (canPursue)
                    {
                        if (unit.Side == BattleSide.Player && gap <= cfg.targetAlertRange)
                        {
                            int nearby = AcquirePlayerTarget(unit, inRangeOnly: true);
                            if (nearby != 0) unit.TargetId = nearby;
                        }
                        return unit.TargetId;
                    }
                }
            }

            unit.TargetId = unit.Side == BattleSide.Player ? AcquirePlayerTarget(unit, inRangeOnly) : AcquireEnemyTarget(unit, inRangeOnly);
            return unit.TargetId;
        }

        /// <summary>输出双方存活、累计伤害，以及少量单位的坐标与当前目标。</summary>
        public string Diagnostics()
        {
            ArmyStrengthSummary strength = ArmyStrength;
            var text = new System.Text.StringBuilder();
            text.Append("t=").Append((TickCount * TickSeconds).ToString("F1"))
                .Append("s alive=").Append(strength.FriendlyActiveUnits).Append('/').Append(strength.EnemyActiveUnits)
                .Append(" dmg=").Append(TotalDamage).Append(" swings=").Append(TotalSwings);
            AppendUnits(BattleSide.Player, " | 己方: ");
            AppendUnits(BattleSide.Enemy, " | 敌方: ");
            return text.ToString();

            void AppendUnits(BattleSide side, string label)
            {
                text.Append(label);
                int shown = 0;
                foreach (int id in units.ActiveIds)
                {
                    ref UnitState unit = ref units[id];
                    if (!unit.Alive || unit.Side != side || unit.IsPrincess || unit.IsSpawner) continue;
                    text.Append(unit.CardId).Append('(').Append(unit.X.ToString("F1")).Append(',').Append(unit.Y.ToString("F1"))
                        .Append(") tgt=").Append(unit.TargetId).Append(' ').Append(unit.State);
                    if (IsAlive(unit.TargetId))
                    {
                        ref UnitState target = ref units[unit.TargetId];
                        text.Append(" dx=").Append(Math.Abs(target.X - unit.X).ToString("F2"))
                            .Append(" dy=").Append(Math.Abs(target.Y - unit.Y).ToString("F2"));
                    }
                    text.Append("; ");
                    if (++shown == 3) break;
                }
            }
        }

        private uint QuerySeed(int id) => unchecked((uint)id * 2654435761u + (uint)TickCount * 2246822519u);
        private float FullReach => Math.Max(cfg.fieldWidth, cfg.yMax - cfg.yMin);

        private int AcquirePlayerTarget(in UnitState unit, bool inRangeOnly)
        {
            if (unit.IsTower) return LeftmostEnemy();
            float reach = inRangeOnly ? Math.Max(unit.Range, unit.EngageY) : FullReach;
            if (unit.Card?.huntRanged == true)
            {
                int ranged = 0;
                foreach (int id in spatial.Query(unit.X, unit.Y, reach, GridChannel.EnemyRanged, cfg.targetCandidatesPerCell, QuerySeed(unit.Id)))
                {
                    ref UnitState candidate = ref units[id];
                    if (!candidate.Alive || (inRangeOnly ? !InRange(unit, candidate) : !CanAdvanceToward(unit, candidate)))
                        continue;
                    if (ranged == 0 || candidate.X > units[ranged].X || (candidate.X == units[ranged].X && id < ranged))
                        ranged = id;
                }
                if (ranged != 0) return ranged;
            }

            int best = 0;
            float score = float.MaxValue;
            bool bestInRange = false;
            float weight = cfg.yWeight * cfg.yWeight;
            foreach (int id in spatial.Query(unit.X, unit.Y, reach, GridChannel.Enemy, cfg.targetCandidatesPerCell, QuerySeed(unit.Id)))
            {
                ref UnitState other = ref units[id];
                if (!other.Alive) continue;
                bool inRange = InRange(unit, other);
                if (!inRange && (inRangeOnly || bestInRange || !CanAdvanceToward(unit, other))) continue;
                float dx = other.X - unit.X;
                float dy = other.Y - unit.Y;
                float distance = dx * dx + weight * dy * dy;
                if ((inRange && !bestInRange) || distance < score || (distance == score && id < best))
                {
                    best = id;
                    score = distance;
                    bestInRange = inRange;
                }
            }
            return best;
        }

        private int AcquireEnemyTarget(in UnitState unit, bool inRangeOnly)
        {
            int best = 0;
            float score = float.MaxValue;
            float reach = inRangeOnly ? Math.Max(unit.Range, unit.EngageY) : Math.Max(cfg.targetAlertRange, cfg.yMax - cfg.yMin);
            foreach (int id in spatial.Query(unit.X, unit.Y, reach, GridChannel.Player, cfg.targetCandidatesPerCell, QuerySeed(unit.Id)))
            {
                ref UnitState other = ref units[id];
                if (!other.Alive || other.IsPrincess) continue;
                float dx = Math.Abs(other.X - unit.X);
                if (inRangeOnly ? !InRange(unit, other) : dx > cfg.targetAlertRange) continue;
                float dy = (other.Y - unit.Y) * cfg.yWeight;
                float distance = dx * dx + dy * dy;
                if (distance < score || (distance == score && id < best))
                {
                    best = id;
                    score = distance;
                }
            }
            if (best != 0) return best;
            return !inRangeOnly || (IsAlive(princessId) && InRange(unit, units[princessId])) ? princessId : 0;
        }

        private int LeftmostEnemy()
        {
            int best = 0;
            foreach (int id in spatial.Query(0f, 0f, FullReach, GridChannel.Enemy))
            {
                ref UnitState other = ref units[id];
                if (!other.Alive) continue;
                if (best == 0 || other.X < units[best].X || (other.X == units[best].X && id < best)) best = id;
            }
            return best;
        }

        private static bool InRange(in UnitState attacker, in UnitState target)
        {
            return Math.Abs(target.X - attacker.X) <= attacker.Range &&
                Math.Abs(target.Y - attacker.Y) <= attacker.EngageY;
        }

        private float ClampToHomeRow(in UnitState unit, float y)
        {
            return Math.Max(unit.FormationRowY - formationHalfWidth, Math.Min(unit.FormationRowY + formationHalfWidth, y));
        }

        private float ClampFormationY(in UnitState unit, float y)
        {
            // A sweeping troop can move freely across rows. When it resumes marching, let it return on foot.
            if (unit.HasFormation && !unit.IsSweeping && Math.Abs(unit.Y - unit.FormationRowY) <= formationHalfWidth)
                y = ClampToHomeRow(unit, y);
            return ClampGroundY(y);
        }

        private bool CanAdvanceToward(in UnitState unit, in UnitState target)
        {
            return target.X >= unit.X - unit.Range &&
                (!unit.HasFormation || Math.Abs(target.Y - ClampFormationY(unit, target.Y)) <= unit.EngageY);
        }

        private void MoveTowards(ref UnitState unit, int targetId, float dt)
        {
            bool friendly = unit.Side == BattleSide.Player;
            if (unit.IsEntering)
            {
                float midfield = cfg.fieldWidth * 0.5f;
                if (unit.X > midfield)
                {
                    float entrySpeed = Math.Max(unit.Speed, cfg.troopSpeed * cfg.enemyApproachSpeedMult) * (1f - unit.SlowFraction);
                    unit.X = Math.Max(midfield, unit.X - entrySpeed * dt);
                    unit.IsEntering = unit.X > midfield;
                    unit.Facing = -1f;
                    return;
                }
                unit.IsEntering = false;
            }

            float step = EffectiveMoveSpeed(unit) * dt * (friendly && unit.IsApproaching ? Math.Max(1f, cfg.reinforceApproachSpeedMult) : 1f);
            float moveX = friendly ? step : -step;
            if (targetId != 0)
            {
                ref UnitState target = ref units[targetId];
                float dx = target.X - unit.X;
                if (unit.IsSweeping)
                {
                    float sweepDeltaY = target.Y - unit.Y;
                    float distance = (float)Math.Sqrt(dx * dx + sweepDeltaY * sweepDeltaY);
                    if (distance > 0f)
                    {
                        float fraction = Math.Min(1f, step / distance);
                        unit.X += dx * fraction;
                        unit.Y += sweepDeltaY * fraction;
                        if (dx != 0f && step > 0f) unit.Facing = Math.Sign(dx);
                    }
                    return;
                }
                float distanceToRange = Math.Max(0f, Math.Abs(dx) - unit.Range * 0.9f);
                moveX = (friendly ? Math.Max(0, Math.Sign(dx)) : Math.Sign(dx)) * Math.Min(step, distanceToRange);
                float preferredY = unit.HasFormation ? unit.FormationY : unit.Y;
                if (!unit.HasFormation || Math.Abs(dx) <= unit.Range + step)
                {
                    float engage = unit.EngageY * 0.9f;
                    preferredY = Math.Max(target.Y - engage, Math.Min(target.Y + engage, preferredY));
                    if (unit.HasFormation) preferredY = ClampToHomeRow(unit, preferredY);
                    preferredY = ClampGroundY(preferredY);
                }
                float dy = preferredY - unit.Y;
                unit.Y += Math.Sign(dy) * Math.Min(step * (friendly ? 1f : 1.5f), Math.Abs(dy));
            }
            else if (unit.HasFormation)
            {
                // Preserve the deployment ranks while marching without a local enemy.
                moveX = Math.Min(step, Math.Max(0f, cfg.fieldWidth - unit.FormationRankOffset - unit.X));
                float dy = unit.FormationY - unit.Y;
                unit.Y += Math.Sign(dy) * Math.Min(step, Math.Abs(dy));
            }

            unit.X += moveX;
            if (moveX != 0f) unit.Facing = Math.Sign(moveX);
        }

        private void TickSpawns(float dt)
        {
            int slots = AvailableTroopSlots(BattleSide.Enemy);
            while (slots > 0 && pendingIndex < pendingEnemies.Count &&
                pendingEnemies[pendingIndex].At <= battleElapsed + 0.000001)
            {
                EnemyArrival arrival = pendingEnemies[pendingIndex++];
                EnemySpec spec = arrival.Spec;
                UnitState unit = UnitState.Default;
                unit.CardId = spec.id;
                unit.Side = BattleSide.Enemy;
                unit.X = arrival.X;
                unit.Y = arrival.Y;
                if (arrival.Staggered)
                {
                    int seed = nextId * 73;
                    unit.X = cfg.fieldWidth;
                    unit.Y = cfg.yMin + (seed % 100) / 100f * (cfg.yMax - cfg.yMin);
                }
                unit.IsEntering = true;
                unit.Facing = -1f;
                unit.Hp = unit.MaxHp = spec.health;
                unit.Damage = spec.damage;
                unit.Range = Math.Max(0.1f, spec.range);
                unit.Interval = Math.Max(0.1f, spec.interval);
                unit.EngageY = spec.engageYThreshold > 0f ? spec.engageYThreshold :
                    (spec.ranged ? cfg.rangedEngageY : cfg.meleeEngageY);
                unit.Speed = Math.Max(0.2f, spec.speed);
                unit.DamageReduction = Math.Max(0, (int)Math.Round(spec.armor));
                unit.KillGold = spec.killGold;
                unit.IsRanged = spec.ranged;
                unit.IsBoss = spec.isBoss;
                unit.VisualScale = Math.Max(.1f, spec.scale);
                unit.CleaveRadius = spec.cleaveRadius;
                unit.CleaveMaxTargets = spec.cleaveMaxTargets;
                unit.CleaveDamageMultiplier = spec.cleaveDamageMultiplier;
                int id = AddUnit(unit);
                events.Add(new BattleEvent { Kind = "EnemySpawned", TargetId = id, X = unit.X, Y = unit.Y });
                slots--;
            }
            battleElapsed += dt;
        }

        private void TickWaveModifiers(float dt)
        {
            for (int i = waveModifiers.Count - 1; i >= 0; i--)
            {
                WaveModifier mod = waveModifiers[i];
                if (mod.triggersLeft <= 0)
                {
                    waveModifiers.RemoveAt(i);
                    continue;
                }

                mod.timer += dt;
                while (mod.timer >= mod.interval && mod.triggersLeft > 0)
                {
                    mod.timer -= mod.interval;
                    mod.triggersLeft--;
                    TriggerWaveModifier(mod);
                }

                if (mod.triggersLeft <= 0)
                    waveModifiers.RemoveAt(i);
            }
        }

        private void TriggerWaveModifier(WaveModifier mod)
        {
            if (mod.effect != "fire") return;
            int frontId = LeftmostEnemy();
            if (frontId == 0) return;
            ref UnitState front = ref units[frontId];

            const float rx = 1.6f;
            const float ry = 1.4f;
            int damage = (int)Math.Round(mod.power);
            foreach (int id in spatial.Query(front.X, front.Y, rx, GridChannel.Enemy))
            {
                ref UnitState target = ref units[id];
                if (!target.Alive) continue;
                float dx = (target.X - front.X) / rx;
                float dy = (target.Y - front.Y) / ry;
                if (dx * dx + dy * dy <= 1f) Hit(0, id, damage);
            }
            events.Add(new BattleEvent { Kind = "WaveModifierTriggered", X = front.X, Y = front.Y, RadiusX = rx, RadiusY = ry, Amount = damage });
        }

        private void Separate(float dt)
        {
            float radius = cfg.separationRadius;
            if (radius <= 0f || dt <= 0f) return;

            if (separationOffsets.Length < nextId)
                Array.Resize(ref separationOffsets, Math.Max(nextId, separationOffsets.Length * 2));
            foreach (int id in units.ActiveIds) separationOffsets[id] = default;

            foreach (int id in units.ActiveIds)
            {
                ref UnitState a = ref units[id];
                if (!CountsAsActiveTroop(a)) continue;
                SeparateNearby(id, a, radius, (GridChannel)a.Side);
                if (a.Side == BattleSide.Player) SeparateNearby(id, a, radius, GridChannel.Enemy);
            }

            // Keep contact corrections soft even for stationary shooters and bound dense-pile displacement.
            float limit = Math.Min(dt * 3f, radius * 0.25f);
            float limitSquared = limit * limit;
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!CountsAsActiveTroop(unit)) continue;
                SeparationOffset offset = separationOffsets[id];
                float lengthSquared = offset.X * offset.X + offset.Y * offset.Y;
                float scale = lengthSquared > limitSquared ? limit / (float)Math.Sqrt(lengthSquared) : 1f;
                unit.X += offset.X * scale;
                unit.Y = ClampFormationY(unit, unit.Y + offset.Y * scale);
            }
        }

        private void SeparateNearby(int id, in UnitState a, float radius, GridChannel channel)
        {
            bool opposing = (GridChannel)a.Side != channel;
            float radiusSquared = radius * radius;
            foreach (int other in spatial.Query(a.X, a.Y, radius, channel, cfg.separationCandidatesPerCell, QuerySeed(id)))
            {
                if (!opposing && other <= id) continue;
                ref UnitState b = ref units[other];
                if (!CountsAsActiveTroop(b)) continue;

                float dx = b.X - a.X;
                float dy = b.Y - a.Y;
                float lengthSquared = dx * dx + dy * dy;
                if (lengthSquared >= radiusSquared) continue;

                // Keep opposite sides within reach even when a unit has a very short attack reach.
                float clearance = opposing ? Math.Min(radius, Math.Min(Math.Min(a.Range, b.Range),
                    Math.Min(a.EngageY, b.EngageY))) : radius;
                float distance = (float)Math.Sqrt(lengthSquared);
                if (distance >= clearance) continue;

                float correction = (clearance - distance) * 0.46f;
                float alongX;
                float alongY;
                if (Math.Abs(dx) < 0.001f)
                {
                    // Stable X ordering releases units that meet on a single vertical line.
                    float rankDifference = a.FormationRankOffset - b.FormationRankOffset;
                    bool towardRight = opposing || (rankDifference == 0f
                        ? unchecked((uint)id * 747796405u + (uint)other * 2891336453u) < 0x80000000u
                        : rankDifference > 0f);
                    alongX = towardRight ? 0.5f : -0.5f;
                    alongY = dy >= 0f ? 0.8660254f : -0.8660254f;
                }
                else
                {
                    alongX = dx / distance;
                    alongY = dy / distance;
                }

                float pushX = alongX * correction;
                float pushY = alongY * correction;
                float availableY = (ClampFormationY(b, b.Y + pushY) - b.Y) -
                    (ClampFormationY(a, a.Y - pushY) - a.Y);
                float blockedY = Math.Max(0f, Math.Abs(pushY) - Math.Abs(availableY) * 0.5f);
                // If a row edge rejects part of the vertical correction, use its longitudinal space.
                pushX += alongX >= 0f ? blockedY : -blockedY;
                separationOffsets[id].X -= pushX;
                separationOffsets[id].Y -= pushY;
                separationOffsets[other].X += pushX;
                separationOffsets[other].Y += pushY;
            }
        }

        private void ClampY()
        {
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsSpawner) continue;
                unit.Y = unit.IsPrincess ? 0f : ClampFormationY(unit, unit.Y);
                unit.X = Math.Max(0f, Math.Min(cfg.fieldWidth, unit.X));
            }
        }

        private void CheckEnd()
        {
            if (!IsAlive(princessId))
            {
                IsOver = true;
                Victory = false;
                return;
            }

            if (!BossDefeated)
            {
                if (pendingIndex < pendingEnemies.Count) return;
                foreach (int id in units.ActiveIds)
                    if (units[id].Side == BattleSide.Enemy) return;
            }
            IsOver = true;
            Victory = true;
        }

        public void ClearEvents()
        {
            events.Clear();
        }
    }
}
