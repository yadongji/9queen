// 9queen 战斗会话：布防（棋盘）+ 自动开战 + 2D 横板结算
// 把「出牌到阈值自动开战」和「2D 推演」串起来，表现层只需要驱动它。

using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed class BattleSession
    {
        public BattleSim Build { get; private set; }
        public Battle2D Combat { get; private set; }
        public Battlefield2DConfig Config { get; private set; }
        private readonly CellView[] cellViews = new CellView[BattleGrid.MaxSize * BattleGrid.MaxSize];
        private readonly HandCardView[] rewardViews = new HandCardView[BattleSim.MaxRewardChoices];
        private HandCardView[] handViews = new HandCardView[16];

        public bool InCombat
        {
            get { return Combat != null && !Combat.IsOver; }
        }

        public bool Finished
        {
            get { return Build.Phase == BattlePhase.Victory || Build.Phase == BattlePhase.Defeat; }
        }

        public int WaveNumber
        {
            get { return Build.CurrentWaveIndex + (Build.Phase == BattlePhase.Reward ? 0 : 1); }
        }

        public BattleSession(StageSpec stage, IEnumerable<EnemySpec> enemies, Battlefield2DConfig config = null)
        {
            if (stage == null)
                throw new ArgumentNullException(nameof(stage));

            Config = config ?? stage.battlefield ?? new Battlefield2DConfig();
            Build = new BattleSim(stage);
            Build.SnapshotRestored += ResetCombatAfterRestore;
            if (enemies != null)
                Build.RegisterEnemies(enemies);
        }

        public ActionResult Play(string cardId, GridPos pos)
        {
            if (Build.Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            bool ok = Build.Place(cardId, pos);
            BeginCombat();
            return ok ? ActionResult.Ok : ActionResult.InvalidTarget;
        }

        public ActionResult Sell(int handIndex)
        {
            if (Build.Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            ActionResult result = Build.SellCardToWell(handIndex);
            BeginCombat();
            return result;
        }

        public ActionResult ChooseReward(int choiceIndex) => Build.ChooseReward(choiceIndex);

        public ActionResult RerollRewards() => Build.RerollRewards();

        public ActionResult PlayHand(int handIndex, GridPos? target)
        {
            if (Build.Phase != BattlePhase.Build) return ActionResult.WrongPhase;
            if (handIndex < 0 || handIndex >= Build.Hand.Count) return ActionResult.InvalidTarget;
            CardSpec card = Build.Hand[handIndex];
            if (card.type == CardType.Tome)
            {
                ActionResult result = Build.PlayTomeFromHand(handIndex, target);
                BeginCombat();
                return result;
            }
            if (!target.HasValue) return ActionResult.InvalidTarget;
            bool placed = Build.PlaceFromHand(handIndex, target.Value);
            BeginCombat();
            return placed ? ActionResult.Ok : ActionResult.InvalidTarget;
        }

        public bool TryStartPreparedWave()
        {
            if (!Build.TryAutoStartCombat()) return false;
            BeginCombat();
            return InCombat;
        }

        public ActionResult PlayTome(string cardId)
        {
            return PlayTome(cardId, null);
        }

        public ActionResult PlayTome(string cardId, GridPos? target)
        {
            if (Build.Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            ActionResult result = Build.PlayTome(cardId, target);
            BeginCombat();
            return result;
        }

        /// <summary>牌库枯竭等极端情况下的手动推进（UI 兜底按钮）。</summary>
        public void ForceStart()
        {
            if (Build.Phase != BattlePhase.Build)
                return;
            if (Build.ForceStartWaveIfUnderLimit())
                BeginCombat();
        }

        /// <summary>手牌降到阈值、公主已落盘时，由规则层自动触发。</summary>
        public void BeginCombat()
        {
            if (Build.Phase != BattlePhase.Battle || Combat != null)
                return;

            WaveSpec wave = Build.CurrentWave;
            if (wave == null)
                return;

            List<EnemySpec> catalog = Build.EnemyCatalog();
            Combat = BattleCompiler.FromBoard(Build.Grid, Build.StageConfig, Config, wave, catalog, Build);
            Combat.OnGoldEarned += Build.EarnGold;

            foreach (WaveModifier modifier in Build.ActiveWaveModifiers)
                Combat.AddWaveModifier(modifier);
        }

        public ActionResult RestoreFromSnapshot(RunSnapshot snapshot, StageSpec stage)
        {
            return Build.RestoreFromSnapshot(snapshot, stage);
        }

        public ActionResult SetPrincessCommand(PrincessCommand command)
        {
            if (Build.Phase != BattlePhase.Battle) return ActionResult.WrongPhase;
            BeginCombat();
            return Combat == null ? ActionResult.WrongPhase : Combat.SetPrincessCommand(command);
        }

        public BattleViewState CaptureViewState() => CaptureViewState(null);

        /// <summary>结算界面可以读取刚结束的战场，同时使用当前棋盘与波次状态。</summary>
        public BattleViewState CaptureViewState(Battle2D settledBattlefield)
        {
            BattleGrid grid = Build.Grid;
            int count = 0;
            for (int y = grid.MinY; y <= grid.MaxY; y++)
                for (int x = grid.MinX; x <= grid.MaxX; x++)
                {
                    var pos = new GridPos(x, y);
                    GridCell cell = grid.At(pos);
                    CardSpec card = cell.Card;
                    int enchants = 0;
                    foreach (var stack in cell.enchantStacks) enchants += stack.Value;
                    if (cell.Enchantment != null && !cell.enchantStacks.ContainsKey(cell.Enchantment.id)) enchants++;
                    cellViews[count++] = new CellView
                    {
                        Pos = pos, CardId = card?.id ?? "", Name = card?.name ?? "", Type = card?.type ?? CardType.Building,
                        ActualUnitCount = Build.ActualUnitCount(pos), Level = cell.level, MaxLevel = card?.maxLevel ?? 0,
                        EnchantCount = enchants,
                        InscribedSpellCount = cell.inscribedSpells.Count, ChainCount = Build.ChainCount(cell),
                        IsUnlocked = grid.IsUnlocked(pos),
                        CanUnlock = Build.Phase == BattlePhase.Expand && grid.CanUnlock(pos)
                    };
                }
            int handCount = Build.Hand.Count;
            if (handViews.Length < handCount) Array.Resize(ref handViews, Math.Max(handCount, handViews.Length * 2));
            for (int i = 0; i < handCount; i++) handViews[i] = new HandCardView(Build.Hand[i]);
            int rewardCount = Build.RewardChoices.Count;
            for (int i = 0; i < rewardCount; i++) rewardViews[i] = new HandCardView(Build.RewardChoices[i]);
            Battle2D view = settledBattlefield ??
                (InCombat ? Combat : BattleCompiler.FromBoard(Build.Grid, Build.StageConfig, Config, null, null, Build));
            return new BattleViewState(new ReadOnlyMemory<CellView>(cellViews, 0, count),
                new ReadOnlyMemory<HandCardView>(handViews, 0, handCount),
                new ReadOnlyMemory<HandCardView>(rewardViews, 0, rewardCount), view, Build);
        }

        public void Step() => Tick(Battle2D.TickSeconds);

        public void Tick(float dt)
        {
            if (Build.Phase != BattlePhase.Battle)
                return;
            // Build 暴露给现有调用方，直接开战后也要启动 2D 推演。
            if (Combat == null)
                BeginCombat();
            if (Combat == null)
                return;

            Combat.Step(dt);
            Build.SyncCombatKills(Combat.EnemyDeaths);

            Unit2D princess = Combat.Princess;
            if (princess != null)
                Build.SyncPrincessHealth(princess.Hp, princess.MaxHp);

            if (!Combat.IsOver)
                return;

            if (Combat.Victory)
                Build.NotifyWaveClearedExternally(Combat.BossDefeated);
            else
                Build.NotifyDefeatExternally();

            EndCombat();
        }

        private void EndCombat()
        {
            if (Combat == null) return;
            Combat.OnGoldEarned -= Build.EarnGold;
            Combat = null;
        }

        private void ResetCombatAfterRestore()
        {
            EndCombat();
            Config = Build.StageConfig.battlefield ?? Config;
        }

        /// <summary>一直推到本波结束或整关结束。</summary>
        public void TickUntilWaveEnd(int maxSteps = 7200)
        {
            for (int i = 0; i < maxSteps && Build.Phase == BattlePhase.Battle; i++)
                Tick(Battle2D.TickSeconds);
        }

        public float StrengthRatio
        {
            get { return Combat != null ? Combat.StrengthRatio : 0.5f; }
        }

        public bool IsMirrorMatch
        {
            get { return Combat != null && Combat.IsMirrorMatch; }
        }
    }
}
