using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public struct MovementInput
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

        /// <summary>The ground has ended only just now, so the jump still works if the character does not rise.</summary>
        internal bool JumpsLate;
    }
}
