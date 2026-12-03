using UnityEngine;

namespace Ninequeen.UnityView
{
    [DisallowMultipleComponent]
    public sealed class UnitVisualRegistryBinding : MonoBehaviour
    {
        [SerializeField] private UnitVisualRegistry registry;

        public UnitVisualRegistry Registry => registry;
    }
}
