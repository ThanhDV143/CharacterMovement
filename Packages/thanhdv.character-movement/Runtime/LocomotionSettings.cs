using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    [Serializable]
    internal sealed class LocomotionSettings
    {
        [Tooltip("In meters, above the ground.")]
        [Min(0f)] public float JumpHeight = 1.2f;

        [Tooltip("In m/s\u00B2.")]
        [Min(0f)] public float GroundAcceleration = 50f;

        /// <summary>Also how well a standing character resists being pushed, for example by wind.</summary>
        [Tooltip("In m/s\u00B2. Also how well it holds its place against wind.")]
        [Min(0f)] public float GroundDeceleration = 40f;

        [Tooltip("In m/s\u00B2. How well it is steered in the air.")]
        [Min(0f)] public float AirAcceleration = 15f;

        [Tooltip("In m/s\u00B2. How fast it slows down in the air without input.")]
        [Min(0f)] public float AirDeceleration = 4f;

        /// <summary>
        /// Leaving a slope while running up it keeps the speed of that climb, and a jump then steers no faster up the slope
        /// than it can be run, for as long as it rises away from it. A character that keeps running at full speed rises
        /// JumpHeight above the slope, as on flat ground. One that is still speeding up stays lower above it. Seen from the
        /// point of takeoff both rise higher, also when the slope ends or a wall stops them.
        /// Off: JumpHeight counts from the point of takeoff, and a slope that rises faster than the jump swallows it.
        /// </summary>
        [Tooltip("Who jumps while running up a slope rises Jump Height above the slope. Off: above the point of takeoff.")]
        public bool KeepClimbSpeed = true;

        /// <summary>
        /// Who jumps or walks off a moving platform goes on with its speed, and steers in the air as it would on the platform. So a
        /// jump on a train comes down where it began. What a wall, a push or a phase has taken away of that speed does not come back.
        /// A platform that goes down does not make a jump lower. Who lands on a platform keeps its own speed as well and slides until
        /// it has the speed of the platform.
        /// Off: a jump off a platform that moves begins as if that stood still.
        /// </summary>
        [Tooltip("Who jumps or walks off a moving platform goes on with its speed. Off: as if the platform stood still.")]
        public bool KeepPlatformVelocity = true;
    }
}
