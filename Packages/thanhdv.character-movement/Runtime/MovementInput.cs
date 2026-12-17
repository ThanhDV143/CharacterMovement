using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public struct MovementInput
    {
        /// <summary>World-space direction. Length 1 is full speed; longer is clamped. The part along up is ignored.</summary>
        public Vector3 Move;
        public bool Sprint;

        /// <summary>Jump in this tick if grounded. Not remembered for later ticks.</summary>
        public bool Jump;
    }
}
