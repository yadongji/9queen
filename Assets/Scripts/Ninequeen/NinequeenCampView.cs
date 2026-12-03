using System;
using Ninequeen.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    /// <summary>World-space deployment surface. Grid coordinates are sent through the session's existing actions.</summary>
    [DisallowMultipleComponent]
    public sealed class NinequeenCampView : MonoBehaviour
    {
        public const float LeftEdge = -20f;
        public const float RightEdge = 0f;
        public const float Width = RightEdge - LeftEdge;
        private const float PixelsPerUnit = 100f;

        [Serializable]
        public sealed class CampCell
        {
            public RectTransform Frame;
            public Image Background;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Detail;
            public NinequeenHudPointer Pointer;
            [NonSerialized] public CellView Data;
        }

        [SerializeField] private Canvas groundCanvas;
        [SerializeField] private CanvasGroup gridGroup;
        [SerializeField] private CampCell[] cells = new CampCell[BattleGrid.MaxSize * BattleGrid.MaxSize];

        private NinequeenBattleController controller;
        private NinequeenHud hud;
        private Camera camera;
        private float groundHeight;
        private bool canInteract;

        public float GridAlpha => gridGroup != null ? gridGroup.alpha : 0f;
        public int UnlockedCellCount { get; private set; }

        public void Initialize(NinequeenBattleController owner, NinequeenHud interfaceView, Camera worldCamera)
        {
            controller = owner;
            hud = interfaceView;
            camera = worldCamera;
            if (groundCanvas == null || gridGroup == null || cells.Length != BattleGrid.MaxSize * BattleGrid.MaxSize)
                throw new InvalidOperationException("The camp prefab needs its authored world-space deployment grid.");
            groundCanvas.worldCamera = worldCamera;
            foreach (CampCell cell in cells)
            {
                cell.Name.font = NinequeenHud.FontAsset;
                cell.Detail.font = NinequeenHud.FontAsset;
            }
            for (int row = 0; row < BattleGrid.MaxSize; row++)
                for (int column = 0; column < BattleGrid.MaxSize; column++)
                {
                    GridPos position = new GridPos(column, row);
                    CampCell cell = cells[row * BattleGrid.MaxSize + column];
                    cell.Pointer.Over = () => { if (canInteract) hud.HoverCamp(position); };
                    cell.Pointer.Out = () => hud.ExitCamp(position);
                    cell.Pointer.Click = _ => { if (canInteract) hud.ClickCamp(position); };
                    cell.Pointer.Drop = () => { if (canInteract) hud.DropOnCamp(position); };
                }
        }

        public void Draw(BattleViewState view, Battlefield2DConfig config, float gridAlpha)
        {
            if (hud == null) return;
            float height = BattleCompiler.RowBandWidth(config) * BattleGrid.MaxSize;
            if (groundHeight != height)
            {
                groundHeight = height;
                RectTransform surface = (RectTransform)groundCanvas.transform;
                surface.sizeDelta = new Vector2(Width * PixelsPerUnit, height * PixelsPerUnit);
                surface.position = new Vector3((LeftEdge + RightEdge) * .5f, 0f, 4.7f);
            }
            canInteract = !controller.HasSettlement && !controller.IsStressTest &&
                (view.Phase == BattlePhase.Build || view.Phase == BattlePhase.Expand);
            gridGroup.alpha = Mathf.Clamp01(gridAlpha);
            gridGroup.interactable = canInteract;
            gridGroup.blocksRaycasts = canInteract;
            UnlockedCellCount = 0;
            GridPos? hovered = hud.HoveredCampCell;
            bool selectedCard = hud.TryGetCampCard(out HandCardView card);
            foreach (ref readonly CellView data in view.CellSpan)
            {
                CampCell cell = cells[data.Pos.Y * BattleGrid.MaxSize + data.Pos.X];
                bool changed = cell.Data.CardId != data.CardId || cell.Data.Level != data.Level ||
                    cell.Data.ActualUnitCount != data.ActualUnitCount || cell.Data.EnchantCount != data.EnchantCount ||
                    cell.Data.IsUnlocked != data.IsUnlocked || cell.Data.CanUnlock != data.CanUnlock ||
                    cell.Data.InscribedSpellCount != data.InscribedSpellCount || cell.Data.ChainCount != data.ChainCount;
                cell.Data = data;
                if (data.IsUnlocked) UnlockedCellCount++;
                if (changed || string.IsNullOrEmpty(cell.Name.text))
                {
                    bool occupied = !string.IsNullOrEmpty(data.CardId);
                    cell.Name.text = !data.IsUnlocked ? data.CanUnlock ? "解锁 +" : "锁定" : occupied ? data.Name : "";
                    cell.Detail.text = occupied ? $"Lv {data.Level}" + (data.ActualUnitCount > 0 ? $"  ×{data.ActualUnitCount}" : "") +
                        (data.EnchantCount > 0 ? controller.SelectedFaction == "tower" ? $"  附魔{data.EnchantCount}" : $"  ✦{data.EnchantCount}" : "") +
                        (data.InscribedSpellCount > 0 ? $"  铭刻×{data.InscribedSpellCount}" : "") +
                        (data.ChainCount > 0 ? $"  链×{data.ChainCount}" : "") : "";
                }
                bool highlighted = hovered == data.Pos;
                bool stackable = selectedCard && data.IsUnlocked && card.Id == data.CardId &&
                    (data.Type == CardType.Troop || data.Type == CardType.Tower || data.Type == CardType.Building ||
                     (data.Type == CardType.Princess && card.AllowPrincessStacking)) && data.Level < data.MaxLevel;
                bool cross = selectedCard && card.Effect == "cross_banner" && hovered.HasValue &&
                    Mathf.Abs(data.Pos.X - hovered.Value.X) + Mathf.Abs(data.Pos.Y - hovered.Value.Y) <= 1;
                bool inscribe = selectedCard && card.IsTemporarySpell;
                bool validInscription = inscribe && data.CardId == "tower_princess" && data.IsUnlocked;
                bool invalidInscription = inscribe && !validInscription;
                bool deconstruct = selectedCard && card.Effect == "arcane_deconstruct";
                bool validDeconstruction = deconstruct && data.IsUnlocked &&
                    !string.IsNullOrEmpty(data.CardId) && data.Type != CardType.Princess;
                cell.Background.color = !data.IsUnlocked
                    ? data.CanUnlock ? new Color32(112, 92, 49, 150) : new Color32(34, 44, 43, 145)
                    : validInscription ? new Color32(142, 125, 218, 190) :
                    invalidInscription ? new Color32(67, 57, 65, 105) :
                    deconstruct ? validDeconstruction ? new Color32(192, 115, 153, 190) : new Color32(67, 57, 65, 105) :
                    highlighted ? new Color32(115, 183, 138, 180) : cross ? new Color32(81, 162, 141, 145) :
                    stackable ? new Color32(113, 162, 91, 155) : new Color32(120, 143, 113, 90);
                cell.Name.color = data.IsUnlocked ? new Color32(241, 237, 209, 255) : new Color32(164, 167, 146, 255);
            }
        }

        public static Vector3 CellCenter(GridPos position, Battlefield2DConfig config)
        {
            float cellWidth = Width / BattleGrid.MaxSize;
            float cellHeight = BattleCompiler.RowBandWidth(config);
            return new Vector3(LeftEdge + (position.X + .5f) * cellWidth,
                (BattleGrid.MaxSize / 2 - position.Y) * cellHeight, 0f);
        }

        public Vector2 CellScreenPosition(GridPos position) => camera.WorldToScreenPoint(cells[position.Y * BattleGrid.MaxSize + position.X].Frame.position);

        public bool TryGetCell(Vector2 screenPoint, out GridPos position)
        {
            position = default;
            if (camera == null || groundHeight <= 0f) return false;
            Vector3 point = camera.ScreenToWorldPoint(new Vector3(screenPoint.x, screenPoint.y, -camera.transform.position.z));
            if (point.x < LeftEdge || point.x >= RightEdge || Mathf.Abs(point.y) > groundHeight * .5f) return false;
            int column = Mathf.FloorToInt((point.x - LeftEdge) / (Width / BattleGrid.MaxSize));
            int row = Mathf.Clamp(Mathf.FloorToInt((groundHeight * .5f - point.y) / (groundHeight / BattleGrid.MaxSize)), 0, BattleGrid.MaxSize - 1);
            position = new GridPos(column, row);
            return true;
        }

#if UNITY_EDITOR
        public void Author(Canvas canvas, CanvasGroup group, CampCell[] authoredCells)
        {
            groundCanvas = canvas;
            gridGroup = group;
            cells = authoredCells;
        }
#endif
    }
}
