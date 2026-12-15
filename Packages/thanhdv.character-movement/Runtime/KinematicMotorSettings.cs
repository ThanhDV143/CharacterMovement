using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>Copied by the motor at construction; later changes have no effect.</summary>
    [Serializable]
    public sealed class KinematicMotorSettings
    {
        public Vector3 Up = Vector3.up;

        /// <summary>Highest step that can be climbed, and the farthest the motor snaps down to stay grounded.</summary>
        public float StepHeight = 0.3f;
        public float MaxSlopeAngle = 50f;

        /// <summary>
        /// Layers that block the character. Other characters are ordinary colliders to the motor; whether they block is up
        /// to the game, by layer here or by pair with Physics.IgnoreCollision.
        /// </summary>
        public LayerMask CollisionMask = Physics.DefaultRaycastLayers;
    }
}
