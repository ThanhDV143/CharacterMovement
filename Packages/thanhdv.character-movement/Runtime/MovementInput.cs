using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    internal struct MovementInput
    {
        /// <summary>World-space direction. Length 1 is full speed; longer is clamped. The part along up is ignored.</summary>
        public Vector3 Move;

        /// <summary>
        /// Full speed along the ground, so a slope is climbed at the same speed, but covers less horizontal distance. In the air
        /// the one from before the character left the ground stays.
        /// </summary>
        public float Speed;

        /// <summary>Jump in this tick if grounded. Not remembered for later ticks.</summary>
        public bool Jump;

        /// <summary>
        /// Stay in place, also in the air, and drop all velocity, impulses and accelerations. A platform still carries the character,
        /// and the time of a phase goes on.
        /// </summary>
        public bool Frozen;

        /// <summary>The ground has ended only just now, so the jump still works if the character does not rise.</summary>
        internal bool JumpsLate;

        /// <summary>It stands on the same platform as before. That may also stand still by now.</summary>
        internal bool IsOnPlatform;

        /// <summary>What it stood on is no platform. Does not hold for other ground that it finds now.</summary>
        internal bool IsOnStillGround;

        /// <summary>The platform that it stands on was put where it is since the last tick: it gives nothing and takes nothing.</summary>
        internal bool IsGroundPut;

        /// <summary>That platform does not bear it any more, so whatever is below now is new ground.</summary>
        internal bool IsGroundGone;

        /// <summary>How fast that goes in this tick, where it stands.</summary>
        internal Vector3 GroundVelocity;

        /// <summary>It was put there since the last tick, so it goes along with what is below from the start.</summary>
        internal bool IsPutThere;

        /// <summary>What the ground has given it goes on with it when it leaves that. Otherwise it has the speed of a platform only while it stands there.</summary>
        internal bool KeepsGiven;
    }
}
