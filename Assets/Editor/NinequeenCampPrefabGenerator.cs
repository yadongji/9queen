using System;
using Ninequeen.Battle;
using Ninequeen.UnityView;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.EditorTools
{
    public static class NinequeenCampPrefabGenerator
    {
        private const string WorldPath = "Assets/Resources/NinequeenPrefab/BattleWorld.prefab";

        [Serializable]
        private sealed class WorldConfig
        {
            public Battlefield2DConfig battlefield = new Battlefield2DConfig();
        }

        [MenuItem("Tools/9queen/Upgrade Camp World Prefab")]
        public static void Upgrade()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(WorldPath);
            try
            {
                NinequeenCampView previous = root.GetComponentInChildren<NinequeenCampView>(true);
                if (previous != null)
                {
                    RefreshPrefab(root);
                    PrefabUtility.SaveAsPrefabAsset(root, WorldPath);
                    AssetDatabase.SaveAssets();
                    Debug.Log("NINEQUEEN_CAMP_PREFAB_REFRESHED");
                    return;
                }
                var campObject = new GameObject("Camp", typeof(NinequeenCampView));
                campObject.transform.SetParent(root.transform, false);
                var ground = new GameObject("Camp Ground", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster));
                var surface = (RectTransform)ground.transform;
                surface.SetParent(campObject.transform, false);
                surface.localPosition = new Vector3((NinequeenCampView.LeftEdge + NinequeenCampView.RightEdge) * .5f, 0f, 4.7f);
                surface.localScale = Vector3.one * .01f;
                surface.sizeDelta = new Vector2(NinequeenCampView.Width * 100f, 2750f);
                Canvas canvas = ground.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = root.GetComponentInChildren<Camera>(true);
                canvas.overrideSorting = true;
                canvas.sortingOrder = -10;
                GraphicRaycaster raycaster = ground.GetComponent<GraphicRaycaster>();
                raycaster.ignoreReversedGraphics = false;
                var cells = new NinequeenCampView.CampCell[BattleGrid.MaxSize * BattleGrid.MaxSize];
                for (int row = 0; row < BattleGrid.MaxSize; row++)
                    for (int column = 0; column < BattleGrid.MaxSize; column++)
                    {
                        var frame = Region($"Camp Cell {column} {row}", surface, column / 5f, 1f - (row + 1) / 5f,
                            (column + 1) / 5f, 1f - row / 5f, 6f);
                        var background = frame.gameObject.AddComponent<Image>();
                        background.color = new Color32(120, 143, 113, 90);
                        background.raycastTarget = true;
                        var label = MakeLabel("Name", frame, .03f, .13f, .97f, .42f, 68f);
                        var detail = MakeLabel("Level and Strength", frame, .025f, .025f, .975f, .12f, 34f);
                        cells[row * BattleGrid.MaxSize + column] = new NinequeenCampView.CampCell
                        {
                            Frame = frame, Background = background, Name = label, Detail = detail,
                            Pointer = frame.gameObject.AddComponent<NinequeenHudPointer>()
                        };
                    }
                NinequeenCampView view = campObject.GetComponent<NinequeenCampView>();
                view.Author(canvas, ground.GetComponent<CanvasGroup>(), cells);
                RefreshPrefab(root);
                var renderer = new SerializedObject(root.GetComponent<NinequeenBattleRenderer>());
                renderer.FindProperty("camp").objectReferenceValue = view;
                renderer.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, WorldPath, out bool saved);
                if (!saved) throw new InvalidOperationException("The world camp prefab could not be saved.");
                AssetDatabase.SaveAssets();
                Debug.Log("NINEQUEEN_CAMP_PREFAB_CREATED");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static void RefreshPrefab(GameObject root)
        {
            var config = JsonUtility.FromJson<WorldConfig>(System.IO.File.ReadAllText("Assets/Resources/9queen/factions.json")).battlefield;
            NinequeenCampView camp = root.GetComponentInChildren<NinequeenCampView>(true);
            RectTransform ground = (RectTransform)camp.GetComponentInChildren<Canvas>(true).transform;
            ground.localPosition = new Vector3((NinequeenCampView.LeftEdge + NinequeenCampView.RightEdge) * .5f, 0f, 4.7f);
            ground.sizeDelta = new Vector2(NinequeenCampView.Width * 100f,
                BattleCompiler.RowBandWidth(config) * BattleGrid.MaxSize * 100f);
            Camera camera = root.GetComponentInChildren<Camera>(true);
            float height = Mathf.Max((config.yMax - config.yMin + 1.65f) / .69f,
                (config.fieldWidth - NinequeenCampView.LeftEdge + 2.4f) / (.73f * 16f / 9f));
            camera.orthographicSize = height * .5f;
            camera.transform.localPosition = new Vector3((NinequeenCampView.LeftEdge + config.fieldWidth - .22f * height * 16f / 9f) * .5f,
                (config.yMax + config.yMin + .85f - .11f * height) * .5f, -12f);
            foreach (TMP_Text label in camp.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label.name == "Name")
                {
                    label.rectTransform.anchorMin = new Vector2(.03f, .13f);
                    label.rectTransform.anchorMax = new Vector2(.97f, .42f);
                    label.fontSize = label.fontSizeMax = 68f;
                    label.fontSizeMin = 46f;
                }
                else if (label.name == "Level and Strength")
                {
                    label.rectTransform.anchorMin = new Vector2(.025f, .025f);
                    label.rectTransform.anchorMax = new Vector2(.975f, .12f);
                    label.fontSize = label.fontSizeMax = 34f;
                    label.fontSizeMin = 23f;
                }
            }
            CampBuildingVisualRegistry buildings = AssetDatabase.LoadAssetAtPath<CampBuildingVisualRegistry>(NinequeenCampBuildingImporter.RegistryPath);
            if (buildings != null) NinequeenCampBuildingImporter.BindWorldPrefab(root, buildings);
        }

        private static TextMeshProUGUI MakeLabel(string name, RectTransform parent, float x0, float y0, float x1, float y1, float size)
        {
            var label = Region(name, parent, x0, y0, x1, y1).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = TMP_Settings.defaultFontAsset;
            label.text = "";
            label.fontSize = size;
            label.fontSizeMin = size * .7f;
            label.fontSizeMax = size;
            label.enableAutoSizing = true;
            label.alignment = TextAlignmentOptions.Center;
            label.color = new Color32(243, 236, 206, 255);
            label.raycastTarget = false;
            return label;
        }

        private static RectTransform Region(string name, Transform parent, float x0, float y0, float x1, float y1, float margin = 0f)
        {
            var frame = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            frame.SetParent(parent, false);
            frame.anchorMin = new Vector2(x0, y0);
            frame.anchorMax = new Vector2(x1, y1);
            frame.offsetMin = Vector2.one * margin;
            frame.offsetMax = Vector2.one * -margin;
            return frame;
        }
    }
}
