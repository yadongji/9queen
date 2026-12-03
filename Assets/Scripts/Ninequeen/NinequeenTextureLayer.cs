using UnityEngine;
using UnityEngine.UI;

namespace Ninequeen.UnityView
{
    /// <summary>Hides a textured layer while retaining its materials, textures and resource ownership.</summary>
    [DisallowMultipleComponent]
    public sealed class NinequeenTextureLayer : MonoBehaviour
    {
        [SerializeField] private Renderer[] renderers = System.Array.Empty<Renderer>();
        [SerializeField] private Graphic[] graphics = System.Array.Empty<Graphic>();
        private bool[] rendererStates;
        private bool[] graphicStates;

        public bool IsVisible { get; private set; } = true;

        public void SetTargets(Renderer[] worldTargets, Graphic[] uiTargets)
        {
            bool wasVisible = IsVisible;
            SetVisible(true);
            renderers = worldTargets ?? System.Array.Empty<Renderer>();
            graphics = uiTargets ?? System.Array.Empty<Graphic>();
            SetVisible(wasVisible);
        }

        public void SetVisible(bool visible)
        {
            if (IsVisible == visible) return;
            IsVisible = visible;
            if (!visible)
            {
                if (rendererStates == null || rendererStates.Length != renderers.Length) rendererStates = new bool[renderers.Length];
                if (graphicStates == null || graphicStates.Length != graphics.Length) graphicStates = new bool[graphics.Length];
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null) continue;
                    rendererStates[i] = renderers[i].enabled;
                    renderers[i].enabled = false;
                }
                for (int i = 0; i < graphics.Length; i++)
                {
                    if (graphics[i] == null) continue;
                    graphicStates[i] = graphics[i].enabled;
                    graphics[i].enabled = false;
                }
                return;
            }

            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) renderers[i].enabled = rendererStates[i];
            for (int i = 0; i < graphics.Length; i++)
                if (graphics[i] != null) graphics[i].enabled = graphicStates[i];
        }

        private void OnDestroy() => SetVisible(true);
    }
}
