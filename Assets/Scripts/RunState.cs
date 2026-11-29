using System;
using System.Collections.Generic;

namespace Emberwatch
{
    [Serializable]
    public sealed class Balance
    {
        public int startingGold;
        public int startingHealth;
        public UnitSpec[] units;
        public EnemySpec[] enemies;
        public WaveSpec[] waves;
        public int rewardGold;
        public int rewardHealth;
        public int rewardDamagePercent;
    }

    [Serializable]
    public sealed class UnitSpec
    {
        public string id;
        public string name;
        public string description;
        public string body;
        public string trait;
        public string tint;
        public int cost;
        public int health;
        public int damage;
        public float range;
        public float interval;
        public float splash;
        public float traitPower;
    }

    [Serializable]
    public sealed class RosterEntry
    {
        public string id;
        public int count;
    }

    [Serializable]
    public sealed class WaveSpec
    {
        public string name;
        public string briefing;
        public RosterEntry[] roster;
        public int clearGold;
        public float spawnInterval;
        public float healthScale;
    }

    [Serializable]
    public sealed class EnemySpec
    {
        public string id;
        public string name;
        public string ability;
        public int health;
        public int damage;
        public int gateDamage;
        public float speed;
        public float interval;
        public float range;
        public float armor;
        public float scale;
    }

    public enum RunPhase
    {
        Build,
        Battle,
        Reward,
        Victory,
        Defeat
    }

    public enum EnemyKind
    {
        Runner = 0,
        Charger = 1,
        Brute = 2,
        Volatile = 3,
        Splitter = 4,
        Spitter = 5
    }

    public enum UnitTrait
    {
        None = 0,
        Pierce = 1,
        Slow = 2,
        Mend = 3,
        Rally = 4
    }

    public static class EnemyRules
    {
        public const string None = "none";
        public const string Charge = "charge";
        public const string Volatile = "volatile";
        public const string Split = "split";
        public const string Ranged = "ranged";

        public static EnemyKind KindOf(string id)
        {
            switch (id)
            {
                case "charger": return EnemyKind.Charger;
                case "brute": return EnemyKind.Brute;
                case "volatile": return EnemyKind.Volatile;
                case "splitter": return EnemyKind.Splitter;
                case "spitter": return EnemyKind.Spitter;
                default: return EnemyKind.Runner;
            }
        }

        public static bool IsAbility(string ability)
        {
            return ability == null || ability == None || ability == Charge ||
                   ability == Volatile || ability == Split || ability == Ranged;
        }
    }

    public static class UnitRules
    {
        public const string BodyGuard = "guard";
        public const string BodyRanger = "ranger";
        public const string BodySiege = "siege";
        public const string BodyCaster = "caster";

        public static bool IsBody(string body)
        {
            return body == BodyGuard || body == BodyRanger || body == BodySiege || body == BodyCaster;
        }

        public static UnitTrait TraitOf(string id)
        {
            switch (id)
            {
                case "pierce": return UnitTrait.Pierce;
                case "slow": return UnitTrait.Slow;
                case "mend": return UnitTrait.Mend;
                case "rally": return UnitTrait.Rally;
                default: return UnitTrait.None;
            }
        }

        public static string BodyFor(UnitSpec unit)
        {
            if (unit == null)
                return BodyGuard;
            if (IsBody(unit.body))
                return unit.body;
            // 旧配置只有三个兵种时按 id 推断体型，保持向后兼容。
            switch (unit.id)
            {
                case "scout": return BodyRanger;
                case "mortar": return BodySiege;
                default: return BodyGuard;
            }
        }
    }

    public sealed class UnitSlot
    {
        public int UnitIndex { get; }
        public int Rank { get; internal set; } = 1;
        public int Health { get; internal set; }
        public int MaxHealth { get; internal set; }
        public float Lane { get; internal set; }
        public float Progress { get; internal set; }
        internal float Cooldown { get; set; }
        internal float PendingDamage { get; set; }
        internal float MendCarry { get; set; }

        internal UnitSlot(int unitIndex)
        {
            UnitIndex = unitIndex;
        }
    }

