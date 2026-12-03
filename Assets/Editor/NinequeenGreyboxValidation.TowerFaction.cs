using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Ninequeen.Battle;
using Ninequeen.UnityView;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ninequeen.EditorValidation
{
    public static partial class NinequeenGreyboxValidation
    {
        private const string TowerFactionPendingKey = "Ninequeen.TowerFaction.Validation";

        [InitializeOnLoadMethod]
        private static void RegisterTowerFactionValidation() => EditorApplication.playModeStateChanged += StartTowerFactionValidation;

        [MenuItem("Ninequeen/Validate Tower Faction")]
        public static void RunTowerFactionValidation()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Exit Play Mode before validating the Tower faction.");
            if (BundleDirectory() is string directory)
                Ninequeen.EditorTools.NinequeenBundleBuilder.Build(directory, EditorUserBuildSettings.activeBuildTarget);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!Application.isBatchMode)
            {
                var gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
                gameView.Show(); gameView.Focus();
            }
            SessionState.SetBool(TowerFactionPendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void StartTowerFactionValidation(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(TowerFactionPendingKey, false)) return;
            SessionState.EraseBool(TowerFactionPendingKey);
            deadline = EditorApplication.timeSinceStartup + 240;
            lastFrame = -1; renderCount = errorCount = 0;
            Camera.onPostRender += OnCameraRendered;
            Application.logMessageReceived += OnLog;
            steps = ValidateTowerFaction();
            EditorApplication.update += Pump;
        }

        private static IEnumerator ValidateTowerFaction()
        {
            NinequeenBattleController controller = null;
            while (controller == null || controller.Session == null || controller.Renderer == null || EventSystem.current == null)
            {
                controller = UnityEngine.Object.FindFirstObjectByType<NinequeenBattleController>();
                yield return null;
            }
            for (int frame = 0; frame < 5; frame++) yield return null;
            AssertPrefabBoot(controller);
            Click("Faction tower");
            yield return null;
            StageSpec stage = controller.Session.Build.StageConfig;
            Require(controller.SelectedFaction == "tower" && stage.faction == "tower" && stage.pool.Count == 9 &&
                stage.pool.All(card => card.faction == "tower" && !card.isTemporarySpell) &&
                stage.deck.All(id => !stage.FindCard(id).isTemporarySpell), "The Tower loadout must separate its nine ordinary cards from generated spells.");
            Require(controller.View.Gold == stage.startGold && controller.Session.Build.Hand.Any(card => card.id == "tower_princess"),
                "The Tower preset must retain configured starting gold and its own princess.");
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            var hudCircle = (Sprite)typeof(NinequeenHud).GetField("circle", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(hud);
            Require(hud.Portrait.UsesPlaceholder && hud.Portrait.DisplayedSprite == hudCircle &&
                Control("Portrait Title").GetComponent<TMP_Text>().text.Length > 0,
                "The Tower feeding portrait must use its existing Circle asset, faction tint and readable title.");
            foreach (string faction in new[] { "void", "spell", "greed" })
            {
                Click("Faction " + faction);
                Require(!hud.Portrait.UsesPlaceholder && hud.Portrait.DisplayedSprite != hudCircle && GameObject.Find("Portrait Title") == null,
                    "Switching to an existing faction must restore its original portrait and hide the Tower title.");
            }
            Click("Faction tower");
            Click("Stage 2");
            Require(controller.SelectedFaction == "tower" && controller.StageIndex == 1, "Chapter changes must preserve the Tower selection.");
            Click("Stage 1");
            ShowTowerFactionHandPage(FindHand(controller, card => card.id == "tower_princess"));
            Drag(FindHand(controller, card => card.id == "tower_princess"), "Camp Cell 2 2");
            for (int frame = 0; frame < 4; frame++) yield return null;
            Require(controller.Renderer.LastPrincessFloating && !controller.Renderer.LastPrincessUsesTexture,
                "The Tower Princess must use its floating geometry placeholder rather than Void sprite poses.");
            Require(controller.Renderer.GetComponentsInChildren<Transform>(true).Count(node => node.name == "Princess") == 1,
                "The Tower faction must retain one independent princess object.");

            int djinnHand = FindHand(controller, card => card.id == "djinn_attendant");
            ShowTowerFactionHandPage(djinnHand);
            Drag(djinnHand, "Camp Cell 1 2");
            GridCell djinnCell = controller.Session.Build.Grid.At(new GridPos(1, 2));
            Require(djinnCell.Card?.id == "djinn_attendant", "The adjacent Djinn camp must deploy through the real hand drag path.");

            int temporary = FindHand(controller, card => card.isTemporarySpell);
            Require(temporary >= 0, "A Tower preparation must generate temporary spells.");
            int handBefore = controller.View.Hand.Length, goldBefore = controller.View.Gold;
            GridCell princessCell = controller.Session.Build.Grid.At(new GridPos(2, 2));
            int inscriptions = princessCell.inscribedSpells.Count;
            ShowTowerFactionHandPage(temporary);
            Drag(temporary, "Camp Cell 1 1");
            Require(controller.View.Hand.Length == handBefore && princessCell.inscribedSpells.Count == inscriptions,
                "Dragging a temporary card onto an ordinary empty camp cell must not consume it.");
            ShowTowerFactionHandPage(temporary);
            TowerFactionPortraitDrop(temporary);
            Require(controller.View.Hand.Length == handBefore && controller.View.Gold == goldBefore,
                "The portrait must reject temporary cards without granting sell gold.");
            Require(controller.Session.Sell(temporary) != ActionResult.Ok,
                "The core sell action must independently reject temporary cards.");
            ShowTowerFactionHandPage(temporary);
            Drag(temporary, "Camp Cell 2 2");
            Require(princessCell.inscribedSpells.Count == inscriptions + 1 && controller.View.Hand.Length == handBefore - 1,
                "Dropping a temporary spell onto the Tower Princess must inscribe exactly one copy.");
            Require(djinnCell.inscribedSpells.Count == 1 && djinnCell.inscribedSpells[0] == princessCell.inscribedSpells[inscriptions],
                "An orthogonally adjacent Djinn camp must immediately copy the manually inscribed spell once.");
            hud.HoverCamp(new GridPos(2, 2));
            yield return null;
            Require(Control("Status").GetComponent<TMP_Text>().text.Contains((inscriptions + 1).ToString()),
                "Princess card details must expose the current inscription count.");
            hud.ExitCamp(new GridPos(2, 2));
            Debug.Log("NINEQUEEN_TOWER_FACTION_TEMP_INSCRIPTION_UI_OK");

            int deconstruct = FindHand(controller, card => card.id == "arcane_deconstruct");
            ShowTowerFactionHandPage(deconstruct);
            int beforeInvalid = controller.View.Hand.Length;
            Drag(deconstruct, "Camp Cell 2 2");
            Require(controller.View.Hand.Length == beforeInvalid && princessCell.Card?.id == "tower_princess",
                "The real drag path must reject deconstructing the principal princess without consuming a card.");
            int sacrifice = FindHand(controller, card => card.id == "tower_archmage");
            ShowTowerFactionHandPage(sacrifice);
            Drag(sacrifice, "Camp Cell 1 1");
            deconstruct = FindHand(controller, card => card.id == "arcane_deconstruct");
            ShowTowerFactionHandPage(deconstruct);
            Drag(deconstruct, "Camp Cell 1 1");
            Require(controller.Session.Build.Grid.At(new GridPos(1, 1)).Card == null &&
                controller.Session.Build.Hand.Count(card => card.isTemporarySpell) == 3 && !controller.Session.InCombat,
                "Deconstructing a deployed non-princess must release the cell and generate three usable temporary spells.");
            for (int i = 0; i < 3; i++)
            {
                int spell = FindHand(controller, card => card.isTemporarySpell);
                ShowTowerFactionHandPage(spell);
                Drag(spell, "Camp Cell 2 2");
            }
            Require(princessCell.inscribedSpells.Count == inscriptions + 4 && djinnCell.inscribedSpells.Count == 4 &&
                controller.Session.Build.TotalSpellsCast == 5,
                "All three generated spells must be usable and copy to the adjacent Djinn without counting copies as casts.");
            Debug.Log("NINEQUEEN_TOWER_RESONANCE_DECONSTRUCT_AND_COPY_UI_OK");

            using (var gameView = new GameViewResolution())
            {
                foreach (Vector2Int size in new[] { new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160) })
                {
                    gameView.Select(size);
                    double until = EditorApplication.timeSinceStartup + 8;
                    while ((Screen.width != size.x || Screen.height != size.y || !gameView.FrameFitsInPreview()) &&
                        EditorApplication.timeSinceStartup < until) yield return null;
                    for (int frame = 0; frame < 5; frame++) yield return null;
                    Require(Screen.width == size.x && Screen.height == size.y, "Tower HUD resolution selection failed.");
                    Canvas.ForceUpdateCanvases();
                    var bounds = new Rect(0f, 0f, size.x, size.y);
                    AssertHudPanel("Campaign", bounds, "Faction void", "Faction spell", "Faction greed", "Faction tower", "Stage 1", "Stress Test");
                    AssertHudPanel("Tower Economy", bounds, "Tower Ledger");
                    AssertHudPanel("Princess Portrait", bounds, "Portrait Title", "Feed Hint");
                    AssertHudHit("Faction tower");
                    if (size.x == 1920) ScreenCapture.CaptureScreenshot(Artifact("NinequeenTowerFactionHud_1920x1080.png"));
                    Debug.Log("NINEQUEEN_TOWER_FACTION_HUD_OK " + size.x + "x" + size.y);
                }
            }
            // Only ordinary cards reduce the preparation threshold. Uninscribed spells
            // may remain here; the rules dispose of those when combat begins.
            while (controller.View.Phase == BattlePhase.Build && controller.Session.Build.Hand.Count(card => !card.isTemporarySpell) > 2)
            {
                int sell = FindHand(controller, card => !card.isTemporarySpell && card.type != CardType.Princess);
                Require(sell >= 0, "The Tower fixture needs disposable ordinary cards to reach its real auto-start threshold.");
                controller.Sell(sell);
            }
            controller.TryFinishPrep();
            Require(controller.Session.InCombat && !controller.CanSelectFaction && !controller.SelectFaction("greed"),
                "A live Tower battle must reject faction switching.");
            controller.TogglePause();
            for (int frame = 0; frame < 24; frame++) yield return null;
            Click("Retreat"); Require(controller.Command == PrincessCommand.Retreat, "Tower Princess retreat control is not connected.");
            Click("Hold"); Require(controller.Command == PrincessCommand.Hold, "Tower Princess hold control is not connected.");
            Click("Advance"); Require(controller.Command == PrincessCommand.Advance, "Tower Princess advance control is not connected.");
            Debug.Log("NINEQUEEN_TOWER_FACTION_COMMANDS_AND_GUARD_OK");

            BattleSession fixture = TowerFactionVisualFixture(controller, out Battle2D battle, out Unit2D strongest);
            // Test-only placement after scheduled arrivals moves the large target into
            // the far outer row. The production tower must choose it again there.
            strongest.Y = fixture.Config.yMax - 2f;
            BattleEvent firstTitan = battle.Events.FirstOrDefault(item => item.Kind == "OffscreenTowerFired" && item.CardId == "titan_thunder_tower");
            Require(firstTitan.TargetId == strongest.Id && strongest.Hp < strongest.MaxHp,
                "The production Titan must immediately focus the highest-max-HP target in a distant row.");
            var events = new List<BattleEvent>(battle.Events);
            int cursor = battle.Events.Count;
            for (int tick = 0; tick < 420 && !battle.IsOver; tick++)
            {
                battle.Step(Battle2D.TickSeconds);
                for (; cursor < battle.Events.Count; cursor++) events.Add(battle.Events[cursor]);
            }
            Require(events.Where(item => item.Kind == "TowerSpellCast").Select(item => item.CardId).Distinct().Count() == 5 &&
                events.Any(item => item.Kind == "ChainLightning") && events.Any(item => item.Kind == "UnitShielded") &&
                events.Any(item => item.Kind == "UnitSlowed") && events.Any(item => item.Kind == "UnitHasted"),
                "Real production cards must emit all five spell families, chained hits and buff feedback.");
            firstTitan = events.LastOrDefault(item => item.Kind == "OffscreenTowerFired" && item.CardId == "titan_thunder_tower" &&
                item.TargetId == strongest.Id && item.Y > fixture.Config.yMax - 3f);
            Require(firstTitan.TargetId == strongest.Id, "The highest-max-HP focus query must reach an enemy in the far outer row.");

            NinequeenBattleRenderer renderer = controller.Renderer;
            Camera camera = Camera.main;
            Vector3 oldPosition = camera.transform.position;
            float oldSize = camera.orthographicSize, oldAspect = camera.aspect;
            Rect oldRect = camera.rect;
            var timeField = typeof(NinequeenBattleRenderer).GetField("presentationTime", BindingFlags.Instance | BindingFlags.NonPublic);
            float oldTime = (float)timeField.GetValue(renderer);
            controller.enabled = false; hud.gameObject.SetActive(false); renderer.VisualPaused = true;
            try
            {
                camera.transform.position = new Vector3(22f, 1f, oldPosition.z);
                camera.orthographicSize = 16f; camera.aspect = 16f / 9f; camera.rect = new Rect(0f, 0f, 1f, 1f);
                renderer.ResetEffects();
                for (int warmup = 0; warmup < 8; warmup++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    yield return null;
                }
                yield return null; yield return null;
                HashSet<int> world = TowerWorldObjectIds(renderer);
                foreach (BattleEvent item in events) renderer.Consume(item);
                AssertTowerWorldObjects(renderer, world, "consuming Tower faction effects");
                for (int warmup = 0; warmup < 5; warmup++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    yield return null;
                }
                Require(renderer.LastRenderedTowerFactionEffects > 0 && renderer.LastPrincessFloating &&
                    !renderer.LastPrincessUsesTexture && renderer.LastPrincessPose == PrincessPose.Attack,
                    "The floating geometry princess must animate casts while the pooled Tower effects render.");
                long maxBytes = 0;
                for (int sample = 0; sample < 30; sample++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    maxBytes = Math.Max(maxBytes, renderer.LastDrawManagedBytes);
                    yield return null;
                }
                Require(maxBytes == 0, "The prewarmed Tower geometry and pooled effects must allocate zero managed bytes per renderer draw.");
                AssertTowerWorldObjects(renderer, world, "rendering Tower faction units and effects");
                CaptureTowerCamera(camera, renderer, fixture, battle, "NinequeenTowerFactionCombat.png");
                // Keep the Titan's true first impact visible in a dedicated close view.
                renderer.ResetEffects(); renderer.Consume(firstTitan);
                camera.transform.position = new Vector3(strongest.X, strongest.Y + 1.5f, oldPosition.z);
                camera.orthographicSize = 4f;
                CaptureTowerCamera(camera, renderer, fixture, battle, "NinequeenTowerFactionTitan.png");
                AssertTowerWorldObjects(renderer, world, "drawing the distant Titan impact");
                Debug.Log("NINEQUEEN_TOWER_FACTION_RENDER_OK FLOATING_GEOMETRY FIVE_SPELLS GLOBAL_TITAN ZERO_DRAW_GC NO_UNIT_OBJECTS");
            }
            finally
            {
                camera.transform.position = oldPosition; camera.orthographicSize = oldSize;
                camera.aspect = oldAspect; camera.rect = oldRect; timeField.SetValue(renderer, oldTime);
                renderer.ResetEffects(); renderer.VisualPaused = false;
                hud.gameObject.SetActive(true); controller.enabled = true;
            }
            foreach (object step in VerifyResourceLifecycle(controller)) yield return step;
            var release = controller.UnloadPresentationAsync();
            while (!release.IsCompleted) yield return null;
            release.GetAwaiter().GetResult();
            yield return null;
            Require(Camera.main == null && controller.Session == null &&
                UnityEngine.Object.FindObjectsByType<LineRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None).All(line => line.name != "Battle effect"),
                "The Tower world must release its camera, session and preallocated FX on unload.");
            if (BundledResourceValidation) Require(!HasLoadedBundle("ninequeen-"), "Every Tower AssetBundle lease must be released.");
            Debug.Log("NINEQUEEN_TOWER_FACTION_VALIDATION_OK");
        }

        private static void ShowTowerFactionHandPage(int index)
        {
            Require(index >= 0, "A required Tower card is absent from the hand.");
            for (int page = 0; page < 30 && GameObject.Find("Card " + index) == null; page++)
            {
                GameObject previous = GameObject.Find("Previous Cards");
                GameObject next = GameObject.Find("Next Cards");
                int visible = UnityEngine.Object.FindObjectsByType<NinequeenHudPointer>(FindObjectsSortMode.None)
                    .Where(pointer => pointer.name.StartsWith("Card ", StringComparison.Ordinal))
                    .Select(pointer => int.Parse(pointer.name.Substring(5))).DefaultIfEmpty(0).Min();
                Click(index < visible ? previous.name : next.name);
            }
            Require(GameObject.Find("Card " + index) != null, "The Tower hand pager did not reveal the requested card.");
        }

        private static void TowerFactionPortraitDrop(int index)
        {
            GameObject source = Control("Card " + index), target = Control("Princess Portrait");
            var data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left,
                pointerDrag = source, position = ScreenBounds(source).center, dragging = true, pointerEnter = target };
            ExecuteEvents.ExecuteHierarchy(source, data, ExecuteEvents.beginDragHandler);
            ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.pointerEnterHandler);
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Require(hud.Portrait.Expression == PrincessExpression.Annoyed &&
                !Control("Feed Hint").GetComponent<TMP_Text>().text.StartsWith("+", StringComparison.Ordinal),
                "Hovering a temporary card over the portrait must show refusal rather than sell income.");
            ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.dropHandler);
            ExecuteEvents.ExecuteHierarchy(source, data, ExecuteEvents.endDragHandler);
        }

        private static BattleSession TowerFactionVisualFixture(NinequeenBattleController controller, out Battle2D battle, out Unit2D strongest)
        {
            StageSpec source = controller.Session.Build.StageConfig;
            var stage = new StageSpec { id = "tower-faction-visual-fixture", faction = "tower", battlefield = source.battlefield,
                cardCatalog = new List<CardSpec>(source.cardCatalog), factions = new List<FactionConfig>(source.factions) };
            stage.pool.Add(source.FindCard("tower_princess"));
            var fixture = new BattleSession(stage, null, stage.battlefield);
            BattleGrid grid = fixture.Build.Grid;
            grid.Place(new GridPos(2, 2), source.FindCard("tower_princess"));
            grid.Place(new GridPos(2, 1), source.FindCard("mithril_golem"));
            grid.Place(new GridPos(3, 2), source.FindCard("tower_archmage"));
            grid.Place(new GridPos(1, 2), source.FindCard("djinn_attendant"));
            grid.Place(new GridPos(1, 1), source.FindCard("titan_thunder_tower"));
            grid.At(new GridPos(2, 2)).inscribedSpells.AddRange(new[] {
                "temp_thunder_arrow", "temp_frost_ring", "temp_arcane_shield", "temp_mana_surge", "temp_chain_lightning" });
            grid.At(new GridPos(1, 2)).inscribedSpells.Add("temp_chain_lightning");
            var wave = new WaveSpec { roster = new[] {
                new WaveEntry { id = "tower-visual-opponent", count = 10 },
                new WaveEntry { id = "tower-visual-highest-hp", count = 1 } } };
            var roster = new List<EnemySpec> {
                new EnemySpec { id = "tower-visual-opponent", health = 2000, damage = 0, speed = 4f, range = .1f, interval = 100f },
                new EnemySpec { id = "tower-visual-highest-hp", health = 10000, damage = 0, speed = 0f, range = .1f, interval = 100f, scale = 1.7f } };
            // Scheduling the fixtures through the production compiler also reserves
            // its per-wave proc buffers before the first actual tick.
            battle = BattleCompiler.FromBoard(grid, stage, stage.battlefield, wave, roster);
            battle.Step(Battle2D.TickSeconds);
            strongest = battle.Units.Single(unit => unit.CardId == "tower-visual-highest-hp");
            return fixture;
        }
    }
}
