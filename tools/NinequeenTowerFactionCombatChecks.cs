using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenTowerFactionCombatChecks
    {
        private static int assertions;
        public static long AllocatedBytes { get; private set; }
        public static double SimulatedMilliseconds { get; private set; }
        public static int SpellEventsMeasured { get; private set; }
        public static long TitanTargetAllocatedBytes { get; private set; }
        private static long measurementChecksum;

        public static int Run()
        {
            assertions = 0;
            CheckPrincessBounce();
            CheckPiercingAndIndependentChains();
            CheckFourSpells();
            CheckPersistentShieldCoexistence();
            CheckDjinn();
            CheckTitan();
            CheckTitanFocusAllocation();
            CheckInscriptions();
            CheckCompiledSpellGrowth();
            CheckAllocationAndDeterminism();
            return assertions;
        }

        private static void Check(bool value, string message)
        {
            assertions++;
            if (!value) throw new InvalidOperationException("Tower faction combat: " + message);
        }
        private static bool Near(float left, float right) => Math.Abs(left - right) < .002f;
        private static Battlefield2DConfig Config() => new Battlefield2DConfig
        {
            fieldWidth = 48f, princessStartX = 2f, princessMinX = 0f, princessMaxX = 46f,
            separationRadius = 0f, troopSpeed = 0f, enemyApproachSpeedMult = 0f
        };
        private static CardSpec Queen() => new CardSpec
        {
            id = "tower_princess", faction = "tower", type = CardType.Princess, health = 115, damage = 12,
            range = 3.5f, interval = 1f, bounceTargetsByLevel = new[] { 1, 2, 3 },
            bounceDamageFraction = .6f, bounceRadius = 2.5f, inscriptionInterval = .25f
        };
        private static CardSpec Spell(string effect) => new CardSpec
        {
            id = "check_" + effect, faction = "tower", type = CardType.Tome, isTemporarySpell = true, effect = effect,
            damage = effect == "tower_thunder" ? 10 : effect == "tower_frost" ? 5 : 0,
            splash = effect == "tower_frost" ? 2f : 0f,
            effectPower = effect == "tower_frost" ? .3f : effect == "tower_shield" ? 10f : .1f,
            effectInterval = effect == "tower_frost" ? 2.5f : 4f, effectCount = 4, secondaryPower = .6f
        };
        private static Battle2D Basic()
        {
            var battle = new Battle2D(Config());
            battle.AddPrincess(0f, 1000000);
            Enemy(battle, 47f, 13f);
            return battle;
        }
        private static Unit2D Enemy(Battle2D battle, float x, float y = 0f, int hp = 1000000) =>
            battle.AddUnit(new Unit2D { CardId = "tower_target", Side = BattleSide.Enemy, X = x, Y = y,
                Hp = hp, MaxHp = hp, Damage = 0, Speed = 0f, Range = .01f, Interval = 1000f });
        private static Unit2D Ally(Battle2D battle, CardSpec card, float x = 10f, float y = 0f)
        {
            UnitState state = UnitState.Default;
            state.Card = card; state.CardId = card.id; state.X = x; state.Y = y;
            state.Hp = state.MaxHp = Math.Max(1, card.health);
            state.Damage = card.damage; state.Range = card.range; state.Interval = card.interval;
            state.SupportTimer = card.supportInterval;
            var unit = new Unit2D(); unit.Data = state;
            return battle.AddUnit(unit);
        }
        private static void Steps(Battle2D battle, int count)
        {
            for (int i = 0; i < count; i++) battle.Step(Battle2D.TickSeconds);
        }
        private static int Events(Battle2D battle, string kind, string cardId = null)
        {
            int count = 0;
            foreach (BattleEvent item in battle.Events)
                if (item.Kind == kind && (cardId == null || item.CardId == cardId)) count++;
            return count;
        }

        private static void CheckPrincessBounce()
        {
            for (int level = 1; level <= 3; level++)
            {
                CardSpec queen = Queen();
                var grid = new BattleGrid();
                GridCell cell = grid.Place(new GridPos(2, 2), queen); cell.level = level;
                var stage = new StageSpec { pool = new List<CardSpec> { queen } };
                Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config());
                Unit2D primary = Enemy(battle, 5f, hp: 1000);
                var extra = new[] { Enemy(battle, 5.5f, hp: 1000), Enemy(battle, 6f, hp: 1000), Enemy(battle, 6.5f, hp: 1000) };
                battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
                Check(battle.Princess.MaxHp == 115 && battle.Princess.Damage == 12 && battle.Princess.IsRanged,
                    "tower princess must compile 115/12 and a ranged attack independently of old chain fields");
                Check(primary.Hp == 988, "the primary hit retains full 12 attack");
                for (int i = 0; i < extra.Length; i++) Check(extra[i].Hp == (i < level ? 993 : 1000),
                    "Lv1/2/3 must bounce onto precisely 1/2/3 distinct extra enemies at rounded 60% damage");
                Check(Events(battle, "ChainLightning", queen.id) == level, "bounce impact events must match actual extra hits");
            }
        }

        private static void CheckPiercingAndIndependentChains()
        {
            Battle2D battle = Basic();
            var mage = new CardSpec { id = "tower_archmage", health = 14, damage = 5, range = 3.4f,
                interval = 1000f, pierceTargets = 1, pierceRange = 3f, pierceWidth = .8f, pierceDamageFraction = .6f };
            Ally(battle, mage);
            Unit2D primary = Enemy(battle, 11f, hp: 1000), behind = Enemy(battle, 12f, hp: 1000),
                offAxis = Enemy(battle, 11.2f, 1.2f, 1000), forward = Enemy(battle, 9.5f, hp: 1000);
            // Force the acquired main target to isolate "behind primary", not nearest-unit acquisition.
            foreach (Unit2D unit in battle.Units) if (unit.CardId == mage.id) unit.TargetId = primary.Id;
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
            Check(primary.Hp == 995 && behind.Hp == 997 && offAxis.Hp == 1000 && forward.Hp == 1000,
                "archmage pierces one enemy beyond its main target within the configured longitudinal strip");
            Check(Events(battle, "PiercingShot", mage.id) == 1, "piercing exposes exactly one impact");

            battle = Basic();
            CardSpec queen = Queen(); queen.health = 1000; queen.range = 3f; queen.interval = 1000f;
            Unit2D unitWithChains = Ally(battle, queen);
            unitWithChains.Data.Level = 3;
            unitWithChains.Data.ChainTargets = 2; unitWithChains.Data.ChainDamage = 2; unitWithChains.Data.ChainRadius = 2.5f;
            unitWithChains.Data.ChainLightningStacks = 2;
            unitWithChains.Data.AttackSequence = 2;
            primary = Enemy(battle, 11f, hp: 1000);
            Unit2D extra1 = Enemy(battle, 11.4f, hp: 1000), extra2 = Enemy(battle, 11.8f, hp: 1000), extra3 = Enemy(battle, 12.2f, hp: 1000);
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
            Check(Events(battle, "ChainLightning", "chain_lightning") == 0 && Events(battle, "ChainLightning", queen.id) == 3,
                "the removed third-strike enchantment cannot fire while Lv3 innate bounce keeps its independent targets");
            Check(extra1.Hp == 991 && extra2.Hp == 991 && extra3.Hp == 993 && primary.Hp == 988,
                "legacy generic two-target chain(2) and princess innate bounce(7) retain damage without the retired third-strike proc");
            unitWithChains.Cooldown = 0f; battle.Step(Battle2D.TickSeconds);
            Check(Events(battle, "ChainLightning", "chain_lightning") == 0,
                "retired tower-chain save fields cannot reactivate a third-strike proc");
        }

        private static void CheckFourSpells()
        {
            Battle2D battle = Basic();
            Unit2D front = Enemy(battle, 20f, -10f, 1000), rear = Enemy(battle, 22.2f, -10f, 1000),
                nearby = Enemy(battle, 21f, -10f, 1000);
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
            CardSpec thunder = Spell("tower_thunder"), frost = Spell("tower_frost"), shield = Spell("tower_shield"), mana = Spell("tower_mana");
            battle.CastTowerSpell(thunder, battle.Princess.Id);
            Check(front.Hp == 990 && nearby.Hp == 1000, "thunder selects global frontmost enemy for one 10-damage hit");
            battle.CastTowerSpell(frost, battle.Princess.Id);
            Check(front.Hp == 985 && nearby.Hp == 995 && rear.Hp == 1000 && Near(front.SlowFraction, .3f),
                "frost deals 5 in radius 2 and applies a 30% slow only inside the circle");
            front.Speed = 1f;
            float previousX = front.X;
            Steps(battle, 1); Check(Near(previousX - front.X, .7f / 30f), "frost reduces actual 2D movement while retaining base speed");
            Steps(battle, 73); Check(front.SlowRemaining > 0f, "frost slow lasts the full configured 2.5 seconds");
            Steps(battle, 1); Check(front.SlowFraction == 0f, "frost slow expires instead of permanently altering base speed");

            var allyCard = new CardSpec { id = "shield_ally", health = 100, interval = 1000f, range = .01f };
            var allies = new Unit2D[5];
            for (int i = 0; i < allies.Length; i++) allies[i] = Ally(battle, allyCard, 5f + i, 5f);
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
            battle.CastTowerSpell(shield, battle.Princess.Id);
            Check(allies[0].Shield == 0 && allies[1].Shield == 10 && allies[4].Shield == 10 && battle.Princess.Shield == 0,
                "arcane shield reaches at most four frontmost living friendlies");
            Check(Events(battle, "UnitShielded", shield.id) == 4, "shield events expose each actual recipient");
            Unit2D late = Ally(battle, allyCard, 9f, -6f);
            battle.CastTowerSpell(mana, battle.Princess.Id);
            Unit2D reinforcement = Ally(battle, allyCard, 9f, -6f);
            Check(Near(late.ManaFraction, .1f) && reinforcement.ManaFraction == 0f,
                "mana affects soldiers alive at the cast, without granting its old layer to later arrivals");
            Steps(battle, 30);
            battle.CastTowerSpell(mana, battle.Princess.Id);
            Steps(battle, 90);
            Check(Near(allies[2].ManaFraction, .1f), "the first mana layer expires independently while the newer layer survives");
            Steps(battle, 30); Check(allies[2].ManaFraction == 0f, "all mana layers eventually expire");
            for (int i = 0; i < 6; i++) battle.CastTowerSpell(mana, battle.Princess.Id);
            Steps(battle, 30); battle.CastTowerSpell(mana, battle.Princess.Id);
            Check(Near(allies[2].ManaFraction, .6f), "mana stacks cap at +60 percent");
            Steps(battle, 90); Check(allies[2].ManaFraction == 0f, "casting at full mana layers cannot refresh existing expiration times");
        }

        private static void CheckPersistentShieldCoexistence()
        {
            Battle2D battle = Basic();
            var card = new CardSpec { id = "mixed_shield_ally", health = 100, interval = 1000f, range = .01f };
            Unit2D ally = Ally(battle, card);
            ally.Shield = 5; ally.Data.ShieldRemaining = .1f;
            Unit2D enemy = Enemy(battle, 11f, hp: 1000);
            enemy.Damage = 7; enemy.Range = 1f; enemy.Cooldown = 1000f;
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
            battle.CastTowerSpell(Spell("tower_shield"), battle.Princess.Id);
            Check(ally.Shield == 15 && ally.Data.PersistentShield == 10, "arcane shield coexists with an older timed shield");
            enemy.Cooldown = 0f; battle.Step(Battle2D.TickSeconds);
            Check(ally.Hp == 100 && ally.Shield == 8 && ally.Data.PersistentShield == 8,
                "damage consumes five expiring shield first, then only two persistent shield");
            Steps(battle, 2);
            Check(ally.Shield == 8 && ally.Data.PersistentShield == 8,
                "the old timed shield expiration cannot erase unabsorbed persistent shield");
            Unit2D oldShieldOnly = Ally(battle, card, 30f, 8f);
            oldShieldOnly.Shield = 5; oldShieldOnly.ShieldRemaining = .1f;
            Steps(battle, 4);
            Check(oldShieldOnly.Shield == 0, "legacy timed shields still expire normally when no persistent component exists");
        }

        private static void CheckDjinn()
        {
            var card = new CardSpec { id = "djinn_attendant", health = 18, damage = 4, range = .01f, interval = 1000f,
                supportInterval = 5f, supportRadius = 3f, supportTargets = 3, supportBuffFraction = .2f,
                supportBuffDuration = 3f, supportShieldAmount = 8 };
            Battle2D battle = Basic();
            Unit2D djinn = Ally(battle, card); djinn.Data.SupportTimer = .5f;
            var allyCard = new CardSpec { id = "djinn_recipient", health = 100, interval = 1000f, range = .01f };
            Unit2D a = Ally(battle, allyCard, 10.5f), b = Ally(battle, allyCard, 11f), c = Ally(battle, allyCard, 11.5f),
                outside = Ally(battle, allyCard, 14f);
            battle.PrepareWaveCapacity(); Steps(battle, 14);
            Check(Events(battle, "UnitHasted", card.id) + Events(battle, "UnitEmpowered", card.id) + Events(battle, "UnitShielded", card.id) == 0,
                "djinn opening support must not fire before 0.5 seconds");
            Steps(battle, 1);
            Check(Events(battle, "UnitHasted", card.id) + Events(battle, "UnitEmpowered", card.id) + Events(battle, "UnitShielded", card.id) == 0,
                "the retired 0.5-second opening support no longer triggers");
            Check(outside.Shield == 0 && outside.TemporarySpeedFraction == 0f && outside.TemporaryAttackFraction == 0f && djinn.Shield == 0,
                "djinn excludes itself and allies outside its radius");
            bool hadSpeed = a.TemporarySpeedFraction > 0 || b.TemporarySpeedFraction > 0 || c.TemporarySpeedFraction > 0;
            bool hadAttack = a.TemporaryAttackFraction > 0 || b.TemporaryAttackFraction > 0 || c.TemporaryAttackFraction > 0;
            Check(!hadSpeed && !hadAttack && a.Shield == 0, "old support configuration cannot grant random buffs without inscriptions");
            Steps(battle, 90);
            Check(a.TemporarySpeedFraction == 0f && a.TemporaryAttackFraction == 0f && b.TemporarySpeedFraction == 0f &&
                b.TemporaryAttackFraction == 0f && c.TemporarySpeedFraction == 0f && c.TemporaryAttackFraction == 0f,
                "temporary djinn buffs expire after three seconds without mutating permanent stats");
            Steps(battle, 59);
            Check(Events(battle, "UnitHasted", card.id) + Events(battle, "UnitEmpowered", card.id) + Events(battle, "UnitShielded", card.id) == 0,
                "the retired five-second support cadence stays inactive");
            Steps(battle, 1);
            Check(Events(battle, "UnitHasted", card.id) + Events(battle, "UnitEmpowered", card.id) + Events(battle, "UnitShielded", card.id) == 0,
                "old random support never recurs; finite camp chanting is covered by resonance checks");
        }

        private static void CheckTitan()
        {
            var tower = new CardSpec { id = "titan_thunder_tower", type = CardType.Tower, health = 40,
                damageByLevel = new[] { 24, 32, 42 }, intervalByLevel = new[] { 2.8f, 2.5f, 2.2f },
                towerTargetPriority = "HighestMaxHealthFocus", ignoresArmor = true, range = .01f };
            for (int level = 1; level <= 3; level++)
            {
                CardSpec queen = Queen();
                var grid = new BattleGrid(); grid.Place(new GridPos(2, 2), queen);
                grid.Place(new GridPos(1, 1), tower).level = level;
                var stage = new StageSpec { pool = new List<CardSpec> { queen, tower } };
                Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config());
                Unit2D small = Enemy(battle, 20f, -13f, 1000), target = Enemy(battle, 46f, 13f, 400),
                    tied = Enemy(battle, 45f, 13f, 400);
                target.MaxHp = tied.MaxHp = 1200;
                target.DamageReduction = 1000;
                battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
                int damage = tower.damageByLevel[level - 1];
                Check(target.Hp == 400 - damage && tied.Hp == 400 && small.Hp == 1000,
                    "titan prefers higher max HP even when wounded, then lower entity ID for equal current HP, ignoring armor across the full map");
                Check(Near(battle.Towers[0].Interval, tower.intervalByLevel[level - 1]), "titan level intervals compile exactly");
                battle.Towers[0].Cooldown = 0f; battle.Step(Battle2D.TickSeconds);
                Check(target.Hp == 400 - 2 * damage && tied.Hp == 400 && small.Hp == 1000,
                    "equal-max-HP targets keep the next strike focused on the already wounded enemy");
                target.Hp = 10; battle.Towers[0].Cooldown = 0f; battle.Step(Battle2D.TickSeconds);
                Check(!target.Alive && tied.Hp == 400 && small.Hp == 1000,
                    "the titan finishes the wounded enemy before switching to a fresh equal-max-HP enemy");
                battle.Towers[0].Cooldown = 0f; battle.Step(Battle2D.TickSeconds);
                Check(tied.Hp == 400 - damage && small.Hp == 1000,
                    "after a kill the titan skips the dead target and acquires the next living highest-max-HP enemy");
            }
            CheckTitanSalvoOrderingAndLegacyPriority();
        }

        private static void CheckTitanSalvoOrderingAndLegacyPriority()
        {
            var battle = new Battle2D(Config()); battle.AddPrincess(0f, 1000000);
            Unit2D lowerMax = Enemy(battle, 25f, 5f, 300), wounded = Enemy(battle, 45f, -13f, 20),
                tiedFirst = Enemy(battle, 44f, 13f, 80), tiedLast = Enemy(battle, 43f, 0f, 80),
                excluded = Enemy(battle, 42f, 0f, 100);
            wounded.MaxHp = tiedFirst.MaxHp = tiedLast.MaxHp = excluded.MaxHp = 500;
            TowerEmitter tower = battle.AddTowerEmitter(new TowerEmitter { CardId = "titan_focus_heap", Damage = 1,
                Interval = 1000f, TargetPriority = "HighestMaxHealthFocus", ProjectileCount = 3 });
            battle.PrepareWaveCapacity(); battle.Step(Battle2D.TickSeconds);
            var order = new List<int>();
            foreach (BattleEvent item in battle.Events) if (item.Kind == "OffscreenTowerFired" && item.CardId == tower.CardId) order.Add(item.TargetId);
            Check(order.Count == 3 && order[0] == wounded.Id && order[1] == tiedFirst.Id && order[2] == tiedLast.Id,
                "the bounded top-K heap preserves max-HP/current-HP/ID order when it replaces candidates and sorts a multi-impact salvo");
            Check(lowerMax.Hp == 300 && excluded.Hp == 100,
                "a focus salvo excludes lower-max-HP and healthier equal-max-HP candidates");

            // Retain the old, independent selector for content that still requests HighestHealth.
            tower.TargetPriority = "HighestHealth"; tower.ProjectileCount = 1; tower.Cooldown = 0f;
            battle.Step(Battle2D.TickSeconds);
            Check(lowerMax.Hp == 299 && wounded.Hp == 19 && excluded.Hp == 100,
                "legacy HighestHealth still selects greatest current HP rather than the new max-HP focus ordering");
        }

        private static Battle2D TitanFocusAllocationFixture()
        {
            var battle = new Battle2D(Config()); battle.AddPrincess(0f, 1000000);
            for (int i = 0; i < 500; i++)
            {
                Unit2D target = Enemy(battle, 15f + i % 30, -13f + i % 25, 1000000 - i % 7);
                target.MaxHp = 1000000 + i % 5;
            }
            battle.AddTowerEmitter(new TowerEmitter { CardId = "titan_focus_allocation", Damage = 1, Interval = .1f,
                TargetPriority = "HighestMaxHealthFocus", ProjectileCount = 3 });
            battle.PrepareWaveCapacity(); battle.ClearEvents();
            return battle;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sample MeasureTitanFocus(Battle2D battle, int ticks)
        {
            long checksum = 1; int shots = 0;
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int tick = 0; tick < ticks; tick++)
            {
                battle.Step(Battle2D.TickSeconds);
                IReadOnlyList<BattleEvent> events = battle.Events;
                for (int i = 0; i < events.Count; i++)
                {
                    BattleEvent item = events[i];
                    if (item.Kind == "OffscreenTowerFired") shots++;
                    checksum = unchecked(checksum * 31 + item.TargetId + item.Amount);
                }
                battle.ClearEvents();
            }
            return new Sample(GC.GetAllocatedBytesForCurrentThread() - before,
                Stopwatch.GetTimestamp() - start, checksum, shots);
        }

        private static void CheckTitanFocusAllocation()
        {
            for (int i = 0; i < 4; i++) MeasureTitanFocus(TitanFocusAllocationFixture(), 300);
            Battle2D firstBattle = TitanFocusAllocationFixture(), secondBattle = TitanFocusAllocationFixture();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Sample first = MeasureTitanFocus(firstBattle, 300), second = MeasureTitanFocus(secondBattle, 300);
            TitanTargetAllocatedBytes = first.Bytes + second.Bytes;
            Check(TitanTargetAllocatedBytes == 0,
                "500-target max-HP/current-HP focus heap selection and three-impact salvos must allocate 0B: " + TitanTargetAllocatedBytes);
            Check(first.Checksum == second.Checksum && first.Casts >= 200,
                "focus allocation runs must actually fire repeated three-impact salvos with deterministic event order");
        }

        private static void CheckInscriptions()
        {
            CardSpec queen = Queen(); queen.range = .01f; queen.damage = 0;
            CardSpec thunder = Spell("tower_thunder"), mana = Spell("tower_mana");
            var grid = new BattleGrid();
            GridCell cell = grid.Place(new GridPos(2, 2), queen);
            cell.inscribedSpells.Add(thunder.id); cell.inscribedSpells.Add(mana.id); cell.inscribedSpells.Add(thunder.id);
            var stage = new StageSpec { pool = new List<CardSpec> { queen, thunder, mana } };
            var wave = new WaveSpec { pulses = new[] { new WavePulse { delay = 1f,
                roster = new[] { new WaveEntry { id = "delayed_target", count = 1 } } } } };
            var enemy = new EnemySpec { id = "delayed_target", health = 1000, damage = 0, speed = 0f };
            Battle2D battle = BattleCompiler.FromBoard(grid, stage, Config(), wave, new[] { enemy });
            battle.SetPrincessCommand(PrincessCommand.Advance); battle.Princess.Cooldown = 17f;
            Steps(battle, 29);
            Check(battle.InscribedSpellsReleased == 0 && battle.PendingInscribedSpells == 3,
                "offensive inscriptions wait through a scheduled empty battlefield without consuming queue entries");
            Steps(battle, 2);
            Check(battle.InscribedSpellsReleased == 1 && Events(battle, "TowerSpellCast") == 1,
                "first target arrival releases exactly the pending first inscription, with no backlog burst");
            Check(battle.Princess.X > 4f && Near(battle.Princess.Cooldown, 17f - 31f / 30f),
                "automatic spell release neither stops princess movement nor resets her independent attack cooldown");
            Steps(battle, 7); Check(battle.InscribedSpellsReleased == 1, "a resumed offensive cast starts a fresh 0.25-second interval");
            Steps(battle, 1); Check(battle.InscribedSpellsReleased == 2 && Near(battle.Princess.ManaFraction, .1f),
                "second inscription is the ordered mana spell");
            Steps(battle, 8); Check(battle.InscribedSpellsReleased == 3 && Events(battle, "TowerSpellCast", thunder.id) == 2,
                "duplicate spell IDs remain separate queue entries, each used once per battle");
            Battle2D nextYear = BattleCompiler.FromBoard(grid, stage, Config(), wave, new[] { enemy });
            Steps(nextYear, 31);
            Check(nextYear.InscribedSpellsReleased == 1 && nextYear.PendingInscribedSpells == 2,
                "a new battle rebuilds every permanent inscription in order instead of inheriting the old wave cursor");
            nextYear.Princess.Hp = 0; Steps(nextYear, 20);
            Check(nextYear.IsOver && nextYear.InscribedSpellsReleased == 1 && cell.inscribedSpells.Count == 3,
                "a dead princess stops pending chants without deleting the permanent inscription list");
        }

        private static void CheckCompiledSpellGrowth()
        {
            CardSpec queen = Queen(); queen.damage = 0; queen.range = .01f;
            CardSpec spell = Spell("tower_mana");
            queen.generatedSpellsByLevel = new[] { 13 }; queen.temporarySpellPool = new[] { spell.id };
            var golem = new CardSpec { id = "mithril_golem", type = CardType.Troop, health = 30, damage = 4,
                armor = 1, range = .5f, interval = 1f, baseUnitCount = 1, startingShieldBase = 6, startingShieldPerSpell = 2, startingShieldCap = 24 };
            var mage = new CardSpec { id = "tower_archmage", type = CardType.Troop, health = 14, damage = 5,
                range = 3.4f, interval = 1f, baseUnitCount = 1, damageFractionPerSpell = .05f, formationBand = "Back" };
            var djinn = new CardSpec { id = "djinn_attendant", type = CardType.Troop, health = 18, damage = 4,
                baseUnitCount = 1, supportInterval = 5f, supportOpeningDelay = .5f };
            var filler = new CardSpec { id = "check_filler", type = CardType.Troop, health = 1 };
            var stage = new StageSpec { id = "tower-spell-growth", startingHand = 20,
                pool = new List<CardSpec> { queen, spell, golem, mage, djinn, filler } };
            stage.deck.Add(golem.id); stage.deck.Add(mage.id); stage.deck.Add(djinn.id);
            stage.deck.Add(filler.id); stage.deck.Add(filler.id);
            stage.waves.Add(new WaveSpec { roster = new[] { new WaveEntry { id = "growth_enemy", count = 1 } } });
            var session = new BattleSession(stage, new[] { new EnemySpec { id = "growth_enemy", health = 1000000, damage = 0, speed = 0f } }, Config());
            Check(session.Play(queen.id, new GridPos(2, 2)) == ActionResult.Ok, "growth fixture places its princess normally");
            Check(session.Play(golem.id, new GridPos(1, 1)) == ActionResult.Ok, "growth fixture deploys its golem before spell plays");
            CheckGolemShieldBoundary(session, golem, 0, 6, 0);
            for (int i = 0; i < 13; i++)
            {
                Check(session.PlayTome(spell.id, new GridPos(2, 2)) == ActionResult.Ok, "growth fixture records successful real temporary spell plays");
                if (i == 0) CheckGolemShieldBoundary(session, golem, 1, 8, 2);
                if (i == 8) CheckGolemShieldBoundary(session, golem, 9, 24, 18);
                if (i == 12) CheckGolemShieldBoundary(session, golem, 13, 24, 24);
            }
            Check(session.Play(mage.id, new GridPos(1, 2)) == ActionResult.Ok &&
                session.Play(djinn.id, new GridPos(1, 3)) == ActionResult.Ok, "growth fixture deploys all three troops");
            session.ForceStart();
            Check(session.Combat != null && session.Build.TotalSpellsCast == 13, "real preparation opens a compiled battle after thirteen spells");
            bool sawGolem = false, sawMage = false, sawDjinn = false;
            foreach (Unit2D unit in session.Combat.Units)
            {
                if (unit.CardId == golem.id) { sawGolem = true; Check(unit.Shield == 24 && unit.DamageReduction == 1 && unit.MaxHp == 30,
                    "golem starts with min(24,6+2*spells) shield per soldier and retains 30HP/1 armor"); }
                if (unit.CardId == mage.id) { sawMage = true; Check(unit.Damage == 8, "archmage gains additive +5% per manually played spell before compilation"); }
                if (unit.CardId == djinn.id) { sawDjinn = true; Check(unit.Data.SupportTimer == 0f, "manual spell plays never activate retired per-soldier support timers"); }
            }
            Check(sawGolem && sawMage && sawDjinn, "compiled growth checks must observe all troop types");
            for (int i = 0; i < 130; i++) session.Step();
            Check(session.Build.TotalSpellsCast == 13 && session.Combat.InscribedSpellsReleased == 13,
                "automatic inscription execution never increments manual spell counters or double-casts their current-year play");
        }

        private static void CheckGolemShieldBoundary(BattleSession session, CardSpec golem, int spells, int expected, int legacyExpected)
        {
            Check(session.Build.TotalSpellsCast == spells, "shield boundary uses the real manual-spell counter");
            Battle2D preview = BattleCompiler.FromBoard(session.Build.Grid, session.Build.StageConfig, Config(), null, null, session.Build);
            Unit2D observed = null;
            foreach (Unit2D unit in preview.Units) if (unit.CardId == golem.id) observed = unit;
            Check(observed != null && observed.Shield == expected && observed.Data.PersistentShield == expected,
                "golem shield is min(24,6+2*spells) at " + spells + " spells, including zero and cap boundaries");
            golem.startingShieldBase = new CardSpec().startingShieldBase;
            preview = BattleCompiler.FromBoard(session.Build.Grid, session.Build.StageConfig, Config(), null, null, session.Build);
            observed = null;
            foreach (Unit2D unit in preview.Units) if (unit.CardId == golem.id) observed = unit;
            Check(golem.startingShieldBase == 0 && observed != null && observed.Shield == legacyExpected,
                "omitting the new base field retains legacy per-spell-only shield behavior");
            golem.startingShieldBase = 6;
        }

        private static BattleSession PerformanceFixture()
        {
            CardSpec queen = Queen(); queen.health = 1000000; queen.range = 3.5f;
            var spellList = new[] { Spell("tower_thunder"), Spell("tower_frost"), Spell("tower_shield"), Spell("tower_mana") };
            var filler = new CardSpec { id = "perf_filler", type = CardType.Troop, health = 1 };
            var stage = new StageSpec { id = "tower-faction-performance", seed = 20261203, startingHand = 3,
                pool = new List<CardSpec> { queen, filler, spellList[0], spellList[1], spellList[2], spellList[3] },
                deck = new List<string> { filler.id, filler.id, filler.id } };
            stage.waves.Add(new WaveSpec { roster = new[] { new WaveEntry { id = "perf_enemy", count = 500 } } });
            var session = new BattleSession(stage, new[] { new EnemySpec { id = "perf_enemy", health = 1000000, damage = 0,
                speed = 0f, range = .01f, interval = 1000f } }, Config());
            if (session.Play(queen.id, new GridPos(2, 2)) != ActionResult.Ok) throw new InvalidOperationException("perf princess play failed");
            GridCell cell = session.Build.Grid.At(new GridPos(2, 2));
            for (int i = 0; i < 40; i++) cell.inscribedSpells.Add(spellList[i % spellList.Length].id);
            if (session.Sell(0) != ActionResult.Ok || !session.InCombat) throw new InvalidOperationException("perf real session auto-start failed");
            session.Step();
            Battle2D battle = session.Combat;
            battle.Princess.X = 10f; battle.Princess.Y = 0f;
            int index = 0;
            foreach (Unit2D unit in battle.Units)
            {
                if (unit.Side != BattleSide.Enemy) continue;
                unit.X = 12.5f + index % 4 * .2f; unit.Y = index % 5 * .15f;
                unit.Data.IsEntering = false; index++;
            }
            var mage = new CardSpec { id = "perf_mage", health = 1000000, damage = 5, range = 3.4f, interval = .7f,
                pierceTargets = 1, pierceRange = 3f, pierceWidth = .8f, pierceDamageFraction = .6f };
            var djinn = new CardSpec { id = "perf_djinn", health = 1000000, damage = 4, range = 3.4f, interval = .8f,
                supportInterval = 5f, supportRadius = 3f, supportTargets = 3, supportBuffFraction = .2f,
                supportBuffDuration = 3f, supportShieldAmount = 8 };
            for (int i = 0; i < 500; i++)
            {
                Unit2D ally = Ally(battle, i % 5 == 0 ? djinn : mage, 10f + i % 5 * .1f, i % 7 * .1f);
                ally.Data.IsRanged = true; ally.Data.ChainLightningStacks = 2; ally.Data.SupportTimer = .5f;
            }
            battle.PrepareWaveCapacity(); session.CaptureViewState(); battle.ClearEvents();
            return session;
        }

        private readonly struct Sample
        {
            public readonly long Bytes, Checksum;
            public readonly double Milliseconds;
            public readonly int Casts;
            public Sample(long bytes, long ticks, long checksum, int casts)
            { Bytes = bytes; Milliseconds = ticks * 1000d / Stopwatch.Frequency; Checksum = checksum; Casts = casts; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Sample Measure(BattleSession session, int ticks)
        {
            long checksum = 1; int casts = 0;
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int tick = 0; tick < ticks; tick++)
            {
                session.Step(); BattleViewState view = session.CaptureViewState();
                foreach (EntityFrame frame in view.EntitySpan)
                    checksum = unchecked(checksum * 31 + frame.Id + frame.Hp + frame.Shield + (int)(frame.X * 1000f));
                IReadOnlyList<BattleEvent> frameEvents = session.Combat.Events;
                for (int index = 0; index < frameEvents.Count; index++)
                {
                    BattleEvent item = frameEvents[index];
                    if (item.Kind == "TowerSpellCast") casts++;
                    checksum = unchecked(checksum * 31 + item.SourceId + item.TargetId + item.Amount);
                }
                session.Combat.ClearEvents();
            }
            long elapsed = Stopwatch.GetTimestamp() - start;
            return new Sample(GC.GetAllocatedBytesForCurrentThread() - before, elapsed, checksum, casts);
        }
        private static void CheckAllocationAndDeterminism()
        {
            for (int i = 0; i < 4; i++) Measure(PerformanceFixture(), 300);
            BattleSession a = PerformanceFixture(), b = PerformanceFixture();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Sample first = Measure(a, 300), second = Measure(b, 300);
            AllocatedBytes = first.Bytes + second.Bytes; SimulatedMilliseconds = first.Milliseconds; SpellEventsMeasured = first.Casts;
            measurementChecksum = first.Checksum;
            Check(first.Bytes == 0 && second.Bytes == 0,
                "500v500 tower abilities, inscriptions, per-unit timers and full ViewState must allocate 0B: " + AllocatedBytes);
            Check(first.Checksum == second.Checksum && measurementChecksum != 1,
                "same-seed stress runs must agree on every frame's units and ordered combat events");
            Check(first.Casts >= 39 && a.InCombat && a.CaptureViewState().EntitySpan.Length == 1001,
                "stress must actually simulate 500+princess versus 500, repeated spells/buffs and active attacks for 300 ticks");
        }
    }
}
