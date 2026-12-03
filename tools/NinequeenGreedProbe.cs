using System;
using System.Collections.Generic;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public sealed class GreedProbePlacement { public string card = ""; public int x; public int y; }
    public sealed class GreedProbeSurvivor { public string card = ""; public int hp, maxHp; public float x, y; }
    public sealed class GreedProbeYear
    {
        public int year, startingGold, saleIncome, pawnIncome, annualIncome, clearIncome, combatIncome, totalIncome;
        public int activeSpend, upkeepSpend, totalSpend, endingGold, upkeepSkipped, totalGoldSpent;
        public int goldenPlanned, goldenSpawned, goldenUnlocked, princessHp, princessMaxHp, princessLevel;
        public int initialTroops, frontlineStarted, frontlineDeaths, enemyCount, enemyKills, ticks;
        public int offscreenTowerShots, stunEvents, princessSweeps, goldenSweeps;
        public bool victory, timeout;
        public double enemyToTroopRatio;
        public float princessMaxXReached;
        public string finalPhase = "", diagnostics = "";
        public List<GreedProbeSurvivor> remainingEnemies = new List<GreedProbeSurvivor>();
    }
    public sealed class GreedProbeRun
    {
        public string stage = "", faction = "", strategy = "";
        public uint seed;
        public int firstGoldenUnlockYear, secondGoldenUnlockYear, firstGoldenSpawnYear, secondGoldenSpawnYear;
        public int completedYears, frontlineStarted, frontlineDeaths;
        public bool sixYearVictory, timeout;
        public List<GreedProbeYear> years = new List<GreedProbeYear>();
    }
    public sealed class GreedProbeComparison
    {
        public string stage = "", faction = "", strategy = "";
        public int seeds, firstYearWins, fullRunWins, timeouts, frontlineDeaths, frontlineStarted;
        public int firstYearFrontlineDeaths, firstYearFrontlineStarted;
        public double firstYearWinRate, sixYearWinRate, frontlineLossRate, firstYearFrontlineLossRate;
        public List<GreedProbeRun> runs = new List<GreedProbeRun>();
    }
    public sealed class GreedProbeReport
    {
        public string schema = "9queen-greed-probe-v1";
        public string simulation = "Real BattleSession, PlayHand, ChooseReward and one-cell Expand; no coordinate or health edits.";
        public string strategyDefinition = "Hold = Hold throughout; Engage = Advance while HP >=30%, otherwise Retreat. No Refit heal, manual combat movement or hidden buffs.";
        public string buildPolicy = "Start with the configured complete opening. Later choose and play gold_splash when affordable while preserving next upkeep; then upgrade shrine/box/oni or deploy bell; sell only when no beneficial legal play remains. No reward rerolls. Reward selection adds one to hand and sends two to discard through normal rules. Greed-princess reward copies may upgrade the one main princess through normal stacking; they receive the original generic reward score, without forced selection.";
        public string goldenMode = "Global cumulative unlocks using the best active shrine threshold; already unlocked copies return every year, even after shrine removal.";
        public string incomeConvention = "Year income includes that year's successful settlement income (10G), selling, combat gains and any pawn proceeds; first year starts at20G. Failure has no annual settlement income.";
        public string voidConvention = "Optional void proxy uses 2 lancer camps + 2 crossbow camps (20 soldiers), bone_camp and wraith_beacon (a second bone_camp in stages banning Tower). It is a separate faction reference, not identical troop composition to greed. Frontline = lancer for this proxy, oni for greed.";
        public string victoryInterpretation = "Empirical rates across the listed deterministic seeds and this specified bot policy, not universal player win probabilities. Seeds vary deck/reward/drop RNG; the fixed first-year formations and deterministic AI may produce no first-year outcome variance. Dead runs stop and are not reset or healed. Timeouts count as non-wins.";
        public uint representativeSeed;
        public int requestedYears, pairedSeedCount, maxTicksPerBattle;
        public int referenceInitialTroops;
        public double[] configuredPressureRatios;
        public uint[] seeds;
        public GreedProbeRun representative;
        public List<GreedProbeComparison> comparisons = new List<GreedProbeComparison>();
    }

    public static class NinequeenGreedProbe
    {
        private const int MaxBattleTicks = 9000;

        public static GreedProbeReport Run(StageSpec[] greedStages, EnemySpec[] enemies, GreedProbePlacement[] opening,
            int seedCount, uint representativeSeed, int requestedYears, bool includeVoid, int referenceInitialTroops = 20)
        {
            if (greedStages == null || greedStages.Length == 0 || seedCount < 1 || requestedYears < 1)
                throw new ArgumentException("The greed probe needs stages, years and at least one paired seed.");
            var report = new GreedProbeReport { representativeSeed = representativeSeed, requestedYears = requestedYears,
                pairedSeedCount = seedCount, maxTicksPerBattle = MaxBattleTicks, seeds = new uint[seedCount], referenceInitialTroops = referenceInitialTroops };
            for (int i = 0; i < seedCount; i++) report.seeds[i] = unchecked(representativeSeed + (uint)(i * 7919));
            report.representative = RunCampaign(greedStages[0], enemies, opening, representativeSeed, true, requestedYears);
            foreach (StageSpec stage in greedStages)
            {
                Compare(stage, opening);
                if (includeVoid) Compare(VoidStage(stage), VoidOpening(stage));
            }
            return report;

            void Compare(StageSpec stage, GreedProbePlacement[] positions)
            {
                var hold = new GreedProbeComparison { stage = stage.id, faction = stage.faction, strategy = "Hold", seeds = seedCount };
                var engage = new GreedProbeComparison { stage = stage.id, faction = stage.faction, strategy = "Engage", seeds = seedCount };
                for (int i = 0; i < seedCount; i++)
                {
                    // Matched seeds share the same deck, initial board and waves. Only princess commands differ.
                    Add(hold, RunCampaign(stage, enemies, positions, report.seeds[i], false, requestedYears));
                    Add(engage, RunCampaign(stage, enemies, positions, report.seeds[i], true, requestedYears));
                    if (hold.runs[i].years[0].initialTroops != referenceInitialTroops || engage.runs[i].years[0].initialTroops != referenceInitialTroops)
                        throw new InvalidOperationException("The controlled first-year sample must use the configured initial troop count.");
                }
                Finish(hold); Finish(engage); report.comparisons.Add(hold); report.comparisons.Add(engage);
                Console.WriteLine(stage.id + " / " + stage.faction + ": first-year Hold " + hold.firstYearWins + "/" + seedCount +
                    ", Engage " + engage.firstYearWins + "/" + seedCount + "; full " + hold.fullRunWins + "/" + engage.fullRunWins);
            }
        }

        private static void Add(GreedProbeComparison group, GreedProbeRun run)
        {
            group.runs.Add(run);
            if (run.years.Count > 0 && run.years[0].victory) group.firstYearWins++;
            if (run.years.Count > 0)
            {
                group.firstYearFrontlineDeaths += run.years[0].frontlineDeaths;
                group.firstYearFrontlineStarted += run.years[0].frontlineStarted;
            }
            if (run.sixYearVictory) group.fullRunWins++;
            if (run.timeout) group.timeouts++;
            group.frontlineDeaths += run.frontlineDeaths;
            group.frontlineStarted += run.frontlineStarted;
        }
        private static void Finish(GreedProbeComparison group)
        {
            group.firstYearWinRate = (double)group.firstYearWins / group.seeds;
            group.sixYearWinRate = (double)group.fullRunWins / group.seeds;
            group.frontlineLossRate = group.frontlineStarted == 0 ? 0 : (double)group.frontlineDeaths / group.frontlineStarted;
            group.firstYearFrontlineLossRate = group.firstYearFrontlineStarted == 0 ? 0 :
                (double)group.firstYearFrontlineDeaths / group.firstYearFrontlineStarted;
        }

        private static StageSpec CopyStage(StageSpec source, uint seed)
        {
            var s = new StageSpec { id = source.id, title = source.title, faction = source.faction, seed = seed,
                startGold = source.startGold, annualGoldIncome = source.annualGoldIncome, startingHand = source.startingHand,
                drawPerWave = source.drawPerWave, expandEvery = source.expandEvery, handKeepLimit = source.handKeepLimit,
                wellSellGold = source.wellSellGold, rerollBaseCost = source.rerollBaseCost, rerollStepCost = source.rerollStepCost,
                refitCost = source.refitCost, refitHealFraction = source.refitHealFraction, battlefield = source.battlefield,
                bossId = source.bossId, brief = source.brief, intro = source.intro, outro = source.outro };
            s.pool.AddRange(source.pool); s.deck.AddRange(source.deck); s.cardCatalog.AddRange(source.cardCatalog);
            s.factions.AddRange(source.factions); s.rules.AddRange(source.rules); s.waves.AddRange(source.waves);
            return s;
        }

        private static GreedProbeRun RunCampaign(StageSpec source, EnemySpec[] enemies, GreedProbePlacement[] opening,
            uint seed, bool engage, int years)
        {
            StageSpec stage = CopyStage(source, seed);
            var session = new BattleSession(stage, enemies, stage.battlefield);
            var run = new GreedProbeRun { stage = stage.id, faction = stage.faction, seed = seed, strategy = engage ? "Engage" : "Hold" };
            for (int year = 1; year <= years && !session.Finished; year++)
            {
                BattleSim build = session.Build;
                var row = new GreedProbeYear { year = year, startingGold = build.Gold };
                int earnedBefore = build.TotalGoldEarned, spentBefore = build.TotalGoldSpent;
                if (year == 1) PlaceOpening(session, opening);
                else Prepare(session, row);
                if (!session.InCombat && build.Phase == BattlePhase.Build) session.ForceStart();
                if (!session.InCombat) throw new InvalidOperationException("Probe cannot start year " + year + ": " + build.Status);
                Battle2D battle = session.Combat;
                row.upkeepSpend = build.LastUpkeepPaid; row.upkeepSkipped = build.UpkeepSkippedLastWave;
                row.goldenPlanned = battle.GoldenPrincessPlanned; row.goldenUnlocked = build.GoldenPrincessCount;
                row.princessLevel = build.Grid.At(build.Grid.PrincessPos).level;
                row.enemyCount = battle.ArmyStrength.EnemyPendingUnits + battle.ArmyStrength.EnemyActiveUnits;
                row.initialTroops = Troops(build, false); row.frontlineStarted = Troops(build, true);
                row.enemyToTroopRatio = row.initialTroops == 0 ? 0 : (double)row.enemyCount / row.initialTroops;
                row.princessMaxXReached = battle.Princess.X;
                int frontlineDeaths = 0;
                battle.OnFriendlyUnitDied += unit => { if (IsFront(unit.CardId, stage.faction)) frontlineDeaths++; };
                while (session.InCombat && battle.TickCount < MaxBattleTicks)
                {
                    PrincessCommand command = !engage ? PrincessCommand.Hold :
                        (battle.Princess.Hp < battle.Princess.MaxHp * .30f ? PrincessCommand.Retreat : PrincessCommand.Advance);
                    if (battle.Command != command) session.SetPrincessCommand(command);
                    session.Step();
                    row.princessMaxXReached = Math.Max(row.princessMaxXReached, battle.Princess.X);
                }
                row.timeout = !battle.IsOver; row.victory = battle.IsOver && battle.Victory;
                row.finalPhase = build.Phase.ToString(); row.ticks = battle.TickCount;
                row.frontlineDeaths = frontlineDeaths; row.enemyKills = battle.EnemyDeaths;
                row.goldenSpawned = battle.GoldenPrincessSpawned; row.combatIncome = battle.GoldEarned;
                foreach (BattleEvent e in battle.Events)
                {
                    if (e.Kind == "OffscreenTowerFired") row.offscreenTowerShots++;
                    if (e.Kind == "UnitStunned") row.stunEvents++;
                    if (e.Kind == "GoldSweep" && e.IsPrincess) row.princessSweeps++;
                    if (e.Kind == "GoldSweep" && e.IsGoldenPrincess) row.goldenSweeps++;
                }
                row.annualIncome = row.victory ? build.LastAnnualIncome : 0;
                row.clearIncome = row.victory ? stage.waves[year - 1].clearGold : 0;
                row.totalIncome = build.TotalGoldEarned - earnedBefore;
                row.totalSpend = build.TotalGoldSpent - spentBefore;
                row.activeSpend = row.totalSpend - row.upkeepSpend;
                row.endingGold = build.Gold; row.totalGoldSpent = build.TotalGoldSpent;
                row.princessHp = build.PrincessHealth; row.princessMaxHp = build.PrincessMaxHealth;
                if (!row.victory)
                    foreach (Unit2D unit in battle.Units)
                        if (unit.Side == BattleSide.Enemy && unit.Alive)
                            row.remainingEnemies.Add(new GreedProbeSurvivor { card = unit.CardId, hp = unit.Hp, maxHp = unit.MaxHp, x = unit.X, y = unit.Y });
                if (row.timeout) row.diagnostics = battle.Diagnostics();
                if (row.startingGold + row.totalIncome - row.totalSpend != row.endingGold)
                    throw new InvalidOperationException("Gold accounting failed in " + stage.id + " year " + year);
                if (row.saleIncome + row.pawnIncome + row.annualIncome + row.clearIncome + row.combatIncome != row.totalIncome)
                    throw new InvalidOperationException("Income sources do not reconcile in " + stage.id + " year " + year);
                if (row.goldenSpawned >= 1 && run.firstGoldenSpawnYear == 0) run.firstGoldenSpawnYear = year;
                if (row.goldenSpawned >= 2 && run.secondGoldenSpawnYear == 0) run.secondGoldenSpawnYear = year;
                run.years.Add(row); run.frontlineDeaths += row.frontlineDeaths; run.frontlineStarted += row.frontlineStarted;
                run.timeout |= row.timeout;
                if (!row.victory) break;
                run.completedYears++;
            }
            run.firstGoldenUnlockYear = session.Build.FirstGoldenPrincessYear;
            run.secondGoldenUnlockYear = session.Build.SecondGoldenPrincessYear;
            run.sixYearVictory = run.completedYears == years && session.Build.Phase == BattlePhase.Victory;
            return run;
        }

        private static int Troops(BattleSim build, bool frontlineOnly)
        {
            int result = 0;
            foreach (GridCell cell in build.Grid.AllCells())
                if (cell.Card?.type == CardType.Troop && (!frontlineOnly || IsFront(cell.Card.id, build.Stage.faction)))
                    result += build.ActualUnitCount(cell.Pos);
            return result;
        }
        private static bool IsFront(string id, string faction) => faction == "greed" ? id == "gold_club_oni" : id == "bone_lancer";
        private static int HandIndex(BattleSim build, string id)
        { for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].id == id) return i; return -1; }
        private static void PlaceOpening(BattleSession session, GreedProbePlacement[] positions)
        {
            foreach (GreedProbePlacement placement in positions)
            {
                int i = HandIndex(session.Build, placement.card);
                if (i < 0 || session.PlayHand(i, new GridPos(placement.x, placement.y)) != ActionResult.Ok)
                    throw new InvalidOperationException("Cannot play configured opening " + placement.card + ": " + session.Build.Status);
            }
        }

        private static void Prepare(BattleSession session, GreedProbeYear row)
        {
            BattleSim build = session.Build;
            if (build.Phase == BattlePhase.Reward)
            {
                int selected = 0, score = int.MinValue;
                for (int i = 0; i < build.RewardChoices.Count; i++)
                {
                    int candidate = Priority(build.RewardChoices[i], build);
                    if (candidate > score) { score = candidate; selected = i; }
                }
                if (session.ChooseReward(selected) != ActionResult.Ok) throw new InvalidOperationException("Reward selection failed.");
            }
            if (build.Phase == BattlePhase.Expand)
            {
                bool expanded = false;
                foreach (GridCell cell in build.Grid.AllCells())
                    if (build.Grid.CanUnlock(cell.Pos)) { expanded = build.Expand(cell.Pos); break; }
                if (!expanded) throw new InvalidOperationException("One-cell expansion failed.");
            }
            int guard = 0;
            while (build.Phase == BattlePhase.Build && build.Hand.Count > build.HandKeepLimit)
            {
                if (++guard > 80) throw new InvalidOperationException("Preparation cannot consume a card.");
                bool played = false;
                var order = new List<int>();
                for (int i = 0; i < build.Hand.Count; i++) order.Add(i);
                order.Sort((a, b) => { int d = Priority(build.Hand[b], build).CompareTo(Priority(build.Hand[a], build)); return d != 0 ? d : a.CompareTo(b); });
                foreach (int index in order)
                {
                    CardSpec card = build.Hand[index];
                    GridPos? target = Target(card, build);
                    if (!target.HasValue) continue;
                    int before = build.TotalGoldEarned;
                    if (session.PlayHand(index, target) != ActionResult.Ok) continue;
                    row.pawnIncome += build.TotalGoldEarned - before;
                    played = true; break;
                }
                if (played) continue;
                int sell = -1;
                for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].type != CardType.Princess) { sell = i; break; }
                int income = build.TotalGoldEarned;
                if (sell < 0 || session.Sell(sell) != ActionResult.Ok) throw new InvalidOperationException("Cannot sell an unusable card.");
                row.saleIncome += build.TotalGoldEarned - income;
            }
        }

        private static int Priority(CardSpec card, BattleSim build)
        {
            if (card.id == "gold_splash") return build.Gold >= 15 + UpkeepReserve(build) ? 100 : -20;
            if (card.id == "golden_shrine") return 90;
            if (card.id == "golden_offering_box") return 80;
            if (card.id == "gold_club_oni") return 70;
            if (card.id == "daikokuten_bell") return 60;
            if (card.type == CardType.Troop) return 50;
            if (card.type == CardType.Tower) return 40;
            if (card.id == "pawn") return -100;
            return 20;
        }
        private static int UpkeepReserve(BattleSim build)
        {
            int result = 0;
            foreach (GridCell cell in build.Grid.AllCells())
                if (cell.Card?.effect == "upkeep_growth" && cell.Card.upkeepCosts.Length > 0)
                    result += cell.Card.upkeepCosts[Math.Max(0, Math.Min(cell.Card.upkeepCosts.Length - 1, cell.level - 1))];
            return result;
        }
        private static GridPos? Target(CardSpec card, BattleSim build)
        {
            if (card.type == CardType.Princess)
                return card.allowPrincessStacking && build.Grid.CanStack(build.Grid.PrincessPos, card)
                    ? build.Grid.PrincessPos : (GridPos?)null;
            if (card.id == "pawn") return null; // Do not destroy useful engine pieces merely to consume a hand slot.
            if (card.id == "gold_splash")
            {
                if (build.Gold < card.cost + UpkeepReserve(build)) return null;
                foreach (GridCell cell in build.Grid.AllCells()) if (cell.Card?.id == "alms_shikigami") return cell.Pos;
                return build.Grid.PrincessPos;
            }
            if (card.type == CardType.Tome)
            {
                if (card.effect == "cross_banner") return new GridPos(2, 2);
                if (card.effect == "recruit") return build.Grid.PrincessPos;
                return null;
            }
            if (card.type == CardType.Enchantment)
                foreach (GridCell cell in build.Grid.AllCells()) if (cell.Card?.type == CardType.Troop) return cell.Pos;
            foreach (GridCell cell in build.Grid.AllCells()) if (build.Grid.CanStack(cell.Pos, card)) return cell.Pos;
            if (card.type != CardType.Troop && card.type != CardType.Tower && card.type != CardType.Building) return null;
            // Keep new firing camps inside the useful middle three rows until those slots are full.
            for (int row = 1; row <= 3; row++) for (int column = 1; column <= 3; column++)
            {
                var pos = new GridPos(column, row); string reason;
                if (build.CanPlace(card.id, pos, out reason)) return pos;
            }
            foreach (GridCell cell in build.Grid.AllCells())
                if (!cell.Occupied && build.CanPlace(card.id, cell.Pos, out string reason)) return cell.Pos;
            return null;
        }

        private static StageSpec VoidStage(StageSpec source)
        {
            StageSpec stage = CopyStage(source, source.seed); stage.faction = "void"; stage.pool.Clear(); stage.deck.Clear(); stage.startingHand = 8;
            foreach (CardSpec card in stage.cardCatalog) if (card.faction == "void") stage.pool.Add(card);
            stage.deck.AddRange(new[] { "bone_lancer", "bone_lancer", "ghost_crossbow", "ghost_crossbow", "bone_camp", VoidSupport(source), "void_banner", "tome_recruit" });
            return stage;
        }
        private static string VoidSupport(StageSpec stage) => stage.RuleText(RuleType.BanCardType) == "Tower" ? "bone_camp" : "wraith_beacon";
        private static GreedProbePlacement[] VoidOpening(StageSpec stage) => new[]
        {
            P("princess",2,2),P("bone_lancer",2,1),P("bone_lancer",2,3),P("ghost_crossbow",1,1),
            P("ghost_crossbow",1,3),P("bone_camp",1,2),P(VoidSupport(stage),3,2)
        };
        private static GreedProbePlacement P(string id, int x, int y) => new GreedProbePlacement { card = id, x = x, y = y };
    }
}
