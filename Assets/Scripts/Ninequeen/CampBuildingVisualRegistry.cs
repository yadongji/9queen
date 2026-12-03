using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ninequeen.UnityView
{
    [CreateAssetMenu(menuName = "Ninequeen/Camp Building Visual Registry")]
    public sealed class CampBuildingVisualRegistry : ScriptableObject
    {
        [Serializable]
        public sealed class BuildingVisual
        {
            [SerializeField] private string cardId;
            [SerializeField, Range(.1f, 4f)] private float worldWidth = 3.45f;
            [SerializeField, Range(.1f, 4f)] private float worldHeight = 3.1f;
            [SerializeField] private Texture2D[] levels = new Texture2D[3];

            public string CardId => cardId;
            public float WorldWidth => worldWidth;
            public float WorldHeight => worldHeight;
            public IReadOnlyList<Texture2D> Levels => levels;

            public Texture2D TextureForLevel(int level)
            {
                int index = Mathf.Clamp(level, 1, 3) - 1;
                return levels != null && index < levels.Length ? levels[index] : null;
            }
        }

        [SerializeField] private BuildingVisual[] entries = Array.Empty<BuildingVisual>();
        private Dictionary<string, BuildingVisual> byCardId;

        public IReadOnlyList<BuildingVisual> Entries => entries;

        public bool TryGet(string cardId, int level, out Texture2D texture)
        {
            texture = null;
            if (string.IsNullOrEmpty(cardId) || byCardId == null || !byCardId.TryGetValue(cardId, out BuildingVisual visual))
                return false;
            texture = visual.TextureForLevel(level);
            return texture != null;
        }

        private void OnEnable() => RebuildIndex();
        private void OnValidate() => RebuildIndex();

        private void RebuildIndex()
        {
            var index = new Dictionary<string, BuildingVisual>(entries.Length, StringComparer.Ordinal);
            foreach (BuildingVisual visual in entries)
                if (visual != null && !string.IsNullOrEmpty(visual.CardId)) index[visual.CardId] = visual;
            byCardId = index;
        }
    }
}
