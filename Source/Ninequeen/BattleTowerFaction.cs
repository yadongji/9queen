using System;

namespace Ninequeen.Battle
{
    public sealed partial class Battle2D
    {
        // One finite chant queue per board cell, never one queue per deployed soldier.
        // All storage is built before the wave; Step only moves cursors and scans IDs.
        private struct InscriptionCaster
        {
            internal int CellIndex, Start, Count, Cursor;
            internal float Timer, Interval;
            internal bool IsPrincess, WaitingForTarget, HasAppeared, Stopped;
        }
        private CardSpec[] inscribedSpells = Array.Empty<CardSpec>();
        private InscriptionCaster[] inscriptionCasters = Array.Empty<InscriptionCaster>();
        private readonly int[] djinnSources = new int[BattleGrid.MaxSize * BattleGrid.MaxSize];
        private readonly int[] factionTargets = new int[Battlefield2DConfig.MaxActiveTroopsPerSide];
        private readonly int[] supportTargets = new int[4];
        private int[] factionVisits = Array.Empty<int>();
        private int factionGeneration;
        public int InscribedSpellsReleased { get; private set; }
        public int PrincessInscribedSpellsReleased { get; private set; }
        public int DjinnInscribedSpellsReleased { get; private set; }
        public int DjinnInscriptionCasterCount { get; private set; }
        public int PendingInscribedSpells
        {
            get
            {
                int pending = 0;
                for (int i = 0; i < inscriptionCasters.Length; i++)
                    pending += inscriptionCasters[i].Count - inscriptionCasters[i].Cursor;
                return pending;
            }
        }

        internal void PrepareTowerFaction(BattleGrid grid, Func<string, CardSpec> resolve)
        {
            int casterCount = 0, spellCount = 0;
            foreach (GridCell cell in grid.AllCells())
            {
                if (!IsInscriptionCasterCell(cell)) continue;
                casterCount++;
                spellCount = checked(spellCount + cell.inscribedSpells.Count);
            }
            inscriptionCasters = new InscriptionCaster[casterCount];
            inscribedSpells = new CardSpec[spellCount];
            int cursor = 0, caster = 0;
            foreach (GridCell cell in grid.AllCells())
            {
                if (!IsInscriptionCasterCell(cell)) continue;
                float interval = Math.Max(TickSeconds, cell.Card.inscriptionInterval);
                bool princess = cell.Card.type == CardType.Princess;
                inscriptionCasters[caster++] = new InscriptionCaster
                {
                    CellIndex = cell.Pos.Y * BattleGrid.MaxSize + cell.Pos.X,
                    Start = cursor, Count = cell.inscribedSpells.Count, IsPrincess = princess,
                    Interval = interval, Timer = interval
                };
                if (!princess) DjinnInscriptionCasterCount++;
                foreach (string id in cell.inscribedSpells) inscribedSpells[cursor++] = resolve(id);
            }
            RefreshDjinnSources();
        }

        private static bool IsInscriptionCasterCell(GridCell cell) => cell.inscribedSpells.Count > 0 &&
            (cell.Card?.type == CardType.Princess || cell.Card?.id == "djinn_attendant");

