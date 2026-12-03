using System;
using System.Collections.Generic;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public sealed class TowerFactionPlacement { public string card = ""; public int x, y; }
    public sealed class TowerFactionYear
    {
        public int year, princessLevel, temporaryGenerated, inscriptions, libraryProcs, totalLibraryProcs;
        public int totalSpellsCast, spellsCastThisYear, chainStacks, startingGold, endingGold;
        public int frontlineStarted, frontlineDeaths, initialTroops, enemies, enemyKills, ticks;
        public int princessHp, princessMaxHp, titanShots, titanHeavyShots, titanEliteShots, titanKills, spellsReleased;
        public int golemStartingShieldMin, golemStartingShieldMax;
        public int princessInscriptions, djinnInscriptions, totalInscriptions, djinnCamps;
        public int princessSpellsReleased, djinnSpellsReleased, djinnInscriptionCasters;
        public float princessMaxX;
        public bool victory, timeout;
        public string phase = "", diagnostics = "";
        public string[] inscriptionOrder = Array.Empty<string>();
        public List<string> remainingEnemies = new List<string>();
    }
    public sealed class TowerFactionRun
    {
        public string stage = "", strategy = "";
        public uint seed;
        public int completedYears;
        public bool sixYearVictory, timeout;
        public List<TowerFactionYear> years = new List<TowerFactionYear>();
    }
    public sealed class TowerFactionComparison
    {
        public string stage = "", strategy = "";
        public int seeds, firstYearWins, fullRunWins, frontlineDeaths, frontlineStarted, firstFrontDeaths, firstFrontStarted;
        public int princessDeaths, attemptedYears, timeouts;
        public double firstYearWinRate, sixYearWinRate, firstYearFrontlineLossRate, frontlineLossRate;
        public double firstYearPrincessSurvivalRate, princessSurvivalRate, firstYearPrincessHpRatio;
        public List<TowerFactionRun> runs = new List<TowerFactionRun>();
    }
    public sealed class TowerFactionReport
    {
        public string schema = "9queen-tower-faction-probe-v1";
        public string protocol = "Real BattleSession: configured 20 soldiers, same 24 paired seeds; Hold throughout vs Advance while HP>=30%, otherwise Retreat. No refit healing, reward rerolls, coordinate edits or hidden buffs.";
        public string buildPolicy = "Play the configured opening; inscribe temporary cards before the final ordinary card starts combat. Later choose and play legal princess/library/wall upgrades, permanent spells, then troops/towers; sell only unusable ordinary cards. Temporary cards are never sold. No retries after a loss.";
        public string representativePolicy = "Stage 1, Hold, fixed representative seed; a defeated campaign stops and is reported as incomplete.";
        public uint representativeSeed;
        public int years, seedsPerGroup;
        public uint[] pairedSeeds = Array.Empty<uint>();
        public TowerFactionRun representative;
        public List<TowerFactionComparison> comparisons = new List<TowerFactionComparison>();
    }

    public static class NinequeenTowerFactionProbe
    {
        private const int MaxTicks = 9000;
        public static TowerFactionReport Run(StageSpec[] stages, EnemySpec[] enemies, TowerFactionPlacement[] opening,
            int seeds, uint representativeSeed, int years)
        {
            if (stages == null || stages.Length == 0 || seeds < 1 || years < 1) throw new ArgumentException("Invalid Tower probe configuration.");
            var report = new TowerFactionReport { representativeSeed = representativeSeed, years = years,
                seedsPerGroup = seeds, pairedSeeds = new uint[seeds] };
            for (int i = 0; i < seeds; i++) report.pairedSeeds[i] = unchecked(representativeSeed + (uint)(i * 7919));
            report.representative = Campaign(stages[0], enemies, opening, representativeSeed, false, years);
            foreach (StageSpec stage in stages)
            {
                var hold = new TowerFactionComparison { stage = stage.id, strategy = "Hold", seeds = seeds };
                var engage = new TowerFactionComparison { stage = stage.id, strategy = "Engage", seeds = seeds };
                foreach (uint seed in report.pairedSeeds)
                {
                    Add(hold, Campaign(stage, enemies, opening, seed, false, years));
                    Add(engage, Campaign(stage, enemies, opening, seed, true, years));
                }
                Finish(hold); Finish(engage);
                report.comparisons.Add(hold); report.comparisons.Add(engage);
                Console.WriteLine(stage.id + " / tower: first-year " + hold.firstYearWins + "/" + seeds + " vs " +
                    engage.firstYearWins + "/" + seeds + "; full " + hold.fullRunWins + "/" + seeds + " vs " + engage.fullRunWins + "/" + seeds);
            }
            return report;
        }

        private static StageSpec Copy(StageSpec source, uint seed)
        {
            var stage = new StageSpec { id = source.id, title = source.title, faction = source.faction, seed = seed,
                startGold = source.startGold, annualGoldIncome = source.annualGoldIncome, startingHand = source.startingHand,
                drawPerWave = source.drawPerWave, expandEvery = source.expandEvery, handKeepLimit = source.handKeepLimit,
                wellSellGold = source.wellSellGold, rerollBaseCost = source.rerollBaseCost, rerollStepCost = source.rerollStepCost,
                refitCost = source.refitCost, refitHealFraction = source.refitHealFraction, battlefield = source.battlefield,
                bossId = source.bossId, brief = source.brief, intro = source.intro, outro = source.outro };
            stage.pool.AddRange(source.pool); stage.deck.AddRange(source.deck); stage.cardCatalog.AddRange(source.cardCatalog);
            stage.factions.AddRange(source.factions); stage.rules.AddRange(source.rules); stage.waves.AddRange(source.waves);
            return stage;
        }

        private static TowerFactionRun Campaign(StageSpec source, EnemySpec[] enemies, TowerFactionPlacement[] opening,
            uint seed, bool engage, int years)
        {
            StageSpec stage = Copy(source, seed);
            var session = new BattleSession(stage, enemies, stage.battlefield);
            var run = new TowerFactionRun { stage = stage.id, strategy = engage ? "Engage" : "Hold", seed = seed };
            for (int year = 1; year <= years && !session.Finished; year++)
            {
                BattleSim build = session.Build;
                int goldBefore = build.Gold, earnedBefore = build.TotalGoldEarned, spentBefore = build.TotalGoldSpent;
                if (year == 1) Opening(session, opening); else Prepare(session);
                if (!session.InCombat && build.Phase == BattlePhase.Build) session.ForceStart();
                if (!session.InCombat) throw new InvalidOperationException("Cannot start Tower year " + year + ": " + build.Status);
                Battle2D battle = session.Combat;
                GridCell princessCell = build.Grid.At(build.Grid.PrincessPos);
                var row = new TowerFactionYear { year = year, startingGold = goldBefore,
                    princessLevel = princessCell.level, temporaryGenerated = build.TemporarySpellsGeneratedThisYear,
                    inscriptions = princessCell.inscribedSpells.Count, inscriptionOrder = princessCell.inscribedSpells.ToArray(),
                    libraryProcs = build.LastLibraryProcs, totalLibraryProcs = build.TotalLibraryProcs,
                    totalSpellsCast = build.TotalSpellsCast, spellsCastThisYear = build.SpellsCastThisYear,
                    chainStacks = build.ChainCount(princessCell),
                    enemies = battle.ArmyStrength.EnemyActiveUnits + battle.ArmyStrength.EnemyPendingUnits,
                    princessMaxX = battle.Princess.X };
                row.princessInscriptions = row.inscriptions;
                foreach (GridCell cell in build.Grid.AllCells())
                {
                    row.totalInscriptions += cell.inscribedSpells.Count;
                    if (cell.Card?.id == "djinn_attendant") { row.djinnCamps++; row.djinnInscriptions += cell.inscribedSpells.Count; }
                }
                row.golemStartingShieldMin = int.MaxValue;
                foreach (GridCell cell in build.Grid.AllCells())
                    if (cell.Card?.type == CardType.Troop)
                    {
                        row.initialTroops += build.ActualUnitCount(cell.Pos);
                        if (cell.Card.id == "mithril_golem") row.frontlineStarted += build.ActualUnitCount(cell.Pos);
                    }
                foreach (Unit2D unit in battle.Units)
                    if (unit.CardId == "mithril_golem" && unit.Alive)
                    {
                        row.golemStartingShieldMin = Math.Min(row.golemStartingShieldMin, unit.Shield);
                        row.golemStartingShieldMax = Math.Max(row.golemStartingShieldMax, unit.Shield);
                    }
                if (row.golemStartingShieldMin == int.MaxValue) row.golemStartingShieldMin = 0;
                if (year == 1 && row.initialTroops != 20) throw new InvalidOperationException("Tower opening must contain exactly 20 soldiers.");
                int frontlineDeaths = 0;
                battle.OnFriendlyUnitDied += unit => { if (unit.CardId == "mithril_golem") frontlineDeaths++; };
                while (session.InCombat && battle.TickCount < MaxTicks)
                {
                    PrincessCommand command = !engage ? PrincessCommand.Hold : battle.Princess.Hp < battle.Princess.MaxHp * .30f
                        ? PrincessCommand.Retreat : PrincessCommand.Advance;
                    if (battle.Command != command) session.SetPrincessCommand(command);
                    session.Step();
                    row.princessMaxX = Math.Max(row.princessMaxX, battle.Princess.X);
                }
                row.victory = battle.IsOver && battle.Victory; row.timeout = !battle.IsOver;
                row.enemyKills = battle.EnemyDeaths; row.ticks = battle.TickCount; row.frontlineDeaths = frontlineDeaths;
                row.princessSpellsReleased = battle.PrincessInscribedSpellsReleased;
                row.djinnSpellsReleased = battle.DjinnInscribedSpellsReleased;
                row.djinnInscriptionCasters = battle.DjinnInscriptionCasterCount;
                row.princessHp = battle.Princess.Hp; row.princessMaxHp = battle.Princess.MaxHp;
                row.endingGold = build.Gold; row.phase = build.Phase.ToString();
                var targetCards = new Dictionary<int, string>();
                foreach (Unit2D unit in battle.Units) targetCards[unit.Id] = unit.CardId;
                foreach (BattleEvent item in battle.Events)
                    if (item.Kind == "EntityKilled") targetCards[item.TargetId] = item.CardId;
                foreach (BattleEvent item in battle.Events)
                {
                    if (item.Kind == "OffscreenTowerFired" && item.CardId == "titan_thunder_tower")
                    {
                        row.titanShots++;
                        if (targetCards.TryGetValue(item.TargetId, out string id))
                        {
                            if (id == "giant_elite") row.titanEliteShots++;
                            if (id == "colossus") row.titanHeavyShots++;
                        }
                    }
                    if (item.Kind == "EntityKilled" && IsTitanSource(battle, item.SourceId)) row.titanKills++;
                    if (item.Kind == "TowerSpellCast") row.spellsReleased++;
                }
                if (!row.victory)
                    foreach (Unit2D unit in battle.Units)
                        if (unit.Side == BattleSide.Enemy && unit.Alive) row.remainingEnemies.Add(unit.CardId + ":" + unit.Hp);
                if (row.timeout) row.diagnostics = battle.Diagnostics();
                if (goldBefore + build.TotalGoldEarned - earnedBefore - (build.TotalGoldSpent - spentBefore) != row.endingGold)
                    throw new InvalidOperationException("Tower economy does not reconcile.");
                if (build.TotalSpellsCast != row.totalSpellsCast)
                    throw new InvalidOperationException("Automatic inscriptions must not count as card plays.");
                run.years.Add(row); run.timeout |= row.timeout;
                if (!row.victory) break;
                run.completedYears++;
            }
            run.sixYearVictory = run.completedYears == years;
            return run;
        }

        private static bool IsTitanSource(Battle2D battle, int source)
        {
            foreach (TowerEmitter tower in battle.Towers) if (tower.Id == source) return tower.CardId == "titan_thunder_tower";
            return false;
        }
        private static void Opening(BattleSession session, TowerFactionPlacement[] positions)
        {
            for (int i = 0; i < positions.Length; i++)
            {
                if (i == positions.Length - 1) InscribeTemporary(session);
                TowerFactionPlacement placement = positions[i];
                int index = HandIndex(session.Build, placement.card);
                if (index < 0 || session.PlayHand(index, new GridPos(placement.x, placement.y)) != ActionResult.Ok)
                    throw new InvalidOperationException("Cannot place Tower opening " + placement.card + ": " + session.Build.Status);
            }
        }
        private static void InscribeTemporary(BattleSession session)
        {
            int guard = 0;
            while (session.Build.Phase == BattlePhase.Build)
            {
                int temporary = -1;
                for (int i = 0; i < session.Build.Hand.Count; i++)
                    if (session.Build.Hand[i].isTemporarySpell) { temporary = i; break; }
                if (temporary < 0) return;
                if (++guard > 100 || session.PlayHand(temporary, session.Build.Grid.PrincessPos) != ActionResult.Ok)
                    throw new InvalidOperationException("Tower bot could not inscribe a free spell.");
            }
        }
        private static void Prepare(BattleSession session)
        {
            BattleSim build = session.Build;
            if (build.Phase == BattlePhase.Reward)
            {
                int best = 0, score = int.MinValue;
                for (int i = 0; i < build.RewardChoices.Count; i++)
                {
                    int value = Priority(build.RewardChoices[i], build);
                    if (value > score) { best = i; score = value; }
                }
                if (session.ChooseReward(best) != ActionResult.Ok) throw new InvalidOperationException("Tower reward selection failed.");
            }
            while (build.Phase == BattlePhase.Expand)
            {
                bool unlocked = false;
                foreach (GridCell cell in build.Grid.AllCells())
                    if (build.Grid.CanUnlock(cell.Pos)) { unlocked = build.Expand(cell.Pos); break; }
                if (!unlocked) throw new InvalidOperationException("Tower expansion failed.");
            }
            InscribeTemporary(session);
            int guard = 0;
            while (build.Phase == BattlePhase.Build && build.NonTemporaryHandCount > build.HandKeepLimit)
            {
                if (++guard > 100) throw new InvalidOperationException("Tower preparation stalled.");
                int selected = -1, score = int.MinValue; GridPos? target = null;
                for (int i = 0; i < build.Hand.Count; i++)
                {
                    if (build.Hand[i].isTemporarySpell) continue;
                    GridPos? candidate = Target(build.Hand[i], build);
                    if (!candidate.HasValue) continue;
                    int value = Priority(build.Hand[i], build);
                    if (value > score) { score = value; selected = i; target = candidate; }
                }
                if (selected >= 0)
                {
                    if (session.PlayHand(selected, target) != ActionResult.Ok) throw new InvalidOperationException("Tower legal play failed.");
                    InscribeTemporary(session);
                    continue;
                }
                int sell = -1;
                for (int i = 0; i < build.Hand.Count; i++)
                    if (!build.Hand[i].isTemporarySpell && build.Hand[i].type != CardType.Princess) { sell = i; break; }
                if (sell < 0 || session.Sell(sell) != ActionResult.Ok) throw new InvalidOperationException("No legal Tower preparation action.");
            }
        }
        private static int HandIndex(BattleSim build, string id)
        { for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].id == id) return i; return -1; }
        private static int Priority(CardSpec card, BattleSim build)
        {
            if (card.id == "tower_princess") return build.Grid.CanStack(build.Grid.PrincessPos, card) ? 1000 : -100;
            if (card.id == "arcane_library") return 900;
            if (card.id == "knowledge_wall") return 800;
            if (card.id == "djinn_attendant") return NinequeenTowerResonanceBotPolicy.CountCamps(build, card.id) == 0 ? 920 : 550;
            if (card.effect == "arcane_deconstruct") return 750;
            if (card.id == "chain_lightning") return 700;
            if (card.id == "holy_prayer") return 650;
            if (card.id == "titan_thunder_tower") return 600;
            if (card.id == "mithril_golem") return 500;
            return card.type == CardType.Troop ? 400 : 0;
        }
        private static GridPos? Target(CardSpec card, BattleSim build)
        {
            if (card.type == CardType.Princess)
                return build.Grid.CanStack(build.Grid.PrincessPos, card) ? build.Grid.PrincessPos : (GridPos?)null;
            if (card.isTemporarySpell || card.effect == "tower_chain" || card.effect == "holy_prayer") return build.Grid.PrincessPos;
            if (card.effect == "arcane_deconstruct") return NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build);
            foreach (GridCell cell in build.Grid.AllCells()) if (build.Grid.CanStack(cell.Pos, card)) return cell.Pos;
            if (card.type != CardType.Troop && card.type != CardType.Tower && card.type != CardType.Building) return null;
            GridPos? target = null; int bestScore = int.MinValue;
            foreach (GridCell cell in build.Grid.AllCells())
            {
                if (cell.Occupied || !build.CanPlace(card.id, cell.Pos, out string reason) ||
                    NinequeenTowerResonanceBotPolicy.ReservePrincessNeighbor(card, build, cell.Pos)) continue;
                int score = NinequeenTowerResonanceBotPolicy.PlacementBonus(card, build, cell.Pos);
                if (score > bestScore) { bestScore = score; target = cell.Pos; }
            }
            return target;
        }
        private static void Add(TowerFactionComparison group, TowerFactionRun run)
        {
            group.runs.Add(run);
            if (run.years[0].victory) group.firstYearWins++;
            if (run.sixYearVictory) group.fullRunWins++;
            if (run.timeout) group.timeouts++;
            group.firstFrontDeaths += run.years[0].frontlineDeaths; group.firstFrontStarted += run.years[0].frontlineStarted;
            foreach (TowerFactionYear year in run.years)
            {
                group.attemptedYears++; group.frontlineDeaths += year.frontlineDeaths; group.frontlineStarted += year.frontlineStarted;
                if (year.princessHp <= 0) group.princessDeaths++;
            }
        }
        private static void Finish(TowerFactionComparison group)
        {
            group.firstYearWinRate = (double)group.firstYearWins / group.seeds;
            group.sixYearWinRate = (double)group.fullRunWins / group.seeds;
            group.firstYearFrontlineLossRate = group.firstFrontStarted == 0 ? 0 : (double)group.firstFrontDeaths / group.firstFrontStarted;
            group.frontlineLossRate = group.frontlineStarted == 0 ? 0 : (double)group.frontlineDeaths / group.frontlineStarted;
            int firstAlive = 0; double hp = 0;
            foreach (TowerFactionRun run in group.runs)
            {
                if (run.years[0].princessHp > 0) firstAlive++;
                hp += run.years[0].princessHp / (double)Math.Max(1, run.years[0].princessMaxHp);
            }
            group.firstYearPrincessSurvivalRate = (double)firstAlive / group.seeds;
            group.princessSurvivalRate = group.attemptedYears == 0 ? 0 : 1 - (double)group.princessDeaths / group.attemptedYears;
            group.firstYearPrincessHpRatio = hp / group.seeds;
        }
    }
}
