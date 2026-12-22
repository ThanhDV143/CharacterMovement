using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Blows on every character inside its trigger collider.</summary>
public sealed class DemoWindZone : MonoBehaviour
{
    public Vector3 WindVelocity = new(10f, 0f, 0f);
    public float Response = 3f;

    private void OnTriggerStay(Collider other)
    {
        // Unity sends trigger messages to disabled components too.
        if (enabled && other.TryGetComponent(out CharacterMover mover))
        {
            mover.AddAcceleration(GetAcceleration(mover.Velocity));
        }
    }

    /// <summary>
    /// Pulls the velocity towards the wind's. It only pushes: a character that already moves faster with it is not slowed. One that
    /// stands holds still while the speed of the wind times Response stays below its GroundDeceleration.
    /// </summary>
    private Vector3 GetAcceleration(Vector3 velocity)
    {
        Vector3 direction = WindVelocity.normalized;
        float missing = Mathf.Max(0f, WindVelocity.magnitude - Vector3.Dot(velocity, direction));

        // Exact solution over the tick, so a strong response cannot overshoot the wind.
        return direction * (missing * (1f - Mathf.Exp(-Response * Time.fixedDeltaTime)) / Time.fixedDeltaTime);
    }
}
