using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Ninequeen.Battle;
using Ninequeen.UnityView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ninequeen.EditorValidation
{
    public static partial class NinequeenGreyboxValidation
    {
        private const string GreedPendingKey = "Ninequeen.Greed.Validation";

        [InitializeOnLoadMethod]
        private static void RegisterGreedValidation() => EditorApplication.playModeStateChanged += StartGreedValidation;

        [MenuItem("Ninequeen/Validate Greed Faction")]
        public static void RunGreedValidation()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Exit Play Mode before validating Greed.");
            if (BundleDirectory() is string bundleDirectory)
                Ninequeen.EditorTools.NinequeenBundleBuilder.Build(bundleDirectory, EditorUserBuildSettings.activeBuildTarget);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!Application.isBatchMode)
            {
                Type gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                EditorWindow gameView = EditorWindow.GetWindow(gameViewType);
                gameView.Show();
                gameView.Focus();
            }
            SessionState.SetBool(GreedPendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void StartGreedValidation(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(GreedPendingKey, false)) return;
            SessionState.EraseBool(GreedPendingKey);
            deadline = EditorApplication.timeSinceStartup + 180;
            lastFrame = -1;
            renderCount = errorCount = 0;
            Camera.onPostRender += OnCameraRendered;
            Application.logMessageReceived += OnLog;
            steps = ValidateGreed();
            EditorApplication.update += Pump;
        }

        private static IEnumerator ValidateGreed()
        {
            NinequeenBattleController controller = null;
            while (controller == null || controller.Session == null || controller.Renderer == null || EventSystem.current == null)
            {
                controller = UnityEngine.Object.FindFirstObjectByType<NinequeenBattleController>();
                yield return null;
            }
            Require(controller.Renderer.CanRenderInstances, "Greed validation needs GPU instancing.");
            for (int i = 0; i < 4; i++) yield return null;
            Click("Faction greed");
            yield return null;
            Require(controller.SelectedFaction == "greed" && controller.View.Gold == 20 &&
                controller.Session.Build.Hand.Count == controller.Session.Build.StageConfig.startingHand + 1 &&
                controller.Session.Build.Hand.Count(card => card.type == CardType.Princess) == 1 &&
                controller.Session.Build.StageConfig.pool.Count == 9 && controller.Session.Build.StageConfig.pool.All(card => card.faction == "greed"),
                "The Greed preset must start with 20G, its configured opening hand plus one princess, and its nine-card pool.");
            Require(controller.Session.Build.Hand.Any(card => card.id == "gold_splash") &&
                controller.Session.Build.Hand.Any(card => card.id == "golden_shrine"), "The configured Greed opening deck was not applied.");
            Click("Faction spell");
            Require(controller.SelectedFaction == "spell" && controller.Session.Build.Hand.Any(card => card.id == "arcane_princess"),
                "The Arcane faction button must load its own princess.");
            Click("Faction void");
            Require(controller.SelectedFaction == "void" && controller.Session.Build.Hand.Any(card => card.id == "princess"),
                "The Void faction button must restore its existing opening deck.");
            Click("Faction greed");
            Click("Stage 2");
            Require(controller.SelectedFaction == "greed" && controller.StageIndex == 1 &&
                controller.Session.Build.StageConfig.faction == "greed", "Changing stages must retain the selected faction.");
            Click("Stage 1");
            Debug.Log("NINEQUEEN_GREED_FACTION_CONTROLS_OK");

            using (var gameView = new GameViewResolution())
            {
                foreach (Vector2Int size in new[] { new Vector2Int(1920, 1080), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160) })
                {
                    gameView.Select(size);
                    double until = EditorApplication.timeSinceStartup + 8;
                    while ((Screen.width != size.x || Screen.height != size.y || !gameView.FrameFitsInPreview()) &&
                        EditorApplication.timeSinceStartup < until) yield return null;
                    for (int warmup = 0; warmup < 5; warmup++) yield return null;
                    Require(Screen.width == size.x && Screen.height == size.y, "Greed HUD resolution selection failed.");
                    Canvas.ForceUpdateCanvases();
                    var bounds = new Rect(0f, 0f, size.x, size.y);
                    AssertHudPanel("Campaign", bounds, "Faction void", "Faction spell", "Faction greed", "Stage 1", "Stress Test");
                    AssertHudPanel("Greed Economy", bounds, "Greed Ledger");
                    AssertHudHit("Faction greed");
                    if (size.x == 1920) ScreenCapture.CaptureScreenshot(Artifact("NinequeenGreedHud_1920x1080.png"));
                    Debug.Log("NINEQUEEN_GREED_HUD_OK " + size.x + "x" + size.y);
                }
            }
            for (int i = 0; i < 4; i++) yield return null;

            // Also verify the public controller guard on a real campaign battle.
            controller.Play(FindHand(controller, card => card.type == CardType.Princess), new GridPos(2, 2));
            while (controller.Session.Build.Phase == BattlePhase.Build && controller.Session.Build.Hand.Count > 2)
                controller.Sell(0);
            controller.TryFinishPrep();
            Require(controller.Session.InCombat && !controller.CanSelectFaction && !controller.SelectFaction("void") &&
                controller.SelectedFaction == "greed", "A live battle must reject faction changes.");
            controller.TogglePause();
            Debug.Log("NINEQUEEN_GREED_BATTLE_FACTION_GUARD_OK");

            BattleSession fixture = CreateGreedVisualFixture(controller);
            Battle2D battle = fixture.Combat;
            Unit2D golden = battle.Units.FirstOrDefault(unit => unit.IsGoldenPrincess);
            int expectedSpent = GreedFixtureBudget(fixture.Build.StageConfig, out _, out int expectedUpkeep, out int shrineThreshold);
            int expectedGolden = expectedSpent / shrineThreshold;
            Require(golden != null && !golden.IsPrincess && fixture.Build.TotalGoldSpent == expectedSpent &&
                fixture.Build.LastUpkeepPaid == expectedUpkeep && fixture.Build.GoldenPrincessCount == expectedGolden,
                "Paid refit, spell and upkeep must unlock one real golden princess before combat.");
            EntityFrame initialGolden = FindGoldenFrame(fixture.CaptureViewState());
            Require(Math.Abs(initialGolden.VisualScale - 1.5f) < .0001f, "Golden clones must export a 1.5 visual scale.");
            NinequeenBattleRenderer renderer = controller.Renderer;
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Camera camera = Camera.main;
            Vector3 originalPosition = camera.transform.position;
            float originalSize = camera.orthographicSize, originalAspect = camera.aspect;
            Rect originalRect = camera.rect;
            controller.enabled = false;
            hud.gameObject.SetActive(false);
            renderer.VisualPaused = true;
            renderer.ResetEffects();
            int eventCursor = 0;
            bool sawSweep = false, sawMark = false, sawStun = false;
            try
            {
                fixture.SetPrincessCommand(PrincessCommand.Advance);
                for (int tick = 0; tick < 1200 && fixture.InCombat && !(sawSweep && sawMark && sawStun); tick++)
                {
                    fixture.Step();
                    for (; eventCursor < battle.Events.Count; eventCursor++)
                    {
                        BattleEvent item = battle.Events[eventCursor];
                        renderer.Consume(item);
                        sawSweep |= item.Kind == "GoldSweep" && item.IsGoldenPrincess;
                        sawMark |= item.Kind == "BuyLifeMarked";
                        sawStun |= item.Kind == "UnitStunned";
                    }
                }
                Require(sawSweep && sawMark && sawStun, "The real Greed fixture must produce sweep, mark and bell-stun events.");
                camera.transform.position = new Vector3((golden.X + battle.Princess.X) * .5f, 1f, originalPosition.z);
                camera.orthographicSize = 3.5f;
                camera.aspect = 16f / 9f;
                camera.rect = new Rect(0f, 0f, 1f, 1f);
                int objectsBefore = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
                for (int i = 0; i < 4; i++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Advance, null);
                    yield return null;
                }
                Require(renderer.LastRenderedGoldenPrincesses == expectedGolden && renderer.LastRenderedAttackSprites > 0,
                    "A golden clone must render through the textured soldier path and show its attack pose.");
                AssertGoldenInstancedBuffer(renderer);
                Require(UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == objectsBefore,
                    "Drawing golden princesses must not instantiate per-unit GameObjects.");
                CaptureGreedCamera(camera, renderer, fixture, battle, "NinequeenGoldenPrincessCombat.png", requireGoldenPixels: true);
                Debug.Log("NINEQUEEN_GREED_GOLDEN_GPU_OK SCALE_1_5 NO_UNIT_GAMEOBJECTS SWEEP_MARK_STUN");

                // A test-only attacker causes a real logic death, so corpse rendering consumes the genuine frame event.
                battle.AddUnit(new Unit2D
                {
                    CardId = "greed-visual-assassin", Side = BattleSide.Enemy, X = golden.X + .15f, Y = golden.Y,
                    Hp = 10000, MaxHp = 10000, Damage = 10000, Range = 1.5f, Interval = .1f, Speed = 0f, EngageY = 2f
                });
                bool killed = false;
                for (int tick = 0; tick < 300 && fixture.InCombat && !killed; tick++)
                {
                    fixture.Step();
                    for (; eventCursor < battle.Events.Count; eventCursor++)
                    {
                        BattleEvent item = battle.Events[eventCursor];
                        renderer.Consume(item);
                        killed |= item.Kind == "EntityKilled" && item.IsGoldenPrincess;
                    }
                }
                Require(killed, "The fixture attacker must generate a genuine golden-clone death event.");
                renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Advance, null);
                Require(renderer.LastRenderedGoldenCorpses == 1, "A defeated golden princess must retain its gold palette and size in the corpse pool.");
                CaptureGreedCamera(camera, renderer, fixture, battle, "NinequeenGoldenPrincessDefeated.png", requireGoldenPixels: true);
                Debug.Log("NINEQUEEN_GREED_GOLDEN_CORPSE_OK");
                EnemySpec elite = controller.Session.Build.EnemyCatalog().Find(enemy => enemy.id == "giant_elite");
                Require(elite != null, "The production enemy catalog must contain the giant elite.");
                var scaledEnemies = VerifyGiantEliteInstances(renderer, fixture, elite);
                while (scaledEnemies.MoveNext()) yield return scaledEnemies.Current;
            }
            finally
            {
                camera.transform.position = originalPosition;
                camera.orthographicSize = originalSize;
                camera.aspect = originalAspect;
                camera.rect = originalRect;
                renderer.ResetEffects();
                renderer.VisualPaused = false;
                hud.gameObject.SetActive(true);
                controller.enabled = true;
            }
            var release = controller.UnloadPresentationAsync();
            while (!release.IsCompleted) yield return null;
            release.GetAwaiter().GetResult();
            yield return null;
            Require(controller.Session == null && Camera.main == null &&
                (!BundledResourceValidation || !HasLoadedBundle("ninequeen-")), "Greed presentation must release all prefab and bundle dependencies.");
            Debug.Log("NINEQUEEN_GREED_PRESENTATION_RELEASE_OK");
            Debug.Log("NINEQUEEN_GREED_VALIDATION_OK");
        }

        private static BattleSession CreateGreedVisualFixture(NinequeenBattleController controller)
        {
            StageSpec source = controller.Session.Build.StageConfig;
            var config = JsonUtility.FromJson<Battlefield2DConfig>(JsonUtility.ToJson(controller.Session.Config));
            config.fieldWidth = 12f;
            config.princessMaxX = 11f;
            var stage = new StageSpec
            {
                id = "greed-gpu-fixture", faction = "greed", startGold = 100, startingHand = 10, battlefield = config,
                cardCatalog = new List<CardSpec>(source.cardCatalog), factions = new List<FactionConfig>(source.factions),
                refitCost = source.refitCost, wellSellGold = source.wellSellGold
            };
            stage.pool.AddRange(source.cardCatalog.Where(card => card.faction == "greed"));
            foreach (CardSpec card in stage.pool) if (card.type != CardType.Princess) stage.deck.Add(card.id);
            stage.deck.Add("gold_club_oni"); stage.deck.Add("gold_club_oni");
            var target = new EnemySpec { id = "greed-visual-target", health = 20000, damage = 1, speed = 4f, interval = 1f, range = .9f };
            stage.waves.Add(new WaveSpec { clearGold = 0, roster = new[] { new WaveEntry { id = target.id, count = 1 } } });
            var fixture = new BattleSession(stage, new[] { target }, config);
            Play("greed_princess", new GridPos(2, 2));
            // Refit moves spend gold without consuming hand slots, so the fixture can reach the
            // configured shrine threshold before the final sale triggers automatic combat.
            GreedFixtureBudget(stage, out int moves, out _, out _);
            var position = new GridPos(2, 2);
            for (int move = 0; move < moves; move++)
            {
                GridPos destination = move + 1 == moves ? new GridPos(2, 3) :
                    position.Y == 1 ? new GridPos(2, 2) : new GridPos(2, 1);
                Require(fixture.Build.RefitMoveCard(position, destination) == ActionResult.Ok,
                    "The fixture's normal paid refit action failed.");
                position = destination;
            }
            Play("golden_offering_box", new GridPos(1, 3));
            Play("golden_shrine", new GridPos(1, 2));
            Play("gold_club_oni", new GridPos(3, 3));
            Play("curse_gold_miko", new GridPos(2, 2));
            Play("alms_shikigami", new GridPos(3, 1));
            Play("daikokuten_bell", new GridPos(3, 2));
            Play("gold_splash", new GridPos(2, 3));
            while (!fixture.InCombat && fixture.Build.Hand.Count > 2) Require(fixture.Sell(0) == ActionResult.Ok, "Fixture sale failed.");
            if (!fixture.InCombat) fixture.TryStartPreparedWave();
            Require(fixture.InCombat, "The normal Greed fixture actions did not start combat.");
            return fixture;

            void Play(string id, GridPos pos)
            {
                int index = fixture.Build.Hand.ToList().FindIndex(card => card.id == id);
                Require(index >= 0 && fixture.PlayHand(index, pos) == ActionResult.Ok, "Greed fixture could not play " + id);
            }
        }

        private static int GreedFixtureBudget(StageSpec stage, out int moves, out int upkeep, out int threshold)
        {
            CardSpec box = stage.FindCard("golden_offering_box"), shrine = stage.FindCard("golden_shrine");
            CardSpec spell = stage.FindCard("gold_splash");
            upkeep = box.upkeepCosts != null && box.upkeepCosts.Length > 0 ? box.upkeepCosts[0] : box.cost;
            threshold = shrine.offeringThresholds != null && shrine.offeringThresholds.Length > 0 ?
                shrine.offeringThresholds[0] : (int)shrine.effectPower;
            Require(stage.refitCost > 0 && threshold > 0, "The Greed render fixture needs a positive paid refit and shrine threshold.");
            moves = Math.Max(1, (int)Math.Ceiling((threshold - upkeep - spell.cost) / (double)stage.refitCost));
            return moves * stage.refitCost + spell.cost + upkeep;
        }

        private static EntityFrame FindGoldenFrame(BattleViewState view)
        {
            foreach (ref readonly EntityFrame frame in view.EntitySpan)
                if ((frame.Flags & EntityFrameFlags.GoldenPrincess) != 0) return frame;
            throw new InvalidOperationException("No golden clone in the borrowed entity frame buffer.");
        }

        private static void AssertGoldenInstancedBuffer(NinequeenBattleRenderer renderer)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var batches = (IEnumerable)typeof(NinequeenBattleRenderer).GetField("textureBatches", flags).GetValue(renderer);
            bool found = false;
            foreach (object batch in batches)
            {
                Type type = batch.GetType();
                var variants = (float[])type.GetField("FactionVariants", flags).GetValue(batch);
                var matrices = (Matrix4x4[])type.GetField("Matrices", flags).GetValue(batch);
                for (int i = 0; i < variants.Length; i++)
                    if (variants[i] == 2f && matrices[i].GetColumn(1).magnitude > 3.2f && matrices[i].GetColumn(1).magnitude < 3.6f)
                        found = true;
            }
            Require(found, "The instanced buffer must contain the 1.5x hero canvas with the gold shader variant.");
        }

        private static IEnumerator VerifyGiantEliteInstances(NinequeenBattleRenderer renderer, BattleSession fixture, EnemySpec elite)
        {
            renderer.ResetEffects();
            var battle = new Battle2D(fixture.Config);
            battle.AddPrincess(1f, 120);
            battle.AddUnit(new Unit2D
            {
                CardId = "swarm_raider", Side = BattleSide.Enemy, X = 3f, Y = 0f,
                Hp = 15, MaxHp = 15, Damage = 4, VisualScale = 1f
            });
            battle.AddUnit(new Unit2D
            {
                CardId = "giant_elite", Side = BattleSide.Enemy, X = 5.5f, Y = 0f,
                Hp = elite.health, MaxHp = elite.health, Damage = elite.damage, VisualScale = elite.scale
            });
            int before = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            for (int warmup = 0; warmup < 3; warmup++)
            {
                renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                yield return null;
            }
            Require(renderer.LastRenderedRebelSoldiers == 2 && renderer.LastRenderedTexturedSoldiers == 2,
                "Swarm raiders and giant elites must share the existing rebel soldier textures.");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var batches = (IEnumerable)typeof(NinequeenBattleRenderer).GetField("textureBatches", flags).GetValue(renderer);
            bool ordinary = false, giant = false;
            foreach (object batch in batches)
            {
                Type type = batch.GetType();
                var variants = (float[])type.GetField("FactionVariants", flags).GetValue(batch);
                var matrices = (Matrix4x4[])type.GetField("Matrices", flags).GetValue(batch);
                for (int i = 0; i < variants.Length; i++)
                {
                    if (variants[i] != 1f) continue;
                    float size = matrices[i].GetColumn(1).magnitude;
                    if (Math.Abs(matrices[i].m03 - 3f) < .001f && size > .81f && size < .87f) ordinary = true;
                    float expected = .84f * elite.scale;
                    if (Math.Abs(matrices[i].m03 - 5.5f) < .001f && size > expected * .97f && size < expected * 1.03f) giant = true;
                }
            }
            Require(ordinary && giant, "The shared instance buffer must multiply the giant's authored size by its 1.7 logic-frame scale exactly once.");
            Require(UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == before,
                "Scaled elites must remain GPU instances without per-unit GameObjects.");
            CaptureGreedCamera(Camera.main, renderer, fixture, battle, "NinequeenGiantEliteScale.png", requireGoldenPixels: false);
            Debug.Log("NINEQUEEN_GIANT_ELITE_GPU_SCALE_OK 1_7 SHARED_REBEL_TEXTURES NO_UNIT_GAMEOBJECTS");
        }

        private static void CaptureGreedCamera(Camera camera, NinequeenBattleRenderer renderer, BattleSession fixture,
            Battle2D battle, string name, bool requireGoldenPixels)
        {
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            RenderTexture previousTarget = camera.targetTexture, previousActive = RenderTexture.active;
            try
            {
                target.Create(); camera.targetTexture = target;
                renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Advance, null);
                camera.Render(); RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, 1920, 1080), 0, 0); image.Apply();
                if (requireGoldenPixels)
                {
                    int warm = image.GetPixels32().Count(pixel => pixel.r > 85 && pixel.r > pixel.g * 1.05f && pixel.g > pixel.b * 1.55f);
                    Require(warm > 300, "The real GPU image must contain the golden-clone palette.");
                }
                File.WriteAllBytes(Artifact(name), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget; RenderTexture.active = previousActive;
                target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
