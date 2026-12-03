using UnityEngine;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenBattleRenderer
    {
        public int LastRenderedGoldenPrincesses { get; private set; }
        public int LastRenderedGoldenCorpses { get; private set; }

        private void InitializeGoldenPrincessArt(Material template)
        {
            if (princessArt == null || !princessArt.HasAllPoses || template == null) return;
            // Clones reuse the hero's textures and native foot pivot, submitted by the soldier GPU path.
            artByCard["greed_princess"] = new UnitArt
            {
                Hold = Batch(princessArt.Hold), Run = Batch(princessArt.Advance),
                Attack = Batch(princessArt.Attack), Defeated = Batch(princessArt.Defeated),
                WorldSize = PrincessCanvasSize
            };

            TextureBatch Batch(Texture2D texture)
            {
                foreach (TextureBatch candidate in textureBatches)
                    if (candidate.Material.mainTexture == texture) return candidate;
                var batch = new TextureBatch(texture, template);
                textureBatches.Add(batch);
                return batch;
            }
        }
    }
}
