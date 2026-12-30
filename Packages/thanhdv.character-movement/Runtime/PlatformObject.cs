using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Tells a <see cref="MovingPlatform"/> when its whole object goes off or on. Unity does not tell that to a component that is disabled itself.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class PlatformObject : MonoBehaviour
    {
        internal MovingPlatform Platform { get; set; }

        private void Awake()
        {
            hideFlags = HideFlags.HideInInspector;
        }

        private void OnEnable()
        {
            if (Platform != null && !Platform.enabled)
            {
                Platform.Begin();
            }
        }

        private void OnDisable()
        {
            if (Platform != null && !gameObject.activeInHierarchy)
            {
                Platform.HandBack();
            }
        }
    }
}