    public sealed class Enemy
    {
        public int Id { get; }
        public int Lane { get; }
        public float PositionLane { get; internal set; }
        public EnemyKind Kind { get; }
        public bool Brute => Kind == EnemyKind.Brute;
        public float Progress { get; internal set; }
        public int Health { get; internal set; }
        public int MaxHealth { get; }
        public EnemySpec Spec { get; }
        internal float Cooldown { get; set; }
        internal float PendingDamage { get; set; }
        internal float ChargeTime { get; set; }
        public bool Charging { get; internal set; }
        internal bool Detonated { get; set; }
        internal float SlowLeft { get; set; }
        internal float SlowFactor { get; set; }
        internal int SplitDepth { get; set; }

        internal Enemy(int id, int lane, EnemyKind kind, EnemySpec spec, float healthScale, int splitDepth = 0)
        {
            Id = id;
            Lane = lane;
            PositionLane = lane;
            Kind = kind;
            Spec = spec;
            SplitDepth = splitDepth;
            MaxHealth = Math.Max(1, (int)Math.Ceiling(spec.health * healthScale));
            Health = MaxHealth;
        }
    }

    public sealed partial class RunState
    {
        public const int Columns = 5;
        public const int Rows = 3;
        public const int MaxRank = 3;
        public const int RewardCount = 3;

        private const double StepSeconds = 1.0 / 30;
        private const float TrackLength = 8f;
        private const float Separation = 0.78f;
        private const float BattleTimeLimit = 95f;
        private const float ChargeDelay = 1.6f;
        private const float ChargeWindow = 2.4f;
        private const float ChargeSpeed = 2.2f;
        private const int MaxSplitDepth = 1;

        private readonly List<Enemy> enemies = new List<Enemy>();
        private readonly Dictionary<string, EnemySpec> enemyIndex = new Dictionary<string, EnemySpec>(StringComparer.Ordinal);
        private int nextEnemyId;
        private int kills;
        private double remainingTime;
        private float battleTime;

        public Balance Config { get; }
        public UnitSlot[] Board { get; } = new UnitSlot[Columns * Rows];
        public IReadOnlyList<Enemy> Enemies { get; }
        public int Gold { get; private set; }
        public int Health { get; private set; }
        public int WaveIndex { get; private set; }
        public bool LastBattleWon { get; private set; }
        public int AlliesAlive { get; private set; }
        public int WaveKills => kills;
        public int WaveTotal { get; private set; }
        public RunPhase Phase { get; private set; }
        public string Status { get; private set; }

        public event Action<int, Enemy> Shot;
        public event Action<Enemy, int> EnemyShot;
        public event Action<Enemy> Slain;
        public event Action<int> Healed;
        public event Action<int> RallyChanged;

        public RunState(Balance config)
        {
            Validate(config);
            Config = config;
            Enemies = enemies.AsReadOnly();
            foreach (EnemySpec spec in config.enemies)
                enemyIndex[spec.id] = spec;
            Gold = config.startingGold;
            Health = config.startingHealth;
            Phase = RunPhase.Build;
            RefreshWaveTotal();
            InitializeHand();
        }

        public static float RowProgress(int row)
        {
            return 0.55f + 0.15f * row;
        }

        public UnitSpec UnitAt(UnitSlot unit)
        {
            return unit == null ? null : Config.units[unit.UnitIndex];
        }

        public UnitTrait TraitOf(UnitSlot unit)
        {
            return unit == null ? UnitTrait.None : UnitRules.TraitOf(UnitAt(unit).trait);
        }

        public int AttackDamage(UnitSlot unit, int rank = 0)
        {
            UnitSpec spec = UnitAt(unit);
            return (int)Math.Ceiling(spec.damage * RankDamage(rank == 0 ? unit.Rank : rank) *
                                     (1 + CardDamageBonus(unit)) * (1 + RallyBonus(unit)));
        }

        public float RallyBonus(UnitSlot unit)
        {
            if (unit == null)
                return 0f;
            float bonus = 0f;
            for (int slot = 0; slot < Board.Length; slot++)
            {
                UnitSlot other = Board[slot];
                if (other == null || other == unit || other.Health <= 0)
                    continue;
                if (UnitRules.TraitOf(UnitAt(other).trait) != UnitTrait.Rally)
                    continue;
                if (Math.Abs(other.Lane - unit.Lane) < 1.35f && Math.Abs(ProgressOf(other) - ProgressOf(unit)) < 0.35f)
                    bonus += Math.Max(0f, UnitAt(other).traitPower) * 0.01f;
            }
            return Math.Min(0.6f, bonus);
        }

