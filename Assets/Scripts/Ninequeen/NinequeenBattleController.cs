using System;
using Ninequeen.Battle;
using UnityEngine;

namespace Ninequeen.UnityView
{
    [DisallowMultipleComponent]
    public sealed class NinequeenBattleController : MonoBehaviour
    {
        private const int MaxStepsPerFrame = 12;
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
        public bool IsStressTest { get; private set; }
        public bool IsPaused { get; private set; }
        public int Speed { get; private set; } = 1;
        public PrincessCommand Command { get; private set; }
        public bool HasSettlement { get; private set; }
        public string SettlementText { get; private set; } = "";
        public string Feedback { get; private set; } = "";

        private void Start()
        {
            Camera camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("NinequeenBattle needs a MainCamera.");
            content = new NinequeenContent();
            Renderer = gameObject.AddComponent<NinequeenBattleRenderer>();
            Renderer.Initialize(camera);
            StartStage(0);
            hud = gameObject.AddComponent<NinequeenHud>();
            hud.Initialize(this);
            hud.Refresh();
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
            Renderer.VisualPaused = IsPaused || HasSettlement;
            Renderer.Draw(HasSettlement ? lastBattleView : View, Session.Config, Command, hud.HighlightedCell, 1f - hud.CameraBlend);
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
            StageIndex = index;
            SwitchSession(new BattleSession(content.StageAt(index), content.Enemies), stress: false);
        }

        public void StartStressTest()
        {
            if (content == null) return;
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
            Renderer.ResetEffects();
            hud?.ClearSettlement();
            Synchronize();
        }

        public void ContinueSettlement()
        {
            if (!HasSettlement) return;
            HasSettlement = false;
            hud.ClearSettlement();
            if (IsStressTest)
            {
                StartStage(StageIndex);
                return;
            }
            if (View.Phase == BattlePhase.Defeat)
            {
                StartStage(StageIndex);
                return;
            }
            if (View.Phase == BattlePhase.Victory && StageIndex + 1 < StageCount)
            {
                StartStage(StageIndex + 1);
                return;
            }
            Feedback = View.Phase == BattlePhase.Victory ? "序章已完成" : "";
            Synchronize();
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

        public void Reroll()
        {
            if (CanPrepare()) CompleteAction(Session.Build.RerollHand());
        }

        public void Heal()
        {
            if (CanPrepare()) CompleteAction(Session.Build.RefitHealPrincess());
        }

        public void Move(GridPos from, GridPos to)
        {
            if (CanPrepare()) CompleteAction(Session.Build.RefitMoveCard(from, to));
        }

        public void Remove(GridPos pos)
        {
            if (CanPrepare()) CompleteAction(Session.Build.RefitRemoveCard(pos));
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
