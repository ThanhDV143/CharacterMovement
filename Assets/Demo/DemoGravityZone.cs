using UnityEngine;

/// <summary>Tells every <see cref="DemoGravity"/> inside its trigger collider where up is.</summary>
public sealed class DemoGravityZone : MonoBehaviour
{
    private enum Kind
    {
        /// <summary>Where the up of this object points.</summary>
        Direction,

        /// <summary>Away from this object.</summary>
        Planet,

        /// <summary>Off the floor, wall or ceiling that the character walks on or walks up to.</summary>
        Surfaces,
    }

    [SerializeField] private Kind kind;

    /// <summary>Where several zones overlap, the highest one counts.</summary>
    public int Priority => (int)kind;

    private void OnTriggerStay(Collider other)
    {
        // Unity sends trigger messages to disabled components too.
        if (enabled && other.TryGetComponent(out DemoGravity gravity))
        {
            gravity.Enter(this);
        }
    }

    public Vector3 GetUp(DemoGravity gravity)
    {
        return kind switch
        {
            Kind.Direction => transform.up,
            Kind.Planet => (gravity.Center - transform.position).normalized,
            _ => gravity.FindSurface(),
        };
    }
}