        private static float ProgressOf(UnitSlot unit)
        {
            return unit.Progress;
        }

        public bool Purchase(int slot, int unitIndex)
        {
            if (Phase != RunPhase.Build || !ValidSlot(slot) || unitIndex < 0 || unitIndex >= Config.units.Length)
                return false;
            if (Board[slot] != null)
                return Fail("请选择一块空地部署。");

            UnitSpec spec = Config.units[unitIndex];
            if (Gold < spec.cost)
                return Fail("金币不足。");

            var unit = new UnitSlot(unitIndex);
            ResetUnit(unit);
            unit.Lane = slot % Columns;
            unit.Progress = RowProgress(slot / Columns);
            Gold -= spec.cost;
            Board[slot] = unit;
            RecomputeRally();
            Status = $"已部署{spec.name}。";
            return true;
        }

        /// <summary>用于调试与自动化测试的显式金币注入，正式流程不会调用。</summary>
        public void GrantGold(int amount)
        {
            if (amount <= 0)
                return;
            Gold = Math.Min(100000, Gold + amount);
        }

        public void HealMorale(int amount)
        {
            if (amount <= 0)
                return;
            Health = Math.Min(Config.startingHealth, Health + amount);
        }

        public bool Move(int from, int to)
        {
            if (Phase != RunPhase.Build || !ValidSlot(from) || !ValidSlot(to) || from == to || Board[from] == null)
                return false;

            UnitSlot source = Board[from];
            UnitSlot target = Board[to];
            string name = UnitAt(source).name;
            if (target == null)
            {
                Board[to] = source;
                Board[from] = null;
                RecomputeRally();
                Status = $"已调整{name}的位置。";
                return true;
            }

            if (source.UnitIndex == target.UnitIndex && source.Rank == target.Rank && target.Rank < MaxRank)
            {
                Board[from] = null;
                MergeCardBonuses(source, target);
                target.Rank++;
                ResetUnit(target);
                RecomputeRally();
                Status = $"融合成功，{name}升到 {target.Rank} 阶。";
                return true;
            }

            Board[from] = target;
            Board[to] = source;
            RecomputeRally();
            Status = "已交换守军的位置。";
            return true;
        }

        public bool StartWave()
        {
            if (Phase != RunPhase.Build)
                return false;
            if (Array.TrueForAll(Board, unit => unit == null))
                return Fail("部署至少一名守军后即可开战。");

            AlliesAlive = 0;
            for (int slot = 0; slot < Board.Length; slot++)
            {
                UnitSlot unit = Board[slot];
                if (unit == null)
                    continue;
                ResetUnit(unit);
                unit.Lane = slot % Columns;
                unit.Progress = RowProgress(slot / Columns);
                AlliesAlive++;
            }
            FormEnemyArmy(Config.waves[WaveIndex]);
            kills = 0;
            battleTime = 0;
            remainingTime = 0;
            Phase = RunPhase.Battle;
            Status = $"第 {WaveIndex + 1} 场会战，两军进击。";
            return true;
        }

        public void Tick(float dt)
        {
            if (Phase != RunPhase.Battle || dt <= 0 || float.IsNaN(dt) || float.IsInfinity(dt))
                return;

            remainingTime += dt;
            while (Phase == RunPhase.Battle && remainingTime + 0.0000001 >= StepSeconds)
            {
                remainingTime -= StepSeconds;
                Step((float)StepSeconds);
            }
        }

        public bool ClaimReward(int index)
        {
            if (Phase != RunPhase.Reward || index < 0 || index >= RewardCount)
                return false;

            if (!TakeRewardCard(index))
                return false;
            string label = RewardCard(index).Title;

            foreach (UnitSlot unit in Board)
            {
                if (unit != null)
                    ResetUnit(unit);
            }

            WaveIndex++;
            RefreshWaveTotal();
            kills = 0;
            Phase = RunPhase.Build;
            Status = $"已将「{label}」加入手牌。";
            return true;
        }

