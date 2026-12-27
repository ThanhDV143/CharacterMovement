using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    internal static class PlatformCarry
    {
        /// <summary>
        /// Fills <paramref name="segments"/> with the path of a point riding a rotating platform. Samples lie on the arc,
        /// because splitting the start-to-end delta would only split the chord.
        /// </summary>
        public static void SampleRotation(Vector3 point, Vector3 pivot, Vector3 axis, float degrees, Vector3[] segments)
        {
            Vector3 arm = point - pivot;
            Vector3 previous = arm;

            for (int i = 0; i < segments.Length; i++)
            {
                Vector3 next = Quaternion.AngleAxis(degrees * (i + 1) / segments.Length, axis) * arm;
                segments[i] = next - previous;
                previous = next;
            }
        }
    }
}
