using System;
using System.Globalization;
using Ninequeen.Battle;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ninequeen.UnityView
{
    internal sealed class NinequeenEffects : IDisposable
    {
        private enum EffectKind { Bolt, Heal, Chain, Shock, Fire, GoldSweep, Stun, BuyLife, Impact, Frost, Shield, Haste, Empower, Titan }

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

        private struct TexturedBolt
        {
            public Vector3 From;
            public Vector3 Travel;
            public float ArcHeight;
            public float Started;
            public float Duration;
            public bool TowerDrop;
            public float ImpactY;
        }

        private const float EffectDepth = -1.85f;
        private const float GoldDuration = 0.66f;
        private const int RingSegments = 24;
        private const int BoltBatchSize = 256;
        private const float BoltLength = 0.82f;
        private const float BoltDepth = EffectDepth - 0.05f;
        private const float TowerDropDuration = .12f;
        private const float TowerHeadHeight = .5f;
        private const float TowerDropHeight = 1.1f;
        private static readonly int TintProperty = Shader.PropertyToID("_InstanceTint");
        private static readonly int VisualProperty = Shader.PropertyToID("_InstanceVisual");
        private static readonly Color TowerColor = new Color32(253, 204, 110, 255);
        private static readonly Color ChainColor = new Color32(149, 219, 250, 255);
        private static readonly Color FireColor = new Color32(255, 146, 115, 255);
        private static readonly Color ShockColor = new Color32(232, 145, 233, 255);
        private static readonly Color HealColor = new Color32(152, 234, 175, 255);
        private static readonly Color GoldColor = new Color32(255, 225, 123, 255);
        private static readonly Color FrostColor = new Color32(157, 239, 255, 255);
        private static readonly Color ShieldColor = new Color32(160, 170, 255, 255);
        private static readonly string[] GoldLabels = CreateGoldLabels();

        private readonly Material lineMaterial;
        private readonly LineEffect[] lines = new LineEffect[28];
        private readonly GoldEffect[] gold = new GoldEffect[16];
        private readonly Vector3[] boltPoints = new Vector3[4];
        private readonly Vector3[] chainPoints = new Vector3[7];
        private readonly Vector3[] ringPoints = new Vector3[RingSegments + 1];
        private readonly Vector2[] ringUnit = new Vector2[RingSegments + 1];
        private readonly Camera boltCamera;
        private readonly Mesh boltQuad;
        private readonly Material boltMaterial;
        private readonly Vector3 boltScale;
        private readonly TexturedBolt[] texturedBolts;
        private readonly Matrix4x4[] boltMatrices;
        private int boltCursor;
        private int activeBolts;
        private int lineCursor;
        private int goldCursor;

        public int LastDrawnBolts { get; private set; }
        public int LastDrawnTowerBolts { get; private set; }
        public int LastDrawnLocalImpacts { get; private set; }
        public int LastDrawnHealingImpacts { get; private set; }
        public int LastDrawnTowerFactionEffects { get; private set; }

        public NinequeenEffects(Transform parent, Camera camera = null, Mesh quad = null, UnitVisualRegistry registry = null)
        {
            if (camera != null && quad != null && registry != null && registry.BoltTexture != null &&
                registry.MaterialTemplate != null && SystemInfo.supportsInstancing)
            {
                Texture2D texture = registry.BoltTexture;
                boltCamera = camera;
                boltQuad = quad;
                boltMaterial = new Material(registry.MaterialTemplate)
                {
                    name = "Ninequeen crossbow projectiles",
                    enableInstancing = true,
                    mainTexture = texture
                };
                boltMaterial.SetColor(TintProperty, Color.white);
                boltMaterial.SetVector(VisualProperty, Vector4.zero);
                boltScale = new Vector3(BoltLength, BoltLength * texture.height / texture.width, 1f);
                texturedBolts = new TexturedBolt[1024];
                boltMatrices = new Matrix4x4[BoltBatchSize];
            }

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
                case "Attack" when battleEvent.CardId == "ghost_crossbow" && !battleEvent.IsEnemy:
                    if (boltMaterial != null) LaunchTexturedBolt(battleEvent, now);
                    else SpawnLine(EffectKind.Bolt, battleEvent, now, 0.26f);
                    break;
                case "Attack" when battleEvent.CardId == "tower_princess" || battleEvent.CardId == "tower_archmage" || battleEvent.CardId == "djinn_attendant":
                    SpawnLine(EffectKind.Chain, battleEvent, now, .12f);
                    break;
                case "OffscreenTowerFired":
                    if (battleEvent.CardId == "titan_thunder_tower")
                    {
                        SpawnLine(EffectKind.Titan, battleEvent, now, .18f);
                        SpawnLine(EffectKind.Impact, battleEvent, now, .16f);
                    }
                    else if (battleEvent.CardId == "wraith_beacon" && boltMaterial != null)
                        LaunchTowerDrop(battleEvent, now);
                    else if (battleEvent.CardId == "daikokuten_bell")
                        SpawnLine(EffectKind.Shock, battleEvent, now, .16f);
                    else
                        SpawnLine(EffectKind.Impact, battleEvent, now, .12f);
                    break;
                case "OffscreenTowerHealed":
                    SpawnLine(EffectKind.Heal, battleEvent, now, .14f);
                    break;
                case "ChainLightning":
                case "PiercingShot":
                    SpawnLine(EffectKind.Chain, battleEvent, now, 0.16f);
                    break;
                case "TowerSpellCast":
                    EffectKind spellKind = battleEvent.CardId == "temp_frost_ring" ? EffectKind.Frost :
                        battleEvent.CardId == "temp_arcane_shield" ? EffectKind.Shield :
                        battleEvent.CardId == "temp_mana_surge" ? EffectKind.Empower : EffectKind.Chain;
                    SpawnLine(spellKind, battleEvent, now, .28f);
                    break;
                case "UnitSlowed":
                    SpawnLine(EffectKind.Frost, battleEvent, now, .24f);
                    break;
                case "UnitShielded":
                    SpawnLine(EffectKind.Shield, battleEvent, now, .36f);
                    break;
                case "UnitHasted":
                    SpawnLine(EffectKind.Haste, battleEvent, now, .30f);
                    break;
                case "UnitEmpowered":
                    SpawnLine(EffectKind.Empower, battleEvent, now, .30f);
                    break;
                case "KillExplosion":
                    SpawnLine(EffectKind.Shock, battleEvent, now, 0.26f);
                    break;
                case "WaveModifierTriggered":
                    SpawnLine(EffectKind.Fire, battleEvent, now, 0.35f);
                    break;
                case "GoldSweep":
                    SpawnLine(EffectKind.GoldSweep, battleEvent, now, .30f);
                    break;
                case "UnitStunned":
                    SpawnLine(EffectKind.Stun, battleEvent, now, Mathf.Clamp(battleEvent.Amount / 1000f, .1f, 1.5f));
                    break;
                case "BuyLifeMarked":
                    SpawnLine(EffectKind.BuyLife, battleEvent, now, .48f);
                    break;
                case "MarkedDeathExplosion":
                    SpawnLine(EffectKind.Shock, battleEvent, now, .30f);
                    break;
                case "GoldEarned":
                    SpawnGold(battleEvent, now);
                    break;
            }
        }

        private void LaunchTexturedBolt(in BattleEvent battleEvent, float now)
        {
            var start = new Vector3(battleEvent.SourceX, battleEvent.SourceY + 0.29f, BoltDepth);
            var end = new Vector3(battleEvent.X, battleEvent.Y + 0.40f, BoltDepth);
            Vector3 direction = end - start;
            float distance = direction.magnitude;
            if (distance <= 0.001f)
            {
                direction = new Vector3(battleEvent.Facing < 0f ? -1f : 1f, 0f, 0f);
                distance = 0.10f;
                end = start + direction * distance;
            }
            else
                direction /= distance;
            start += direction * Mathf.Min(0.22f, distance * 0.22f);

            ref TexturedBolt bolt = ref texturedBolts[boltCursor];
            if (bolt.Duration <= 0f) activeBolts++;
            bolt = new TexturedBolt
            {
                From = start,
                Travel = end - start,
                ArcHeight = Mathf.Min(0.85f, distance * 0.25f),
                Started = now,
                Duration = Mathf.Clamp(distance / 11f, 0.11f, 0.35f)
            };
            if (++boltCursor == texturedBolts.Length) boltCursor = 0;
        }

        private void LaunchTowerDrop(in BattleEvent battleEvent, float now)
        {
            // Logic has already applied the hit. The visual is a short local fall over the
            // target, independent of the distance from the offscreen camp tower.
            ref TexturedBolt bolt = ref texturedBolts[boltCursor];
            if (bolt.Duration <= 0f) activeBolts++;
            float targetScale = battleEvent.VisualScale > 0f ? battleEvent.VisualScale : 1f;
            float impactY = battleEvent.Y + TowerHeadHeight * targetScale;
            bolt = new TexturedBolt
            {
                From = new Vector3(battleEvent.X, impactY + BoltLength * .5f + TowerDropHeight, BoltDepth),
                Travel = Vector3.down * TowerDropHeight,
                Started = now,
                Duration = TowerDropDuration,
                TowerDrop = true,
                ImpactY = impactY
            };
            if (++boltCursor == texturedBolts.Length) boltCursor = 0;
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
            if (kind == EffectKind.Stun) { effect.RadiusX = .28f; effect.RadiusY = .11f; effect.To.y += .7f; }
            if (kind == EffectKind.BuyLife) { effect.RadiusX = .22f; effect.RadiusY = .32f; effect.To.y += .4f; }
            if (kind == EffectKind.Shield) { effect.RadiusX = .45f; effect.RadiusY = .68f; effect.To.y += .5f; }
            if (kind == EffectKind.Haste || kind == EffectKind.Empower) { effect.RadiusX = .4f; effect.RadiusY = .2f; }
            if (kind == EffectKind.Frost && battleEvent.Kind == "UnitSlowed") { effect.RadiusX = .3f; effect.RadiusY = .12f; }
            if (kind == EffectKind.Titan)
            {
                float targetScale = battleEvent.VisualScale > 0f ? battleEvent.VisualScale : 1f;
                effect.To.y = battleEvent.Y + .5f * targetScale;
                effect.From = effect.To + Vector3.up * 4f;
            }
            if (kind == EffectKind.Impact || kind == EffectKind.Heal)
            {
                float targetScale = battleEvent.VisualScale > 0f ? battleEvent.VisualScale : 1f;
                effect.From = effect.To;
                effect.To.y += TowerHeadHeight * targetScale;
                effect.RadiusX = kind == EffectKind.Heal ? .32f : .25f;
                effect.RadiusY = kind == EffectKind.Heal ? .18f : .12f;
            }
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

        public int Refresh(float now)
        {
            LastDrawnLocalImpacts = 0;
            LastDrawnHealingImpacts = 0;
            LastDrawnTowerFactionEffects = 0;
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
                if (effect.Kind == EffectKind.Impact) LastDrawnLocalImpacts++;
                if (effect.Kind == EffectKind.Heal) LastDrawnHealingImpacts++;
                if (effect.Kind == EffectKind.Frost || effect.Kind == EffectKind.Shield || effect.Kind == EffectKind.Haste ||
                    effect.Kind == EffectKind.Empower || effect.Kind == EffectKind.Titan || effect.Kind == EffectKind.Chain)
                    LastDrawnTowerFactionEffects++;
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
            return DrawTexturedBolts(now);
        }

        private int DrawTexturedBolts(float now)
        {
            LastDrawnBolts = 0;
            LastDrawnTowerBolts = 0;
            if (activeBolts == 0 || boltMaterial == null) return 0;
            int batch = 0;
            int submissions = 0;
            Bounds bounds = default;
            foreach (ref TexturedBolt bolt in texturedBolts.AsSpan())
            {
                if (bolt.Duration <= 0f) continue;
                float progress = Mathf.Max(0f, now - bolt.Started) / bolt.Duration;
                if (progress >= 1f)
                {
                    if (bolt.TowerDrop)
                    {
                        var impact = new BattleEvent
                        {
                            X = bolt.From.x + bolt.Travel.x,
                            Y = bolt.ImpactY - TowerHeadHeight
                        };
                        SpawnLine(EffectKind.Impact, impact, now, .12f);
                    }
                    bolt.Duration = 0f;
                    activeBolts--;
                    continue;
                }
                Vector3 center = bolt.From + bolt.Travel * progress;
                center.y += bolt.ArcHeight * progress * (1f - progress);
                // The derivative of the presentation curve supplies the current flight direction.
                Vector3 tangent = bolt.Travel;
                tangent.y += bolt.ArcHeight * (1f - 2f * progress);
                float rotation = Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg;
                Quaternion facing = Quaternion.AngleAxis(rotation, Vector3.forward);
                boltMatrices[batch] = Matrix4x4.TRS(center, facing, boltScale);
                if (batch == 0) bounds = new Bounds(center, Vector3.zero);
                else bounds.Encapsulate(center);
                batch++;
                LastDrawnBolts++;
                if (bolt.TowerDrop) LastDrawnTowerBolts++;
                if (batch != BoltBatchSize) continue;
                SubmitTexturedBolts(batch, bounds);
                submissions++;
                batch = 0;
            }
            if (batch > 0)
            {
                SubmitTexturedBolts(batch, bounds);
                submissions++;
            }
            return submissions;
        }

        private void SubmitTexturedBolts(int count, Bounds bounds)
        {
            bounds.Expand(BoltLength + boltScale.y);
            var parameters = new RenderParams(boltMaterial)
            {
                camera = boltCamera,
                worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off
            };
            Graphics.RenderMeshInstanced(parameters, boltQuad, 0, boltMatrices, count);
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
                case EffectKind.GoldSweep:
                case EffectKind.Stun:
                case EffectKind.BuyLife:
                case EffectKind.Impact:
                case EffectKind.Heal:
                case EffectKind.Frost:
                case EffectKind.Shield:
                case EffectKind.Haste:
                case EffectKind.Empower:
                    float scale = Mathf.Lerp(0.65f, 1.12f, progress);
                    for (int i = 0; i < ringPoints.Length; i++)
                    {
                        Vector2 unit = ringUnit[i];
                        ringPoints[i] = new Vector3(effect.To.x + unit.x * effect.RadiusX * scale,
                            effect.To.y - 0.34f + unit.y * effect.RadiusY * scale, EffectDepth);
                    }
                    points = ringPoints;
                    tint = effect.Kind == EffectKind.Frost ? FrostColor : effect.Kind == EffectKind.Shield ? ShieldColor :
                        effect.Kind == EffectKind.Haste ? HealColor : effect.Kind == EffectKind.Empower ? ShockColor :
                        effect.Kind == EffectKind.Fire ? FireColor : effect.Kind == EffectKind.GoldSweep ? GoldColor :
                        effect.Kind == EffectKind.Stun ? ChainColor : effect.Kind == EffectKind.Heal ? HealColor :
                        effect.Kind == EffectKind.Impact ? TowerColor : ShockColor;
                    width = Mathf.Lerp(0.075f, 0.018f, progress);
                    break;
                case EffectKind.Chain:
                case EffectKind.Titan:
                    Vector3 cross = Vector3.Cross((effect.To - effect.From).normalized, Vector3.forward);
                    for (int i = 0; i < chainPoints.Length; i++)
                    {
                        float segment = i / (float)(chainPoints.Length - 1);
                        float kick = Mathf.Sin(segment * Mathf.PI) * ((i & 1) == 0 ? 0.11f : -0.11f);
                        chainPoints[i] = Vector3.Lerp(effect.From, effect.To, segment) + cross * kick;
                    }
                    points = chainPoints;
                    tint = ChainColor;
                    width = effect.Kind == EffectKind.Titan ? .10f : .046f;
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
            if (texturedBolts != null) Array.Clear(texturedBolts, 0, texturedBolts.Length);
            boltCursor = 0;
            activeBolts = 0;
            LastDrawnBolts = 0;
            LastDrawnTowerBolts = 0;
            LastDrawnLocalImpacts = 0;
            LastDrawnHealingImpacts = 0;
            LastDrawnTowerFactionEffects = 0;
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
            if (boltMaterial != null) UnityEngine.Object.Destroy(boltMaterial);
        }
    }
}
