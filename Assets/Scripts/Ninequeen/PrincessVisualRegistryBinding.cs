using UnityEngine;

namespace Ninequeen.UnityView
{
    [DisallowMultipleComponent]
    public sealed class PrincessVisualRegistryBinding : MonoBehaviour
    {
        [SerializeField] private Sprite hold;
        [SerializeField] private Sprite advance;
        [SerializeField] private Sprite attack;
        [SerializeField] private Sprite retreat;
        [SerializeField] private Sprite defeated;
        [SerializeField] private Material materialTemplate;

        public Texture2D Hold => hold != null ? hold.texture : null;
        public Texture2D Advance => advance != null ? advance.texture : null;
        public Texture2D Attack => attack != null ? attack.texture : null;
        public Texture2D Retreat => retreat != null ? retreat.texture : null;
        public Texture2D Defeated => defeated != null ? defeated.texture : null;
        public Material MaterialTemplate => materialTemplate;

        public bool HasAllPoses => Hold != null && Advance != null && Attack != null &&
            Retreat != null && Defeated != null;

        public Vector2 Pivot
        {
            get
            {
                if (hold == null) return new Vector2(0.5f, 0.03125f);
                Rect rect = hold.rect;
                Vector2 pixels = hold.pivot;
                return new Vector2(pixels.x / rect.width, pixels.y / rect.height);
            }
        }
    }
}
