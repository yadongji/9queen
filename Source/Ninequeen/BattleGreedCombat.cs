using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed partial class Battle2D
    {
        private readonly int[] innateCampGold = new int[BattleGrid.MaxSize * BattleGrid.MaxSize];
        private readonly int[] markedCampGold = new int[BattleGrid.MaxSize * BattleGrid.MaxSize];
        private readonly List<int> greedTargets = new List<int>();
        private int totalGoldSpent;
        public int SweepGoldEarned { get; private set; }
        public int GoldenPrincessSpawned { get; private set; }
        public int GoldenPrincessPlanned { get; private set; }
        public int CombatGoldLimit => Math.Max(0, cfg.battleGoldCap);

        public int CampKillGoldEarned(GridPos pos) => ValidCell(pos) ? innateCampGold[CellIndex(pos)] : 0;
        public int CampMarkedGoldEarned(GridPos pos) => ValidCell(pos) ? markedCampGold[CellIndex(pos)] : 0;
        private static bool ValidCell(GridPos pos) => pos.X >= 0 && pos.Y >= 0 && pos.X < BattleGrid.MaxSize && pos.Y < BattleGrid.MaxSize;
        private static int CellIndex(GridPos pos) => pos.Y * BattleGrid.MaxSize + pos.X;

        private void PrepareCascadeHitBuffer()
        {
            bool canCascade = false;
            int enemies = Math.Max(0, pendingEnemies.Count - pendingIndex);
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (unit.Side == BattleSide.Enemy) enemies++;
                canCascade |= unit.MarkDeathDamage > 0 || unit.MarkedDeathDamage > 0 || unit.ExplosionDamage > 0;
            }
            foreach (ReserveQueue reserve in reserves)
                canCascade |= reserve.Template.MarkDeathDamage > 0 || reserve.Template.ExplosionDamage > 0;
            foreach (TowerEmitter tower in towers) canCascade |= units[tower.Id].ExplosionDamage > 0;
            if (!canCascade) return;
            enemies = Math.Min(enemies, Math.Min(Battlefield2DConfig.MaxActiveTroopsPerSide,
                Math.Max(0, cfg.maxActiveEnemyUnits)));
            // A death can enqueue both a marked explosion and a kill explosion. Across
            // N one-time enemy deaths their maximum accumulated pending interactions are
            // N*(N-1), plus the initiating attack's buffer. This reserves damage work,
            // not all-pairs targeting: live spatial queries still use the local grid.
            int capacity = Math.Max(2048, enemies * (enemies - 1) + enemies * 2 + 64);
            if (capacity <= hitBufferCapacity) return;
            var prepared = new Queue<(int Source, int Target, int Damage)>(capacity);
            foreach (var hit in hits) prepared.Enqueue(hit);
            hits = prepared;
            hitBufferCapacity = capacity;
        }

        private int AwardCombatGold(int requested, int source, int target)
        {
            int granted = Math.Min(Math.Max(0, requested), Math.Max(0, CombatGoldLimit - GoldEarned));
            if (granted == 0) return 0;
            GoldEarned += granted;
            totalGoldEarned = (int)Math.Min(int.MaxValue, (long)totalGoldEarned + granted);
            OnGoldEarned?.Invoke(granted);
            ref UnitState location = ref units[target != 0 ? target : source];
            events.Add(new BattleEvent { Kind = "GoldEarned", SourceId = source, TargetId = target,
                X = location.X, Y = location.Y, Amount = granted });
            return granted;
        }

        private void AwardInnateCampGold(int killerId, int victimId)
        {
            ref UnitState killer = ref units[killerId];
            if (!(killer.SourcePos is GridPos pos) || !ValidCell(pos) || killer.InnateKillGoldCap <= 0 ||
                innateCampGold[CellIndex(pos)] >= killer.InnateKillGoldCap || !Roll(killer.InnateKillGoldChance)) return;
            innateCampGold[CellIndex(pos)] += AwardCombatGold(1, killerId, victimId);
        }

        private bool Roll(float chance) => chance > 0f && combatRng.NextUInt() / 4294967296.0 < chance;

        private void ApplyBuyLifeMark(int attackerId, int targetId)
        {
            ref UnitState attacker = ref units[attackerId];
            ref UnitState target = ref units[targetId];
            if (attacker.MarkVulnerability <= 0f || attacker.MarkVulnerability < target.Vulnerability) return;
            target.Vulnerability = attacker.MarkVulnerability;
            target.MarkedDeathDamage = attacker.MarkDeathDamage;
            target.MarkSourceId = attackerId;
            events.Add(new BattleEvent { Kind = "BuyLifeMarked", SourceId = attackerId, TargetId = targetId,
                X = target.X, Y = target.Y, Amount = (int)Math.Round(target.Vulnerability * 100f) });
        }

        private void TriggerMarkedDeath(int victimId)
        {
            ref UnitState victim = ref units[victimId];
            int source = victim.MarkSourceId;
            if (source == 0) return;
            // A mark belongs to one source; damage and death cannot recursively redeem it twice.
            victim.MarkSourceId = 0;
            ref UnitState miko = ref units[source];
            CardSpec card = miko.Card;
            if (card == null) return;
            float radius = Math.Max(0f, card.markedDeathRadius);
            if (victim.MarkedDeathDamage > 0 && radius > 0f)
            {
                events.Add(new BattleEvent { Kind = "MarkedDeathExplosion", SourceId = source, TargetId = victimId,
                    X = victim.X, Y = victim.Y, RadiusX = radius, RadiusY = radius, Amount = victim.MarkedDeathDamage });
                QueueEllipse(source, victimId, radius, radius, victim.MarkedDeathDamage);
            }
            if (miko.SourcePos is GridPos pos && ValidCell(pos) &&
                markedCampGold[CellIndex(pos)] < card.markedDeathGoldCap && Roll(card.markedDeathGoldChance))
                markedCampGold[CellIndex(pos)] += AwardCombatGold(1, source, victimId);
        }

        private void GoldSweep(int attackerId, int primaryTarget, int damage)
        {
            ref UnitState attacker = ref units[attackerId];
            CardSpec card = attacker.Card;
            float radius = Math.Max(card.sweepRadius, attacker.Range);
            greedTargets.Clear();
            foreach (int id in spatial.Query(attacker.X, attacker.Y, radius, Opponents(attacker.Side)))
                if (units[id].Alive && DistanceSquared(attacker, units[id]) <= radius * radius) greedTargets.Add(id);
            // Include the acquired primary target at the rectangular range's corner.
            if (!greedTargets.Contains(primaryTarget) && units[primaryTarget].Alive) greedTargets.Add(primaryTarget);
            int knocked = 0;
            foreach (int id in greedTargets)
            {
                Hit(attackerId, id, damage);
                if (Knockback(attackerId, id, card.sweepKnockback)) knocked++;
            }
            int gold = 0;
            if (greedTargets.Count > 0 && attacker.Side == BattleSide.Player)
            {
                int requested = BattleCompiler.AtLevel(card.sweepGoldByLevel, attacker.Level, 0) +
                    knocked / Math.Max(1, card.sweepExtraGoldEvery);
                requested = Math.Min(Math.Max(0, card.sweepGoldMax), requested);
                requested = Math.Min(requested, Math.Max(0, card.sweepBattleGoldCap - SweepGoldEarned));
                gold = AwardCombatGold(requested, attackerId, primaryTarget);
                SweepGoldEarned += gold;
            }
            events.Add(new BattleEvent { Kind = "GoldSweep", CardId = attacker.CardId, SourceId = attackerId,
                TargetId = primaryTarget, SourceX = attacker.X, SourceY = attacker.Y, X = attacker.X, Y = attacker.Y,
                RadiusX = radius, RadiusY = radius, Facing = attacker.Facing, Amount = gold,
                IsPrincess = attacker.IsPrincess, IsGoldenPrincess = attacker.IsGoldenPrincess });
        }

        private bool Knockback(int sourceId, int targetId, float distance)
        {
            ref UnitState source = ref units[sourceId];
            ref UnitState target = ref units[targetId];
            if (!target.Alive || distance <= 0f) return false;
            float dx = target.X - source.X, dy = target.Y - source.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length <= .001f) { dx = source.Facing < 0f ? -1f : 1f; dy = 0f; length = 1f; }
            float x = target.X, y = target.Y;
            target.X = Math.Max(0f, Math.Min(cfg.fieldWidth, x + dx / length * distance));
            target.Y = ClampGroundY(y + dy / length * distance);
            return target.X != x || target.Y != y;
        }

        private void BellStrike(TowerEmitter tower, int targetId, float duration)
        {
            ref UnitState target = ref units[targetId];
            float radius = Math.Max(.1f, Math.Max(tower.SplashX, tower.SplashY));
            greedTargets.Clear();
            foreach (int id in spatial.Query(target.X, target.Y, radius, GridChannel.Enemy))
                if (units[id].Alive && DistanceSquared(target, units[id]) <= radius * radius) greedTargets.Add(id);
            foreach (int id in greedTargets)
            {
                ref UnitState enemy = ref units[id];
                enemy.StunRemaining = Math.Max(enemy.StunRemaining, duration);
                events.Add(new BattleEvent { Kind = "UnitStunned", SourceId = tower.Id, TargetId = id,
                    X = enemy.X, Y = enemy.Y, Amount = (int)Math.Round(duration * 1000f) });
                Hit(tower.Id, id, tower.Damage);
            }
        }

        internal void DeployGoldenPrincesses(in UnitState princess, int count)
        {
            count = Math.Max(0, Math.Min(count, Battlefield2DConfig.MaxActiveTroopsPerSide));
            if (!princess.Alive || count == 0) return;
            UnitState template = princess;
            template.IsPrincess = false;
            template.IsGoldenPrincess = true;
            template.SourcePos = null;
            template.VisualScale = 1.5f;
            float fraction = Math.Max(0f, Math.Min(1f, cfg.goldenPrincessStatFraction));
            // Inherit the current year's compiled stats, rounding down. Keep the
            // existing one-HP minimum so a living leader cannot summon dead actors.
            template.Hp = Math.Max(1, (int)Math.Floor(princess.Hp * (double)fraction));
            template.MaxHp = Math.Max(template.Hp, (int)Math.Floor(princess.MaxHp * (double)fraction));
            template.Damage = Math.Max(0, (int)Math.Floor(princess.Damage * (double)fraction));
            template.TargetId = 0;
            template.IsRanged = false;
            template.Y = 0f;
            template.X = cfg.princessStartX + 1f;
            template.Cooldown = 0f;
            GoldenPrincessPlanned = count;
            DeploySquad(template, count);
        }
    }
}
