using System;
using Ninequeen.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenHud : MonoBehaviour
    {
        private const int CardsPerPage = 6;
        private const float ReferenceAspect = 16f / 9f;
        private static readonly string[] PlayerFactions = { "void", "spell", "greed", "tower" };
        private static readonly Color TextColor = new Color32(242, 247, 249, 255);
        private static readonly Color Muted = new Color32(164, 190, 199, 255);
        private static readonly Color PanelColor = new Color32(13, 25, 33, 242);
        private static readonly Color ControlColor = new Color32(37, 57, 66, 255);
        private static readonly Color ActiveColor = new Color32(32, 112, 101, 255);
        private static readonly Color Mint = new Color32(107, 238, 201, 255);
        private static readonly Color Gold = new Color32(255, 211, 97, 255);
        private static readonly Color Hostile = new Color32(247, 120, 111, 255);

        [Serializable]
        private sealed class UiButton
        {
            public Button Button;
            public Image Background;
            public TextMeshProUGUI Label;
            public void Highlight(bool active) { Background.color = active ? ActiveColor : ControlColor; }
        }

        [Serializable]
        private sealed class HandTile
        {
            public RectTransform Frame;
            public Image Background;
            public Image Crest;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Type;
            public NinequeenHudPointer Pointer;
        }

        [Header("Screen layout")]
        [SerializeField] private RectTransform economy;
        [SerializeField] private RectTransform years;
        [SerializeField] private RectTransform hand;
        [SerializeField] private RectTransform campaign;
        [SerializeField] private RectTransform greedEconomy;
        [SerializeField] private RectTransform towerEconomy;
        [SerializeField] private RectTransform strength;
        [SerializeField] private RectTransform playback;
        [SerializeField] private RectTransform commandPanel;
        [SerializeField] private RectTransform portraitRegion;
        [SerializeField] private RectTransform settlement;
        [SerializeField] private RectTransform resultCard;
        [SerializeField] private RectTransform dragGhost;
        [SerializeField] private RectTransform goldPop;
        [SerializeField] private CanvasGroup handGroup;
        [SerializeField] private CanvasGroup campaignGroup;
        [SerializeField] private CanvasGroup combatGroup;
        [SerializeField] private Vector2 rewardPanelY = new Vector2(.255f, .745f);
        [SerializeField] private Vector2 defeatPanelY = new Vector2(.72f, .975f);

        [Header("Labels and graphics")]
        [SerializeField] private TMP_FontAsset defaultFontTemplate;
        [SerializeField] private TextMeshProUGUI stageTitle;
        [SerializeField] private TextMeshProUGUI yearLabel;
        [SerializeField] private TextMeshProUGUI coinLabel;
        [SerializeField] private TextMeshProUGUI greedEconomyLabel;
        [SerializeField] private TextMeshProUGUI towerEconomyLabel;
        [SerializeField] private TextMeshProUGUI statusLabel;
        [SerializeField] private TextMeshProUGUI handLabel;
        [SerializeField] private TextMeshProUGUI allyLabel;
        [SerializeField] private TextMeshProUGUI enemyLabel;
        [SerializeField] private TextMeshProUGUI dragLabel;
        [SerializeField] private TextMeshProUGUI goldPopLabel;
        [SerializeField] private TextMeshProUGUI portraitHint;
        [SerializeField] private TextMeshProUGUI portraitTitle;
        [SerializeField] private TextMeshProUGUI resultLabel;
        [SerializeField] private TextMeshProUGUI rewardPrompt;
        [SerializeField] private Image settlementScrim;
        [SerializeField] private Image allyBar;
        [SerializeField] private Image enemyBar;
        [SerializeField] private Sprite circle;
        [SerializeField] private NinequeenPrincessPortrait portrait;
        [SerializeField] private NinequeenHudPointer portraitPointer;

        [Header("Controls")]
        [SerializeField] private UiButton rewardReroll;
        [SerializeField] private UiButton heal;
        [SerializeField] private UiButton previousPage;
        [SerializeField] private UiButton nextPage;
        [SerializeField] private UiButton cast;
        [SerializeField] private UiButton finishPrep;
        [SerializeField] private UiButton speedOne;
        [SerializeField] private UiButton speedTwo;
        [SerializeField] private UiButton pause;
        [SerializeField] private UiButton continueButton;
        [SerializeField] private UiButton stressButton;
        [SerializeField] private UiButton[] stageButtons;
        [SerializeField] private UiButton[] factionButtons = new UiButton[4];
        [SerializeField] private HandTile[] handTiles = new HandTile[CardsPerPage];
        [SerializeField] private Image[] yearNodes = new Image[24];
        [SerializeField] private UiButton[] orders = new UiButton[3];
        [SerializeField] private UiButton[] rewardButtons = new UiButton[3];

        private NinequeenBattleController controller;
        private RectTransform canvasRoot;
        private TMP_FontAsset generatedFont;
        private bool chinese;
        private bool hasSettlement;
        private int page;
        private int selectedHand = -1;
        private int draggingHand = -1;
        private GridPos? hovered;
        private GridPos? picked;
        private bool portraitHovered;
        private int shownPortraitHint = -1;
        private int shownSellGold = -1;
        private float popLifetime;
        private int shownAlly = -1;
        private int shownEnemy = -1;
        private int shownReserve = -1;
        private int shownPending = -1;
        private int shownWave = -1;
        private int shownGold = -1;
        private int shownSpent = -1;
        private int shownGolden = -1;
        private int shownUpkeepPaid = -1;
        private int shownUpkeepSkipped = -1;
        private int shownSpells = -1;
        private int shownYearSpells = -1;
        private int shownLibrary = -1;
        private int shownLastLibrary = -1;
        private Vector2 layoutSize;
        private Vector2 handPosition;
        private Vector2 campaignPosition;
        private Vector2 yearsAnchors;
        private Vector2 strengthAnchors;
        private Vector2 playbackAnchors;
        private Vector2 commandAnchors;
        private Vector2 portraitAnchors;
        private Vector2 resultAnchors;
        private Vector2 resultPanelY;

        public static TMP_FontAsset FontAsset { get; private set; }
        public float CameraBlend { get; private set; }
        public float CampPreviewAlpha => 1f - CameraBlend;
        public int DraggingHandIndex => draggingHand;
        public bool IsCardDragging => draggingHand >= 0;
        public NinequeenPrincessPortrait Portrait => portrait;
        internal float DeploymentWidth => 0f;
        public GridPos? HoveredCampCell => hovered;
        public GridPos? HighlightedCell
        {
            get
            {
                if (controller == null || hasSettlement || !IsPrep) return null;
                GridPos? position = hovered ?? picked;
                return position.HasValue && TryGetCell(position.Value, out CellView cell) && cell.ActualUnitCount > 0 ? position : null;
            }
        }
        public bool TryGetCampCard(out HandCardView card) => TryGetHand(draggingHand >= 0 ? draggingHand : selectedHand, out card);
        private bool IsPrep => controller.View.Phase == BattlePhase.Build || controller.View.Phase == BattlePhase.Expand;
        private bool IsResult => controller.View.Phase == BattlePhase.Victory || controller.View.Phase == BattlePhase.Defeat;
        private bool CanPlay => controller.View.Phase == BattlePhase.Build && !hasSettlement && !controller.IsStressTest;
        private bool CanExpand => controller.View.Phase == BattlePhase.Expand && !hasSettlement && !controller.IsStressTest;

        internal bool BlocksCameraInput(Vector2 point)
        {
            return hasSettlement || IsCardDragging || Contains(economy, point) || Contains(years, point) || Contains(portraitRegion, point) ||
                (greedEconomy != null && Contains(greedEconomy, point)) ||
                (towerEconomy != null && Contains(towerEconomy, point)) ||
                Contains(hand, point, handGroup) || Contains(campaign, point, campaignGroup) ||
                Contains(strength, point, combatGroup) || Contains(playback, point, combatGroup) || Contains(commandPanel, point, combatGroup);
        }

        private static bool Contains(RectTransform panel, Vector2 point, CanvasGroup group = null) =>
            panel.gameObject.activeInHierarchy && (group == null || group.alpha > .01f) && RectTransformUtility.RectangleContainsScreenPoint(panel, point);

        public void Initialize(NinequeenBattleController owner)
        {
            controller = owner != null ? owner : throw new ArgumentNullException(nameof(owner));
            gameObject.name = "Ninequeen HUD";
            if (canvasRoot == null)
            {
                canvasRoot = (RectTransform)transform;
                if (stageButtons.Length < owner.StageCount) throw new InvalidOperationException("The HUD needs a button for each chapter.");
                handPosition = hand.anchoredPosition;
                campaignPosition = campaign.anchoredPosition;
                yearsAnchors = Horizontal(years);
                strengthAnchors = Horizontal(strength);
                playbackAnchors = Horizontal(playback);
                commandAnchors = Horizontal(commandPanel);
                portraitAnchors = Horizontal(portraitRegion);
                resultAnchors = Horizontal(resultCard);
                resultPanelY = new Vector2(resultCard.anchorMin.y, resultCard.anchorMax.y);
                TMP_FontAsset fallback = defaultFontTemplate != null ? defaultFontTemplate : TMP_Settings.defaultFontAsset;
                InitializeFont(fallback);
                foreach (TextMeshProUGUI label in GetComponentsInChildren<TextMeshProUGUI>(true))
                    if (label.font == null || label.font == fallback) label.font = FontAsset;
                ApplyLocalization();
                InitializeAdventureControls();
                BindInput();
            }
            for (int i = 0; i < stageButtons.Length; i++) stageButtons[i].Button.gameObject.SetActive(i < owner.StageCount);
            CameraBlend = owner.IsStressTest || owner.Session.InCombat ? 1f : 0f;
            popLifetime = 0f;
            goldPop.gameObject.SetActive(false);
            shownAlly = shownEnemy = shownReserve = shownPending = shownWave = shownGold = -1;
            shownPortraitHint = shownSellGold = -1;
            shownSpent = shownGolden = shownUpkeepPaid = shownUpkeepSkipped = -1;
            shownSpells = shownYearSpells = shownLibrary = shownLastLibrary = -1;
            hovered = null;
            picked = null;
            selectedHand = -1;
            CancelDrag();
            ClearSettlement();
            Draw(owner.View);
        }

        private void ApplyLocalization()
        {
            finishPrep.Label.text = L("开战", "Start");
            cast.Label.text = L("施放", "Cast");
            orders[0].Label.text = L("后退  A / ←", "Retreat  A / Left");
            orders[1].Label.text = L("停止  S / ↓", "Hold  S / Down");
            orders[2].Label.text = L("前进  D / →", "Advance  D / Right");
            rewardPrompt.text = L("选 1 张加入手牌，其余进入弃牌堆", "Choose one for your hand. Discard the rest.");
            rewardReroll.Label.text = L("重抽 10 G", "Reroll 10 G");
            if (factionButtons.Length == PlayerFactions.Length)
            {
                factionButtons[0].Label.text = L("虚无", "Void");
                factionButtons[1].Label.text = L("法术", "Arcane");
                factionButtons[2].Label.text = L("贪婪", "Greed");
                factionButtons[3].Label.text = L("高塔", "Tower");
            }
        }

        private void BindInput()
        {
            heal.Button.onClick.AddListener(() => RunAction(controller.Heal));
            rewardReroll.Button.onClick.AddListener(() => RunAction(controller.RerollRewards));
            portraitPointer.Over = () => { portraitHovered = IsCardDragging; RefreshPortrait(controller.View); };
            portraitPointer.Out = () => { portraitHovered = false; RefreshPortrait(controller.View); };
            portraitPointer.Drop = () => { if (IsCardDragging) SellFromHand(draggingHand); };
            for (int i = 0; i < stageButtons.Length; i++)
            {
                int index = i;
                stageButtons[i].Button.onClick.AddListener(() => RunAction(() => controller.StartStage(index)));
            }
            stressButton.Button.onClick.AddListener(() => RunAction(controller.StartStressTest));
            for (int i = 0; i < factionButtons.Length && i < PlayerFactions.Length; i++)
            {
                string faction = PlayerFactions[i];
                factionButtons[i].Button.onClick.AddListener(() => RunAction(() => controller.SelectFaction(faction)));
            }
            for (int i = 0; i < handTiles.Length; i++)
            {
                int slot = i;
                NinequeenHudPointer pointer = handTiles[i].Pointer;
                pointer.Click = clicks => PickHand(page * CardsPerPage + slot, clicks);
                pointer.Begin = position => BeginDrag(page * CardsPerPage + slot, position);
                pointer.Drag = MoveGhost;
                pointer.End = CancelDrag;
            }
            finishPrep.Button.onClick.AddListener(() => RunAction(controller.TryFinishPrep));
            cast.Button.onClick.AddListener(CastSelected);
            previousPage.Button.onClick.AddListener(() => ChangePage(-1));
            nextPage.Button.onClick.AddListener(() => ChangePage(1));
            speedOne.Button.onClick.AddListener(() => controller.SetSpeed(1));
            speedTwo.Button.onClick.AddListener(() => controller.SetSpeed(2));
            pause.Button.onClick.AddListener(() => controller.TogglePause());
            orders[0].Button.onClick.AddListener(() => controller.SetCommand(PrincessCommand.Retreat));
            orders[1].Button.onClick.AddListener(() => controller.SetCommand(PrincessCommand.Hold));
            orders[2].Button.onClick.AddListener(() => controller.SetCommand(PrincessCommand.Advance));
            continueButton.Button.onClick.AddListener(() => controller.ContinueSettlement());
            for (int i = 0; i < rewardButtons.Length; i++)
            {
                int index = i;
                rewardButtons[i].Button.onClick.AddListener(() => controller.ChooseReward(index));
            }
        }

        public void Refresh()
        {
            if (controller == null) return;
            BattleViewState view = controller.View;
            if (!CanPlay) { selectedHand = -1; CancelDrag(); picked = null; if (!CanExpand) hovered = null; }
            if (selectedHand >= view.Hand.Length) selectedHand = -1;
            stageTitle.text = controller.IsAdventureMode ? L("冒险 · 18年", "Adventure · 18 years") :
                chinese && !string.IsNullOrEmpty(view.StageTitle) ? view.StageTitle : $"Prologue 1-{controller.StageIndex + 1}";
            for (int i = 0; i < stageButtons.Length; i++)
            {
                stageButtons[i].Button.interactable = !controller.IsAdventureMode && (IsPrep || IsResult) && !hasSettlement;
                stageButtons[i].Highlight(!controller.IsAdventureMode && i == controller.StageIndex);
            }
            for (int i = 0; i < factionButtons.Length && i < PlayerFactions.Length; i++)
            {
                factionButtons[i].Button.interactable = controller.CanSelectFaction && (!controller.IsAdventureMode || PlayerFactions[i] != "spell");
                factionButtons[i].Highlight(controller.SelectedFaction == PlayerFactions[i] && !controller.IsStressTest);
            }
            RefreshYears(view);
            RefreshAdventureControls();
            if (IsPrep) RefreshHand(view);
            RefreshControls(view);
            RefreshPortrait(view);
            RefreshGreedEconomy();
            RefreshTowerEconomy();
            if (hasSettlement && view.Phase == BattlePhase.Reward) RefreshRewards(view);
        }

        public void Draw(BattleViewState view)
        {
            Vector2 size = canvasRoot.rect.size;
            if (size != layoutSize && size.x > 0f && size.y > 0f) UpdateLayout(size);
            bool fighting = view.Phase == BattlePhase.Battle || controller.IsStressTest || hasSettlement;
            CameraBlend = Mathf.MoveTowards(CameraBlend, fighting ? 1f : 0f, Time.unscaledDeltaTime * 4.4f);
            float slide = Mathf.SmoothStep(0f, 1f, CameraBlend);
            hand.anchoredPosition = handPosition + Vector2.down * (size.y * hand.anchorMax.y * slide);
            campaign.anchoredPosition = campaignPosition + Vector2.up * (size.y * (1f - campaign.anchorMin.y) * slide);
            SetGroup(handGroup, 1f - slide, CanPlay);
            statusLabel.alpha = 1f - slide;
            SetGroup(campaignGroup, 1f - slide, (IsPrep || IsResult) && !hasSettlement);
            SetGroup(combatGroup, slide, fighting && !hasSettlement);
            if (fighting)
            {
                RefreshCombat(view.ArmyStrength);
                orders[0].Highlight(controller.Command == PrincessCommand.Retreat);
                orders[1].Highlight(controller.Command == PrincessCommand.Hold);
                orders[2].Highlight(controller.Command == PrincessCommand.Advance);
                speedOne.Highlight(controller.Speed == 1);
                speedTwo.Highlight(controller.Speed == 2);
                pause.Highlight(controller.IsPaused);
                string pauseText = controller.IsPaused ? L("继续", "Resume") : L("暂停", "Pause");
                if (pause.Label.text != pauseText) pause.Label.text = pauseText;
            }
            if (shownWave != view.WaveNumber) RefreshYears(view);
            RefreshGold(controller.View.Gold);
            RefreshGreedEconomy();
            RefreshTowerEconomy();
            RefreshPortrait(view);
            if (popLifetime > 0f)
            {
                popLifetime = Mathf.Max(0f, popLifetime - Time.unscaledDeltaTime);
                goldPop.anchoredPosition = Vector2.up * ((1f - popLifetime) * 46f);
                goldPopLabel.alpha = Mathf.Clamp01(popLifetime * 2f);
                if (popLifetime == 0f) goldPop.gameObject.SetActive(false);
            }
        }

        private void UpdateLayout(Vector2 size)
        {
            layoutSize = size;
            float widthScale = ReferenceAspect * size.y / size.x;
            float compact = Mathf.Min(1f, widthScale);
            ScaleHorizontal(years, yearsAnchors, compact, .5f);
            ScaleHorizontal(strength, strengthAnchors, compact, .5f);
            ScaleHorizontal(playback, playbackAnchors, compact, 1f);
            ScaleHorizontal(commandPanel, commandAnchors, compact, .5f);
            ScaleHorizontal(portraitRegion, portraitAnchors, compact, 0f);
            LayoutSettlement(controller.View.Phase, widthScale);
        }

        private void LayoutSettlement(BattlePhase phase, float widthScale = 1f)
        {
            float center = (resultAnchors.x + resultAnchors.y) * .5f;
            float halfWidth = Mathf.Min(.46f, (resultAnchors.y - resultAnchors.x) * .5f * widthScale);
            Vector2 y = phase == BattlePhase.Defeat ? defeatPanelY : phase == BattlePhase.Reward ? rewardPanelY : resultPanelY;
            resultCard.anchorMin = new Vector2(center - halfWidth, y.x);
            resultCard.anchorMax = new Vector2(center + halfWidth, y.y);
        }

        public void ShowSettlement(string status, bool final)
        {
            bool reward = controller.View.Phase == BattlePhase.Reward;
            hasSettlement = true;
            LayoutSettlement(controller.View.Phase, layoutSize.x > 0f ? ReferenceAspect * layoutSize.y / layoutSize.x : 1f);
            settlementScrim.color = new Color(0f, 0f, 0f, controller.View.Phase == BattlePhase.Defeat ? .34f : .54f);
            settlement.gameObject.SetActive(true);
            resultLabel.text = chinese && !string.IsNullOrEmpty(status) ? status : controller.View.Phase == BattlePhase.Defeat ? "Defeat" : final ? "Chapter complete" : "Wave complete";
            continueButton.Label.text = final && controller.IsAdventureMode ? L("重新冒险", "New adventure") :
                final ? L("继续 / 返回", "Continue / return") : L("进入下一年", "Next year");
            continueButton.Button.gameObject.SetActive(!reward);
            rewardPrompt.gameObject.SetActive(reward);
            rewardReroll.Button.gameObject.SetActive(reward);
            if (reward) RefreshRewards(controller.View);
            else foreach (UiButton button in rewardButtons) button.Button.gameObject.SetActive(false);
            Refresh();
        }

        private void RefreshRewards(BattleViewState view)
        {
            ReadOnlySpan<HandCardView> choices = view.RewardChoicesSpan;
            for (int i = 0; i < rewardButtons.Length; i++)
            {
                UiButton button = rewardButtons[i];
                button.Button.gameObject.SetActive(i < choices.Length);
                if (i >= choices.Length) continue;
                ref readonly HandCardView card = ref choices[i];
                button.Label.text = CardName(card.Name, card.Id) + "\n" + TypeText(card.Type);
                button.Background.color = Color.Lerp(ControlColor, TypeColor(card.Type), .22f);
            }
            int cost = controller.Session.Build.GetRewardRerollCost();
            rewardReroll.Label.SetText(L("重抽 {0} G", "Reroll {0} G"), cost);
            rewardReroll.Button.interactable = view.Gold >= cost;
        }

        public void ClearSettlement()
        {
            hasSettlement = false;
            settlement.gameObject.SetActive(false);
            page = 0;
            selectedHand = -1;
            Refresh();
        }

        private void RefreshYears(BattleViewState view)
        {
            shownWave = view.WaveNumber;
            yearLabel.text = $"{view.WaveNumber} / {view.WaveCount}   YEARS";
            int count = Mathf.Clamp(view.WaveCount, 1, yearNodes.Length);
            for (int i = 0; i < yearNodes.Length; i++)
            {
                Image node = yearNodes[i];
                node.gameObject.SetActive(i < count);
                if (i >= count) continue;
                float x = count == 1 ? .5f : Mathf.Lerp(.024f, .975f, i / (float)(count - 1));
                node.rectTransform.anchorMin = node.rectTransform.anchorMax = new Vector2(x, .5f);
                node.color = i + 1 == view.WaveNumber ? Gold : i + 1 < view.WaveNumber ? Mint : ControlColor;
                node.rectTransform.sizeDelta = i + 1 == view.WaveNumber ? new Vector2(17f, 17f) : new Vector2(12f, 12f);
            }
        }

        private void RefreshHand(BattleViewState view)
        {
            ReadOnlySpan<HandCardView> cards = view.HandSpan;
            page = Mathf.Clamp(page, 0, Mathf.Max(0, (cards.Length - 1) / CardsPerPage));
            int normalCount = view.OrdinaryHandCount;
            int temporaryCount = cards.Length - normalCount;
            handLabel.text = temporaryCount > 0 ? L($"常规 {normalCount} / 临时 {temporaryCount} · 先铭刻，常规剩2自动开战",
                    $"Normal {normalCount} / temp {temporaryCount} · inscribe before 2") :
                $"[{cards.Length}]  " + L("手牌 · 剩 2 张自动开战", "Hand · battle starts at 2");
            bool hasPages = cards.Length > CardsPerPage;
            previousPage.Button.gameObject.SetActive(hasPages);
            nextPage.Button.gameObject.SetActive(hasPages);
            previousPage.Button.interactable = page > 0;
            nextPage.Button.interactable = (page + 1) * CardsPerPage < cards.Length;
            cast.Button.gameObject.SetActive(CanPlay && TryGetHand(selectedHand, out HandCardView selected) && IsUntargeted(selected));
            finishPrep.Button.gameObject.SetActive(CanPlay && view.HasPrincess && normalCount <= 2);
            for (int slot = 0; slot < handTiles.Length; slot++)
            {
                int index = page * CardsPerPage + slot;
                HandTile tile = handTiles[slot];
                tile.Frame.gameObject.SetActive(index < cards.Length);
                if (index >= cards.Length) continue;
                ref readonly HandCardView card = ref cards[index];
                tile.Frame.name = "Card " + index;
                tile.Crest.color = card.IsTemporarySpell ? new Color32(185, 171, 255, 255) : TypeColor(card.Type);
                tile.Crest.sprite = card.Type == CardType.Princess ? circle : null;
                tile.Name.text = CardName(card.Name, card.Id);
                tile.Type.text = card.IsTemporarySpell ? L("临时 · 仅公主 · 不可回收", "Temporary · Princess only") :
                    TypeText(card.Type) + (card.Cost > 0 ? $"  {card.Cost} G" : "");
                tile.Background.color = index == selectedHand ? ActiveColor : ControlColor;
            }
        }

        private void RefreshControls(BattleViewState view)
        {
            RefreshGold(view.Gold);
            heal.Label.text = L("恢复", "Heal") + $"  {view.RefitCost} G";
            heal.Button.interactable = CanPlay && view.CanHeal && view.Gold >= view.RefitCost;
            statusLabel.text = chinese ? (string.IsNullOrEmpty(controller.Feedback) ? view.Status : controller.Feedback) ?? "" : "";
            RefreshTowerCardDetail();
        }

        private void RefreshGold(int gold)
        {
            if (shownGold == gold) return;
            shownGold = gold;
            coinLabel.SetText("{0} G", gold);
        }

        private void RefreshGreedEconomy()
        {
            if (greedEconomy == null || greedEconomyLabel == null) return;
            bool visible = controller.SelectedFaction == "greed" && !controller.IsStressTest;
            if (greedEconomy.gameObject.activeSelf != visible) greedEconomy.gameObject.SetActive(visible);
            if (!visible) return;
            BattleSim build = controller.Session.Build;
            int spent = build.TotalGoldSpent, golden = build.GoldenPrincessCount;
            int paid = build.LastUpkeepPaid, skipped = build.UpkeepSkippedLastWave;
            if (spent == shownSpent && golden == shownGolden && paid == shownUpkeepPaid && skipped == shownUpkeepSkipped) return;
            shownSpent = spent; shownGolden = golden; shownUpkeepPaid = paid; shownUpkeepSkipped = skipped;
            greedEconomyLabel.SetText(L("奉纳 {0} G  ·  金身名额 {1}\n本年维持 {2} G  ·  跳过 {3}",
                "Spent {0} G  ·  Golden slots {1}\nUpkeep {2} G  ·  Skipped {3}"), spent, golden, paid, skipped);
        }

        internal void ResetHandSelection()
        {
            selectedHand = -1;
            picked = hovered = null;
            page = 0;
            CancelDrag();
        }

        private void RefreshPortrait(BattleViewState view)
        {
            HandCardView card = default;
            bool offer = portraitHovered && CanPlay && TryGetHand(draggingHand, out card);
            bool recyclable = !card.IsTemporarySpell && (card.Type != CardType.Princess ||
                (view.HasPrincess && card.AllowPrincessStacking));
            PrincessExpression expression = PrincessExpression.Neutral;
            if (offer) expression = recyclable ? PrincessExpression.Smug : PrincessExpression.Annoyed;
            else if (view.Phase == BattlePhase.Defeat) expression = PrincessExpression.Cry;
            else if (hasSettlement) expression = PrincessExpression.Smug;
            else if (view.Princess is EntityFrame princess && princess.MaxHp > 0 && princess.Hp * 10 < princess.MaxHp * 3)
                expression = PrincessExpression.Cry;
            else if (view.Phase == BattlePhase.Battle) expression = PrincessExpression.Battle;
            bool towerPortrait = controller.SelectedFaction == "tower" && !controller.IsStressTest;
            if (portraitTitle != null)
            {
                if (portraitTitle.gameObject.activeSelf != towerPortrait) portraitTitle.gameObject.SetActive(towerPortrait);
                if (towerPortrait) portraitTitle.text = L("高塔公主", "Tower Princess");
            }
            if (towerPortrait)
            {
                Color theme = ColorUtility.TryParseHtmlString(view.ArmyStrength.FriendlyColor, out Color configured) ? configured : Mint;
                portrait.ShowPlaceholder(expression, circle, theme);
            }
            else portrait.Show(expression);
            bool validOffer = offer && recyclable;
            int hint = validOffer ? 2 : offer ? card.IsTemporarySpell ? 3 : 1 : 0;
            if (shownPortraitHint != hint || (validOffer && shownSellGold != view.WellSellGold))
            {
                shownPortraitHint = hint;
                shownSellGold = view.WellSellGold;
                if (validOffer) portraitHint.SetText("+{0} G", view.WellSellGold);
                else portraitHint.text = offer ? card.IsTemporarySpell ? L("临时法术不可回收", "Temporary spells cannot be sold") :
                    L("公主不可回收", "Keep the princess") : L("拖牌至此回收", "Drop a card here");
                portraitHint.color = validOffer ? Gold : offer ? Hostile : Muted;
            }
        }

        private void RefreshCombat(ArmyStrengthSummary stats)
        {
            if (stats.FriendlyActiveUnits != shownAlly || stats.FriendlyReserveUnits != shownReserve)
            {
                shownAlly = stats.FriendlyActiveUnits;
                shownReserve = stats.FriendlyReserveUnits;
                allyLabel.SetText(L("我方 {0} + {1}", "Allies {0} + {1}"), shownAlly, shownReserve);
            }
            if (stats.EnemyActiveUnits != shownEnemy || stats.EnemyPendingUnits != shownPending)
            {
                shownEnemy = stats.EnemyActiveUnits;
                shownPending = stats.EnemyPendingUnits;
                enemyLabel.SetText(L("敌方 {0} + {1}", "Enemies {0} + {1}"), shownEnemy, shownPending);
            }
            allyBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(stats.Ratio), 1f);
            allyBar.color = ColorUtility.TryParseHtmlString(stats.FriendlyColor, out Color allied) ? allied : Mint;
            enemyBar.color = ColorUtility.TryParseHtmlString(stats.EnemyColor, out Color enemy) ? enemy : Hostile;
        }

        private void PickHand(int index, int clicks)
        {
            if (!CanPlay || !TryGetHand(index, out HandCardView card)) return;
            picked = null;
            selectedHand = selectedHand == index && clicks == 1 ? -1 : index;
            if (clicks > 1 && IsUntargeted(card)) CastSelected();
            else Refresh();
        }
        public void HoverCamp(GridPos pos) { if (CanPlay || CanExpand) { hovered = pos; RefreshControls(controller.View); } }
        public void ExitCamp(GridPos pos) { if (hovered == pos) { hovered = null; RefreshControls(controller.View); } }
        public void DropOnCamp(GridPos pos)
        {
            if (CanPlay && draggingHand >= 0 && TryGetCell(pos, out CellView cell) && cell.IsUnlocked) PlayFromHand(draggingHand, pos);
        }
        public void ClickCamp(GridPos pos)
        {
            if (!TryGetCell(pos, out CellView cell)) return;
            if (CanExpand) { if (cell.CanUnlock) RunAction(() => controller.Expand(pos)); return; }
            if (!CanPlay || !cell.IsUnlocked) return;
            if (selectedHand >= 0) PlayFromHand(selectedHand, pos);
            else { picked = string.IsNullOrEmpty(cell.CardId) || picked == pos ? null : pos; RefreshControls(controller.View); }
        }

        private void BeginDrag(int index, Vector2 position)
        {
            if (!CanPlay || !TryGetHand(index, out HandCardView card)) return;
            draggingHand = selectedHand = index;
            picked = null;
            dragLabel.text = CardName(card.Name, card.Id);
            dragGhost.gameObject.SetActive(true);
            dragGhost.SetAsLastSibling();
            MoveGhost(position);
            RefreshHand(controller.View);
        }
        private void MoveGhost(Vector2 position)
        {
            if (!IsCardDragging || !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRoot, position, null, out Vector2 point)) return;
            Rect bounds = canvasRoot.rect;
            Vector2 halfSize = Vector2.Min(dragGhost.rect.size, bounds.size) * .5f;
            point += new Vector2(17f, 32f);
            dragGhost.anchoredPosition = new Vector2(Mathf.Clamp(point.x, bounds.xMin + halfSize.x, bounds.xMax - halfSize.x),
                Mathf.Clamp(point.y, bounds.yMin + halfSize.y, bounds.yMax - halfSize.y)) - bounds.center;
        }
        private void CancelDrag()
        {
            draggingHand = -1;
            portraitHovered = false;
            if (dragGhost != null) dragGhost.gameObject.SetActive(false);
        }
        private void PlayFromHand(int index, GridPos pos)
        {
            if (!CanPlay || !TryGetHand(index, out HandCardView card)) return;
            if (card.IsTemporarySpell && (!TryGetCell(pos, out CellView target) || target.CardId != "tower_princess"))
            {
                statusLabel.text = L("临时法术只能铭刻到高塔公主格", "Inscribe temporary spells on the Tower Princess cell");
                return;
            }
            selectedHand = -1;
            picked = null;
            CancelDrag();
            if (IsUntargeted(card)) RunAction(() => controller.PlayUntargetedTome(index));
            else RunAction(() => controller.Play(index, pos));
        }
        private void CastSelected()
        {
            int index = selectedHand;
            if (!CanPlay || !TryGetHand(index, out HandCardView card) || !IsUntargeted(card)) return;
            selectedHand = -1;
            picked = null;
            RunAction(() => controller.PlayUntargetedTome(index));
        }
        private void SellFromHand(int index)
        {
            if (!CanPlay || !TryGetHand(index, out _)) return;
            int previous = controller.View.Gold;
            selectedHand = -1;
            picked = null;
            CancelDrag();
            RunAction(() => controller.Sell(index));
            int earned = controller.View.Gold - previous;
            if (earned <= 0) return;
            goldPopLabel.SetText("+{0} G", earned);
            goldPopLabel.alpha = 1f;
            goldPop.anchoredPosition = Vector2.zero;
            popLifetime = 1f;
            goldPop.gameObject.SetActive(true);
        }
        private void ChangePage(int direction) { page += direction; RefreshHand(controller.View); }
        private void RunAction(Action action) { action(); Refresh(); }
        private bool TryGetCell(GridPos pos, out CellView match)
        {
            foreach (ref readonly CellView cell in controller.View.CellSpan) if (cell.Pos == pos) { match = cell; return true; }
            match = default;
            return false;
        }
        private bool TryGetHand(int index, out HandCardView card)
        {
            ReadOnlySpan<HandCardView> cards = controller.View.HandSpan;
            if (index >= 0 && index < cards.Length) { card = cards[index]; return true; }
            card = default;
            return false;
        }
        private static bool IsUntargeted(HandCardView card) => card.Type == CardType.Tome &&
            (card.Effect == "heal" || card.Effect == "recruit" || card.Effect == "wave_buff");
        private void InitializeFont(TMP_FontAsset fallback)
        {
            string[] candidates = { "Microsoft YaHei", "Noto Sans CJK SC", "DengXian", "SimHei", "PingFang SC" };
            string[] installed = Font.GetOSInstalledFontNames();
            foreach (string family in candidates)
            {
                if (Array.IndexOf(installed, family) < 0) continue;
                generatedFont = TMP_FontAsset.CreateFontAsset(family, "Regular", 90);
                if (generatedFont != null) break;
            }
            chinese = generatedFont != null;
            FontAsset = chinese ? generatedFont : fallback;
        }
        private string CardName(string name, string id) => chinese && !string.IsNullOrEmpty(name) ? name : (id ?? "").Replace('_', ' ');
        private string L(string zh, string en) => chinese ? zh : en;
        private string TypeText(CardType type) => type switch
        {
            CardType.Princess => L("公主", "Princess"), CardType.Troop => L("军阵", "Troops"),
            CardType.Tower => L("防御塔", "Tower"), CardType.Building => L("建筑", "Building"),
            CardType.Enchantment => L("附魔", "Rune"), _ => L("典籍", "Tome")
        };
        private static Color TypeColor(CardType type) => type switch
        {
            CardType.Princess => Gold, CardType.Tower => new Color32(246, 156, 108, 255),
            CardType.Building => new Color32(184, 209, 124, 255), CardType.Enchantment => new Color32(213, 167, 243, 255),
            CardType.Tome => new Color32(135, 194, 249, 255), _ => Mint
        };
        private static Vector2 Horizontal(RectTransform panel) => new Vector2(panel.anchorMin.x, panel.anchorMax.x);
        private static void ScaleHorizontal(RectTransform panel, Vector2 anchors, float scale, float alignment)
        {
            float center = Mathf.Lerp(anchors.x, anchors.y, alignment);
            panel.anchorMin = new Vector2(center + (anchors.x - center) * scale, panel.anchorMin.y);
            panel.anchorMax = new Vector2(center + (anchors.y - center) * scale, panel.anchorMax.y);
        }
        private static void SetGroup(CanvasGroup group, float alpha, bool input)
        {
            if (group.alpha != alpha) group.alpha = alpha;
            if (group.interactable != input) group.interactable = input;
            if (group.blocksRaycasts != input) group.blocksRaycasts = input;
        }
        private void OnDestroy()
        {
            if (FontAsset == generatedFont) FontAsset = null;
            if (generatedFont != null) Destroy(generatedFont);
        }
    }
}
