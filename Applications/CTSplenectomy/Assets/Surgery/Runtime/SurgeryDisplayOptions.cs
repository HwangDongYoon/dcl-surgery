using UnityEngine;
namespace DCL.Surgery
{
    // Explicit scene/build selection. Existing scenes without this component retain their default display.
    [DisallowMultipleComponent] public sealed class SurgeryDisplayOptions:MonoBehaviour
    {
        public bool useSourceDisplay;
        public bool useSourceFibreShadows;
        public bool useSourceLighting;
    }
}
