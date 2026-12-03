using System;
using System.Collections.Generic;
using System.IO;
using Ninequeen.UnityView;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Ninequeen.EditorTools
{
    public static class NinequeenBundleBuilder
    {
        internal const string BattleScene = "Assets/Scenes/NinequeenBattle.unity";
        private const string HudBundle = "ninequeen-hud";
        private const string WorldBundle = "ninequeen-world";
        private const string RulesBundle = "ninequeen-data";
        private const string ArtBundle = "ninequeen-art";

        internal static string OutputDirectory(BuildTarget target) =>
            Path.GetFullPath(Path.Combine("Library", NinequeenResources.BundleFolder, target.ToString()));

        [MenuItem("Tools/9queen/Build AssetBundles")]
        public static void BuildActiveTarget()
        {
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            Build(OutputDirectory(target), target);
        }

        [MenuItem("Tools/9queen/Build Windows Player")]
        public static void BuildWindowsPlayerFromMenu()
        {
            string output = EditorUtility.SaveFilePanel("Build 9queen Windows Player", "", "Ninequeen", "exe");
            if (!string.IsNullOrEmpty(output)) BuildWindowsPlayer(output);
        }

        public static BuildReport BuildWindowsPlayer(string outputExecutable)
        {
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            outputExecutable = Path.GetFullPath(outputExecutable);
            Directory.CreateDirectory(Path.GetDirectoryName(outputExecutable));
            string bundles = OutputDirectory(target);
            Build(bundles, target);
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                target = target,
                scenes = new[] { BattleScene },
                locationPathName = outputExecutable,
                assetBundleManifestPath = Path.Combine(bundles, Path.GetFileName(bundles) + ".manifest"),
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"Ninequeen player build ended with {report.summary.result}.");
            return report;
        }

        public static void WindowsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-ninequeen-player-output");
                if (index < 0 || index + 1 == args.Length || string.IsNullOrWhiteSpace(args[index + 1]) ||
                    Path.GetExtension(args[index + 1]) != ".exe")
                    throw new ArgumentException("Use -ninequeen-player-output with an explicit Windows player .exe path.");
                BuildWindowsPlayer(args[index + 1]);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        public static void Build(string outputDirectory, BuildTarget target)
        {
            if (BuildPipeline.GetBuildTargetGroup(target) != BuildTargetGroup.Standalone)
                throw new BuildFailedException("Ninequeen's local AssetBundle loader requires a standalone desktop target.");

            string folder = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(folder);
            var locations = new[]
            {
                Location("NinequeenPrefab/Hud", HudBundle, "Assets/Resources/NinequeenPrefab/Hud.prefab"),
                Location("NinequeenPrefab/BattleWorld", WorldBundle, "Assets/Resources/NinequeenPrefab/BattleWorld.prefab"),
                Location("9queen/factions", RulesBundle, "Assets/Resources/9queen/factions.json"),
                Location("9queen/demo_prologue", RulesBundle, "Assets/Resources/9queen/demo_prologue.json"),
                Location("9queen/adventure_18y", RulesBundle, "Assets/Resources/9queen/adventure_18y.json"),
            };
            var entries = new[]
            {
                Bundle(HudBundle, locations[0].asset),
                Bundle(WorldBundle, locations[1].asset),
                Bundle(RulesBundle, locations[2].asset, locations[3].asset, locations[4].asset),
                Bundle(ArtBundle, "Assets/Scripts/Ninequeen/Resources/NinequeenGreybox.mat",
                    "Assets/Scripts/Ninequeen/Resources/NinequeenUnitVisual.mat",
                    "Assets/Scripts/Ninequeen/Resources/NinequeenUnitVisualRegistry.asset"),
            };
            foreach (AssetBundleBuild entry in entries)
                foreach (string path in entry.assetNames)
                    if (AssetDatabase.LoadMainAssetAtPath(path) == null)
                        throw new BuildFailedException($"Ninequeen bundle source asset is missing: {path}");

            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(folder, entries,
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, target);
            if (manifest == null) throw new BuildFailedException("Ninequeen AssetBundle build failed.");
            foreach (NinequeenBundleLocation location in locations)
            {
                location.dependencies = manifest.GetAllDependencies(location.bundle);
                location.asset = location.asset.ToLowerInvariant();
            }

            var catalog = new NinequeenBundleCatalog { assets = locations };
            File.WriteAllText(Path.Combine(folder, NinequeenBundleCatalog.FileName), JsonUtility.ToJson(catalog, true));
            Debug.Log($"Ninequeen AssetBundles built for {target}: {folder}");
        }

        private static NinequeenBundleLocation Location(string path, string bundle, string file) =>
            new NinequeenBundleLocation { path = path, bundle = bundle, asset = file };

        private static AssetBundleBuild Bundle(string name, params string[] assets) =>
            new AssetBundleBuild { assetBundleName = name, assetNames = assets };
    }

    public sealed class NinequeenBundlePackaging : BuildPlayerProcessor
    {
        public override void PrepareForBuild(BuildPlayerContext context)
        {
            BuildPlayerOptions options = context.BuildPlayerOptions;
            if (options.scenes == null || !Array.Exists(options.scenes, scene => scene == NinequeenBundleBuilder.BattleScene)) return;

            string directory = NinequeenBundleBuilder.OutputDirectory(options.target);
            string catalogPath = Path.Combine(directory, NinequeenBundleCatalog.FileName);
            if (!File.Exists(catalogPath))
                throw new BuildFailedException("Build Ninequeen AssetBundles before building this scene (Tools > 9queen).");

            NinequeenBundleCatalog catalog = JsonUtility.FromJson<NinequeenBundleCatalog>(File.ReadAllText(catalogPath));
            if (catalog == null || catalog.version != NinequeenBundleCatalog.CurrentVersion || catalog.assets == null)
                throw new BuildFailedException("The Ninequeen AssetBundle catalog is invalid. Rebuild Ninequeen AssetBundles.");

            var files = new HashSet<string>(StringComparer.Ordinal) { NinequeenBundleCatalog.FileName };
            foreach (NinequeenBundleLocation location in catalog.assets)
            {
                files.Add(location.bundle);
                files.UnionWith(location.dependencies);
            }
            foreach (string name in files)
            {
                string file = Path.Combine(directory, name);
                if (!File.Exists(file)) throw new BuildFailedException($"Missing Ninequeen bundle '{file}'. Rebuild Ninequeen AssetBundles.");
                context.AddAdditionalPathToStreamingAssets(file, NinequeenResources.BundleFolder + "/" + name);
            }
        }
    }
}
