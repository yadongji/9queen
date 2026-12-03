using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public sealed class Adventure18Year
    {
        public int year, initialOrdinaryHand, initialTroops, ordinaryHandAfterPrep;
        public int startingGold, combatStartingGold, endingGold, income, spending, healingActions;
        public int totalGoldSpent, totalGoldEarned, upkeepPaid, upkeepSkipped, totalUpkeepSkipped, goldenPrincesses;
        public int princessLevel, princessHp, princessMaxHp, actualTroops, actualTroopsAfterSettlement, frontlineStarted, frontlineDeaths, friendlyDeaths;
        public int enemies, enemyKills, ticks, totalEvents, peakFrameEvents, peakEntities, activeFriendlyStart, reservesStart;
        public int inscriptions, totalLibraryProcs, libraryProcs, totalSpellsCast, chainStacks, spellsReleased, golemStartingShield;
        public int princessInscriptions, djinnInscriptions, totalInscriptions, djinnCamps, temporaryGenerated, deconstructionPlays;
        public int princessSpellsReleased, djinnSpellsReleased, djinnInscriptionCasters;
        public int boneCampCount, beaconCount, beaconMaxLevel;
        public double beaconAttacksPerSecondStart, beaconAttacksPerSecondEnd;
        public float princessMaxX;
        public bool victory, timeout;
        public string phase = "", diagnostics = "", formationCounts = "", formationCountsAfterSettlement = "";
        public List<string> preparation = new List<string>();
        public List<string> remainingEnemies = new List<string>();
    }

    public sealed class Adventure18Run
    {
        public string faction = "", strategy = "", stage = "";
        public uint seed;
        public int completedYears, downYear;
        public bool fullVictory, timeout;
        public List<Adventure18Year> years = new List<Adventure18Year>();
    }

    public sealed class Adventure18SurvivalPoint
    {
        public int year, reached, passed, seeds;
        public double reachedRate, survivalRate, conditionalPassRate;
    }

    public sealed class Adventure18Comparison
    {
        public string faction = "", strategy = "";
        public int seeds, fullWins, failures, timeouts, attemptedWaves, princessDeaths;
        public double fullWinRate, averageCompletedYears, allAttemptedWavePrincessSurvival;
        public double? averageDownYear;
        public List<Adventure18SurvivalPoint> survival = new List<Adventure18SurvivalPoint>();
        public List<Adventure18Run> runs = new List<Adventure18Run>();
    }

    public sealed class Adventure18Report
    {
        public string schema = "9queen-adventure18-probe-v2-tower-resonance";
        public string protocol = "Real BattleSession, 18 years, three factions, paired seeds; Hold throughout vs Advance while HP>=30%, otherwise Retreat. No retries, hidden stat/coordinate edits or reward rerolls. Event counts are consumed once by index then cleared per frame.";
        public string buildPolicy = "Void/Greed policy unchanged: take legal princess upgrades; establish faction tower, growth engine and ranged troops; prefer same-card upgrades and orthogonal adjacency. Tower additionally prioritizes its first Djinn, reserves a princess neighbor, and deconstructs unenchanted redundant/non-core camps while preserving the only front/tower/library/wall/Djinn. All temporary cards, including three from deconstruction, are inscribed onto the main princess before the next ordinary action. Reward candidates use hypothetical board legality independently of hand membership and Build/Reward phase; actual card plays still go through BattleSession. Sell unusable ordinary cards only; no hand/reward rerolls. Reward chooses one hand card and discards two, with no extra draw.";
        public string representativePolicy = "Fixed representative seed, Engage strategy, one sample per faction; all 18 CSV rows are emitted, but years after defeat are NotReached with blank metrics.";
        public string performanceConvention = "Campaign telemetry is not a 0B benchmark: preparation, logging, snapshots and report creation allocate. The separate late-wave core fixture supplies the hot-path allocation proof.";
        public bool allowHealing;
        public uint representativeSeed;
        public int seedsPerGroup, years = 18;
        public uint[] pairedSeeds = Array.Empty<uint>();
        public List<Adventure18Run> representatives = new List<Adventure18Run>();
        public List<Adventure18Comparison> comparisons = new List<Adventure18Comparison>();
    }

    public static class NinequeenAdventure18Probe
    {
        private const int Years = 18, MaxTicks = 9000;

        public static Adventure18Report Run(StageSpec[] stages, EnemySpec[] enemies, int seeds,
            uint representativeSeed, bool allowHealing = false)
        {
            if (stages == null || stages.Length != 3 || seeds < 1) throw new ArgumentException("Expected three Adventure stages and positive seed count.");
            var report = new Adventure18Report { seedsPerGroup = seeds, representativeSeed = representativeSeed,
                allowHealing = allowHealing, pairedSeeds = new uint[seeds] };
            for (int i = 0; i < seeds; i++) report.pairedSeeds[i] = unchecked(representativeSeed + (uint)(i * 7919));
            foreach (StageSpec stage in stages)
            {
                if (stage.waves.Count != Years) throw new InvalidOperationException("Adventure must contain exactly 18 years.");
                var hold = new Adventure18Comparison { faction = stage.faction, strategy = "Hold", seeds = seeds };
                var engage = new Adventure18Comparison { faction = stage.faction, strategy = "Engage", seeds = seeds };
                foreach (uint seed in report.pairedSeeds)
                {
                    Add(hold, Campaign(stage, enemies, seed, false, allowHealing));
                    Add(engage, Campaign(stage, enemies, seed, true, allowHealing));
                }
                Finish(hold); Finish(engage);
                report.comparisons.Add(hold); report.comparisons.Add(engage);
                // Fixed a priori representative; reuse the already simulated seed rather than rerolling a survivor.
                report.representatives.Add(engage.runs[0]);
                Console.WriteLine(stage.faction + ": Y6 " + hold.survival[5].passed + "/" + seeds + " vs " + engage.survival[5].passed +
                    "/" + seeds + "; Y12 " + hold.survival[11].passed + "/" + seeds + " vs " + engage.survival[11].passed +
                    "/" + seeds + "; Y18 " + hold.fullWins + "/" + seeds + " vs " + engage.fullWins + "/" + seeds);
            }
            return report;
        }

        private static StageSpec Copy(StageSpec source, uint seed)
        {
            var copy = new StageSpec();
            foreach (FieldInfo field in typeof(StageSpec).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object value = field.GetValue(source);
                if (value is IList list && field.FieldType.IsGenericType)
                {
                    var cloned = (IList)Activator.CreateInstance(field.FieldType);
                    foreach (object item in list) cloned.Add(item);
                    value = cloned;
                }
                else if (value is Array array) value = array.Clone();
                field.SetValue(copy, value);
            }
            copy.seed = seed;
            return copy;
        }

        private static Adventure18Run Campaign(StageSpec source, EnemySpec[] enemies, uint seed, bool engage, bool allowHealing)
        {
            StageSpec stage = Copy(source, seed);
            var session = new BattleSession(stage, enemies, stage.battlefield);
            var run = new Adventure18Run { stage = stage.id, faction = stage.faction, strategy = engage ? "Engage" : "Hold", seed = seed };
            ValidateInitialState(session);
            for (int year = 1; year <= Years && !session.Finished; year++)
            {
                BattleSim build = session.Build;
                var row = new Adventure18Year { year = year, startingGold = build.Gold,
                    initialOrdinaryHand = build.NonTemporaryHandCount, initialTroops = TroopCount(build) };
                int earnedBefore = build.TotalGoldEarned, spentBefore = build.TotalGoldSpent;
                Prepare(session, row, allowHealing);
                if (!session.InCombat && build.Phase == BattlePhase.Build) session.ForceStart();
                if (!session.InCombat) throw new InvalidOperationException("Adventure preparation failed at " + stage.faction + " Y" + year + ": " + build.Status);
                Battle2D battle = session.Combat;
                GridCell hero = build.Grid.At(build.Grid.PrincessPos);
                row.combatStartingGold = build.Gold;
                row.ordinaryHandAfterPrep = build.NonTemporaryHandCount;
                row.princessLevel = hero.level; row.princessMaxX = battle.Princess.X;
                row.actualTroops = TroopCount(build);
                row.frontlineStarted = TroopCount(build, FrontCard(stage.faction));
                row.inscriptions = hero.inscribedSpells.Count;
                row.princessInscriptions = row.inscriptions;
                row.temporaryGenerated = build.TemporarySpellsGeneratedThisYear;
                foreach (GridCell cell in build.Grid.AllCells())
                {
                    row.totalInscriptions += cell.inscribedSpells.Count;
                    if (cell.Card?.id == "djinn_attendant") { row.djinnCamps++; row.djinnInscriptions += cell.inscribedSpells.Count; }
                }
                row.totalLibraryProcs = build.TotalLibraryProcs; row.libraryProcs = build.LastLibraryProcs;
                row.totalSpellsCast = build.TotalSpellsCast;
                row.chainStacks = ChainStacks(build);
                row.upkeepPaid = build.LastUpkeepPaid; row.upkeepSkipped = build.LastUpkeepSkipped;
                row.totalUpkeepSkipped = build.TotalUpkeepSkipped; row.totalGoldSpent = build.TotalGoldSpent;
                row.goldenPrincesses = build.GoldenPrincessCount;
                ArmyStrengthSummary strength = battle.ArmyStrength;
                row.enemies = strength.EnemyActiveUnits + strength.EnemyPendingUnits;
                row.activeFriendlyStart = strength.FriendlyActiveUnits; row.reservesStart = strength.FriendlyReserveUnits;
                ReadFormation(build, row);
                row.beaconAttacksPerSecondStart = BeaconRate(battle, row);
                int shield = int.MaxValue;
                foreach (Unit2D unit in battle.Units)
                    if (unit.CardId == "mithril_golem" && unit.Alive) shield = Math.Min(shield, unit.Shield);
                row.golemStartingShield = shield == int.MaxValue ? 0 : shield;
                int frontDeaths = 0;
                battle.OnFriendlyUnitDied += unit => { if (unit.CardId == FrontCard(stage.faction)) frontDeaths++; };
                ConsumeFrame(battle, row);
                while (session.InCombat && battle.TickCount < MaxTicks)
                {
                    PrincessCommand command = !engage ? PrincessCommand.Hold : battle.Princess.Hp < battle.Princess.MaxHp * .30f
                        ? PrincessCommand.Retreat : PrincessCommand.Advance;
                    if (battle.Command != command) session.SetPrincessCommand(command);
                    session.Step();
                    row.princessMaxX = Math.Max(row.princessMaxX, battle.Princess.X);
                    ConsumeFrame(battle, row);
                }
                row.victory = battle.IsOver && battle.Victory; row.timeout = !battle.IsOver;
                row.ticks = battle.TickCount; row.enemyKills = battle.EnemyDeaths;
                row.princessSpellsReleased = battle.PrincessInscribedSpellsReleased;
                row.djinnSpellsReleased = battle.DjinnInscribedSpellsReleased;
                row.djinnInscriptionCasters = battle.DjinnInscriptionCasterCount;
                if (row.spellsReleased != row.princessSpellsReleased + row.djinnSpellsReleased)
                    throw new InvalidOperationException("Adventure spell events and caster diagnostics disagree.");
                row.princessHp = battle.Princess.Hp; row.princessMaxHp = battle.Princess.MaxHp;
                row.frontlineDeaths = frontDeaths; row.friendlyDeaths = battle.FriendlyDeaths;
                row.beaconAttacksPerSecondEnd = BeaconRate(battle, null);
                row.endingGold = build.Gold; row.income = build.TotalGoldEarned - earnedBefore;
                row.spending = build.TotalGoldSpent - spentBefore;
                row.totalGoldEarned = build.TotalGoldEarned;
                row.actualTroopsAfterSettlement = TroopCount(build);
                row.formationCountsAfterSettlement = FormationSummary(build);
                row.phase = build.Phase.ToString();
                if (row.startingGold + row.income - row.spending != row.endingGold) throw new InvalidOperationException("Adventure economy failed to reconcile.");
                if (build.TotalSpellsCast != row.totalSpellsCast) throw new InvalidOperationException("Automatic spells changed manual spell counter.");
                if (!row.victory)
                    foreach (Unit2D unit in battle.Units)
                        if (unit.Alive && unit.Side == BattleSide.Enemy) row.remainingEnemies.Add(unit.CardId + ":" + unit.Hp);
                if (row.timeout) row.diagnostics = battle.Diagnostics();
                run.years.Add(row); run.timeout |= row.timeout;
                if (!row.victory) { run.downYear = year; break; }
                run.completedYears++;
            }
            run.fullVictory = run.completedYears == Years;
            return run;
        }

        private static void ValidateInitialState(BattleSession session)
        {
            BattleSim build = session.Build;
            if (!build.Grid.HasPrincess || build.Grid.PrincessPos != new GridPos(2, 2) || build.NonTemporaryHandCount != 4 ||
                TroopCount(build) != 5 || build.Gold != 20 || build.CurrentWaveIndex != 0)
                throw new InvalidOperationException("Adventure must start with a deployed central princess, five soldiers, four ordinary cards and 20G.");
            foreach (GridCell cell in build.Grid.AllCells()) if (cell.Occupied && cell.level != 1)
                throw new InvalidOperationException("Adventure initial units must be Lv1.");
        }

        private static void ConsumeFrame(Battle2D battle, Adventure18Year row)
        {
            IReadOnlyList<BattleEvent> frame = battle.Events;
            row.totalEvents += frame.Count; row.peakFrameEvents = Math.Max(row.peakFrameEvents, frame.Count);
            for (int i = 0; i < frame.Count; i++) if (frame[i].Kind == "TowerSpellCast") row.spellsReleased++;
            ArmyStrengthSummary strength = battle.ArmyStrength;
            row.peakEntities = Math.Max(row.peakEntities, strength.FriendlyActiveUnits + strength.EnemyActiveUnits + 1);
            battle.ClearEvents();
        }

        private static int TroopCount(BattleSim build, string cardId = null)
        {
            int total = 0;
            foreach (GridCell cell in build.Grid.AllCells())
                if (cell.Card?.type == CardType.Troop && (cardId == null || cell.Card.id == cardId)) total += build.ActualUnitCount(cell.Pos);
            return total;
        }
        private static string FrontCard(string faction) => faction == "void" ? "ash_squire" : faction == "greed" ? "gold_club_oni" : "mithril_golem";
        private static int ChainStacks(BattleSim build)
        {
            int total = 0;
            foreach (GridCell cell in build.Grid.AllCells()) total += build.ChainCount(cell);
            return total;
        }
        private static void ReadFormation(BattleSim build, Adventure18Year row)
        {
            foreach (GridCell cell in build.Grid.AllCells())
                if (cell.Card?.id == "bone_camp") row.boneCampCount++;
            row.formationCounts = FormationSummary(build);
        }
        private static string FormationSummary(BattleSim build)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (GridCell cell in build.Grid.AllCells())
            {
                if (cell.Card?.type != CardType.Troop) continue;
                counts.TryGetValue(cell.Card.id, out int n); counts[cell.Card.id] = n + build.ActualUnitCount(cell.Pos);
            }
            var text = new StringBuilder();
            foreach (var pair in counts) { if (text.Length > 0) text.Append(';'); text.Append(pair.Key).Append('=').Append(pair.Value); }
            return text.ToString();
        }
        private static double BeaconRate(Battle2D battle, Adventure18Year row)
        {
            double max = 0;
            foreach (TowerEmitter tower in battle.Towers)
            {
                if (tower.CardId != "wraith_beacon") continue;
                // Offscreen emitters deliberately are not actors in battle.Units.
                Unit2D source = tower.Source ?? throw new InvalidOperationException("Beacon emitter has no compiled source.");
                ref UnitState unit = ref source.Data;
                // Wraith Beacon's locked configuration has no gold-based rate term.
                double rate = unit.AttackRate * (1 + unit.TemporarySpeedFraction + unit.ManaFraction) +
                    unit.Card.attackSpeedPerFriendlyDeath * battle.FriendlyDeaths;
                max = Math.Max(max, Math.Max(.1, rate) / Math.Max(.1, tower.Interval));
                if (row != null) { row.beaconCount++; row.beaconMaxLevel = Math.Max(row.beaconMaxLevel, unit.Level); }
            }
            return max;
        }

        private static void Prepare(BattleSession session, Adventure18Year row, bool allowHealing)
        {
            BattleSim build = session.Build;
            if (build.Phase == BattlePhase.Reward)
            {
                int best = 0, priority = int.MinValue;
                for (int i = 0; i < build.RewardChoices.Count; i++)
                {
                    int score = Priority(build.RewardChoices[i], build);
                    if (score > priority) { best = i; priority = score; }
                }
                row.preparation.Add("Reward:" + build.RewardChoices[best].id);
                if (session.ChooseReward(best) != ActionResult.Ok) throw new InvalidOperationException("Adventure reward selection failed.");
            }
            int expansionGuard = 0;
            while (build.Phase == BattlePhase.Expand)
            {
                if (++expansionGuard > 16) throw new InvalidOperationException("Adventure expansion stalled.");
                GridPos? chosen = null; int distance = int.MaxValue;
                foreach (GridCell cell in build.Grid.AllCells())
                    if (build.Grid.CanUnlock(cell.Pos))
                    {
                        int value = Math.Abs(cell.Pos.X - 2) + Math.Abs(cell.Pos.Y - 2);
                        if (value < distance) { distance = value; chosen = cell.Pos; }
                    }
                if (!chosen.HasValue || !build.Expand(chosen.Value)) throw new InvalidOperationException("Adventure expansion failed.");
                row.preparation.Add("Expand:" + chosen.Value);
            }
            if (allowHealing && build.Phase == BattlePhase.Build && build.PrincessHealth < build.PrincessMaxHealth * .7f && build.Gold >= build.StageConfig.refitCost)
            {
                if (build.RefitHealPrincess() == ActionResult.Ok) { row.healingActions++; row.preparation.Add("Heal:" + build.StageConfig.refitCost); }
            }
            // Every free inscription is placed before ordinary cards can trigger battle.
            int guard = 0;
            while (build.Phase == BattlePhase.Build)
            {
                int temporary = -1;
                for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].isTemporarySpell) { temporary = i; break; }
                if (temporary < 0) break;
                if (++guard > 100) throw new InvalidOperationException("Adventure inscriptions stalled.");
                string id = build.Hand[temporary].id;
                if (session.PlayHand(temporary, build.Grid.PrincessPos) != ActionResult.Ok) throw new InvalidOperationException("Adventure inscription failed.");
                row.preparation.Add("Inscribe:" + id);
            }
            guard = 0;
            while (build.Phase == BattlePhase.Build && build.NonTemporaryHandCount > build.HandKeepLimit)
            {
                if (++guard > 200) throw new InvalidOperationException("Adventure legal play loop stalled.");
                if (NinequeenTowerResonanceBotPolicy.IsTower(build)) InscribeTowerTemporary(session, row);
                if (build.Phase != BattlePhase.Build) break;
                int selected = -1, priority = int.MinValue; GridPos? target = null;
                for (int i = 0; i < build.Hand.Count; i++)
                {
                    CardSpec card = build.Hand[i];
                    if (card.isTemporarySpell || !TryTarget(card, build, out GridPos? candidate)) continue;
                    int score = Priority(card, build);
                    if (score > priority) { priority = score; selected = i; target = candidate; }
                }
                if (selected >= 0)
                {
                    string id = build.Hand[selected].id;
                    ActionResult result = session.PlayHand(selected, target);
                    if (result != ActionResult.Ok) throw new InvalidOperationException("Adventure bot legal play failed: " + id + " " + result);
                    row.preparation.Add("Play:" + id + (target.HasValue ? "@" + target.Value : ""));
                    if (id == "arcane_deconstruct") { row.deconstructionPlays++; InscribeTowerTemporary(session, row); }
                    continue;
                }
                int sell = -1;
                for (int i = 0; i < build.Hand.Count; i++)
                    if (!build.Hand[i].isTemporarySpell && (build.Hand[i].type != CardType.Princess || build.Hand[i].allowPrincessStacking)) { sell = i; break; }
                if (sell < 0) break; // no supported card; ForceStart is the normal rules-layer fallback.
                string sold = build.Hand[sell].id;
                if (session.Sell(sell) != ActionResult.Ok) throw new InvalidOperationException("Adventure unusable-card sale failed.");
                row.preparation.Add("Sell:" + sold);
            }
        }

        private static int Priority(CardSpec card, BattleSim build)
        {
            if (!TryTarget(card, build, out GridPos? ignored)) return -10000;
            bool present = false, stackable = false;
            foreach (GridCell cell in build.Grid.AllCells()) if (cell.Card?.id == card.id) { present = true; stackable |= build.Grid.CanStack(cell.Pos, card); }
            if (card.type == CardType.Princess) return 1200;
            if (NinequeenTowerResonanceBotPolicy.IsTower(build))
            {
                if (card.id == "djinn_attendant") return present ? stackable ? 940 : 670 : 1120;
                if (card.effect == "arcane_deconstruct") return 1080;
            }
            if (card.id == "wraith_beacon" || card.id == "daikokuten_bell" || card.id == "titan_thunder_tower") return present ? stackable ? 790 : 550 : 1150;
            if (card.id == "bone_camp" || card.id == "golden_offering_box" || card.id == "arcane_library") return present ? stackable ? 960 : 560 : 1100;
            if (card.id == "golden_shrine" || card.id == "knowledge_wall") return present ? stackable ? 900 : 540 : 1030;
            if (card.id == "ghost_crossbow" || card.id == "curse_gold_miko" || card.id == "tower_archmage") return present ? stackable ? 850 : 650 : 1050;
            if (card.effect == "gold_splash" || card.effect == "tower_chain" || card.effect == "holy_prayer") return 1000;
            if (card.effect == "cross_banner") return 990;
            if (card.effect == "recruit") return 970;
            if (card.type == CardType.Enchantment) return 930;
            if (card.type == CardType.Troop) return stackable ? 880 : 820;
            return 100;
        }

        private static bool TryTarget(CardSpec card, BattleSim build, out GridPos? target)
        {
            target = null;
            if (card.type == CardType.Princess)
            {
                if (!build.Grid.CanStack(build.Grid.PrincessPos, card)) return false;
                target = build.Grid.PrincessPos; return true;
            }
            if (card.isTemporarySpell || card.effect == "holy_prayer") { target = build.Grid.PrincessPos; return true; }
            if (card.effect == "arcane_deconstruct")
            {
                target = NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build);
                return target.HasValue;
            }
            if (card.effect == "recruit") return build.DrawPileCount + build.DiscardPileCount > 0;
            if (card.effect == "gold_splash") { target = build.Grid.PrincessPos; return build.Gold >= card.cost; }
            if (card.effect == "pawn") return false; // Preserve the engine rather than intentionally demolishing useful cells.
            if (card.type == CardType.Enchantment || card.effect == "tower_chain")
            {
                int best = -1;
                foreach (GridCell cell in build.Grid.AllCells())
                    if (cell.Card?.type == CardType.Troop)
                    {
                        int score = build.ActualUnitCount(cell.Pos) * 10 + (cell.Card.id == FrontCard(build.StageConfig.faction) ? 1 : 0);
                        if (score > best) { best = score; target = cell.Pos; }
                    }
                if (!target.HasValue && card.effect == "tower_chain" && build.StageConfig.faction == "tower") target = build.Grid.PrincessPos;
                return target.HasValue;
            }
            if (card.effect == "cross_banner")
            {
                int best = 0;
                foreach (GridCell center in build.Grid.AllCells())
                {
                    if (!build.Grid.IsUnlocked(center.Pos)) continue;
                    int score = 0;
                    foreach (GridCell cell in build.Grid.AllCells())
                        if ((cell.Card?.type == CardType.Troop || cell.Card?.type == CardType.Tower) &&
                            Math.Abs(center.Pos.X - cell.Pos.X) + Math.Abs(center.Pos.Y - cell.Pos.Y) <= 1)
                            score += cell.Card.type == CardType.Troop ? build.ActualUnitCount(cell.Pos) : 1;
                    if (score > best) { best = score; target = center.Pos; }
                }
                return target.HasValue;
            }
            if (card.type != CardType.Troop && card.type != CardType.Tower && card.type != CardType.Building) return false;
            foreach (GridCell cell in build.Grid.AllCells()) if (build.Grid.CanStack(cell.Pos, card)) { target = cell.Pos; return true; }
            GridPos preferred = Preferred(card.id);
            int bestScore = int.MinValue;
            foreach (GridCell cell in build.Grid.AllCells())
            {
                // A reward is not in hand yet and Reward is not Build. Score its
                // hypothetical board placement here; PlayHand validates the real action later.
                if (cell.Occupied || !build.Grid.CanPlace(cell.Pos, card, out string reason)) continue;
                if (NinequeenTowerResonanceBotPolicy.ReservePrincessNeighbor(card, build, cell.Pos)) continue;
                int score = -10 * (Math.Abs(cell.Pos.X - preferred.X) + Math.Abs(cell.Pos.Y - preferred.Y));
                score += NinequeenTowerResonanceBotPolicy.PlacementBonus(card, build, cell.Pos);
                foreach (GridPos neighborPos in build.Grid.Neighbors(cell.Pos))
                {
                    GridCell neighbor = build.Grid.At(neighborPos);
                    if (card.effect == "expand_squad" && neighbor.Card?.type == CardType.Troop) score += 35;
                    if (card.effect == "upkeep_growth" || card.effect == "knowledge_wall")
                    {
                        if (neighbor.Card?.type == CardType.Princess) score += 45;
                        if (neighbor.Card?.type == CardType.Troop) score += 25;
                    }
                    if (card.effect == "arcane_library" && neighbor.Card?.type == CardType.Princess) score += 70;
                    if (card.type == CardType.Troop && (neighbor.Card?.effect == "expand_squad" || neighbor.Card?.effect == "upkeep_growth" || neighbor.Card?.effect == "knowledge_wall")) score += 35;
                }
                if (score > bestScore) { bestScore = score; target = cell.Pos; }
            }
            return target.HasValue;
        }

        private static GridPos Preferred(string id)
        {
            switch (id)
            {
                case "bone_camp": return new GridPos(1, 1);
                case "wraith_beacon": return new GridPos(3, 3);
                case "ghost_crossbow": return new GridPos(1, 2);
                case "bone_lancer": return new GridPos(3, 2);
                case "golden_offering_box": case "knowledge_wall": return new GridPos(1, 2);
                case "golden_shrine": return new GridPos(3, 3);
                case "daikokuten_bell": return new GridPos(3, 1);
                case "curse_gold_miko": case "alms_shikigami": return new GridPos(1, id == "curse_gold_miko" ? 1 : 3);
                case "arcane_library": return new GridPos(3, 2);
                case "titan_thunder_tower": return new GridPos(3, 1);
                case "tower_archmage": return new GridPos(1, 1);
                case "djinn_attendant": return new GridPos(1, 3);
                default: return new GridPos(2, 3);
            }
        }

        private static void InscribeTowerTemporary(BattleSession session, Adventure18Year row)
        {
            int guard = 0;
            while (session.Build.Phase == BattlePhase.Build)
            {
                int index = -1;
                for (int i = 0; i < session.Build.Hand.Count; i++)
                    if (session.Build.Hand[i].isTemporarySpell) { index = i; break; }
                if (index < 0) return;
                string id = session.Build.Hand[index].id;
                if (++guard > 200 || session.PlayHand(index, session.Build.Grid.PrincessPos) != ActionResult.Ok)
                    throw new InvalidOperationException("Tower bot could not inscribe a generated spell.");
                row.preparation.Add("Inscribe:" + id);
            }
        }

        private static void Add(Adventure18Comparison group, Adventure18Run run)
        {
            group.runs.Add(run); group.attemptedWaves += run.years.Count;
            if (run.fullVictory) group.fullWins++; else group.failures++;
            if (run.timeout) group.timeouts++;
            foreach (Adventure18Year row in run.years) if (row.princessHp <= 0) group.princessDeaths++;
        }
        private static void Finish(Adventure18Comparison group)
        {
            double completed = 0, down = 0;
            foreach (Adventure18Run run in group.runs) { completed += run.completedYears; if (!run.fullVictory) down += run.downYear; }
            group.fullWinRate = (double)group.fullWins / group.seeds;
            group.averageCompletedYears = completed / group.seeds;
            group.averageDownYear = group.failures == 0 ? (double?)null : down / group.failures;
            group.allAttemptedWavePrincessSurvival = group.attemptedWaves == 0 ? 0 : 1 - (double)group.princessDeaths / group.attemptedWaves;
            for (int year = 1; year <= Years; year++)
            {
                var point = new Adventure18SurvivalPoint { year = year, seeds = group.seeds };
                foreach (Adventure18Run run in group.runs) { if (run.years.Count >= year) point.reached++; if (run.completedYears >= year) point.passed++; }
                point.reachedRate = (double)point.reached / group.seeds; point.survivalRate = (double)point.passed / group.seeds;
                point.conditionalPassRate = point.reached == 0 ? 0 : (double)point.passed / point.reached;
                group.survival.Add(point);
            }
        }
    }
}
