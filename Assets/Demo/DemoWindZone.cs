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
            mover.AddAcceleration(Wind.GetAcceleration(mover.Velocity, WindVelocity, Response, Time.fixedDeltaTime));
        }
    }
}