        private void Step(float dt)
        {
            battleTime += dt;
            AdvanceAllies(dt);
            AdvanceEnemies(dt);
            ApplyDamage();
            if (enemies.Count == 0 || AlliesAlive == 0 || battleTime >= BattleTimeLimit)
                CompleteWave(Config.waves[WaveIndex], enemies.Count == 0 && AlliesAlive > 0);
        }

        private void RefreshWaveTotal()
        {
            WaveTotal = 0;
            WaveSpec wave = Config.waves[WaveIndex];
            if (wave.roster == null)
                return;
            foreach (RosterEntry entry in wave.roster)
            {
                if (entry != null)
                    WaveTotal += Math.Max(0, entry.count);
            }
        }

        private void FormEnemyArmy(WaveSpec wave)
        {
            enemies.Clear();
            int total = WaveTotal;
            if (total <= 0)
                return;
            var kinds = new List<EnemySpec>(total);
            foreach (RosterEntry entry in wave.roster)
            {
                if (entry == null || entry.count <= 0)
                    continue;
                EnemySpec spec = SpecFor(entry.id);
                for (int n = 0; n < entry.count; n++)
                    kinds.Add(spec);
            }

            // 横向铺开，排数随兵力自动增加：小波次浅纵深、大波次深纵深，
            // 保证每个敌人都有位置，同时避免前排变成逐个送死的绞肉机。
            const int formationColumns = 7;
            const int maxRanks = 5;
            const float firstRank = 0.40f;
            const float rankGap = 0.055f;
            int ranks = Math.Min(maxRanks, (total + formationColumns - 1) / formationColumns);
            float healthScale = wave.healthScale > 0 ? wave.healthScale : 1f;
            int cursor = 0;
            for (int rank = 0; rank < ranks; rank++)
            {
                int rowCount = Math.Min(formationColumns, total - rank * formationColumns);
                float gap = Math.Min(1f, (Columns - 1f) / Math.Max(1f, formationColumns - 1f));
                for (int column = 0; column < rowCount; column++)
                {
                    EnemySpec spec = kinds[Math.Min(cursor, kinds.Count - 1)];
                    cursor++;
                    float lane = (Columns - 1f) / 2f + (column - (formationColumns - 1f) * 0.5f) * gap;
                    var fighter = new Enemy(++nextEnemyId, (int)Math.Round(lane), EnemyRules.KindOf(spec.id), spec,
                        healthScale)
                    {
                        PositionLane = lane,
                        Progress = Math.Max(0.06f, firstRank - rank * rankGap)
                    };
                    enemies.Add(fighter);
                }
            }
        }

        private EnemySpec SpecFor(string id)
        {
            if (id != null && enemyIndex.TryGetValue(id, out EnemySpec spec))
                return spec;
            return Config.enemies[0];
        }

        private void AdvanceAllies(float dt)
        {
            for (int slot = 0; slot < Board.Length; slot++)
            {
                UnitSlot unit = Board[slot];
                if (unit == null || unit.Health <= 0)
                    continue;

                UnitSpec spec = UnitAt(unit);
                UnitTrait trait = UnitRules.TraitOf(spec.trait);
                if (trait == UnitTrait.Mend)
                {
                    TickMend(slot, unit, spec, dt);
                    continue;
                }

                Enemy target = null;
                float closest = float.PositiveInfinity;
                foreach (Enemy enemy in enemies)
                {
                    float distance = DistanceSquared(unit.Lane, unit.Progress, enemy.PositionLane, enemy.Progress);
                    if (distance < closest)
                    {
                        closest = distance;
                        target = enemy;
                    }
                }
                if (target == null)
                    continue;

                unit.Cooldown = Math.Max(0, unit.Cooldown - dt);
                if (closest > spec.range * spec.range)
                {
                    float lane = unit.Lane;
                    float progress = unit.Progress;
                    MoveToward(ref lane, ref progress, target.PositionLane, target.Progress, AllySpeed(spec, trait) * dt);
                    SeparateAlly(unit, ref lane, ref progress);
                    unit.Lane = lane;
                    unit.Progress = progress;
                }
                else if (unit.Cooldown <= 0)
                {
                    unit.Cooldown = spec.interval;
                    int damage = AttackDamage(unit);
                    target.PendingDamage += damage;
                    if (trait == UnitTrait.Pierce)
                    {
                        target.PendingDamage += damage * Math.Max(0f, spec.traitPower) * 0.01f;
                        foreach (Enemy other in enemies)
                        {
                            if (other != target && IsBehind(unit, other))
                                other.PendingDamage += Math.Max(1, damage / 3);
                        }
                    }
                    ApplySplash(target, spec.splash, Math.Max(1, damage / 2));
                    if (trait == UnitTrait.Slow)
                        SlowEnemy(target, spec.traitPower);
                    if (trait == UnitTrait.Rally)
                        RecomputeRally();
                    Shot?.Invoke(slot, target);
                }
            }
        }

