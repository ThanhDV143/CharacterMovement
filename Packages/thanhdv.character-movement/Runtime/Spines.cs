using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>Geometry of the lines in the middle of two capsules.</summary>
    internal static class Spines
    {
        /// <summary>Square of the difference in radians. What that makes at the end of a spine does not matter.</summary>
        private const float SameDirection = 1e-8f;

        public static bool AreParallel(Vector3 up, Vector3 other)
        {
            return (up - other).sqrMagnitude < SameDirection || (up + other).sqrMagnitude < SameDirection;
        }

        /// <summary>The shortest way from the spine of B to that of A.</summary>
        /// <param name="apart">From the middle of B to that of A.</param>
        /// <param name="halfA">From the middle of A to one of its ends.</param>
        public static Vector3 GetOffset(Vector3 apart, Vector3 halfA, Vector3 halfB)
        {
            float lengthA = halfA.magnitude;
            float lengthB = halfB.magnitude;
            Vector3 cross = Vector3.Cross(halfA, halfB);
            float spread = cross.sqrMagnitude;

            if (spread <= SameDirection * lengthA * lengthA * lengthB * lengthB)
            {
                // Also when one of them is a ball.
                Vector3 up = (lengthA > lengthB ? halfA : halfB).normalized;
                return apart - up * Mathf.Clamp(Vector3.Dot(apart, up), -lengthA - lengthB, lengthA + lengthB);
            }

            float alongA = Mathf.Clamp(Vector3.Dot(cross, Vector3.Cross(halfB, apart)) / spread, -1f, 1f);
            float alongB = Vector3.Dot(apart + halfA * alongA, halfB) / (lengthB * lengthB);

            if (Mathf.Abs(alongB) > 1f)
            {
                alongB = Mathf.Sign(alongB);
                alongA = Mathf.Clamp(Vector3.Dot(halfB * alongB - apart, halfA) / (lengthA * lengthA), -1f, 1f);
            }

            return apart + halfA * alongA - halfB * alongB;
        }

        /// <summary>For two spines that touch: a way to get them apart.</summary>
        public static Vector3 GetSideways(Vector3 up, Vector3 other)
        {
            return AreParallel(up, other)
                ? Vector3.ProjectOnPlane(Mathf.Abs(up.x) < 0.9f ? Vector3.right : Vector3.forward, up).normalized
                : Vector3.Cross(up, other).normalized;
        }

        /// <summary>The shortest turn from one direction to another. <see cref="Quaternion.FromToRotation"/> takes small ones for none.</summary>
        public static Quaternion GetTurn(Vector3 from, Vector3 to)
        {
            Vector3 axis = GetTurnAxis(from, to, out float angle);
            return Quaternion.AngleAxis(angle * Mathf.Rad2Deg, axis);
        }

        /// <param name="angle">In radians.</param>
        public static Vector3 GetTurnAxis(Vector3 from, Vector3 to, out float angle)
        {
            // The product of two directions that are almost the same, or almost opposite, is mostly rounding error. This one is not.
            float dot = Vector3.Dot(from, to);
            Vector3 axis = Vector3.Cross(from, dot < 0f ? to + from : to - from);
            float length = axis.magnitude;
            angle = Mathf.Atan2(length, dot);

            // For the opposite direction every axis is as good. What is smaller has no exact square any more.
            return length > 1e-15f ? axis / length : GetSideways(from, from);
        }
    }
}
