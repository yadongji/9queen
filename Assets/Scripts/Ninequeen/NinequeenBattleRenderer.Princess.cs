using Ninequeen.Battle;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ninequeen.UnityView
{
    public enum PrincessPose { None, Hold, Advance, Attack, Retreat, Defeated }

    public sealed partial class NinequeenBattleRenderer
    {
        private const float PrincessAttackDuration = 0.2f;
        private const float PrincessCanvasSize = 2.26f;
        private const float PrincessHealthDepth = -1.8f;

        private SortingGroup princessSorting;
        private MeshRenderer princessBody;
        private MeshRenderer princessGround;
        private MeshRenderer princessHealth;
        private Material princessOverlayMaterial;
        private Material princessArtMaterial;
        private MaterialPropertyBlock princessBodyProperties;
        private MaterialPropertyBlock princessOverlayProperties;
        private PrincessVisualRegistryBinding princessArt;
        private Texture2D currentPrincessTexture;
        private Vector2 princessPivot;
        private bool princessAttackPending;
        private float princessAttackUntil;

        public PrincessPose LastPrincessPose { get; private set; }
        public float LastPrincessFacing { get; private set; }
        public float LastPrincessHealthFraction { get; private set; }
        public Vector3 LastPrincessGroundAnchor { get; private set; }
        public Vector3 LastPrincessHealthAnchor { get; private set; }
        public bool LastPrincessUsesTexture { get; private set; }
        public bool LastPrincessFloating { get; private set; }

        private void InitializePrincess(Material overlayTemplate)
        {
            princessArt = GetComponent<PrincessVisualRegistryBinding>();
            if (princessArt != null && princessArt.MaterialTemplate != null)
            {
                princessArtMaterial = new Material(princessArt.MaterialTemplate) { enableInstancing = false };
                princessPivot = princessArt.Pivot;
            }
            princessOverlayMaterial = new Material(overlayTemplate) { enableInstancing = false };
            princessBodyProperties = new MaterialPropertyBlock();
            princessOverlayProperties = new MaterialPropertyBlock();

            var root = new GameObject("Princess", typeof(SortingGroup));
            root.SetActive(false);
            root.transform.SetParent(transform, false);
            princessSorting = root.GetComponent<SortingGroup>();
            princessBody = CreatePrincessQuad("Body");
            princessGround = CreatePrincessQuad("Ground ring and command arrow");
            princessHealth = CreatePrincessQuad("Health bar");
        }

        private MeshRenderer CreatePrincessQuad(string name)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(princessSorting.transform, false);
            part.GetComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = princessOverlayMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }

        private static int PrincessInsertionRank(EntityFrame[] frames, int count, EntityFrame princess)
        {
            int first = 0;
            while (first < count)
            {
                int middle = first + (count - first) / 2;
                if (DepthComparer.Compare(frames[middle], princess) < 0) first = middle + 1;
                else count = middle;
            }
            return first;
        }

        private void ObservePrincessEvent(BattleEvent battleEvent)
        {
            if (battleEvent.IsPrincess && !battleEvent.IsEnemy &&
                (battleEvent.Kind == "Attack" || battleEvent.Kind == "GoldSweep" || battleEvent.Kind == "TowerSpellCast"))
                princessAttackPending = true;
        }

        private void ResetPrincessAnimation()
        {
            princessAttackPending = false;
            princessAttackUntil = 0f;
        }

        private PrincessPose ResolvePrincessPose(EntityFrame frame, bool inBattle, PrincessCommand command)
        {
            if (frame.Hp <= 0) return PrincessPose.Defeated;
            if (presentationTime < princessAttackUntil) return PrincessPose.Attack;
            if (inBattle && (frame.Flags & EntityFrameFlags.Moving) != 0)
            {
                bool retreating = (frame.Flags & EntityFrameFlags.Retreating) != 0;
                if (command == PrincessCommand.Retreat && retreating) return PrincessPose.Retreat;
                if (command == PrincessCommand.Advance && !retreating) return PrincessPose.Advance;
            }
            return PrincessPose.Hold;
        }

        private Texture2D PrincessTexture(PrincessPose pose)
        {
            if (princessArtMaterial == null) return null;
            switch (pose)
            {
                case PrincessPose.Advance: return princessArt.Advance;
                case PrincessPose.Attack: return princessArt.Attack;
                case PrincessPose.Retreat: return princessArt.Retreat;
                case PrincessPose.Defeated: return princessArt.Defeated;
                default: return princessArt.Hold;
            }
        }

        private void UpdatePrincess(EntityFrame? visibleFrame, float depth, BattlePhase phase, PrincessCommand command, bool floating)
        {
            GameObject root = princessSorting.gameObject;
            if (!visibleFrame.HasValue)
            {
                if (root.activeSelf) root.SetActive(false);
                LastPrincessPose = PrincessPose.None;
                LastPrincessFacing = 0f;
                LastPrincessHealthFraction = 0f;
                LastPrincessGroundAnchor = default;
                LastPrincessHealthAnchor = default;
                LastPrincessUsesTexture = false;
                LastPrincessFloating = false;
                return;
            }

            if (princessAttackPending)
            {
                princessAttackUntil = presentationTime + PrincessAttackDuration;
                princessAttackPending = false;
            }

            EntityFrame frame = visibleFrame.Value;
            bool inBattle = phase == BattlePhase.Battle;
            PrincessPose pose = ResolvePrincessPose(frame, inBattle, command);
            float facing = frame.Facing < 0f ? -1f : 1f;
            float breath = pose == PrincessPose.Hold ? Mathf.Sin(presentationTime * 3.0f) * 0.014f : 0f;
            float bob = pose == PrincessPose.Advance || pose == PrincessPose.Retreat
                ? Mathf.Abs(Mathf.Sin(presentationTime * 13f)) * 0.045f : 0f;
            if (floating && pose != PrincessPose.Defeated) bob += .22f + Mathf.Sin(presentationTime * 2.6f) * .055f;
            float hp = frame.MaxHp > 0 ? Mathf.Clamp01(frame.Hp / (float)frame.MaxHp) : 0f;
            float arrow = !inBattle || pose == PrincessPose.Defeated ? 0f
                : command == PrincessCommand.Advance ? 1f : command == PrincessCommand.Retreat ? -1f : 0f;

            if (!root.activeSelf) root.SetActive(true);
            princessSorting.transform.SetPositionAndRotation(new Vector3(frame.X, frame.Y, depth), Quaternion.identity);
            princessSorting.sortingOrder = -(int)(frame.Y * 100f);

            bool textured = DrawPrincessBody(pose, facing, breath, bob, floating);
            Vector2 healthOffset = PrincessHealthOffset(pose, textured);
            if (floating && pose != PrincessPose.Defeated) healthOffset.y = 2.2f;
            princessGround.transform.localPosition = new Vector3(0f, 0f, 0.0004f);
            princessGround.transform.localScale = new Vector3(1.98f, 0.49f, 1f);
            princessOverlayProperties.SetColor(TintProperty, friendlyTint);
            princessOverlayProperties.SetVector(VisualProperty, new Vector4((float)Shape.PrincessGround,
                frame.Shield > 0 ? 1f : 0f, 0f, arrow));
            princessGround.SetPropertyBlock(princessOverlayProperties);

            princessHealth.transform.localPosition = new Vector3(healthOffset.x * (1f - breath * 0.6f) * facing,
                healthOffset.y * (1f + breath) + bob, PrincessHealthDepth - depth);
            princessHealth.transform.localScale = new Vector3(1.30f, 0.14f, 1f);
            princessOverlayProperties.SetVector(VisualProperty, new Vector4((float)Shape.PrincessHealth, 0f, hp, 0f));
            princessHealth.SetPropertyBlock(princessOverlayProperties);

            LastPrincessPose = pose;
            LastPrincessFacing = facing;
            LastPrincessHealthFraction = hp;
            LastPrincessGroundAnchor = princessGround.transform.position;
            LastPrincessHealthAnchor = princessHealth.transform.position;
            LastPrincessUsesTexture = textured;
            LastPrincessFloating = floating;
        }

        private static Vector2 PrincessHealthOffset(PrincessPose pose, bool textured)
        {
            if (!textured) return new Vector2(0.10f, pose == PrincessPose.Defeated ? 0.65f : 1.52f);
            // Keep the bar above the painted head and clear of the attack arc and defeat wisps.
            switch (pose)
            {
                case PrincessPose.Advance: return new Vector2(0.32f, 1.49f);
                case PrincessPose.Attack: return new Vector2(0.14f, 1.64f);
                case PrincessPose.Retreat: return new Vector2(0.11f, 1.50f);
                case PrincessPose.Defeated: return new Vector2(0.04f, 1.47f);
                default: return new Vector2(0.02f, 1.57f);
            }
        }

        private bool DrawPrincessBody(PrincessPose pose, float facing, float breath, float bob, bool floating)
        {
            Texture2D texture = floating ? null : PrincessTexture(pose);
            if (currentPrincessTexture != texture)
            {
                currentPrincessTexture = texture;
                princessBody.sharedMaterial = texture != null ? princessArtMaterial : princessOverlayMaterial;
                princessBodyProperties.Clear();
                if (texture != null)
                {
                    princessBodyProperties.SetTexture(MainTexture, texture);
                    princessBodyProperties.SetColor(TintProperty, Color.white);
                    princessBodyProperties.SetVector(VisualProperty, Vector4.zero);
                    princessBody.SetPropertyBlock(princessBodyProperties);
                }
            }

            Transform body = princessBody.transform;
            if (texture != null)
            {
                float width = PrincessCanvasSize * (1f - breath * 0.6f) * facing;
                float height = PrincessCanvasSize * (1f + breath);
                body.localPosition = new Vector3((0.5f - princessPivot.x) * width, (0.5f - princessPivot.y) * height + bob, 0f);
                body.localScale = new Vector3(width, height, 1f);
                return true;
            }

            float fallbackHeight = pose == PrincessPose.Defeated ? 0.65f : 2.03f;
            fallbackHeight *= 1f + breath;
            body.localPosition = new Vector3(0f, fallbackHeight * (floating ? .5f : .26f) + bob, 0f);
            body.localScale = new Vector3(1.65f * (1f - breath * 0.6f) * facing, fallbackHeight, 1f);
            princessBodyProperties.SetColor(TintProperty, friendlyTint);
            princessBodyProperties.SetVector(VisualProperty, new Vector4((float)(floating ? Shape.Diamond : Shape.Princess),
                pose == PrincessPose.Attack ? 1f : 0f, 0f, 0f));
            princessBody.SetPropertyBlock(princessBodyProperties);
            return false;
        }

        private void DisposePrincess()
        {
            if (princessSorting != null) Destroy(princessSorting.gameObject);
            if (princessOverlayMaterial != null) Destroy(princessOverlayMaterial);
            if (princessArtMaterial != null) Destroy(princessArtMaterial);
        }
    }
}