        private static float AllySpeed(UnitSpec spec, UnitTrait trait)
        {
            return trait == UnitTrait.Rally ? 1.9f : 1.8f;
        }

        private bool IsBehind(UnitSlot shooter, Enemy enemy)
        {
            return enemy.Progress > shooter.Progress - 0.02f && enemy.Progress <= shooter.Progress + 0.55f &&
                   Math.Abs(enemy.PositionLane - shooter.Lane) < 0.6f;
        }

        private static void SlowEnemy(Enemy enemy, float power)
        {
            if (enemy == null || power <= 0f)
                return;
            // 减速只影响移动，不能干扰冲锋这类独立技能计时。
            enemy.SlowLeft = Math.Max(enemy.SlowLeft, 1.2f);
            enemy.SlowFactor = Math.Min(0.75f, Math.Max(0f, power * 0.01f));
        }

        private void TickMend(int slot, UnitSlot unit, UnitSpec spec, float dt)
        {
            unit.Cooldown = Math.Max(0, unit.Cooldown - dt);
            if (unit.Cooldown > 0)
                return;
            unit.Cooldown = spec.interval;

            UnitSlot weakest = null;
            float best = 0.999f;
            foreach (UnitSlot ally in Board)
            {
                if (ally == null || ally.Health <= 0)
                    continue;
                float ratio = ally.Health / (float)Math.Max(1, ally.MaxHealth);
                if (ratio < best)
                {
                    best = ratio;
                    weakest = ally;
                }
            }
            if (weakest == null)
                return;

            int heal = Math.Max(1, (int)Math.Ceiling(spec.damage * RankDamage(unit.Rank) * (1 + CardDamageBonus(unit)) *
                                                      Math.Max(0.25f, spec.traitPower * 0.01f)));
            int before = weakest.Health;
            weakest.Health = Math.Min(weakest.MaxHealth, weakest.Health + heal);
            int healed = weakest.Health - before;
            if (healed > 0)
                Healed?.Invoke(slot);
        }

        private void ApplySplash(Enemy target, float radius, int damage)
        {
            if (radius <= 0)
                return;
            foreach (Enemy other in enemies)
            {
                if (other != target && DistanceSquared(target.PositionLane, target.Progress, other.PositionLane, other.Progress) <= radius * radius)
                    other.PendingDamage += damage;
            }
        }

        private void AdvanceEnemies(float dt)
        {
            foreach (Enemy enemy in enemies)
            {
                int target = -1;
                float closest = float.PositiveInfinity;
                for (int slot = 0; slot < Board.Length; slot++)
                {
                    UnitSlot candidate = Board[slot];
                    if (candidate == null || candidate.Health <= 0)
                        continue;
                    float distance = DistanceSquared(candidate.Lane, candidate.Progress, enemy.PositionLane, enemy.Progress);
                    if (distance < closest)
                    {
                        closest = distance;
                        target = slot;
                    }
                }

                enemy.Cooldown = Math.Max(0, enemy.Cooldown - dt);
                enemy.SlowLeft = Math.Max(0f, enemy.SlowLeft - dt);
                TickCharge(enemy, dt);

                if (target < 0)
                {
                    // 没有守军时继续压向渡口，避免双方对峙到超时。
                    enemy.Progress = Math.Min(0.98f, enemy.Progress + 0.06f * dt);
                    continue;
                }

                UnitSlot unit = Board[target];
                float range = EffectiveRange(enemy);
                if (closest > range * range)
                {
                    float lane = enemy.PositionLane;
                    float progress = enemy.Progress;
                    MoveToward(ref lane, ref progress, unit.Lane, unit.Progress, EnemySpeed(enemy) * dt);
                    SeparateEnemy(enemy, ref lane, ref progress);
                    enemy.PositionLane = lane;
                    enemy.Progress = progress;
                }
                else if (enemy.Cooldown <= 0)
                {
                    enemy.Cooldown = enemy.Spec.interval;
                    unit.PendingDamage += enemy.Spec.damage;
                    if (enemy.Kind == EnemyKind.Volatile)
                        Detonate(enemy);
                    else
                        EnemyShot?.Invoke(enemy, target);
                }
            }
        }

