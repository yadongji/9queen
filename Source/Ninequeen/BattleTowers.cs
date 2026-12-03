using System;

namespace Ninequeen.Battle
{
    public sealed partial class Battle2D
    {
        // Shared by emitters, allocated at battle construction rather than during a salvo.
        // A bounded top-K heap keeps global selection O(N log K), even for unusual configs.
        private readonly int[] towerTargets = new int[Battlefield2DConfig.MaxActiveTroopsPerSide];

        private void PrepareTowerEventCapacity(int actorCount)
        {
            if (towers.Count == 0) return;
            long enemies = Math.Max(0, pendingEnemies.Count - pendingIndex);
            long friendlies = 0;
            foreach (int id in units.ActiveIds)
            {
                if (!units[id].Alive) continue;
                if (units[id].Side == BattleSide.Enemy) enemies++;
                else friendlies++;
            }
            foreach (ReserveQueue reserve in reserves) friendlies += reserve.Remaining;
            enemies = Math.Min(enemies, Math.Min(Battlefield2DConfig.MaxActiveTroopsPerSide, Math.Max(0, cfg.maxActiveEnemyUnits)));
            // Player queries also include the independent main princess.
            friendlies = Math.Min(friendlies, Math.Min(Battlefield2DConfig.MaxActiveTroopsPerSide,
                Math.Max(0, cfg.maxActiveFriendlyUnits)) + 1L);

            long peak = 0;
            foreach (TowerEmitter tower in towers)
            {
                if (tower.HealAmount > 0) { peak++; continue; }
                ref UnitState source = ref units[tower.Id];
                int targets = (int)(source.Side == BattleSide.Player ? enemies : friendlies);
                if (targets == 0) continue;
                if (source.Card?.stunDuration > 0f)
                {
                    peak += 1L + targets * 2L; // one center, local stun + damage per affected enemy
                    continue;
                }

                int arrows = Math.Min(targets, Math.Max(1, Math.Min(towerTargets.Length, tower.ProjectileCount)));
                int damage = Math.Max(0, tower.Damage);
                int damagingArrows = damage == 0 ? 0 : tower.SplitDamage ? Math.Min(arrows, damage) : arrows;
                long perImpact = 1; // direct DamageDealt
                if (tower.SplashX > 0f && tower.SplashY > 0f) perImpact += targets - 1;
                perImpact += 2L * Math.Min(targets, Math.Max(0, source.ChainTargets)); // lightning + damage
                peak += arrows + damagingArrows * perImpact;
            }

            // Preserve the ordinary actor/event budget and add the actual deployed tower
            // salvo peak. Damage buffers and target search remain independent of this log.
            long needed = events.Count + actorCount * 32L + peak;
            if (needed > events.Capacity) events.Capacity = (int)Math.Min(int.MaxValue, needed);
        }

        private void TickTowers(float dt)
        {
            foreach (TowerEmitter tower in towers)
            {
                ref UnitState source = ref units[tower.Id];
                CardSpec card = source.Card;
                float attackRate = EffectiveAttackRate(source) +
                    (card == null ? 0f : card.attackSpeedPerFriendlyDeath * friendlyDeaths + card.attackSpeedPerGold * totalGoldEarned);
                tower.Cooldown -= dt * Math.Max(0.1f, attackRate);
                if (tower.Cooldown > 0f) continue;

                if (tower.HealAmount > 0)
                {
                    int target = MostWoundedAlly(source.Side);
                    if (target == 0) continue;
                    tower.Cooldown = Math.Max(0.1f, tower.Interval);
                    ref UnitState unit = ref units[target];
                    int amount = Math.Min(tower.HealAmount, unit.MaxHp - unit.Hp);
                    unit.Hp += amount;
                    events.Add(new BattleEvent
                    {
                        Kind = "OffscreenTowerHealed", CardId = tower.CardId,
                        SourceId = tower.Id, TargetId = target, SourceX = tower.X, SourceY = tower.OriginY,
                        X = unit.X, Y = unit.Y, Amount = amount, VisualScale = TowerTargetScale(unit)
                    });
                    continue;
                }

                // Bell keeps one frontmost center and its existing local AOE/control rules.
                bool bell = card?.stunDuration > 0f;
                int count = SelectTowerTargets(source.Side, bell ? "Frontmost" : tower.TargetPriority,
                    bell ? 1 : tower.ProjectileCount);
                if (count == 0) continue;
                tower.Cooldown = Math.Max(0.1f, tower.Interval);

                // Select the complete distinct-target salvo before resolving any damage.
                // An earlier impact killing another selected target does not retarget its arrow.
                int totalDamage = Math.Max(0, tower.Damage);
                for (int i = 0; i < count; i++)
                {
                    ref UnitState target = ref units[towerTargets[i]];
                    events.Add(new BattleEvent
                    {
                        Kind = "OffscreenTowerFired", CardId = tower.CardId,
                        SourceId = tower.Id, TargetId = towerTargets[i], SourceX = tower.X, SourceY = tower.OriginY,
                        X = target.X, Y = target.Y, Amount = TowerImpactDamage(totalDamage, count, i, tower.SplitDamage),
                        VisualScale = TowerTargetScale(target)
                    });
                }
                if (bell)
                {
                    BellStrike(tower, towerTargets[0], card.stunDuration);
                    continue;
                }

                for (int i = 0; i < count; i++)
                {
                    int target = towerTargets[i];
                    // Keep the visual impact, but do not spawn another proc chain from a
                    // target already killed by an earlier impact in this same salvo.
                    if (!units[target].Alive) continue;
                    int damage = TowerImpactDamage(totalDamage, count, i, tower.SplitDamage);
                    if (damage <= 0) continue;
                    Hit(tower.Id, target, damage);
                    if (tower.SplashX > 0f)
                        HitEllipse(tower.Id, target, tower.SplashX, tower.SplashY, Math.Max(1, damage / 2));
                    if (units[tower.Id].ChainTargets > 0) Chain(tower.Id, target);
                }
            }
        }

