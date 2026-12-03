#if UNITY_EDITOR
using Ninequeen.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenHud
    {
        public void AuthorPrefab(Sprite circleSprite, int stageCount, Sprite portraitPlaceholder = null)
        {
            canvasRoot = (RectTransform)transform;
            circle = circleSprite;
            defaultFontTemplate = TMP_Settings.defaultFontAsset;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600f, 900f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            BuildTopBar(stageCount);
            BuildPortrait(portraitPlaceholder);
            BuildHand();
            BuildCombat();
            BuildOverlays();
            SetGroup(combatGroup, 0f, false);
        }

        private void BuildTopBar(int stageCount)
        {
            economy = Region("Economy", canvasRoot, .015f, .916f, .225f, .984f);
            Fill(economy, PanelColor);
            coinLabel = Label("Gold", economy, .04f, .12f, .40f, .92f, "0 G", 28,
                TextAlignmentOptions.MidlineLeft, Gold, FontStyles.Bold);
            heal = MakeButton("Refit Heal", economy, .43f, .13f, .97f, .87f, "Heal 10 G", 20);
            RectTransform potion = Region("Potion Icon Slot", (RectTransform)heal.Button.transform, .03f, .16f, .15f, .84f);
            Fill(potion, Mint).sprite = circle;
            heal.Label.rectTransform.anchorMin = new Vector2(.18f, .045f);

            years = Region("Years", canvasRoot, .27f, .923f, .73f, .987f);
            Fill(years, PanelColor);
            yearLabel = Label("Year Count", years, .04f, .44f, .96f, .98f, "YEARS", 22,
                TextAlignmentOptions.Center, Gold, FontStyles.Bold);
            RectTransform timeline = Region("Year Track", years, .035f, .04f, .965f, .45f);
            Fill(Region("Timeline Line", timeline, .022f, .46f, .978f, .54f), ControlColor);
            for (int i = 0; i < yearNodes.Length; i++)
            {
                RectTransform node = Region("Year Node " + (i + 1), timeline, .5f, .5f, .5f, .5f);
                node.sizeDelta = new Vector2(12f, 12f);
                var image = Fill(node, Muted);
                image.sprite = circle;
                Fill(Region("Ring Center", node, .24f, .24f, .76f, .76f), PanelColor).sprite = circle;
                yearNodes[i] = image;
            }

            campaign = Region("Campaign", canvasRoot, .765f, .795f, .985f, .91f);
            campaignGroup = campaign.gameObject.AddComponent<CanvasGroup>();
            Fill(campaign, PanelColor);
            stageTitle = Label("Stage Title", campaign, .04f, .74f, .96f, .98f, "", 18,
                TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);
            stageButtons = new UiButton[stageCount];
            for (int i = 0; i < stageCount; i++)
            {
                float start = .03f + i * .16f;
                stageButtons[i] = MakeButton("Stage " + (i + 1), campaign, start, .05f, start + .14f, .32f, $"1-{i + 1}", 16);
            }
            stressButton = MakeButton("Stress Test", campaign, .54f, .05f, .97f, .32f, "500 v 500", 16);
            factionButtons = new UiButton[PlayerFactions.Length];
            for (int i = 0; i < factionButtons.Length; i++)
            {
                float width = .94f / factionButtons.Length;
                float start = .03f + i * width;
                factionButtons[i] = MakeButton("Faction " + PlayerFactions[i], campaign, start, .39f, start + width - .015f, .67f,
                    PlayerFactions[i], 16);
            }
            greedEconomy = Region("Greed Economy", canvasRoot, .015f, .846f, .225f, .908f);
            Fill(greedEconomy, PanelColor);
            greedEconomyLabel = Label("Greed Ledger", greedEconomy, .04f, .08f, .96f, .92f, "", 16,
                TextAlignmentOptions.MidlineLeft, Gold);
            greedEconomy.gameObject.SetActive(false);
            towerEconomy = Region("Tower Economy", canvasRoot, .015f, .846f, .225f, .908f);
            Fill(towerEconomy, PanelColor);
            towerEconomyLabel = Label("Tower Ledger", towerEconomy, .04f, .08f, .96f, .92f, "", 16,
                TextAlignmentOptions.MidlineLeft, new Color32(185, 198, 255, 255));
            towerEconomy.gameObject.SetActive(false);
        }

        private void BuildPortrait(Sprite placeholder)
        {
            portraitRegion = Region("Princess Portrait", canvasRoot, .012f, .02f, .225f, .31f);
            Fill(portraitRegion, Color.clear, true);
            portraitPointer = portraitRegion.gameObject.AddComponent<NinequeenHudPointer>();
            RectTransform art = Region("Portrait Art", portraitRegion, .035f, .17f, .965f, .98f);
            art.gameObject.AddComponent<RectMask2D>();
            Image image = Fill(Region("Portrait Image", art, 0f, 0f, 1f, 1f), Color.white);
            image.rectTransform.pivot = new Vector2(.5f, 0f);
            image.rectTransform.offsetMin = Vector2.zero;
            image.rectTransform.offsetMax = Vector2.zero;
            image.sprite = placeholder;
            image.preserveAspect = true;
            portrait = portraitRegion.gameObject.AddComponent<NinequeenPrincessPortrait>();
            portrait.Author(image, placeholder);
            portraitTitle = Label("Portrait Title", portraitRegion, .04f, .82f, .96f, .98f, "", 24,
                TextAlignmentOptions.Center, TextColor, FontStyles.Bold);
            portraitTitle.gameObject.SetActive(false);
            portraitHint = Label("Feed Hint", portraitRegion, .04f, .015f, .96f, .16f, "Drop a card here", 21,
                TextAlignmentOptions.Center, Muted, FontStyles.Bold);
        }

        private void BuildHand()
        {
            hand = Region("Hand", canvasRoot, .245f, .02f, .985f, .205f);
            handGroup = hand.gameObject.AddComponent<CanvasGroup>();
            Fill(hand, PanelColor);
            handLabel = Label("Hand Label", hand, .022f, .745f, .48f, .978f, "", 23,
                TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);
            finishPrep = MakeButton("Finish Prep", hand, .482f, .763f, .603f, .956f, "Start", 18);
            cast = MakeButton("Cast Tome", hand, .615f, .763f, .737f, .956f, "Cast", 18);
            previousPage = MakeButton("Previous Cards", hand, .831f, .763f, .889f, .956f, "<", 19);
            nextPage = MakeButton("Next Cards", hand, .906f, .763f, .965f, .956f, ">", 19);
            for (int i = 0; i < handTiles.Length; i++)
            {
                float start = .022f + i * (.956f / CardsPerPage);
                float end = .022f + (i + 1) * (.956f / CardsPerPage) - .01f;
                RectTransform frame = Region("Card Slot " + i, hand, start, .07f, end, .72f);
                var tile = new HandTile { Frame = frame, Background = Fill(frame, ControlColor, true) };
                tile.Crest = Fill(Region("Type", frame, .08f, .69f, .2f, .88f), Mint);
                tile.Name = Label("Card Name", frame, .08f, .33f, .94f, .67f, "", 21,
                    TextAlignmentOptions.MidlineLeft, TextColor, FontStyles.Bold);
                tile.Type = Label("Card Type", frame, .08f, .06f, .94f, .32f, "", 15,
                    TextAlignmentOptions.MidlineLeft, Muted);
                tile.Pointer = frame.gameObject.AddComponent<NinequeenHudPointer>();
                handTiles[i] = tile;
            }
            statusLabel = Label("Status", canvasRoot, .245f, .212f, .985f, .246f, "", 16,
                TextAlignmentOptions.MidlineLeft, Muted);
        }

        private void BuildCombat()
        {
            RectTransform combat = Region("Combat HUD", canvasRoot, 0f, 0f, 1f, 1f);
            combatGroup = combat.gameObject.AddComponent<CanvasGroup>();
            strength = Region("Army Strength", combat, .27f, .844f, .73f, .915f);
            Fill(strength, PanelColor);
            allyLabel = Label("Friendly Strength", strength, .04f, .47f, .47f, .96f, "", 18,
                TextAlignmentOptions.MidlineLeft, TextColor);
            enemyLabel = Label("Enemy Strength", strength, .53f, .47f, .96f, .96f, "", 18,
                TextAlignmentOptions.MidlineRight, TextColor);
            RectTransform track = Region("Strength Track", strength, .04f, .13f, .96f, .42f);
            enemyBar = Fill(Region("Enemy Pool", track, 0f, 0f, 1f, 1f), Hostile);
            allyBar = Fill(Region("Friendly Pool", track, 0f, 0f, .5f, 1f), Mint);
            playback = Region("Playback", combat, .765f, .922f, .985f, .984f);
            Fill(playback, PanelColor);
            speedOne = MakeButton("Speed 1x", playback, .04f, .13f, .29f, .87f, "1x", 20);
            speedTwo = MakeButton("Speed 2x", playback, .32f, .13f, .57f, .87f, "2x", 20);
            pause = MakeButton("Pause", playback, .6f, .13f, .96f, .87f, "Pause", 20);
            commandPanel = Region("Princess Commands", combat, .30f, .04f, .80f, .14f);
            Fill(commandPanel, PanelColor);
            orders[0] = MakeButton("Retreat", commandPanel, .02f, .13f, .328f, .87f, "Retreat A / Left", 27);
            orders[1] = MakeButton("Hold", commandPanel, .346f, .13f, .654f, .87f, "Hold S / Down", 27);
            orders[2] = MakeButton("Advance", commandPanel, .672f, .13f, .98f, .87f, "Advance D / Right", 27);
        }

        private void BuildOverlays()
        {
            settlement = Region("Settlement", canvasRoot, 0f, 0f, 1f, 1f);
            settlementScrim = Fill(settlement, new Color(0f, 0f, 0f, .54f), true);
            resultCard = Region("Result", settlement, .19f, .255f, .81f, .745f);
            Fill(resultCard, PanelColor, true);
            resultLabel = Label("Result Text", resultCard, .075f, .68f, .925f, .97f, "", 31,
                TextAlignmentOptions.Center, TextColor, FontStyles.Bold);
            continueButton = MakeButton("Continue", resultCard, .25f, .11f, .75f, .33f, "Continue", 27);
            rewardPrompt = Label("Reward Prompt", resultCard, .06f, .55f, .94f, .68f,
                "Choose one for your hand. Discard the rest.", 25, TextAlignmentOptions.Center, Gold, FontStyles.Bold);
            for (int i = 0; i < rewardButtons.Length; i++)
            {
                float x = .06f + i * .3f;
                rewardButtons[i] = MakeButton($"Reward {i + 1}", resultCard, x, .20f, x + .28f, .52f, "", 23);
            }
            rewardReroll = MakeButton("Reward Reroll", resultCard, .36f, .045f, .64f, .155f, "Reroll 10 G", 21);
            settlement.gameObject.SetActive(false);
            dragGhost = Region("Dragged Card", canvasRoot, .5f, .5f, .5f, .5f);
            dragGhost.sizeDelta = new Vector2(145f, 59f);
            Fill(dragGhost, ActiveColor);
            dragLabel = Label("Dragged Card Name", dragGhost, .07f, .09f, .93f, .91f, "", 21,
                TextAlignmentOptions.Center, TextColor, FontStyles.Bold);
            dragGhost.gameObject.SetActive(false);
            goldPop = Region("Princess Gold Popup", portraitRegion, .5f, .8f, .5f, .8f);
            goldPop.sizeDelta = new Vector2(155f, 53f);
            goldPopLabel = Label("Gold Gain", goldPop, 0f, 0f, 1f, 1f, "", 36,
                TextAlignmentOptions.Center, Gold, FontStyles.Bold);
            goldPop.gameObject.SetActive(false);
        }
        private TextMeshProUGUI Label(string name, RectTransform parent, float x0, float y0, float x1, float y1,
            string text, float size, TextAlignmentOptions align, Color color, FontStyles style = FontStyles.Normal)
        {
            var frame = Region(name, parent, x0, y0, x1, y1);
            var label = frame.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = defaultFontTemplate;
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
            string text, float size)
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
    }
}
#endif
