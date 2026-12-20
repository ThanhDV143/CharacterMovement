using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>Something that was in the way of a character, or that pushed it, in one tick.</summary>
    public readonly struct MovementContact
    {
        /// <summary>For another character, the capsule of that one.</summary>
        public Collider Collider { get; }

        /// <summary>Of the surface where it was touched, towards the character. At an edge it leans between the faces.</summary>
        public Vector3 Normal { get; }

        /// <summary>Only if <see cref="HasPoint"/>. What moves stands at the end of its way in this tick.</summary>
        public Vector3 Point { get; }

        /// <summary>False where no single point is known, as between characters, or along a wall that the character is already at.</summary>
        public bool HasPoint { get; }

        internal MovementContact(Collider collider, Vector3 normal, Vector3 point, bool hasPoint)
        {
            Collider = collider;
            Normal = normal;
            Point = point;
            HasPoint = hasPoint;
        }
    }
}