        private static int TowerImpactDamage(int damage, int count, int index, bool split) =>
            split ? damage / count + (index < damage % count ? 1 : 0) : damage;

        private static float TowerTargetScale(in UnitState unit) => unit.VisualScale > 0f ? unit.VisualScale : 1f;

        private int MostWoundedAlly(BattleSide side)
        {
            int best = 0;
            GridChannel channel = side == BattleSide.Player ? GridChannel.Player : GridChannel.Enemy;
            foreach (int id in spatial.Query(cfg.fieldWidth * 0.5f, (cfg.yMin + cfg.yMax) * 0.5f, FullReach, channel))
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.Hp >= unit.MaxHp) continue;
                if (best == 0 || LowerHealthRatio(id, best)) best = id;
            }
            return best;
        }

        private int SelectTowerTargets(BattleSide side, string priority, int projectiles)
        {
            int limit = Math.Max(1, Math.Min(towerTargets.Length, projectiles));
            bool backline = string.Equals(priority, "Backline", StringComparison.OrdinalIgnoreCase);
            bool highestHealth = string.Equals(priority, "HighestHealth", StringComparison.OrdinalIgnoreCase);
            bool highestMaxHealthFocus = string.Equals(priority, "HighestMaxHealthFocus", StringComparison.OrdinalIgnoreCase);
            int count = 0;
            foreach (int id in spatial.Query(cfg.fieldWidth * 0.5f, (cfg.yMin + cfg.yMax) * 0.5f,
                FullReach, Opponents(side)))
            {
                if (!units[id].Alive) continue;
                if (count < limit)
                {
                    int index = count++;
                    while (index > 0)
                    {
                        int parent = (index - 1) / 2;
                        if (!TowerTargetBefore(towerTargets[parent], id, backline, highestHealth, highestMaxHealthFocus)) break;
                        towerTargets[index] = towerTargets[parent];
                        index = parent;
                    }
                    towerTargets[index] = id;
                }
                else if (TowerTargetBefore(id, towerTargets[0], backline, highestHealth, highestMaxHealthFocus))
                {
                    towerTargets[0] = id;
                    SiftTowerTargets(0, count, backline, highestHealth, highestMaxHealthFocus);
                }
            }

            // Worst-first heap -> deterministic best-first impact order, without comparers or GC.
            for (int end = count - 1; end > 0; end--)
            {
                int worst = towerTargets[0];
                towerTargets[0] = towerTargets[end];
                towerTargets[end] = worst;
                SiftTowerTargets(0, end, backline, highestHealth, highestMaxHealthFocus);
            }
            return count;
        }

        private void SiftTowerTargets(int index, int count, bool backline, bool highestHealth, bool highestMaxHealthFocus)
        {
            int value = towerTargets[index];
            int child = index * 2 + 1;
            while (child < count)
            {
                if (child + 1 < count && TowerTargetBefore(towerTargets[child], towerTargets[child + 1], backline, highestHealth, highestMaxHealthFocus)) child++;
                if (!TowerTargetBefore(value, towerTargets[child], backline, highestHealth, highestMaxHealthFocus)) break;
                towerTargets[index] = towerTargets[child];
                index = child;
                child = index * 2 + 1;
            }
            towerTargets[index] = value;
        }

        private bool TowerTargetBefore(int id, int otherId, bool backline, bool highestHealth, bool highestMaxHealthFocus)
        {
            ref UnitState unit = ref units[id];
            ref UnitState other = ref units[otherId];
            if (highestMaxHealthFocus)
            {
                if (unit.MaxHp != other.MaxHp) return unit.MaxHp > other.MaxHp;
                if (unit.Hp != other.Hp) return unit.Hp < other.Hp;
                return id < otherId;
            }
            if (highestHealth)
            {
                if (unit.Hp != other.Hp) return unit.Hp > other.Hp;
                if (unit.MaxHp != other.MaxHp) return unit.MaxHp > other.MaxHp;
                return id < otherId;
            }
            if (backline && unit.IsRanged != other.IsRanged) return unit.IsRanged;
            if (unit.X != other.X) return backline ? unit.X > other.X : unit.X < other.X;
            return id < otherId;
        }
    }
}
