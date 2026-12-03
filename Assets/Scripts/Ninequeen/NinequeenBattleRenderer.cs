using System;
using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;
using Ninequeen.Battle;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenBattleRenderer : MonoBehaviour
    {
        private enum Shape { Flat, Shield, Sword, Diamond, Triangle, Princess, PrincessGround, PrincessHealth }

        // The shader's constant-buffer capacity and this batch size must agree.
        private const int BatchSize = 256;
        private const float SideGutter = 0.025f;
        private const float HeaderHeight = 0.10f;
        private const float CombatFooterHeight = 0.15f;
        private const float PrepFooterHeight = 0.21f;
        private const float HorizontalPadding = 1.2f;
        private const float FootPadding = 0.4f;
        private const float HeadPadding = 1.25f;
        private const float MinimumZoomScale = 0.12f;
        private const float MaximumCloseupViewHeight = 5f;
        private const float MaximumZoomScale = 1.18f;
        private const float ZoomPerScroll = 0.82f;
        private const float CameraResponse = 13f;
        private static readonly int TintProperty = Shader.PropertyToID("_InstanceTint");
        private static readonly int VisualProperty = Shader.PropertyToID("_InstanceVisual");
        private static readonly ProfilerMarker DrawMarker = new ProfilerMarker("Ninequeen.WorldDraw");
        private static readonly Color FriendlyFallback = new Color32(162, 137, 228, 255);
        private static readonly Color EnemyFallback = new Color32(235, 116, 97, 255);
        private static readonly Color Horizon = new Color32(39, 59, 77, 255);
        private static readonly Color Masonry = new Color32(52, 75, 89, 255);
        private static readonly Color Ground = new Color32(48, 68, 79, 255);
        private static readonly Color GroundBandLight = new Color32(53, 75, 86, 255);
        private static readonly Color GroundBandDark = new Color32(45, 64, 76, 255);
        private static readonly Color GroundLine = new Color32(62, 85, 98, 255);
        private static readonly Color Apron = new Color32(29, 43, 55, 255);
        private static readonly Vector4 FlatVisual = Vector4.zero;
        private static readonly FarToNearComparer DepthComparer = new FarToNearComparer();

        private readonly Matrix4x4[] matrices = new Matrix4x4[BatchSize];
        private readonly Vector4[] tints = new Vector4[BatchSize];
        private readonly Vector4[] visuals = new Vector4[BatchSize];
        private EntityFrame[] sorted = new EntityFrame[2048];

        [SerializeField] private Camera worldCamera;
        [SerializeField] private Material greyboxMaterial;
        private Camera sceneCamera;
        private Mesh quad;
        private MaterialPropertyBlock batchProperties;
        private Material instanceMaterial;
        private NinequeenEffects effects;
        private int batchCount;
        private float presentationTime;
        private string friendlyTheme;
        private string enemyTheme;
        private Color friendlyTint = FriendlyFallback;
        private Color enemyTint = EnemyFallback;
        private float zoom = 1f;
        private float targetZoom = 1f;
        private Vector2 pan;
        private Vector2 targetPan;
        private Vector2 previousPointer;
        private bool battleFraming;
        private bool draggingCamera;
        private bool previousMiddleHeld;

        public int LastDrawSubmissions { get; private set; }
        public int LastWorldSubmissions { get; private set; }
        public int LastRenderedSoldiers { get; private set; }
        public int LastRenderedBolts => effects?.LastDrawnBolts ?? 0;
        public int LastRenderedTowerBolts => effects?.LastDrawnTowerBolts ?? 0;
        public int LastRenderedTowerImpacts => effects?.LastDrawnLocalImpacts ?? 0;
        public int LastRenderedHealingImpacts => effects?.LastDrawnHealingImpacts ?? 0;
        public int LastRenderedTowerFactionEffects => effects?.LastDrawnTowerFactionEffects ?? 0;
        public double LastCpuSubmitMilliseconds { get; private set; }
#if UNITY_EDITOR
        public long LastDrawManagedBytes { get; private set; }
#endif
        public bool CanRenderInstances => instanceMaterial != null && SystemInfo.supportsInstancing;
        public bool VisualPaused { get; set; }

        public void Initialize()
        {
            if (sceneCamera != null) return;
            if (worldCamera == null || greyboxMaterial == null)
                throw new InvalidOperationException("BattleWorld needs a camera and greybox material.");
            if (!TryGetComponent(out UnitVisualRegistryBinding binding) || binding.Registry == null)
                throw new InvalidOperationException("BattleWorld needs a unit visual registry.");

            sceneCamera = worldCamera;
            sceneCamera.orthographic = true;
            sceneCamera.clearFlags = CameraClearFlags.SolidColor;
            sceneCamera.backgroundColor = new Color32(24, 39, 57, 255);
            sceneCamera.nearClipPlane = 0.03f;
            sceneCamera.farClipPlane = 75f;
            sceneCamera.transform.rotation = Quaternion.identity;

            instanceMaterial = new Material(greyboxMaterial) { enableInstancing = true };
            batchProperties = new MaterialPropertyBlock();
            quad = CreateQuad();
            InitializePrincess(greyboxMaterial);

            UnitVisualRegistry registry = binding.Registry;
            InitializeArt(registry);
            InitializeCampArt(registry.MaterialTemplate);
            effects = new NinequeenEffects(transform, sceneCamera, quad, registry);
        }

        public void Draw(BattleViewState view, Battlefield2DConfig config, PrincessCommand command, GridPos? highlighted)
        {
#if UNITY_EDITOR
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
#endif
            long start = Stopwatch.GetTimestamp();
            using (DrawMarker.Auto())
            {
                LastDrawSubmissions = 0;
                LastWorldSubmissions = 0;
                LastRenderedSoldiers = 0;
                ClearArtCounters();
                ResetCampBuildingFrames();
                if (sceneCamera == null) return;

                if (!VisualPaused) presentationTime += Time.unscaledDeltaTime;
                RefreshPalette(view.ArmyStrength);

                ReadOnlySpan<EntityFrame> frames = view.EntitySpan;
                if (frames.Length > sorted.Length)
                    Array.Resize(ref sorted, Math.Max(sorted.Length * 2, frames.Length));
                frames.CopyTo(sorted);
                Array.Sort(sorted, 0, frames.Length, DepthComparer);

                bool canRenderInstances = CanRenderInstances;
                if (canRenderInstances)
                {
                    DrawLand(config);
                    DrawCamp(view, config);
                }
                EntityFrame? princessFrame = view.Princess;
                bool defeated = princessFrame.HasValue && princessFrame.Value.Hp <= 0;
                int defeatedRank = defeated ? PrincessInsertionRank(sorted, frames.Length, princessFrame.Value) : -1;
                float depthStep = 3.2f / Mathf.Max(1, frames.Length + (defeated ? 1 : 0));
                float princessDepth = 1.6f - defeatedRank * depthStep;
                float formationScale = Mathf.Min(1f, BattleCompiler.RowBandWidth(config) / 1.5f);
                for (int i = 0; i < frames.Length; i++)
                {
                    EntityFrame frame = sorted[i];
                    // Depth is monotonic across batches, including the separately submitted princess.
                    int rank = defeated && i >= defeatedRank ? i + 1 : i;
                    float z = 1.6f - rank * depthStep;
                    if ((frame.Flags & EntityFrameFlags.Princess) != 0)
                    {
                        princessDepth = z;
                        continue;
                    }
                    LastRenderedSoldiers++;
                    if (canRenderInstances) AddSoldier(view, frame, z, highlighted, formationScale);
                }
                if (canRenderInstances)
                {
                    Submit(army: true);
                    DrawCorpses(config, formationScale);
                    SubmitArtBatches();
                }
                string princessCard = princessFrame.HasValue ? view.GetCardId(princessFrame.Value.CardIndex) : null;
                UpdatePrincess(princessFrame, princessDepth, view.Phase, command, princessCard == "tower_princess");
                LastWorldSubmissions += effects.Refresh(presentationTime);
            }
            LastCpuSubmitMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
#if UNITY_EDITOR
            LastDrawManagedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
#endif
        }

        public void Consume(BattleEvent battleEvent)
        {
            if (effects == null) return;
            ObservePrincessEvent(battleEvent);
            ObserveVisualEvent(battleEvent);
            effects.Consume(battleEvent, presentationTime);
        }

        public void ResetEffects()
        {
            ResetPrincessAnimation();
            ResetArt();
            effects?.Reset();
        }

        private void RefreshPalette(ArmyStrengthSummary summary)
        {
            if (!string.Equals(friendlyTheme, summary.FriendlyColor, StringComparison.Ordinal))
            {
                friendlyTheme = summary.FriendlyColor;
                friendlyTint = ParseColor(friendlyTheme, FriendlyFallback);
            }
            if (!string.Equals(enemyTheme, summary.EnemyColor, StringComparison.Ordinal))
            {
                enemyTheme = summary.EnemyColor;
                enemyTint = ParseColor(enemyTheme, EnemyFallback);
            }
        }

        private static Color ParseColor(string text, Color fallback)
        {
            return !string.IsNullOrEmpty(text) && ColorUtility.TryParseHtmlString(text, out Color tint) ? tint : fallback;
        }

        internal void ResetCameraInput()
        {
            targetZoom = 1f;
            targetPan = Vector2.zero;
            draggingCamera = false;
        }

        internal void UpdateCamera(Battlefield2DConfig config, float previewBlend, float deploymentWidth, bool inBattle,
            Vector2 pointer, float wheel, bool middleHeld, bool onBattlefield)
        {
            if (inBattle != battleFraming)
            {
                battleFraming = inBattle;
                ResetCameraInput();
            }

            bool layoutSettled = inBattle ? previewBlend <= 0f : previewBlend >= 1f;
            bool acceptsInput = layoutSettled && onBattlefield && sceneCamera.pixelRect.Contains(pointer);

            float prep = Mathf.SmoothStep(0f, 1f, previewBlend);
            // Keep every camp row accessible beside the persistent lower-left portrait.
            float left = .245f;
            float right = SideGutter;
            float bottom = Mathf.Lerp(CombatFooterHeight, PrepFooterHeight, prep);
            float aspect = Mathf.Max(0.001f, sceneCamera.aspect);
            float playableWidth = (1f - left - right) * aspect;
            float playableHeight = 1f - bottom - HeaderHeight;
            float worldLeft = NinequeenCampView.LeftEdge;
            float worldRight = config.fieldWidth;
            float worldWidth = worldRight - worldLeft;
            float paddedWidth = worldWidth + 2f * HorizontalPadding;
            float worldBottom = config.yMin - FootPadding;
            float worldTop = config.yMax + HeadPadding;
            float heightForWidth = paddedWidth / playableWidth;
            float heightForDepth = (worldTop - worldBottom) / playableHeight;
            float fitHeight = Mathf.Max(heightForWidth, heightForDepth);
            if (acceptsInput && wheel != 0f)
            {
                // A wider camp increases the default fit height; keep the princess close-up
                // independent of that overview size and of the window's aspect ratio.
                float minimumZoom = Mathf.Min(MinimumZoomScale, MaximumCloseupViewHeight / fitHeight);
                float nextZoom = Mathf.Clamp(targetZoom * Mathf.Pow(ZoomPerScroll, wheel), minimumZoom, MaximumZoomScale);
                if (nextZoom != targetZoom)
                {
                    Vector3 cursor = sceneCamera.ScreenToViewportPoint(pointer);
                    var offset = new Vector2((cursor.x - (1f + left - right) * 0.5f) * aspect,
                        cursor.y - (1f + bottom - HeaderHeight) * 0.5f);
                    // Keep the point under the cursor steady as the view and HUD framing scale together.
                    targetPan = pan + offset * (fitHeight * (zoom - nextZoom));
                    targetZoom = nextZoom;
                }
            }

            if (!acceptsInput || !middleHeld) draggingCamera = false;
            else if (!previousMiddleHeld) draggingCamera = true;
            else if (draggingCamera)
            {
                float worldPerPixel = 2f * sceneCamera.orthographicSize / Mathf.Max(1f, sceneCamera.pixelHeight);
                targetPan -= (pointer - previousPointer) * worldPerPixel;
            }
            previousMiddleHeld = middleHeld;
            previousPointer = pointer;

            float smoothing = 1f - Mathf.Exp(-CameraResponse * Time.unscaledDeltaTime);
            zoom = Mathf.Lerp(zoom, targetZoom, smoothing);
            float height = fitHeight * zoom;

            targetPan = ClampPan(targetPan, fitHeight * targetZoom);
            pan = ClampPan(Vector2.Lerp(pan, targetPan, smoothing), height);
            sceneCamera.orthographicSize = height * 0.5f;
            // Center the full padded battlefield inside the clear region between the HUD panels.
            float x = (worldLeft + worldRight - (left - right) * height * aspect) * 0.5f + pan.x;
            float y = (worldTop + worldBottom - (bottom - HeaderHeight) * height) * 0.5f + pan.y;
            sceneCamera.transform.position = new Vector3(x, y, -12f);

            Vector2 ClampPan(Vector2 position, float viewHeight)
            {
                // Allow portraits near the left or right edge to be centered at close range.
                float maxX = Mathf.Max(worldWidth * 0.2f, (paddedWidth - playableWidth * viewHeight * 0.5f) * 0.5f);
                float maxY = Mathf.Max(BattleCompiler.RowBandWidth(config), (worldTop - worldBottom - playableHeight * viewHeight) * 0.5f);
                return new Vector2(Mathf.Clamp(position.x, -maxX, maxX), Mathf.Clamp(position.y, -maxY, maxY));
            }
        }

        private void DrawLand(Battlefield2DConfig config)
        {
            Vector3 center = sceneCamera.transform.position;
            float halfWidth = sceneCamera.orthographicSize * sceneCamera.aspect + 0.2f;
            float bottom = center.y - sceneCamera.orthographicSize - 0.25f;
            float top = center.y + sceneCamera.orthographicSize + 0.25f;

            AddRect(center.x, config.yMax, top, 7f, 2f * halfWidth, Horizon);
            AddRect(center.x, config.yMax - 0.04f, config.yMax + 0.52f, 6f, 2f * halfWidth, Masonry);
            AddRect(center.x, bottom, config.yMin, 6f, 2f * halfWidth, Apron);
            // The walkable band matches the rules' Y range directly in world coordinates.
            AddRect(center.x, config.yMin, config.yMax, 6f, 2f * halfWidth, Ground);
            AddRect(center.x, config.yMin - 0.04f, config.yMin + 0.035f, 5f, 2f * halfWidth, GroundLine);
            AddRect(center.x, config.yMax - 0.025f, config.yMax + 0.025f, 5f, 2f * halfWidth, GroundLine);

            float battlementStep = Mathf.Max(0.5f, config.fieldWidth / 9f);
            int firstBattlement = Mathf.FloorToInt((center.x - halfWidth) / battlementStep);
            int lastBattlement = Mathf.CeilToInt((center.x + halfWidth) / battlementStep);
            for (int i = firstBattlement; i <= lastBattlement; i++)
            {
                float x = i * battlementStep;
                float y = config.yMax + 0.52f;
                AddRect(x, y, y + (i % 3 == 0 ? 0.38f : 0.13f), 5.8f, 0.49f, Masonry);
            }
            DrawRowBands(config);
            Submit(army: false);
        }

        private void DrawRowBands(Battlefield2DConfig config)
        {
            float bandWidth = BattleCompiler.RowBandWidth(config);
            float firstEdge = -bandWidth * BattleGrid.MaxSize * 0.5f;
            float leftEdge = Mathf.Min(NinequeenCampView.LeftEdge, sceneCamera.transform.position.x - sceneCamera.orthographicSize * sceneCamera.aspect - .2f);
            float rightEdge = sceneCamera.transform.position.x + sceneCamera.orthographicSize * sceneCamera.aspect + .2f;
            float centerX = (leftEdge + rightEdge) * .5f;
            float laneWidth = rightEdge - leftEdge;
            // Include the unused outer bands in preparation so the terrain stays fixed as the board expands.
            for (int row = 0; row < BattleGrid.MaxSize; row++)
            {
                float edge = firstEdge + row * bandWidth;
                Color tint = (row % 2 == 0) ? GroundBandLight : GroundBandDark;
                AddRect(centerX, edge, edge + bandWidth, 5.6f, laneWidth, tint);
                if (row > 0)
                    AddRect(centerX, edge - 0.012f, edge + 0.012f, 5.2f, laneWidth, GroundLine);
            }
        }

        private void AddRect(float x, float bottom, float top, float z, float width, Color tint)
        {
            if (top <= bottom) return;
            AddQuad(x, (bottom + top) * 0.5f, z, width, top - bottom, tint, FlatVisual, false);
        }

        private void AddSoldier(BattleViewState view, EntityFrame frame, float z, GridPos? highlighted, float formationScale)
        {
            bool enemy = (frame.Flags & EntityFrameFlags.Enemy) != 0;
            bool selected = !enemy && highlighted.HasValue &&
                (frame.Flags & EntityFrameFlags.HasSource) != 0 &&
                highlighted.Value.X == frame.SourceX && highlighted.Value.Y == frame.SourceY;
            string cardId = view.GetCardId(frame.CardIndex);
            if (DrawTexturedSoldier(cardId, frame, z, selected, formationScale)) return;
            bool golden = (frame.Flags & EntityFrameFlags.GoldenPrincess) != 0;
            Shape shape = golden ? Shape.Princess : ShapeOf(cardId);
            float visualScale = frame.VisualScale > 0f ? frame.VisualScale : 1f;
            float width = (golden ? 1.65f : shape == Shape.Shield ? 0.62f : 0.5f) * visualScale * formationScale;
            float height = (golden ? 2.03f : shape == Shape.Triangle ? 0.54f : 0.5f) * visualScale * formationScale;
            if (golden) LastRenderedGoldenPrincesses++;
            if (cardId == "colossus" || cardId == "void_queen")
            {
                width *= 1.26f;
                height *= 1.23f;
            }

            float facing = frame.Facing < 0f ? -1f : 1f;
            float ripple = Mathf.Sin(9f * presentationTime + frame.Id * 0.61f);
            float bounce = (frame.Flags & EntityFrameFlags.Moving) != 0 ? Mathf.Abs(ripple) * 0.045f : 0f;
            float lunge = (frame.Flags & EntityFrameFlags.Attacking) != 0 ? Mathf.Max(0f, ripple) * facing * 0.09f : 0f;
            float hit = HurtFlash(frame.Id);
            Color tint = Color.Lerp(enemy ? enemyTint : friendlyTint, Color.white, hit * 0.9f);
            if (golden) tint = Color.Lerp(new Color32(255, 213, 83, 255), Color.white, hit);
            if (selected) tint = Color.Lerp(tint, new Color32(255, 239, 169, 255), 0.6f);
            AddQuad(frame.X + lunge, frame.Y + height * 0.29f + bounce, z, width * facing, height,
                tint, new Vector4((float)shape, selected ? 1f : 0f, 0f, 0f), true);
        }

        private static Shape ShapeOf(string cardId)
        {
            switch (cardId)
            {
                case "ash_squire":
                case "spell_armor":
                case "gold_mercenary":
                case "gold_club_oni":
                case "mithril_golem":
                case "colossus":
                    return Shape.Shield;
                case "ghost_crossbow":
                case "alms_shikigami":
                case "djinn_attendant":
                case "deadeye":
                case "alley_thief":
                    return Shape.Diamond;
                case "star_mage":
                case "curse_gold_miko":
                case "tower_archmage":
                case "resonance_priest":
                    return Shape.Triangle;
                default:
                    return Shape.Sword;
            }
        }

        private void AddQuad(float x, float y, float z, float width, float height, Color tint, Vector4 visual, bool army)
        {
            matrices[batchCount] = Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.identity, new Vector3(width, height, 1f));
            tints[batchCount] = (Vector4)tint;
            visuals[batchCount] = visual;
            batchCount++;
            if (batchCount == BatchSize) Submit(army);
        }

        private void Submit(bool army)
        {
            if (batchCount == 0) return;
            batchProperties.SetVectorArray(TintProperty, tints);
            batchProperties.SetVectorArray(VisualProperty, visuals);
            SubmitInstances(instanceMaterial, batchProperties, matrices, batchCount, army);
            batchCount = 0;
        }

        private void SubmitInstances(Material material, MaterialPropertyBlock properties, Matrix4x4[] transforms, int count, bool army)
        {
            var parameters = new RenderParams(material)
            {
                camera = sceneCamera,
                matProps = properties,
                worldBounds = new Bounds(new Vector3(sceneCamera.transform.position.x, sceneCamera.transform.position.y, 1f),
                    new Vector3(sceneCamera.orthographicSize * sceneCamera.aspect * 2f + 4f, sceneCamera.orthographicSize * 2f + 4f, 30f)),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off
            };
            Graphics.RenderMeshInstanced(parameters, quad, 0, transforms, count);
            LastWorldSubmissions++;
            if (army) LastDrawSubmissions++;
        }

        private static Mesh CreateQuad()
        {
            var mesh = new Mesh { name = "Ninequeen geometric quad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f)
            };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.UploadMeshData(true);
            return mesh;
        }

        private void OnDestroy()
        {
            effects?.Dispose();
            DisposeCampArt();
            DisposeArt();
            DisposePrincess();
            if (quad != null) Destroy(quad);
            if (instanceMaterial != null) Destroy(instanceMaterial);
        }

        private sealed class FarToNearComparer : IComparer<EntityFrame>
        {
            public int Compare(EntityFrame a, EntityFrame b)
            {
                int depth = b.Y.CompareTo(a.Y);
                return depth != 0 ? depth : a.Id.CompareTo(b.Id);
            }
        }
    }
}
