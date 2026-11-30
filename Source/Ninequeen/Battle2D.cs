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
        public float fieldWidth = 16f;
        public float yMin = -2.5f;
        public float yMax = 2.5f;

        public float princessStartX = 2f;
        public float princessMinX = 1.5f;
        public float princessMaxX = 13.5f;

        public float separationRadius = 0.3f;
        public float yWeight = 0.65f;

        public float princessSpeed = 2.2f;
        public float troopSpeed = 1.5f;

        public float towerX = 0.0f;
        public float spawnX = 1.5f;

        public float frontX = 5.0f;
        public float midX = 4.0f;
        public float backX = 3.0f;

        public float meleeEngageY = 0.8f;
        public float rangedEngageY = 2.5f;
        public float leftSpawnX = 0f;
        public float reinforceInterval = 1.5f;
        public int reinforceBatchSize = 3;
        public int maxActiveFriendlyUnits = 768;
        public float spatialCellSize = 1f;
        public int targetCandidatesPerCell = 64;
        public int separationCandidatesPerCell = 32;
        public float reinforceApproachSpeedMult = 1.5f;
        public float targetAlertRange = 6f;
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
        public float Facing;
        public GridPos? SourcePos;
        public int Shield;
    }

    public struct BattleEvent
    {
        public string Kind;
        public int SourceId;
        public int TargetId;
        public float X;
        public float Y;
        public float SourceX;
        public float SourceY;
        public float RadiusX;
        public float RadiusY;
        public int Amount;
    }

    public sealed partial class Battle2D
    {
        public const float TickSeconds = 1f / 30f;

        private readonly Battlefield2DConfig cfg;
        private readonly UnitPool units = new UnitPool();
        private readonly BattleSpatialGrid spatial;
        private int princessId;
        private float supportRadius;
        private readonly List<BattleEvent> events = new List<BattleEvent>();
        private readonly List<WaveModifier> waveModifiers = new List<WaveModifier>();
        private readonly List<TowerEmitter> towers = new List<TowerEmitter>();
        private float[] separationOffsets = new float[16];

        private readonly List<(EnemySpec Spec, double At)> pendingEnemies = new List<(EnemySpec, double)>();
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
                    spec.damage = Math.Max(1, (int)Math.Round(spec.damage * wave.healthScale * scale));
                    if (EnemyFaction.Length == 0 && entry.count > 0) EnemyFaction = spec.faction;
                    for (int count = 0; count < entry.count; count++)
                    {
                        pendingEnemies.Add((spec, at));
                        at += interval;
                    }
                }
            }

            if (wave.pulses.Length == 0)
                Schedule(wave.roster, Math.Max(0.2f, wave.spawnInterval));
            else
            {
                foreach (WavePulse pulse in wave.pulses)
                {
                    double lastArrival = pendingEnemies.Count == 0 ? at : pendingEnemies[pendingEnemies.Count - 1].At;
                    at = lastArrival + Math.Max(0f, pulse.delay);
                    Schedule(pulse.roster, Math.Max(0f, pulse.interval));
                }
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
            int id = nextId++;
            units.Add(id, state, actor: true, handle: handle);
            units[id].CardIndex = RegisterCard(state.CardId ?? "");
            if (state.IsPrincess && princessId == 0) princessId = id;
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
            TickSpawners(dt);
            TickReinforcements(dt);
            TickSpawns(dt);
            TickCombatTimers(dt);
            spatial.Rebuild(units);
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

        private void TickTowers(float dt)
        {
            foreach (TowerEmitter tower in towers)
            {
                ref UnitState source = ref units[tower.Id];
                CardSpec card = source.Card;
                float attackRate = source.AttackRate +
                    (card == null ? 0f : card.attackSpeedPerFriendlyDeath * friendlyDeaths + card.attackSpeedPerGold * totalGoldEarned);
                tower.Cooldown -= dt * Math.Max(0.1f, attackRate);
                if (tower.Cooldown > 0f) continue;

                int target = tower.HealAmount > 0 ? MostWoundedAlly(tower) : LeftmostEnemyInRange(tower);
                if (target == 0) continue;

                tower.Cooldown = Math.Max(0.1f, tower.Interval);
                ref UnitState unit = ref units[target];
                if (tower.HealAmount > 0)
                {
                    int amount = Math.Min(tower.HealAmount, unit.MaxHp - unit.Hp);
                    unit.Hp += amount;
                    events.Add(new BattleEvent { Kind = "OffscreenTowerHealed", SourceId = tower.Id, TargetId = target,
                        SourceX = tower.X, SourceY = tower.OriginY, X = unit.X, Y = unit.Y, Amount = amount });
                    continue;
                }
                events.Add(new BattleEvent { Kind = "OffscreenTowerFired", SourceId = tower.Id, TargetId = target,
                    SourceX = tower.X, SourceY = tower.OriginY, X = unit.X, Y = unit.Y, Amount = tower.Damage });
                Hit(tower.Id, target, tower.Damage);
                if (tower.SplashX > 0f) HitEllipse(tower.Id, target, tower.SplashX, tower.SplashY, Math.Max(1, tower.Damage / 2));
                if (source.ChainTargets > 0) Chain(tower.Id, target);
            }
        }

        private int MostWoundedAlly(TowerEmitter tower)
        {
            int best = 0;
            float reach = Math.Max(tower.Range, cfg.yMax - cfg.yMin);
            foreach (int id in spatial.Query(tower.X, tower.OriginY, reach, GridChannel.Player))
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.Hp >= unit.MaxHp || Math.Abs(unit.X - tower.X) > tower.Range) continue;
                if (best == 0 || LowerHealthRatio(id, best)) best = id;
            }
            return best;
        }

        private bool LowerHealthRatio(int id, int other)
        {
            long lhs = (long)units[id].Hp * units[other].MaxHp;
            long rhs = (long)units[other].Hp * units[id].MaxHp;
            return lhs < rhs || (lhs == rhs && id < other);
        }

        private int LeftmostEnemyInRange(TowerEmitter tower)
        {
            int best = 0;
            float reach = Math.Max(tower.Range, cfg.rangedEngageY * 1.2f);
            foreach (int id in spatial.Query(tower.X, tower.OriginY, reach, GridChannel.Enemy))
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || Math.Abs(unit.X - tower.X) > tower.Range ||
                    Math.Abs(unit.Y - tower.OriginY) > cfg.rangedEngageY * 1.2f) continue;
                if (best == 0 || unit.X < units[best].X || (unit.X == units[best].X && id < best)) best = id;
            }
            return best;
        }

        private void TickPrincess(float dt)
        {
            if (princessId == 0 || !units[princessId].Alive) return;
            ref UnitState princess = ref units[princessId];
            int target = ResolveTarget(ref princess, inRangeOnly: true);

            if (Command == PrincessCommand.Advance && target == 0)
            {
                princess.X = Math.Min(cfg.princessMaxX, princess.X + princess.Speed * dt);
                princess.Facing = 1f;
                return;
            }

            if (Command == PrincessCommand.Retreat && princess.X > cfg.princessMinX + 0.001f)
            {
                princess.X = Math.Max(cfg.princessMinX, princess.X - princess.Speed * dt);
                princess.Facing = 1f;
                return;
            }

            if (target != 0) Attack(princessId, target);
        }

        private void TickSide(BattleSide side, float dt)
        {
            float frontline = princessId == 0 ? cfg.fieldWidth :
                Math.Max(cfg.frontX, units[princessId].X + cfg.frontX - cfg.princessStartX);
            List<int> active = units.ActiveIds;
            for (int i = 0; i < active.Count; i++)
            {
                int id = active[i];
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsPrincess || unit.IsSpawner || unit.Side != side) continue;

                int targetId = ResolveTarget(ref unit);
                float pursuitLine = frontline;
                if (targetId != 0)
                {
                    ref UnitState target = ref units[targetId];
                    if (unit.IsApproaching && Math.Abs(target.X - unit.X) <= cfg.targetAlertRange)
                        unit.IsApproaching = false;
                    if (InRange(unit, target))
                    {
                        Attack(id, targetId);
                        continue;
                    }
                    if (side == BattleSide.Player)
                    {
                        if (target.IsRanged && unit.Card?.huntRanged == true)
                            pursuitLine = cfg.fieldWidth;
                        else if (target.Range > unit.Range && IsAlive(target.TargetId) && InRange(target, units[target.TargetId]))
                            pursuitLine = Math.Max(frontline, target.X - unit.Range * 0.9f);
                    }
                }

                unit.State = "Move";
                MoveTowards(ref unit, targetId, pursuitLine, dt);
            }
        }

        private bool IsAlive(int id) => id > 0 && id < nextId && units[id].Alive;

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
                    bool canPursue = !inRangeOnly && (unit.Side == BattleSide.Player ||
                        (!current.IsPrincess && gap <= cfg.targetAlertRange));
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

            unit.TargetId = unit.Side == BattleSide.Player ? AcquirePlayerTarget(unit, inRangeOnly) : AcquireEnemyTarget(unit);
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
                    if (!candidate.Alive || (inRangeOnly && !InRange(unit, candidate))) continue;
                    if (ranged == 0 || candidate.X > units[ranged].X || (candidate.X == units[ranged].X && id < ranged))
                        ranged = id;
                }
                if (ranged != 0) return ranged;
            }

            int best = 0;
            float score = float.MaxValue;
            float weight = cfg.yWeight * cfg.yWeight;
            foreach (int id in spatial.Query(unit.X, unit.Y, reach, GridChannel.Enemy, cfg.targetCandidatesPerCell, QuerySeed(unit.Id)))
            {
                ref UnitState other = ref units[id];
                if (!other.Alive || (inRangeOnly && !InRange(unit, other))) continue;
                float dx = other.X - unit.X;
                float dy = other.Y - unit.Y;
                float distance = dx * dx + weight * dy * dy;
                if (distance < score || (distance == score && id < best))
                {
                    best = id;
                    score = distance;
                }
            }
            return best;
        }

        private int AcquireEnemyTarget(in UnitState unit)
        {
            int best = 0;
            float score = float.MaxValue;
            float reach = Math.Max(cfg.targetAlertRange, cfg.yMax - cfg.yMin);
            foreach (int id in spatial.Query(unit.X, unit.Y, reach, GridChannel.Player, cfg.targetCandidatesPerCell, QuerySeed(unit.Id)))
            {
                ref UnitState other = ref units[id];
                if (!other.Alive || other.IsPrincess) continue;
                float dx = Math.Abs(other.X - unit.X);
                if (dx > cfg.targetAlertRange) continue;
                float dy = (other.Y - unit.Y) * cfg.yWeight;
                float distance = dx * dx + dy * dy;
                if (distance < score || (distance == score && id < best))
                {
                    best = id;
                    score = distance;
                }
            }
            return best != 0 ? best : princessId;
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

        private void MoveTowards(ref UnitState unit, int targetId, float frontline, float dt)
        {
            float dir = unit.Side == BattleSide.Player ? 1f : -1f;
            float step = unit.Speed * dt * (unit.IsApproaching ? Math.Max(1f, cfg.reinforceApproachSpeedMult) : 1f);
            float moveX = dir * step;

            if (targetId != 0)
            {
                ref UnitState target = ref units[targetId];
                float dx = target.X - unit.X;
                float dy = target.Y - unit.Y;
                moveX = Math.Sign(dx) * Math.Min(step, Math.Max(0f, Math.Abs(dx) - unit.Range * 0.9f));
                float yStep = step * (unit.Side == BattleSide.Enemy ? 1.5f : 1f);
                unit.Y += Math.Sign(dy) * Math.Min(yStep, Math.Max(0f, Math.Abs(dy) - unit.EngageY * 0.9f));
            }

            if (unit.Side == BattleSide.Player && moveX > 0f)
                moveX = Math.Min(moveX, Math.Max(0f, frontline - unit.X));
            unit.X += moveX;
            unit.Facing = dir;
        }

        private void TickSpawns(float dt)
        {
            while (pendingIndex < pendingEnemies.Count && pendingEnemies[pendingIndex].At <= battleElapsed + 0.000001)
            {
                EnemySpec spec = pendingEnemies[pendingIndex++].Spec;
                int seed = nextId * 73;
                float y = cfg.yMin + (seed % 100) / 100f * (cfg.yMax - cfg.yMin);
                UnitState unit = UnitState.Default;
                unit.CardId = spec.id;
                unit.Side = BattleSide.Enemy;
                unit.X = cfg.fieldWidth;
                unit.Y = y;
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
                int id = AddUnit(unit);
                events.Add(new BattleEvent { Kind = "EnemySpawned", TargetId = id, X = unit.X, Y = unit.Y });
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
            if (separationOffsets.Length < nextId)
                Array.Resize(ref separationOffsets, Math.Max(nextId, separationOffsets.Length * 2));
            foreach (int id in units.ActiveIds) separationOffsets[id] = 0f;

            float reach = Math.Max(0.45f, cfg.separationRadius);
            foreach (int id in units.ActiveIds)
            {
                ref UnitState a = ref units[id];
                if (!a.Alive || a.IsSpawner) continue;
                foreach (int other in spatial.Query(a.X, a.Y, reach, (GridChannel)a.Side,
                    cfg.separationCandidatesPerCell, QuerySeed(id)))
                {
                    if (other <= id) continue;
                    ref UnitState b = ref units[other];
                    if (!b.Alive || Math.Abs(a.X - b.X) > 0.45f) continue;
                    float dy = Math.Abs(a.Y - b.Y);
                    if (dy > cfg.separationRadius) continue;
                    float push = (cfg.separationRadius - dy) * 0.25f;
                    if (a.Y > b.Y) push = -push;
                    separationOffsets[id] -= push;
                    separationOffsets[other] += push;
                }
            }

            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsSpawner || unit.IsPrincess) continue;
                float limit = unit.Speed * dt * 0.35f;
                unit.Y += Math.Max(-limit, Math.Min(limit, separationOffsets[id]));
            }
        }

        private void ClampY()
        {
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsSpawner) continue;
                unit.Y = unit.IsPrincess ? 0f : ClampGroundY(unit.Y);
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
