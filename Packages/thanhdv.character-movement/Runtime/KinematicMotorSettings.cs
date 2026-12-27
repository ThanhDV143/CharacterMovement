using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>Copied by the motor at construction; later changes have no effect.</summary>
    [Serializable]
    internal sealed class KinematicMotorSettings
    {
        [Tooltip("Where the head points at first. In play, use DesiredUp.")]
        public Vector3 Up = Vector3.up;

        /// <summary>Highest step that can be climbed, and the farthest the motor snaps down to stay grounded.</summary>
        [Tooltip("In meters. The highest step that it walks up, and the farthest that it follows the ground down.")]
        [Min(0f)] public float StepHeight = 0.3f;

        [Tooltip("In degrees. What is steeper is a wall.")]
        [Range(0f, 89f)] public float MaxSlopeAngle = 50f;

        /// <summary>
        /// Layers that block the character. Characters on other layers pass each other. For more, see
        /// <see cref="CharacterMover.ContactRule"/>.
        /// </summary>
        [Tooltip("The layers that are solid for it. It passes characters on other layers.")]
        public LayerMask CollisionMask = Physics.DefaultRaycastLayers;
    }
}
