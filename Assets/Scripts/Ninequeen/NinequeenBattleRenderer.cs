using System;
using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;
using Ninequeen.Battle;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ninequeen.UnityView
{
    public sealed class NinequeenBattleRenderer : MonoBehaviour
    {
        private enum Shape { Flat, Shield, Sword, Diamond, Triangle, Princess }

        // The shader's constant-buffer capacity and this batch size must agree.
        private const int BatchSize = 256;
        private const float PrepPanelWidth = 0.325f;
        private static readonly int TintProperty = Shader.PropertyToID("_InstanceTint");
        private static readonly int VisualProperty = Shader.PropertyToID("_InstanceVisual");
        private static readonly ProfilerMarker DrawMarker = new ProfilerMarker("Ninequeen.WorldDraw");
        private static readonly Color FriendlyFallback = new Color32(162, 137, 228, 255);
        private static readonly Color EnemyFallback = new Color32(235, 116, 97, 255);
        private static readonly Color Horizon = new Color32(39, 59, 77, 255);
        private static readonly Color Masonry = new Color32(52, 75, 89, 255);
        private static readonly Color Ground = new Color32(48, 68, 79, 255);
        private static readonly Color GroundLine = new Color32(62, 85, 98, 255);
        private static readonly Color Apron = new Color32(29, 43, 55, 255);
        private static readonly Vector4 FlatVisual = Vector4.zero;
        private static readonly FarToNearComparer DepthComparer = new FarToNearComparer();

        private readonly Matrix4x4[] matrices = new Matrix4x4[BatchSize];
        private readonly Vector4[] tints = new Vector4[BatchSize];
        private readonly Vector4[] visuals = new Vector4[BatchSize];
        private EntityFrame[] sorted = new EntityFrame[2048];
        private float[] hitUntil = new float[4096];

        private Camera sceneCamera;
        private Mesh quad;
        private MaterialPropertyBlock batchProperties;
        private MaterialPropertyBlock princessProperties;
        private Material instanceMaterial;
        private Material princessMaterial;
        private GameObject princess;
        private MeshRenderer princessRenderer;
        private SortingGroup princessSorting;
        private NinequeenEffects effects;
        private int batchCount;
        private float presentationTime;
        private string friendlyTheme;
        private string enemyTheme;
        private Color friendlyTint = FriendlyFallback;
        private Color enemyTint = EnemyFallback;

        public int LastDrawSubmissions { get; private set; }
        public int LastWorldSubmissions { get; private set; }
        public int LastRenderedSoldiers { get; private set; }
        public double LastCpuSubmitMilliseconds { get; private set; }
        public bool CanRenderInstances => instanceMaterial != null && SystemInfo.supportsInstancing;
        public bool VisualPaused { get; set; }

        public void Initialize(Camera camera)
        {
            if (sceneCamera != null) return;
            if (camera == null) throw new ArgumentNullException(nameof(camera));

            sceneCamera = camera;
            sceneCamera.orthographic = true;
            sceneCamera.clearFlags = CameraClearFlags.SolidColor;
            sceneCamera.backgroundColor = new Color32(24, 39, 57, 255);
            sceneCamera.nearClipPlane = 0.03f;
            sceneCamera.farClipPlane = 75f;
            sceneCamera.transform.rotation = Quaternion.identity;

            Material template = Resources.Load<Material>("NinequeenGreybox");
            if (template == null)
                throw new InvalidOperationException("NinequeenGreybox material is missing.");
            instanceMaterial = new Material(template) { enableInstancing = true };
            princessMaterial = new Material(template) { enableInstancing = false };
            batchProperties = new MaterialPropertyBlock();
            princessProperties = new MaterialPropertyBlock();
            quad = CreateQuad();

            princess = new GameObject("Princess", typeof(SortingGroup), typeof(MeshFilter), typeof(MeshRenderer));
            princess.transform.SetParent(transform, false);
            princessSorting = princess.GetComponent<SortingGroup>();
            princess.GetComponent<MeshFilter>().sharedMesh = quad;
            princessRenderer = princess.GetComponent<MeshRenderer>();
            princessRenderer.sharedMaterial = princessMaterial;
            princessRenderer.shadowCastingMode = ShadowCastingMode.Off;
            princessRenderer.receiveShadows = false;
            princessRenderer.lightProbeUsage = LightProbeUsage.Off;
            princessRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            princess.SetActive(false);

            effects = new NinequeenEffects(transform);
        }

        public void Draw(BattleViewState view, Battlefield2DConfig config, PrincessCommand command,
            GridPos? highlighted, float previewBlend)
        {
            long start = Stopwatch.GetTimestamp();
            using (DrawMarker.Auto())
            {
                LastDrawSubmissions = 0;
                LastWorldSubmissions = 0;
                LastRenderedSoldiers = 0;
                if (sceneCamera == null) return;

                if (!VisualPaused) presentationTime += Time.unscaledDeltaTime;
                ReframeCamera(config, previewBlend);
                RefreshPalette(view.ArmyStrength);

                ReadOnlySpan<EntityFrame> frames = view.EntitySpan;
                if (frames.Length > sorted.Length)
                    Array.Resize(ref sorted, Math.Max(sorted.Length * 2, frames.Length));
                frames.CopyTo(sorted);
                Array.Sort(sorted, 0, frames.Length, DepthComparer);

                bool canRenderInstances = CanRenderInstances;
                if (canRenderInstances) DrawLand(config);
                bool hasPrincess = false;
                float depthStep = 3.2f / Mathf.Max(1, frames.Length);
                for (int i = 0; i < frames.Length; i++)
                {
                    EntityFrame frame = sorted[i];
                    // Depth is monotonic across batches, including the separately submitted princess.
                    float z = 1.6f - i * depthStep;
                    if ((frame.Flags & EntityFrameFlags.Princess) != 0)
                    {
                        DrawPrincess(frame, z, command);
                        hasPrincess = true;
                        continue;
                    }
                    LastRenderedSoldiers++;
                    if (canRenderInstances) AddSoldier(view, frame, z, highlighted);
                }
                if (canRenderInstances) Submit(army: true);
                if (!hasPrincess && princess.activeSelf) princess.SetActive(false);
                effects.Refresh(presentationTime);
            }
            LastCpuSubmitMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        }

        public void Consume(BattleEvent battleEvent)
        {
            if (effects == null) return;
            if (battleEvent.Kind == "DamageDealt" && battleEvent.TargetId >= 0)
            {
                int id = battleEvent.TargetId;
                if (id >= hitUntil.Length) Array.Resize(ref hitUntil, Math.Max(id + 1, hitUntil.Length * 2));
                hitUntil[id] = presentationTime + 0.12f;
            }
            effects.Consume(battleEvent, presentationTime);
        }

        public void ResetEffects()
        {
            Array.Clear(hitUntil, 0, hitUntil.Length);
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

        private void ReframeCamera(Battlefield2DConfig config, float previewBlend)
        {
            float occupied = PrepPanelWidth * Mathf.SmoothStep(0f, 1f, previewBlend);
            float aspect = Mathf.Max(0.4f, sceneCamera.aspect);
            float width = (config.fieldWidth + 2.4f) / (1f - occupied);
            float height = Mathf.Max(config.yMax - config.yMin + 3.75f, width / aspect);
            sceneCamera.orthographicSize = height * 0.5f;
            sceneCamera.transform.position = new Vector3(config.fieldWidth * 0.5f - height * aspect * occupied * 0.5f,
                (config.yMax + config.yMin) * 0.5f + 0.46f, -12f);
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

            for (int i = -2; i <= 11; i++)
            {
                float x = i * config.fieldWidth / 9f;
                float y = config.yMax + 0.52f;
                AddRect(x, y, y + (i % 3 == 0 ? 0.38f : 0.13f), 5.8f, 0.49f, Masonry);
            }
            for (int i = 1; i < 6; i++)
            {
                float y = Mathf.Lerp(config.yMin, config.yMax, i / 6f);
                AddRect(config.fieldWidth * 0.5f, y - 0.008f, y + 0.008f, 5.2f, config.fieldWidth, GroundLine);
            }
            Submit(army: false);
        }

        private void AddRect(float x, float bottom, float top, float z, float width, Color tint)
        {
            if (top <= bottom) return;
            AddQuad(x, (bottom + top) * 0.5f, z, width, top - bottom, tint, FlatVisual, false);
        }

        private void DrawPrincess(EntityFrame frame, float z, PrincessCommand command)
        {
            if (!princess.activeSelf) princess.SetActive(true);
            float facing = frame.Facing < 0f ? -1f : 1f;
            const float width = 1.65f;
            const float height = 2.03f;
            princess.transform.SetPositionAndRotation(new Vector3(frame.X, frame.Y + height * 0.29f, z), Quaternion.identity);
            princess.transform.localScale = new Vector3(width * facing, height, 1f);
            princessSorting.sortingOrder = -(int)(frame.Y * 100f);
            float arrow = command == PrincessCommand.Advance ? 1f : command == PrincessCommand.Retreat ? -1f : 0f;
            float hp = frame.MaxHp > 0 ? frame.Hp / (float)frame.MaxHp : 0f;
            princessProperties.SetColor(TintProperty, friendlyTint);
            princessProperties.SetVector(VisualProperty, new Vector4((float)Shape.Princess, frame.Shield > 0 ? 1f : 0f, hp, arrow * facing));
            princessRenderer.SetPropertyBlock(princessProperties);
        }

        private void AddSoldier(BattleViewState view, EntityFrame frame, float z, GridPos? highlighted)
        {
            bool enemy = (frame.Flags & EntityFrameFlags.Enemy) != 0;
            bool selected = !enemy && highlighted.HasValue &&
                (frame.Flags & EntityFrameFlags.HasSource) != 0 &&
                highlighted.Value.X == frame.SourceX && highlighted.Value.Y == frame.SourceY;
            string cardId = view.GetCardId(frame.CardIndex);
            Shape shape = ShapeOf(cardId);
            float width = shape == Shape.Shield ? 0.77f : 0.61f;
            float height = shape == Shape.Triangle ? 0.89f : 0.78f;
            if (cardId == "colossus" || cardId == "void_queen")
            {
                width *= 1.26f;
                height *= 1.23f;
            }

            float facing = frame.Facing < 0f ? -1f : 1f;
            float ripple = Mathf.Sin(9f * presentationTime + frame.Id * 0.61f);
            float bounce = (frame.Flags & EntityFrameFlags.Moving) != 0 ? Mathf.Abs(ripple) * 0.08f : 0f;
            float lunge = (frame.Flags & EntityFrameFlags.Attacking) != 0 ? Mathf.Max(0f, ripple) * facing * 0.12f : 0f;
            float hit = frame.Id >= 0 && frame.Id < hitUntil.Length ? Mathf.Clamp01((hitUntil[frame.Id] - presentationTime) / 0.12f) : 0f;
            Color tint = Color.Lerp(enemy ? enemyTint : friendlyTint, Color.white, hit * 0.9f);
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
                case "colossus":
                    return Shape.Shield;
                case "ghost_crossbow":
                case "deadeye":
                case "alley_thief":
                    return Shape.Diamond;
                case "star_mage":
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
            var parameters = new RenderParams(instanceMaterial)
            {
                camera = sceneCamera,
                matProps = batchProperties,
                worldBounds = new Bounds(new Vector3(sceneCamera.transform.position.x, sceneCamera.transform.position.y, 1f),
                    new Vector3(sceneCamera.orthographicSize * sceneCamera.aspect * 2f + 4f, sceneCamera.orthographicSize * 2f + 4f, 30f)),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off
            };
            Graphics.RenderMeshInstanced(parameters, quad, 0, matrices, batchCount);
            LastWorldSubmissions++;
            if (army) LastDrawSubmissions++;
            batchCount = 0;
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
            if (quad != null) Destroy(quad);
            if (instanceMaterial != null) Destroy(instanceMaterial);
            if (princessMaterial != null) Destroy(princessMaterial);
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
