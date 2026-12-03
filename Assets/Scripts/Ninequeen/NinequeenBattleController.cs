using System;
using System.Threading.Tasks;
using Ninequeen.Battle;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Ninequeen.UnityView
{
    [DisallowMultipleComponent]
    public sealed class NinequeenBattleController : MonoBehaviour
    {
        private const int MaxStepsPerFrame = 12;
        private NinequeenResources resources;
        private NinequeenPrefabLease worldLease;
        private NinequeenPrefabLease hudLease;
        private NinequeenContent content;
        private NinequeenHud hud;
        private Battle2D observedCombat;
        private BattleViewState lastBattleView;
        private int eventCursor;
        private double accumulator;

        public BattleSession Session { get; private set; }
        public BattleViewState View { get; private set; }
        public NinequeenBattleRenderer Renderer { get; private set; }
        public int StageIndex { get; private set; }
        public int StageCount => content?.StageCount ?? 0;
        public string SelectedFaction { get; private set; } = "void";
        public bool IsAdventureMode { get; private set; }
        public bool HasAdventureMode => content?.HasAdventure ?? false;
        public bool CanSelectFaction => content != null && Session != null && !Session.InCombat && !HasSettlement &&
            (View.Phase == BattlePhase.Build || View.Phase == BattlePhase.Expand ||
             View.Phase == BattlePhase.Victory || View.Phase == BattlePhase.Defeat);
        public bool IsStressTest { get; private set; }
        public bool IsPaused { get; private set; }
        public int Speed { get; private set; } = 1;
        public PrincessCommand Command { get; private set; }
        public bool HasSettlement { get; private set; }
        public string SettlementText { get; private set; } = "";
        public string Feedback { get; private set; } = "";

        private async void Start()
        {
            var lifetime = destroyCancellationToken;
            try
            {
#if UNITY_EDITOR
                string bundleDirectory = GetEditorBundleDirectory();
                resources = string.IsNullOrEmpty(bundleDirectory) ? new NinequeenResources() :
                    new NinequeenResources(bundleDirectory);
#else
                resources = new NinequeenResources();
#endif
                using (var factions = await resources.AcquireAsync<TextAsset>("9queen/factions"))
                using (var prologue = await resources.AcquireAsync<TextAsset>("9queen/demo_prologue"))
                using (var adventure = await resources.AcquireAsync<TextAsset>("9queen/adventure_18y"))
                {
                    lifetime.ThrowIfCancellationRequested();
                    content = new NinequeenContent(factions.Asset, prologue.Asset, adventure.Asset);
                }

                worldLease = await resources.RentAsync("NinequeenPrefab/BattleWorld", transform);
                lifetime.ThrowIfCancellationRequested();
                Renderer = worldLease.Instance.GetComponent<NinequeenBattleRenderer>();
                if (Renderer == null) throw new InvalidOperationException("BattleWorld is missing its renderer.");
                Renderer.Initialize();

                hudLease = await resources.RentAsync("NinequeenPrefab/Hud");
                lifetime.ThrowIfCancellationRequested();
                // The overlay Canvas owns the HUD layout and stays at the scene root.
                if (hudLease.Instance.scene != gameObject.scene)
                    SceneManager.MoveGameObjectToScene(hudLease.Instance, gameObject.scene);
                var loadedHud = hudLease.Instance.GetComponent<NinequeenHud>();
                if (loadedHud == null) throw new InvalidOperationException("Hud is missing its binding component.");
                if (EventSystem.current == null)
                {
                    var input = new GameObject("Ninequeen Event System", typeof(EventSystem), typeof(StandaloneInputModule));
                    input.transform.SetParent(transform, false);
                }
                StartStage(0);
                loadedHud.Initialize(this);
                hud = loadedHud;
                Renderer.InitializeCamp(this, hud);
                Debug.Log("Ninequeen battle presentation ready.", this);
            }
            catch (Exception error)
            {
                if (lifetime.IsCancellationRequested) return;
                resources?.Dispose();
                ReleasePresentation();
                resources = null;
                Debug.LogException(error, this);
            }
        }

        public async Task UnloadPresentationAsync()
        {
            if (resources == null || Session == null) return;
            ReleasePresentation();
            await resources.CollectUnusedAsync();
        }

        private void ReleasePresentation()
        {
            hud = null;
            Renderer = null;
            Session = null;
            content = null;
            observedCombat = null;
            View = default;
            lastBattleView = default;
            hudLease?.Dispose();
            hudLease = null;
            worldLease?.Dispose();
            worldLease = null;
        }

        private void OnDestroy()
        {
            resources?.Dispose();
            ReleasePresentation();
            resources = null;
        }

        private void Update()
        {
            if (Session == null || !Session.InCombat || HasSettlement) return;
            if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow))
                SetCommand(PrincessCommand.Retreat);
            else if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow))
                SetCommand(PrincessCommand.Hold);
            else if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow))
                SetCommand(PrincessCommand.Advance);

            if (Input.GetKeyDown(KeyCode.Space)) TogglePause();
            if (IsPaused) return;
            accumulator += Time.unscaledDeltaTime * Speed;
            int steps = 0;
            while (steps < MaxStepsPerFrame && accumulator >= Battle2D.TickSeconds && Session.InCombat)
            {
                accumulator -= Battle2D.TickSeconds;
                StepOnce();
                steps++;
            }
            if (steps > 0 && Session.InCombat)
            {
                View = Session.CaptureViewState();
                lastBattleView = View;
            }
        }

        private void LateUpdate()
        {
            if (Session == null || hud == null) return;
            hud.Draw(HasSettlement ? lastBattleView : View);
            Vector2 pointer = Input.mousePosition;
            float wheel = Input.mouseScrollDelta.y;
            bool middleHeld = Input.GetMouseButton(2);
#if UNITY_EDITOR
            if (useVerificationCameraInput)
            {
                pointer = verificationCameraPointer;
                wheel = verificationCameraWheel;
                middleHeld = verificationCameraMiddleHeld;
                verificationCameraWheel = 0f;
            }
#endif
            bool onBattlefield = !hud.BlocksCameraInput(pointer);
            Renderer.UpdateCamera(Session.Config, 1f - hud.CameraBlend, hud.DeploymentWidth, Session.InCombat || HasSettlement,
                pointer, wheel, middleHeld, onBattlefield);
            Renderer.VisualPaused = IsPaused;
            Renderer.Draw(HasSettlement ? lastBattleView : View, Session.Config, Command, hud.HighlightedCell);
        }

        private void StepOnce()
        {
            Battle2D battle = Session.Combat;
            if (battle == null) return;
            int wave = View.WaveNumber;
            Session.Step();
            for (; eventCursor < battle.Events.Count; eventCursor++)
                Renderer.Consume(battle.Events[eventCursor]);
            if (Session.InCombat) return;

            accumulator = 0;
            View = Session.CaptureViewState();
            lastBattleView = Session.CaptureViewState(battle);
            HasSettlement = true;
            SettlementText = (battle.Victory ? "胜利" : "败北") + "　·　第 " + wave + " 波\n" +
                "击退 " + battle.EnemyDeaths + "　/　阵亡 " + battle.FriendlyDeaths + "　/　金币 " + View.Gold;
            hud.ShowSettlement(SettlementText, Session.Finished);
        }

        private void Synchronize(bool redrawHud = true)
        {
            View = Session.CaptureViewState();
            Battle2D combat = Session.Combat;
            if (combat != null)
            {
                if (combat != observedCombat)
                {
                    accumulator = 0;
                    eventCursor = 0;
                    observedCombat = combat;
                    Command = PrincessCommand.Hold;
                    Renderer.ResetEffects();
                }
                lastBattleView = View;
            }
            if (redrawHud) hud?.Refresh();
        }

        public void StartStage(int index)
        {
            if (content == null || index < 0 || index >= content.StageCount) return;
            if (IsAdventureMode && !CanSelectFaction) return;
            IsAdventureMode = false;
            StageIndex = index;
            SwitchSession(new BattleSession(content.StageAt(index, SelectedFaction), content.Enemies), stress: false);
        }

        public bool SelectAdventureMode(bool adventure)
        {
            if (!CanSelectFaction || (adventure && (!HasAdventureMode || SelectedFaction == "spell"))) return false;
            if (IsAdventureMode == adventure && !IsStressTest && !Session.Finished) return true;
            if (adventure) StartAdventure(); else StartStage(StageIndex);
            Feedback = adventure ? "已开始18年冒险" : "已返回序章测试";
            hud?.Refresh();
            return true;
        }

        private void StartAdventure()
        {
            IsAdventureMode = true;
            SwitchSession(new BattleSession(content.AdventureStage(SelectedFaction), content.Enemies), stress: false);
        }

        private void RestartSelectedMode()
        {
            if (IsAdventureMode) StartAdventure(); else StartStage(StageIndex);
        }

        public bool SelectFaction(string factionId)
        {
            if (!CanSelectFaction || (factionId != "void" && factionId != "spell" && factionId != "greed" && factionId != "tower")) return false;
            if (IsAdventureMode && factionId == "spell") return false;
            if (SelectedFaction == factionId && !IsStressTest) return true;
            SelectedFaction = factionId;
            RestartSelectedMode();
            Feedback = "已切换阵营，重新开始本关";
            hud?.Refresh();
            return true;
        }

        public void StartStressTest()
        {
            if (content == null) return;
            if (IsAdventureMode && !CanSelectFaction) return;
            IsAdventureMode = false;
            SwitchSession(content.CreateStress(), stress: true);
        }

        private void SwitchSession(BattleSession next, bool stress)
        {
            Session = next;
            IsStressTest = stress;
            Speed = 1;
            IsPaused = false;
            HasSettlement = false;
            SettlementText = "";
            Feedback = "";
            accumulator = 0;
            eventCursor = 0;
            observedCombat = null;
            Command = PrincessCommand.Hold;
            Renderer.ResetCameraInput();
            Renderer.ResetEffects();
            hud?.ResetHandSelection();
            hud?.ClearSettlement();
            Synchronize();
        }

        public void ContinueSettlement()
        {
            if (!HasSettlement || View.Phase == BattlePhase.Reward) return;
            HasSettlement = false;
            hud.ClearSettlement();
            if (IsStressTest)
            {
                StartStage(StageIndex);
                return;
            }
            if (View.Phase == BattlePhase.Defeat)
            {
                RestartSelectedMode();
                return;
            }
            if (View.Phase == BattlePhase.Victory && IsAdventureMode)
            {
                StartAdventure();
                return;
            }
            if (View.Phase == BattlePhase.Victory && StageIndex + 1 < StageCount)
            {
                StartStage(StageIndex + 1);
                return;
            }
            Renderer.ResetEffects();
            Feedback = View.Phase == BattlePhase.Victory ? "序章已完成" : "";
            Synchronize();
        }

        public void ChooseReward(int index)
        {
            if (!HasSettlement || View.Phase != BattlePhase.Reward ||
                Session.ChooseReward(index) != ActionResult.Ok) return;
            HasSettlement = false;
            Renderer.ResetEffects();
            Synchronize(redrawHud: false);
            Feedback = View.Status;
            hud.ClearSettlement();
        }

        public void Play(int handIndex, GridPos target)
        {
            if (!CanPrepare()) return;
            CompleteAction(Session.PlayHand(handIndex, target));
        }

        public void PlayUntargetedTome(int handIndex)
        {
            if (!CanPrepare() || handIndex < 0 || handIndex >= View.Hand.Length ||
                View.HandSpan[handIndex].Type != CardType.Tome) return;
            CompleteAction(Session.PlayHand(handIndex, null));
        }

        public void Sell(int handIndex)
        {
            if (!CanPrepare()) return;
            int before = View.Gold;
            CompleteAction(Session.Sell(handIndex), goldBefore: before);
        }

        public void RerollRewards()
        {
            if (Session == null || !HasSettlement || View.Phase != BattlePhase.Reward) return;
            ActionResult result = Session.RerollRewards();
            Synchronize(redrawHud: false);
            Feedback = result == ActionResult.NotEnoughGold ? "金币不足" : View.Status;
            hud.ShowSettlement(SettlementText, final: false);
        }

        public void Heal()
        {
            if (CanPrepare()) CompleteAction(Session.Build.RefitHealPrincess());
        }

        public void Expand(GridPos pos)
        {
            if (Session == null || HasSettlement || View.Phase != BattlePhase.Expand) return;
            CompleteAction(Session.Build.Expand(pos) ? ActionResult.Ok : ActionResult.InvalidTarget);
        }

        public void TryFinishPrep()
        {
            if (CanPrepare())
                CompleteAction(Session.TryStartPreparedWave() ? ActionResult.Ok : ActionResult.InvalidTarget);
        }

        public void SetCommand(PrincessCommand command)
        {
            if (Session == null || HasSettlement || Session.SetPrincessCommand(command) != ActionResult.Ok) return;
            Command = command;
            hud?.Refresh();
        }

        public void SetSpeed(int speed)
        {
            if (speed != 1 && speed != 2) return;
            Speed = speed;
            hud?.Refresh();
        }

        public void TogglePause()
        {
            if (Session == null || !Session.InCombat || HasSettlement) return;
            IsPaused = !IsPaused;
            hud?.Refresh();
        }

        private bool CanPrepare() => Session != null && !HasSettlement && View.Phase == BattlePhase.Build;

        private void CompleteAction(ActionResult result, int? goldBefore = null)
        {
            Synchronize(redrawHud: false);
            switch (result)
            {
                case ActionResult.Ok:
                    Feedback = goldBefore.HasValue ? "+G " + (View.Gold - goldBefore.Value) : View.Status;
                    break;
                case ActionResult.NotEnoughGold:
                    Feedback = "金币不足";
                    break;
                case ActionResult.DeckEmpty:
                    Feedback = "牌库已空";
                    break;
                default:
                    Feedback = "当前无法执行此操作";
                    break;
            }
            hud?.Refresh();
        }

