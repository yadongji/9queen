using System;
using System.IO;
using Ninequeen.UnityView;
using UnityEditor;
using UnityEngine;

namespace Ninequeen.EditorTools
{
    public static class NinequeenCampBuildingImporter
    {
        public const string RegistryPath = "Assets/Art/Buildings/CampBuildingVisualRegistry.asset";
        private const string ArtDirectory = "Assets/Art/Buildings/";
        private const string WorldPath = "Assets/Resources/NinequeenPrefab/BattleWorld.prefab";
        private static readonly string[] CardIds =
            { "princess", "ash_squire", "bone_lancer", "ghost_crossbow", "wraith_beacon" };

        [MenuItem("Ninequeen/Art/Import and Bind Camp Buildings")]
        public static void ImportAndBind()
        {
            // Check the complete set before changing import settings or prefab bindings.
            foreach (string cardId in CardIds)
                for (int level = 1; level <= 3; level++)
                    if (!File.Exists(ArtPath(cardId, level)))
                        throw new FileNotFoundException("All fifteen camp building PNGs must exist before import.", ArtPath(cardId, level));
            if (AssetDatabase.LoadAssetAtPath<GameObject>(WorldPath) == null)
                throw new FileNotFoundException("The existing BattleWorld prefab is required.", WorldPath);

            var textures = new Texture2D[CardIds.Length * 3];
            for (int card = 0; card < CardIds.Length; card++)
            {
                Vector2Int sharedSize = default;
                for (int level = 1; level <= 3; level++)
                {
                    string path = ArtPath(CardIds[card], level);
                    Vector2Int sourceSize = ReadPngSize(path);
                    if (level == 1) sharedSize = sourceSize;
                    else if (sourceSize != sharedSize)
                        throw new InvalidDataException("Levels of the same camp building must share one bottom-aligned canvas: " + path);
                    textures[card * 3 + level - 1] = ImportTexture(path, sourceSize);
                }
            }

            CampBuildingVisualRegistry registry = AssetDatabase.LoadAssetAtPath<CampBuildingVisualRegistry>(RegistryPath);
            bool created = registry == null;
            if (created)
            {
                registry = ScriptableObject.CreateInstance<CampBuildingVisualRegistry>();
                AssetDatabase.CreateAsset(registry, RegistryPath);
            }
            var values = new SerializedObject(registry);
            SerializedProperty entries = values.FindProperty("entries");
            entries.arraySize = CardIds.Length;
            for (int card = 0; card < CardIds.Length; card++)
            {
                SerializedProperty entry = entries.GetArrayElementAtIndex(card);
                entry.FindPropertyRelative("cardId").stringValue = CardIds[card];
                SerializedProperty width = entry.FindPropertyRelative("worldWidth");
                SerializedProperty height = entry.FindPropertyRelative("worldHeight");
                if (created || width.floatValue <= 0f) width.floatValue = 3.45f;
                if (created || height.floatValue <= 0f) height.floatValue = 3.1f;
                SerializedProperty levels = entry.FindPropertyRelative("levels");
                levels.arraySize = 3;
                for (int level = 0; level < 3; level++)
                    levels.GetArrayElementAtIndex(level).objectReferenceValue = textures[card * 3 + level];
            }
            values.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(registry);

            string worldGuid = AssetDatabase.AssetPathToGUID(WorldPath);
            GameObject root = PrefabUtility.LoadPrefabContents(WorldPath);
            try
            {
                BindWorldPrefab(root, registry);
                PrefabUtility.SaveAsPrefabAsset(root, WorldPath, out bool saved);
                if (!saved) throw new InvalidOperationException("Failed to bind the camp building registry to BattleWorld.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            if (worldGuid != AssetDatabase.AssetPathToGUID(WorldPath))
                throw new InvalidOperationException("The BattleWorld prefab GUID changed while importing camp artwork.");
            Debug.Log("NINEQUEEN_CAMP_BUILDINGS_BOUND five cards, fifteen source-resolution textures, bottom-centered canvases.");
        }

        internal static void BindWorldPrefab(GameObject root, CampBuildingVisualRegistry registry)
        {
            NinequeenBattleRenderer renderer = root.GetComponent<NinequeenBattleRenderer>();
            if (renderer == null) throw new InvalidOperationException("BattleWorld has no NinequeenBattleRenderer.");
            var binding = new SerializedObject(renderer);
            binding.FindProperty("campBuildingVisuals").objectReferenceValue = registry;
            binding.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(renderer);
        }

        private static Texture2D ImportTexture(string path, Vector2Int sourceSize)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("Cannot import camp building: " + path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = Mathf.Max(32, Mathf.NextPowerOfTwo(Mathf.Max(sourceSize.x, sourceSize.y)));
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.crunchedCompression = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.isReadable = false;
            importer.sRGBTexture = true;
            importer.spritePixelsPerUnit = sourceSize.y;
            importer.spriteBorder = Vector4.zero;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = new Vector2(.5f, 0f);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null || texture.width != sourceSize.x || texture.height != sourceSize.y)
                throw new InvalidOperationException("Camp building must retain the source PNG resolution without downsampling: " + path);
            return texture;
        }

        private static string ArtPath(string cardId, int level) => ArtDirectory + cardId + "_lv" + level + ".png";

        private static Vector2Int ReadPngSize(string path)
        {
            using var input = new BinaryReader(File.OpenRead(path));
            byte[] header = input.ReadBytes(24);
            if (header.Length != 24 || header[0] != 137 || header[1] != 80 || header[2] != 78 || header[3] != 71 ||
                header[4] != 13 || header[5] != 10 || header[6] != 26 || header[7] != 10 ||
                header[8] != 0 || header[9] != 0 || header[10] != 0 || header[11] != 13 ||
                header[12] != 73 || header[13] != 72 || header[14] != 68 || header[15] != 82)
                throw new InvalidDataException("Invalid PNG header: " + path);
            int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            int height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
                throw new InvalidDataException("Camp building source dimensions exceed the supported texture range: " + path);
            return new Vector2Int(width, height);
        }
    }
}
