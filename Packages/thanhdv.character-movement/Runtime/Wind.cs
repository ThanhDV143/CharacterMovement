using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public static class Wind
    {
        /// <summary>
        /// Acceleration that pulls the velocity towards the wind's, for <see cref="MovementSimulation.AddAcceleration"/>.
        /// Wind only pushes: it never slows a character that already moves faster with it.
        /// <para>A standing character holds still while windSpeed * response stays below GroundDeceleration.</para>
        /// </summary>
        /// <param name="response">How quickly the velocity follows the wind, per second.</param>
        public static Vector3 GetAcceleration(Vector3 selfVelocity, Vector3 windVelocity, float response, float deltaTime)
        {
            Vector3 direction = windVelocity.normalized;
            float missing = Mathf.Max(0f, windVelocity.magnitude - Vector3.Dot(selfVelocity, direction));

            // Exact solution over the tick, so a strong response cannot overshoot the wind.
            return direction * (missing * (1f - Mathf.Exp(-response * deltaTime)) / deltaTime);
        }
    }
}
