using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public struct MovementResult
    {
        public Vector3 ActualDisplacement { get; internal set; }

        /// <summary>Persistent self velocity after collisions. Never contains carry.</summary>
        public Vector3 ResolvedVelocity { get; internal set; }
        public bool IntentBlocked { get; internal set; }

        /// <summary>Walkable collider under the character at the end of the tick, or null.</summary>
        public Collider Support { get; internal set; }

        /// <summary>Normal of the ground it stands on, or up without support.</summary>
        public Vector3 SupportNormal { get; internal set; }

        /// <summary>It jumped in this tick.</summary>
        public bool Jumped { get; internal set; }

        /// <summary>
        /// It came down on the ground in this tick, or the ground came up to it, even if it has left that again. Not when it was put there. Like all of this it holds
        /// for one tick only: read it in every FixedUpdate, as there may be several between two frames.
        /// </summary>
        public bool Landed { get; internal set; }

        /// <summary>How fast it came down then, seen from that ground. Zero otherwise. For fall damage, sounds and the like.</summary>
        public float LandingSpeed { get; internal set; }

        /// <summary>
        /// No support, yet no way down either: the character hangs between faces that are all too steep, and cannot jump.
        /// Steering may free it. If it stays wedged, it is up to the game to help, for example with an impulse.
        /// </summary>
        public bool Wedged { get; internal set; }

        /// <summary>
        /// Something moved into the character and there is no free place nearby. It stays where it is, and what happens then is
        /// up to the game.
        /// </summary>
        public bool Crushed { get; internal set; }

        internal Vector3 ResolvedSideVelocity { get; set; }
        internal Vector3 ResolvedFullVelocity { get; set; }

        /// <summary>What of the displacement only kept the character on the ground. Vertical.</summary>
        internal Vector3 Snap { get; set; }

        /// <summary>The same where a steep face held it up a little and it slid off that face down to the ground.</summary>
        internal Vector3 Settling { get; set; }

        /// <summary>What of the displacement pushed the character out of something.</summary>
        internal Vector3 Recovery { get; set; }
    }
}
