using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Moves every character in one go. With a FixedUpdate of their own, other scripts or a physics step could run while
    /// some have moved and others have not.
    /// </summary>
    internal sealed class MoverRunner : MonoBehaviour
    {
        private static readonly List<CharacterMover> Movers = new();
        private static MoverRunner instance;

        public static void Add(CharacterMover mover)
        {
            if (instance == null)
            {
                GameObject go = new("CharacterMover.Runner") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                instance = go.AddComponent<MoverRunner>();
            }

            Movers.Add(mover);
        }

        public static void Remove(CharacterMover mover)
        {
            Movers.Remove(mover);
        }

        private void FixedUpdate()
        {
            foreach (CharacterMover mover in Movers)
            {
                mover.Tick();
            }

            foreach (CharacterMover mover in Movers)
            {
                mover.CommitPose();
            }
        }
    }
}