        private static float EffectiveRange(Enemy enemy)
        {
            if (enemy.Spec.range > 0f)
                return enemy.Spec.range;
            switch (enemy.Kind)
            {
                case EnemyKind.Brute: return 0.86f;
                case EnemyKind.Spitter: return 2.1f;
                default: return 0.72f;
            }
        }

        private static float EnemySpeed(Enemy enemy)
        {
            float speed = Math.Max(0.01f, enemy.Spec.speed) * TrackLength;
            if (enemy.Charging)
                speed *= ChargeSpeed;
            if (enemy.SlowLeft > 0f)
                speed *= 1f - Math.Max(0f, Math.Min(0.6f, enemy.SlowFactor));
            return speed;
        }

        private static void TickCharge(Enemy enemy, float dt)
        {
            if (enemy.Spec.ability != EnemyRules.Charge && enemy.Kind != EnemyKind.Charger)
                return;
            enemy.ChargeTime += dt;
            if (!enemy.Charging && enemy.ChargeTime >= ChargeDelay)
                enemy.Charging = true;
            else if (enemy.Charging && enemy.ChargeTime >= ChargeDelay + ChargeWindow)
            {
                enemy.Charging = false;
                enemy.ChargeTime = 0f;
            }
        }

        private void Detonate(Enemy enemy)
        {
            // 自爆可能由敌人主动引爆，也可能在伤害结算时触发，只结算一次。
            if (enemy.Detonated)
                return;
            enemy.Detonated = true;
            int blast = Math.Max(1, enemy.Spec.damage);
            foreach (UnitSlot unit in Board)
            {
                if (unit == null || unit.Health <= 0)
                    continue;
                if (DistanceSquared(enemy.PositionLane, enemy.Progress, unit.Lane, unit.Progress) <= 1.15f * 1.15f)
                    unit.PendingDamage += blast;
            }
            // 爆炸只标记死亡，由 ApplyDamage 统一移除；在遍历敌人的过程中直接删元素会破坏枚举。
            enemy.Health = 0;
        }

        private static void MoveToward(ref float lane, ref float progress, float targetLane, float targetProgress, float budget)
        {
            float length = (float)Math.Sqrt(DistanceSquared(lane, progress, targetLane, targetProgress));
            if (length <= 0)
                return;

            float fraction = Math.Min(1, budget / length);
            lane += (targetLane - lane) * fraction;
            progress += (targetProgress - progress) * fraction;
        }

        private void SeparateAlly(UnitSlot mover, ref float lane, ref float progress)
        {
            foreach (UnitSlot other in Board)
            {
                if (other != null && other != mover && other.Health > 0)
                    PushApart(ref lane, ref progress, other.Lane, other.Progress);
            }
        }

        private void SeparateEnemy(Enemy mover, ref float lane, ref float progress)
        {
            foreach (Enemy other in enemies)
            {
                if (other != mover)
                    PushApart(ref lane, ref progress, other.PositionLane, other.Progress);
            }
        }

        private static void PushApart(ref float lane, ref float progress, float otherLane, float otherProgress)
        {
            float d = DistanceSquared(lane, progress, otherLane, otherProgress);
            if (d <= 0 || d >= Separation * Separation)
                return;

            float distance = (float)Math.Sqrt(d);
            float factor = Math.Min(0.02f, (Separation - distance) * 0.18f) / distance;
            lane = Math.Max(-0.1f, Math.Min(Columns - 0.9f, lane + (lane - otherLane) * factor));
            progress = Math.Max(0.02f, Math.Min(0.95f, progress + (progress - otherProgress) * factor));
        }

