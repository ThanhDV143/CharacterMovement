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

        /// <summary>
        /// Highest step that can be climbed, and the farthest the motor snaps down to stay grounded. Stairs that fall away by about as much in
        /// one tick are left: with 0.3 m and 50 ticks per second at about 14 m/s downwards, as in a run of 12 m/s on stairs of 51 degrees,
        /// or of 24 m/s on stairs of 30 degrees.
        /// </summary>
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
