using System;
using System.Collections.Generic;
using Ninequeen.Battle;
using UnityEngine;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenBattleRenderer
    {
        public struct CampBuildingFrame
        {
            public string CardId;
            public int Level;
            public Texture2D Texture;
            public Vector3 GroundAnchor;
            public Vector2 Size;
        }

        private struct CampBuildingArt
        {
            public CampBuildingVisualRegistry.BuildingVisual Visual;
            public TextureBatch Level1;
            public TextureBatch Level2;
            public TextureBatch Level3;

            public TextureBatch BatchForLevel(int level) => Mathf.Clamp(level, 1, 3) switch
            {
                1 => Level1,
                2 => Level2,
                _ => Level3
            };
        }

        [SerializeField] private CampBuildingVisualRegistry campBuildingVisuals;
        private readonly Dictionary<string, CampBuildingArt> campArtByCard =
            new Dictionary<string, CampBuildingArt>(StringComparer.Ordinal);
        private readonly CampBuildingFrame[] campBuildingFrames = new CampBuildingFrame[BattleGrid.MaxSize * BattleGrid.MaxSize];

        public CampBuildingVisualRegistry CampBuildingVisuals => campBuildingVisuals;
        public int LastRenderedCampBuildings { get; private set; }
        public int LastFallbackCampBuildings { get; private set; }

        public bool TryGetCampBuildingFrame(GridPos position, out CampBuildingFrame frame)
        {
            frame = default;
            if (position.X < 0 || position.Y < 0 || position.X >= BattleGrid.MaxSize || position.Y >= BattleGrid.MaxSize)
                return false;
            frame = campBuildingFrames[position.Y * BattleGrid.MaxSize + position.X];
            return !string.IsNullOrEmpty(frame.CardId);
        }

        private void InitializeCampArt(Material template)
        {
            if (campBuildingVisuals == null || template == null) return;
            var batchesByTexture = new Dictionary<Texture2D, TextureBatch>();
            foreach (CampBuildingVisualRegistry.BuildingVisual visual in campBuildingVisuals.Entries)
            {
                if (visual == null || string.IsNullOrEmpty(visual.CardId)) continue;
                campArtByCard[visual.CardId] = new CampBuildingArt
                {
                    Visual = visual,
                    Level1 = FindBatch(visual.TextureForLevel(1)),
                    Level2 = FindBatch(visual.TextureForLevel(2)),
                    Level3 = FindBatch(visual.TextureForLevel(3))
                };
            }

            TextureBatch FindBatch(Texture2D texture)
            {
                if (texture == null) return null;
                if (batchesByTexture.TryGetValue(texture, out TextureBatch existing)) return existing;
                var batch = new TextureBatch(texture, template);
                batchesByTexture.Add(texture, batch);
                textureBatches.Add(batch);
                return batch;
            }
        }

        private void ResetCampBuildingFrames()
        {
            LastRenderedCampBuildings = 0;
            LastFallbackCampBuildings = 0;
            Array.Clear(campBuildingFrames, 0, campBuildingFrames.Length);
        }

        private bool DrawTexturedCampStructure(CellView cell, Vector3 center, Battlefield2DConfig config)
        {
            if (!campArtByCard.TryGetValue(cell.CardId, out CampBuildingArt art)) return false;
            TextureBatch batch = art.BatchForLevel(cell.Level);
            if (batch == null) return false;
            // The bottom of the source canvas is the shared ground anchor at every level.
            // Reserve the lower part of the cell for the existing name and strength labels.
            float maxWidth = Mathf.Min(Mathf.Max(.1f, art.Visual.WorldWidth), NinequeenCampView.Width / BattleGrid.MaxSize - .3f);
            float maxHeight = Mathf.Min(Mathf.Max(.1f, art.Visual.WorldHeight), BattleCompiler.RowBandWidth(config) * .62f);
            float height = Mathf.Min(maxHeight, maxWidth / batch.Aspect);
            float width = height * batch.Aspect;
            float depth = Mathf.Lerp(3.1f, 4.2f, Mathf.InverseLerp(config.yMin, config.yMax, center.y));
            var anchor = new Vector3(center.x, center.y - .15f, depth);
            AddTexturedQuad(batch, anchor.x, anchor.y, depth, width, height,
                Color.white, Vector4.zero, rebel: false, soldier: false, footUv: 0f);
            campBuildingFrames[cell.Pos.Y * BattleGrid.MaxSize + cell.Pos.X] = new CampBuildingFrame
            {
                CardId = cell.CardId,
                Level = Mathf.Clamp(cell.Level, 1, 3),
                Texture = art.Visual.TextureForLevel(cell.Level),
                GroundAnchor = anchor,
                Size = new Vector2(width, height)
            };
            LastRenderedCampBuildings++;
            return true;
        }

        private void RecordFallbackCampStructure(CellView cell, Vector3 center)
        {
            campBuildingFrames[cell.Pos.Y * BattleGrid.MaxSize + cell.Pos.X] = new CampBuildingFrame
            {
                CardId = cell.CardId,
                Level = Mathf.Clamp(cell.Level, 1, 3),
                GroundAnchor = new Vector3(center.x, center.y - .15f, 3.3f),
                Size = new Vector2(1.45f, 2.3f)
            };
            LastFallbackCampBuildings++;
        }

        private void DisposeCampArt()
        {
            // Batch materials are owned and released by DisposeArt; textures belong to the World prefab handle.
            campArtByCard.Clear();
            ResetCampBuildingFrames();
        }
    }
}
