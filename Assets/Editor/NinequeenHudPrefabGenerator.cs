using System;
using System.IO;
using Ninequeen.UnityView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Ninequeen.EditorTools
{
    public static class NinequeenHudPrefabGenerator
    {
        private const string PrefabPath = "Assets/Resources/NinequeenPrefab/Hud.prefab";
        private const string CirclePath = "Assets/Art/UI/HudCircle.png";
        private const string ProloguePath = "Assets/Resources/9queen/demo_prologue.json";

        [Serializable]
        private sealed class Prologue
        {
            public Chapter[] stages = Array.Empty<Chapter>();
        }

        [Serializable]
        private sealed class Chapter
        {
            public string id = "";
        }

        [MenuItem("Ninequeen/Resources/Generate Initial HUD Prefab")]
        public static void Generate()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null)
            {
                Debug.Log("The Ninequeen HUD prefab already exists. Edit the prefab directly in the Inspector.");
                return;
            }

            BuildCampHud();
        }

        [MenuItem("Ninequeen/Resources/Rebuild Camp HUD Prefab")]
        public static void RebuildCampHud()
        {
            BuildCampHud();
        }

        private static void BuildCampHud()
        {

            var prologue = JsonUtility.FromJson<Prologue>(File.ReadAllText(ProloguePath));
            if (prologue.stages.Length == 0)
                throw new InvalidOperationException("Cannot author a HUD without any configured prologue chapters.");

            if (!AssetDatabase.IsValidFolder("Assets/Resources/NinequeenPrefab"))
                AssetDatabase.CreateFolder("Assets/Resources", "NinequeenPrefab");
            Sprite[] portraitSprites = NinequeenPortraitImporter.ImportPortraitSprites();
            Sprite circle = LoadCircle();
            Scene preview = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            try
            {
                root = new GameObject("Ninequeen HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                    typeof(GraphicRaycaster), typeof(NinequeenHud));
                SceneManager.MoveGameObjectToScene(root, preview);
                root.GetComponent<NinequeenHud>().AuthorPrefab(circle, prologue.stages.Length, portraitSprites[0]);
                NinequeenPortraitImporter.ConfigurePortrait(root, portraitSprites);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
                if (!saved) throw new InvalidOperationException("Failed to save the Ninequeen HUD prefab.");
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("NINEQUEEN_HUD_PREFAB_CREATED " + PrefabPath);
        }

        private static Sprite LoadCircle()
        {
            Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(CirclePath);
            if (existing != null) return existing;
            if (!AssetDatabase.IsValidFolder("Assets/Art/UI")) AssetDatabase.CreateFolder("Assets/Art", "UI");

            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float radius = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude;
                        pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(size * .5f - radius)));
                    }
                texture.SetPixels32(pixels);
                texture.Apply();
                File.WriteAllBytes(CirclePath, texture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }

            AssetDatabase.ImportAsset(CirclePath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(CirclePath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(CirclePath);
        }
    }
}