#if UNITY_EDITOR
        public static string EditorBundleDirectory { get; set; }
        public NinequeenResources VerificationResources => resources;

        private static string GetEditorBundleDirectory()
        {
            if (!string.IsNullOrEmpty(EditorBundleDirectory)) return EditorBundleDirectory;
            string[] arguments = Environment.GetCommandLineArgs();
            int argument = Array.IndexOf(arguments, "-ninequeen-bundles");
            return argument >= 0 && argument + 1 < arguments.Length ? arguments[argument + 1] : null;
        }

        private bool useVerificationCameraInput;
        private Vector2 verificationCameraPointer;
        private float verificationCameraWheel;
        private bool verificationCameraMiddleHeld;

        public void SetVerificationCameraInput(Vector2 pointer, float wheel = 0f, bool middleHeld = false)
        {
            useVerificationCameraInput = true;
            verificationCameraPointer = pointer;
            verificationCameraWheel = wheel;
            verificationCameraMiddleHeld = middleHeld;
        }

        public void ClearVerificationCameraInput() => useVerificationCameraInput = false;

        public void AdvanceVerificationTicks(int count)
        {
            for (int i = 0; i < count && Session.InCombat && !HasSettlement; i++)
                StepOnce();
            if (Session.InCombat)
            {
                View = Session.CaptureViewState();
                lastBattleView = View;
            }
        }
#endif
    }
}
