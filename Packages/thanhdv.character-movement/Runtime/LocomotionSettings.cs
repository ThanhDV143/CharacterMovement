using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    [Serializable]
    public sealed class LocomotionSettings
    {
        /// <summary>Along the ground, so a slope is climbed at the same speed, but covers less horizontal distance.</summary>
        public float WalkSpeed = 4f;

        /// <inheritdoc cref="WalkSpeed"/>
        public float SprintSpeed = 7f;

        public float GroundAcceleration = 50f;

        /// <summary>Also how well a standing character resists being pushed, for example by wind.</summary>
        public float GroundDeceleration = 40f;

        public float AirAcceleration = 15f;
        public float AirDeceleration = 4f;

        public float JumpHeight = 1.2f;

        /// <summary>
        /// Leaving a slope while running up it keeps the speed of that climb, and a jump then steers no faster up the slope
        /// than it can be run, for as long as it rises away from it. A character that keeps running at full speed rises
        /// JumpHeight above the slope, as on flat ground. One that is still speeding up stays lower above it. Seen from the
        /// point of takeoff both rise higher, also when the slope ends or a wall stops them.
        /// Off: JumpHeight counts from the point of takeoff, and a slope that rises faster than the jump swallows it.
        /// </summary>
        public bool KeepClimbSpeed = true;
    }
}
