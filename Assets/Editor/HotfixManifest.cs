using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Emberwatch
{
    /// <summary>
    /// xLua 热更资源清单工具。
    /// 把 StreamingAssets/Patches 下的 Lua 文件整理成带 SHA-256 的清单，
    /// 运行时按清单校验后再加载，避免半截文件或版本错配导致的对局异常。
    /// </summary>
    public static class HotfixManifest
    {
        public const string PatchFolder = "Assets/StreamingAssets/Patches";
        public const string ManifestName = "patch_manifest.json";

        [MenuItem("Emberwatch/Hotfix/Rebuild Patch Manifest")]
        public static void Rebuild()
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), PatchFolder);
            if (!Directory.Exists(folder))
            {
                Debug.LogWarning("Patch folder missing: " + folder);
                return;
            }

            var entries = new List<ManifestEntry>();
            foreach (string file in Directory.GetFiles(folder, "*.lua", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                entries.Add(new ManifestEntry
                {
                    file = relative,
                    sha256 = Hash(file),
                    bytes = (int)new FileInfo(file).Length
                });
            }

            entries.Sort((a, b) => string.CompareOrdinal(a.file, b.file));
            var manifest = new Manifest
            {
                format = 1,
                generatedUtc = DateTime.UtcNow.ToString("O"),
                entries = entries.ToArray()
            };

            string json = JsonUtility.ToJson(manifest, true);
            File.WriteAllText(Path.Combine(folder, ManifestName), json, new UTF8Encoding(false));
            AssetDatabase.Refresh();
            Debug.Log($"Emberwatch hotfix manifest: {entries.Count} lua file(s), {json.Length} bytes.");
        }

        [MenuItem("Emberwatch/Hotfix/Verify Patches")]
        public static void Verify()
        {
            string folder = Path.Combine(Directory.GetCurrentDirectory(), PatchFolder);
            string manifestPath = Path.Combine(folder, ManifestName);
            if (!File.Exists(manifestPath))
            {
                Debug.LogError("Manifest missing. Run Emberwatch > Hotfix > Rebuild Patch Manifest first.");
                return;
            }

            Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath));
            int failures = 0;
            foreach (ManifestEntry entry in manifest.entries)
            {
                string path = Path.Combine(folder, entry.file.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path))
                {
                    Debug.LogError("Patch missing: " + entry.file);
                    failures++;
                    continue;
                }
                if (!string.Equals(Hash(path), entry.sha256, StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogError("Patch hash mismatch: " + entry.file);
                    failures++;
                }
            }

            if (failures == 0)
                Debug.Log($"Emberwatch hotfix: {manifest.entries.Length} patch file(s) verified.");
            else
                Debug.LogError($"Emberwatch hotfix: {failures} patch file(s) failed verification.");
        }

        /// <summary>把热更目录打成可以直接发给玩家的 zip，附带清单。</summary>
        [MenuItem("Emberwatch/Hotfix/Export Patch Package")]
        public static void ExportPackage()
        {
            Rebuild();
            string folder = Path.Combine(Directory.GetCurrentDirectory(), PatchFolder);
            BuildConfig config = BuildConfig.Load(Path.Combine(Directory.GetCurrentDirectory(), "ProjectSettings/build-config.yaml"));
            string output = Path.Combine(Directory.GetCurrentDirectory(), "Builds", "patches",
                $"emberwatch-patch-{config.version}.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            if (File.Exists(output))
                File.Delete(output);

            string staging = Path.Combine(Path.GetTempPath(), "emberwatch-hotfix-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                CopyLua(folder, staging);
                System.IO.Compression.ZipFile.CreateFromDirectory(staging, output);
                Debug.Log("Emberwatch hotfix package: " + output);
            }
            finally
            {
                Directory.Delete(staging, true);
            }
        }

        private static void CopyLua(string source, string destination)
        {
            foreach (string file in Directory.GetFiles(source, "*.lua", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(source, file);
                string target = Path.Combine(destination, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, true);
            }
            foreach (string file in Directory.GetFiles(source, "*.json", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(source, file);
                string target = Path.Combine(destination, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, true);
            }
        }

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] digest = sha.ComputeHash(stream);
                var text = new StringBuilder(digest.Length * 2);
                foreach (byte value in digest)
                    text.Append(value.ToString("x2"));
                return text.ToString();
            }
        }

        [Serializable]
        public sealed class Manifest
        {
            public int format;
            public string generatedUtc;
            public ManifestEntry[] entries;
        }

        [Serializable]
        public sealed class ManifestEntry
        {
            public string file;
            public string sha256;
            public int bytes;
        }
    }
}