        private void RefreshDjinnSources()
        {
            if (DjinnInscriptionCasterCount == 0) return;
            Array.Clear(djinnSources, 0, djinnSources.Length);
            foreach (int id in units.ActiveIds)
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.Side != BattleSide.Player || unit.IsPrincess ||
                    unit.CardId != "djinn_attendant" || !(unit.SourcePos is GridPos pos) ||
                    pos.X < 0 || pos.X >= BattleGrid.MaxSize || pos.Y < 0 || pos.Y >= BattleGrid.MaxSize) continue;
                int index = pos.Y * BattleGrid.MaxSize + pos.X;
                if (djinnSources[index] == 0 || id < djinnSources[index]) djinnSources[index] = id;
            }
            for (int i = 0; i < inscriptionCasters.Length; i++)
            {
                ref InscriptionCaster caster = ref inscriptionCasters[i];
                if (caster.IsPrincess || caster.Stopped) continue;
                if (djinnSources[caster.CellIndex] != 0) caster.HasAppeared = true;
                else if (caster.HasAppeared) caster.Stopped = true;
            }
        }

        // Called before reinforcements so a wiped cohort cannot resume chanting when
        // a reserve column arrives on the following tick. Never-spawned camps wait.
        private void StopDefeatedInscriptionCasters() => RefreshDjinnSources();

        private void PrepareTowerFactionRuntime(int lastId)
        {
            bool required = inscribedSpells.Length > 0;
            foreach (int id in units.ActiveIds)
                required |= units[id].Card?.pierceTargets > 0 ||
                    (units[id].Card?.bounceTargetsByLevel?.Length ?? 0) > 0;
            foreach (ReserveQueue queue in reserves)
                required |= queue.Template.Card?.pierceTargets > 0 ||
                    (queue.Template.Card?.bounceTargetsByLevel?.Length ?? 0) > 0;
            if (required && factionVisits.Length < lastId + 1) factionVisits = new int[lastId + 1];
        }

        private static float EffectiveAttackRate(in UnitState unit) =>
            unit.AttackRate * (1f + unit.TemporarySpeedFraction + unit.ManaFraction);

        private static float EffectiveMoveSpeed(in UnitState unit) => unit.Speed * (1f - unit.SlowFraction);

        private static void TickTowerFactionTimers(ref UnitState unit, float dt)
        {
            if (unit.SlowRemaining > 0f)
            {
                unit.SlowRemaining = Math.Max(0f, unit.SlowRemaining - dt);
                if (unit.SlowRemaining <= .00001f) { unit.SlowRemaining = 0f; unit.SlowFraction = 0f; }
            }
            if (unit.TemporaryAttackRemaining > 0f)
            {
                unit.TemporaryAttackRemaining = Math.Max(0f, unit.TemporaryAttackRemaining - dt);
                if (unit.TemporaryAttackRemaining <= .00001f) unit.TemporaryAttackFraction = 0f;
            }
            if (unit.TemporarySpeedRemaining > 0f)
            {
                unit.TemporarySpeedRemaining = Math.Max(0f, unit.TemporarySpeedRemaining - dt);
                if (unit.TemporarySpeedRemaining <= .00001f) unit.TemporarySpeedFraction = 0f;
            }
            if (unit.ManaFraction <= 0f) return;
            int layers = TickManaSlot(ref unit.ManaExpiry0, dt) + TickManaSlot(ref unit.ManaExpiry1, dt) +
                TickManaSlot(ref unit.ManaExpiry2, dt) + TickManaSlot(ref unit.ManaExpiry3, dt) +
                TickManaSlot(ref unit.ManaExpiry4, dt) + TickManaSlot(ref unit.ManaExpiry5, dt);
            unit.ManaFraction = layers * unit.ManaStackPower;
        }

        private static int TickManaSlot(ref float remaining, float dt)
        {
            remaining = Math.Max(0f, remaining - dt);
            if (remaining <= .00001f) remaining = 0f;
            return remaining > 0f ? 1 : 0;
        }

        private void TickTowerFaction(float dt)
        {
            RefreshDjinnSources();
            for (int i = 0; i < inscriptionCasters.Length; i++)
            {
                ref InscriptionCaster caster = ref inscriptionCasters[i];
                if (caster.Stopped || caster.Cursor >= caster.Count) continue;
                int sourceId = caster.IsPrincess ? princessId : djinnSources[caster.CellIndex];
                if (!IsAlive(sourceId)) continue;
                caster.Timer -= dt;
                if (caster.Timer <= .00001f)
                {
                    if (CastTowerSpell(inscribedSpells[caster.Start + caster.Cursor], sourceId))
                    {
                        caster.Cursor++;
                        InscribedSpellsReleased++;
                        if (caster.IsPrincess) PrincessInscribedSpellsReleased++;
                        else DjinnInscribedSpellsReleased++;
                        // Preserve fractional 30Hz ticks normally; after a wait start a
                        // fresh interval instead of banking missed casts into a burst.
                        caster.Timer = caster.WaitingForTarget ? caster.Interval : caster.Timer + caster.Interval;
                        caster.WaitingForTarget = false;
                    }
                    else { caster.WaitingForTarget = true; caster.Timer = 0f; }
                }
            }
        }

        internal bool CastTowerSpell(CardSpec spell, int sourceId)
        {
            if (spell == null || !IsAlive(sourceId)) return true;
            ref UnitState source = ref units[sourceId];
            bool offensive = spell.effect == "tower_thunder" || spell.effect == "tower_frost" || spell.effect == "tower_chain_burst";
            int targetId = 0;
            if (offensive)
            {
                if (SelectTowerTargets(source.Side, "Frontmost", 1) == 0) return false;
                targetId = towerTargets[0];
            }
            float x = targetId == 0 ? source.X : units[targetId].X;
            float y = targetId == 0 ? source.Y : units[targetId].Y;
            events.Add(new BattleEvent { Kind = "TowerSpellCast", CardId = spell.id, SourceId = sourceId,
                TargetId = targetId, SourceX = source.X, SourceY = source.Y, X = x, Y = y,
                RadiusX = spell.splash, RadiusY = spell.splash, Amount = spell.damage,
                IsPrincess = source.IsPrincess, IsEnemy = source.Side == BattleSide.Enemy,
                VisualScale = TowerTargetScale(source) });
            switch (spell.effect)
            {
                case "tower_thunder": Hit(sourceId, targetId, spell.damage); break;
                case "tower_chain_burst":
                    int extras = SelectChainBurstTargets(source.Side, targetId, spell.splash,
                        Math.Max(0, Math.Min(3, spell.effectCount)));
                    Hit(sourceId, targetId, spell.damage);
                    for (int i = 0; i < extras; i++)
                    {
                        // Every extra is measured from the original impact: one hop,
                        // not a relay that can reach enemies outside its 2.5 radius.
                        int next = factionTargets[i];
                        if (!units[next].Alive) continue;
                        int extraDamage = Math.Max(0, (int)Math.Round(spell.effectPower));
                        FactionEvent("ChainLightning", spell.id, targetId, next, extraDamage);
                        Hit(sourceId, next, extraDamage);
                    }
                    break;
                case "tower_frost":
                    int count = 0;
                    float radius = Math.Max(.1f, spell.splash);
                    foreach (int id in spatial.Query(x, y, radius, Opponents(source.Side)))
                    {
                        ref UnitState enemy = ref units[id];
                        float dx = enemy.X - x, dy = enemy.Y - y;
                        if (enemy.Alive && dx * dx + dy * dy <= radius * radius) factionTargets[count++] = id;
                    }
                    for (int i = 0; i < count; i++)
                    {
                        int id = factionTargets[i];
                        if (!units[id].Alive) continue;
                        ref UnitState enemy = ref units[id];
                        enemy.SlowFraction = Math.Max(enemy.SlowFraction, Math.Max(0f, Math.Min(.95f, spell.effectPower)));
                        enemy.SlowRemaining = Math.Max(enemy.SlowRemaining, spell.effectInterval);
                        FactionEvent("UnitSlowed", spell.id, sourceId, id, (int)Math.Round(enemy.SlowFraction * 100f));
                        Hit(sourceId, id, spell.damage);
                    }
                    break;
                case "tower_shield":
                    int shieldCount = SelectShieldTargets(source.Side, Math.Max(1, Math.Min(supportTargets.Length, spell.effectCount)));
                    for (int i = 0; i < shieldCount; i++) GrantPersistentShield(sourceId, supportTargets[i],
                        Math.Max(0, (int)Math.Round(spell.effectPower)), spell.id);
                    break;
                case "tower_mana":
                    foreach (int id in units.ActiveIds)
                    {
                        ref UnitState ally = ref units[id];
                        if (!ally.Alive || ally.Side != source.Side || ally.IsSpawner || ally.IsTower) continue;
                        if (AddManaLayer(ref ally, spell)) FactionEvent("UnitHasted", spell.id, sourceId, id,
                            (int)Math.Round(spell.effectPower * 100f));
                    }
                    break;
            }
            return true;
        }

        private int SelectChainBurstTargets(BattleSide side, int primary, float radius, int limit)
        {
            if (limit == 0 || radius <= 0f) return 0;
            ref UnitState center = ref units[primary];
            int count = 0;
            foreach (int id in spatial.Query(center.X, center.Y, radius, Opponents(side)))
            {
                ref UnitState target = ref units[id];
                if (id == primary || !target.Alive) continue;
                float distance = DistanceSquared(center, target);
                if (distance > radius * radius) continue;
                int index = count;
                while (index > 0)
                {
                    int prior = factionTargets[index - 1];
                    float priorDistance = DistanceSquared(center, units[prior]);
                    if (priorDistance < distance || (priorDistance == distance && prior < id)) break;
                    index--;
                }
                if (index >= limit) continue;
                if (count < limit) count++;
                for (int i = count - 1; i > index; i--) factionTargets[i] = factionTargets[i - 1];
                factionTargets[index] = id;
            }
            return count;
        }

        private static bool AddManaLayer(ref UnitState unit, CardSpec spell)
        {
            float power = Math.Max(0f, spell.effectPower);
            if (power <= 0f) return false;
            int limit = Math.Max(0, Math.Min(6, (int)(Math.Max(0f, spell.secondaryPower) / power + .00001f)));
            float duration = Math.Max(TickSeconds, spell.effectInterval);
            if (limit > 0 && unit.ManaExpiry0 <= 0f) unit.ManaExpiry0 = duration;
            else if (limit > 1 && unit.ManaExpiry1 <= 0f) unit.ManaExpiry1 = duration;
            else if (limit > 2 && unit.ManaExpiry2 <= 0f) unit.ManaExpiry2 = duration;
            else if (limit > 3 && unit.ManaExpiry3 <= 0f) unit.ManaExpiry3 = duration;
            else if (limit > 4 && unit.ManaExpiry4 <= 0f) unit.ManaExpiry4 = duration;
            else if (limit > 5 && unit.ManaExpiry5 <= 0f) unit.ManaExpiry5 = duration;
            else return false;
            unit.ManaStackPower = power;
            unit.ManaFraction = Math.Min(Math.Max(0f, spell.secondaryPower), unit.ManaFraction + power);
            return true;
        }

        private int SelectShieldTargets(BattleSide side, int limit)
        {
            int count = 0;
            GridChannel channel = side == BattleSide.Player ? GridChannel.Player : GridChannel.Enemy;
            foreach (int id in spatial.Query(cfg.fieldWidth * .5f, (cfg.yMin + cfg.yMax) * .5f, FullReach, channel))
            {
                ref UnitState unit = ref units[id];
                if (!unit.Alive || unit.IsTower || unit.IsSpawner) continue;
                int index = count;
                while (index > 0 && ShieldTargetBefore(id, supportTargets[index - 1])) index--;
                if (index >= limit) continue;
                if (count < limit) count++;
                for (int i = count - 1; i > index; i--) supportTargets[i] = supportTargets[i - 1];
                supportTargets[index] = id;
            }
            return count;
        }

        private bool ShieldTargetBefore(int id, int other) => units[id].X > units[other].X ||
            (units[id].X == units[other].X && LowerHealthRatio(id, other));

        private void GrantPersistentShield(int sourceId, int targetId, int amount, string cardId)
        {
            ref UnitState target = ref units[targetId];
            amount = Math.Min(amount, int.MaxValue - target.Shield);
            target.Shield += amount;
            target.PersistentShield += amount;
            FactionEvent("UnitShielded", cardId, sourceId, targetId, amount);
        }

        private void FactionEvent(string kind, string cardId, int sourceId, int targetId, int amount)
        {
            ref UnitState source = ref units[sourceId];
            ref UnitState target = ref units[targetId];
            events.Add(new BattleEvent { Kind = kind, CardId = cardId, SourceId = sourceId, TargetId = targetId,
                SourceX = source.X, SourceY = source.Y, X = target.X, Y = target.Y, Amount = amount });
        }

        private int BeginFactionVisits(int excluded)
        {
            // Capacity is reserved once for all scheduled arrivals and reserves.
            if (factionGeneration == int.MaxValue) { Array.Clear(factionVisits, 0, factionVisits.Length); factionGeneration = 0; }
            int generation = ++factionGeneration;
            factionVisits[excluded] = generation;
            return generation;
        }

        private void TowerFactionAttack(int attackerId, int primary, int damage)
        {
            ref UnitState attacker = ref units[attackerId];
            CardSpec card = attacker.Card;
            int bounce = card == null ? 0 : BattleCompiler.AtLevel(card.bounceTargetsByLevel, attacker.Level, 0);
            if (bounce > 0)
            {
                int generation = BeginFactionVisits(primary);
                int center = primary;
                for (int i = 0; i < Math.Min(bounce, factionTargets.Length); i++)
                {
                    int next = NearestFactionExtra(attacker.Side, center, card.bounceRadius, generation, false, attacker.Facing);
                    if (next == 0) break;
                    factionVisits[next] = generation;
                    FactionEvent("ChainLightning", card.id, center, next, (int)Math.Round(damage * card.bounceDamageFraction));
                    Hit(attackerId, next, (int)Math.Round(damage * card.bounceDamageFraction));
                    center = next;
                }
            }
            if (card?.pierceTargets > 0)
            {
                int generation = BeginFactionVisits(primary);
                for (int i = 0; i < Math.Min(card.pierceTargets, factionTargets.Length); i++)
                {
                    int next = NearestFactionExtra(attacker.Side, primary, card.pierceRange, generation, true,
                        attacker.Facing, card.pierceWidth);
                    if (next == 0) break;
                    factionVisits[next] = generation;
                    FactionEvent("PiercingShot", card.id, primary, next, (int)Math.Round(damage * card.pierceDamageFraction));
                    Hit(attackerId, next, (int)Math.Round(damage * card.pierceDamageFraction));
                }
            }
        }

        private int NearestFactionExtra(BattleSide side, int centerId, float radius, int generation,
            bool pierce, float facing, float width = 0f)
        {
            if (radius <= 0f) return 0;
            ref UnitState center = ref units[centerId];
            int best = 0;
            float nearest = float.PositiveInfinity;
            foreach (int id in spatial.Query(center.X, center.Y, radius, Opponents(side)))
            {
                ref UnitState target = ref units[id];
                if (!target.Alive || factionVisits[id] == generation) continue;
                float dx = target.X - center.X, dy = target.Y - center.Y;
                float distance = dx * dx + dy * dy;
                if (pierce ? dx * facing <= 0f || Math.Abs(dx) > radius || Math.Abs(dy) > width : distance > radius * radius) continue;
                if (distance < nearest || (distance == nearest && (best == 0 || id < best))) { best = id; nearest = distance; }
            }
            return best;
        }
    }
}
