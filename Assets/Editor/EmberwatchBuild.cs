using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Emberwatch
{
    /// <summary>
    /// 构建入口。版本号、产品名、分辨率等全部来自 ProjectSettings/build-config.yaml，
    /// 保证编辑器菜单与 CI 批处理构建产出完全一致的包。
    /// </summary>
    public static class EmberwatchBuild
    {
        private const string ConfigPath = "ProjectSettings/build-config.yaml";

        [MenuItem("Emberwatch/Build Windows x64")]
        public static void Windows()
        {
            BuildConfig config = BuildConfig.Load(ConfigPath);
            Apply(config);

            string output = Path.Combine(config.outputRoot, "Windows-" + config.version, "Emberwatch.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { config.scene },
                target = BuildTarget.StandaloneWindows64,
                locationPathName = output,
                options = BuildOptions.None
            });

            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Emberwatch Windows build " + report.summary.result);

            string buildDir = Path.GetDirectoryName(output);
            File.Copy("Assets/ThirdParty/xLua/LICENSE.TXT", Path.Combine(buildDir, "Third-Party-xLua.txt"), true);
            WriteBuildInfo(buildDir, config, report);
            Debug.Log("Emberwatch Windows build: " + Path.GetFullPath(output));
        }

        /// <summary>批处理入口：Unity -batchmode -executeMethod Emberwatch.EmberwatchBuild.WindowsBatch</summary>
        public static void WindowsBatch()
        {
            try
            {
                Windows();
            }
            catch (Exception ex)
            {
                Debug.LogError("Emberwatch build failed: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>供 CI 读取版本号，不触发构建。</summary>
        public static void PrintVersion()
        {
            BuildConfig config = BuildConfig.Load(ConfigPath);
            Debug.Log("EMBERWATCH_VERSION=" + config.version);
        }

        private static void Apply(BuildConfig config)
        {
            PlayerSettings.companyName = config.companyName;
            PlayerSettings.productName = config.productName;
            PlayerSettings.bundleVersion = config.version;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, config.bundleIdentifier);
            PlayerSettings.defaultScreenWidth = config.width;
            PlayerSettings.defaultScreenHeight = config.height;
            PlayerSettings.fullScreenMode = config.fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            var apis = new List<GraphicsDeviceType>();
            foreach (string api in config.graphicsApis)
            {
                if (Enum.TryParse(api, out GraphicsDeviceType parsed))
                    apis.Add(parsed);
            }
            if (apis.Count == 0)
                apis.Add(GraphicsDeviceType.Direct3D11);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, apis.ToArray());
            AssetDatabase.SaveAssets();
        }

        private static void WriteBuildInfo(string buildDir, BuildConfig config, BuildReport report)
        {
            var info = new StringBuilder();
            info.AppendLine("Emberwatch build manifest");
            info.AppendLine("version=" + config.version);
            info.AppendLine("unity=" + Application.unityVersion);
            info.AppendLine("builtUtc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            info.AppendLine("scenes=" + config.scene);
            info.AppendLine("sizeMb=" + (report.summary.totalSize / (1024f * 1024f)).ToString("F1", CultureInfo.InvariantCulture));
            info.AppendLine("result=" + report.summary.result);
            File.WriteAllText(Path.Combine(buildDir, "build-info.txt"), info.ToString(), new UTF8Encoding(false));
        }
    }

    [Serializable]
    internal sealed class BuildConfig
    {
        public string version = "0.0.0";
        public string productName = "Emberwatch";
        public string companyName = "Emberwatch";
        public string bundleIdentifier = "com.emberwatch.game";
        public string scene = "Assets/Scenes/Emberwatch.unity";
        public string outputRoot = "Builds";
        public string target = "StandaloneWindows64";
        public List<string> graphicsApis = new List<string> { "Direct3D11" };
        public int width = 1440;
        public int height = 810;
        public bool fullscreen;

        /// <summary>
        /// 极简 YAML 读取：只支持本工程用到的扁平 key: value 与简单列表，
        /// 避免为了一份构建配置引入额外依赖。
        /// </summary>
        public static BuildConfig Load(string path)
        {
            var config = new BuildConfig();
            if (!File.Exists(path))
            {
                Debug.LogWarning("Build config missing, using defaults: " + path);
                return config;
            }

            string currentList = null;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0 || line.TrimStart().StartsWith("#"))
                    continue;

                if (line.StartsWith("  - ") && currentList != null)
                {
                    string item = line.Substring(4).Trim();
                    if (currentList == "graphicsApis")
                        config.graphicsApis.Add(item);
                    continue;
                }

                int colon = line.IndexOf(':');
                if (colon <= 0)
                    continue;
                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                if (value.Length == 0)
                {
                    currentList = key;
                    continue;
                }
                currentList = null;
                switch (key)
                {
                    case "version": config.version = value; break;
                    case "productName": config.productName = value; break;
                    case "companyName": config.companyName = value; break;
                    case "bundleIdentifier": config.bundleIdentifier = value; break;
                    case "scene": config.scene = value; break;
                    case "outputRoot": config.outputRoot = value; break;
                    case "target": config.target = value; break;
                    case "width": int.TryParse(value, out config.width); break;
                    case "height": int.TryParse(value, out config.height); break;
                    case "fullscreen": bool.TryParse(value, out config.fullscreen); break;
                }
            }

            return config;
        }
    }
}
