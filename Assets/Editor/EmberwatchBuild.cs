using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Emberwatch
{
    public static class EmberwatchBuild
    {
        [MenuItem("Emberwatch/Build Windows x64")]
        public static void Windows()
        {
            PlayerSettings.companyName = "Emberwatch";
            PlayerSettings.productName = "Emberwatch";
            const string version = "0.2.0";
            PlayerSettings.bundleVersion = version;
            PlayerSettings.defaultScreenWidth = 1440;
            PlayerSettings.defaultScreenHeight = 810;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            AssetDatabase.SaveAssets();

            string output = Path.Combine("Builds", "Windows-" + version, "Emberwatch.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Emberwatch.unity" },
                target = BuildTarget.StandaloneWindows64,
                locationPathName = output
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Emberwatch Windows build " + report.summary.result);
            File.Copy("Assets/ThirdParty/xLua/LICENSE.TXT", Path.Combine(Path.GetDirectoryName(output), "Third-Party-xLua.txt"), true);
            Debug.Log("Emberwatch Windows build: " + Path.GetFullPath(output));
        }
    }
}
