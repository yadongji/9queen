using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ninequeen.EditorTools
{
    [InitializeOnLoad]
    internal static class NinequeenGameViewFit
    {
        private const string BattleScene = "Assets/Scenes/NinequeenBattle.unity";
        private const string FitMenu = "Tools/9queen/Fit Game View Preview";
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        // Unity exposes the Game View zoom through editor internals, separate from the rendered resolution.
        private static readonly Type GameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
        private static readonly PropertyInfo Viewport = GameViewType?.GetProperty("viewInWindow", Instance);
        private static readonly PropertyInfo RenderSize = GameViewType?.GetProperty("targetRenderSize", Instance);
        private static readonly PropertyInfo SizeIndex = GameViewType?.GetProperty("selectedSizeIndex", Instance);
        private static readonly PropertyInfo PreviewRect = GameViewType?.GetProperty("targetInView", Instance);
        private static readonly PropertyInfo MinimumScale = GameViewType?.GetProperty("minScale", Instance);
        private static readonly MethodInfo ConfigureZoom = GameViewType?.GetMethod("ConfigureZoomArea", Instance);
        private static readonly MethodInfo SnapZoom = GameViewType?.GetMethod("SnapZoom", Instance);
        private static readonly MethodInfo CenterZoom = GameViewType?.GetMethod("EnforceZoomAreaConstraints", Instance);
        private static readonly Dictionary<int, (Rect Viewport, Vector2 RenderSize, int SizeIndex)> FittedViews = new();
        private static double nextUpdate;

        static NinequeenGameViewFit()
        {
            if (!Application.isBatchMode && Supported)
                EditorApplication.update += WatchPreviews;
        }

        private static bool Supported => Viewport != null && RenderSize != null && SizeIndex != null && PreviewRect != null &&
            MinimumScale != null && ConfigureZoom != null && SnapZoom != null && CenterZoom != null;

        private static bool IsBattleScene() => SceneManager.GetActiveScene().path == BattleScene;

        private static void WatchPreviews()
        {
            if (!EditorApplication.isPlaying || !IsBattleScene())
            {
                FittedViews.Clear();
                nextUpdate = 0;
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            if (now < nextUpdate) return;
            nextUpdate = now + 0.15;
            FitOpenViews(onlyChanged: true);
        }

        [MenuItem(FitMenu)]
        private static void FitFromMenu() => FitOpenViews(onlyChanged: false);

        [MenuItem(FitMenu, true)]
        private static bool CanFitFromMenu() => Supported && IsBattleScene();

        private static void FitOpenViews(bool onlyChanged)
        {
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll(GameViewType))
            {
                var geometry = (Viewport: (Rect)Viewport.GetValue(window), RenderSize: (Vector2)RenderSize.GetValue(window),
                    SizeIndex: (int)SizeIndex.GetValue(window));
                if (geometry.Viewport.width <= 0f || geometry.Viewport.height <= 0f ||
                    geometry.RenderSize.x <= 0f || geometry.RenderSize.y <= 0f)
                    continue;
                int id = window.GetInstanceID();
                if (onlyChanged && FittedViews.TryGetValue(id, out var previous) && previous == geometry) continue;

                ConfigureZoom.Invoke(window, null);
                SnapZoom.Invoke(window, new[] { MinimumScale.GetValue(window) });
                CenterZoom.Invoke(window, null);
                window.Repaint();
                FittedViews[id] = geometry;
            }
        }

        internal static bool TryGetPreviewBounds(EditorWindow window, out Rect viewport, out Rect preview)
        {
            viewport = preview = default;
            if (!Supported || window == null || !GameViewType.IsInstanceOfType(window)) return false;
            // Unity draws the scaled frame in a group whose origin is the drawable panel below the toolbar.
            viewport = new Rect(Vector2.zero, ((Rect)Viewport.GetValue(window)).size);
            preview = (Rect)PreviewRect.GetValue(window);
            return viewport.width > 0f && viewport.height > 0f && preview.width > 0f && preview.height > 0f;
        }
    }
}
