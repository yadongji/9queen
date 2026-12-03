using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ninequeen.UnityView
{
    [CreateAssetMenu(menuName = "Ninequeen/Unit Visual Registry")]
    public sealed class UnitVisualRegistry : ScriptableObject
    {
        [Serializable]
        public sealed class UnitVisual
        {
            [SerializeField] private string cardId;
            [SerializeField, Min(0.01f)] private float worldSize = 0.84f;
            [SerializeField] private Texture2D hold;
            [SerializeField] private Texture2D run;
            [SerializeField] private Texture2D attack;
            [SerializeField] private Texture2D defeated;

            public string CardId => cardId;
            public float WorldSize => worldSize;
            public Texture2D Hold => hold;
            public Texture2D Run => run;
            public Texture2D Attack => attack;
            public Texture2D Defeated => defeated;
        }

        [Serializable]
        public sealed class RebelVisual
        {
            [SerializeField] private string cardId;
            [SerializeField] private string unitCardId;
            [SerializeField, Min(0.01f)] private float worldScale = 1f;

            public string CardId => cardId;
            public string UnitCardId => unitCardId;
            public float WorldScale => worldScale;
        }

        [SerializeField] private UnitVisual[] entries = Array.Empty<UnitVisual>();
        [SerializeField] private RebelVisual[] rebelVisuals = Array.Empty<RebelVisual>();
        [SerializeField] private Sprite boltSprite;
        [SerializeField] private Material materialTemplate;

        private Dictionary<string, UnitVisual> byCardId;

        public IReadOnlyList<UnitVisual> Entries => entries;
        public IReadOnlyList<RebelVisual> RebelVisuals => rebelVisuals;
        public Sprite BoltSprite => boltSprite;
        public Texture2D BoltTexture => boltSprite != null ? boltSprite.texture : null;
        public Material MaterialTemplate => materialTemplate;

        public bool TryGet(string cardId, out UnitVisual visual)
        {
            visual = null;
            return !string.IsNullOrEmpty(cardId) && byCardId.TryGetValue(cardId, out visual);
        }

        private void OnEnable()
        {
            RebuildIndex();
        }

        private void OnValidate()
        {
            RebuildIndex();
        }

        private void RebuildIndex()
        {
            var index = new Dictionary<string, UnitVisual>(entries.Length, StringComparer.Ordinal);
            foreach (UnitVisual entry in entries)
            {
                if (entry != null && !string.IsNullOrEmpty(entry.CardId))
                    index[entry.CardId] = entry;
            }
            byCardId = index;
        }
    }
}
