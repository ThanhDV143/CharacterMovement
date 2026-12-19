using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Turns a character little by little to the up of the zone it is in, and pulls it to its feet.</summary>
[RequireComponent(typeof(CharacterMover), typeof(CapsuleCollider))]
public sealed class DemoGravity : MonoBehaviour
{
    [SerializeField] private float strength = 20f;

    [Tooltip("In degrees per second.")]
    [SerializeField] private float turnSpeed = 360f;

    [Tooltip("How far from its middle the character notices a wall ahead.")]
    [SerializeField] private float reach = 0.9f;

    private CharacterMover mover;
    private CapsuleCollider capsule;
    private DemoGravityZone zone;

    public Vector3 Center => transform.TransformPoint(capsule.center);

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
        capsule = GetComponent<CapsuleCollider>();
    }

    private void FixedUpdate()
    {
        Vector3 up = zone != null ? zone.GetUp(this) : Vector3.up;

        // The zones that it is still in tell so again right after this tick.
        zone = null;
        mover.DesiredUp = Vector3.RotateTowards(mover.Up, up, turnSpeed * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
        mover.Gravity = up * -strength;
    }

    public void Enter(DemoGravityZone entered)
    {
        zone = zone == null || entered.Priority > zone.Priority ? entered : zone;
    }

    /// <summary>The wall ahead, what is below the feet, or the side of an edge that it has just walked over.</summary>
    public Vector3 FindSurface()
    {
        Vector3 up = mover.Up;
        Vector3 ahead = Vector3.ProjectOnPlane(mover.MoveInput, up).normalized;
        float height = 0.5f * capsule.height;

        if (ahead != Vector3.zero && TryFind(Center, ahead, reach, out Vector3 normal))
        {
            return normal;
        }

        return TryFind(Center, -up, 3f * height, out normal) || TryFind(Center - up * (height + 0.3f), -ahead, 2f, out normal) ? normal : up;
    }

    private bool TryFind(Vector3 from, Vector3 direction, float distance, out Vector3 normal)
    {
        // Nobody is a wall.
        bool isFound = Physics.Raycast(from, direction, out RaycastHit hit, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !hit.collider.TryGetComponent(out CharacterMover _);
        normal = hit.normal;
        return isFound;
    }
}
