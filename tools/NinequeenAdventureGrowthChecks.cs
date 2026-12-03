using System;
using System.Collections.Generic;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenAdventureGrowthChecks
    {
        private static int assertions;
        private static void Check(bool value, string message)
        {
            assertions++;
            if (!value) throw new InvalidOperationException("Adventure growth: " + message);
        }

        public static int Run(StageSpec[] adventureStages, EnemySpec[] enemies)
        {
            assertions = 0;
            Check(new WaveSpec().healthScale == 1f && new WaveSpec().damageScale == 1f,
                "omitted HP and attack fields each default to one");
            EnemySpec elite = Find(enemies, "giant_elite");
            Check(elite != null && elite.health == 145 && elite.damage == 16, "production elite base panel stays 145/16");

            CheckBothModels(elite, Wave(elite.id), 1f, 145, 16, 1, "legacy/default scale");
            var healthOnly = Wave(elite.id); healthOnly.healthScale = 4.5f;
            CheckBothModels(elite, healthOnly, 1f, 652, 16, 1, "HP growth never leaks into omitted/default attack growth");
            var damageOnly = Wave(elite.id); damageOnly.damageScale = 2.4f;
            CheckBothModels(elite, damageOnly, 1f, 145, 38, 1, "attack growth never leaks into HP");
            var independent = Wave(elite.id); independent.healthScale = 2f; independent.damageScale = 3f;
            CheckBothModels(elite, independent, 2f, 580, 96, 1, "global EnemyScale still multiplies both independent channels exactly once");
            CheckBothModels(elite, Wave(elite.id), 2f, 290, 32, 1, "old global EnemyScale remains unchanged with the new default field");

            var pulseWave = Wave(elite.id); pulseWave.healthScale = 2.4f; pulseWave.damageScale = 1.6f;
            pulseWave.roster = new[] { new WaveEntry { id = "ignored_roster_when_pulses_exist", count = 40 } };
            pulseWave.pulses = new[]
            {
                new WavePulse { delay = 0f, interval = 0f, roster = new[] { new WaveEntry { id = elite.id, count = 1 } } },
                new WavePulse { delay = .05f, interval = .05f, roster = new[] { new WaveEntry { id = elite.id, count = 2 } } }
            };
            CheckBothModels(elite, pulseWave, 1f, 348, 26, 3, "pulses share scaling and preserve their scheduled/count semantics");

            var tiny = new EnemySpec { id = "tiny_growth_check", health = 1, damage = 1, armor = 3,
                range = .1f, interval = 1.25f, speed = 1f };
            var tinyWave = Wave(tiny.id); tinyWave.healthScale = tinyWave.damageScale = .01f;
            CheckBothModels(tiny, tinyWave, 1f, 1, 1, 1, "positive multipliers round down but HP and damage stay at least one");
            var midpoint = new EnemySpec { id = "midpoint_growth_check", health = 5, damage = 3,
                range = .1f, interval = 1.25f, speed = 1f };
            var midpointWave = Wave(midpoint.id); midpointWave.healthScale = midpointWave.damageScale = .5f;
            CheckBothModels(midpoint, midpointWave, 1f, 2, 2, 1, "existing Math.Round midpoint-to-even behavior remains unchanged");

            foreach (StageSpec stage in adventureStages)
            {
                Check(stage.waves.Count == 18, "the mode still has eighteen waves");
                foreach (int year in new[] { 6, 12, 18 })
                {
                    WaveSpec wave = stage.waves[year - 1];
                    Battle2D battle = Compile(wave, enemies, 1f);
                    int seen = 0;
                    foreach (Unit2D unit in battle.Units)
                    {
                        if (unit.Side != BattleSide.Enemy) continue;
                        EnemySpec spec = Find(enemies, unit.CardId);
                        Check(spec != null && unit.MaxHp == Math.Max(1, (int)Math.Round(spec.health * wave.healthScale)) &&
                            unit.Damage == Math.Max(1, (int)Math.Round(spec.damage * wave.damageScale)),
                            "year " + year + " production roster uses only the corresponding independent factors");
                        CheckUnscaledCombatTraits(unit, spec);
                        if (spec.id == "giant_elite" && year == 12)
                            Check(unit.MaxHp == 348 && unit.Damage == 26, "year12 elite is 348 HP / 26 attack");
                        if (spec.id == "giant_elite" && year == 18)
                            Check(unit.MaxHp == 652 && unit.Damage == 38, "year18 elite is 652 HP / 38 attack with the existing midpoint rule");
                        seen++;
                    }
                    int configured = 0; foreach (WaveEntry entry in wave.Entries()) configured += entry.count;
                    Check(seen == configured, "scaling must not change the production roster count");
                }
            }
            CheckInvalidAdventureMultipliers(adventureStages[0]);
            return assertions;
        }

        private static EnemySpec Find(IEnumerable<EnemySpec> enemies, string id)
        {
            foreach (EnemySpec enemy in enemies) if (enemy.id == id) return enemy;
            return null;
        }

        private static WaveSpec Wave(string id) => new WaveSpec
        {
            clearGold = 0, spawnInterval = 0f, roster = new[] { new WaveEntry { id = id, count = 1 } }
        };

        private static Battlefield2DConfig Config() => new Battlefield2DConfig
        {
            fieldWidth = 48f, princessStartX = 0f, princessMinX = 0f, princessMaxX = 46f,
            separationRadius = 0f, enemyApproachSpeedMult = 1f
        };

        private static Battle2D Compile(WaveSpec wave, IList<EnemySpec> enemies, float globalScale)
        {
            var battle = new Battle2D(Config(), wave, enemies, "", globalScale);
            battle.AddPrincess(0f, 1000000);
            battle.PrepareWaveCapacity();
            for (int i = 0; i < 8 && !battle.IsOver; i++) battle.Step(Battle2D.TickSeconds);
            return battle;
        }

        private static void CheckBothModels(EnemySpec original, WaveSpec wave, float globalScale,
            int expectedHp, int expectedDamage, int expectedCount, string context)
        {
            int originalHealth = original.health, originalDamage = original.damage;
            float originalArmor = original.armor, originalInterval = original.interval, originalSpeed = original.speed;
            var catalog = new[] { original };
            for (int compile = 0; compile < 2; compile++)
            {
                Battle2D battle = Compile(wave, catalog, globalScale);
                int count = 0;
                foreach (Unit2D unit in battle.Units)
                {
                    if (unit.Side != BattleSide.Enemy) continue;
                    Check(unit.MaxHp == expectedHp && unit.Hp == expectedHp && unit.Damage == expectedDamage,
                        context + ": 2D spawn panel mismatch or repeated compilation compounded a multiplier");
                    CheckUnscaledCombatTraits(unit, original); count++;
                }
                Check(count == expectedCount, context + ": unexpected 2D spawn count");
            }

            var queen = new CardSpec { id = "growth_test_queen", type = CardType.Princess, faction = "void",
                health = 1000000, damage = 0, range = .01f, interval = 1000f };
            var stage = new StageSpec { startingHand = 0, pool = new List<CardSpec> { queen } };
            stage.waves.Add(wave);
            if (globalScale != 1f) stage.rules.Add(new StageRule(RuleType.EnemyScale, globalScale.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            var legacy = new BattleSim(stage); legacy.RegisterEnemies(catalog);
            Check(legacy.Place(queen.id, new GridPos(2, 2)) && legacy.Phase == BattlePhase.Battle,
                context + ": legacy state machine failed to begin the wave");
            legacy.Advance(8);
            Check(legacy.Enemies.Count == expectedCount, context + ": legacy roster count differs from 2D");
            foreach (EnemyUnit enemy in legacy.Enemies)
            {
                Check(enemy.MaxHealth == expectedHp && enemy.Spec.health == expectedHp && enemy.Spec.damage == expectedDamage,
                    context + ": legacy pending clone and 2D spawn disagree");
                Check(enemy.Spec.armor == originalArmor && enemy.Spec.interval == originalInterval && enemy.Spec.speed == originalSpeed,
                    context + ": legacy scaling changed armor, interval or speed");
            }
            Check(original.health == originalHealth && original.damage == originalDamage && original.armor == originalArmor &&
                original.interval == originalInterval && original.speed == originalSpeed,
                context + ": base enemy catalog was mutated");
        }

        private static void CheckUnscaledCombatTraits(Unit2D unit, EnemySpec original)
        {
            Check(unit.DamageReduction == Math.Max(0, (int)Math.Round(original.armor)) &&
                Math.Abs(unit.Interval - Math.Max(.1f, original.interval)) < .00001f &&
                Math.Abs(unit.Speed - Math.Max(.2f, original.speed)) < .00001f &&
                Math.Abs(unit.Data.CleaveRadius - original.cleaveRadius) < .00001f &&
                Math.Abs(unit.Data.CleaveDamageMultiplier - original.cleaveDamageMultiplier) < .00001f &&
                unit.Data.CleaveMaxTargets == original.cleaveMaxTargets,
                "HP/attack growth must leave armor, attack cadence, movement and cleave geometry/fraction alone");
        }

        private static void CheckInvalidAdventureMultipliers(StageSpec template)
        {
            var setup = template.initialSetup;
            var loadout = new Adventure18Loadout
            {
                faction = template.faction, princess = setup.placements[0].cardId,
                troop = setup.placements[1].cardId, hand = (string[])setup.hand.Clone(), deck = template.deck.ToArray()
            };
            foreach (bool damage in new[] { false, true })
                foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                {
                    var config = new Adventure18Config { loadouts = new[] { loadout }, waves = template.waves.ToArray() };
                    WaveSpec source = config.waves[0];
                    var bad = new WaveSpec { clearGold = 0, roster = source.roster,
                        healthScale = damage ? 1f : invalid, damageScale = damage ? invalid : 1f };
                    config.waves[0] = bad;
                    bool rejected = false;
                    try { Adventure18Factory.CreateStage(config, template, template.faction, template.seed); }
                    catch (ArgumentException) { rejected = true; }
                    Check(rejected, "mode configuration must reject a nonpositive or nonfinite " + (damage ? "attack" : "HP") + " multiplier");
                }
        }
    }
}
