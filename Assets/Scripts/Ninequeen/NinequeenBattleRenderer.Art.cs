using System;
using System.Collections.Generic;
using Ninequeen.Battle;
using UnityEngine;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenBattleRenderer
    {
        private const float AttackDuration = 0.15f;
        private const float HurtDuration = 0.12f;
        private const float DefeatedDuration = 1.5f;
        private const float FootUv = 2f / 256f;
        private static readonly int MainTexture = Shader.PropertyToID("_MainTex");
        private static readonly int FactionVariantProperty = Shader.PropertyToID("_FactionVariant");

        private enum UnitPose { Hold, Run, Attack }

        private sealed class TextureBatch
        {
            public readonly Matrix4x4[] Matrices = new Matrix4x4[BatchSize];
            public readonly Vector4[] Tints = new Vector4[BatchSize];
            public readonly Vector4[] Visuals = new Vector4[BatchSize];
            public readonly float[] FactionVariants = new float[BatchSize];
            public readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            public readonly Material Material;
            public readonly float Aspect;
            public int Count;
            public bool IncludesSoldiers;
            public bool IncludesDefaultVariant;
            public bool IncludesRebelVariant;

            public TextureBatch(Texture2D texture, Material template)
            {
                Material = new Material(template) { enableInstancing = true };
                Material.SetTexture(MainTexture, texture);
                Aspect = texture.width / (float)texture.height;
            }
        }

        private struct UnitArt
        {
            public TextureBatch Hold;
            public TextureBatch Run;
            public TextureBatch Attack;
            public TextureBatch Defeated;
            public float WorldSize;
        }

        private struct UnitPresentation
        {
            public float AttackUntil;
            public float HurtUntil;
            public int CorpseSlot;
        }

        private struct Corpse
        {
            public int Id;
            public float X;
            public float Y;
            public float Facing;
            public float WorldSize;
            public float ExpiresAt;
            public TextureBatch Batch;
            public bool IsRebel;
            public bool IsGolden;
        }

        private readonly Dictionary<string, UnitArt> artByCard = new Dictionary<string, UnitArt>(StringComparer.Ordinal);
        private readonly Dictionary<string, UnitArt> rebelArtByCard = new Dictionary<string, UnitArt>(StringComparer.Ordinal);
        private readonly List<TextureBatch> textureBatches = new List<TextureBatch>();
        private UnitPresentation[] presentationById = new UnitPresentation[4096];
        private Corpse[] corpses = new Corpse[2048];
        private int corpseCount;

        public int LastRenderedTexturedSoldiers { get; private set; }
        public int LastRenderedHoldSprites { get; private set; }
        public int LastRenderedRunSprites { get; private set; }
        public int LastRenderedAttackSprites { get; private set; }
        public int LastRenderedCorpses { get; private set; }
        public int LastRenderedRebelSoldiers { get; private set; }
        public int LastRenderedRebelRunSprites { get; private set; }
        public int LastRenderedRebelAttackSprites { get; private set; }
        public int LastRenderedRebelCorpses { get; private set; }
        public int LastMixedFactionTextureBatches { get; private set; }

        private void InitializeArt(UnitVisualRegistry registry)
        {
            if (registry == null || registry.MaterialTemplate == null) return;
            var batchesByTexture = new Dictionary<Texture2D, TextureBatch>();
            foreach (UnitVisualRegistry.UnitVisual visual in registry.Entries)
            {
                if (visual == null || string.IsNullOrEmpty(visual.CardId)) continue;
                artByCard[visual.CardId] = new UnitArt
                {
                    Hold = FindBatch(visual.Hold),
                    Run = FindBatch(visual.Run),
                    Attack = FindBatch(visual.Attack),
                    Defeated = FindBatch(visual.Defeated),
                    WorldSize = visual.WorldSize
                };
            }
            foreach (UnitVisualRegistry.RebelVisual alias in registry.RebelVisuals)
            {
                if (alias == null || string.IsNullOrEmpty(alias.CardId) || string.IsNullOrEmpty(alias.UnitCardId) ||
                    !artByCard.TryGetValue(alias.UnitCardId, out UnitArt art))
                    continue;

                // Only scale changes here. Allies and rebels submit the exact same texture batches.
                art.WorldSize *= alias.WorldScale;
                rebelArtByCard[alias.CardId] = art;
            }
            InitializeGoldenPrincessArt(registry.MaterialTemplate);

            TextureBatch FindBatch(Texture2D texture)
            {
                if (texture == null) return null;
                if (batchesByTexture.TryGetValue(texture, out TextureBatch existing)) return existing;
                var batch = new TextureBatch(texture, registry.MaterialTemplate);
                batchesByTexture.Add(texture, batch);
                textureBatches.Add(batch);
                return batch;
            }
        }

        private void ClearArtCounters()
        {
            LastRenderedTexturedSoldiers = 0;
            LastRenderedHoldSprites = 0;
            LastRenderedRunSprites = 0;
            LastRenderedAttackSprites = 0;
            LastRenderedCorpses = 0;
            LastRenderedRebelSoldiers = 0;
            LastRenderedRebelRunSprites = 0;
            LastRenderedRebelAttackSprites = 0;
            LastRenderedRebelCorpses = 0;
            LastMixedFactionTextureBatches = 0;
            LastRenderedGoldenPrincesses = 0;
            LastRenderedGoldenCorpses = 0;
        }

        private void ObserveVisualEvent(BattleEvent battleEvent)
        {
            switch (battleEvent.Kind)
            {
                case "GoldSweep":
                case "Attack":
                    if (battleEvent.SourceId > 0 && !battleEvent.IsPrincess &&
                        TryResolveArt(battleEvent.CardId, battleEvent.IsEnemy, out UnitArt art, out _) && art.Attack != null)
                    {
                        EnsurePresentationCapacity(battleEvent.SourceId);
                        presentationById[battleEvent.SourceId].AttackUntil = presentationTime +
                            (battleEvent.IsGoldenPrincess ? PrincessAttackDuration : AttackDuration);
                    }
                    break;
                case "DamageDealt":
                    if (battleEvent.TargetId > 0)
                    {
                        EnsurePresentationCapacity(battleEvent.TargetId);
                        presentationById[battleEvent.TargetId].HurtUntil = presentationTime + HurtDuration;
                    }
                    break;
                case "EntityKilled":
                    AddCorpse(battleEvent);
                    break;
                case "UnitRevived":
                    if (battleEvent.TargetId > 0 && battleEvent.TargetId < presentationById.Length)
                    {
                        int slot = presentationById[battleEvent.TargetId].CorpseSlot;
                        if (slot > 0) RemoveCorpse(slot - 1);
                    }
                    break;
            }
        }

        private void EnsurePresentationCapacity(int id)
        {
            if (id >= presentationById.Length)
                Array.Resize(ref presentationById, Math.Max(id + 1, presentationById.Length * 2));
        }

        private float HurtFlash(int id)
        {
            return id >= 0 && id < presentationById.Length
                ? Mathf.Clamp01((presentationById[id].HurtUntil - presentationTime) / HurtDuration)
                : 0f;
        }

        private bool TryResolveArt(string cardId, bool enemy, out UnitArt art, out bool rebel)
        {
            rebel = false;
            if (cardId == null)
            {
                art = default;
                return false;
            }
            if (enemy && rebelArtByCard.TryGetValue(cardId, out art))
            {
                rebel = true;
                return true;
            }
            return artByCard.TryGetValue(cardId, out art);
        }

        private bool DrawTexturedSoldier(string cardId, EntityFrame frame, float depth, bool highlighted, float scale)
        {
            bool enemy = (frame.Flags & EntityFrameFlags.Enemy) != 0;
            bool golden = (frame.Flags & EntityFrameFlags.GoldenPrincess) != 0;
            if (!TryResolveArt(cardId, enemy, out UnitArt art, out bool rebel)) return false;

            float attackRemaining = frame.Id >= 0 && frame.Id < presentationById.Length
                ? presentationById[frame.Id].AttackUntil - presentationTime
                : 0f;
            TextureBatch batch = art.Hold;
            UnitPose pose = UnitPose.Hold;
            if (attackRemaining > 0f && art.Attack != null)
            {
                batch = art.Attack;
                pose = UnitPose.Attack;
            }
            else if ((frame.Flags & EntityFrameFlags.Moving) != 0 && art.Run != null)
            {
                batch = art.Run;
                pose = UnitPose.Run;
            }
            if (batch == null) return false;

            float facing = rebel || frame.Facing < 0f ? -1f : 1f;
            float height = art.WorldSize * scale * (frame.VisualScale > 0f ? frame.VisualScale : 1f);
            float width = height * batch.Aspect;
            float x = frame.X;
            float y = frame.Y;
            switch (pose)
            {
                case UnitPose.Attack:
                    float progress = 1f - Mathf.Clamp01(attackRemaining / AttackDuration);
                    x += facing * Mathf.Sin(progress * Mathf.PI) * 0.12f;
                    LastRenderedAttackSprites++;
                    if (rebel) LastRenderedRebelAttackSprites++;
                    break;
                case UnitPose.Run:
                    y += Mathf.Abs(Mathf.Sin(presentationTime * 13f + frame.Id * 0.61f)) * 0.045f;
                    LastRenderedRunSprites++;
                    if (rebel) LastRenderedRebelRunSprites++;
                    break;
                default:
                    float breath = Mathf.Sin(presentationTime * 3.2f + frame.Id * 0.57f) * 0.018f;
                    width *= 1f - breath * 0.6f;
                    height *= 1f + breath;
                    LastRenderedHoldSprites++;
                    break;
            }

            Color tint = enemy && !rebel ? Color.Lerp(Color.white, enemyTint, 0.25f) : Color.white;
            var visual = new Vector4(highlighted ? 1f : 0f, HurtFlash(frame.Id), 0f, 0f);
            float footUv = golden ? princessPivot.y : FootUv;
            if (golden) x += (.5f - princessPivot.x) * width * facing;
            AddTexturedQuad(batch, x, y, depth, width * facing, height, tint, visual, rebel, soldier: true,
                footUv: footUv, factionVariant: golden ? 2f : -1f);
            LastRenderedTexturedSoldiers++;
            if (golden) LastRenderedGoldenPrincesses++;
            if (rebel) LastRenderedRebelSoldiers++;
            return true;
        }

        private void AddCorpse(BattleEvent battleEvent)
        {
            if (battleEvent.TargetId <= 0 || battleEvent.IsPrincess ||
                !TryResolveArt(battleEvent.CardId, battleEvent.IsEnemy, out UnitArt art, out bool rebel) || art.Defeated == null)
                return;

            int id = battleEvent.TargetId;
            EnsurePresentationCapacity(id);
            int slot = presentationById[id].CorpseSlot - 1;
            if (slot < 0)
            {
                if (corpseCount == corpses.Length) Array.Resize(ref corpses, corpses.Length * 2);
                slot = corpseCount++;
                presentationById[id].CorpseSlot = slot + 1;
            }
            corpses[slot] = new Corpse
            {
                Id = id,
                X = battleEvent.X,
                Y = battleEvent.Y,
                Facing = rebel || battleEvent.Facing < 0f ? -1f : 1f,
                WorldSize = art.WorldSize * (battleEvent.VisualScale > 0f ? battleEvent.VisualScale :
                    battleEvent.IsGoldenPrincess ? 1.5f : 1f),
                ExpiresAt = presentationTime + DefeatedDuration,
                Batch = art.Defeated,
                IsRebel = rebel,
                IsGolden = battleEvent.IsGoldenPrincess
            };
        }

        private void RemoveCorpse(int index)
        {
            presentationById[corpses[index].Id].CorpseSlot = 0;
            int last = --corpseCount;
            if (index != last)
            {
                corpses[index] = corpses[last];
                presentationById[corpses[index].Id].CorpseSlot = index + 1;
            }
            corpses[last] = default;
        }

        private void DrawCorpses(Battlefield2DConfig config, float scale)
        {
            int index = 0;
            while (index < corpseCount)
            {
                Corpse corpse = corpses[index];
                float remaining = corpse.ExpiresAt - presentationTime;
                if (remaining <= 0f)
                {
                    RemoveCorpse(index);
                    continue;
                }

                float groundDepth = Mathf.InverseLerp(config.yMin, config.yMax, corpse.Y);
                // Corpses keep their logical Y ordering on a plane below standing soldiers.
                float depth = Mathf.Lerp(2.05f, 4.8f, groundDepth);
                float height = corpse.WorldSize * scale;
                var tint = new Color(0.83f, 0.83f, 0.83f, Mathf.Clamp01(remaining / DefeatedDuration));
                float x = corpse.X + (corpse.IsGolden ? (.5f - princessPivot.x) * height * corpse.Batch.Aspect * corpse.Facing : 0f);
                AddTexturedQuad(corpse.Batch, x, corpse.Y, depth,
                    height * corpse.Batch.Aspect * corpse.Facing, height, tint, Vector4.zero, corpse.IsRebel, soldier: false,
                    footUv: corpse.IsGolden ? princessPivot.y : FootUv, factionVariant: corpse.IsGolden ? 2f : -1f);
                LastRenderedCorpses++;
                if (corpse.IsGolden) LastRenderedGoldenCorpses++;
                if (corpse.IsRebel) LastRenderedRebelCorpses++;
                index++;
            }
        }

        private void AddTexturedQuad(TextureBatch batch, float x, float y, float z, float width, float height,
            Color tint, Vector4 visual, bool rebel, bool soldier, float footUv = FootUv, float factionVariant = -1f)
        {
            int i = batch.Count++;
            batch.Matrices[i] = Matrix4x4.TRS(new Vector3(x, y + height * (0.5f - footUv), z),
                Quaternion.identity, new Vector3(width, height, 1f));
            batch.Tints[i] = (Vector4)tint;
            batch.Visuals[i] = visual;
            batch.FactionVariants[i] = factionVariant >= 0f ? factionVariant : rebel ? 1f : 0f;
            batch.IncludesSoldiers |= soldier;
            batch.IncludesDefaultVariant |= !rebel;
            batch.IncludesRebelVariant |= rebel;
            if (batch.Count == BatchSize) SubmitArtBatch(batch);
        }

        private void SubmitArtBatches()
        {
            foreach (TextureBatch batch in textureBatches)
                SubmitArtBatch(batch);
        }

        private void SubmitArtBatch(TextureBatch batch)
        {
            if (batch.Count == 0) return;
            batch.Properties.SetVectorArray(TintProperty, batch.Tints);
            batch.Properties.SetVectorArray(VisualProperty, batch.Visuals);
            batch.Properties.SetFloatArray(FactionVariantProperty, batch.FactionVariants);
            SubmitInstances(batch.Material, batch.Properties, batch.Matrices, batch.Count, batch.IncludesSoldiers);
            if (batch.IncludesDefaultVariant && batch.IncludesRebelVariant) LastMixedFactionTextureBatches++;
            batch.Count = 0;
            batch.IncludesSoldiers = false;
            batch.IncludesDefaultVariant = false;
            batch.IncludesRebelVariant = false;
        }

        private void ResetArt()
        {
            Array.Clear(presentationById, 0, presentationById.Length);
            Array.Clear(corpses, 0, corpseCount);
            corpseCount = 0;
        }

        private void DisposeArt()
        {
            foreach (TextureBatch batch in textureBatches)
                Destroy(batch.Material);
        }
    }
}
