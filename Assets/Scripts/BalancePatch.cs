using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using XLua;

namespace Emberwatch
{
    internal static class BalancePatch
    {
        private const string FileName = "emberwatch_balance.lua";
        private const string ManifestName = "patch_manifest.json";

        public static string OverridePath => Path.Combine(Application.persistentDataPath, "Patches", FileName);
        public static string OverrideFolder => Path.Combine(Application.persistentDataPath, "Patches");

        public static Balance ReadBase()
        {
            TextAsset asset = Resources.Load<TextAsset>("emberwatch_balance");
            if (asset == null)
                throw new InvalidOperationException("Missing emberwatch_balance.json");

            return JsonUtility.FromJson<Balance>(asset.text);
        }

        public static bool TryLoad(out Balance balance, out string status)
        {
            balance = null;
            try
            {
                if (!TryResolvePatch(out string path, out string note))
                {
                    status = note;
                    balance = ReadBase();
                    return true;
                }

                using (var lua = new LuaEnv())
                {
                    object[] result = lua.DoString(File.ReadAllText(path), "@" + path);
                    try
                    {
                        if (result == null || result.Length != 1 || !(result[0] is LuaTable patch))
                            throw new InvalidDataException("补丁须返回一张 Lua 表。");
                        if (patch.Get<int>("schema") != 1)
                            throw new InvalidDataException("补丁 schema 须为 1。");

                        Balance candidate = ReadBase();
                        Apply(candidate, patch);
                        _ = new RunState(candidate);
                        string revision = patch.Get<string>("revision");
                        status = "xLua · " + (string.IsNullOrWhiteSpace(revision) ? "local" : revision) + note;
                        balance = candidate;
                        return true;
                    }
                    finally
                    {
                        if (result != null)
                        {
                            foreach (object item in result)
                                (item as IDisposable)?.Dispose();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Emberwatch xLua patch: " + ex.Message);
                status = "补丁读取失败，沿用上次有效配置";
                return false;
            }
        }

        /// <summary>
        /// 决定使用哪份补丁：玩家目录优先，其次随包目录；有清单时先校验哈希。
        /// </summary>
        private static bool TryResolvePatch(out string path, out string note)
        {
            path = null;
            note = string.Empty;
            string[] roots =
            {
                OverrideFolder,
                Path.Combine(Application.streamingAssetsPath, "Patches")
            };

            foreach (string root in roots)
            {
                string candidate = Path.Combine(root, FileName);
                if (!File.Exists(candidate))
                    continue;

                string manifest = Path.Combine(root, ManifestName);
                if (File.Exists(manifest) && !VerifyManifest(root, manifest, out string reason))
                {
                    note = " · 校验未通过，已跳过";
                    Debug.LogWarning("Emberwatch hotfix skipped: " + reason);
                    continue;
                }

                if (File.Exists(manifest))
                    note = " · 已验证";
                path = candidate;
                return true;
            }

            note = "使用内置配置";
            return false;
        }

        private static bool VerifyManifest(string root, string manifestPath, out string reason)
        {
            reason = string.Empty;
            try
            {
                var manifest = JsonUtility.FromJson<ManifestFile>(File.ReadAllText(manifestPath));
                if (manifest?.entries == null)
                {
                    reason = "清单格式无效";
                    return false;
                }

                var byFile = new Dictionary<string, ManifestFile.Entry>(StringComparer.OrdinalIgnoreCase);
                foreach (ManifestFile.Entry entry in manifest.entries)
                {
                    if (entry != null && !string.IsNullOrEmpty(entry.file))
                        byFile[entry.file.Replace('\\', '/')] = entry;
                }

                foreach (KeyValuePair<string, ManifestFile.Entry> pair in byFile)
                {
                    string target = Path.Combine(root, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(target))
                    {
                        reason = "缺少清单内文件 " + pair.Key;
                        return false;
                    }
                    if (!string.Equals(Sha256(target), pair.Value.sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        reason = "哈希不匹配 " + pair.Key;
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                reason = "清单解析失败：" + ex.Message;
                return false;
            }
        }

        private static string Sha256(string path)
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
        private sealed class ManifestFile
        {
            // JsonUtility 通过反射填充字段；字段保持公开以便序列化，构造函数仅用于消除编译告警。
            public int format;
            public string generatedUtc;
            public Entry[] entries;

            private ManifestFile()
            {
                generatedUtc = string.Empty;
                entries = Array.Empty<Entry>();
            }

            [Serializable]
            public sealed class Entry
            {
                public string file;
                public string sha256;
                public int bytes;

                private Entry()
                {
                    file = string.Empty;
                    sha256 = string.Empty;
                }
            }
        }

        private static void Apply(Balance balance, LuaTable patch)
        {
            Assign(patch, "startingGold", ref balance.startingGold);
            Assign(patch, "startingHealth", ref balance.startingHealth);
            Assign(patch, "rewardGold", ref balance.rewardGold);
            Assign(patch, "rewardHealth", ref balance.rewardHealth);
            Assign(patch, "rewardDamagePercent", ref balance.rewardDamagePercent);

            using (LuaTable units = patch.Get<LuaTable>("units"))
            {
                if (units != null)
                {
                    foreach (UnitSpec unit in balance.units)
                    {
                        using (LuaTable changes = units.Get<LuaTable>(unit.id))
                        {
                            if (changes == null)
                                continue;
                            Assign(changes, "cost", ref unit.cost);
                            Assign(changes, "health", ref unit.health);
                            Assign(changes, "damage", ref unit.damage);
                            Assign(changes, "range", ref unit.range);
                            Assign(changes, "interval", ref unit.interval);
                            Assign(changes, "splash", ref unit.splash);
                            Assign(changes, "traitPower", ref unit.traitPower);
                        }
                    }
                }
            }

            using (LuaTable enemies = patch.Get<LuaTable>("enemies"))
            {
                if (enemies != null)
                {
                    foreach (EnemySpec enemy in balance.enemies)
                    {
                        using (LuaTable changes = enemies.Get<LuaTable>(enemy.id))
                        {
                            if (changes == null)
                                continue;
                            Assign(changes, "health", ref enemy.health);
                            Assign(changes, "damage", ref enemy.damage);
                            Assign(changes, "gateDamage", ref enemy.gateDamage);
                            Assign(changes, "speed", ref enemy.speed);
                            Assign(changes, "interval", ref enemy.interval);
                            Assign(changes, "range", ref enemy.range);
                            Assign(changes, "armor", ref enemy.armor);
                        }
                    }
                }
            }

            using (LuaTable waves = patch.Get<LuaTable>("waves"))
            {
                if (waves == null)
                    return;
                for (int index = 0; index < balance.waves.Length; index++)
                {
                    waves.Get(index + 1, out LuaTable changes);
                    using (changes)
                    {
                        if (changes == null)
                            continue;
                        WaveSpec wave = balance.waves[index];
                        Assign(changes, "clearGold", ref wave.clearGold);
                        Assign(changes, "spawnInterval", ref wave.spawnInterval);
                        Assign(changes, "healthScale", ref wave.healthScale);

                        // 编成：waves[n].roster = { runner = 12, brute = 3 }
                        using (LuaTable roster = changes.Get<LuaTable>("roster"))
                        {
                            if (roster == null)
                                continue;
                            foreach (RosterEntry entry in wave.roster)
                            {
                                object value = roster.Get<object>(entry.id);
                                if (value == null)
                                    continue;
                                entry.count = ToInt(entry.id, value);
                            }
                        }
                    }
                }
            }
        }

        private static void Assign(LuaTable table, string key, ref int destination)
        {
            object value = table.Get<object>(key);
            if (value == null)
                return;
            destination = ToInt(key, value);
        }

        private static void Assign(LuaTable table, string key, ref float destination)
        {
            object value = table.Get<object>(key);
            if (value == null)
                return;
            double number = Number(key, value);
            if (number < -float.MaxValue || number > float.MaxValue)
                throw new InvalidDataException(key + " 超出范围。");
            destination = (float)number;
        }

        private static int ToInt(string key, object value)
        {
            double number = Number(key, value);
            if (number < int.MinValue || number > int.MaxValue || number != Math.Truncate(number))
                throw new InvalidDataException(key + " 须为整数。");
            return (int)number;
        }

        private static double Number(string key, object value)
        {
            if (!(value is double) && !(value is float) && !(value is long) && !(value is int))
            {
                (value as IDisposable)?.Dispose();
                throw new InvalidDataException(key + " 须为数字。");
            }
            double number = Convert.ToDouble(value);
            if (double.IsNaN(number) || double.IsInfinity(number))
                throw new InvalidDataException(key + " 须为有限数字。");
            return number;
        }
    }
}
