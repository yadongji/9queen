using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenHud
    {
        private UiButton prologueMode;
        private UiButton adventureMode;

        // Version-compatible prefab binding: add these two controls once under the
        // existing anchored Canvas. Both resource providers share this same HUD.
        private void InitializeAdventureControls()
        {
            campaign.anchorMin = new Vector2(campaign.anchorMin.x, .745f);
            SetAdventureAnchors(stageTitle.rectTransform, .04f, .81f, .96f, .98f);
            for (int i = 0; i < factionButtons.Length; i++)
            {
                RectTransform rect = (RectTransform)factionButtons[i].Button.transform;
                SetAdventureAnchors(rect, rect.anchorMin.x, .57f, rect.anchorMax.x, .79f);
            }
            foreach (UiButton button in stageButtons)
            {
                RectTransform rect = (RectTransform)button.Button.transform;
                SetAdventureAnchors(rect, rect.anchorMin.x, .32f, rect.anchorMax.x, .53f);
            }
            RectTransform stress = (RectTransform)stressButton.Button.transform;
            SetAdventureAnchors(stress, stress.anchorMin.x, .32f, stress.anchorMax.x, .53f);
            prologueMode = CloneModeButton("Mode Prologue", .03f, .49f, L("序章测试", "Prologue"));
            adventureMode = CloneModeButton("Mode Adventure18", .51f, .97f, L("冒险 18年", "Adventure 18Y"));
            prologueMode.Button.onClick.AddListener(() => RunAction(() => controller.SelectAdventureMode(false)));
            adventureMode.Button.onClick.AddListener(() => RunAction(() => controller.SelectAdventureMode(true)));
        }

        private UiButton CloneModeButton(string title, float min, float max, string text)
        {
            GameObject copy = Instantiate(stressButton.Button.gameObject, campaign, false);
            copy.name = title;
            var button = copy.GetComponent<Button>();
            button.onClick.RemoveAllListeners();
            var label = copy.GetComponentInChildren<TextMeshProUGUI>(true);
            label.text = text;
            label.font = FontAsset;
            SetAdventureAnchors((RectTransform)copy.transform, min, .04f, max, .27f);
            return new UiButton { Button = button, Background = copy.GetComponent<Image>(), Label = label };
        }

        private static void SetAdventureAnchors(RectTransform rect, float x0, float y0, float x1, float y1)
        {
            rect.anchorMin = new Vector2(x0, y0);
            rect.anchorMax = new Vector2(x1, y1);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void RefreshAdventureControls()
        {
            if (prologueMode == null || adventureMode == null) return;
            prologueMode.Button.interactable = controller.CanSelectFaction;
            adventureMode.Button.interactable = controller.CanSelectFaction && controller.HasAdventureMode && controller.SelectedFaction != "spell";
            prologueMode.Highlight(!controller.IsAdventureMode && !controller.IsStressTest);
            adventureMode.Highlight(controller.IsAdventureMode && !controller.IsStressTest);
        }
    }
}
