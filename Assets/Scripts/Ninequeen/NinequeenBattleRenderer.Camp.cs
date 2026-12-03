using Ninequeen.Battle;
using UnityEngine;

namespace Ninequeen.UnityView
{
    public sealed partial class NinequeenBattleRenderer
    {
        [SerializeField] private NinequeenCampView camp;
        private NinequeenHud campHud;
        private float campGridAlpha = 1f;
        private readonly bool[] unlockedCamp = new bool[BattleGrid.MaxSize * BattleGrid.MaxSize];

        public NinequeenCampView Camp => camp;

        public void InitializeCamp(NinequeenBattleController owner, NinequeenHud hud)
        {
            if (camp == null) throw new System.InvalidOperationException("BattleWorld needs its camp deployment surface.");
            campHud = hud;
            camp.Initialize(owner, hud, sceneCamera);
        }

        private void DrawCamp(BattleViewState view, Battlefield2DConfig config)
        {
            if (camp == null || campHud == null) return;
            campGridAlpha = Mathf.MoveTowards(campGridAlpha, campHud.CampPreviewAlpha, Time.unscaledDeltaTime * 4.4f);
            camp.Draw(view, config, campGridAlpha);
            System.Array.Clear(unlockedCamp, 0, unlockedCamp.Length);
            float rowHeight = BattleCompiler.RowBandWidth(config);
            float cellWidth = NinequeenCampView.Width / BattleGrid.MaxSize;
            foreach (ref readonly CellView cell in view.CellSpan)
                unlockedCamp[cell.Pos.Y * BattleGrid.MaxSize + cell.Pos.X] = cell.IsUnlocked;
            foreach (ref readonly CellView cell in view.CellSpan)
            {
                if (!cell.IsUnlocked) continue;
                Vector3 center = NinequeenCampView.CellCenter(cell.Pos, config);
                AddRect(center.x, center.y - rowHeight * .5f, center.y + rowHeight * .5f, 5.3f, cellWidth,
                    new Color32(79, 93, 69, 255));
                int x = cell.Pos.X;
                int y = cell.Pos.Y;
                if (!Unlocked(x - 1, y)) DrawFence(center.x - cellWidth * .5f, center.y, rowHeight, vertical: true);
                if (!Unlocked(x + 1, y))
                {
                    float gateGap = Mathf.Min(.9f, rowHeight * .24f);
                    float sideLength = (rowHeight - gateGap) * .5f;
                    float sideOffset = (rowHeight + gateGap) * .25f;
                    DrawFence(center.x + cellWidth * .5f, center.y - sideOffset, sideLength, vertical: true);
                    DrawFence(center.x + cellWidth * .5f, center.y + sideOffset, sideLength, vertical: true);
                    float gateX = center.x + cellWidth * .5f;
                    float pathWidth = NinequeenCampView.RightEdge - gateX;
                    if (pathWidth > 0f)
                        AddRect(gateX + pathWidth * .5f, center.y - gateGap * .35f, center.y + gateGap * .35f,
                            5.1f, pathWidth, new Color32(117, 113, 80, 255));
                }
                if (!Unlocked(x, y - 1)) DrawFence(center.x, center.y + rowHeight * .5f, cellWidth, vertical: false);
                if (!Unlocked(x, y + 1)) DrawFence(center.x, center.y - rowHeight * .5f, cellWidth, vertical: false);
                if (!string.IsNullOrEmpty(cell.CardId) && !DrawTexturedCampStructure(cell, center, config))
                {
                    DrawCampStructure(cell, center);
                    RecordFallbackCampStructure(cell, center);
                }
            }
            Submit(army: false);

            bool Unlocked(int x, int y) => x >= 0 && y >= 0 && x < BattleGrid.MaxSize && y < BattleGrid.MaxSize &&
                unlockedCamp[y * BattleGrid.MaxSize + x];
        }

        private void DrawFence(float x, float y, float length, bool vertical)
        {
            Color wood = new Color32(163, 126, 79, 255);
            Color cap = new Color32(208, 173, 111, 255);
            AddQuad(x, y, 3.9f, vertical ? .08f : length, vertical ? length : .10f, wood, FlatVisual, false);
            int posts = Mathf.Max(1, Mathf.CeilToInt(length / .6f));
            for (int i = 0; i <= posts; i++)
            {
                float offset = -length * .5f + length * i / posts;
                AddQuad(x + (vertical ? 0f : offset), y + (vertical ? offset : .1f), 3.8f, .14f, .37f, cap, FlatVisual, false);
            }
        }

        private void DrawCampStructure(CellView cell, Vector3 center)
        {
            float x = center.x;
            float y = center.y + .85f;
            Color timber = new Color32(138, 105, 67, 255);
            Color roof = new Color32(130, 107, 159, 255);
            if (cell.Type == CardType.Princess)
            {
                AddQuad(x, y - .1f, 3.3f, 1.35f, 1.1f, roof, new Vector4((float)Shape.Diamond, 0f, 0f, 0f), false);
                AddQuad(x, y + .35f, 3.2f, .18f, 1.5f, new Color32(229, 195, 102, 255), FlatVisual, false);
                AddQuad(x + .34f, y + .8f, 3.1f, .58f, .46f, friendlyTint, FlatVisual, false);
                return;
            }
            if (cell.Type == CardType.Tower)
            {
                AddQuad(x, y, 3.3f, .85f, 1.9f, new Color32(130, 146, 141, 255), FlatVisual, false);
                AddQuad(x, y + .95f, 3.2f, 1.2f, .24f, new Color32(180, 187, 161, 255), FlatVisual, false);
                AddQuad(x, y - .55f, 3.1f, .28f, .8f, new Color32(47, 57, 51, 255), FlatVisual, false);
                for (int post = -1; post <= 1; post++)
                    AddQuad(x + post * .42f, y + 1.19f, 3.1f, .22f, .3f, new Color32(180, 187, 161, 255), FlatVisual, false);
                return;
            }
            if (cell.Type == CardType.Troop)
            {
                AddQuad(x, y, 3.3f, 1.4f, 1.5f, roof, new Vector4((float)Shape.Triangle, 0f, 0f, 0f), false);
                AddQuad(x, y - .33f, 3.2f, .24f, .72f, new Color32(45, 44, 51, 255), FlatVisual, false);
                AddQuad(x, y + .72f, 3.1f, 1.45f, .09f, timber, FlatVisual, false);
                return;
            }
            AddQuad(x, y - .15f, 3.3f, 1.17f, 1.35f, timber, FlatVisual, false);
            AddQuad(x, y + .68f, 3.2f, 1.45f, .95f, roof, new Vector4((float)Shape.Triangle, 0f, 0f, 0f), false);
            AddQuad(x, y - .45f, 3.1f, .34f, .7f, new Color32(49, 48, 45, 255), FlatVisual, false);
        }
    }
}