        private void ApplyDamage()
        {
            AlliesAlive = 0;
            foreach (UnitSlot unit in Board)
            {
                if (unit == null)
                    continue;
                unit.Health = Math.Max(0, unit.Health - (int)Math.Ceiling(unit.PendingDamage));
                unit.PendingDamage = 0;
                if (unit.Health > 0)
                    AlliesAlive++;
            }

            var dead = new List<Enemy>();
            for (int i = enemies.Count - 1; i >= 0; i--)
            {
                Enemy enemy = enemies[i];
                float armor = Math.Max(0f, enemy.Spec.armor);
                float mitigation = 1f - armor / 100f;
                bool selfDestruct = enemy.PendingDamage > 0f && enemy.Spec.ability == EnemyRules.Volatile &&
                                    enemy.Kind != EnemyKind.Volatile;
                enemy.Health = Math.Max(0, enemy.Health - (int)Math.Ceiling(enemy.PendingDamage * Math.Max(0.1f, mitigation)));
                if (selfDestruct && enemy.Health <= 0)
                    Detonate(enemy);
                enemy.PendingDamage = 0;
                if (enemy.Health == 0)
                {
                    kills++;
                    enemies.RemoveAt(i);
                    dead.Add(enemy);
                }
            }

            foreach (Enemy enemy in dead)
            {
                Slain?.Invoke(enemy);
                if ((enemy.Spec.ability == EnemyRules.Split || enemy.Kind == EnemyKind.Splitter) &&
                    enemy.SplitDepth < MaxSplitDepth)
                    Split(enemy);
            }
        }

        private void Split(Enemy parent)
        {
            EnemySpec child = SpecFor("runner");
            for (int i = 0; i < 2; i++)
            {
                var spawn = new Enemy(++nextEnemyId, parent.Lane, EnemyKind.Runner, child, 0.55f, parent.SplitDepth + 1)
                {
                    PositionLane = Math.Max(0f, Math.Min(Columns - 1f, parent.PositionLane + (i == 0 ? -0.42f : 0.42f))),
                    Progress = Math.Max(0.02f, parent.Progress - 0.06f)
                };
                enemies.Add(spawn);
            }
        }

        private void CompleteWave(WaveSpec wave, bool won)
        {
            LastBattleWon = won;
            int forceRemaining = enemies.Count;
            enemies.Clear();
            bool lastBattle = WaveIndex == Config.waves.Length - 1;
            if (won)
            {
                Gold += wave.clearGold;
                Phase = lastBattle ? RunPhase.Victory : RunPhase.Reward;
                Status = lastBattle
                    ? "已击溃敌方主力，渡口守军赢得决战。"
                    : $"敌军已全歼，获得 {wave.clearGold} 金币。请选择一张战利牌。";
                return;
            }

            int total = Math.Max(1, WaveTotal);
            int moraleLost = Math.Min(Health, 2 + (int)Math.Ceiling(4f * forceRemaining / total));
            Health -= moraleLost;
            if (Health <= 0 || lastBattle)
            {
                Phase = RunPhase.Defeat;
                Status = $"第 {WaveIndex + 1} 场会战失利，士气 -{moraleLost}。";
                return;
            }

            int fallbackGold = (wave.clearGold + 1) / 2;
            Gold += fallbackGold;
            Phase = RunPhase.Reward;
            Status = $"部队撤回，士气 -{moraleLost}，获得 {fallbackGold} 金币。可选一张援军牌。";
        }

        private void RecomputeRally()
        {
            for (int slot = 0; slot < Board.Length; slot++)
            {
                if (Board[slot] != null)
                    RallyChanged?.Invoke(slot);
            }
        }

        private void ResetUnit(UnitSlot unit)
        {
            float multiplier = unit.Rank == 3 ? 2.55f : unit.Rank == 2 ? 1.65f : 1f;
            unit.MaxHealth = (int)Math.Ceiling(UnitAt(unit).health * multiplier);
            unit.Health = unit.MaxHealth;
            unit.Cooldown = 0;
            unit.PendingDamage = 0;
            unit.MendCarry = 0;
        }

