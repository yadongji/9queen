using System;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
public static class NinequeenGreedEconomyChecks
{
    static void Check(bool v,string message){if(!v)throw new Exception(message);}
    static StageSpec Fixture(int gold=200)
    {
        var s=new StageSpec{id="greed-economy",faction="greed",startGold=gold,startingHand=100,annualGoldIncome=10,drawPerWave=2,expandEvery=0};
        s.pool.Add(new CardSpec{id="greed_princess",type=CardType.Princess,health=135,damage=16});
        s.pool.Add(new CardSpec{id="troop",type=CardType.Troop,health=28,damage=5,baseUnitCount=7});
        s.pool.Add(new CardSpec{id="box",type=CardType.Building,health=70,effect="upkeep_growth",upkeepCosts=new[]{10,15,22},permanentStatBonuses=new[]{.15f,.25f,.40f}});
        s.pool.Add(new CardSpec{id="shrine",type=CardType.Building,health=70,effect="golden_shrine",offeringThresholds=new[]{40,35,30}});
        s.pool.Add(new CardSpec{id="splash",type=CardType.Tome,cost=15,effect="gold_splash",effectPower=.30f});
        s.pool.Add(new CardSpec{id="pawn",type=CardType.Tome,effect="pawn",pawnReturns=new[]{12,25,45}});
        for(int i=0;i<10;i++)foreach(string id in new[]{"troop","box","shrine","splash","pawn"})s.deck.Add(id);
        for(int i=0;i<6;i++){var w=new WaveSpec{clearGold=0};w.roster=new[]{new WaveEntry{id="dummy",count=1}};s.waves.Add(w);}
        return s;
    }
    static void Put(BattleSim b,string id,int x,int y){Check(b.Place(id,new GridPos(x,y)),"Place "+id+" "+b.Status);}
    public static string Run()
    {
        var s=Fixture(24);var b=new BattleSim(s);Put(b,"greed_princess",2,2);Put(b,"troop",2,1);
        Put(b,"box",1,1);Put(b,"box",3,1);Put(b,"box",3,1);
        Check(b.StartWave(),"Start wave");
        Check(b.Gold==14&&b.TotalGoldSpent==10&&b.LastUpkeepPaid==10&&b.LastUpkeepSkipped==1,"row-major: after left fee, the right box is exactly 1G short");
        Check(Math.Abs(b.Grid.At(new GridPos(2,1)).permanentHealthFraction-.15f)<.00001,"paid-only growth");
        Check(b.Grid.At(new GridPos(3,1)).level==2&&b.Grid.At(new GridPos(3,1)).Card!=null,"skipping never downgrades or destroys the box");
        Check(!b.StartWave()&&b.Gold==14&&b.TotalGoldSpent==10,"repeated start cannot charge twice");
        var snap=b.CaptureRunSnapshot();var restored=new BattleSim(s);
        Check(restored.RestoreFromSnapshot(snap,s)==ActionResult.Ok&&restored.StartWave(),"snapshot restart");
        Check(restored.Gold==14&&restored.TotalGoldSpent==10&&restored.YearsStarted==1,"snapshot must not double-settle upkeep");
        restored.NotifyWaveClearedExternally();Check(restored.Gold==24&&restored.TotalGoldEarned==10&&restored.LastAnnualIncome==10,"annual income");
        restored.NotifyWaveClearedExternally();Check(restored.Gold==24&&restored.TotalGoldEarned==10,"annual income once only");

        b=new BattleSim(Fixture(25));Put(b,"greed_princess",2,2);Put(b,"box",1,1);Put(b,"box",3,1);Put(b,"box",3,1);
        Check(b.StartWave()&&b.Gold==0&&b.TotalGoldSpent==25&&b.LastUpkeepPaid==25&&b.LastUpkeepSkipped==0,"exact balance pays both fees");

        // A skipped expensive box does not stop the later row's cheaper upkeep.
        b=new BattleSim(Fixture(20));Put(b,"greed_princess",2,2);
        Put(b,"box",1,1);Put(b,"box",3,1);Put(b,"box",3,1);Put(b,"box",1,2);
        Check(b.StartWave()&&b.Gold==0&&b.TotalGoldSpent==20&&b.LastUpkeepPaid==20&&b.LastUpkeepSkipped==1,
            "skip the 15G box and continue to the next row's affordable 10G box");

        for(int level=1;level<=3;level++){
            int fee=new[]{10,15,22}[level-1];float growth=new[]{.15f,.25f,.40f}[level-1];
            for(int shortfall=0;shortfall<=1;shortfall++){
                var upkeepBattle=new BattleSim(Fixture(fee-shortfall));Put(upkeepBattle,"greed_princess",2,2);Put(upkeepBattle,"troop",2,1);
                for(int i=0;i<level;i++)Put(upkeepBattle,"box",1,1);
                Check(upkeepBattle.StartWave(),"upkeep boundary starts Lv"+level+" shortfall "+shortfall);
                Check(upkeepBattle.Gold==(shortfall==0?0:fee-1)&&upkeepBattle.TotalGoldSpent==(shortfall==0?fee:0)&&
                    upkeepBattle.LastUpkeepPaid==(shortfall==0?fee:0)&&upkeepBattle.LastUpkeepSkipped==shortfall&&
                    upkeepBattle.Grid.At(new GridPos(1,1)).level==level&&
                    Math.Abs(upkeepBattle.Grid.At(new GridPos(2,1)).permanentHealthFraction-(shortfall==0?growth:0f))<.00001,
                    "exact/one-short upkeep and paid-only growth Lv"+level+" shortfall "+shortfall);
            }
        }

        s=Fixture(20);b=new BattleSim(s);Put(b,"greed_princess",2,2);Put(b,"troop",1,1);
        var config=new Battlefield2DConfig();
        var before=BattleCompiler.FromBoard(b.Grid,s,config);
        Unit2D beforeTroop=null;foreach(var unit in before.Units)if(unit.CardId=="troop"){beforeTroop=unit;break;}
        Check(b.PlayTome("splash",new GridPos(1,1))==ActionResult.Ok&&b.Gold==5&&b.TotalGoldSpent==15,"splash payment");
        var cell=b.Grid.At(new GridPos(1,1));Check(Math.Abs(cell.permanentHealthFraction-.3f)<.0001&&Math.Abs(cell.permanentAttackFraction-.3f)<.0001&&cell.permanentStatFraction==0,"HP/ATK only");
        var after=BattleCompiler.FromBoard(b.Grid,s,config);
        Unit2D afterTroop=null;foreach(var unit in after.Units)if(unit.CardId=="troop"){afterTroop=unit;break;}
        Check(beforeTroop!=null&&afterTroop!=null&&afterTroop.MaxHp==(int)Math.Round(28*1.3f)&&afterTroop.Damage==(int)Math.Round(5*1.3f)&&
            beforeTroop.Range==afterTroop.Range&&beforeTroop.Speed==afterTroop.Speed&&beforeTroop.AttackRate==afterTroop.AttackRate,"compiled growth cannot change range, speed or attack rate");
        int hand=b.Hand.Count;Check(b.PlayTome("splash",new GridPos(1,1))==ActionResult.NotEnoughGold&&b.Hand.Count==hand&&b.Gold==5&&b.TotalGoldSpent==15,"insufficient splash is atomic");
        Check(b.PlayTome("splash",new GridPos(0,0))==ActionResult.InvalidTarget&&b.Hand.Count==hand&&b.Gold==5&&b.TotalGoldSpent==15,"invalid target cannot spend gold");
        Check(b.PlayTome("pawn",new GridPos(2,2))==ActionResult.InvalidTarget,"protect primary princess");
        Put(b,"troop",1,1);Put(b,"troop",1,1);Check(b.PlayTome("pawn",new GridPos(1,1))==ActionResult.Ok&&b.Gold==50&&cell.Card==null&&cell.permanentHealthFraction==0,"pawn level3 refund and clear");
        for(int level=1;level<=3;level++){
            var pawnBattle=new BattleSim(Fixture(0));Put(pawnBattle,"greed_princess",2,2);
            for(int i=0;i<level;i++)Put(pawnBattle,"troop",1,1);
            Check(pawnBattle.PlayTome("pawn",new GridPos(1,1))==ActionResult.Ok&&pawnBattle.Gold==new[]{12,25,45}[level-1],"pawn refund level "+level);
        }

        s=Fixture(200);b=new BattleSim(s);Put(b,"greed_princess",2,2);Put(b,"troop",1,1);
        Put(b,"shrine",1,2);Put(b,"shrine",3,2);Put(b,"shrine",3,2);Put(b,"shrine",3,2);
        for(int i=0;i<4;i++)Check(b.PlayTome("splash",new GridPos(1,1))==ActionResult.Ok,"four investments");
        Check(b.StartWave()&&b.TotalGoldSpent==60&&b.GoldenPrincessCount==2,"global best shrine threshold, not duplicate rewards");
        Check(b.FirstGoldenPrincessYear==1&&b.SecondGoldenPrincessYear==1,"first/second summon years");
        snap=b.CaptureRunSnapshot();restored=new BattleSim(s);Check(restored.RestoreFromSnapshot(snap,s)==ActionResult.Ok&&restored.GoldenPrincessCount==2&&
            restored.TotalGoldSpent==60&&restored.FirstGoldenPrincessYear==1&&restored.SecondGoldenPrincessYear==1&&
            Math.Abs(restored.Grid.At(new GridPos(1,1)).permanentHealthFraction-1.2f)<.00001&&
            Math.Abs(restored.Grid.At(new GridPos(1,1)).permanentAttackFraction-1.2f)<.00001,"golden entitlement, spending and growth saved");
        // A distinct stage starts a fresh payment checkpoint, carrying permanent entitlements and spending.
        var next=Fixture(200);next.id="next-node";Check(restored.RestoreFromSnapshot(snap,next)==ActionResult.Ok,"cross-node restore");
        Check(restored.PlayTome("pawn",new GridPos(1,2))==ActionResult.Ok&&restored.PlayTome("pawn",new GridPos(3,2))==ActionResult.Ok,"remove shrines");
        Check(restored.StartWave()&&restored.GoldenPrincessCount==2&&restored.YearsStarted==2,"unlocked summons persist without shrines");

        for(int level=1;level<=3;level++){
            int threshold=new[]{40,35,30}[level-1];
            // This custom 1G refit price isolates threshold-1/exact boundaries using actual paid actions.
            // It is deliberately not the production 10G refit-price fixture used below.
            var boundaryStage=Fixture(200);boundaryStage.refitCost=1;
            var offeringBattle=new BattleSim(boundaryStage);Put(offeringBattle,"greed_princess",2,2);Put(offeringBattle,"troop",1,1);
            for(int i=0;i<level;i++)Put(offeringBattle,"shrine",1,2);
            GridPos from=new GridPos(1,1),to=new GridPos(3,1);
            for(int i=0;i<threshold-1;i++){
                Check(offeringBattle.RefitMoveCard(from,to)==ActionResult.Ok,"paid refit threshold setup");
                GridPos swap=from;from=to;to=swap;
            }
            Check(offeringBattle.StartWave()&&offeringBattle.TotalGoldSpent==threshold-1&&offeringBattle.GoldenPrincessCount==0,
                "one gold below shrine threshold Lv"+level);
            offeringBattle.NotifyWaveClearedExternally();Check(offeringBattle.ChooseReward(0)==ActionResult.Ok,"next year shrine boundary");
            Check(offeringBattle.RefitMoveCard(from,to)==ActionResult.Ok&&offeringBattle.StartWave()&&
                offeringBattle.TotalGoldSpent==threshold&&offeringBattle.GoldenPrincessCount==1&&
                offeringBattle.FirstGoldenPrincessYear==2,
                "exact shrine threshold carries expenditure across years Lv"+level);
        }

        // Ordinary 10G refits and 15G spells cross the Lv1 threshold in years 2 and 4.
        s=Fixture(200);b=new BattleSim(s);Put(b,"greed_princess",2,2);Put(b,"troop",1,1);Put(b,"shrine",1,2);
        Check(b.PlayTome("splash",new GridPos(1,1))==ActionResult.Ok&&b.PlayTome("splash",new GridPos(1,1))==ActionResult.Ok&&
            b.StartWave()&&b.TotalGoldSpent==30&&b.GoldenPrincessCount==0,"year1 spends below new 40G threshold");
        b.NotifyWaveClearedExternally();Check(b.ChooseReward(0)==ActionResult.Ok,"year2 preparation");
        Check(b.RefitMoveCard(new GridPos(1,1),new GridPos(3,1))==ActionResult.Ok&&b.StartWave()&&
            b.TotalGoldSpent==40&&b.GoldenPrincessCount==1&&b.FirstGoldenPrincessYear==2,"year2 reaches first 40G milestone");
        b.NotifyWaveClearedExternally();Check(b.ChooseReward(0)==ActionResult.Ok,"year3 preparation");
        Check(b.PlayTome("splash",new GridPos(3,1))==ActionResult.Ok&&b.PlayTome("splash",new GridPos(3,1))==ActionResult.Ok&&
            b.StartWave()&&b.TotalGoldSpent==70&&b.GoldenPrincessCount==1,"year3 preserves first entitlement below 80G");
        b.NotifyWaveClearedExternally();Check(b.ChooseReward(0)==ActionResult.Ok,"year4 preparation");
        Check(b.RefitMoveCard(new GridPos(3,1),new GridPos(1,1))==ActionResult.Ok&&b.StartWave()&&
            b.TotalGoldSpent==80&&b.GoldenPrincessCount==2&&b.FirstGoldenPrincessYear==2&&b.SecondGoldenPrincessYear==4,
            "year4 reaches second 40G milestone without resetting global spending");

        s=Fixture(200);b=new BattleSim(s);Put(b,"greed_princess",2,2);Put(b,"troop",1,1);
        Check(b.RerollHand()==ActionResult.Ok&&b.TotalGoldSpent==10,"reroll expense included");
        Check(b.RefitMoveCard(new GridPos(1,1),new GridPos(3,1))==ActionResult.Ok&&b.TotalGoldSpent==20,"move expense included");
        Check(b.RefitRemoveCard(new GridPos(3,1))==ActionResult.Ok&&b.TotalGoldSpent==30,"remove expense included");
        b.SyncPrincessHealth(100);Check(b.RefitHealPrincess()==ActionResult.Ok&&b.TotalGoldSpent==40,"heal expense included");
        Check(b.StartWave(),"reward fixture starts");b.NotifyWaveClearedExternally();
        Check(b.RerollRewards()==ActionResult.Ok&&b.TotalGoldSpent==50,"reward reroll expense included");
        return "GREED_ECONOMY_CHECKS_OK row-order, atomic spells, scoped growth, all spending, income, snapshot idempotence, global shrine entitlement; tuning boundaries: upkeep6, shrine6, cross-year1, skip-and-continue1";
    }
}
}
