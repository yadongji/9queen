using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ninequeen.Battle;
using Ninequeen.UnityView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Ninequeen.EditorValidation
{
    public static partial class NinequeenGreyboxValidation
    {
        private const string CampGalleryPendingKey = "Ninequeen.CampBuilding.Gallery";
        private static readonly string[] CampBuildingCards =
            { "princess", "ash_squire", "bone_lancer", "ghost_crossbow", "wraith_beacon" };

        [InitializeOnLoadMethod]
        private static void RegisterCampBuildingGallery()
        {
            EditorApplication.playModeStateChanged += StartCampBuildingGallery;
        }

        [MenuItem("Ninequeen/Validate Camp Building Gallery")]
        public static void RunCampBuildingGallery()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Exit Play Mode before starting the camp gallery.");
            if (!Application.isBatchMode && !HasArgument("-ninequeen-validation-exit") &&
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (BundleDirectory() is string directory)
                Ninequeen.EditorTools.NinequeenBundleBuilder.Build(directory, EditorUserBuildSettings.activeBuildTarget);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(CampGalleryPendingKey, true);
            EditorApplication.EnterPlaymode();
        }

        private static void StartCampBuildingGallery(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(CampGalleryPendingKey, false)) return;
            SessionState.EraseBool(CampGalleryPendingKey);
            deadline = EditorApplication.timeSinceStartup + 120;
            lastFrame = -1;
            renderCount = 0;
            errorCount = 0;
            Camera.onPostRender += OnCameraRendered;
            Application.logMessageReceived += OnLog;
            steps = CaptureCampBuildingGallery();
            EditorApplication.update += Pump;
        }

        private static IEnumerator CaptureCampBuildingGallery()
        {
            NinequeenBattleController controller = null;
            while (controller == null || controller.Session == null || controller.Renderer == null ||
                UnityEngine.Object.FindFirstObjectByType<NinequeenHud>() == null || EventSystem.current == null)
            {
                controller = UnityEngine.Object.FindFirstObjectByType<NinequeenBattleController>();
                yield return null;
            }
            Require(SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null &&
                controller.Renderer.CanRenderInstances, "The camp gallery needs a real GPU graphics device.");
            AssertCampBuildingArt(controller.Renderer.CampBuildingVisuals);
            var fixture = CreateCampBuildingFixture(controller, out CardSpec fallback);
            NinequeenBattleRenderer renderer = controller.Renderer;
            NinequeenHud hud = UnityEngine.Object.FindFirstObjectByType<NinequeenHud>();
            Camera camera = Camera.main;
            Vector3 priorPosition = camera.transform.position;
            float priorSize = camera.orthographicSize;
            float priorAspect = camera.aspect;
            Rect priorRect = camera.rect;
            bool priorControllerEnabled = controller.enabled;
            bool priorHudActive = hud.gameObject.activeSelf;
            bool priorVisualPause = renderer.VisualPaused;
            controller.enabled = false;
            hud.gameObject.SetActive(false);
            renderer.VisualPaused = true;
            try
            {
                PlayCampFixtureCard(fixture, "princess", new GridPos(1, 1));
                PlayCampFixtureCard(fixture, fallback.id, new GridPos(3, 2));
                var positions = new[] { new GridPos(2, 1), new GridPos(3, 1), new GridPos(1, 2), new GridPos(2, 2) };
                camera.transform.position = new Vector3(-11f, 2.7f, priorPosition.z);
                camera.orthographicSize = 6.75f;
                camera.aspect = 16f / 9f;
                camera.rect = new Rect(0f, 0f, 1f, 1f);
                for (int level = 1; level <= 3; level++)
                {
                    for (int card = 1; card < CampBuildingCards.Length; card++)
                        PlayCampFixtureCard(fixture, CampBuildingCards[card], positions[card - 1]);
                    // Render several real frames for TMP atlas uploads and the normal instanced draw path.
                    for (int warmup = 0; warmup < 4; warmup++)
                    {
                        renderer.Draw(fixture.CaptureViewState(), fixture.Config, PrincessCommand.Hold, null);
                        yield return null;
                    }
                    for (int card = 1; card < CampBuildingCards.Length; card++)
                        AssertCampBuildingFrame(renderer, positions[card - 1], CampBuildingCards[card], level);
                    AssertCampBuildingFrame(renderer, new GridPos(1, 1), "princess", 1);
                    Require(renderer.LastRenderedCampBuildings == 5 && renderer.LastFallbackCampBuildings == 1,
                        "Each gallery frame must show all five camp types and the unconfigured geometry fallback.");
                    string path = Artifact($"NinequeenCampBuildings_Lv{level}.png");
                    CaptureCampBuildingCamera(camera, renderer, fixture, path);
                    Debug.Log("NINEQUEEN_CAMP_BUILDING_GALLERY_FRAME " + level + " " + path);
                    yield return null;
                }
            }
            finally
            {
                camera.transform.position = priorPosition;
                camera.orthographicSize = priorSize;
                camera.aspect = priorAspect;
                camera.rect = priorRect;
                renderer.VisualPaused = priorVisualPause;
                hud.gameObject.SetActive(priorHudActive);
                controller.enabled = priorControllerEnabled;
                renderer.Draw(controller.View, controller.Session.Config, controller.Command, null);
            }
            var release = controller.UnloadPresentationAsync();
            while (!release.IsCompleted) yield return null;
            release.GetAwaiter().GetResult();
            yield return null;
            Require(controller.Session == null && Camera.main == null &&
                (!BundledResourceValidation || !HasLoadedBundle("ninequeen-")),
                "The standalone gallery must release its real prefab and AssetBundle leases.");
            Debug.Log("NINEQUEEN_CAMP_BUILDING_GALLERY_OK 3_NATIVE_GPU_SCREENSHOTS");
        }

        private static void CaptureCampBuildingCamera(Camera camera, NinequeenBattleRenderer renderer,
            BattleSession fixture, string path)
        {
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            RenderTexture priorTarget = camera.targetTexture;
            RenderTexture priorActive = RenderTexture.active;
            try
            {
                target.Create();
                camera.targetTexture = target;
                renderer.Draw(fixture.CaptureViewState(), fixture.Config, PrincessCommand.Hold, null);
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, 1920f, 1080f), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = priorTarget;
                RenderTexture.active = priorActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static void AssertCampBuildingArt(CampBuildingVisualRegistry registry)
        {
            Require(registry != null && registry.Entries.Count == CampBuildingCards.Length,
                "The world needs a camp building registry with all five configured card IDs.");
            var assets = new HashSet<Texture2D>();
            foreach (string cardId in CampBuildingCards)
            {
                Vector2Int canvas = default;
                for (int level = 1; level <= 3; level++)
                {
                    string path = $"Assets/Art/Buildings/{cardId}_lv{level}.png";
                    Vector2Int sourceSize = AssertCampBuildingTransparency(path);
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    Require(registry.TryGet(cardId, level, out Texture2D texture) && texture != null &&
                        assets.Add(texture) && HasTextureSource(texture, path) && texture.width == sourceSize.x &&
                        texture.height == sourceSize.y && importer != null && importer.DoesSourceTextureHaveAlpha() &&
                        importer.alphaIsTransparency && !importer.mipmapEnabled &&
                        importer.npotScale == TextureImporterNPOTScale.None &&
                        importer.maxTextureSize >= Math.Max(sourceSize.x, sourceSize.y) &&
                        importer.textureCompression == TextureImporterCompression.Uncompressed,
                        $"Camp {cardId} Lv{level} must bind its transparent PNG at its native {sourceSize.x}×{sourceSize.y} size.");
                    if (level == 1) canvas = sourceSize;
                    else Require(sourceSize == canvas, "All levels of a camp building must share the same native canvas: " + cardId);
                }
                Require(registry.TryGet(cardId, 0, out Texture2D below) && registry.TryGet(cardId, 1, out Texture2D first) &&
                    below == first && registry.TryGet(cardId, 999, out Texture2D above) &&
                    registry.TryGet(cardId, 3, out Texture2D last) && above == last,
                    "Camp building lookups must clamp only the visual level into 1..3: " + cardId);
            }
            Require(!registry.TryGet("unconfigured_building", 1, out _),
                "An unconfigured building must remain eligible for the geometry fallback.");
            Debug.Log("NINEQUEEN_CAMP_BUILDING_ART_OK 5_CARDS 15_NATIVE_TEXTURES");
        }

        private static Vector2Int AssertCampBuildingTransparency(string path)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Require(File.Exists(path) && ImageConversion.LoadImage(source, File.ReadAllBytes(path)) &&
                    source.width > 0 && source.height > 0, "Cannot decode the camp building source PNG: " + path);
                Color32[] pixels = source.GetPixels32();
                Require(pixels[0].a == 0 && pixels[source.width - 1].a == 0 &&
                    pixels[pixels.Length - source.width].a == 0 && pixels[pixels.Length - 1].a == 0 &&
                    Array.Exists(pixels, pixel => pixel.a > 0),
                    "Camp art must have transparent canvas corners and visible building pixels: " + path);
                return new Vector2Int(source.width, source.height);
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
        }

        private static void AssertCampBuildingTexturesLoaded(CampBuildingVisualRegistry registry)
        {
            Require(registry != null, "The live world lost its camp building registry during resource collection.");
            foreach (string cardId in CampBuildingCards)
                for (int level = 1; level <= 3; level++)
                    Require(registry.TryGet(cardId, level, out Texture2D texture) && texture != null &&
                        texture.width > 0 && texture.height > 0,
                        "The leased world lost a camp texture dependency: " + cardId + " Lv" + level);
        }

        private static void AssertLeasedCampBuildingAssets(GameObject instance, CampBuildingVisualRegistry expected)
        {
            var renderer = instance.GetComponent<NinequeenBattleRenderer>();
            Require(renderer != null && renderer.CampBuildingVisuals == expected,
                "World rentals must retain and reuse the same loaded building registry dependency.");
            AssertCampBuildingTexturesLoaded(renderer.CampBuildingVisuals);
        }

        private static void AssertCampBuildingFrame(NinequeenBattleRenderer renderer, GridPos pos, string cardId, int level)
        {
            if (!renderer.CanRenderInstances) return;
            Require(renderer.CampBuildingVisuals.TryGet(cardId, level, out Texture2D expected) &&
                renderer.TryGetCampBuildingFrame(pos, out var frame) && frame.CardId == cardId && frame.Level == level &&
                frame.Texture == expected && frame.Size.x > 0f && frame.Size.x < 4f && frame.Size.y > 0f,
                $"The visible camp cell {pos} must refresh to {cardId} Lv{level} immediately after placement or stacking.");
        }

        private static void AssertCampBuildingsPersist(NinequeenBattleController controller)
        {
            if (!controller.Renderer.CanRenderInstances) return;
            AssertCampBuildingFrame(controller.Renderer, new GridPos(2, 2), "princess", 1);
            AssertCampBuildingFrame(controller.Renderer, new GridPos(2, 1), "ash_squire", 2);
            Require(controller.Renderer.LastRenderedCampBuildings == 2 && controller.Renderer.LastFallbackCampBuildings == 0,
                "Fading the deployment grid must retain the two textured camp buildings in combat.");
            Debug.Log("NINEQUEEN_CAMP_BUILDINGS_PERSIST_AFTER_GRID_FADE_OK");
        }

        private static void VerifyCampBuildingPlacementAndStacking(NinequeenBattleController controller)
        {
            // A separate fixture exercises normal rule actions without editing the live campaign or any card stats.
            StageSpec source = controller.Session.Build.StageConfig;
            var fixture = CreateCampBuildingFixture(controller, out CardSpec fallback);
            NinequeenBattleRenderer renderer = controller.Renderer;
            int objectsBefore = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
                FindObjectsSortMode.None).Length;
            try
            {
                PlayCampFixtureCard(fixture, "princess", new GridPos(2, 2));
                for (int card = 1; card < CampBuildingCards.Length; card++)
                {
                    string id = CampBuildingCards[card];
                    GridPos pos = new GridPos(1 + (card - 1) % 3, 1 + (card - 1) / 3);
                    Vector3 anchor = default;
                    Vector2 size = default;
                    int baseCount = source.FindCard(id).baseUnitCount;
                    for (int level = 1; level <= 3; level++)
                    {
                        PlayCampFixtureCard(fixture, id, pos);
                        Require(fixture.Build.Grid.At(pos).level == level && fixture.Build.Phase == BattlePhase.Build,
                            "The camp art fixture must upgrade through normal same-card placement.");
                        if (source.FindCard(id).type == CardType.Troop)
                            Require(fixture.Build.Grid.At(pos).actualUnitCount == level * baseCount,
                                "Building art upgrades must preserve the core's additive troop recruitment formula.");
                        renderer.Draw(fixture.CaptureViewState(), fixture.Config, PrincessCommand.Hold, null);
                        AssertCampBuildingFrame(renderer, pos, id, level);
                        if (!renderer.CanRenderInstances) continue;
                        Require(renderer.TryGetCampBuildingFrame(pos, out var frame), "Missing camp building frame.");
                        Vector3 center = NinequeenCampView.CellCenter(pos, fixture.Config);
                        Require(Mathf.Abs(frame.GroundAnchor.x - center.x) < .0001f &&
                            Mathf.Abs(frame.GroundAnchor.y - (center.y - .15f)) < .0001f,
                            "Building levels must use the same bottom-centered ground point within their cell.");
                        if (level == 1) { anchor = frame.GroundAnchor; size = frame.Size; }
                        else Require(frame.GroundAnchor == anchor && frame.Size == size,
                            "A camp building's native-canvas level swap must preserve its bottom anchor and displayed size.");
                    }
                }
                var fallbackPos = new GridPos(3, 3);
                PlayCampFixtureCard(fixture, fallback.id, fallbackPos);
                renderer.Draw(fixture.CaptureViewState(), fixture.Config, PrincessCommand.Hold, null);
                if (renderer.CanRenderInstances)
                    Require(renderer.LastRenderedCampBuildings == 5 && renderer.LastFallbackCampBuildings == 1 &&
                        renderer.TryGetCampBuildingFrame(fallbackPos, out var fallbackFrame) && fallbackFrame.Texture == null,
                        "An unconfigured building must retain its visible geometry fallback beside the five textured camps.");
                Require(UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include,
                        FindObjectsSortMode.None).Length == objectsBefore,
                    "Camp texture swaps and upgrades must reuse the renderer instead of creating building GameObjects.");
            }
            finally { renderer.Draw(controller.View, controller.Session.Config, controller.Command, null); }
            Debug.Log("NINEQUEEN_CAMP_BUILDING_PLACEMENT_STACK_FALLBACK_OK");
        }

        private static BattleSession CreateCampBuildingFixture(NinequeenBattleController controller, out CardSpec fallback)
        {
            StageSpec source = controller.Session.Build.StageConfig;
            var stage = new StageSpec
            {
                id = "camp-art-validation", startGold = 1000, startingHand = 16, faction = source.faction,
                battlefield = source.battlefield, cardCatalog = new List<CardSpec>(source.cardCatalog),
                factions = new List<FactionConfig>(source.factions), waves = new List<WaveSpec>(source.waves)
            };
            foreach (string id in CampBuildingCards)
            {
                CardSpec card = source.FindCard(id);
                Require(card != null, "The camp art fixture is missing its original gameplay card: " + id);
                stage.pool.Add(card);
                if (card.type != CardType.Princess)
                    for (int copy = 0; copy < 3; copy++) stage.deck.Add(id);
            }
            fallback = source.cardCatalog.FirstOrDefault(card => card.type == CardType.Building &&
                !CampBuildingCards.Contains(card.id));
            Require(fallback != null, "The camp art fixture needs an existing untextured utility building.");
            stage.pool.Add(fallback);
            stage.deck.Add(fallback.id);
            for (int spare = 0; spare < 3; spare++) stage.deck.Add("ash_squire");
            return new BattleSession(stage, controller.Session.Build.EnemyCatalog(), controller.Session.Config);
        }

        private static void PlayCampFixtureCard(BattleSession fixture, string id, GridPos pos)
        {
            int index = -1;
            for (int i = 0; i < fixture.Build.Hand.Count; i++)
                if (fixture.Build.Hand[i].id == id) { index = i; break; }
            Require(index >= 0 && fixture.PlayHand(index, pos) == ActionResult.Ok,
                "A normal camp placement or same-card upgrade was rejected: " + id + " at " + pos);
        }
    }
}
