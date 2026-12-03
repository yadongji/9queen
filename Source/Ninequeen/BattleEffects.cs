using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed partial class Battle2D
    {
        private Rng combatRng = new Rng(1u);
        private int totalGoldEarned;
        private int friendlyDeaths;
        private Queue<(int Source, int Target, int Damage)> hits = new Queue<(int, int, int)>(2048);
        private int hitBufferCapacity = 2048;
        private readonly List<int> cleaveCandidates = new List<int>();
        private int[] chainVisits = Array.Empty<int>();
        private int chainGeneration;

        public event Action<int> OnGoldEarned;
        public event Action<Unit2D, Unit2D> OnEntityKilled;
        public event Action<Unit2D> OnFriendlyUnitDied;
        public int FriendlyDeaths => friendlyDeaths;
        public int EnemyDeaths { get; private set; }
        public int GoldEarned { get; private set; }
        public bool BossDefeated { get; private set; }

        internal void ConfigureEconomy(uint seed, int earned, int spent = 0)
        {
            combatRng = new Rng(seed);
            totalGoldEarned = earned;
            totalGoldSpent = Math.Max(0, spent);
        }

        private void TickCombatTimers(float dt)
        {
            supportRadius = 0f;
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive) continue;
                if (unit.Card?.attackAuraFraction > 0f)
                    supportRadius = Math.Max(supportRadius, unit.Card.attackAuraRange);
                unit.Cooldown -= dt;
                TickTowerFactionTimers(ref unit, dt);
                unit.StunRemaining = Math.Max(0f, unit.StunRemaining - dt);
                if (unit.ShieldRemaining <= 0f) continue;
                unit.ShieldRemaining -= dt;
                if (unit.ShieldRemaining <= 0f) unit.Shield = unit.PersistentShield;
            }
        }

        private void Attack(int attackerId, int targetId)
        {
            ref UnitState attacker = ref units[attackerId];
            if (attacker.Cooldown > 0f || attacker.StunRemaining > 0f) return;
            attacker.Cooldown = Math.Max(0.1f, attacker.Interval) / Math.Max(0.1f, EffectiveAttackRate(attacker));
            attacker.State = "Attack";
            int damage = EffectiveDamage(attacker);
            TotalSwings++;
            ref UnitState target = ref units[targetId];
            events.Add(new BattleEvent
            {
                Kind = "Attack", CardId = attacker.CardId, SourceId = attackerId, TargetId = targetId,
                SourceX = attacker.X, SourceY = attacker.Y, X = target.X, Y = target.Y,
                Facing = attacker.Facing, IsEnemy = attacker.Side == BattleSide.Enemy, IsPrincess = attacker.IsPrincess,
                IsGoldenPrincess = attacker.IsGoldenPrincess
            });
            attacker.AttackSequence++;
            if (attacker.Card?.sweepRadius > 0f)
            {
                GoldSweep(attackerId, targetId, damage);
                return;
            }
            ApplyBuyLifeMark(attackerId, targetId);
            Hit(attackerId, targetId, damage);
            if (attacker.Card?.knockbackEveryAttacks > 0 &&
                attacker.AttackSequence % attacker.Card.knockbackEveryAttacks == 0)
                Knockback(attackerId, targetId, attacker.Card.attackKnockback);
            if (attacker.SplashX > 0f && attacker.SplashY > 0f)
                HitEllipse(attackerId, targetId, attacker.SplashX, attacker.SplashY, Math.Max(1, damage / 2));
            if (attacker.CleaveMaxTargets > 0 || attacker.Card?.cleaveMaxTargets > 0) Cleave(attackerId, targetId, damage);
            if (attacker.ChainTargets > 0) Chain(attackerId, targetId);
            TowerFactionAttack(attackerId, targetId, damage);
        }

        private int EffectiveDamage(in UnitState attacker)
        {
            float damage = (attacker.Damage + attacker.WaveBonusDamage + attacker.WaveBonusDamageFraction) * (1f + attacker.TemporaryAttackFraction);
            if (attacker.Side != BattleSide.Player || supportRadius <= 0f) return (int)Math.Round(damage);

            foreach (int id in spatial.Query(attacker.X, attacker.Y, supportRadius, GridChannel.Support))
            {
                ref UnitState ally = ref units[id];
                CardSpec card = ally.Card;
                if (!ally.Alive || card == null || ally.X >= attacker.X) continue;
                float radius = card.attackAuraRange;
                if (Math.Abs(ally.Y - attacker.Y) > radius || attacker.X - ally.X > radius) continue;
                damage += ally.Damage * card.attackAuraFraction;
            }
            return (int)Math.Round(damage);
        }

        private static GridChannel Opponents(BattleSide side) =>
            side == BattleSide.Player ? GridChannel.Enemy : GridChannel.Player;

        private void Cleave(int attackerId, int centerId, int damage)
        {
            ref UnitState attacker = ref units[attackerId];
            ref UnitState center = ref units[centerId];
            bool compiled = attacker.CleaveMaxTargets > 0;
            int count = compiled ? attacker.CleaveMaxTargets : attacker.Card.cleaveMaxTargets;
            float radius = compiled ? attacker.CleaveRadius : attacker.Card.cleaveRadius;
            int cleaveDamage = (int)Math.Round(damage * (compiled ? attacker.CleaveDamageMultiplier : attacker.Card.cleaveDamageMultiplier));
            if (radius <= 0f || cleaveDamage <= 0) return;

            cleaveCandidates.Clear();
            foreach (int id in spatial.Query(center.X, center.Y, radius, Opponents(attacker.Side)))
            {
                if (id == centerId || !units[id].Alive || DistanceSquared(center, units[id]) > radius * radius) continue;
                if (cleaveCandidates.Count == count && id >= cleaveCandidates[count - 1]) continue;
                int index = cleaveCandidates.BinarySearch(id);
                cleaveCandidates.Insert(~index, id);
                if (cleaveCandidates.Count > count) cleaveCandidates.RemoveAt(count);
            }
            foreach (int id in cleaveCandidates) Hit(attackerId, id, cleaveDamage);
        }

        private void Chain(int attackerId, int centerId)
        {
            ref UnitState attacker = ref units[attackerId];
            if (attacker.ChainRadius <= 0f || attacker.ChainDamage <= 0) return;
            if (chainVisits.Length < nextId)
                Array.Resize(ref chainVisits, Math.Max(nextId, chainVisits.Length * 2));
            if (chainGeneration == int.MaxValue)
            {
                Array.Clear(chainVisits, 0, chainVisits.Length);
                chainGeneration = 0;
            }
            int generation = ++chainGeneration;
            chainVisits[centerId] = generation;
            for (int i = 0; i < attacker.ChainTargets; i++)
            {
                ref UnitState center = ref units[centerId];
                float nearest = attacker.ChainRadius * attacker.ChainRadius;
                int next = 0;
                foreach (int id in spatial.Query(center.X, center.Y, attacker.ChainRadius, Opponents(attacker.Side),
                    cfg.targetCandidatesPerCell, QuerySeed(attackerId + i)))
                {
                    if (!units[id].Alive || chainVisits[id] == generation) continue;
                    float distance = DistanceSquared(center, units[id]);
                    if (distance > nearest || (distance == nearest && next != 0 && id > next)) continue;
                    next = id;
                    nearest = distance;
                }
                if (next == 0) return;
                chainVisits[next] = generation;
                events.Add(new BattleEvent { Kind = "ChainLightning", SourceId = centerId, TargetId = next,
                    SourceX = center.X, SourceY = center.Y, X = units[next].X, Y = units[next].Y, Amount = attacker.ChainDamage });
                Hit(attackerId, next, attacker.ChainDamage);
                centerId = next;
            }
        }

        private static float DistanceSquared(in UnitState a, in UnitState b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }

        private void HitEllipse(int attackerId, int centerId, float radiusX, float radiusY, int damage)
        {
            QueueEllipse(attackerId, centerId, radiusX, radiusY, damage);
            ResolveHits();
        }

        private void QueueEllipse(int attackerId, int centerId, float radiusX, float radiusY, int damage)
        {
            if (radiusX <= 0f || radiusY <= 0f) return;
            ref UnitState center = ref units[centerId];
            float reach = Math.Max(radiusX, radiusY);
            foreach (int id in spatial.Query(center.X, center.Y, reach, Opponents(units[attackerId].Side)))
            {
                if (id == centerId || !units[id].Alive) continue;
                ref UnitState unit = ref units[id];
                float dx = (unit.X - center.X) / radiusX;
                float dy = (unit.Y - center.Y) / radiusY;
                if (dx * dx + dy * dy <= 1f) hits.Enqueue((attackerId, id, damage));
            }
        }

        private void Hit(int attackerId, int targetId, int damage)
        {
            hits.Enqueue((attackerId, targetId, damage));
            ResolveHits();
        }

        private void ResolveHits()
        {
            while (hits.Count > 0)
            {
                var hit = hits.Dequeue();
                ref UnitState target = ref units[hit.Target];
                if (!target.Alive || hit.Damage <= 0) continue;
                int armorPierce = hit.Source != 0 ? units[hit.Source].ArmorPierce : 0;
                int armor = hit.Source != 0 && units[hit.Source].IgnoresArmor ? 0 : Math.Max(0, target.DamageReduction - armorPierce);
                int damage = Math.Max(1, (int)Math.Round(hit.Damage * (1f + Math.Max(0f, target.Vulnerability))) - armor);
                int absorbed = Math.Min(target.Shield, damage);
                int expiringShield = Math.Max(0, target.Shield - target.PersistentShield);
                target.PersistentShield -= Math.Max(0, absorbed - expiringShield);
                target.Shield -= absorbed;
                int hpLost = Math.Min(target.Hp, damage - absorbed);
                target.Hp -= hpLost;
                TotalDamage += hpLost + absorbed;
                events.Add(new BattleEvent
                {
                    Kind = "DamageDealt", SourceId = hit.Source, TargetId = hit.Target,
                    X = target.X, Y = target.Y, Amount = hpLost + absorbed
                });
                if (!target.Alive) RegisterDeath(hit.Source, hit.Target);
            }
        }

        private void RegisterDeath(int killerId, int victimId)
        {
            ref UnitState victim = ref units[victimId];
            events.Add(new BattleEvent
            {
                Kind = "EntityKilled", CardId = victim.CardId, SourceId = killerId, TargetId = victimId,
                X = victim.X, Y = victim.Y, Facing = victim.Facing,
                IsEnemy = victim.Side == BattleSide.Enemy, IsPrincess = victim.IsPrincess,
                IsGoldenPrincess = victim.IsGoldenPrincess, VisualScale = victim.VisualScale
            });
            OnEntityKilled?.Invoke(units.Handle(killerId), units.Handle(victimId));
            if (victim.Side == BattleSide.Enemy)
            {
                EnemyDeaths++;
                BossDefeated |= victim.IsBoss;
                int gold = victim.KillGold;
                if (killerId != 0)
                {
                    ref UnitState killer = ref units[killerId];
                    AwardInnateCampGold(killerId, victimId);
                    gold += killer.Card?.extraGoldPerKill ?? 0;
                    if (killer.GoldDropAmount > 0 && combatRng.NextUInt() / 4294967296.0 < killer.GoldDropChance)
                        gold += killer.GoldDropAmount;
                    if (killer.ExplosionDamage > 0)
                    {
                        events.Add(new BattleEvent { Kind = "KillExplosion", SourceId = killerId, TargetId = victimId,
                            X = victim.X, Y = victim.Y, RadiusX = killer.ExplosionRadiusX, RadiusY = killer.ExplosionRadiusY, Amount = killer.ExplosionDamage });
                        QueueEllipse(killerId, victimId, killer.ExplosionRadiusX, killer.ExplosionRadiusY, killer.ExplosionDamage);
                    }
                }
                AwardCombatGold(gold, killerId, victimId);
                TriggerMarkedDeath(victimId);
                return;
            }

            if (victim.IsPrincess || victim.IsSpawner || victim.IsTower) return;
            friendlyDeaths++;
            OnFriendlyUnitDied?.Invoke(units.Handle(victimId));
            if (IsAlive(princessId))
            {
                ref UnitState princess = ref units[princessId];
                CardSpec leader = princess.Card;
                if (leader?.friendlyDeathsPerTrigger > 0 && friendlyDeaths % leader.friendlyDeathsPerTrigger == 0)
                {
                    float skillScale = leader.SkillScaleAtLevel(princess.Level);
                    int shield = (int)Math.Round(leader.deathShield * skillScale, MidpointRounding.AwayFromZero);
                    princess.Shield += shield;
                    princess.ShieldRemaining = leader.shieldDuration;
                    float rally = leader.deathAttackBonus * skillScale + princess.WaveBonusDamageFraction;
                    int wholeBonus = (int)rally;
                    princess.WaveBonusDamage += wholeBonus;
                    princess.WaveBonusDamageFraction = rally - wholeBonus;
                    events.Add(new BattleEvent { Kind = "PrincessRallied", TargetId = princessId, Amount = shield });
                }
            }
            if (!victim.HasRevived && victim.ReviveFraction > 0f)
            {
                victim.HasRevived = true;
                victim.Hp = Math.Min(victim.MaxHp, Math.Max(1, (int)Math.Round(victim.MaxHp * victim.ReviveFraction)));
                events.Add(new BattleEvent { Kind = "UnitRevived", TargetId = victimId, X = victim.X, Y = victim.Y, Amount = victim.Hp });
            }
        }
    }
}
