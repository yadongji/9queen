using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Ninequeen.Battle;
using Ninequeen.EditorTools;
using Ninequeen.UnityView;
using TMPro;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace Ninequeen.EditorValidation
{
    [InitializeOnLoad]
    public static partial class NinequeenGreyboxValidation
    {
        private const string ScenePath = "Assets/Scenes/NinequeenBattle.unity";
        private const string HudPath = "NinequeenPrefab/Hud";
        private const string WorldPath = "NinequeenPrefab/BattleWorld";
        private const string FactionDataPath = "9queen/factions";
        private const string PendingKey = "Ninequeen.Greybox.Validation";
        private static IEnumerator steps;
        private static int lastFrame = -1;
        private static double deadline;
        private static int renderCount;
        private static int errorCount;
        private static int lastPrologueWaveCount;

        static NinequeenGreyboxValidation()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        // Batch mode runs the interaction/prologue smoke. Open the editor normally for Game View GPU measurements.
        [MenuItem("Ninequeen/Validate Greybox")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Exit Play Mode before starting validation.");
            if (!Application.isBatchMode && !HasArgument("-ninequeen-validation-exit") &&
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (BundleDirectory() is string bundleDirectory)
                NinequeenBundleBuilder.Build(bundleDirectory, EditorUserBuildSettings.activeBuildTarget);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (GameObject root in scene.GetRootGameObjects())
                Require(root.GetComponentInChildren<NinequeenHud>(true) == null &&
                    root.GetComponentInChildren<NinequeenBattleRenderer>(true) == null &&
                    root.GetComponentInChildren<Camera>(true) == null,
                    "The bootstrap scene must load the HUD and world rather than contain their presentation objects.");
            if (!Application.isBatchMode)
            {
                Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                EditorWindow gameView = EditorWindow.GetWindow(gameViewType);
                gameView.Show();
                gameView.Focus();
            }
            SessionState.SetBool(PendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(PendingKey, false) || state != PlayModeStateChange.EnteredPlayMode) return;
            SessionState.EraseBool(PendingKey);
            deadline = EditorApplication.timeSinceStartup + 300;
            lastFrame = -1;
            renderCount = 0;
            errorCount = 0;
            Camera.onPostRender += OnCameraRendered;
            Application.logMessageReceived += OnLog;
            steps = Validate();
            EditorApplication.update += Pump;
        }

        private static void OnCameraRendered(Camera camera)
        {
            if (camera.CompareTag("MainCamera")) renderCount++;
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception ||
                (type == LogType.Warning && condition.StartsWith("The character with Unicode value", StringComparison.Ordinal)))
                errorCount++;
        }

        private static void Pump()
        {
            try
            {
                Require(EditorApplication.timeSinceStartup < deadline, "Play Mode validation did not finish before its deadline.");
                Require(errorCount == 0, "Unity logged an error during Play Mode validation.");
                if (lastFrame != Time.frameCount)
                {
                    lastFrame = Time.frameCount;
                    if (!steps.MoveNext())
                    {
                        Require(errorCount == 0, "Unity logged errors during validation.");
                        Finish(0);
                        return;
                    }
                }
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(1);
            }
        }

        private static void Finish(int code)
        {
            EditorApplication.update -= Pump;
            Camera.onPostRender -= OnCameraRendered;
            Application.logMessageReceived -= OnLog;
            if (steps is IDisposable disposable) disposable.Dispose();
            steps = null;
            if (Application.isBatchMode || HasArgument("-ninequeen-validation-exit")) EditorApplication.Exit(code);
            else EditorApplication.ExitPlaymode();
        }

        private static IEnumerator Validate()
        {
            NinequeenBattleController controller = null;
            while (controller == null || controller.Session == null || EventSystem.current == null)
            {
                controller = UnityEngine.Object.FindFirstObjectByType<NinequeenBattleController>();
                yield return null;
            }

            Require(SceneManager.GetActiveScene().path == ScenePath, "The isolated battle scene did not load.");
            Require(Camera.main != null && Camera.main.orthographic, "The battle scene needs an orthographic main camera.");
            Require(UnityEngine.Object.FindFirstObjectByType<Emberwatch.EmberwatchGame>() == null &&
                UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Length == 1,
                "Emberwatch objects or duplicate cameras leaked into the isolated scene.");
            Require(controller.StageCount == 3, "The greybox must expose all three prologue stages.");
            Require(controller.Session.Build.Phase == BattlePhase.Build, "The scene must open in preparation.");
            AssertPrefabBoot(controller);
            AssertUnitArt(controller.Renderer.GetComponent<UnitVisualRegistryBinding>()?.Registry);
            AssertPrincessArt(controller.Renderer.GetComponent<PrincessVisualRegistryBinding>());
            AssertCampBuildingArt(controller.Renderer.CampBuildingVisuals);
            VerifyCampBuildingPlacementAndStacking(controller);
            NinequeenHud portraitHud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            AssertPortraitArt(portraitHud.Portrait);
            AssertPortraitExpression(portraitHud.Portrait, PrincessExpression.Neutral);
            if (CanMeasureGraphics())
            {
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPortraitNeutral.png"));
                for (int frame = 0; frame < 3; frame++) yield return null;
            }
            Require(controller.View.Cells.Length == 25 && GridUnlockCount(controller.View) == 9,
                "Preparation should show 25 tiles with 9 unlocked.");
            Require(GameObject.Find("Refit Upgrade") == null, "The standalone upgrade button is still visible.");
            foreach (object frame in VerifyResourceLifecycle(controller)) yield return frame;

            int nonPrincess = FindHand(controller, card => card.type != CardType.Princess);
            Drag(nonPrincess, "Camp Cell 2 2");
            Require(!controller.Session.Build.Grid.At(new GridPos(2, 2)).Occupied, "A soldier entered the board before the princess.");

            int princessCard = FindHand(controller, card => card.type == CardType.Princess);
            Require(princessCard >= 0, "The initial hand must contain the princess.");
            Drag(princessCard, "Camp Cell 2 2");
            Require(controller.Session.Build.Grid.HasPrincess, "Drag and drop did not place the princess.");
            yield return null;
            AssertCampBuildingFrame(controller.Renderer, new GridPos(2, 2), "princess", 1);

            Require(GameObject.Find("Deployment") == null && GameObject.Find("Well") == null &&
                GameObject.Find("Refit Move") == null && GameObject.Find("Refit Remove") == null && GameObject.Find("Reroll") == null,
                "The old board rail, water well, preparation reroll and refit movement controls must be removed.");

            int soldier = FindHand(controller, card => card.id == "ash_squire");
            Drag(soldier, "Camp Cell 2 1");
            yield return null;
            var squadPos = new GridPos(2, 1);
            GameObject soldierCell = Control("Camp Cell 2 1");
            GridCell squad = controller.Session.Build.Grid.At(squadPos);
            AssertCampBuildingFrame(controller.Renderer, squadPos, "ash_squire", 1);
            bool hadBuildingFrame = controller.Renderer.TryGetCampBuildingFrame(squadPos, out var unstackedBuilding);
            int originalCount = squad.actualUnitCount;
            int handBeforeStack = controller.Session.Build.Hand.Count;
            int goldBeforeStack = controller.Session.Build.Gold;
            int duplicate = FindHand(controller, card => card.id == "ash_squire");
            Drag(duplicate, "Camp Cell 2 1");
            yield return null;
            Require(squad.level == 2 && squad.actualUnitCount == originalCount + squad.Card.baseUnitCount &&
                controller.Session.Build.Hand.Count == handBeforeStack - 1 && controller.Session.Build.Gold == goldBeforeStack,
                "Dropping a duplicate on its squad did not stack and expand it.");
            Require(CountAt(controller.View, squadPos) == squad.actualUnitCount && controller.View.ArmyStrength.FriendlyReserveUnits == 0,
                "The camp and formation preview did not refresh from the stack.");
            AssertCampBuildingFrame(controller.Renderer, squadPos, "ash_squire", 2);
            if (controller.Renderer.CanRenderInstances)
                Require(hadBuildingFrame && controller.Renderer.TryGetCampBuildingFrame(squadPos, out var stackedBuilding) &&
                    stackedBuilding.Texture != unstackedBuilding.Texture && stackedBuilding.GroundAnchor == unstackedBuilding.GroundAnchor &&
                    stackedBuilding.Size == unstackedBuilding.Size,
                    "A real card stack must replace its camp texture without moving or resizing its ground anchor.");
            var hover = new PointerEventData(EventSystem.current) { pointerEnter = soldierCell };
            ExecuteEvents.ExecuteHierarchy(soldierCell, hover, ExecuteEvents.pointerEnterHandler);
            int linkedSoldiers = CountAt(controller.View, squadPos);
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Require(linkedSoldiers > 0 && hud != null && hud.HighlightedCell == squadPos,
                "The board hover did not highlight the linked squad preview.");
            AssertBattlefieldFraming(controller.Session.Config, preparation: true);
            if (CanMeasureGraphics())
            {
                double previewUntil = Time.realtimeSinceStartupAsDouble + 0.2;
                while (Time.realtimeSinceStartupAsDouble < previewUntil) yield return null;
                Require(controller.Renderer.LastRenderedHoldSprites > 0 &&
                    controller.Renderer.LastRenderedTexturedSoldiers == linkedSoldiers,
                    "The preparation squad should use its registered hold sprite.");
                AssertPrincessPose(controller, PrincessPose.Hold);
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPrep.png"));
                for (int frame = 0; frame < 4; frame++) yield return null;
            }
            ExecuteEvents.ExecuteHierarchy(soldierCell, hover, ExecuteEvents.pointerExitHandler);

            if (CanMeasureGraphics())
            {
                foreach (object frame in VerifyResponsiveHud(BattlePhase.Build)) yield return frame;
                IEnumerator cameraCheck = VerifyCameraInput(controller, preparation: true);
                while (cameraCheck.MoveNext()) yield return null;
            }

            int beforeGold = controller.Session.Build.Gold;
            int beforeCards = controller.Session.Build.Hand.Count;
            IEnumerator portraitEating = VerifyPortraitEating(controller);
            while (portraitEating.MoveNext()) yield return null;
            Require(controller.Session.Build.Gold == beforeGold + 10 && controller.Session.Build.Hand.Count == beforeCards - 1,
                "Portrait drag and drop did not sell exactly one card.");
            yield return null;

            while (controller.Session.Build.Phase == BattlePhase.Build && controller.Session.Build.Hand.Count > 2)
            {
                Drag(0, "Princess Portrait");
                yield return null;
            }
            Require(controller.Session.InCombat && controller.Session.Build.Hand.Count == 2,
                "Keeping two cards did not automatically begin battle.");
            yield return null;

            Click("Pause");
            int pausedAt = controller.Session.Combat.TickCount;
            double pauseTestUntil = Time.realtimeSinceStartupAsDouble + 0.45;
            while (Time.realtimeSinceStartupAsDouble < pauseTestUntil) yield return null;
            Require(controller.IsPaused && controller.Session.Combat.TickCount == pausedAt, "The pause button did not stop ticks.");
            AssertPortraitExpression(hud.Portrait, PrincessExpression.Battle);
            if (CanMeasureGraphics()) ScreenCapture.CaptureScreenshot(Artifact("NinequeenPortraitBattle.png"));
            Require(controller.Renderer.Camp.GridAlpha < .01f && controller.Renderer.Camp.UnlockedCellCount == 9,
                "Combat must fade the deployment grid while keeping the camp and its unlocked footprint.");
            AssertCampBuildingsPersist(controller);
            AssertBattlefieldFraming(controller.Session.Config, preparation: false);
            if (CanMeasureGraphics())
                foreach (object frame in VerifyResponsiveHud(BattlePhase.Battle)) yield return frame;
            Click("Pause");
            Click("Speed 2x");
            Require(controller.Speed == 2, "The 2x control did not activate.");
            Click("Speed 1x");
            Require(controller.Speed == 1, "The 1x control did not activate.");

            float startX = ReadPrincess(controller.View).X;
            Click("Advance");
            Require(controller.Command == PrincessCommand.Advance, "Advance command did not activate.");
            int targetTick = controller.Session.Combat.TickCount + 6;
            while (controller.Session.InCombat && controller.Session.Combat.TickCount < targetTick) yield return null;
            Require(ReadPrincess(controller.View).X > startX, "Advance did not move the princess forward.");
            AssertPrincessPose(controller, PrincessPose.Advance);
            float squadBeforeRetreat = FrontAt(controller.View, squadPos);
            Click("Retreat");
            Require(controller.Command == PrincessCommand.Retreat, "Retreat command did not activate.");
            targetTick = controller.Session.Combat.TickCount + 36;
            int retreatPoseTick = controller.Session.Combat.TickCount + 2;
            while (controller.Session.Combat.TickCount < retreatPoseTick) yield return null;
            AssertPrincessPose(controller, PrincessPose.Retreat);
            Require(controller.Renderer.LastPrincessFacing > 0f, "The retreat sprite should still face right.");
            while (controller.Session.InCombat && controller.Session.Combat.TickCount < targetTick) yield return null;
            EntityFrame princess = ReadPrincess(controller.View);
            Require(Mathf.Abs(princess.X - controller.Session.Config.princessMinX) < 0.01f && princess.Facing > 0,
                "Retreat did not stop at the floor facing the enemy.");
            Require(FrontAt(controller.View, squadPos) > squadBeforeRetreat + 0.2f,
                "Retreat should leave the squad advancing autonomously.");
            AssertPrincessPose(controller, PrincessPose.Hold);
            Click("Hold");
            Require(controller.Command == PrincessCommand.Hold, "Hold command did not activate.");

            Unit2D fighter = controller.Session.Combat.Princess;
            controller.Session.Combat.AddUnit(new Unit2D
            {
                Side = BattleSide.Enemy, CardId = "soul", X = fighter.X + 0.9f, Y = fighter.Y,
                MaxHp = 200, Hp = 200, Speed = 0f
            });
            fighter.Cooldown = 0f;
            controller.AdvanceVerificationTicks(1);
            yield return null;
            AssertPrincessPose(controller, PrincessPose.Attack);
            if (CanMeasureGraphics()) ScreenCapture.CaptureScreenshot(Artifact("NinequeenPrincessAttack.png"));
            double pulseEnd = Time.realtimeSinceStartupAsDouble + 0.26;
            while (Time.realtimeSinceStartupAsDouble < pulseEnd) yield return null;
            AssertPrincessPose(controller, PrincessPose.Hold);

            fighter.Hp = fighter.MaxHp / 4;
            controller.AdvanceVerificationTicks(1);
            yield return null;
            AssertPortraitExpression(hud.Portrait, PrincessExpression.Cry);
            if (CanMeasureGraphics())
            {
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPortraitCry.png"));
                for (int frame = 0; frame < 3; frame++) yield return null;
            }

            float lastPrincessX = controller.Session.Config.fieldWidth * 0.5f;
            fighter.X = lastPrincessX;
            fighter.Hp = 0;
            controller.AdvanceVerificationTicks(1);
            yield return null;
            Require(controller.HasSettlement && controller.View.Phase == BattlePhase.Defeat,
                "Zero health should open a defeat settlement.");
            AssertPortraitExpression(hud.Portrait, PrincessExpression.Cry);
            AssertPrincessPose(controller, PrincessPose.Defeated);
            Require(controller.Renderer.LastPrincessHealthFraction == 0 &&
                Mathf.Abs(controller.Renderer.LastPrincessGroundAnchor.x - lastPrincessX) < 0.001f,
                "Defeat should retain the princess's final ground position and zero health.");
            var result = (RectTransform)Control("Result").transform;
            Camera camera = Camera.main;
            Require(!RectTransformUtility.RectangleContainsScreenPoint(result,
                    camera.WorldToScreenPoint(controller.Renderer.LastPrincessGroundAnchor)) &&
                !RectTransformUtility.RectangleContainsScreenPoint(result,
                    camera.WorldToScreenPoint(controller.Renderer.LastPrincessHealthAnchor)),
                "The defeat card should leave the center-lane princess and health bar visible.");
            Transform body = controller.Renderer.transform.Find("Princess/Body");
            Require(body != null, "Missing textured princess body.");
            Vector3 defeatedPosition = body.localPosition;
            Vector3 defeatedScale = body.localScale;
            for (int frame = 0; frame < 8; frame++) yield return null;
            Require(body.localPosition == defeatedPosition && body.localScale == defeatedScale,
                "The defeated pose should stay still in settlement.");
            if (CanMeasureGraphics())
            {
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPrincessDefeat.png"));
                for (int frame = 0; frame < 4; frame++) yield return null;
            }
            Debug.Log("NINEQUEEN_PRINCESS_ART_OK");
            Debug.Log("NINEQUEEN_INTERACTION_OK");

            var replay = new PrologueReplay();
            bool capturedReward = false;
            int configuredPrologueWaves = 0;
            for (int stage = 0; stage < controller.StageCount; stage++)
            {
                controller.StartStage(stage);
                configuredPrologueWaves += controller.Session.Build.WaveCount;
                controller.SetSpeed(2);
                var headless = new BattleSession(controller.Session.Build.StageConfig,
                    controller.Session.Build.EnemyCatalog(), controller.Session.Config);
                yield return null;
                while (!controller.Session.Finished)
                {
                    if (controller.HasSettlement)
                    {
                        if (controller.View.Phase == BattlePhase.Reward)
                        {
                            if (!capturedReward && CanMeasureGraphics())
                            {
                                foreach (object frame in VerifyResponsiveHud(BattlePhase.Reward)) yield return frame;
                                ScreenCapture.CaptureScreenshot(Artifact("NinequeenReward.png"));
                                for (int frame = 0; frame < 5; frame++) yield return null;
                                capturedReward = true;
                            }
                            foreach (object frame in VerifyRewardReroll(controller, headless)) yield return frame;
                            ClaimReward(controller, headless);
                            yield return null;
                        }
                        else controller.ContinueSettlement();
                    }
                    if (controller.Session.Build.Phase == BattlePhase.Expand)
                    {
                        Require(Expand(controller, headless), "Could not expand the grid.");
                        yield return null;
                    }
                    if (controller.Session.Build.Phase == BattlePhase.Build) Prepare(controller, headless);
                    Require(controller.Session.InCombat && headless.InCombat, "The prologue did not enter combat after preparation.");
                    // Suspend the live clock while replaying one fixed step at a time against a presentation-free session.
                    if (!controller.IsPaused) controller.TogglePause();
                    Battle2D combat = controller.Session.Combat;
                    Battle2D shadowCombat = headless.Combat;
                    int wave = controller.View.WaveNumber;
                    int eventCursor = 0;
                    int ticks = 0;
                    while (controller.Session.InCombat && ticks < 5400)
                    {
                        for (int step = 0; step < 120 && controller.Session.InCombat; step++)
                        {
                            PrincessCommand command = combat.Princess.Hp < combat.Princess.MaxHp * .3f
                                ? PrincessCommand.Retreat : PrincessCommand.Advance;
                            controller.SetCommand(command);
                            headless.SetPrincessCommand(command);
                            controller.AdvanceVerificationTicks(1);
                            headless.Step();
                            CompareTick(combat, shadowCombat, ref eventCursor);
                            ticks++;
                        }
                        yield return null;
                    }
                    Require(!controller.Session.InCombat && !headless.InCombat && controller.HasSettlement, "The prologue wave did not settle.");
                    Require(controller.View.Phase == headless.Build.Phase &&
                        controller.View.Gold == headless.Build.Gold &&
                        controller.Session.Build.PrincessHealth == headless.Build.PrincessHealth,
                        "The settled Unity wave diverged from the headless session.");
                    replay.headlessVerifiedTicks += ticks;
                    replay.waves.Add(new WaveResult
                    {
                        stage = stage + 1,
                        wave = wave,
                        phase = controller.View.Phase.ToString(),
                        ticks = combat.TickCount,
                        hp = controller.Session.Build.PrincessHealth,
                        gold = controller.View.Gold,
                        enemyKills = combat.EnemyDeaths,
                        friendlyDeaths = combat.FriendlyDeaths,
                        attacks = combat.TotalSwings
                    });
                    yield return null;
                }
                Require(controller.Session.Build.Phase == BattlePhase.Victory || controller.Session.Build.Phase == BattlePhase.Defeat,
                    "A pressure stage must settle to a deterministic win or loss.");
                AssertPortraitExpression(hud.Portrait, controller.Session.Build.Phase == BattlePhase.Victory
                    ? PrincessExpression.Smug : PrincessExpression.Cry);
                Debug.Log("NINEQUEEN_STAGE_OK " + (stage + 1) + " " + controller.Session.Build.Phase);
            }
            Require(configuredPrologueWaves == 18 && replay.waves.Count >= controller.StageCount &&
                replay.waves.Count <= configuredPrologueWaves,
                "The three six-year pressure stages must all finish; losses may end a campaign early.");
            lastPrologueWaveCount = replay.waves.Count;
            File.WriteAllText(Artifact("NinequeenPrologueReplay.json"), JsonUtility.ToJson(replay, prettyPrint: true));
            Debug.Log("NINEQUEEN_PROLOGUE_OK " + replay.waves.Count + " HEADLESS_TICKS " + replay.headlessVerifiedTicks);

            controller.StartStressTest();
            Battlefield2DConfig stressConfig = controller.Session.Config;
            Require(stressConfig.maxActiveFriendlyUnits == 500 && stressConfig.maxActiveEnemyUnits == 500,
                "The Unity content reader did not load the 500-soldier limits.");
            foreach (GridCell cell in controller.Session.Build.Grid.AllCells())
                if (cell.Card.type == CardType.Troop)
                    Require(CountAt(controller.View, cell.Pos) == Battlefield2DConfig.MaxActiveTroopsPerCell,
                        "The full-depth stress wave did not deploy a complete 20-soldier formation per cell.");
            controller.AdvanceVerificationTicks(1);
            ArmyStrengthSummary strength = controller.View.ArmyStrength;
            Require(strength.FriendlyActiveUnits == 501 && strength.EnemyActiveUnits == 500,
                "The stress view should contain 500 soldiers on each side plus the princess.");
            controller.TogglePause();
            for (int frame = 0; frame < 3; frame++) yield return null;
            AssertBattlefieldFraming(stressConfig, preparation: false);
            Debug.Log("NINEQUEEN_FULL_DEPTH_OK");

            if (CanMeasureGraphics())
            {
                IEnumerator stress = MeasureStress(controller, replay.headlessVerifiedTicks);
                try
                {
                    while (stress.MoveNext()) yield return null;
                }
                finally
                {
                    if (stress is IDisposable disposable) disposable.Dispose();
                }
            }
            else Debug.Log("NINEQUEEN_GPU_SKIPPED requires a normal Unity Game View");
            if (CanMeasureGraphics())
            {
                controller.StartStressTest();
                controller.TogglePause();
                IEnumerator cameraCheck = VerifyCameraInput(controller, preparation: false);
                while (cameraCheck.MoveNext()) yield return null;
                Debug.Log("NINEQUEEN_CAMERA_OK");
            }
            GameObject hudRoot = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>().gameObject;
            GameObject worldRoot = controller.Renderer.gameObject;
            Task shutdown = controller.UnloadPresentationAsync();
            while (!shutdown.IsCompleted) yield return null;
            shutdown.GetAwaiter().GetResult();
            yield return null;
            Require(hudRoot == null && worldRoot == null && controller.Session == null && Camera.main == null,
                "Leaving the presentation must release its live HUD, world, session and camera.");
            if (BundledResourceValidation)
                Require(!HasLoadedBundle("ninequeen-"), "Leaving the presentation must release its AssetBundles.");
            Debug.Log("NINEQUEEN_PRESENTATION_RELEASE_OK");
            Debug.Log("NINEQUEEN_VALIDATION_OK");
        }

        private static IEnumerator MeasureStress(NinequeenBattleController controller, int headlessTicks)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            yield return null;
            controller.SetSpeed(1);
            using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 4);
            using var triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count", 4);
            using var renderTime = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Render Thread", 4);
            var timing = new FrameTiming[1];
            var metrics = new RenderMetrics { graphics = SystemInfo.graphicsDeviceName, device = SystemInfo.graphicsDeviceType.ToString() };
            Camera camera = Camera.main;
            int firstRender = renderCount;
            int lastRender = renderCount;
            double elapsed = 0;
            double submissions = 0;
            double drawCalls = 0;
            double renderedTriangles = 0;
            double rendererCpu = 0;
            double renderThread = 0;
            double gpuTime = 0;
            int measuredDraws = 0;
            int measuredThread = 0;
            int measuredGpu = 0;
            // Sample this full-strength frame repeatedly, then resume combat to verify effects.
            double sampleDeadline = Time.realtimeSinceStartupAsDouble + 12;
            while (metrics.frames < 120 && Time.realtimeSinceStartupAsDouble < sampleDeadline)
            {
                FrameTimingManager.CaptureFrameTimings();
                if (controller.Renderer.LastRenderedSoldiers == 1000 &&
                    controller.Renderer.LastDrawSubmissions > 0 && renderCount > lastRender)
                {
                    if (metrics.frames == 0) metrics.startTick = controller.Session.Combat.TickCount;
                    metrics.endTick = controller.Session.Combat.TickCount;
                    metrics.frames++;
                    metrics.soldiers = controller.Renderer.LastRenderedSoldiers;
                    metrics.texturedSoldiers = controller.Renderer.LastRenderedTexturedSoldiers;
                    metrics.rebelSoldiers = controller.Renderer.LastRenderedRebelSoldiers;
                    metrics.peakRunningSprites = Mathf.Max(metrics.peakRunningSprites, controller.Renderer.LastRenderedRunSprites);
                    metrics.peakRebelRunSprites = Mathf.Max(metrics.peakRebelRunSprites, controller.Renderer.LastRenderedRebelRunSprites);
                    metrics.peakMixedFactionBatches = Mathf.Max(metrics.peakMixedFactionBatches, controller.Renderer.LastMixedFactionTextureBatches);
                    metrics.managedDrawBytes += controller.Renderer.LastDrawManagedBytes;
                    elapsed += Time.unscaledDeltaTime;
                    submissions += controller.Renderer.LastDrawSubmissions;
                    rendererCpu += controller.Renderer.LastCpuSubmitMilliseconds;
                    if (draws.Valid && draws.Count > 0 && draws.LastValue > 0)
                    {
                        drawCalls += draws.LastValue;
                        measuredDraws++;
                    }
                    if (triangles.Valid && triangles.Count > 0)
                        renderedTriangles += triangles.LastValue;
                    if (renderTime.Valid && renderTime.Count > 0 && renderTime.LastValue > 0)
                    {
                        renderThread += renderTime.LastValue / 1000000.0;
                        measuredThread++;
                    }
                    if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0)
                    {
                        gpuTime += timing[0].gpuFrameTime;
                        measuredGpu++;
                    }
                }
                lastRender = renderCount;
                yield return null;
            }
            Require(metrics.frames >= 30 && elapsed > 0, "The graphics device did not complete at least 30 thousand-soldier frames.");
            metrics.width = camera.pixelWidth;
            metrics.height = camera.pixelHeight;
            metrics.fps = metrics.frames / elapsed;
            metrics.frameMilliseconds = 1000 * elapsed / metrics.frames;
            metrics.instancedSubmissions = submissions / metrics.frames;
            metrics.rendererCpuMilliseconds = rendererCpu / metrics.frames;
            metrics.drawCalls = measuredDraws == 0 ? -1 : drawCalls / measuredDraws;
            metrics.triangles = renderedTriangles / metrics.frames;
            metrics.gpuMilliseconds = measuredGpu == 0 ? -1 : gpuTime / measuredGpu;
            metrics.renderThreadMilliseconds = measuredThread == 0 ? -1 : renderThread / measuredThread;
            metrics.cameraRenders = renderCount - firstRender;
            metrics.unityVersion = Application.unityVersion;
            metrics.prologueWaves = lastPrologueWaveCount;
            metrics.interactionsPassed = true;
            metrics.gpuTimingSamples = measuredGpu;
            metrics.sameRuntimeHeadlessTicks = headlessTicks;
            Require(metrics.drawCalls > 0 && metrics.triangles >= metrics.soldiers * 2,
                "The Game View did not render the submitted soldier geometry.");
            Require(metrics.texturedSoldiers == 880 && metrics.rebelSoldiers == 500 && metrics.peakRebelRunSprites > 0 &&
                metrics.peakMixedFactionBatches > 0,
                "Stress should show 500 mirrored rebels sharing art with 380 allies and retain 120 geometry fallbacks.");
            ScreenCapture.CaptureScreenshot(Artifact("NinequeenStress.png"));
            for (int frame = 0; frame < 4; frame++) yield return null;
            controller.SetSpeed(2);
            controller.TogglePause();
            while (controller.Session.InCombat &&
                (metrics.peakAttackSprites == 0 || metrics.peakCorpses == 0 || metrics.peakBolts == 0 ||
                    metrics.peakRebelAttackSprites == 0 || metrics.peakRebelCorpses == 0))
            {
                metrics.peakAttackSprites = Mathf.Max(metrics.peakAttackSprites, controller.Renderer.LastRenderedAttackSprites);
                metrics.peakCorpses = Mathf.Max(metrics.peakCorpses, controller.Renderer.LastRenderedCorpses);
                metrics.peakBolts = Mathf.Max(metrics.peakBolts, controller.Renderer.LastRenderedBolts);
                metrics.peakRebelAttackSprites = Mathf.Max(metrics.peakRebelAttackSprites, controller.Renderer.LastRenderedRebelAttackSprites);
                metrics.peakRebelCorpses = Mathf.Max(metrics.peakRebelCorpses, controller.Renderer.LastRenderedRebelCorpses);
                yield return null;
            }
            Require(metrics.peakAttackSprites > 0 && metrics.peakCorpses > 0 && metrics.peakBolts > 0,
                "Combat did not display an attack pose, a defeated pose and a textured crossbow bolt.");
            Require(metrics.peakRebelAttackSprites > 0 && metrics.peakRebelCorpses > 0,
                "Rebels must use the same attack and defeated textures as allies.");
            Debug.Log("NINEQUEEN_REBEL_ART_OK attack=" + metrics.peakRebelAttackSprites + " defeated=" + metrics.peakRebelCorpses);
            Debug.Log("NINEQUEEN_ART_OK attack=" + metrics.peakAttackSprites + " defeated=" + metrics.peakCorpses +
                " bolts=" + metrics.peakBolts);
            Debug.Log("NINEQUEEN_GPU_STATS " + JsonUtility.ToJson(metrics));
            File.WriteAllText(Artifact("NinequeenRenderMetrics.json"), JsonUtility.ToJson(metrics, prettyPrint: true));
            ScreenCapture.CaptureScreenshot(Artifact("NinequeenArtCombat.png"));
            for (int frame = 0; frame < 4; frame++) yield return null;
            Debug.Log("NINEQUEEN_GPU_OK");
        }

        private static void AssertUnitArt(UnitVisualRegistry registry)
        {
            Require(registry != null && registry.Entries.Count == 3 && registry.MaterialTemplate != null &&
                registry.MaterialTemplate.enableInstancing && registry.MaterialTemplate.HasProperty("_FactionVariant"),
                "The unit art registry or instanced faction material is missing.");
            Require(registry.BoltTexture != null && registry.BoltTexture.width == 256 && registry.BoltTexture.height == 64,
                "The crossbow bolt texture should import at its authored aspect.");
            var expectedSkins = new Dictionary<string, string>
            {
                ["soul"] = "ash_squire",
                ["spear"] = "bone_lancer",
                ["deadeye"] = "ghost_crossbow",
                ["colossus"] = "ash_squire",
                ["swarm_raider"] = "ash_squire",
                ["giant_elite"] = "ash_squire"
            };
            foreach (UnitVisualRegistry.RebelVisual rebel in registry.RebelVisuals)
            {
                Require(rebel != null && expectedSkins.TryGetValue(rebel.CardId, out string unitId) &&
                    unitId == rebel.UnitCardId && registry.TryGet(unitId, out _) && rebel.WorldScale > 0f,
                    "A rebel alias must point to a registered four-pose soldier.");
                expectedSkins.Remove(rebel.CardId);
            }
            Require(expectedSkins.Count == 0, "The visual registry is missing a prologue rebel skin.");
            foreach (string cardId in new[] { "ash_squire", "bone_lancer", "ghost_crossbow" })
            {
                Require(registry.TryGet(cardId, out UnitVisualRegistry.UnitVisual entry), "No visual registered for " + cardId);
                CheckPose(entry.Hold, "hold");
                CheckPose(entry.Run, "run");
                CheckPose(entry.Attack, "attack");
                CheckPose(entry.Defeated, "defeated");

                void CheckPose(Texture2D pose, string name)
                {
                    string path = $"Assets/Art/Units/{cardId}_{name}.png";
                    Require(pose != null && pose.width == 256 && pose.height == 256 && HasTextureSource(pose, path),
                        "Missing uniform art pose at " + path);
                    Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    Require(sprite != null && Mathf.Approximately(sprite.pivot.x, 128f) && Mathf.Approximately(sprite.pivot.y, 0f),
                        "Pose should use the common bottom-center pivot at " + path);
                }
            }
        }

        private static void AssertPrincessArt(PrincessVisualRegistryBinding binding)
        {
            Require(binding != null && binding.HasAllPoses && binding.MaterialTemplate != null,
                "The scene must register all five princess poses.");
            CheckPose(binding.Hold, "hold");
            CheckPose(binding.Advance, "advance");
            CheckPose(binding.Attack, "attack");
            CheckPose(binding.Retreat, "retreat");
            CheckPose(binding.Defeated, "defeated");

            void CheckPose(Texture2D texture, string pose)
            {
                string path = $"Assets/Art/Princess/void_princess_{pose}.png";
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                Require(texture.width == 512 && texture.height == 512 && HasTextureSource(texture, path) &&
                    sprite != null && sprite.pivot == new Vector2(256f, 16f) && importer != null && importer.alphaIsTransparency,
                    "A princess pose is missing its uniform canvas, alpha or shared foot anchor at " + path);
            }
        }

        private static void AssertPrincessPose(NinequeenBattleController controller, PrincessPose pose)
        {
            NinequeenBattleRenderer renderer = controller.Renderer;
            Require(renderer.LastPrincessUsesTexture && renderer.LastPrincessPose == pose,
                $"Expected textured princess pose {pose}, got {renderer.LastPrincessPose}.");
            Vector3 feet = renderer.LastPrincessGroundAnchor;
            Vector3 health = renderer.LastPrincessHealthAnchor;
            Require(Mathf.Abs(feet.x - health.x) <= 0.4f && health.y > feet.y + 1.2f,
                "The health bar must follow the head above the princess's ground anchor.");
            var sorting = renderer.transform.Find("Princess").GetComponent<SortingGroup>();
            Require(sorting != null && sorting.sortingOrder == -(int)(feet.y * 100f),
                "The princess must use her logical Y for sorting.");
        }

        private static void AssertPortraitArt(NinequeenPrincessPortrait portrait)
        {
            Require(portrait != null, "The loaded HUD needs its princess portrait component.");
            var binding = new SerializedObject(portrait);
            Image image = binding.FindProperty("portraitImage").objectReferenceValue as Image;
            Require(image != null && image.preserveAspect, "The portrait needs an image that preserves its sprite aspect.");
            RectTransform rect = image.rectTransform;
            Vector2 anchorsMin = rect.anchorMin;
            Vector2 anchorsMax = rect.anchorMax;
            Vector2 anchoredPosition = rect.anchoredPosition;
            Vector2 size = rect.sizeDelta;
            Vector2 pivot = rect.pivot;
            Vector3 scale = rect.localScale;
            Require(anchorsMin == Vector2.zero && anchorsMax == Vector2.one && anchoredPosition == Vector2.zero &&
                size == Vector2.zero && pivot == new Vector2(.5f, 0f),
                "The portrait image must fill its shared bottom-centered frame.");

            PrincessExpression automatic = portrait.Expression;
            var sprites = new HashSet<Sprite>();
            foreach (PrincessExpression expression in Enum.GetValues(typeof(PrincessExpression)))
            {
                string state = expression.ToString().ToLowerInvariant();
                string path = $"Assets/Art/Princess/Portraits/void_princess_{state}.png";
                Sprite sprite = binding.FindProperty(state).objectReferenceValue as Sprite;
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                Vector2Int sourceSize = AssertPortraitTransparency(path);
                Require(sprite != null && sprites.Add(sprite) && HasTextureSource(sprite.texture, path) &&
                    sprite.rect.size == new Vector2(sourceSize.x, sourceSize.y) &&
                    sprite.texture.width == sourceSize.x && sprite.texture.height == sourceSize.y &&
                    sprite.pivot == new Vector2(sourceSize.x * .5f, 0f) &&
                    importer != null && importer.textureType == TextureImporterType.Sprite &&
                    importer.spriteImportMode == SpriteImportMode.Single && importer.alphaIsTransparency &&
                    importer.DoesSourceTextureHaveAlpha(),
                    $"The {expression} portrait slot must use its distinct transparent single sprite at the source PNG's {sourceSize.x}×{sourceSize.y} resolution.");
                portrait.Show(expression);
                Require(portrait.Expression == expression && portrait.DisplayedSprite == sprite && image.color == Color.white,
                    $"The {expression} portrait must display its actual configured sprite.");
                Require(rect.anchorMin == anchorsMin && rect.anchorMax == anchorsMax && rect.anchoredPosition == anchoredPosition &&
                    rect.sizeDelta == size && rect.pivot == pivot && rect.localScale == scale,
                    "Changing portrait expressions must keep the frame and bottom anchor fixed.");
            }
            portrait.Show(automatic);
            Debug.Log("NINEQUEEN_SIX_PORTRAIT_ART_OK");
        }

        private static Vector2Int AssertPortraitTransparency(string path)
        {
            var pixels = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Require(ImageConversion.LoadImage(pixels, File.ReadAllBytes(path)) && pixels.width > 0 && pixels.height > 0,
                    "The source portrait PNG must decode at its original resolution: " + path);
                Color32[] data = pixels.GetPixels32();
                Require(data[0].a == 0 && data[pixels.width - 1].a == 0 &&
                    data[data.Length - pixels.width].a == 0 && data[data.Length - 1].a == 0 &&
                    Array.Exists(data, pixel => pixel.a > 0),
                    "Portrait corners must be transparent while the character remains visible: " + path);
                return new Vector2Int(pixels.width, pixels.height);
            }
            finally { UnityEngine.Object.Destroy(pixels); }
        }

        private static void AssertPortraitExpression(NinequeenPrincessPortrait portrait, PrincessExpression expression)
        {
            string state = expression.ToString().ToLowerInvariant();
            Sprite expected = new SerializedObject(portrait).FindProperty(state).objectReferenceValue as Sprite;
            Require(expected != null && portrait.Expression == expression && portrait.DisplayedSprite == expected,
                $"The live {expression} state must show its configured half-body portrait.");
        }

        private static bool CanMeasureGraphics() =>
            !Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

        private static bool HasTextureSource(Texture2D texture, string path) =>
            BundleDirectory() != null ? texture.name == Path.GetFileNameWithoutExtension(path) :
            AssetDatabase.GetAssetPath(texture) == path;

        private static void AssertPrefabBoot(NinequeenBattleController controller)
        {
            GameObject hud = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/{HudPath}.prefab");
            GameObject world = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/{WorldPath}.prefab");
            Require(hud != null && world != null && PrefabUtility.IsPartOfPrefabAsset(hud) &&
                PrefabUtility.IsPartOfPrefabAsset(world), "Both the HUD and world must be independently authored prefab assets.");
            Require(hud.GetComponent<NinequeenHud>() != null && hud.GetComponent<Canvas>() != null &&
                hud.GetComponent<CanvasScaler>()?.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize &&
                hud.GetComponent<GraphicRaycaster>() != null &&
                hud.transform.Find("Princess Portrait") != null && hud.transform.Find("Years") != null &&
                hud.transform.Find("Economy/Refit Heal/Potion Icon Slot") != null &&
                hud.transform.Find("Hand/Card Slot 0") != null &&
                hud.transform.Find("Combat HUD/Playback/Pause") != null &&
                hud.transform.Find("Settlement/Result/Reward 1") != null,
                "The HUD prefab must already contain the complete anchored uGUI hierarchy.");
            Require(world.GetComponent<NinequeenBattleRenderer>() != null &&
                world.GetComponent<NinequeenBattleRenderer>().CampBuildingVisuals != null &&
                world.GetComponent<UnitVisualRegistryBinding>()?.Registry != null &&
                world.GetComponent<PrincessVisualRegistryBinding>()?.HasAllPoses == true &&
                world.GetComponentInChildren<NinequeenCampView>(true) != null &&
                world.GetComponentInChildren<Camera>(true) != null,
                "The world prefab must carry its camera and battle presentation dependencies.");
            Require(UnityEngine.Object.FindObjectsByType<NinequeenHud>(FindObjectsSortMode.None).Length == 1 &&
                controller.Renderer != null && Camera.main.transform.IsChildOf(controller.Renderer.transform),
                "Boot must activate one HUD and the camera belonging to its loaded world.");
            var liveHud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Require(liveHud.transform.parent == null && liveHud.gameObject.scene == controller.gameObject.scene &&
                liveHud.GetComponent<Canvas>().isRootCanvas,
                "The loaded HUD must own its scene-root Canvas and its scale independently from the world.");
            if (BundledResourceValidation)
                Require(HasLoadedBundle("ninequeen-hud") && HasLoadedBundle("ninequeen-world") && HasLoadedBundle("ninequeen-art"),
                    "Bundle boot must load the HUD, world and the world's shared art dependency.");
            Debug.Log("NINEQUEEN_PREFAB_BOOT_OK");
        }

        private static bool HasLoadedBundle(string namePrefix)
        {
            foreach (AssetBundle bundle in AssetBundle.GetAllLoadedAssetBundles())
                if (Path.GetFileName(bundle.name).StartsWith(namePrefix, StringComparison.Ordinal)) return true;
            return false;
        }

        private static IEnumerable VerifyResourceLifecycle(NinequeenBattleController controller)
        {
            NinequeenResources resources = controller.VerificationResources;
            Require(resources != null, "The battle must own a shared resource service.");
            Task<NinequeenAsset<TextAsset>> firstLoad = resources.AcquireAsync<TextAsset>(FactionDataPath);
            Task<NinequeenAsset<TextAsset>> secondLoad = resources.AcquireAsync<TextAsset>(FactionDataPath);
            while (!firstLoad.IsCompleted || !secondLoad.IsCompleted) yield return null;
            using NinequeenAsset<TextAsset> first = firstLoad.GetAwaiter().GetResult();
            using NinequeenAsset<TextAsset> second = secondLoad.GetAwaiter().GetResult();
            Require(first.Asset != null && first.Asset == second.Asset,
                "Concurrent acquisitions of a shared battle resource must reuse the same asset.");

            var container = new GameObject("Ninequeen resource validation storage");
            container.SetActive(false);
            try
            {
                Task<NinequeenPrefabLease> firstRent = resources.RentAsync(WorldPath, container.transform);
                while (!firstRent.IsCompleted) yield return null;
                GameObject instance;
                using (NinequeenPrefabLease lease = firstRent.GetAwaiter().GetResult())
                {
                    instance = lease.Instance;
                    Require(instance != null && instance.transform.parent == container.transform &&
                        instance.GetComponentInChildren<Camera>(true) != null,
                        "A world rental must instantiate the real prefab under its requested parent.");
                    AssertLeasedCampBuildingAssets(instance, controller.Renderer.CampBuildingVisuals);
                    lease.SetVisible(false);
                    Require(!instance.activeSelf, "Hiding a rental must keep its instance while disabling it.");
                    lease.SetVisible(true);
                    Require(instance.activeSelf, "Showing a rental must reactivate its existing instance.");
                }
                Task<NinequeenPrefabLease> reuse = resources.RentAsync(WorldPath, container.transform);
                while (!reuse.IsCompleted) yield return null;
                using (NinequeenPrefabLease lease = reuse.GetAwaiter().GetResult())
                {
                    Require(lease.Instance == instance && instance.activeSelf,
                        "Renting a returned prefab must reuse and reactivate its pooled instance.");
                    AssertLeasedCampBuildingAssets(lease.Instance, controller.Renderer.CampBuildingVisuals);
                }

                AssertTextureVisibility(container, controller.Renderer.GetComponent<PrincessVisualRegistryBinding>().Hold);
                first.Dispose();
                Task collect = resources.CollectUnusedAsync();
                while (!collect.IsCompleted) yield return null;
                collect.GetAwaiter().GetResult();
                yield return null;
                Require(instance == null, "Explicit collection must remove idle pooled prefab instances.");
                Require(second.Asset != null && second.Asset.text.Contains("\"battlefield\"") &&
                    controller.Renderer != null && Camera.main != null,
                    "Collection must preserve resources still leased by the battle or another caller.");
                AssertCampBuildingTexturesLoaded(controller.Renderer.CampBuildingVisuals);
            }
            finally { UnityEngine.Object.Destroy(container); }
            Debug.Log(BundledResourceValidation ? "NINEQUEEN_ASSETBUNDLE_LIFECYCLE_OK" : "NINEQUEEN_RESOURCES_LIFECYCLE_OK");
        }

        private static void AssertTextureVisibility(GameObject container, Texture2D texture)
        {
            var layer = container.AddComponent<NinequeenTextureLayer>();
            var sameTexture = new GameObject("Texture visibility probe", typeof(RectTransform), typeof(RawImage));
            sameTexture.transform.SetParent(container.transform, false);
            RawImage graphic = sameTexture.GetComponent<RawImage>();
            graphic.texture = texture;
            var mesh = new GameObject("Disabled renderer probe", typeof(MeshRenderer));
            mesh.transform.SetParent(container.transform, false);
            MeshRenderer disabled = mesh.GetComponent<MeshRenderer>();
            disabled.enabled = false;
            layer.SetTargets(new Renderer[] { disabled }, new Graphic[] { graphic });
            layer.SetVisible(false);
            layer.SetVisible(false);
            Require(!graphic.enabled && graphic.texture == texture && !layer.IsVisible,
                "Hiding a texture layer must remove its draw without releasing its texture.");
            layer.SetVisible(true);
            Require(graphic.enabled && graphic.texture == texture && !disabled.enabled && layer.IsVisible,
                "Showing a texture layer must restore its initial visibility and reuse its texture.");
        }

        private static bool BundledResourceValidation => BundleDirectory() != null;

        private static string BundleDirectory()
        {
            string[] args = Environment.GetCommandLineArgs();
            int found = Array.IndexOf(args, "-ninequeen-bundles");
            if (found < 0) return null;
            Require(found + 1 < args.Length && Path.IsPathFullyQualified(args[found + 1]),
                "-ninequeen-bundles requires an absolute output directory.");
            return args[found + 1];
        }

        private static IEnumerable VerifyRewardReroll(NinequeenBattleController controller, BattleSession headless)
        {
            AssertPortraitExpression(UnityEngine.Object.FindFirstObjectByType<NinequeenHud>().Portrait, PrincessExpression.Smug);
            if (CanMeasureGraphics() && controller.View.WaveNumber == 1)
            {
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPortraitRewardSmug.png"));
                for (int frame = 0; frame < 3; frame++) yield return null;
            }
            if (controller.View.WaveNumber == 1 && controller.View.Gold >= 10)
            {
                int gold = controller.View.Gold;
                int hand = controller.View.Hand.Length;
                string oldChoices = string.Join(",", controller.Session.Build.RewardChoices.Select(card => card.id));
                Click("Reward Reroll");
                Require(headless.RerollRewards() == ActionResult.Ok && controller.View.Gold == gold - 10 &&
                    controller.View.Gold == headless.Build.Gold && controller.View.Hand.Length == hand &&
                    controller.View.Phase == BattlePhase.Reward && controller.HasSettlement &&
                    string.Join(",", controller.Session.Build.RewardChoices.Select(card => card.id)) != oldChoices,
                    "The reward reroll must charge 10G and update candidates while keeping the selection open.");
                yield return null;
                yield return null;
                Require(Control("Gold").GetComponent<TMP_Text>().text == controller.View.Gold + " G" && controller.HasSettlement,
                    "The reward modal's gold display must retain the new balance across rendered frames.");
            }
        }

        private static void ClaimReward(NinequeenBattleController controller, BattleSession headless)
        {
            ReadOnlySpan<HandCardView> choices = controller.View.RewardChoicesSpan;
            Require(choices.Length == 3 && headless.Build.RewardChoices.Count == 3, "A prologue reward should offer three cards.");
            for (int i = 0; i < choices.Length; i++)
                Require(choices[i].Id == headless.Build.RewardChoices[i].id &&
                    Control($"Reward {i + 1}").GetComponent<Button>().interactable,
                    "The displayed reward choices must match the deterministic session.");
            int before = controller.Session.Build.DeckCount;
            int handBefore = controller.View.Hand.Length;
            int finishedYear = controller.View.WaveNumber;
            int selection = (finishedYear + 1) % choices.Length;
            string picked = choices[selection].Id;
            string firstDiscard = choices[selection == 0 ? 1 : 0].Id;
            string secondDiscard = choices[selection == 2 ? 1 : 2].Id;
            RunSnapshot beforeCards = controller.Session.Build.CaptureRunSnapshot();
            controller.ContinueSettlement();
            Require(controller.HasSettlement && controller.View.Phase == BattlePhase.Reward &&
                GameObject.Find("Continue") == null, "Settlement must not be skippable while the reward is pending.");
            Require(!Control("Pause").GetComponent<Button>().IsInteractable(),
                "Battle controls must not be interactable while choosing a reward.");
            Click($"Reward {selection + 1}");
            Require(headless.ChooseReward(selection) == ActionResult.Ok && !controller.HasSettlement &&
                controller.View.Phase == headless.Build.Phase && controller.View.RewardChoices.Length == 0 &&
                controller.View.WaveNumber == finishedYear + 1 &&
                controller.Session.Build.DeckCount == before + 3 && headless.Build.DeckCount == before + 3 &&
                controller.View.Hand.Length == headless.Build.Hand.Count &&
                controller.View.Hand.Length == handBefore + 1,
                "The reward transition must add exactly the selected card to the hand.");
            RunSnapshot afterCards = controller.Session.Build.CaptureRunSnapshot();
            int discardCount = afterCards.discardPile.Count;
            Require(afterCards.hand[afterCards.hand.Count - 1] == picked &&
                afterCards.drawPile.Count == beforeCards.drawPile.Count &&
                discardCount == beforeCards.discardPile.Count + 2 &&
                afterCards.discardPile[discardCount - 2] == firstDiscard && afterCards.discardPile[discardCount - 1] == secondDiscard,
                "The clicked card must go straight to the hand and the remaining two into the discard pile.");
            controller.ChooseReward((selection + 1) % 3);
            Require(controller.View.Hand.Length == handBefore + 1 && controller.Session.Build.DeckCount == before + 3,
                "A second click after settlement must not grant another reward.");
        }

        private static string Artifact(string name) =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName, name);

        private static bool HasArgument(string argument) =>
            Array.IndexOf(Environment.GetCommandLineArgs(), argument) >= 0;

        private static void Prepare(NinequeenBattleController controller, BattleSession headless)
        {
            BattleGrid board = controller.Session.Build.Grid;
            if (!board.HasPrincess)
                PlayBoth(FindHand(controller, card => card.type == CardType.Princess), new GridPos(2, 2));

            int maximum = 100;
            while (controller.Session.Build.Phase == BattlePhase.Build && maximum-- > 0)
            {
                int choice = -1;
                GridPos target = default;
                float score = 0;
                var hand = controller.Session.Build.Hand;
                for (int index = 0; index < hand.Count; index++)
                {
                    CardSpec card = hand[index];
                    if (card.type != CardType.Troop && card.type != CardType.Tower) continue;
                    int firstRanks = Math.Min(card.baseUnitCount, Battlefield2DConfig.MaxActiveTroopsPerCell);
                    float value = card.damage * firstRanks / Mathf.Max(0.1f, card.interval);
                    if (value <= score) continue;
                    GridCell candidate = FindPlacement(card.id);
                    if (candidate == null) continue;
                    score = value;
                    choice = index;
                    target = candidate.Pos;
                }

                if (choice >= 0) PlayBoth(choice, target);
                else if (hand.Count > 2)
                {
                    controller.Sell(0);
                    Require(headless.Sell(0) == ActionResult.Ok, "The headless session rejected a mirrored sale.");
                }
                else
                {
                    controller.TryFinishPrep();
                    Require(headless.TryStartPreparedWave(), "The headless session did not start from an exhausted hand.");
                    break;
                }
            }

            GridCell FindPlacement(string cardId)
            {
                GridCell stack = null;
                foreach (GridCell cell in board.AllCells())
                {
                    if (!controller.Session.Build.CanPlace(cardId, cell.Pos, out _)) continue;
                    if (!cell.Occupied) return cell;
                    if (stack == null) stack = cell;
                }
                return stack;
            }

            void PlayBoth(int handIndex, GridPos target)
            {
                controller.Play(handIndex, target);
                Require(headless.PlayHand(handIndex, target) == ActionResult.Ok,
                    "The headless session rejected a mirrored placement.");
            }
        }

        private static bool Expand(NinequeenBattleController controller, BattleSession headless)
        {
            BattleGrid board = controller.Session.Build.Grid;
            int before = GridUnlockCount(controller.View);
            if (before == 9)
            {
                GameObject corner = Control("Camp Cell 0 0");
                Click(corner.name);
                Require(controller.View.Phase == BattlePhase.Expand && GridUnlockCount(controller.View) == before,
                    "A diagonal-only tile used the expansion.");
            }
            foreach (GridCell cell in board.AllCells())
            {
                if (!board.CanUnlock(cell.Pos)) continue;
                string name = $"Camp Cell {cell.Pos.X} {cell.Pos.Y}";
                GameObject candidate = Control(name);
                Require(candidate.GetComponent<Image>().raycastTarget &&
                    candidate.transform.Find("Name").GetComponent<TMP_Text>().text.Contains("+"),
                    "The eligible tile was not highlighted as actionable.");
                Click(name);
                return controller.View.Phase == BattlePhase.Build &&
                    GridUnlockCount(controller.View) == before + 1 && board.IsUnlocked(cell.Pos) &&
                    headless.Build.Expand(cell.Pos) && headless.Build.Grid.UnlockMask == board.UnlockMask;
            }
            return false;
        }

        private static int GridUnlockCount(BattleViewState view)
        {
            int count = 0;
            foreach (ref readonly CellView cell in view.CellSpan)
                if (cell.IsUnlocked) count++;
            return count;
        }

        private static IEnumerator VerifyPortraitEating(NinequeenBattleController controller)
        {
            GameObject card = Control("Card 0");
            GameObject portrait = Control("Princess Portrait");
            var data = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left, pointerDrag = card, position = ScreenBounds(card).center
            };
            ExecuteEvents.ExecuteHierarchy(card, data, ExecuteEvents.beginDragHandler);
            data.position = ScreenBounds(portrait).center;
            ExecuteEvents.ExecuteHierarchy(card, data, ExecuteEvents.dragHandler);
            ExecuteEvents.ExecuteHierarchy(portrait, data, ExecuteEvents.pointerEnterHandler);
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            AssertPortraitExpression(hud.Portrait, PrincessExpression.Smug);
            Require(Control("Feed Hint").GetComponent<TMP_Text>().text.Contains("+10"),
                "A hovered portrait must smile and show the card-sale reward.");
            if (CanMeasureGraphics())
            {
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPortraitFeedSmug.png"));
                for (int frame = 0; frame < 3; frame++) yield return null;
            }
            ExecuteEvents.ExecuteHierarchy(portrait, data, ExecuteEvents.pointerExitHandler);
            AssertPortraitExpression(hud.Portrait, PrincessExpression.Neutral);

            Camera camera = Camera.main;
            float size = camera.orthographicSize;
            Vector3 position = camera.transform.position;
            Vector2 ground = controller.Renderer.Camp.CellScreenPosition(new GridPos(2, 2));
            controller.SetVerificationCameraInput(ground, wheel: 40, middleHeld: true);
            double until = Time.realtimeSinceStartupAsDouble + .2;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
            Require(Mathf.Abs(camera.orthographicSize - size) < .03f && Vector3.Distance(camera.transform.position, position) < .03f,
                "Dragging a hand card over the camp must block camera scrolling and panning.");
            controller.SetVerificationCameraInput(ground);
            yield return null;
            controller.ClearVerificationCameraInput();
            data.position = ScreenBounds(portrait).center;
            ExecuteEvents.ExecuteHierarchy(portrait, data, ExecuteEvents.pointerEnterHandler);
            ExecuteEvents.ExecuteHierarchy(portrait, data, ExecuteEvents.dropHandler);
            ExecuteEvents.ExecuteHierarchy(card, data, ExecuteEvents.endDragHandler);
        }

        private static IEnumerable VerifyResponsiveHud(BattlePhase phase)
        {
            var sizes = new[] { new Vector2Int(1920, 1080), new Vector2Int(2048, 1080),
                new Vector2Int(2560, 1440), new Vector2Int(3840, 2160) };
            var canvas = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>().GetComponent<Canvas>();
            using (var gameView = new GameViewResolution())
            {
                foreach (Vector2Int size in sizes)
                {
                    gameView.Select(size);
                    bool reproduceCrop = phase == BattlePhase.Build && size.x == 1920;
                    if (reproduceCrop) gameView.ReproducePreviewCrop();
                    double waitUntil = EditorApplication.timeSinceStartup + 8;
                    while ((Screen.width != size.x || Screen.height != size.y || !gameView.FrameFitsInPreview()) &&
                        EditorApplication.timeSinceStartup < waitUntil)
                        yield return null;
                    for (int i = 0; i < 4; i++) yield return null;
                    Require(Screen.width == size.x && Screen.height == size.y &&
                        Camera.main.pixelWidth == size.x && Camera.main.pixelHeight == size.y,
                        $"Requested Game View {size.x}×{size.y} but rendered {Screen.width}×{Screen.height}.");
                    Require(Mathf.Abs(canvas.scaleFactor - size.y / 900f) < 0.01f,
                        $"The HUD should scale with view height at {size.x}×{size.y}.");
                    Require(gameView.FrameFitsInPreview(), $"The Game View preview must show the whole {size.x}×{size.y} frame.");
                    if (reproduceCrop) Debug.Log("NINEQUEEN_GAME_VIEW_CROP_RECOVERED 1920x1080");

                    Canvas.ForceUpdateCanvases();
                    var screen = new Rect(0f, 0f, size.x, size.y);
                    AssertResponsiveLayout(phase, screen);
                    string label = $"{phase}_{size.x}x{size.y}";
                    ScreenCapture.CaptureScreenshot(Artifact($"NinequeenHud_{label}.png"));
                    for (int i = 0; i < 3; i++) yield return null;
                    Debug.Log($"NINEQUEEN_HUD_RESOLUTION_OK {label} scale={canvas.scaleFactor:F2}");
                }
            }
            for (int i = 0; i < 4; i++) yield return null;
        }

        private static void AssertResponsiveLayout(BattlePhase phase, Rect screen)
        {
            if (phase == BattlePhase.Build)
            {
                Rect economy = AssertHudPanel("Economy", screen, "Gold", "Refit Heal");
                Rect years = AssertHudPanel("Years", screen, "Year Track");
                Rect portrait = AssertHudPanel("Princess Portrait", screen, "Portrait Art", "Feed Hint");
                Rect hand = AssertHudPanel("Hand", screen, "Card 0");
                Rect campaign = AssertHudPanel("Campaign", screen, "Stage 1", "Stress Test");
                Require(!portrait.Overlaps(hand) && !economy.Overlaps(years) && !years.Overlaps(campaign),
                    "The portrait, cards, economy and years track must occupy separate screen areas.");
                AssertInside(ScreenBounds(Control("Camp Cell 0 0")), screen, "Camp Cell 0 0");
                AssertInside(ScreenBounds(Control("Camp Cell 4 4")), screen, "Camp Cell 4 4");
                Require(!ScreenBounds(Control("Camp Cell 0 4")).Overlaps(portrait) &&
                    !ScreenBounds(Control("Camp Cell 4 4")).Overlaps(hand),
                    "The portrait and hand must leave the entire camp ground accessible.");
                AssertHudHit("Camp Cell 2 2");
                AssertHudHit("Camp Cell 0 4");
                AssertHudHit("Camp Cell 4 4");
                AssertHudHit("Card 0");
                AssertHudHit("Princess Portrait");
                if (screen.width == 3840f) AssertDragGhostFits(screen);
            }
            else if (phase == BattlePhase.Battle)
            {
                Rect strength = AssertHudPanel("Army Strength", screen, "Strength Track");
                Rect playback = AssertHudPanel("Playback", screen, "Speed 1x", "Pause");
                AssertHudPanel("Princess Commands", screen, "Retreat", "Hold", "Advance");
                Require(!strength.Overlaps(playback), "The strength readout must leave room for playback controls.");
                AssertHudHit("Pause");
                AssertHudHit("Retreat");
                AssertHudHit("Hold");
                AssertHudHit("Advance");
            }
            else
            {
                AssertHudPanel("Result", screen, "Result Text", "Reward Prompt", "Reward 1", "Reward 2", "Reward 3", "Reward Reroll");
                Rect prompt = ScreenBounds(Control("Reward Prompt"));
                Rect previous = default;
                for (int i = 1; i <= 3; i++)
                {
                    string button = "Reward " + i;
                    Rect bounds = ScreenBounds(Control(button));
                    Require(!bounds.Overlaps(prompt) && (i == 1 || bounds.xMin >= previous.xMax),
                        "Each reward option must have separate space below its prompt.");
                    previous = bounds;
                    AssertHudHit(button);
                }
            }
        }

        private static Rect AssertHudPanel(string name, Rect screen, params string[] controls)
        {
            GameObject panel = Control(name);
            Rect bounds = ScreenBounds(panel);
            AssertInside(bounds, screen, name);
            foreach (string control in controls)
                AssertInside(ScreenBounds(Control(control)), bounds, control);
            foreach (TMP_Text label in panel.GetComponentsInChildren<TMP_Text>())
            {
                if (string.IsNullOrEmpty(label.text)) continue;
                label.ForceMeshUpdate();
                Require(!label.isTextTruncated, $"{name}/{label.name} is clipped at {Screen.width}×{Screen.height}: {label.text}");
            }
            return bounds;
        }

        private static void AssertInside(Rect child, Rect parent, string name)
        {
            const float tolerance = 1f;
            Require(child.width > 0f && child.height > 0f &&
                child.xMin >= parent.xMin - tolerance && child.yMin >= parent.yMin - tolerance &&
                child.xMax <= parent.xMax + tolerance && child.yMax <= parent.yMax + tolerance,
                $"HUD panel or control '{name}' is outside its container at {Screen.width}×{Screen.height}.");
        }

        private static Rect ScreenBounds(GameObject control)
        {
            var corners = new Vector3[4];
            ((RectTransform)control.transform).GetWorldCorners(corners);
            Camera camera = EventCamera(control);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Camera EventCamera(GameObject control)
        {
            Canvas canvas = control.GetComponentInParent<Canvas>();
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }

        private static void AssertHudHit(string name)
        {
            GameObject target = Control(name);
            var eventData = new PointerEventData(EventSystem.current) { position = ScreenBounds(target).center };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            Require(hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(target.transform),
                $"Raycasting the center of '{name}' missed it at {Screen.width}×{Screen.height}.");
        }

        private static void AssertDragGhostFits(Rect screen)
        {
            GameObject card = Control("Card 0");
            var pointer = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = card,
                position = ScreenBounds(card).center
            };
            Require(ExecuteEvents.ExecuteHierarchy(card, pointer, ExecuteEvents.beginDragHandler) != null,
                "Could not begin a 4K card drag.");
            try
            {
                pointer.position = new Vector2(screen.xMax - 1f, screen.yMax - 1f);
                ExecuteEvents.ExecuteHierarchy(card, pointer, ExecuteEvents.dragHandler);
                AssertInside(ScreenBounds(Control("Dragged Card")), screen, "Dragged Card");
            }
            finally
            {
                ExecuteEvents.ExecuteHierarchy(card, pointer, ExecuteEvents.endDragHandler);
            }
        }

        private sealed class GameViewResolution : IDisposable
        {
            private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly EditorWindow window;
            private readonly MethodInfo selectSize;
            private readonly MethodInfo snapZoom;
            private readonly PropertyInfo zoomAreaScale;
            private readonly Type sizeType;
            private readonly object fixedResolution;
            private readonly object group;
            private readonly MethodInfo addSize;
            private readonly MethodInfo removeSize;
            private readonly int originalIndex;
            private readonly int firstAddedIndex;
            private int addedCount;

            public GameViewResolution()
            {
                // Unity's Game View size selector is editor-only and has no public API.
                Assembly editor = typeof(EditorWindow).Assembly;
                Type gameView = editor.GetType("UnityEditor.GameView", true);
                Type sizes = editor.GetType("UnityEditor.GameViewSizes", true);
                sizeType = editor.GetType("UnityEditor.GameViewSize", true);
                fixedResolution = Enum.Parse(editor.GetType("UnityEditor.GameViewSizeType", true), "FixedResolution");
                window = EditorWindow.GetWindow(gameView);
                originalIndex = (int)gameView.GetProperty("selectedSizeIndex", Instance).GetValue(window);
                selectSize = gameView.GetMethod("SizeSelectionCallback", Instance);
                snapZoom = gameView.GetMethod("SnapZoom", Instance);
                zoomAreaScale = gameView.GetProperty("zoomAreaScale", Instance);
                object sizesInstance = typeof(ScriptableSingleton<>).MakeGenericType(sizes).GetProperty("instance").GetValue(null);
                group = sizes.GetProperty("currentGroup", Instance).GetValue(sizesInstance);
                Type groupType = group.GetType();
                addSize = groupType.GetMethod("AddCustomSize", Instance);
                removeSize = groupType.GetMethod("RemoveCustomSize", Instance);
                firstAddedIndex = (int)groupType.GetMethod("GetTotalCount", Instance).Invoke(group, null);
            }

            public void Select(Vector2Int size)
            {
                object value = Activator.CreateInstance(sizeType, fixedResolution, size.x, size.y, "Ninequeen HUD validation");
                addSize.Invoke(group, new[] { value });
                selectSize.Invoke(window, new object[] { firstAddedIndex + addedCount++, null });
                window.Repaint();
            }

            public void ReproducePreviewCrop()
            {
                Require(NinequeenGameViewFit.TryGetPreviewBounds(window, out Rect viewport, out Rect preview),
                    "The preview must have a drawable area to reproduce the crop.");
                float scale = ((Vector2)zoomAreaScale.GetValue(window)).y;
                float fit = scale * Mathf.Min(viewport.width / preview.width, viewport.height / preview.height);
                snapZoom.Invoke(window, new object[] { Mathf.Max(1.2f, fit * 1.2f) });
                Require(!FrameFitsInPreview(), "The enlarged fixed-resolution preview should reproduce a cropped Game View.");
            }

            public bool FrameFitsInPreview()
            {
                if (!NinequeenGameViewFit.TryGetPreviewBounds(window, out Rect viewport, out Rect preview)) return false;
                const float tolerance = 1f;
                return preview.xMin >= viewport.xMin - tolerance && preview.yMin >= viewport.yMin - tolerance &&
                    preview.xMax <= viewport.xMax + tolerance && preview.yMax <= viewport.yMax + tolerance;
            }

            public void Dispose()
            {
                selectSize.Invoke(window, new object[] { originalIndex, null });
                while (addedCount > 0)
                    removeSize.Invoke(group, new object[] { firstAddedIndex + --addedCount });
                window.Repaint();
            }
        }

        private static IEnumerator VerifyCameraInput(NinequeenBattleController controller, bool preparation)
        {
            Camera camera = Camera.main;
            double settleUntil = Time.realtimeSinceStartupAsDouble + 0.42;
            while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;
            AssertBattlefieldFraming(controller.Session.Config, preparation);
            float defaultSize = camera.orthographicSize;
            Vector3 defaultPosition = camera.transform.position;

            foreach (string name in preparation ? new[] { "Princess Portrait", "Hand" } : new[] { "Pause" })
            {
                Vector2 panel = RectTransformUtility.WorldToScreenPoint(null, Control(name).transform.position);
                controller.SetVerificationCameraInput(panel, wheel: 12, middleHeld: true);
                yield return null;
                controller.SetVerificationCameraInput(panel + Vector2.left * 10f, middleHeld: true);
                yield return null;
                controller.SetVerificationCameraInput(panel);
                yield return null;
            }
            Require(Mathf.Abs(camera.orthographicSize - defaultSize) < 0.03f &&
                Vector3.Distance(camera.transform.position, defaultPosition) < 0.03f,
                "The board, hand and battle controls must consume camera gestures.");

            NinequeenBattleRenderer renderer = controller.Renderer;
            Vector3 portraitFocus = renderer.LastPrincessGroundAnchor + Vector3.up * 0.8f;
            Vector2 world = camera.WorldToScreenPoint(portraitFocus);
            controller.SetVerificationCameraInput(world, wheel: -40);
            settleUntil = Time.realtimeSinceStartupAsDouble + 0.48;
            while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;
            Require(camera.orthographicSize > defaultSize * 1.1f && camera.orthographicSize <= defaultSize * 1.19f,
                "Zooming out must respond to the wheel and stop at the background limit.");
            Require(Vector2.Distance(camera.WorldToScreenPoint(portraitFocus), world) < 5f,
                "Zooming out must keep the world point under the cursor steady.");

            controller.SetVerificationCameraInput(world, wheel: 40);
            settleUntil = Time.realtimeSinceStartupAsDouble + 0.62;
            while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;
            float closeupSize = Mathf.Min(defaultSize * .12f, 2.5f);
            Require(camera.orthographicSize <= closeupSize + .03f && camera.orthographicSize >= closeupSize - .001f,
                "Zooming in must reach the close-up view and stop at its limit.");
            Require(Vector2.Distance(camera.WorldToScreenPoint(portraitFocus), world) < 5f,
                "Zooming in over the princess must keep her under the cursor.");
            Vector3 feet = camera.WorldToViewportPoint(renderer.LastPrincessGroundAnchor);
            Vector3 health = camera.WorldToViewportPoint(renderer.LastPrincessHealthAnchor);
            Require(renderer.LastPrincessUsesTexture && feet.x > 0.04f && feet.x < 0.92f &&
                feet.y > (preparation ? 0.21f : 0.15f) && health.y < 0.89f && health.y - feet.y > 0.26f,
                $"The princess's art must fill at least a quarter of the view height and stay clear of the HUD. Texture={renderer.LastPrincessUsesTexture}, feet={feet}, health={health}, size={camera.orthographicSize}, prep={preparation}");
            if (preparation) ScreenCapture.CaptureScreenshot(Artifact("NinequeenPrincessCloseUp.png"));

            Vector3 zoomedPosition = camera.transform.position;
            controller.SetVerificationCameraInput(world, middleHeld: true);
            yield return null;
            controller.SetVerificationCameraInput(world + new Vector2(camera.pixelWidth * 0.19f, camera.pixelHeight * 0.20f), middleHeld: true);
            yield return null;
            controller.SetVerificationCameraInput(world);
            settleUntil = Time.realtimeSinceStartupAsDouble + 0.42;
            while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;
            Vector3 moved = camera.transform.position - zoomedPosition;
            Require(moved.x < -0.15f && moved.y < -0.15f &&
                Mathf.Abs(moved.x) <= controller.Session.Config.fieldWidth * 0.5f &&
                Mathf.Abs(moved.y) <= (controller.Session.Config.yMax - controller.Session.Config.yMin) * 0.5f,
                "A middle-button drag must move the camera in both axes and stay inside the safe battlefield area.");
            controller.ClearVerificationCameraInput();
        }

        private static void AssertBattlefieldFraming(Battlefield2DConfig config, bool preparation)
        {
            Camera camera = Camera.main;
            Vector3 lower = camera.WorldToViewportPoint(new Vector3(0f, config.yMin, 0f));
            Vector3 upper = camera.WorldToViewportPoint(new Vector3(config.fieldWidth, config.yMax, 0f));
            Vector3 camp = camera.WorldToViewportPoint(new Vector3(NinequeenCampView.LeftEdge, config.yMin, 0f));
            Require(camera.orthographicSize > 5.6f && camp.x >= 0.015f && lower.x > camp.x &&
                upper.x <= 0.98f && lower.y >= (preparation ? 0.19f : 0.13f) && upper.y <= 0.9f,
                "The full five-row ground should fit in the playable viewport with room for the HUD.");
        }

        private static void CompareTick(Battle2D presented, Battle2D headless, ref int eventCursor)
        {
            bool equal = presented.TickCount == headless.TickCount && presented.IsOver == headless.IsOver &&
                presented.Victory == headless.Victory && presented.TotalDamage == headless.TotalDamage &&
                presented.TotalSwings == headless.TotalSwings && presented.FriendlyDeaths == headless.FriendlyDeaths &&
                presented.EnemyDeaths == headless.EnemyDeaths && presented.GoldEarned == headless.GoldEarned &&
                presented.Events.Count == headless.Events.Count;
            if (!equal) throw new InvalidOperationException("Combat counters diverged from the headless session at tick " + presented.TickCount);

            ReadOnlySpan<EntityFrame> left = presented.EntitySpan;
            ReadOnlySpan<EntityFrame> right = headless.EntitySpan;
            if (left.Length != right.Length) throw new InvalidOperationException("The headless entity count diverged.");
            for (int i = 0; i < left.Length; i++)
            {
                EntityFrame a = left[i];
                EntityFrame b = right[i];
                if (a.Id != b.Id || a.CardIndex != b.CardIndex || a.Flags != b.Flags ||
                    a.SourceX != b.SourceX || a.SourceY != b.SourceY ||
                    a.Hp != b.Hp || a.MaxHp != b.MaxHp || a.Shield != b.Shield ||
                    !SameBits(a.X, b.X) || !SameBits(a.Y, b.Y) || !SameBits(a.Facing, b.Facing))
                    throw new InvalidOperationException("The headless entity frame diverged at tick " + presented.TickCount);
            }

            for (; eventCursor < presented.Events.Count; eventCursor++)
            {
                BattleEvent a = presented.Events[eventCursor];
                BattleEvent b = headless.Events[eventCursor];
                if (a.Kind != b.Kind || a.CardId != b.CardId || a.IsEnemy != b.IsEnemy || a.IsPrincess != b.IsPrincess ||
                    !SameBits(a.Facing, b.Facing) || a.SourceId != b.SourceId || a.TargetId != b.TargetId || a.Amount != b.Amount ||
                    !SameBits(a.X, b.X) || !SameBits(a.Y, b.Y) || !SameBits(a.SourceX, b.SourceX) ||
                    !SameBits(a.SourceY, b.SourceY) || !SameBits(a.RadiusX, b.RadiusX) || !SameBits(a.RadiusY, b.RadiusY))
                    throw new InvalidOperationException("The headless event stream diverged at tick " + presented.TickCount);
            }
        }

        private static bool SameBits(float a, float b) =>
            BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        private static int CountAt(BattleViewState view, GridPos pos)
        {
            int count = 0;
            foreach (ref readonly EntityFrame frame in view.EntitySpan)
                if ((frame.Flags & (EntityFrameFlags.HasSource | EntityFrameFlags.Princess)) == EntityFrameFlags.HasSource &&
                    frame.SourceX == pos.X && frame.SourceY == pos.Y)
                    count++;
            return count;
        }

        private static float FrontAt(BattleViewState view, GridPos pos)
        {
            float x = float.NegativeInfinity;
            foreach (ref readonly EntityFrame frame in view.EntitySpan)
                if ((frame.Flags & (EntityFrameFlags.HasSource | EntityFrameFlags.Princess)) == EntityFrameFlags.HasSource &&
                    frame.SourceX == pos.X && frame.SourceY == pos.Y)
                    x = Mathf.Max(x, frame.X);
            return x;
        }

        private static EntityFrame ReadPrincess(BattleViewState view)
        {
            foreach (ref readonly EntityFrame frame in view.EntitySpan)
                if ((frame.Flags & EntityFrameFlags.Princess) != 0) return frame;
            throw new InvalidOperationException("Princess is absent from the view buffer.");
        }

        private static int FindHand(NinequeenBattleController controller, Predicate<CardSpec> match)
        {
            var hand = controller.Session.Build.Hand;
            for (int index = 0; index < hand.Count; index++)
                if (match(hand[index])) return index;
            return -1;
        }

        private static void Click(string name)
        {
            GameObject target = Control(name);
            var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            Require(ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.pointerClickHandler) != null,
                "No click receiver for " + name);
        }

        private static void Drag(int index, string destination)
        {
            Require(index >= 0, "The requested card is missing.");
            GameObject source = Control("Card " + index);
            GameObject target = Control(destination);
            var data = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                pointerDrag = source,
                position = ScreenBounds(source).center
            };
            Require(ExecuteEvents.ExecuteHierarchy(source, data, ExecuteEvents.beginDragHandler) != null,
                "No drag receiver for " + source.name);
            data.position = ScreenBounds(target).center;
            data.pointerCurrentRaycast = new RaycastResult { gameObject = target };
            data.pointerEnter = target;
            data.dragging = true;
            ExecuteEvents.ExecuteHierarchy(source, data, ExecuteEvents.dragHandler);
            ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.dropHandler);
            ExecuteEvents.ExecuteHierarchy(source, data, ExecuteEvents.endDragHandler);
        }

        private static GameObject Control(string name)
        {
            GameObject target = GameObject.Find(name);
            Require(target != null, "Could not find the active UI control " + name);
            return target;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class PrologueReplay
        {
            public List<WaveResult> waves = new List<WaveResult>();
            public int headlessVerifiedTicks;
        }

        [Serializable]
        private sealed class WaveResult
        {
            public int stage;
            public int wave;
            public string phase;
            public int ticks;
            public int hp;
            public int gold;
            public int enemyKills;
            public int friendlyDeaths;
            public int attacks;
        }

        [Serializable]
        private sealed class RenderMetrics
        {
            public string graphics;
            public string device;
            public string unityVersion;
            public int prologueWaves;
            public bool interactionsPassed;
            public int frames;
            public int cameraRenders;
            public int soldiers;
            public int texturedSoldiers;
            public int rebelSoldiers;
            public int peakRunningSprites;
            public int peakRebelRunSprites;
            public int peakMixedFactionBatches;
            public int peakAttackSprites;
            public int peakCorpses;
            public int peakBolts;
            public int peakRebelAttackSprites;
            public int peakRebelCorpses;
            public long managedDrawBytes;
            public int startTick;
            public int endTick;
            public int gpuTimingSamples;
            public int sameRuntimeHeadlessTicks;
            public int width;
            public int height;
            public double fps;
            public double frameMilliseconds;
            public double instancedSubmissions;
            public double drawCalls;
            public double triangles;
            public double rendererCpuMilliseconds;
            public double renderThreadMilliseconds;
            public double gpuMilliseconds;
        }
    }
}
