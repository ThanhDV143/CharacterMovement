using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>X: climbs up onto what is in front, along a path that the game works out. Stops and falls where a ceiling is too low.</summary>
[RequireComponent(typeof(CharacterMover), typeof(DemoStatus), typeof(CapsuleCollider))]
public sealed class DemoClimb : MonoBehaviour
{
    [SerializeField] private float reach = 0.4f;
    [SerializeField] private float lowest = 0.35f;
    [SerializeField] private float highest = 1.6f;
    [SerializeField] private float upTime = 0.5f;
    [SerializeField] private float aheadTime = 0.4f;

    /// <summary>Kept free below the feet while it goes ahead.</summary>
    [SerializeField] private float clearance = 0.02f;

    private CharacterMover mover;
    private DemoStatus status;
    private CapsuleCollider capsule;
    private int climb;
    private float time;
    private Vector3 up;
    private Vector3 ahead;

    public bool IsClimbing => climb != 0 && mover.ActivePhaseId == climb;

    /// <summary>What stopped the last climb, if anything did.</summary>
    public Collider StoppedBy { get; private set; }

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
        status = GetComponent<DemoStatus>();
        capsule = GetComponent<CapsuleCollider>();
    }

    private void OnDisable()
    {
        mover.EndPhase(climb);
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.X) && status.CanUseSkills && mover.IsGrounded)
        {
            Begin(mover.MoveInput);
        }
    }

    public bool Begin(Vector3 direction)
    {
        direction = Vector3.ProjectOnPlane(direction, mover.Up).normalized;

        if (direction == Vector3.zero || !TryFindTop(direction, out float height, out float distance)
            || !mover.TryBeginPhase(VelocityPhase.ByDisplacement(GravityMode.Ignore, canceledBy: DemoStatus.Stunning, keepsGround: false), DemoStatus.Skill, out climb))
        {
            return false;
        }

        up = mover.Up * (height + clearance);
        ahead = direction * (distance + 2f * capsule.radius);
        time = 0f;
        StoppedBy = null;
        return true;
    }

    /// <param name="height">Of the top above the feet.</param>
    /// <param name="distance">From the capsule to the wall.</param>
    private bool TryFindTop(Vector3 direction, out float height, out float distance)
    {
        Vector3 feet = transform.position;
        height = distance = 0f;

        if (!Physics.Raycast(feet + mover.Up * lowest, direction, out RaycastHit wall, capsule.radius + reach))
        {
            return false;
        }

        distance = wall.distance - capsule.radius;
        Vector3 above = feet + direction * (wall.distance + 0.1f) + mover.Up * highest;

        if (!Physics.Raycast(above, -mover.Up, out RaycastHit top, highest - lowest) || Vector3.Dot(top.normal, mover.Up) < 0.9f)
        {
            return false;
        }

        height = highest - top.distance;
        return true;
    }

    private Vector3 GetPlace(float at)
    {
        return up * Mathf.SmoothStep(0f, 1f, at / upTime) + ahead * Mathf.SmoothStep(0f, 1f, (at - upTime) / aheadTime);
    }

    private void FixedUpdate()
    {
        if (!IsClimbing)
        {
            return;
        }

        // Of the last tick. Along the wall and over its edge there is nothing in the way, but there may be a ceiling.
        foreach (MovementContact contact in mover.Contacts)
        {
            if (Vector3.Dot(contact.Normal, mover.Up) < -0.5f)
            {
                StoppedBy = contact.Collider;
            }
        }

        if (StoppedBy != null || time >= upTime + aheadTime)
        {
            mover.EndPhase(climb);
            return;
        }

        float next = time + Time.fixedDeltaTime;
        mover.MovePhase(climb, GetPlace(next) - GetPlace(time));
        time = next;
    }
}
