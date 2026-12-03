using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Ninequeen.Battle;
using Ninequeen.UnityView;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ninequeen.EditorValidation
{
    public static partial class NinequeenGreyboxValidation
    {
        private const string AdventurePendingKey = "Ninequeen.Adventure18.Validation";

        [InitializeOnLoadMethod]
        private static void RegisterAdventure18Validation() => EditorApplication.playModeStateChanged += StartAdventure18Validation;

        [MenuItem("Ninequeen/Validate Adventure 18Y")]
        public static void RunAdventure18Validation()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Exit Play Mode before validating Adventure 18Y.");
            if (BundleDirectory() is string directory)
                Ninequeen.EditorTools.NinequeenBundleBuilder.Build(directory, EditorUserBuildSettings.activeBuildTarget);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!Application.isBatchMode)
            {
                var gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
                gameView.Show(); gameView.Focus();
            }
            SessionState.SetBool(AdventurePendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void StartAdventure18Validation(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(AdventurePendingKey, false)) return;
            SessionState.EraseBool(AdventurePendingKey);
            deadline = EditorApplication.timeSinceStartup + 240;
            lastFrame = -1; renderCount = errorCount = 0;
            Camera.onPostRender += OnCameraRendered;
            Application.logMessageReceived += OnLog;
            steps = ValidateAdventure18();
            EditorApplication.update += Pump;
        }

        private static IEnumerator ValidateAdventure18()
        {
            NinequeenBattleController controller = null;
            while (controller == null || controller.Session == null || controller.Renderer == null || EventSystem.current == null)
            {
                controller = UnityEngine.Object.FindFirstObjectByType<NinequeenBattleController>();
                yield return null;
            }
            for (int frame = 0; frame < 5; frame++) yield return null;
            AssertPrefabBoot(controller);
            Require(!controller.IsAdventureMode && controller.StageCount == 3 && controller.HasAdventureMode,
                "Boot must retain three legacy chapters and load an independent Adventure configuration.");
            foreach (int chapter in new[] { 0, 1, 2 })
            {
                controller.StartStage(chapter);
                Require(!controller.IsAdventureMode && controller.View.WaveCount == 6 && !controller.View.HasPrincess &&
                    controller.Session.Build.StageConfig.id == "prologue-" + (chapter + 1),
                    "The legacy chapter entry must retain its old hand/deployment rules.");
            }
            Click("Faction spell");
            Require(!controller.SelectAdventureMode(true) && !Control("Mode Adventure18").GetComponent<Button>().interactable,
                "The old Arcane faction remains available in the prologue but cannot silently enter a three-faction Adventure.");
            Click("Faction void");
            Click("Mode Adventure18");
            foreach (string faction in new[] { "void", "greed", "tower" })
            {
                Click("Faction " + faction);
                Require(controller.IsAdventureMode && controller.SelectedFaction == faction && controller.View.WaveCount == 18 &&
                    controller.View.WaveNumber == 1 && controller.View.Gold == 20 && controller.View.OrdinaryHandCount == 4,
                    "Every Adventure faction must use the configured first year, 20G and four ordinary cards.");
                GridCell hero = controller.Session.Build.Grid.At(new GridPos(2, 2));
                GridCell troop = controller.Session.Build.Grid.At(new GridPos(2, 1));
                Require(hero.Card?.type == CardType.Princess && hero.Card.faction == faction && hero.level == 1 &&
                    troop.Card?.type == CardType.Troop && troop.Card.faction == faction && troop.level == 1 &&
                    controller.Session.Build.ActualUnitCount(troop.Pos) == 5 &&
                    controller.Session.Build.Grid.AllCells().Count(cell => cell.Occupied) == 2,
                    "The shared core factory must predeploy only one central princess and one five-soldier camp.");
                string[] expected = faction == "void" ? new[] { "ghost_crossbow", "bone_camp", "wraith_beacon", "bone_lancer" } :
                    faction == "greed" ? new[] { "curse_gold_miko", "golden_offering_box", "daikokuten_bell", "golden_shrine" } :
                    new[] { "tower_archmage", "arcane_library", "titan_thunder_tower", "knowledge_wall" };
                Require(controller.Session.Build.Hand.Where(card => !card.isTemporarySpell).Select(card => card.id).SequenceEqual(expected) &&
                    controller.Session.Build.Hand.Count(card => card.isTemporarySpell) == (faction == "tower" ? 1 : 0),
                    "Adventure must expose the four fixed ordinary cards plus only Tower's normal free temporary spell.");
                Require(AdventureActiveYearNodes() == 18 && Control("Year Count").GetComponent<TMP_Text>().text.StartsWith("1 / 18", StringComparison.Ordinal),
                    "The HUD must display all eighteen years without retaining a six-year counter.");
                Require(!Control("Faction spell").GetComponent<Button>().interactable,
                    "Adventure disables the unsupported old Arcane faction without removing it from the prologue.");
                yield return null;
            }
            Debug.Log("NINEQUEEN_ADVENTURE18_STARTS_OK THREE_FACTIONS FOUR_CARDS FIVE_SOLDIERS");

            using (var gameView = new GameViewResolution())
            {
                foreach (Vector2Int size in new[] { new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160) })
                {
                    gameView.Select(size);
                    double until = EditorApplication.timeSinceStartup + 8;
                    while ((Screen.width != size.x || Screen.height != size.y || !gameView.FrameFitsInPreview()) &&
                        EditorApplication.timeSinceStartup < until) yield return null;
                    for (int frame = 0; frame < 5; frame++) yield return null;
                    Require(Screen.width == size.x && Screen.height == size.y, "Adventure HUD resolution selection failed.");
                    Canvas.ForceUpdateCanvases();
                    var bounds = new Rect(0f, 0f, size.x, size.y);
                    AssertHudPanel("Campaign", bounds, "Mode Prologue", "Mode Adventure18", "Faction void", "Faction spell", "Faction greed", "Faction tower", "Stage 1", "Stress Test");
                    AssertHudPanel("Years", bounds, "Year Track", "Year Count");
                    Require(!ScreenBounds(Control("Mode Adventure18")).Overlaps(ScreenBounds(Control("Mode Prologue"))) &&
                        !ScreenBounds(Control("Mode Adventure18")).Overlaps(ScreenBounds(Control("Stage 1"))),
                        "Mode controls must occupy their own anchored row.");
                    AssertHudHit("Mode Prologue"); AssertHudHit("Mode Adventure18");
                    if (size.x == 1920) ScreenCapture.CaptureScreenshot(Artifact("NinequeenAdventure18Hud.png"));
                    Debug.Log("NINEQUEEN_ADVENTURE18_HUD_OK " + size.x + "x" + size.y);
                }
            }

            int temporary = FindHand(controller, card => card.isTemporarySpell);
            ShowTowerFactionHandPage(temporary);
            Drag(temporary, "Camp Cell 1 1");
            Require(controller.Session.Build.Hand.Count(card => card.isTemporarySpell) == 1,
                "Adventure temporary spells must retain their princess-only target restriction.");
            Drag(FindHand(controller, card => card.isTemporarySpell), "Camp Cell 2 2");
            Require(controller.View.PrincessInscribedSpellCount == 1 && controller.View.OrdinaryHandCount == 4,
                "Adventure inscription consumes one temporary card while preserving the normal-card threshold.");
            Drag(FindHand(controller, card => card.id == "tower_archmage"), "Camp Cell 3 3");
            Drag(FindHand(controller, card => card.id == "titan_thunder_tower"), "Camp Cell 1 3");
            Require(controller.Session.InCombat && controller.View.OrdinaryHandCount == 2,
                "Two ordinary plays from the four-card start must enter real 2D combat automatically.");
            BattleSession original = controller.Session;
            Require(!controller.SelectAdventureMode(false) && !controller.SelectFaction("void"),
                "Live Adventure battles reject mode and faction changes.");
            controller.StartStage(0); controller.StartStressTest();
            Require(ReferenceEquals(original, controller.Session) && controller.IsAdventureMode,
                "Legacy chapter and stress entry cannot bypass a live Adventure battle.");
            for (int tick = 0; tick < 6000 && controller.Session.InCombat; tick += 90)
            {
                controller.AdvanceVerificationTicks(90);
                yield return null;
            }
            Require(controller.HasSettlement && controller.View.Phase == BattlePhase.Reward && controller.View.WaveCount == 18,
                "The real first Adventure battle must resolve into the normal three-choice reward state.");
            Click("Reward 1");
            Require(!controller.HasSettlement && controller.View.WaveNumber == 2 && controller.View.WaveCount == 18,
                "Choosing one reward advances the same Adventure campaign to year two.");
            Debug.Log("NINEQUEEN_ADVENTURE18_REAL_FIRST_WAVE_OK TEMP_DRAG AUTO_COMBAT REWARD MODE_GUARD");

            // The campaign controls slide back after settlement in LateUpdate. A
            // same-frame synthetic click correctly cannot bypass that CanvasGroup.
            while (Control("Campaign").GetComponent<CanvasGroup>().alpha < .99f ||
                !Control("Mode Prologue").GetComponent<Button>().IsInteractable()) yield return null;
            Click("Mode Prologue");
            Require(!controller.IsAdventureMode && controller.View.WaveCount == 6 && AdventureActiveYearNodes() == 6,
                "Returning to the prologue restores the old six-year timeline.");
            Click("Mode Adventure18");
            // This fixture exercises terminal presentation only. It uses the rule layer's
            // explicit external-clear hook, not fabricated combat victories or balance data.
            BattleSession terminal = AdventureTerminalUiFixture(controller);
            typeof(NinequeenBattleController).GetMethod("SwitchSession", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(controller, new object[] { terminal, false });
            typeof(NinequeenBattleController).GetProperty("HasSettlement").SetValue(controller, true);
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            hud.ShowSettlement("18年冒险完成", true);
            Require(controller.View.Phase == BattlePhase.Victory && controller.View.WaveNumber == 18 &&
                controller.View.WaveCount == 18 && AdventureActiveYearNodes() == 18 &&
                Control("Year Count").GetComponent<TMP_Text>().text.StartsWith("18 / 18", StringComparison.Ordinal),
                "The terminal Adventure UI must show year eighteen as the completed campaign.");
            Click("Continue");
            Require(controller.IsAdventureMode && controller.View.WaveNumber == 1 && controller.View.WaveCount == 18 &&
                controller.View.OrdinaryHandCount == 4 && controller.View.HasPrincess,
                "Adventure completion starts a fresh Adventure rather than entering an old prologue chapter.");
            Debug.Log("NINEQUEEN_ADVENTURE18_TERMINAL_UI_FIXTURE_OK YEAR18_RESTART_STAYS_ADVENTURE");

            var release = controller.UnloadPresentationAsync();
            while (!release.IsCompleted) yield return null;
            release.GetAwaiter().GetResult(); yield return null;
            Require(controller.Session == null && Camera.main == null, "Adventure UI/world leases must release on unload.");
            if (BundledResourceValidation) Require(!HasLoadedBundle("ninequeen-"), "Adventure data/HUD/world/art bundles must release.");
            Debug.Log("NINEQUEEN_ADVENTURE18_VALIDATION_OK");
        }

        private static int AdventureActiveYearNodes() => UnityEngine.Object.FindFirstObjectByType<NinequeenHud>()
            .GetComponentsInChildren<Image>(true).Count(image => image.name.StartsWith("Year Node ", StringComparison.Ordinal) && image.gameObject.activeSelf);

        private static BattleSession AdventureTerminalUiFixture(NinequeenBattleController controller)
        {
            var fixture = new BattleSession(controller.Session.Build.StageConfig, controller.Session.Build.EnemyCatalog());
            for (int year = 1; year <= 18; year++)
            {
                while (fixture.Build.Phase == BattlePhase.Expand)
                {
                    GridCell next = fixture.Build.Grid.AllCells().First(cell => fixture.Build.Grid.CanUnlock(cell.Pos));
                    Require(fixture.Build.Expand(next.Pos), "Terminal UI fixture expansion failed.");
                }
                Require(fixture.Build.ForceStartWaveIfUnderLimit(), "Terminal UI fixture could not start its next year.");
                fixture.Build.NotifyWaveClearedExternally();
                if (year < 18 && fixture.Build.Phase == BattlePhase.Reward)
                    Require(fixture.Build.ChooseReward(0) == ActionResult.Ok, "Terminal UI fixture reward selection failed.");
            }
            Require(fixture.Finished && fixture.Build.Phase == BattlePhase.Victory, "Terminal UI fixture did not finish eighteen rule transitions.");
            return fixture;
        }
    }
}
