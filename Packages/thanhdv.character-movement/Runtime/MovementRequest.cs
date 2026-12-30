using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    internal struct MovementRequest
    {
        public Vector3 SelfVelocity;

        /// <summary>World-space direction whose obstruction sets <see cref="MovementResult.IntentBlocked"/>. Zero tracks nothing.</summary>
        public Vector3 TrackedIntent;

        /// <summary>An obstruction of the intent counts only if the velocity goes into it as well, so not what only the carry leads into.</summary>
        internal bool NeedsOwnWay;

        /// <summary>
        /// One displacement per substep, in order. Null or empty means one substep without carry.
        /// The platform must already be at its end pose. A rise of more than about half the character's height
        /// in one tick is not supported: the platform would then block its own rider.
        /// </summary>
        public Vector3[] CarryDisplacements;

        /// <summary>
        /// What the carry comes from, if known. The other colliders of its rigidbody move along with the character, and so do
        /// those of platforms that move as one with it.
        /// </summary>
        internal Collider Carrier;

        /// <summary>How far it turns in this tick, at an even speed: the axis, as long as the angle in degrees.</summary>
        internal Vector3 CarrierTurn;

        /// <summary>The part of SelfVelocity that no phase writes. Resolved on its own as well, against the same surfaces.</summary>
        internal Vector3 SideVelocity;

        /// <summary>SelfVelocity as it would be if the last tick of a phase were not slower to end in time. Resolved like SideVelocity.</summary>
        internal Vector3 FullVelocity;

        /// <summary>Floors are in the way like walls: no following of the ground, no steps, no snap. Not together with a carry.</summary>
        internal bool IgnoresGround;

        /// <summary>The tracked intent wants to reach what is in its way, so nothing may lead the move past it.</summary>
        internal bool StopsOnContact;
    }
}