        private static float RankDamage(int rank)
        {
            return rank == 3 ? 2.75f : rank == 2 ? 1.75f : 1f;
        }

        private static float DistanceSquared(float firstLane, float firstProgress, float secondLane, float secondProgress)
        {
            float across = firstLane - secondLane;
            float along = (firstProgress - secondProgress) * TrackLength;
            return across * across + along * along;
        }

        private bool Fail(string message)
        {
            Status = message;
            return false;
        }

        /// <summary>允许表现层写入提示文字（例如拖拽落点无效）。</summary>
        public void ReportStatus(string message)
        {
            if (!string.IsNullOrEmpty(message))
                Status = message;
        }

        private static bool ValidSlot(int slot) => slot >= 0 && slot < Columns * Rows;
        private int RewardHealth() => Config.rewardHealth > 0 ? Config.rewardHealth : 5;

        private static void Validate(Balance config)
        {
            if (config == null || config.startingGold < 0 || config.startingGold > 10000 ||
                config.startingHealth < 1 || config.startingHealth > 1000 ||
                config.units == null || config.units.Length == 0 || config.waves == null ||
                config.waves.Length == 0 || config.waves.Length > 50 || config.rewardGold < 0 ||
                config.rewardGold > 500 || config.rewardHealth < 0 || config.rewardHealth > 1000 ||
                config.rewardDamagePercent < 0 || config.rewardDamagePercent > 100 ||
                config.enemies == null || config.enemies.Length == 0)
                throw new ArgumentException("关卡配置缺失或超出允许范围。", nameof(config));

            var ids = new HashSet<string>();
            foreach (UnitSpec unit in config.units)
            {
                if (unit == null || string.IsNullOrWhiteSpace(unit.id) || !ids.Add(unit.id) ||
                    string.IsNullOrWhiteSpace(unit.name) || unit.cost < 1 || unit.cost > 500 ||
                    unit.health < 1 || unit.health > 5000 || unit.damage < 1 || unit.damage > 5000 ||
                    !InRange(unit.range, 0.1f, 10) || !InRange(unit.interval, 0.1f, 10) || !InRange(unit.splash, 0, 5) ||
                    !InRange(unit.traitPower, 0, 500))
                    throw new ArgumentException("守军配置包含缺少字段、重复 ID 或超出范围的数值。", nameof(config));
            }

            var enemyIds = new HashSet<string>();
            foreach (EnemySpec enemy in config.enemies)
            {
                if (enemy == null || string.IsNullOrWhiteSpace(enemy.id) || !enemyIds.Add(enemy.id) ||
                    enemy.health < 1 || enemy.health > 5000 || enemy.damage < 1 || enemy.damage > 500 ||
                    enemy.gateDamage < 1 || enemy.gateDamage > 500 || !InRange(enemy.speed, 0.01f, 1) ||
                    !InRange(enemy.interval, 0.1f, 10) || !InRange(enemy.range, 0, 6) ||
                    !InRange(enemy.armor, 0, 90) || !InRange(enemy.scale, 0.4f, 3f) ||
                    !EnemyRules.IsAbility(enemy.ability))
                    throw new ArgumentException("敌人配置缺失或超出允许范围。", nameof(config));
            }

            foreach (WaveSpec wave in config.waves)
            {
                if (wave == null || string.IsNullOrWhiteSpace(wave.name) || wave.roster == null ||
                    wave.clearGold < 0 || wave.clearGold > 500 ||
                    !InRange(wave.spawnInterval, 0, 5) || !InRange(wave.healthScale, 0, 10))
                    throw new ArgumentException("敌潮配置缺失或超出允许范围。", nameof(config));

                bool any = false;
                foreach (RosterEntry entry in wave.roster)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.id) || entry.count < 0 || entry.count > 150)
                        throw new ArgumentException("敌潮编成包含无效条目。", nameof(config));
                    if (!enemyIds.Contains(entry.id))
                        throw new ArgumentException("敌潮引用了未定义的敌人：" + entry.id, nameof(config));
                    any |= entry.count > 0;
                }
                if (!any)
                    throw new ArgumentException("敌潮编成为空。", nameof(config));
            }
        }

        private static bool InRange(float value, float min, float max) => value >= min && value <= max;
    }
}
