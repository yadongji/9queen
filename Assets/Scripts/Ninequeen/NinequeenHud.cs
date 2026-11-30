using System;
using Ninequeen.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    public sealed class NinequeenHud : MonoBehaviour
    {
        private const int CardsPerPage = 6;
        private static readonly Color TextColor = new Color32(242, 247, 249, 255);
        private static readonly Color Muted = new Color32(164, 190, 199, 255);
        private static readonly Color PanelColor = new Color32(13, 25, 33, 246);
        private static readonly Color ControlColor = new Color32(37, 57, 66, 255);
        private static readonly Color TileEmpty = new Color32(25, 43, 52, 255);
        private static readonly Color TileLocked = new Color32(20, 29, 36, 255);
        private static readonly Color TileUnlockable = new Color32(92, 68, 35, 255);
        private static readonly Color TileUnlockHovered = new Color32(132, 94, 42, 255);
        private static readonly Color TileStackable = new Color32(38, 79, 68, 255);
        private static readonly Color ActiveColor = new Color32(32, 112, 101, 255);
        private static readonly Color Mint = new Color32(107, 238, 201, 255);
        private static readonly Color Gold = new Color32(255, 211, 97, 255);
        private static readonly Color Hostile = new Color32(247, 120, 111, 255);

        private enum RefitMode { None, Move, Remove }

        private sealed class UiButton
        {
            public Button Button;
            public Image Background;
            public TextMeshProUGUI Label;

            public void Highlight(bool active) { Background.color = active ? ActiveColor : ControlColor; }
        }

        private sealed class BoardTile
        {
            public Image Background;
            public Image Crest;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Level;
            public TextMeshProUGUI Runes;
            public TextMeshProUGUI Count;
            public TextMeshProUGUI Lock;
            public NinequeenHudPointer Pointer;
            public CellView Data;
        }

        private sealed class HandTile
        {
            public RectTransform Frame;
            public Image Background;
            public Image Crest;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Type;
            public NinequeenHudPointer Pointer;
        }

        private readonly BoardTile[] boardTiles = new BoardTile[BattleGrid.MaxSize * BattleGrid.MaxSize];
        private readonly HandTile[] handTiles = new HandTile[CardsPerPage];
        private readonly Image[] yearNodes = new Image[24];
        private readonly UiButton[] orders = new UiButton[3];

        private NinequeenBattleController controller;
        private RectTransform canvasRoot;
        private RectTransform deployment;
        private RectTransform hand;
        private RectTransform campaign;
        private RectTransform combat;
        private RectTransform settlement;
        private RectTransform dragGhost;
        private RectTransform goldPop;
        private CanvasGroup deploymentGroup;
        private CanvasGroup handGroup;
        private CanvasGroup campaignGroup;
        private CanvasGroup combatGroup;
        private TextMeshProUGUI stageTitle;
        private TextMeshProUGUI yearLabel;
        private TextMeshProUGUI coinLabel;
        private TextMeshProUGUI helpLabel;
        private TextMeshProUGUI statusLabel;
        private TextMeshProUGUI handLabel;
        private TextMeshProUGUI allyLabel;
        private TextMeshProUGUI enemyLabel;
        private TextMeshProUGUI yearBattleLabel;
        private TextMeshProUGUI dragLabel;
        private TextMeshProUGUI goldPopLabel;
        private TextMeshProUGUI resultLabel;
        private Image allyBar;
        private Image enemyBar;
        private Image wellBackground;
        private UiButton reroll;
        private UiButton well;
        private UiButton heal;
        private UiButton move;
        private UiButton remove;
        private UiButton previousPage;
        private UiButton nextPage;
        private UiButton cast;
        private UiButton finishPrep;
        private UiButton speedOne;
        private UiButton speedTwo;
        private UiButton pause;
        private UiButton continueButton;
        private UiButton[] stageButtons;
        private Sprite circle;
        private Texture2D circleTexture;
        private TMP_FontAsset generatedFont;
        private bool chinese;
        private bool hasSettlement;
        private int page;
        private int selectedHand = -1;
        private int draggingHand = -1;
        private GridPos? hovered;
        private GridPos? picked;
        private RefitMode refitMode;
        private float popLifetime;
        private int shownAlly = -1;
        private int shownEnemy = -1;
        private int shownReserve = -1;
        private int shownPending = -1;
        private int shownBattleYear = -1;

        public static TMP_FontAsset FontAsset { get; private set; }
        public float CameraBlend { get; private set; }

        public GridPos? HighlightedCell
        {
            get
            {
                if (controller == null || hasSettlement || !IsPrep) return null;
                GridPos? position = hovered ?? picked;
                if (!position.HasValue) return null;
                foreach (ref readonly CellView cell in controller.View.CellSpan)
                    if (cell.Pos == position.Value && cell.ActualUnitCount > 0) return position;
                return null;
            }
        }

        private bool IsPrep => controller.View.Phase == BattlePhase.Build || controller.View.Phase == BattlePhase.Expand;
        private bool IsResult => controller.View.Phase == BattlePhase.Victory || controller.View.Phase == BattlePhase.Defeat;
        private bool CanPlay => controller.View.Phase == BattlePhase.Build && !hasSettlement && !controller.IsStressTest;
        private bool CanExpand => controller.View.Phase == BattlePhase.Expand && !hasSettlement && !controller.IsStressTest;

        public void Initialize(NinequeenBattleController owner)
        {
            controller = owner;
            InitializeFont();
            circle = CreateCircle();

            var canvasObject = new GameObject("Ninequeen HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            canvasRoot = (RectTransform)canvasObject.transform;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600f, 900f);
            scaler.matchWidthOrHeight = 0.5f;

            if (EventSystem.current == null)
            {
                var events = new GameObject("Ninequeen Event System", typeof(EventSystem), typeof(StandaloneInputModule));
                events.transform.SetParent(transform, false);
            }

            BuildDeployment();
            BuildCampaign();
            BuildHand();
            BuildCombat();
            BuildOverlays();
            Refresh();
            Draw(controller.View);
        }

        public void Refresh()
        {
            if (controller == null) return;
            BattleViewState view = controller.View;
            if (!CanPlay)
            {
                selectedHand = -1;
                CancelDrag();
                picked = null;
                if (!CanExpand) hovered = null;
                refitMode = RefitMode.None;
            }
            if (selectedHand >= view.HandSpan.Length) selectedHand = -1;
            if (picked.HasValue && (!TryGetCell(picked.Value, out CellView selectedCell) || !selectedCell.IsUnlocked))
                picked = null;
            stageTitle.text = chinese && !string.IsNullOrEmpty(view.StageTitle)
                ? view.StageTitle : $"Prologue 1-{controller.StageIndex + 1}";
            foreach (var button in stageButtons) button.Button.interactable = (IsPrep || IsResult) && !hasSettlement;
            if (controller.StageIndex >= 0 && controller.StageIndex < stageButtons.Length)
            {
                for (int i = 0; i < stageButtons.Length; i++)
                    stageButtons[i].Highlight(i == controller.StageIndex);
            }
            if (IsPrep || IsResult)
            {
                RefreshYears(view);
                RefreshBoard(view);
                if (IsPrep) RefreshHand(view);
            }
            RefreshControls(view);
        }

        public void Draw(BattleViewState view)
        {
            bool fighting = view.Phase == BattlePhase.Battle || controller.IsStressTest || hasSettlement;
            float desired = fighting ? 1f : 0f;
            CameraBlend = Mathf.MoveTowards(CameraBlend, desired, Time.unscaledDeltaTime * 4.4f);
            float slide = Mathf.SmoothStep(0f, 1f, CameraBlend);
            deployment.anchoredPosition = new Vector2(-520f * slide, 0f);
            hand.anchoredPosition = new Vector2(0f, -200f * slide);
            campaign.anchoredPosition = new Vector2(0f, 62f * slide);
            SetGroup(deploymentGroup, 1f - slide, IsPrep && !hasSettlement);
            SetGroup(handGroup, IsPrep || fighting ? 1f - slide : 0f, CanPlay);
            SetGroup(campaignGroup, 1f - slide, (IsPrep || IsResult) && !hasSettlement);
            SetGroup(combatGroup, slide, fighting && !hasSettlement);
            if (fighting)
            {
                RefreshCombat(view.ArmyStrength, view.WaveNumber);
                orders[0].Highlight(controller.Command == PrincessCommand.Retreat);
                orders[1].Highlight(controller.Command == PrincessCommand.Hold);
                orders[2].Highlight(controller.Command == PrincessCommand.Advance);
                speedOne.Highlight(controller.Speed == 1);
                speedTwo.Highlight(controller.Speed == 2);
                pause.Highlight(controller.IsPaused);
                string pauseText = controller.IsPaused ? L("继续", "Resume") : L("暂停", "Pause");
                if (pause.Label.text != pauseText) pause.Label.text = pauseText;
            }

            if (popLifetime > 0f)
            {
                popLifetime = Mathf.Max(0f, popLifetime - Time.unscaledDeltaTime);
                goldPop.anchoredPosition = new Vector2(0f, (1f - popLifetime) * 46f);
                goldPopLabel.alpha = Mathf.Clamp01(popLifetime * 2f);
                if (popLifetime == 0f) goldPop.gameObject.SetActive(false);
            }
        }

        public void ShowSettlement(string status, bool final)
        {
            hasSettlement = true;
            settlement.gameObject.SetActive(true);
            resultLabel.text = chinese && !string.IsNullOrEmpty(status)
                ? status : (final ? "Chapter complete" : "Wave complete");
            continueButton.Label.text = final ? L("继续 / 返回", "Continue / return") : L("进入下一年", "Next year");
            Refresh();
        }

        public void ClearSettlement()
        {
            hasSettlement = false;
            if (settlement != null) settlement.gameObject.SetActive(false);
            selectedHand = -1;
            page = 0;
            Refresh();
        }

        private void BuildDeployment()
        {
            deployment = Region("Deployment", canvasRoot, 0f, 0f, .326f, 1f);
            deploymentGroup = deployment.gameObject.AddComponent<CanvasGroup>();
            Fill(deployment, PanelColor, true);
            Fill(Region("Edge", deployment, .99f, 0f, 1f, 1f), ActiveColor);
            Label("Panel Title", deployment, .052f, .935f, .94f, .99f, L("领地布防", "Deployment"), 30, TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);

            RectTransform years = Region("Years", deployment, .055f, .841f, .943f, .925f);
            yearLabel = Label("Year Count", years, 0f, .51f, 1f, 1f, "", 21, TextAlignmentOptions.MidlineLeft, Gold, FontStyles.Bold);
            RectTransform timeline = Region("Year Track", years, 0f, 0f, 1f, .43f);
            Fill(Region("Timeline Line", timeline, .022f, .46f, .978f, .54f), ControlColor);
            for (int i = 0; i < yearNodes.Length; i++)
            {
                RectTransform node = Region("Year Node " + (i + 1), timeline, .5f, .5f, .5f, .5f);
                node.sizeDelta = new Vector2(15f, 15f);
                var image = Fill(node, Muted);
                image.sprite = circle;
                Fill(Region("Ring Center", node, .24f, .24f, .76f, .76f), PanelColor).sprite = circle;
                yearNodes[i] = image;
            }

            RectTransform boardArea = Region("Board Area", deployment, .045f, .318f, .955f, .821f);
            RectTransform board = Region("Board", boardArea, 0f, 0f, 1f, 1f);
            var aspect = board.gameObject.AddComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            aspect.aspectRatio = 1f;
            for (int y = 0; y < BattleGrid.MaxSize; y++)
                for (int x = 0; x < BattleGrid.MaxSize; x++)
                    boardTiles[y * BattleGrid.MaxSize + x] = MakeBoardTile(board, new GridPos(x, y));

            var economy = Region("Economy", deployment, .047f, .154f, .951f, .302f);
            well = MakeButton("Well", economy, 0f, .16f, .37f, .94f, L("水井\n拖牌卖出", "Well\nDrop to sell"), 23, () =>
            {
                if (selectedHand >= 0) SellFromHand(selectedHand);
            });
            wellBackground = well.Background;
            var wellPointer = well.Button.gameObject.AddComponent<NinequeenHudPointer>();
            wellPointer.Drop = () => { if (draggingHand >= 0) SellFromHand(draggingHand); };
            wellPointer.Over = () => { if (draggingHand >= 0) wellBackground.color = ActiveColor; };
            wellPointer.Out = () => wellBackground.color = ControlColor;
            coinLabel = Label("Gold", economy, .4f, .52f, 1f, .96f, "", 26, TextAlignmentOptions.MidlineLeft, Gold, FontStyles.Bold);
            reroll = MakeButton("Reroll", economy, .4f, .16f, 1f, .49f, "", 21, () => RunAction(controller.Reroll));

            RectTransform refit = Region("Refit", deployment, .047f, .087f, .951f, .153f);
            heal = MakeButton("Refit Heal", refit, 0f, 0f, .316f, .94f, "", 18, () => RunAction(controller.Heal));
            move = MakeButton("Refit Move", refit, .342f, 0f, .658f, .94f, "", 18, () => EnterRefit(RefitMode.Move));
            remove = MakeButton("Refit Remove", refit, .684f, 0f, 1f, .94f, "", 18, () => EnterRefit(RefitMode.Remove));
            helpLabel = Label("Input Hint", deployment, .052f, .049f, .95f, .085f, "", 16, TextAlignmentOptions.MidlineLeft, Mint);
            statusLabel = Label("Status", deployment, .052f, .007f, .95f, .05f, "", 16, TextAlignmentOptions.MidlineLeft, Muted);
        }

        private BoardTile MakeBoardTile(RectTransform board, GridPos pos)
        {
            const float size = BattleGrid.MaxSize;
            RectTransform frame = Region($"Cell {pos.X} {pos.Y}", board,
                pos.X / size, 1f - (pos.Y + 1) / size, (pos.X + 1) / size, 1f - pos.Y / size, 3f);
            var tile = new BoardTile { Background = Fill(frame, TileEmpty, true) };
            var crest = Region("Type", frame, .075f, .61f, .25f, .8f);
            tile.Crest = Fill(crest, Mint);
            tile.Name = Label("Card Name", frame, .065f, .30f, .94f, .61f, "", 19, TextAlignmentOptions.Center, TextColor, FontStyles.Bold);
            tile.Level = Label("Level", frame, .28f, .63f, .94f, .94f, "", 14, TextAlignmentOptions.MidlineRight, Muted);
            tile.Runes = Label("Enchantments", frame, .06f, .035f, .48f, .27f, "", 13, TextAlignmentOptions.MidlineLeft, Mint);
            tile.Count = Label("Unit Count", frame, .47f, .022f, .94f, .29f, "", 20, TextAlignmentOptions.MidlineRight, Gold, FontStyles.Bold);
            tile.Lock = Label("Lock", frame, .06f, .21f, .94f, .79f, "", 23, TextAlignmentOptions.Center, Muted, FontStyles.Bold);
            tile.Pointer = frame.gameObject.AddComponent<NinequeenHudPointer>();
            tile.Pointer.Over = () => HoverCell(pos);
            tile.Pointer.Out = () => ExitCell(pos);
            tile.Pointer.Click = clicks => SelectCell(pos);
            tile.Pointer.Drop = () => { if (draggingHand >= 0 && tile.Data.IsUnlocked) PlayFromHand(draggingHand, pos); };
            return tile;
        }

        private void BuildCampaign()
        {
            campaign = Region("Campaign", canvasRoot, .341f, .923f, .983f, .989f);
            campaignGroup = campaign.gameObject.AddComponent<CanvasGroup>();
            Fill(campaign, PanelColor);
            stageTitle = Label("Stage Title", campaign, .025f, .06f, .47f, .94f, "", 25, TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);
            int count = Mathf.Max(1, controller.StageCount);
            stageButtons = new UiButton[count];
            for (int i = 0; i < count; i++)
            {
                int index = i;
                float start = .49f + i * (.31f / count);
                float end = .49f + (i + 1) * (.31f / count) - .012f;
                string number = $"1-{i + 1}";
                stageButtons[i] = MakeButton("Stage " + (i + 1), campaign, start, .19f, end, .81f, number, 19,
                    () => RunAction(() => controller.StartStage(index)));
            }
            MakeButton("Stress Test", campaign, .818f, .18f, .979f, .82f, "500 v 500", 19, () => RunAction(controller.StartStressTest));
        }

        private void BuildHand()
        {
            hand = Region("Hand", canvasRoot, .342f, .022f, .981f, .196f);
            handGroup = hand.gameObject.AddComponent<CanvasGroup>();
            Fill(hand, PanelColor);
            handLabel = Label("Hand Label", hand, .025f, .745f, .48f, .978f, "", 23, TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);
            finishPrep = MakeButton("Finish Prep", hand, .482f, .763f, .603f, .956f, L("开战", "Start"), 18,
                () => RunAction(controller.TryFinishPrep));
            cast = MakeButton("Cast Tome", hand, .615f, .763f, .737f, .956f, L("施放", "Cast"), 18, CastSelected);
            previousPage = MakeButton("Previous Cards", hand, .831f, .763f, .889f, .956f, "<", 19, () => ChangePage(-1));
            nextPage = MakeButton("Next Cards", hand, .906f, .763f, .965f, .956f, ">", 19, () => ChangePage(1));
            for (int i = 0; i < handTiles.Length; i++)
            {
                int slot = i;
                float start = .025f + i * (.95f / CardsPerPage);
                float end = .025f + (i + 1) * (.95f / CardsPerPage) - .012f;
                var frame = Region("Card Slot " + i, hand, start, .082f, end, .72f);
                var tile = new HandTile { Frame = frame, Background = Fill(frame, ControlColor, true) };
                tile.Crest = Fill(Region("Type", frame, .085f, .67f, .22f, .88f), Mint);
                tile.Name = Label("Card Name", frame, .08f, .33f, .94f, .67f, "", 21, TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);
                tile.Type = Label("Card Type", frame, .08f, .06f, .94f, .32f, "", 15, TextAlignmentOptions.MidlineLeft, Muted);
                tile.Pointer = frame.gameObject.AddComponent<NinequeenHudPointer>();
                tile.Pointer.Click = clicks => PickHand(page * CardsPerPage + slot, clicks);
                tile.Pointer.Begin = position => BeginDrag(page * CardsPerPage + slot, position);
                tile.Pointer.Drag = MoveGhost;
                tile.Pointer.End = CancelDrag;
                handTiles[i] = tile;
            }
        }

        private void BuildCombat()
        {
            combat = Region("Combat HUD", canvasRoot, 0f, 0f, 1f, 1f);
            combatGroup = combat.gameObject.AddComponent<CanvasGroup>();

            RectTransform strength = Region("Army Strength", combat, .265f, .875f, .735f, .979f);
            Fill(strength, PanelColor);
            yearBattleLabel = Label("Battle Year", strength, .335f, .60f, .665f, .956f, "", 19, TextAlignmentOptions.Center, Gold, FontStyles.Bold);
            allyLabel = Label("Friendly Strength", strength, .04f, .47f, .425f, .91f, "", 19, TextAlignmentOptions.MidlineLeft, TextColor);
            enemyLabel = Label("Enemy Strength", strength, .575f, .47f, .96f, .91f, "", 19, TextAlignmentOptions.MidlineRight, TextColor);
            var track = Region("Strength Track", strength, .04f, .178f, .96f, .44f);
            enemyBar = Fill(Region("Enemy Pool", track, 0f, 0f, 1f, 1f), Hostile);
            allyBar = Fill(Region("Friendly Pool", track, 0f, 0f, .5f, 1f), Mint);

            RectTransform playback = Region("Playback", combat, .766f, .904f, .979f, .979f);
            Fill(playback, PanelColor);
            speedOne = MakeButton("Speed 1x", playback, .05f, .15f, .298f, .85f, "1x", 20, () => controller.SetSpeed(1));
            speedTwo = MakeButton("Speed 2x", playback, .325f, .15f, .573f, .85f, "2x", 20, () => controller.SetSpeed(2));
            pause = MakeButton("Pause", playback, .60f, .15f, .953f, .85f, L("暂停", "Pause"), 20, controller.TogglePause);

            RectTransform command = Region("Princess Commands", combat, .278f, .039f, .722f, .147f);
            Fill(command, PanelColor);
            orders[0] = MakeButton("Retreat", command, .02f, .13f, .328f, .87f, L("后退  A / ←", "Retreat  A / Left"), 27,
                () => controller.SetCommand(PrincessCommand.Retreat));
            orders[1] = MakeButton("Hold", command, .346f, .13f, .654f, .87f, L("停止  S / ↓", "Hold  S / Down"), 27,
                () => controller.SetCommand(PrincessCommand.Hold));
            orders[2] = MakeButton("Advance", command, .672f, .13f, .980f, .87f, L("前进  D / →", "Advance  D / Right"), 27,
                () => controller.SetCommand(PrincessCommand.Advance));
        }

        private void BuildOverlays()
        {
            settlement = Region("Settlement", canvasRoot, 0f, 0f, 1f, 1f);
            Fill(settlement, new Color(0f, 0f, 0f, .54f), true);
            var card = Region("Result", settlement, .289f, .335f, .71f, .665f);
            Fill(card, PanelColor, true);
            resultLabel = Label("Result Text", card, .075f, .37f, .925f, .9f, "", 35,
                TextAlignmentOptions.Center, TextColor, FontStyles.Bold);
            continueButton = MakeButton("Continue", card, .25f, .108f, .75f, .342f, L("继续", "Continue"), 27,
                controller.ContinueSettlement);
            settlement.gameObject.SetActive(false);

            dragGhost = Region("Dragged Card", canvasRoot, .5f, .5f, .5f, .5f);
            dragGhost.sizeDelta = new Vector2(145f, 59f);
            Fill(dragGhost, ActiveColor);
            dragLabel = Label("Dragged Card Name", dragGhost, .07f, .09f, .93f, .91f, "", 21, TextAlignmentOptions.Center, TextColor, FontStyles.Bold);
            dragGhost.gameObject.SetActive(false);
            goldPop = Region("Well Gold Popup", canvasRoot, .15f, .248f, .15f, .248f);
            goldPop.sizeDelta = new Vector2(155f, 53f);
            goldPopLabel = Label("Gold Gain", goldPop, 0f, 0f, 1f, 1f, "", 36, TextAlignmentOptions.Center, Gold, FontStyles.Bold);
            goldPop.gameObject.SetActive(false);
        }

        private void RefreshYears(BattleViewState view)
        {
            yearLabel.text = $"{view.WaveNumber} / {view.WaveCount}   YEARS";
            int count = Mathf.Clamp(view.WaveCount, 1, yearNodes.Length);
            for (int i = 0; i < yearNodes.Length; i++)
            {
                Image node = yearNodes[i];
                node.gameObject.SetActive(i < count);
                if (i >= count) continue;
                float x = count == 1 ? .5f : Mathf.Lerp(.024f, .975f, i / (float)(count - 1));
                RectTransform position = node.rectTransform;
                position.anchorMin = position.anchorMax = new Vector2(x, .5f);
                node.color = i + 1 == view.WaveNumber ? Gold : i + 1 < view.WaveNumber ? Mint : ControlColor;
                position.sizeDelta = i + 1 == view.WaveNumber ? new Vector2(21f, 21f) : new Vector2(15f, 15f);
            }
        }

        private void RefreshBoard(BattleViewState view)
        {
            foreach (ref readonly CellView cell in view.CellSpan)
            {
                BoardTile tile = boardTiles[cell.Pos.Y * BattleGrid.MaxSize + cell.Pos.X];
                tile.Data = cell;
                bool occupied = !string.IsNullOrEmpty(cell.CardId);
                tile.Crest.gameObject.SetActive(occupied);
                tile.Crest.color = TypeColor(cell.Type);
                tile.Crest.sprite = cell.Type == CardType.Princess ? circle : null;
                tile.Name.text = occupied ? CardName(cell.Name, cell.CardId) : "";
                tile.Count.text = cell.ActualUnitCount > 0 ? $"×{cell.ActualUnitCount}" : "";
                tile.Runes.text = cell.EnchantCount > 0 ? L("符", "R") + $" {cell.EnchantCount}" : "";
            }
            RefreshTileHighlights();
        }

        private void RefreshTileHighlights()
        {
            int handIndex = draggingHand >= 0 ? draggingHand : selectedHand;
            bool hasCard = TryGetHand(handIndex, out HandCardView card);
            bool stackingCard = hasCard && IsStackingType(card.Type);
            bool cross = hasCard && card.Type == CardType.Tome && card.Effect == "cross_banner" &&
                hovered.HasValue && TryGetCell(hovered.Value, out CellView target) && target.IsUnlocked;
            bool expanding = CanExpand;
            foreach (BoardTile tile in boardTiles)
            {
                CellView cell = tile.Data;
                GridPos pos = cell.Pos;
                bool center = hovered == pos;
                bool unlockable = expanding && cell.CanUnlock;
                tile.Background.raycastTarget = cell.IsUnlocked || unlockable;
                tile.Lock.gameObject.SetActive(!cell.IsUnlocked);
                if (!cell.IsUnlocked)
                {
                    tile.Lock.text = unlockable ? "+" : L("锁定", "Locked");
                    tile.Lock.color = unlockable ? Gold : Muted;
                    tile.Background.color = unlockable ? (center ? TileUnlockHovered : TileUnlockable) : TileLocked;
                    tile.Level.text = "";
                    continue;
                }

                bool occupied = !string.IsNullOrEmpty(cell.CardId);
                bool stackable = stackingCard && cell.CardId == card.Id && cell.Type == card.Type && cell.Level < cell.MaxLevel;
                if (stackable) tile.Level.SetText("Lv {0} → {1}", cell.Level, cell.Level + 1);
                else if (occupied) tile.Level.SetText("Lv {0}", cell.Level);
                else tile.Level.text = "";
                tile.Level.color = stackable ? Mint : Muted;

                bool crossNeighbor = cross &&
                    Mathf.Abs(pos.X - hovered.Value.X) + Mathf.Abs(pos.Y - hovered.Value.Y) == 1;
                if (picked == pos || (center && !expanding && (!stackingCard || !occupied || stackable)))
                    tile.Background.color = ActiveColor;
                else if (stackable) tile.Background.color = TileStackable;
                else if (crossNeighbor) tile.Background.color = new Color32(43, 84, 72, 255);
                else tile.Background.color = occupied ? ControlColor : TileEmpty;
            }
        }

        private void RefreshHand(BattleViewState view)
        {
            ReadOnlySpan<HandCardView> cards = view.HandSpan;
            page = Mathf.Clamp(page, 0, Mathf.Max(0, (cards.Length - 1) / CardsPerPage));
            handLabel.text = $"[{cards.Length}]  " + L("手牌 · 剩 2 张自动开战", "Hand · battle starts at 2");
            bool hasPages = cards.Length > CardsPerPage;
            previousPage.Button.gameObject.SetActive(hasPages);
            nextPage.Button.gameObject.SetActive(hasPages);
            previousPage.Button.interactable = page > 0;
            nextPage.Button.interactable = (page + 1) * CardsPerPage < cards.Length;
            cast.Button.gameObject.SetActive(CanPlay && TryGetHand(selectedHand, out HandCardView selected) && IsUntargeted(selected));
            finishPrep.Button.gameObject.SetActive(CanPlay && view.HasPrincess && cards.Length <= 2);
            for (int slot = 0; slot < handTiles.Length; slot++)
            {
                int index = page * CardsPerPage + slot;
                HandTile tile = handTiles[slot];
                bool visible = index < cards.Length;
                tile.Frame.gameObject.SetActive(visible);
                if (!visible) continue;
                ref readonly HandCardView card = ref cards[index];
                tile.Frame.name = "Card " + index;
                tile.Crest.color = TypeColor(card.Type);
                tile.Crest.sprite = card.Type == CardType.Princess ? circle : null;
                tile.Name.text = CardName(card.Name, card.Id);
                string cost = card.Cost > 0 ? $"  {card.Cost} G" : "";
                tile.Type.text = TypeText(card.Type) + cost;
                tile.Background.color = index == selectedHand ? ActiveColor : ControlColor;
            }
        }

        private void RefreshControls(BattleViewState view)
        {
            coinLabel.text = $"{view.Gold} G";
            well.Label.text = L("水井", "Well") + $"\n+{view.WellSellGold} G";
            reroll.Label.text = L("重抽", "Reroll") + $"  {view.RerollCost} G";
            heal.Label.text = L("回血", "Heal") + $"\n{view.RefitCost} G";
            move.Label.text = L("移动", "Move") + $"\n{view.RefitCost} G";
            remove.Label.text = L("铲除", "Remove") + $"\n{view.RefitCost} G";
            well.Button.interactable = CanPlay;
            reroll.Button.interactable = CanPlay && view.Gold >= view.RerollCost;
            heal.Button.interactable = CanPlay && view.CanHeal && view.Gold >= view.RefitCost;
            move.Button.interactable = CanPlay && view.HasPrincess && view.Gold >= view.RefitCost;
            remove.Button.interactable = move.Button.interactable;
            move.Highlight(refitMode == RefitMode.Move);
            remove.Highlight(refitMode == RefitMode.Remove);
            helpLabel.text = GetHint(view);
            string feedback = string.IsNullOrEmpty(controller.Feedback) ? view.Status : controller.Feedback;
            statusLabel.text = chinese ? (feedback ?? "") : "";
        }

        private string GetHint(BattleViewState view)
        {
            if (view.Phase == BattlePhase.Expand) return L("点击带「+」的格子解锁领地", "Click a + tile to unlock it");
            if (!view.HasPrincess) return L("先把公主拖入棋盘", "Deploy the princess first");
            if (refitMode == RefitMode.Move) return picked.HasValue
                ? L("选择移动目标格", "Select an empty destination")
                : L("选择要移动的单位", "Select an occupied cell");
            if (refitMode == RefitMode.Remove) return L("选择要铲除的非公主单位", "Select a non-princess unit");
            if (TryGetHand(selectedHand, out HandCardView card))
                return IsStackingType(card.Type)
                    ? L("落到同卡格可叠牌升级", "Play onto a matching card to level it up")
                    : L("选择目标格或水井", "Select a cell or the Well");
            return L("拖牌布防，悬停棋盘查看军阵", "Drag cards to deploy. Hover to see the formation.");
        }

        private void RefreshCombat(ArmyStrengthSummary stats, int wave)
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
            if (shownBattleYear != wave)
            {
                shownBattleYear = wave;
                yearBattleLabel.SetText("YEAR {0}", wave);
            }
            allyBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(stats.Ratio), 1f);
            allyBar.color = ColorUtility.TryParseHtmlString(stats.FriendlyColor, out Color allied) ? allied : Mint;
            enemyBar.color = ColorUtility.TryParseHtmlString(stats.EnemyColor, out Color enemy) ? enemy : Hostile;
        }

        private void PickHand(int index, int clicks)
        {
            if (!CanPlay || !TryGetHand(index, out HandCardView card)) return;
            refitMode = RefitMode.None;
            picked = null;
            selectedHand = selectedHand == index && clicks == 1 ? -1 : index;
            if (clicks > 1 && IsUntargeted(card)) CastSelected();
            else Refresh();
        }

        private void HoverCell(GridPos pos)
        {
            if (!CanPlay && !CanExpand) return;
            hovered = pos;
            RefreshTileHighlights();
        }

        private void ExitCell(GridPos pos)
        {
            if (hovered != pos) return;
            hovered = null;
            RefreshTileHighlights();
        }

        private void SelectCell(GridPos pos)
        {
            if (!TryGetCell(pos, out CellView cell)) return;
            if (CanExpand)
            {
                if (cell.CanUnlock) RunAction(() => controller.Expand(pos));
                return;
            }
            if (!CanPlay || !cell.IsUnlocked) return;
            if (selectedHand >= 0)
            {
                PlayFromHand(selectedHand, pos);
                return;
            }
            bool occupied = !string.IsNullOrEmpty(cell.CardId);
            switch (refitMode)
            {
                case RefitMode.Move:
                    if (!picked.HasValue) { if (occupied) picked = pos; }
                    else if (picked.Value != pos)
                    {
                        GridPos from = picked.Value;
                        ResetSelection();
                        RunAction(() => controller.Move(from, pos));
                        return;
                    }
                    break;
                case RefitMode.Remove:
                    if (!occupied) break;
                    ResetSelection();
                    RunAction(() => controller.Remove(pos));
                    return;
                default:
                    picked = occupied && picked != pos ? pos : (GridPos?)null;
                    break;
            }
            Refresh();
        }

        private void EnterRefit(RefitMode mode)
        {
            if (!CanPlay) return;
            selectedHand = -1;
            if (refitMode == mode) { ResetSelection(); Refresh(); return; }
            if (picked.HasValue && mode == RefitMode.Remove)
            {
                GridPos target = picked.Value;
                ResetSelection();
                RunAction(() => controller.Remove(target));
                return;
            }
            refitMode = mode;
            Refresh();
        }

        private void BeginDrag(int index, Vector2 position)
        {
            if (!CanPlay || !TryGetHand(index, out HandCardView card)) return;
            draggingHand = selectedHand = index;
            refitMode = RefitMode.None;
            picked = null;
            dragLabel.text = CardName(card.Name, card.Id);
            dragGhost.gameObject.SetActive(true);
            dragGhost.SetAsLastSibling();
            MoveGhost(position);
            RefreshHand(controller.View);
            RefreshTileHighlights();
        }

        private void MoveGhost(Vector2 position)
        {
            if (draggingHand < 0) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRoot, position, null, out Vector2 point))
                dragGhost.anchoredPosition = point + new Vector2(17f, 32f);
        }

        private void CancelDrag()
        {
            draggingHand = -1;
            if (dragGhost != null) dragGhost.gameObject.SetActive(false);
            if (wellBackground != null) wellBackground.color = ControlColor;
        }

        private void PlayFromHand(int index, GridPos pos)
        {
            if (!CanPlay || !TryGetHand(index, out HandCardView card)) return;
            ResetSelection();
            CancelDrag();
            if (IsUntargeted(card)) RunAction(() => controller.PlayUntargetedTome(index));
            else RunAction(() => controller.Play(index, pos));
        }

        private void CastSelected()
        {
            int index = selectedHand;
            if (!CanPlay || !TryGetHand(index, out HandCardView card) || !IsUntargeted(card)) return;
            ResetSelection();
            RunAction(() => controller.PlayUntargetedTome(index));
        }

        private void SellFromHand(int index)
        {
            if (!CanPlay || !TryGetHand(index, out _)) return;
            int previous = controller.View.Gold;
            ResetSelection();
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

        private void ChangePage(int direction)
        {
            page += direction;
            RefreshHand(controller.View);
        }

        private void ResetSelection()
        {
            picked = null;
            selectedHand = -1;
            refitMode = RefitMode.None;
        }

        private void RunAction(Action action)
        {
            action();
            Refresh();
        }

        private bool TryGetCell(GridPos pos, out CellView match)
        {
            foreach (ref readonly CellView cell in controller.View.CellSpan)
            {
                if (cell.Pos != pos) continue;
                match = cell;
                return true;
            }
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

        private static bool IsUntargeted(HandCardView card)
        {
            return card.Type == CardType.Tome &&
                (card.Effect == "heal" || card.Effect == "recruit" || card.Effect == "wave_buff");
        }

        private static bool IsStackingType(CardType type) =>
            type == CardType.Troop || type == CardType.Tower || type == CardType.Building;

        private void InitializeFont()
        {
            string[] candidates = { "Microsoft YaHei", "Noto Sans CJK SC", "DengXian", "SimHei", "PingFang SC" };
            string[] installed = Font.GetOSInstalledFontNames();
            foreach (string family in candidates)
            {
                if (Array.IndexOf(installed, family) < 0) continue;
                generatedFont = TMP_FontAsset.CreateFontAsset(family, "Regular", 60);
                if (generatedFont != null) break;
            }
            chinese = generatedFont != null;
            FontAsset = chinese ? generatedFont : TMP_Settings.defaultFontAsset;
        }

        private Sprite CreateCircle()
        {
            const int size = 32;
            circleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "HUD circle" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float radius = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude;
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(size * .5f - radius)));
                }
            circleTexture.SetPixels32(pixels);
            circleTexture.Apply(false, true);
            return Sprite.Create(circleTexture, new Rect(0f, 0f, size, size), new Vector2(.5f, .5f), 100f);
        }

        private string CardName(string name, string id)
        {
            if (chinese && !string.IsNullOrEmpty(name)) return name;
            return string.IsNullOrEmpty(id) ? "" : id.Replace('_', ' ');
        }

        private string L(string zh, string en) => chinese ? zh : en;

        private string TypeText(CardType type)
        {
            switch (type)
            {
                case CardType.Princess: return L("公主", "Princess");
                case CardType.Troop: return L("军阵", "Troops");
                case CardType.Tower: return L("防御塔", "Tower");
                case CardType.Building: return L("建筑", "Building");
                case CardType.Enchantment: return L("附魔", "Rune");
                default: return L("典籍", "Tome");
            }
        }

        private static Color TypeColor(CardType type)
        {
            switch (type)
            {
                case CardType.Princess: return Gold;
                case CardType.Tower: return new Color32(246, 156, 108, 255);
                case CardType.Building: return new Color32(184, 209, 124, 255);
                case CardType.Enchantment: return new Color32(213, 167, 243, 255);
                case CardType.Tome: return new Color32(135, 194, 249, 255);
                default: return Mint;
            }
        }

        private TextMeshProUGUI Label(string name, RectTransform parent, float x0, float y0, float x1, float y1,
            string text, float size, TextAlignmentOptions align, Color color, FontStyles style = FontStyles.Normal)
        {
            var frame = Region(name, parent, x0, y0, x1, y1);
            var label = frame.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = FontAsset;
            label.fontSize = size;
            label.fontSizeMin = Mathf.Max(10f, size * .56f);
            label.fontSizeMax = size;
            label.enableAutoSizing = true;
            label.fontStyle = style;
            label.alignment = align;
            label.overflowMode = TextOverflowModes.Truncate;
            label.richText = false;
            label.color = color;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        private UiButton MakeButton(string name, RectTransform parent, float x0, float y0, float x1, float y1,
            string text, float size, Action onClick)
        {
            var frame = Region(name, parent, x0, y0, x1, y1);
            var image = Fill(frame, ControlColor, true);
            var button = frame.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.19f, 1.19f, 1.19f, 1);
            colors.pressedColor = new Color(.74f, .88f, .86f, 1);
            colors.disabledColor = new Color(.50f, .56f, .61f, .68f);
            button.colors = colors;
            Navigation navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;
            button.onClick.AddListener(() => onClick());
            return new UiButton
            {
                Button = button,
                Background = image,
                Label = Label("Label", frame, .045f, .045f, .955f, .955f, text, size, TextAlignmentOptions.Center, TextColor, FontStyles.Bold)
            };
        }

        private static Image Fill(RectTransform frame, Color color, bool raycast = false)
        {
            var image = frame.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static RectTransform Region(string name, RectTransform parent, float x0, float y0, float x1, float y1,
            float margin = 0f)
        {
            var child = new GameObject(name, typeof(RectTransform));
            var frame = (RectTransform)child.transform;
            frame.SetParent(parent, false);
            frame.anchorMin = new Vector2(x0, y0);
            frame.anchorMax = new Vector2(x1, y1);
            frame.offsetMin = new Vector2(margin, margin);
            frame.offsetMax = new Vector2(-margin, -margin);
            return frame;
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
            if (circle != null) Destroy(circle);
            if (circleTexture != null) Destroy(circleTexture);
        }
    }

    internal sealed class NinequeenHudPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
    {
        public Action Over;
        public Action Out;
        public Action<int> Click;
        public Action<Vector2> Begin;
        public Action<Vector2> Drag;
        public Action End;
        public Action Drop;

        public void OnPointerEnter(PointerEventData eventData) => Over?.Invoke();
        public void OnPointerExit(PointerEventData eventData) => Out?.Invoke();
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Click?.Invoke(eventData.clickCount);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || Begin == null) return;
            eventData.eligibleForClick = false;
            Begin(eventData.position);
        }

        public void OnDrag(PointerEventData eventData) => Drag?.Invoke(eventData.position);
        public void OnEndDrag(PointerEventData eventData) => End?.Invoke();
        public void OnDrop(PointerEventData eventData) => Drop?.Invoke();
    }
}
