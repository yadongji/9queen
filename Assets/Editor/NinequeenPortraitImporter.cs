using System;
using System.IO;
using Ninequeen.UnityView;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.EditorTools
{
    /// <summary>Imports the six complete busts and updates only the portrait subtree of the existing HUD.</summary>
    public static class NinequeenPortraitImporter
    {
        private const string PrefabPath = "Assets/Resources/NinequeenPrefab/Hud.prefab";
        private const string ArtDirectory = "Assets/Art/Princess/Portraits/";
        private static readonly string[] States = { "neutral", "smug", "annoyed", "battle", "shy", "cry" };

        [MenuItem("Ninequeen/Art/Import and Bind Princess Portraits")]
        public static void ImportAndBind()
        {
            Sprite[] sprites = ImportPortraitSprites();
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
                throw new FileNotFoundException("The existing HUD prefab is required for portrait binding.", PrefabPath);

            string originalGuid = AssetDatabase.AssetPathToGUID(PrefabPath);
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                ConfigurePortrait(root, sprites);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
                if (!saved) throw new InvalidOperationException("Failed to save the princess portrait bindings.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
            if (AssetDatabase.AssetPathToGUID(PrefabPath) != originalGuid)
                throw new InvalidOperationException("The HUD prefab GUID changed during portrait binding.");
            Debug.Log("NINEQUEEN_PRINCESS_PORTRAITS_BOUND six source-resolution sprites; complete busts, bottom aligned, transparent underlay.");
        }

        internal static Sprite[] ImportPortraitSprites()
        {
            var sprites = new Sprite[States.Length];
            for (int i = 0; i < States.Length; i++)
            {
                string path = ArtDirectory + "void_princess_" + States[i] + ".png";
                if (!File.Exists(path))
                    throw new FileNotFoundException("All six princess portrait PNGs must be present before import.", path);
                Vector2Int sourceSize = ReadPngSize(path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) throw new InvalidOperationException("Cannot import princess portrait: " + path);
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

                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (sprite == null || sprite.texture.width != sourceSize.x || sprite.texture.height != sourceSize.y)
                    throw new InvalidOperationException("Portrait must retain its source PNG dimensions (" +
                        sourceSize.x + "x" + sourceSize.y + ") without downsampling: " + path);
                sprites[i] = sprite;
            }
            return sprites;
        }

        private static Vector2Int ReadPngSize(string path)
        {
            // IHDR stores the original dimensions; reading the header does not decode or resample the artwork.
            using var input = new BinaryReader(File.OpenRead(path));
            byte[] header = input.ReadBytes(24);
            if (header.Length != 24 || header[0] != 137 || header[1] != 80 || header[2] != 78 ||
                header[3] != 71 || header[4] != 13 || header[5] != 10 || header[6] != 26 || header[7] != 10 ||
                header[8] != 0 || header[9] != 0 || header[10] != 0 || header[11] != 13 ||
                header[12] != 73 || header[13] != 72 || header[14] != 68 || header[15] != 82)
                throw new InvalidDataException("Invalid PNG header: " + path);
            int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            int height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
                throw new InvalidDataException("PNG dimensions exceed the supported full-resolution texture range: " + path);
            return new Vector2Int(width, height);
        }

        internal static void ConfigurePortrait(GameObject root, Sprite[] sprites)
        {
            if (sprites == null || sprites.Length != States.Length)
                throw new ArgumentException("Exactly six portrait sprites are required.", nameof(sprites));
            var portraits = root.GetComponentsInChildren<NinequeenPrincessPortrait>(true);
            if (portraits.Length != 1)
                throw new InvalidOperationException("Expected exactly one princess portrait in the HUD prefab.");
            NinequeenPrincessPortrait portrait = portraits[0];
            Transform imageTransform = portrait.transform.Find("Portrait Art/Portrait Image");
            Image image = imageTransform != null ? imageTransform.GetComponent<Image>() : null;
            Image underlay = portrait.GetComponent<Image>();
            if (image == null || underlay == null)
                throw new InvalidOperationException("The existing princess portrait subtree is incomplete.");

            // Keep the full drop target and camera-input shield while exposing the real battlefield behind the bust.
            underlay.color = Color.clear;
            underlay.raycastTarget = true;
            underlay.alphaHitTestMinimumThreshold = 0f;
            RectTransform frame = image.rectTransform;
            frame.anchorMin = Vector2.zero;
            frame.anchorMax = Vector2.one;
            frame.pivot = new Vector2(.5f, 0f);
            frame.offsetMin = Vector2.zero;
            frame.offsetMax = Vector2.zero;
            frame.localScale = Vector3.one;
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = Color.white;
            portrait.Author(image, sprites[0]);
            portrait.AuthorExpressions(sprites[0], sprites[1], sprites[2], sprites[3], sprites[4], sprites[5]);
            EditorUtility.SetDirty(portrait);
            EditorUtility.SetDirty(image);
            EditorUtility.SetDirty(underlay);
        }
    }
}
