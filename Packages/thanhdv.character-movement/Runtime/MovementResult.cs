using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public readonly struct MovementResult
    {
        public readonly Vector3 ActualDisplacement;
        public readonly Vector3 ResolvedVelocity;
        public readonly bool IntentBlocked;

        public MovementResult(Vector3 actualDisplacement, Vector3 resolvedVelocity, bool intentBlocked)
        {
            ActualDisplacement = actualDisplacement;
            ResolvedVelocity = resolvedVelocity;
            IntentBlocked = intentBlocked;
        }
    }
}
