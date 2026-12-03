// 9queen 战斗内核 · 推演
// 固定步长（1/30 秒）、种子化随机、不依赖 UnityEngine。

using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed class FriendlyUnit
    {
        public CardSpec Card;
        public GridPos Pos;
        public GridCell Cell;
        public float Cooldown;
        public int BonusDamage;
        public float BonusRange;
        public float DamageMultiplier = 1f;
        public int DamageReduction;

        public int AttackDamage
        {
            get { return Math.Max(1, (int)Math.Round((Card.damage + BonusDamage) * DamageMultiplier)); }
        }

        public float EffectiveRange
        {
            get { return Card.range + BonusRange; }
        }
    }

    public sealed class EnemyUnit
    {
        public EnemySpec Spec;
        public GridPos Pos;
        public int Health;
        public int MaxHealth;
        public float Cooldown;
        public float MoveProgress;

        public int AttackDamage
        {
            get { return Math.Max(1, Spec.damage); }
        }
    }

    public sealed partial class BattleSim
    {
        public const float Step = 1f / 30f;

        private StageSpec stage;
        private readonly Dictionary<string, EnemySpec> enemiesById =
            new Dictionary<string, EnemySpec>(StringComparer.Ordinal);

        private readonly List<EnemySpec> pending = new List<EnemySpec>();
        private readonly List<CardSpec> drawPile = new List<CardSpec>();
        private readonly List<CardSpec> hand = new List<CardSpec>();
        private readonly Rng rng;

        private int pendingIndex;
        private int spawnSeq;
        private float spawnTimer;
        private int waveTotal;
        private int waveKills;
        private float accumulator;
        private float elapsed;
        private int rerollCount;
        private int nodeIndex;
        private readonly List<WaveModifier> pendingWaveModifiers = new List<WaveModifier>();
        private readonly List<CardSpec> discardPile = new List<CardSpec>();
        private readonly List<WaveModifier> activeWaveModifiers = new List<WaveModifier>();
        private bool bossDefeated;

        public BattleGrid Grid { get; private set; }
        public BattlePhase Phase { get; private set; }
        public int Gold { get; private set; }
        public int WaveIndex { get; private set; }
        public string Status { get; private set; }
        public List<FriendlyUnit> Units { get; private set; }
        public List<EnemyUnit> Enemies { get; private set; }
        public StageSpec Stage { get { return stage; } }
        public int WaveTotal { get { return waveTotal; } }
        public int WaveKills { get { return waveKills; } }
        public int WaveCount { get { return stage.waves.Count; } }
        public StageSpec StageConfig { get { return stage; } }
        public int CurrentWaveIndex { get { return WaveIndex; } }

        public WaveSpec CurrentWave
        {
            get
            {
                if (WaveIndex < 0 || WaveIndex >= stage.waves.Count)
                    return null;
                return stage.waves[WaveIndex];
            }
        }

        public List<EnemySpec> EnemyCatalog()
        {
            var list = new List<EnemySpec>();
            foreach (EnemySpec spec in enemiesById.Values)
                list.Add(spec);
            return list;
        }
        public IReadOnlyList<CardSpec> Hand { get { return hand; } }
        public IReadOnlyList<WaveModifier> PendingWaveModifiers { get { return pendingWaveModifiers; } }
        public int DiscardPileCount { get { return discardPile.Count; } }
        public int HandKeepLimit { get { return stage.handKeepLimit; } }
        public IReadOnlyList<WaveModifier> ActiveWaveModifiers { get { return activeWaveModifiers; } }
        public float Elapsed { get { return elapsed; } }
        public int DrawPileCount { get { return drawPile.Count; } }

        public int PrincessHealth
        {
            get { return Grid.HasPrincess ? Grid.At(Grid.PrincessPos).Health : 0; }
        }

        public int PrincessMaxHealth
        {
            get { return Grid.HasPrincess ? Grid.At(Grid.PrincessPos).MaxHealth : 0; }
        }

        public BattleSim(StageSpec stage)
        {
            this.stage = stage ?? throw new ArgumentNullException(nameof(stage));
            rng = new Rng(stage.seed);
            RewardChoices = rewardChoices.AsReadOnly();

            Grid = new BattleGrid();
            Units = new List<FriendlyUnit>();
            Enemies = new List<EnemyUnit>();
            Phase = BattlePhase.Build;
            Gold = stage.startGold;
            Status = "布防阶段：先把手里的公主牌放下，再布置其余卡牌。";

            RegisterDefaultEnemies();

            if (stage.HasRule(RuleType.StartGold))
            {
                int value;
                if (int.TryParse(stage.RuleText(RuleType.StartGold), out value))
                    Gold = value;
            }

            if (stage.initialSetup == null)
            {
                BuildDrawPile();
                Draw(stage.startingHand);
            }
            else
                InitializePreparedOpening(stage.initialSetup);
            BeginTowerPreparation();
        }

        private void RegisterDefaultEnemies()
        {
            foreach (WaveSpec wave in stage.waves)
                foreach (WaveEntry entry in wave.Entries())
                    if (!enemiesById.ContainsKey(entry.id))
                        enemiesById.Add(entry.id, new EnemySpec { id = entry.id, name = entry.id });
        }

        /// <summary>登记敌军图鉴，供波次配置按 id 引用。</summary>
        public void RegisterEnemies(IEnumerable<EnemySpec> specs)
        {
            foreach (EnemySpec spec in specs)
                enemiesById[spec.id] = spec;
        }

        public bool CanPlace(string cardId, GridPos pos, out string reason)
        {
            return CanPlace(FindHandIndex(cardId), cardId, pos, out reason);
        }

        private bool CanPlace(int handIndex, string cardId, GridPos pos, out string reason)
        {
            reason = "";
            if (Phase != BattlePhase.Build)
            {
                reason = "现在不是布防阶段。";
                return false;
            }

            if (handIndex < 0 || handIndex >= hand.Count)
            {
                reason = cardId == null ? "手牌位置无效。" : "手牌里没有这张牌：" + cardId + "。";
                return false;
            }

            CardSpec card = hand[handIndex];
            if (card.type == CardType.Princess && Grid.HasPrincess && !Grid.CanStack(pos, card))
            {
                reason = "公主已经就位。";
                return false;
            }

            if (!IsCardTypeAllowed(stage, card.type))
            {
                reason = "本关禁用这类卡：" + card.type + "。";
                return false;
            }

            return Grid.CanPlace(pos, card, out reason);
        }

        public bool Place(string cardId, GridPos pos)
        {
            return PlaceFromHand(FindHandIndex(cardId), pos, cardId);
        }

        internal bool PlaceFromHand(int handIndex, GridPos pos, string cardId = null)
        {
            if (!CanPlace(handIndex, cardId, pos, out string reason))
            {
                Status = reason;
                return false;
            }

            CardSpec card = hand[handIndex];

            if (card.type == CardType.Tome)
            {
                Status = "书牌请用 PlayTome 打出。";
                return false;
            }

            if (card.type == CardType.Enchantment)
            {
                hand.RemoveAt(handIndex);
                discardPile.Add(card);
                AddPermanentEnchantment(Grid.At(pos), card);
                RecomputeAuras();
                Status = "已附魔：" + card.name + "。";
                TryAutoStartCombat();
                return true;
            }

            bool stacking = Grid.CanStack(pos, card);
            hand.RemoveAt(handIndex);
            if (card.type != CardType.Princess || stacking) discardPile.Add(card);
            if (stacking)
            {
                GridCell cell = Grid.At(pos);
                StackCard(cell);
                Status = card.name + " 已升级至 Lv." + cell.level + "。";
            }
            else
            {
                GridCell cell = Grid.Place(pos, card);
                Units.Add(new FriendlyUnit
                {
                    Card = card,
                    Pos = pos,
                    Cell = cell,
                    Cooldown = card.interval
                });
                Status = "已部署 " + card.name + "。";
            }

            RecomputeAuras();
            TryAutoStartCombat();
            return true;
        }

        private int FindHandIndex(string cardId)
        {
            for (int i = 0; i < hand.Count; i++)
            {
                if (string.Equals(hand[i].id, cardId, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        private void BuildDrawPile()
        {
            drawPile.Clear();

            if (stage.deck.Count > 0)
            {
                for (int i = 0; i < stage.deck.Count; i++)
                {
                    CardSpec card = stage.FindCard(stage.deck[i]);
                    if (card != null && !card.isTemporarySpell && card.type != CardType.Princess)
                        drawPile.Add(card);
                }
            }
            else
            {
                for (int i = 0; i < stage.pool.Count; i++)
                {
                    if (stage.pool[i].type != CardType.Princess && !stage.pool[i].isTemporarySpell)
                        drawPile.Add(stage.pool[i]);
                }
            }

            ShuffleDrawPile();

            // 公主牌永远开局在手，保证第一手能放下她。
            for (int i = 0; i < stage.pool.Count; i++)
            {
                if (stage.pool[i].type == CardType.Princess)
                {
                    hand.Add(stage.pool[i]);
                    break;
                }
            }
        }

        public void Draw(int count)
        {
            if (Phase == BattlePhase.Reward) return;
            for (int i = 0; i < count; i++)
            {
                ReshuffleDiscardIfNeeded();
                if (drawPile.Count == 0) break;
                int pick = rng.Next(drawPile.Count);
                hand.Add(drawPile[pick]);
                drawPile.RemoveAt(pick);
            }
        }

        /// <summary>水井卖牌：非公主牌换金币。</summary>
        public ActionResult SellCardToWell(int handIndex)
        {
            if (Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            if (handIndex < 0 || handIndex >= hand.Count)
                return ActionResult.InvalidTarget;

            CardSpec card = hand[handIndex];
            if (card.isTemporarySpell) return ActionResult.InvalidTarget;
            if (card.type == CardType.Princess && (!card.allowPrincessStacking || !Grid.HasPrincess ||
                Grid.At(Grid.PrincessPos).Card.id != card.id))
                return ActionResult.InvalidTarget;

            hand.RemoveAt(handIndex);
            discardPile.Add(card);
            EarnGold(stage.wellSellGold);
            Status = "已把 " + card.name + " 投入水井，获得 " + stage.wellSellGold + " 金币。";
            TryAutoStartCombat();
            return ActionResult.Ok;
        }

        /// <summary>手牌降到阈值且公主已落盘时自动开战（无手动开战按钮）。</summary>
        public bool TryAutoStartCombat()
        {
            if (Phase != BattlePhase.Build)
                return false;
            if (!Grid.HasPrincess)
                return false;
            if (DeconstructionAutoStartDeferred)
            {
                foreach (CardSpec card in hand) if (card.isTemporarySpell) return false;
                DeconstructionAutoStartDeferred = false;
            }
            if (NonTemporaryHandCount > stage.handKeepLimit)
                return false;
            if (WaveIndex >= stage.waves.Count)
                return false;
            return StartWave();
        }

        /// <summary>牌库彻底枯竭时的兜底推进。</summary>
        public bool ForceStartWaveIfUnderLimit()
        {
            if (Phase != BattlePhase.Build || !Grid.HasPrincess)
                return false;
            return StartWave();
        }

        private void ReshuffleDiscardIfNeeded()
        {
            if (drawPile.Count > 0 || discardPile.Count == 0)
                return;

            for (int i = 0; i < discardPile.Count; i++)
                drawPile.Add(discardPile[i]);
            discardPile.Clear();
            ShuffleDrawPile();
        }

        /// <summary>由 2D 战斗层回调：本波已清。</summary>
        public void NotifyWaveClearedExternally(bool defeatedBoss = false)
        {
            if (Phase != BattlePhase.Battle)
                return;

            WaveSpec wave = stage.waves[WaveIndex];
            ApplyWaveIncome(wave.clearGold);
            activeWaveModifiers.Clear();
            WaveIndex++;

            if (defeatedBoss || WaveIndex >= stage.waves.Count)
            {
                Draw(stage.drawPerWave);
                Phase = BattlePhase.Victory;
                Status = defeatedBoss ? "敌方女王被击败，关卡完成。" : "全部波次已清，关卡完成。";
                return;
            }

            if (!OfferRewards()) PrepareNextWave(stage.drawPerWave);
        }

        private void PrepareNextWave(int drawCount)
        {
            bool expandNow = stage.expandEvery > 0 &&
                             WaveIndex % stage.expandEvery == 0 &&
                             CanExpand;

            Phase = expandNow ? BattlePhase.Expand : BattlePhase.Build;
            Draw(drawCount);
            BeginTowerPreparation();

            Status = expandNow ? "扩张回合：点击一块相邻的锁定地块。" :
                "第 " + WaveIndex + " 波已清，获得 " +
                SaturatingAdd(stage.waves[WaveIndex - 1].clearGold, LastAnnualIncome) + " 金币。";
        }

        /// <summary>由 2D 战斗层回调：公主阵亡。</summary>
        public void NotifyDefeatExternally()
        {
            if (Phase != BattlePhase.Battle) return;
            activeWaveModifiers.Clear();
            Phase = BattlePhase.Defeat;
            Status = "公主被击败。";
        }

        /// <summary>把 2D 层的公主血量同步回棋盘格。</summary>
        public void SyncPrincessHealth(int hp)
        {
            SyncPrincessHealth(hp, PrincessMaxHealth);
        }

        internal void SyncCombatKills(int kills)
        {
            waveKills = kills;
        }

        internal void SyncPrincessHealth(int hp, int maxHp)
        {
            if (!Grid.HasPrincess)
                return;
            GridCell cell = Grid.At(Grid.PrincessPos);
            cell.MaxHealth = Math.Max(1, maxHp);
            cell.Health = Math.Max(0, Math.Min(cell.MaxHealth, hp));
        }

        public void RecomputeAuras()
        {
            for (int i = 0; i < Units.Count; i++)
            {
                Units[i].BonusDamage = 0;
                Units[i].BonusRange = 0f;
                Units[i].DamageMultiplier = 1f;
                Units[i].DamageReduction = 0;
            }

            foreach (GridCell cell in Grid.AllCells())
            {
                if (!cell.Occupied || cell.Card.type != CardType.Building || string.IsNullOrEmpty(cell.Card.aura))
                    continue;

                float power = cell.Card.auraPower * cell.Card.EffectMultiplier(cell.level);
                foreach (GridPos neighbor in Grid.Neighbors(cell.Pos))
                {
                    FriendlyUnit unit = UnitAt(neighbor);
                    if (unit == null || unit.Card.type == CardType.Building)
                        continue;

                    if (cell.Card.aura == "damage")
                        unit.BonusDamage += (int)Math.Round(power);
                    else if (cell.Card.aura == "range")
                        unit.BonusRange += power;
                }
            }

            foreach (FriendlyUnit unit in Units)
            {
                unit.BonusDamage += unit.Cell.permanentAttack + unit.Card.BaseDamageAtLevel(unit.Cell.level) - unit.Card.damage;
                unit.DamageMultiplier += unit.Cell.permanentAttackFraction;
                foreach (var enchant in unit.Cell.Enchantments(ResolveCard))
                {
                    if (enchant.Key.effect == "damage")
                        unit.DamageMultiplier += enchant.Key.effectPower * enchant.Value;
                    if (enchant.Key.effect == "armor")
                        unit.DamageReduction += (int)Math.Round(enchant.Key.effectPower * enchant.Value);
                }
                unit.DamageMultiplier *= 1f + unit.Cell.permanentStatFraction;
            }
        }

        public FriendlyUnit UnitAt(GridPos pos)
        {
            for (int i = 0; i < Units.Count; i++)
            {
                if (Units[i].Pos == pos && Units[i].Cell.Card != null)
                    return Units[i];
            }
            return null;
        }

        public bool StartWave()
        {
            if (Phase != BattlePhase.Build)
                return false;

            if (WaveIndex < 0 || WaveIndex >= stage.waves.Count)
                return false;

            WaveSpec wave = stage.waves[WaveIndex];
            pending.Clear();
            pendingIndex = 0;
            spawnSeq = 0;
            spawnTimer = 0f;

            foreach (WaveEntry entry in wave.Entries())
            {
                EnemySpec enemy;
                if (!enemiesById.TryGetValue(entry.id, out enemy))
                {
                    Status = "波次引用了未登记的敌军：" + entry.id;
                    return false;
                }

                string faction = stage.RuleText(RuleType.OnlyFaction);
                if (!string.IsNullOrEmpty(faction) && enemy.faction != faction) continue;
                EnemySpec scaled = enemy.Copy();
                float scale = EnemyScale();
                scaled.health = Math.Max(1, (int)Math.Round(enemy.health * wave.healthScale * scale));
                scaled.damage = Math.Max(1, (int)Math.Round(enemy.damage * wave.damageScale * scale));
                for (int count = 0; count < entry.count; count++) pending.Add(scaled);
            }

            if (pending.Count == 0)
            {
                Status = "本波没有符合条件的敌军。";
                return false;
            }

            waveTotal = pending.Count;
            waveKills = 0;

            activeWaveModifiers.Clear();
            for (int i = 0; i < pendingWaveModifiers.Count; i++)
            {
                WaveModifier source = pendingWaveModifiers[i];
                activeWaveModifiers.Add(new WaveModifier
                {
                    effect = source.effect,
                    power = source.power,
                    interval = source.interval,
                    maxTriggers = source.maxTriggers,
                    triggersLeft = source.maxTriggers,
                    timer = 0f
                });
            }
            pendingWaveModifiers.Clear();

            SettleAnnualUpkeep();
            SettleArcaneLibraries();
            ClearTemporaryHand();
            DeconstructionAutoStartDeferred = false;
            Phase = BattlePhase.Battle;
            Status = "第 " + (WaveIndex + 1) + " 波来袭。";
            return true;
        }

        internal float EnemyScale()
        {
            if (!stage.HasRule(RuleType.EnemyScale))
                return 1f;

            float value;
            if (float.TryParse(stage.RuleText(RuleType.EnemyScale), out value) && value > 0f)
                return value;
            return 1f;
        }

        public void Tick(float dt)
        {
            if (Phase != BattlePhase.Battle)
                return;

            accumulator += dt;
            while (accumulator >= Step && Phase == BattlePhase.Battle)
            {
                accumulator -= Step;
                StepOnce(Step);
            }
        }

        /// <summary>不按时间、直接推进若干步，供测试使用。</summary>
        public void Advance(int steps)
        {
            for (int i = 0; i < steps && Phase == BattlePhase.Battle; i++)
                StepOnce(Step);
        }

        private void StepOnce(float dt)
        {
            elapsed += dt;
            WaveSpec wave = stage.waves[WaveIndex];

            if (pendingIndex < pending.Count)
            {
                spawnTimer -= dt;
                if (spawnTimer <= 0f)
                {
                    Spawn(pending[pendingIndex]);
                    pendingIndex++;
                    spawnTimer = Math.Max(0.05f, wave.spawnInterval);
                }
            }

            TickUnits(dt);
            TickEnemies(dt);
            Cleanup();
            TickWaveModifiers(dt);

            if (bossDefeated && Phase == BattlePhase.Battle)
            {
                Phase = BattlePhase.Victory;
                Status = "敌方女王被击败，她被唤醒了。";
                return;
            }

            if (Grid.HasPrincess && Grid.At(Grid.PrincessPos).Health <= 0)
            {
                NotifyDefeatExternally();
                return;
            }

            if (pendingIndex >= pending.Count && Enemies.Count == 0)
                NotifyWaveClearedExternally();
        }

        /// <summary>本关是否还能继续扩张。</summary>
        public bool CanExpand => Grid.HasLockedCells;

        /// <summary>扩张回合：解锁一块相邻地块，之后回到布防。</summary>
        public bool Expand(GridPos pos)
        {
            if (Phase != BattlePhase.Expand)
            {
                Status = "现在不是扩张回合。";
                return false;
            }

            if (!Grid.Unlock(pos))
            {
                Status = "只能解锁与领地上下左右相邻的锁定地块。";
                return false;
            }

            Phase = BattlePhase.Build;
            Status = "已解锁地块 " + pos + "。";
            BeginTowerPreparation();
            return true;
        }

        private void Spawn(EnemySpec spec)
        {
            int lane = Grid.MinY + (spawnSeq % Grid.Height);
            spawnSeq++;

            EnemyUnit enemy = new EnemyUnit
            {
                Spec = spec,
                Pos = new GridPos(Grid.MinX, lane),
                Health = spec.health,
                MaxHealth = spec.health,
                Cooldown = 0f,
                MoveProgress = 0f
            };

            Enemies.Add(enemy);
        }

        // ---------------------------------------------------------------- 跨节点持久化

        public int NodeIndex
        {
            get { return nodeIndex; }
            set { nodeIndex = value; }
        }

        // ---------------------------------------------------------------- 金币消费

        public int GetRerollCost()
        {
            return stage.rerollBaseCost + stage.rerollStepCost * rerollCount;
        }

        public ActionResult RerollHand()
        {
            if (Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            int cost = GetRerollCost();
            if (Gold < cost)
                return ActionResult.NotEnoughGold;

            CardSpec princess = null;
            var others = new List<CardSpec>();
            var temporary = new List<CardSpec>();
            for (int i = 0; i < hand.Count; i++)
            {
                if (hand[i].isTemporarySpell)
                    temporary.Add(hand[i]);
                else if (hand[i].type == CardType.Princess && !Grid.HasPrincess && princess == null)
                    princess = hand[i];
                else
                    others.Add(hand[i]);
            }

            if (others.Count == 0 && drawPile.Count == 0)
                return ActionResult.DeckEmpty;

            TrySpendGold(cost);
            rerollCount++;

            for (int i = 0; i < others.Count; i++)
                drawPile.Add(others[i]);

            hand.Clear();
            if (princess != null)
                hand.Add(princess);

            ShuffleDrawPile();
            Draw(others.Count);
            hand.AddRange(temporary);

            Status = "已重抽手牌（花费 " + cost + " 金币）。";
            return ActionResult.Ok;
        }

        public int GetRefitCost(RefitKind kind)
        {
            return stage.refitCost;
        }

        public ActionResult RefitHealPrincess()
        {
            if (Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            if (!Grid.HasPrincess)
                return ActionResult.InvalidTarget;

            GridCell cell = Grid.At(Grid.PrincessPos);
            if (cell.Health >= cell.MaxHealth)
                return ActionResult.InvalidTarget;

            if (Gold < stage.refitCost)
                return ActionResult.NotEnoughGold;

            TrySpendGold(stage.refitCost);
            int heal = (int)Math.Round(cell.MaxHealth * stage.refitHealFraction, MidpointRounding.AwayFromZero);
            if (heal < 1)
                heal = 1;

            cell.Health = Math.Min(cell.MaxHealth, cell.Health + heal);
            Status = "公主恢复了 " + heal + " 点生命。";
            return ActionResult.Ok;
        }

        public ActionResult RefitMoveCard(GridPos from, GridPos to)
        {
            if (Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            if (!Grid.IsUnlocked(from) || !Grid.IsUnlocked(to))
                return ActionResult.InvalidTarget;

            GridCell src = Grid.At(from);
            GridCell dst = Grid.At(to);
            if (src.Card == null || dst.Card != null)
                return ActionResult.InvalidTarget;

            if (Gold < stage.refitCost)
                return ActionResult.NotEnoughGold;

            TrySpendGold(stage.refitCost);

            bool movingPrincess = src.Card.type == CardType.Princess;
            src.MoveCardTo(dst);

            if (movingPrincess)
            {
                Grid.SetPrincessPosition(to);
            }

            for (int i = 0; i < Units.Count; i++)
            {
                if (Units[i].Pos == from)
                {
                    Units[i].Pos = to;
                    Units[i].Cell = dst;
                    break;
                }
            }

            RecomputeAuras();
            Status = "已移动一张牌到 " + to + "。";
            return ActionResult.Ok;
        }

        public ActionResult RefitRemoveCard(GridPos pos)
        {
            if (Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;

            if (!Grid.IsUnlocked(pos))
                return ActionResult.InvalidTarget;

            GridCell cell = Grid.At(pos);
            if (cell.Card == null)
                return ActionResult.InvalidTarget;

            if (cell.Card.type == CardType.Princess)
                return ActionResult.InvalidTarget;

            if (Gold < stage.refitCost)
                return ActionResult.NotEnoughGold;

            TrySpendGold(stage.refitCost);
            RemoveCard(cell);
            Status = "已铲除一格建筑。";
            return ActionResult.Ok;
        }

        /// <summary>推进本波生效的预置效果（冥火等）。</summary>
        private void TickWaveModifiers(float dt)
        {
            for (int i = activeWaveModifiers.Count - 1; i >= 0; i--)
            {
                WaveModifier mod = activeWaveModifiers[i];
                if (mod.triggersLeft <= 0)
                {
                    activeWaveModifiers.RemoveAt(i);
                    continue;
                }

                mod.timer += dt;
                while (mod.timer >= mod.interval && mod.triggersLeft > 0)
                {
                    mod.timer -= mod.interval;
                    mod.triggersLeft--;
                    TriggerWaveModifier(mod);
                }

                if (mod.triggersLeft <= 0)
                    activeWaveModifiers.RemoveAt(i);
            }
        }

        private void TriggerWaveModifier(WaveModifier mod)
        {
            if (mod.effect != "fire")
                return;

            EnemyUnit front = FrontmostEnemy();
            if (front == null)
                return;

            int damage = (int)Math.Round(mod.power);
            for (int i = 0; i < Enemies.Count; i++)
            {
                EnemyUnit enemy = Enemies[i];
                if (enemy.Health <= 0)
                    continue;
                if (front.Pos.DistanceTo(enemy.Pos) <= 1.5f)
                    enemy.Health -= damage;
            }

            Cleanup();
        }

        private EnemyUnit FrontmostEnemy()
        {
            EnemyUnit best = null;
            float bestDistance = float.MaxValue;
            GridPos target = Grid.HasPrincess ? Grid.PrincessPos : new GridPos(Grid.MinX, Grid.MinY);

            for (int i = 0; i < Enemies.Count; i++)
            {
                EnemyUnit enemy = Enemies[i];
                if (enemy.Health <= 0)
                    continue;
                float distance = enemy.Pos.DistanceTo(target);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = enemy;
                }
            }

            return best;
        }

        /// <summary>打出书牌：heal 回血 / recruit 摸牌 / wave_buff 预置下一波。</summary>
        public ActionResult PlayTome(string cardId)
        {
            return PlayTome(cardId, null);
        }

        public ActionResult PlayTome(string cardId, GridPos? target)
        {
            return PlayTomeFromHand(FindHandIndex(cardId), target);
        }

        internal ActionResult PlayTomeFromHand(int handIndex, GridPos? target)
        {
            if (Phase != BattlePhase.Build)
                return ActionResult.WrongPhase;
            if (!Grid.HasPrincess || handIndex < 0 || handIndex >= hand.Count)
                return ActionResult.InvalidTarget;
            CardSpec card = hand[handIndex];
            if (card.type != CardType.Tome || !IsCardTypeAllowed(stage, card.type))
                return ActionResult.InvalidTarget;

            if (card.isTemporarySpell || card.effect == "holy_prayer" || card.effect == "tower_chain" || card.effect == "arcane_deconstruct")
            {
                if (!target.HasValue) return ActionResult.InvalidTarget;
                ActionResult towerResult = PlayTowerTome(card, target.Value);
                if (towerResult != ActionResult.Ok) return towerResult;
            }
            else switch (card.effect)
            {
                case "heal":
                    GridCell princess = Grid.At(Grid.PrincessPos);
                    if (princess.Health >= princess.MaxHealth)
                        return ActionResult.InvalidTarget;
                    princess.Health = Math.Min(princess.MaxHealth, princess.Health + (int)card.effectPower);
                    break;
                case "wave_buff":
                    pendingWaveModifiers.Add(new WaveModifier
                    {
                        effect = "fire",
                        power = card.effectPower,
                        interval = Math.Max(0.2f, card.effectInterval),
                        maxTriggers = Math.Max(1, card.effectCount)
                    });
                    break;
                case "recruit":
                    if (drawPile.Count == 0 && discardPile.Count == 0) return ActionResult.DeckEmpty;
                    Draw((int)card.effectPower);
                    break;
                default:
                    if (!target.HasValue) return ActionResult.InvalidTarget;
                    ActionResult result = PlayTargetedTome(card, target.Value);
                    if (result != ActionResult.Ok) return result;
                    break;
            }

            hand.RemoveAt(handIndex);
            if (!card.isTemporarySpell) discardPile.Add(card);
            RegisterSpellPlayed();
            Status = "已打出 " + card.name + "。";
            TryAutoStartCombat();
            return ActionResult.Ok;
        }

        private void ShuffleDrawPile()
        {
            for (int i = drawPile.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                CardSpec swap = drawPile[i];
                drawPile[i] = drawPile[j];
                drawPile[j] = swap;
            }
        }

        private void TickUnits(float dt)
        {
            for (int i = 0; i < Units.Count; i++)
            {
                FriendlyUnit unit = Units[i];
                if (unit.Cell.Card == null || unit.Cell.Health <= 0)
                    continue;

                if (unit.Card.damage <= 0)
                    continue;

                unit.Cooldown -= dt;
                if (unit.Cooldown > 0f)
                    continue;

                EnemyUnit target = FindTarget(unit);
                if (target == null)
                    continue;

                float rate = 1f + unit.Card.attackSpeedPerUpgrade * unit.Card.UpgradeCount(unit.Cell.level);
                unit.Cooldown = Math.Max(0.1f, unit.Card.interval) / Math.Max(0.1f, rate);
                DealDamage(unit, target);
            }
        }

        private EnemyUnit FindTarget(FriendlyUnit unit)
        {
            EnemyUnit best = null;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < Enemies.Count; i++)
            {
                EnemyUnit enemy = Enemies[i];
                if (enemy.Health <= 0)
                    continue;

                float distance = unit.Pos.DistanceTo(enemy.Pos);
                if (distance > unit.EffectiveRange)
                    continue;

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = enemy;
                }
            }

            return best;
        }

        private void DealDamage(FriendlyUnit unit, EnemyUnit target)
        {
            ApplyHit(target, unit.AttackDamage);

            if (unit.Card.splash <= 0f)
                return;

            for (int i = 0; i < Enemies.Count; i++)
            {
                EnemyUnit other = Enemies[i];
                if (other == target || other.Health <= 0)
                    continue;
                if (target.Pos.DistanceTo(other.Pos) <= unit.Card.splash)
                    ApplyHit(other, unit.AttackDamage);
            }
        }

        private void ApplyHit(EnemyUnit enemy, int damage)
        {
            int afterArmor = Math.Max(1, damage - (int)Math.Round(enemy.Spec.armor));
            enemy.Health -= afterArmor;
        }

        private void TickEnemies(float dt)
        {
            for (int i = 0; i < Enemies.Count; i++)
            {
                EnemyUnit enemy = Enemies[i];
                if (enemy.Health <= 0)
                    continue;

                GridPos next = NextStep(enemy.Pos);
                GridCell cell = Grid.At(next);

                if (cell != null && cell.Occupied)
                {
                    enemy.Cooldown -= dt;
                    if (enemy.Cooldown <= 0f)
                    {
                        enemy.Cooldown = Math.Max(0.1f, enemy.Spec.interval);
                        int incoming = enemy.AttackDamage;
                        FriendlyUnit defender = UnitAt(cell.Pos);
                        if (defender != null)
                            incoming = Math.Max(1, incoming - defender.DamageReduction);
                        cell.Health -= incoming;

                        if (cell.Health <= 0 && cell.Card.type != CardType.Princess)
                        {
                            cell.Card = null;
                            cell.Health = 0;
                            cell.MaxHealth = 0;
                            Units.RemoveAll(u => u.Pos == cell.Pos);
                            RecomputeAuras();
                            Status = "一处阵地被攻破。";
                        }
                    }
                    continue;
                }

                enemy.MoveProgress += dt * Math.Max(0.1f, enemy.Spec.speed);
                if (enemy.MoveProgress >= 1f)
                {
                    enemy.MoveProgress -= 1f;
                    enemy.Pos = next;
                }
            }
        }

        private GridPos NextStep(GridPos pos)
        {
            GridPos target = Grid.PrincessPos;
            if (pos.X != target.X)
                return new GridPos(pos.X + Math.Sign(target.X - pos.X), pos.Y);
            if (pos.Y != target.Y)
                return new GridPos(pos.X, pos.Y + Math.Sign(target.Y - pos.Y));
            return pos;
        }

        private void Cleanup()
        {
            for (int i = Enemies.Count - 1; i >= 0; i--)
            {
                if (Enemies[i].Health > 0)
                    continue;
                if (Enemies[i].Spec.isBoss)
                    bossDefeated = true;
                Enemies.RemoveAt(i);
                waveKills++;
            }
        }
    }
}
