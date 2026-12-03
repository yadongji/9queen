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
        private const string TowerPendingKey = "Ninequeen.TowerSupport.Validation";
        private const BindingFlags TowerFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [InitializeOnLoadMethod]
        private static void RegisterTowerValidation() => EditorApplication.playModeStateChanged += StartTowerValidation;

        [MenuItem("Ninequeen/Validate Tower Support Presentation")]
        public static void RunTowerValidation()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Exit Play Mode before validating tower support.");
            if (BundleDirectory() is string directory)
                Ninequeen.EditorTools.NinequeenBundleBuilder.Build(directory, EditorUserBuildSettings.activeBuildTarget);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!Application.isBatchMode)
            {
                EditorWindow gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
                gameView.Show(); gameView.Focus();
            }
            SessionState.SetBool(TowerPendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void StartTowerValidation(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(TowerPendingKey, false)) return;
            SessionState.EraseBool(TowerPendingKey);
            deadline = EditorApplication.timeSinceStartup + 180;
            lastFrame = -1; renderCount = errorCount = 0;
            Camera.onPostRender += OnCameraRendered;
            Application.logMessageReceived += OnLog;
            steps = ValidateTowerPresentation();
            EditorApplication.update += Pump;
        }

        private static IEnumerator ValidateTowerPresentation()
        {
            NinequeenBattleController controller = null;
            while (controller == null || controller.Session == null || controller.Renderer == null || EventSystem.current == null)
            {
                controller = UnityEngine.Object.FindFirstObjectByType<NinequeenBattleController>();
                yield return null;
            }
            Require(controller.Renderer.CanRenderInstances, "Tower presentation validation needs an actual GPU.");
            AssertPrefabBoot(controller);
            foreach (object ignored in VerifyResourceLifecycle(controller)) yield return ignored;
            NinequeenBattleRenderer renderer = controller.Renderer;
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Camera camera = Camera.main;
            Vector3 oldPosition = camera.transform.position;
            float oldSize = camera.orthographicSize, oldAspect = camera.aspect;
            Rect oldRect = camera.rect;
            FieldInfo timeField = typeof(NinequeenBattleRenderer).GetField("presentationTime", TowerFields);
            float oldTime = (float)timeField.GetValue(renderer);
            object effects = typeof(NinequeenBattleRenderer).GetField("effects", TowerFields).GetValue(renderer);
            Material projectileMaterial = (Material)effects.GetType().GetField("boltMaterial", TowerFields).GetValue(effects);
            Material lineMaterial = (Material)effects.GetType().GetField("lineMaterial", TowerFields).GetValue(effects);
            Texture2D sourceBolt = renderer.GetComponent<UnitVisualRegistryBinding>().Registry.BoltTexture;
            Require(projectileMaterial != null && projectileMaterial.mainTexture == sourceBolt,
                "Tower drops must reuse the same authored ghost-crossbow bolt texture and GPU material.");

            BattleSession fixture = TowerVisualFixture(controller, out Battle2D battle, out List<Unit2D> wounded);
            battle.Step(Battle2D.TickSeconds);
            BattleEvent[] fired = battle.Events.Where(item => item.Kind == "OffscreenTowerFired" && item.CardId == "wraith_beacon").ToArray();
            BattleEvent[] healed = battle.Events.Where(item => item.Kind == "OffscreenTowerHealed").ToArray();
            Require(fired.Length > 1 && fired.Select(item => item.TargetId).Distinct().Count() == fired.Length &&
                fired.All(item => item.X > 30f && item.SourceX == 0f),
                "A real global beacon volley must produce distinct remote target events with the tower card ID.");
            Require(fired.All(item => battle.Units.First(unit => unit.Id == item.TargetId).Hp < 500),
                "Tower hit damage must already be resolved before any presentation event is consumed.");
            Require(battle.Towers.Count(tower => tower.HealAmount > 0) == 1 && healed.Length == 1 &&
                wounded.Count(unit => unit.Hp > 50) == 1 && healed[0].X > 20f &&
                wounded.Single(unit => unit.Hp > 50).Id == healed[0].TargetId &&
                healed[0].Amount == battle.Towers.Single(tower => tower.HealAmount > 0).HealAmount &&
                wounded.Single(unit => unit.Hp > 50).Hp == 50 + healed[0].Amount,
                "One real healing spire must immediately heal exactly one wounded ally outside its former local range.");
            var metrics = new TowerPresentationMetrics { volleyTargets = fired.Length, healedTargets = healed.Length,
                sameBoltTexture = true, globalDamageImmediate = true, globalHealingImmediate = true,
                loading = BundledResourceValidation ? "AssetBundle" : "Resources" };
            controller.enabled = false;
            hud.gameObject.SetActive(false);
            renderer.VisualPaused = true;
            try
            {
                camera.transform.position = new Vector3(37f, 1f, oldPosition.z);
                camera.orthographicSize = 16f; camera.aspect = 16f / 9f; camera.rect = new Rect(0f, 0f, 1f, 1f);
                renderer.ResetEffects();
                // Complete legitimate first-draw world/TMP setup before attributing object
                // creation to shot feedback. Editor-global transient objects are unrelated.
                for (int warmup = 0; warmup < 8; warmup++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    yield return null;
                }
                yield return null;
                yield return null;
                HashSet<int> worldObjects = TowerWorldObjectIds(renderer);
                metrics.worldObjectsBefore = worldObjects.Count;
                foreach (BattleEvent item in battle.Events) renderer.Consume(item);
                AssertTowerWorldObjects(renderer, worldObjects, "consuming the volley");
                AssertLocalTowerBolts(effects, fired.Length);
                timeField.SetValue(renderer, oldTime + .06f);
                for (int warmup = 0; warmup < 8; warmup++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    yield return null;
                }
                Require(renderer.LastRenderedTowerBolts == fired.Length && renderer.LastRenderedHealingImpacts == healed.Length,
                    "Mid-flight beacon arrows and immediate healing flashes must render at their target positions.");
                AssertNoCrossFieldTowerLines(renderer);
                long mostAllocated = 0;
                for (int sample = 0; sample < 30; sample++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    mostAllocated = Math.Max(mostAllocated, renderer.LastDrawManagedBytes);
                    yield return null;
                }
                metrics.warmedDrawMaxManagedBytes = mostAllocated;
                Require(mostAllocated == 0, "Prewarmed tower rendering must allocate 0 managed bytes per draw.");
                AssertTowerWorldObjects(renderer, worldObjects, "drawing thirty warmed frames");
                metrics.worldObjectsAfter = TowerWorldObjectIds(renderer).Count;
                metrics.sameWorldObjectInstances = true;
                CaptureTowerCamera(camera, renderer, fixture, battle, "NinequeenTowerLocalDrops.png");
                Debug.Log("NINEQUEEN_TOWER_LOCAL_DROP_OK REUSED_BOLT_0_12_SECONDS NO_CROSS_FIELD_LINE ZERO_DRAW_GC");

                timeField.SetValue(renderer, oldTime + .14f);
                for (int warmup = 0; warmup < 3; warmup++)
                {
                    renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                    yield return null;
                }
                Require(renderer.LastRenderedTowerBolts == 0 && renderer.LastRenderedTowerImpacts > 0,
                    "The short arrow drop must finish and yield a local impact flash within 0.15 seconds.");
                AssertTowerWorldObjects(renderer, worldObjects, "finishing projectile impacts");
                CaptureTowerCamera(camera, renderer, fixture, battle, "NinequeenTowerImpactFlash.png");
                AssertNoCrossFieldTowerLines(renderer);

                renderer.ResetEffects();
                renderer.Consume(new BattleEvent { Kind = "OffscreenTowerFired", CardId = "unconfigured-test-tower",
                    SourceX = 0f, SourceY = -10f, X = 38f, Y = 0f });
                renderer.Consume(new BattleEvent { Kind = "OffscreenTowerHealed", CardId = "salvation_spire",
                    SourceX = 0f, SourceY = -10f, X = 39f, Y = 2f });
                renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                Require(renderer.LastRenderedTowerBolts == 0 && renderer.LastRenderedTowerImpacts == 1 &&
                    renderer.LastRenderedHealingImpacts == 1, "Unknown tower artwork needs an instantaneous local fallback, and heals need a local green flash.");
                AssertNoCrossFieldTowerLines(renderer);
                metrics.genericLocalFallback = true;

                renderer.ResetEffects();
                renderer.Consume(new BattleEvent { Kind = "Attack", CardId = "ghost_crossbow", SourceId = 990,
                    SourceX = 32f, SourceY = 0f, X = 34.5f, Y = .5f, Facing = 1f });
                AssertOrdinaryCrossbowArc(effects);
                renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                Require(renderer.LastRenderedBolts == 1 && renderer.LastRenderedTowerBolts == 0,
                    "Ordinary crossbow attacks must retain their own arc and flight duration.");
                metrics.ordinaryCrossbowUnchanged = true;
                Debug.Log("NINEQUEEN_TOWER_HEAL_FALLBACK_CROSSBOW_OK");
                File.WriteAllText(Artifact("NinequeenTowerPresentationMetrics.json"), JsonUtility.ToJson(metrics, true));
            }
            finally
            {
                camera.transform.position = oldPosition; camera.orthographicSize = oldSize;
                camera.aspect = oldAspect; camera.rect = oldRect;
                timeField.SetValue(renderer, oldTime);
                renderer.ResetEffects(); renderer.VisualPaused = false;
                hud.gameObject.SetActive(true); controller.enabled = true;
            }
            var release = controller.UnloadPresentationAsync();
            while (!release.IsCompleted) yield return null;
            release.GetAwaiter().GetResult();
            yield return null;
            Require(projectileMaterial == null && lineMaterial == null && Camera.main == null && controller.Session == null,
                "Leaving the world must release its projectile/line materials, camera and presentation leases.");
            Require(UnityEngine.Object.FindObjectsByType<LineRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .All(line => line.name != "Battle effect"), "The preallocated tower effect objects must leave with the world.");
            if (BundledResourceValidation) Require(!HasLoadedBundle("ninequeen-"), "Tower validation must release every presentation AssetBundle.");
            Debug.Log("NINEQUEEN_TOWER_PRESENTATION_RELEASE_OK");
            Debug.Log("NINEQUEEN_TOWER_VALIDATION_OK");
        }

        private static BattleSession TowerVisualFixture(NinequeenBattleController controller, out Battle2D battle, out List<Unit2D> wounded)
        {
            StageSpec source = controller.Session.Build.StageConfig;
            var stage = new StageSpec { id = "tower-visual-fixture", faction = "void", battlefield = source.battlefield,
                cardCatalog = new List<CardSpec>(source.cardCatalog), factions = new List<FactionConfig>(source.factions) };
            stage.pool.Add(source.FindCard("princess"));
            var fixture = new BattleSession(stage, null, stage.battlefield);
            // Use the production compiler for every emitter setting: target priority,
            // level-specific projectile count, split damage, cadence and heal amount.
            var grid = new BattleGrid();
            grid.Place(new GridPos(2, 2), source.FindCard("princess"));
            string[] towerIds = { "wraith_beacon", "salvation_spire", "daikokuten_bell" };
            for (int i = 0; i < towerIds.Length; i++)
            {
                CardSpec card = source.FindCard(towerIds[i]);
                Require(card != null, "The production catalog is missing tower " + towerIds[i]);
                grid.Place(new GridPos(i + 1, 1), card);
            }
            battle = BattleCompiler.FromBoard(grid, stage, stage.battlefield);
            wounded = new List<Unit2D>();
            for (int i = 0; i < 5; i++)
            {
                wounded.Add(battle.AddUnit(new Unit2D { CardId = "ghost_crossbow", Side = BattleSide.Player,
                    X = 26f + i * 3.2f, Y = -10f + i * 4f, Hp = 50, MaxHp = 100, Damage = 0, Range = .1f, Speed = 0f }));
                battle.AddUnit(new Unit2D { CardId = i == 0 ? "giant_elite" : "soul", Side = BattleSide.Enemy,
                    X = 34f + i * 2.4f, Y = -11f + i * 5.5f, Hp = 500, MaxHp = 500, Damage = 0,
                    Range = .1f, Speed = 0f, VisualScale = i == 0 ? 1.7f : 1f });
            }
            return fixture;
        }

        private static void AssertLocalTowerBolts(object effects, int expected)
        {
            Array bolts = (Array)effects.GetType().GetField("texturedBolts", TowerFields).GetValue(effects);
            int count = 0;
            foreach (object bolt in bolts)
            {
                Type type = bolt.GetType();
                if (!(bool)type.GetField("TowerDrop", TowerFields).GetValue(bolt) ||
                    (float)type.GetField("Duration", TowerFields).GetValue(bolt) <= 0f) continue;
                var from = (Vector3)type.GetField("From", TowerFields).GetValue(bolt);
                var travel = (Vector3)type.GetField("Travel", TowerFields).GetValue(bolt);
                float duration = (float)type.GetField("Duration", TowerFields).GetValue(bolt);
                Require(from.x > 30f && Math.Abs(travel.x) < .0001f && Math.Abs(travel.y + 1.1f) < .0001f &&
                    duration >= .1f && duration <= .15f, "A tower arrow must fall locally over the actual remote target in 0.10..0.15 seconds.");
                count++;
            }
            Require(count == expected, "The beacon must allocate one prepooled textured drop per actual target event.");
        }

        private static void AssertOrdinaryCrossbowArc(object effects)
        {
            Array bolts = (Array)effects.GetType().GetField("texturedBolts", TowerFields).GetValue(effects);
            bool found = false;
            foreach (object bolt in bolts)
            {
                Type type = bolt.GetType();
                float duration = (float)type.GetField("Duration", TowerFields).GetValue(bolt);
                if (duration <= 0f) continue;
                var travel = (Vector3)type.GetField("Travel", TowerFields).GetValue(bolt);
                Require(!(bool)type.GetField("TowerDrop", TowerFields).GetValue(bolt) && travel.x > 2f &&
                    (float)type.GetField("ArcHeight", TowerFields).GetValue(bolt) > 0f && duration > .15f,
                    "The soldier crossbow arc must retain its original non-tower motion.");
                found = true;
            }
            Require(found, "The normal crossbow should have a live preallocated projectile.");
        }

        private static void AssertNoCrossFieldTowerLines(NinequeenBattleRenderer renderer)
        {
            foreach (LineRenderer line in renderer.GetComponentsInChildren<LineRenderer>())
            {
                if (!line.gameObject.activeSelf || line.positionCount == 0) continue;
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                for (int i = 0; i < line.positionCount; i++) { float x = line.GetPosition(i).x; min = Math.Min(min, x); max = Math.Max(max, x); }
                Require(max - min < 6f && min > 25f, "Tower support must never draw a slow line from the left boundary across the battlefield.");
            }
        }

        private static HashSet<int> TowerWorldObjectIds(NinequeenBattleRenderer renderer)
        {
            return new HashSet<int>(renderer.GetComponentsInChildren<Transform>(true).Select(node => node.GetInstanceID()));
        }

        private static void AssertTowerWorldObjects(NinequeenBattleRenderer renderer, HashSet<int> before, string operation)
        {
            Transform[] nodes = renderer.GetComponentsInChildren<Transform>(true);
            var after = new HashSet<int>(nodes.Select(node => node.GetInstanceID()));
            Require(before.SetEquals(after), "Tower support changed world/effect object identities while " + operation +
                "; before=" + before.Count + ", after=" + after.Count + ", new=" +
                string.Join(", ", nodes.Where(node => !before.Contains(node.GetInstanceID())).Select(node => node.name)) +
                ", removed=" + before.Count(id => !after.Contains(id)));
        }

        private static void CaptureTowerCamera(Camera camera, NinequeenBattleRenderer renderer, BattleSession fixture, Battle2D battle, string name)
        {
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            RenderTexture oldTarget = camera.targetTexture, oldActive = RenderTexture.active;
            try
            {
                target.Create(); camera.targetTexture = target;
                renderer.Draw(fixture.CaptureViewState(battle), fixture.Config, PrincessCommand.Hold, null);
                camera.Render(); RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); image.Apply();
                File.WriteAllBytes(Artifact(name), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = oldTarget; RenderTexture.active = oldActive;
                target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(image);
            }
        }

        [Serializable]
        private sealed class TowerPresentationMetrics
        {
            public string loading;
            public int volleyTargets, healedTargets;
            public bool sameBoltTexture, globalDamageImmediate, globalHealingImmediate, genericLocalFallback, ordinaryCrossbowUnchanged;
            public long warmedDrawMaxManagedBytes;
            public int worldObjectsBefore, worldObjectsAfter;
            public bool sameWorldObjectInstances;
        }
    }
}
