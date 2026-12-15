using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public readonly struct MovementResult
    {
        public readonly Vector3 ActualDisplacement;

        /// <summary>Persistent self velocity after collisions. Never contains carry.</summary>
        public readonly Vector3 ResolvedVelocity;
        public readonly bool IntentBlocked;

        /// <summary>Walkable collider under the character at the end of the tick, or null.</summary>
        public readonly Collider Support;

        /// <summary>
        /// No support, yet no way down either: the character hangs between faces that are all too steep, and cannot jump.
        /// Steering may free it. If it stays wedged, it is up to the game to help, for example with an impulse.
        /// </summary>
        public readonly bool Wedged;

        internal readonly Vector3 ResolvedSideVelocity;

        internal MovementResult(Vector3 actualDisplacement, Vector3 resolvedVelocity, bool intentBlocked, Collider support, bool wedged, Vector3 resolvedSideVelocity)
        {
            ActualDisplacement = actualDisplacement;
            ResolvedVelocity = resolvedVelocity;
            IntentBlocked = intentBlocked;
            Support = support;
            Wedged = wedged;
            ResolvedSideVelocity = resolvedSideVelocity;
        }
    }
}
