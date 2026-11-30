using System;
using System.Globalization;
using Ninequeen.Battle;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ninequeen.UnityView
{
    internal sealed class NinequeenEffects : IDisposable
    {
        private enum EffectKind { Bolt, Heal, Chain, Shock, Fire }

        private struct LineEffect
        {
            public LineRenderer Renderer;
            public EffectKind Kind;
            public Vector3 From;
            public Vector3 To;
            public float RadiusX;
            public float RadiusY;
            public float Started;
            public float Duration;
        }

        private struct GoldEffect
        {
            public TextMesh Label;
            public Vector3 Origin;
            public float Started;
        }

        private const float EffectDepth = -1.85f;
        private const float GoldDuration = 0.66f;
        private const int RingSegments = 24;
        private static readonly Color TowerColor = new Color32(253, 204, 110, 255);
        private static readonly Color ChainColor = new Color32(149, 219, 250, 255);
        private static readonly Color FireColor = new Color32(255, 146, 115, 255);
        private static readonly Color ShockColor = new Color32(232, 145, 233, 255);
        private static readonly Color HealColor = new Color32(152, 234, 175, 255);
        private static readonly Color GoldColor = new Color32(255, 225, 123, 255);
        private static readonly string[] GoldLabels = CreateGoldLabels();

        private readonly Material lineMaterial;
        private readonly LineEffect[] lines = new LineEffect[28];
        private readonly GoldEffect[] gold = new GoldEffect[16];
        private readonly Vector3[] boltPoints = new Vector3[4];
        private readonly Vector3[] chainPoints = new Vector3[7];
        private readonly Vector3[] ringPoints = new Vector3[RingSegments + 1];
        private readonly Vector2[] ringUnit = new Vector2[RingSegments + 1];
        private int lineCursor;
        private int goldCursor;

        public NinequeenEffects(Transform parent)
        {
            lineMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Ninequeen effect lines" };
            for (int i = 0; i < lines.Length; i++)
            {
                var holder = new GameObject("Battle effect", typeof(LineRenderer));
                holder.transform.SetParent(parent, false);
                LineRenderer line = holder.GetComponent<LineRenderer>();
                line.sharedMaterial = lineMaterial;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.alignment = LineAlignment.View;
                line.useWorldSpace = true;
                line.sortingOrder = 750;
                holder.SetActive(false);
                lines[i].Renderer = line;
            }

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            for (int i = 0; i < gold.Length; i++)
            {
                var holder = new GameObject("Gold effect", typeof(TextMesh));
                holder.transform.SetParent(parent, false);
                TextMesh label = holder.GetComponent<TextMesh>();
                label.font = font;
                if (font != null) holder.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                holder.GetComponent<MeshRenderer>().sortingOrder = 760;
                label.fontSize = 36;
                label.characterSize = 0.12f;
                label.anchor = TextAnchor.MiddleCenter;
                label.alignment = TextAlignment.Center;
                label.fontStyle = FontStyle.Bold;
                holder.SetActive(false);
                gold[i].Label = label;
            }

            for (int i = 0; i <= RingSegments; i++)
            {
                float angle = i * (2f * Mathf.PI / RingSegments);
                ringUnit[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
        }

        public void Consume(BattleEvent battleEvent, float now)
        {
            switch (battleEvent.Kind)
            {
                case "OffscreenTowerFired":
                    SpawnLine(EffectKind.Bolt, battleEvent, now, 0.26f);
                    break;
                case "OffscreenTowerHealed":
                    SpawnLine(EffectKind.Heal, battleEvent, now, 0.28f);
                    break;
                case "ChainLightning":
                    SpawnLine(EffectKind.Chain, battleEvent, now, 0.16f);
                    break;
                case "KillExplosion":
                    SpawnLine(EffectKind.Shock, battleEvent, now, 0.26f);
                    break;
                case "WaveModifierTriggered":
                    SpawnLine(EffectKind.Fire, battleEvent, now, 0.35f);
                    break;
                case "GoldEarned":
                    SpawnGold(battleEvent, now);
                    break;
            }
        }

        private void SpawnLine(EffectKind kind, BattleEvent battleEvent, float now, float duration)
        {
            int slot = lineCursor;
            for (int i = 0; i < lines.Length; i++)
            {
                int candidate = (lineCursor + i) % lines.Length;
                ref LineEffect item = ref lines[candidate];
                if (now >= item.Started + item.Duration)
                {
                    slot = candidate;
                    break;
                }
            }
            lineCursor = (slot + 1) % lines.Length;
            ref LineEffect effect = ref lines[slot];
            effect.Kind = kind;
            effect.Started = now;
            effect.Duration = duration;
            effect.From = new Vector3(battleEvent.SourceX, battleEvent.SourceY + 0.34f, EffectDepth);
            effect.To = new Vector3(battleEvent.X, battleEvent.Y + 0.34f, EffectDepth);
            effect.RadiusX = battleEvent.RadiusX > 0f ? battleEvent.RadiusX : 1.05f;
            effect.RadiusY = battleEvent.RadiusY > 0f ? battleEvent.RadiusY : 0.53f;
            if (!effect.Renderer.gameObject.activeSelf) effect.Renderer.gameObject.SetActive(true);
        }

        private void SpawnGold(BattleEvent battleEvent, float now)
        {
            if (battleEvent.Amount <= 0) return;
            ref GoldEffect effect = ref gold[goldCursor];
            goldCursor = (goldCursor + 1) % gold.Length;
            effect.Started = now;
            effect.Origin = new Vector3(battleEvent.X, battleEvent.Y + 0.63f, EffectDepth - 0.1f);
            effect.Label.text = battleEvent.Amount < GoldLabels.Length
                ? GoldLabels[battleEvent.Amount]
                : "+" + battleEvent.Amount.ToString(CultureInfo.InvariantCulture);
            if (!effect.Label.gameObject.activeSelf) effect.Label.gameObject.SetActive(true);
        }

        public void Refresh(float now)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                ref LineEffect effect = ref lines[i];
                if (!effect.Renderer.gameObject.activeSelf) continue;
                float progress = (now - effect.Started) / effect.Duration;
                if (progress >= 1f)
                {
                    effect.Renderer.gameObject.SetActive(false);
                    continue;
                }
                DrawLine(effect, Mathf.Clamp01(progress));
            }
            for (int i = 0; i < gold.Length; i++)
            {
                ref GoldEffect effect = ref gold[i];
                if (!effect.Label.gameObject.activeSelf) continue;
                float progress = (now - effect.Started) / GoldDuration;
                if (progress >= 1f)
                {
                    effect.Label.gameObject.SetActive(false);
                    continue;
                }
                effect.Label.transform.position = effect.Origin + Vector3.up * (0.8f * progress);
                Color color = GoldColor;
                color.a = 1f - Mathf.SmoothStep(0f, 1f, progress);
                effect.Label.color = color;
            }
        }

        private void DrawLine(in LineEffect effect, float progress)
        {
            Vector3[] points;
            Color tint;
            float width;
            switch (effect.Kind)
            {
                case EffectKind.Shock:
                case EffectKind.Fire:
                    float scale = Mathf.Lerp(0.65f, 1.12f, progress);
                    for (int i = 0; i < ringPoints.Length; i++)
                    {
                        Vector2 unit = ringUnit[i];
                        ringPoints[i] = new Vector3(effect.To.x + unit.x * effect.RadiusX * scale,
                            effect.To.y - 0.34f + unit.y * effect.RadiusY * scale, EffectDepth);
                    }
                    points = ringPoints;
                    tint = effect.Kind == EffectKind.Fire ? FireColor : ShockColor;
                    width = Mathf.Lerp(0.075f, 0.018f, progress);
                    break;
                case EffectKind.Chain:
                    Vector3 cross = Vector3.Cross((effect.To - effect.From).normalized, Vector3.forward);
                    for (int i = 0; i < chainPoints.Length; i++)
                    {
                        float segment = i / (float)(chainPoints.Length - 1);
                        float kick = Mathf.Sin(segment * Mathf.PI) * ((i & 1) == 0 ? 0.11f : -0.11f);
                        chainPoints[i] = Vector3.Lerp(effect.From, effect.To, segment) + cross * kick;
                    }
                    points = chainPoints;
                    tint = ChainColor;
                    width = 0.046f;
                    break;
                default:
                    for (int i = 0; i < boltPoints.Length; i++)
                    {
                        float segment = Mathf.Clamp01(progress - (boltPoints.Length - i - 1) * 0.046f);
                        Vector3 point = Vector3.Lerp(effect.From, effect.To, segment);
                        point.y += 1.35f * segment * (1f - segment);
                        boltPoints[i] = point;
                    }
                    points = boltPoints;
                    tint = effect.Kind == EffectKind.Heal ? HealColor : TowerColor;
                    width = 0.067f;
                    break;
            }
            tint.a = 1f - Mathf.SmoothStep(0f, 1f, progress);
            LineRenderer renderer = effect.Renderer;
            renderer.startColor = tint;
            renderer.endColor = tint;
            renderer.widthMultiplier = width;
            renderer.positionCount = points.Length;
            renderer.SetPositions(points);
        }

        public void Reset()
        {
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i].Renderer.gameObject.SetActive(false);
                lines[i].Started = 0f;
                lines[i].Duration = 0f;
            }
            for (int i = 0; i < gold.Length; i++) gold[i].Label.gameObject.SetActive(false);
            lineCursor = 0;
            goldCursor = 0;
        }

        private static string[] CreateGoldLabels()
        {
            var labels = new string[256];
            for (int i = 0; i < labels.Length; i++) labels[i] = "+" + i.ToString(CultureInfo.InvariantCulture);
            return labels;
        }

        public void Dispose()
        {
            if (lineMaterial != null) UnityEngine.Object.Destroy(lineMaterial);
        }
    }
}
