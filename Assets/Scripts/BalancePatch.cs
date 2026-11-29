using System;
using System.IO;
using UnityEngine;
using XLua;

namespace Emberwatch
{
    internal static class BalancePatch
    {
        private const string FileName = "emberwatch_balance.lua";

        public static string OverridePath => Path.Combine(Application.persistentDataPath, "Patches", FileName);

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
                string path = File.Exists(OverridePath)
                    ? OverridePath
                    : Path.Combine(Application.streamingAssetsPath, "Patches", FileName);
                if (!File.Exists(path))
                {
                    status = "使用内置配置";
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
                        status = "xLua · " + (string.IsNullOrWhiteSpace(revision) ? "local" : revision);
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

        private static void Apply(Balance balance, LuaTable patch)
        {
            Assign(patch, "startingGold", ref balance.startingGold);
            Assign(patch, "startingHealth", ref balance.startingHealth);
            Assign(patch, "rewardGold", ref balance.rewardGold);
            Assign(patch, "rewardHealth", ref balance.rewardHealth);
            Assign(patch, "rewardDamagePercent", ref balance.rewardDamagePercent);
            ApplyEnemy(balance.runner, patch, "runner");
            ApplyEnemy(balance.brute, patch, "brute");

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
                        Assign(changes, "runners", ref wave.runners);
                        Assign(changes, "brutes", ref wave.brutes);
                        Assign(changes, "clearGold", ref wave.clearGold);
                        Assign(changes, "spawnInterval", ref wave.spawnInterval);
                        Assign(changes, "healthScale", ref wave.healthScale);
                    }
                }
            }
        }

        private static void ApplyEnemy(EnemySpec enemy, LuaTable patch, string key)
        {
            using (LuaTable changes = patch.Get<LuaTable>(key))
            {
                if (changes == null)
                    return;
                if (enemy == null)
                    throw new InvalidDataException("配置缺少 " + key + " 的基础数据。");
                Assign(changes, "health", ref enemy.health);
                Assign(changes, "damage", ref enemy.damage);
                Assign(changes, "gateDamage", ref enemy.gateDamage);
                Assign(changes, "speed", ref enemy.speed);
                Assign(changes, "interval", ref enemy.interval);
            }
        }

        private static void Assign(LuaTable table, string key, ref int destination)
        {
            object value = table.Get<object>(key);
            if (value == null)
                return;
            double number = Number(key, value);
            if (number < int.MinValue || number > int.MaxValue || number != Math.Truncate(number))
                throw new InvalidDataException(key + " 须为整数。");
            destination = (int)number;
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
