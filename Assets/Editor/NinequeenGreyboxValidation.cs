using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Ninequeen.Battle;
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
    public static class NinequeenGreyboxValidation
    {
        private const string ScenePath = "Assets/Scenes/NinequeenBattle.unity";
        private const string PendingKey = "Ninequeen.Greybox.Validation";
        private static IEnumerator steps;
        private static int lastFrame = -1;
        private static double deadline;
        private static int renderCount;
        private static int errorCount;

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
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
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
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception) errorCount++;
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
            Require(controller.View.Cells.Length == 25 && GridUnlockCount(controller.View) == 9,
                "Preparation should show 25 tiles with 9 unlocked.");
            Require(GameObject.Find("Refit Upgrade") == null, "The standalone upgrade button is still visible.");

            int nonPrincess = FindHand(controller, card => card.type != CardType.Princess);
            Drag(nonPrincess, "Cell 2 2");
            Require(!controller.Session.Build.Grid.At(new GridPos(2, 2)).Occupied, "A soldier entered the board before the princess.");

            int firstReroll = controller.Session.Build.GetRerollCost();
            Click("Reroll");
            Require(controller.Session.Build.GetRerollCost() > firstReroll, "Reroll price did not increase.");
            yield return null;
            int princessCard = FindHand(controller, card => card.type == CardType.Princess);
            Require(princessCard >= 0, "Reroll removed the princess.");
            Drag(princessCard, "Cell 2 2");
            Require(controller.Session.Build.Grid.HasPrincess, "Drag and drop did not place the princess.");
            yield return null;

            Click("Refit Move");
            Click("Cell 2 2");
            Click("Cell 1 1");
            Require(controller.Session.Build.Grid.PrincessPos.Equals(new GridPos(1, 1)), "Refit did not move the princess.");
            yield return null;

            int soldier = FindHand(controller, card => card.id == "ash_squire");
            Drag(soldier, "Cell 2 1");
            yield return null;
            var squadPos = new GridPos(2, 1);
            GameObject soldierCell = Control("Cell 2 1");
            GridCell squad = controller.Session.Build.Grid.At(squadPos);
            int originalCount = squad.actualUnitCount;
            int handBeforeStack = controller.Session.Build.Hand.Count;
            int goldBeforeStack = controller.Session.Build.Gold;
            int duplicate = FindHand(controller, card => card.id == "ash_squire");
            int firstRanks = CountAt(controller.View, squadPos);
            Drag(duplicate, "Cell 2 1");
            yield return null;
            Require(squad.level == 2 && squad.actualUnitCount == originalCount + squad.Card.extraUnitsPerUpgrade &&
                controller.Session.Build.Hand.Count == handBeforeStack - 1 && controller.Session.Build.Gold == goldBeforeStack,
                "Dropping a duplicate on its squad did not stack and expand it.");
            Require(soldierCell.transform.Find("Level").GetComponent<TMP_Text>().text == "Lv 2" &&
                soldierCell.transform.Find("Unit Count").GetComponent<TMP_Text>().text == $"×{squad.actualUnitCount}" &&
                CountAt(controller.View, squadPos) == firstRanks && controller.View.ArmyStrength.FriendlyReserveUnits > 0,
                "The board and formation preview did not refresh from the stack.");
            var hover = new PointerEventData(EventSystem.current) { pointerEnter = soldierCell };
            ExecuteEvents.ExecuteHierarchy(soldierCell, hover, ExecuteEvents.pointerEnterHandler);
            int linkedSoldiers = CountAt(controller.View, squadPos);
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Require(linkedSoldiers > 0 && hud != null && hud.HighlightedCell == squadPos,
                "The board hover did not highlight the linked squad preview.");
            if (CanMeasureGraphics())
            {
                ScreenCapture.CaptureScreenshot(Artifact("NinequeenPrep.png"));
                for (int frame = 0; frame < 4; frame++) yield return null;
            }
            ExecuteEvents.ExecuteHierarchy(soldierCell, hover, ExecuteEvents.pointerExitHandler);

            int beforeGold = controller.Session.Build.Gold;
            int beforeCards = controller.Session.Build.Hand.Count;
            Drag(0, "Well");
            Require(controller.Session.Build.Gold > beforeGold && controller.Session.Build.Hand.Count == beforeCards - 1,
                "Well drag and drop did not sell exactly one card.");
            yield return null;

            while (controller.Session.Build.Phase == BattlePhase.Build && controller.Session.Build.Hand.Count > 2)
            {
                Drag(0, "Well");
                yield return null;
            }
            Require(controller.Session.InCombat && controller.Session.Build.Hand.Count == 2,
                "Keeping two cards did not automatically begin battle.");
            yield return null;

            Click("Pause");
            int pausedAt = controller.Session.Combat.TickCount;
            double pauseTestUntil = Time.realtimeSinceStartupAsDouble + 0.12;
            while (Time.realtimeSinceStartupAsDouble < pauseTestUntil) yield return null;
            Require(controller.IsPaused && controller.Session.Combat.TickCount == pausedAt, "The pause button did not stop ticks.");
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
            Click("Retreat");
            Require(controller.Command == PrincessCommand.Retreat, "Retreat command did not activate.");
            targetTick = controller.Session.Combat.TickCount + 36;
            while (controller.Session.InCombat && controller.Session.Combat.TickCount < targetTick) yield return null;
            EntityFrame princess = ReadPrincess(controller.View);
            Require(Mathf.Abs(princess.X - controller.Session.Config.princessMinX) < 0.01f && princess.Facing > 0,
                "Retreat did not stop at the floor facing the enemy.");
            Click("Hold");
            Require(controller.Command == PrincessCommand.Hold, "Hold command did not activate.");
            Battle2D firstBattle = controller.Session.Combat;
            controller.AdvanceVerificationTicks(36);
            bool deployedReserve = false;
            foreach (BattleEvent battleEvent in firstBattle.Events)
                if (battleEvent.Kind == "UnitSpawned" && Mathf.Abs(battleEvent.X - controller.Session.Config.leftSpawnX) < 0.001f)
                    deployedReserve = true;
            Require(deployedReserve, "A reserve squad did not deploy from the left boundary.");
            Debug.Log("NINEQUEEN_INTERACTION_OK");

            var replay = new PrologueReplay();
            for (int stage = 0; stage < controller.StageCount; stage++)
            {
                controller.StartStage(stage);
                controller.SetSpeed(2);
                var headless = new BattleSession(controller.Session.Build.StageConfig,
                    controller.Session.Build.EnemyCatalog(), controller.Session.Config);
                yield return null;
                while (!controller.Session.Finished)
                {
                    if (controller.HasSettlement) controller.ContinueSettlement();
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
                    if (!controller.Session.Finished) controller.ContinueSettlement();
                    yield return null;
                }
                Require(controller.Session.Build.Phase == BattlePhase.Victory, "A prologue stage did not reach victory.");
                Debug.Log("NINEQUEEN_STAGE_OK " + (stage + 1));
            }
            Require(replay.waves.Count == 21, "Expected to complete all 21 prologue waves.");
            File.WriteAllText(Artifact("NinequeenPrologueReplay.json"), JsonUtility.ToJson(replay, prettyPrint: true));
            Debug.Log("NINEQUEEN_PROLOGUE_OK " + replay.waves.Count + " HEADLESS_TICKS " + replay.headlessVerifiedTicks);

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
            Debug.Log("NINEQUEEN_VALIDATION_OK");
        }

        private static IEnumerator MeasureStress(NinequeenBattleController controller, int headlessTicks)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            yield return null;
            controller.StartStressTest();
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
            while (metrics.frames < 120 && controller.Session.InCombat)
            {
                FrameTimingManager.CaptureFrameTimings();
                if (controller.Session.Combat.TickCount >= 105 && controller.Renderer.LastRenderedSoldiers == 1000 &&
                    controller.Renderer.LastDrawSubmissions > 0 && renderCount > lastRender)
                {
                    if (metrics.frames == 0) metrics.startTick = controller.Session.Combat.TickCount;
                    metrics.endTick = controller.Session.Combat.TickCount;
                    metrics.frames++;
                    metrics.soldiers = controller.Renderer.LastRenderedSoldiers;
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
            metrics.prologueWaves = 21;
            metrics.interactionsPassed = true;
            metrics.gpuTimingSamples = measuredGpu;
            metrics.sameRuntimeHeadlessTicks = headlessTicks;
            Debug.Log("NINEQUEEN_GPU_STATS " + JsonUtility.ToJson(metrics));
            Require(metrics.drawCalls > 0 && metrics.triangles >= metrics.soldiers * 2,
                "The Game View did not render the submitted soldier geometry.");
            File.WriteAllText(Artifact("NinequeenRenderMetrics.json"), JsonUtility.ToJson(metrics, prettyPrint: true));
            ScreenCapture.CaptureScreenshot(Artifact("NinequeenStress.png"));
            for (int frame = 0; frame < 4; frame++) yield return null;
            Debug.Log("NINEQUEEN_GPU_OK");
        }

        private static bool CanMeasureGraphics() =>
            !Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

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
                    float value = card.damage * card.initialDeployCount / Mathf.Max(0.1f, card.interval);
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
                GameObject corner = Control("Cell 0 0");
                Require(!corner.GetComponent<Image>().raycastTarget &&
                    corner.transform.Find("Lock").GetComponent<TMP_Text>().text != "+",
                    "A diagonal-only tile was highlighted for expansion.");
                Click(corner.name);
                Require(controller.View.Phase == BattlePhase.Expand && GridUnlockCount(controller.View) == before,
                    "A diagonal-only tile used the expansion.");
            }
            foreach (GridCell cell in board.AllCells())
            {
                if (!board.CanUnlock(cell.Pos)) continue;
                string name = $"Cell {cell.Pos.X} {cell.Pos.Y}";
                GameObject candidate = Control(name);
                Require(candidate.GetComponent<Image>().raycastTarget &&
                    candidate.transform.Find("Lock").GetComponent<TMP_Text>().text == "+",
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
                if (a.Kind != b.Kind || a.SourceId != b.SourceId || a.TargetId != b.TargetId || a.Amount != b.Amount ||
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
                position = RectTransformUtility.WorldToScreenPoint(null, source.transform.position)
            };
            Require(ExecuteEvents.ExecuteHierarchy(source, data, ExecuteEvents.beginDragHandler) != null,
                "No drag receiver for " + source.name);
            data.position = RectTransformUtility.WorldToScreenPoint(null, target.transform.position);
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
