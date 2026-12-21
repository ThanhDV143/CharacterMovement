using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Shift in the air beside a wall: runs along it for a while. Space jumps off.</summary>
[DefaultExecutionOrder(1)] // After DemoPlayer, which says where the player wants to go in this frame.
[RequireComponent(typeof(CharacterMover), typeof(DemoStatus), typeof(CapsuleCollider))]
public sealed class DemoWallRun : MonoBehaviour
{
    /// <summary>How much farther than at the start it looks for the wall, to the side. Far more than a tick takes it away from a bulging wall.</summary>
    private const float Reach = 0.1f;

    /// <summary>How much the wall may turn from one tick to the next, as the cosine.</summary>
    private const float MinTurnDot = 0.7f;

    [SerializeField] private float speed = 8f;
    [SerializeField] private float duration = 1f;
    [SerializeField] private float jumpAway = 4f;
    [SerializeField] private float jumpUp = 6f;

    private readonly RaycastHit[] hits = new RaycastHit[8];
    private CharacterMover mover;
    private CapsuleCollider capsule;
    private Rigidbody body;
    private DemoStatus status;
    private bool isWanted;
    private int run;
    private Vector3 normal;
    private Vector3 along;
    private float distance;
    private float away;

    public bool IsRunning => run != 0 && mover.ActivePhaseId == run;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
        capsule = GetComponent<CapsuleCollider>();
        body = GetComponent<Rigidbody>();
        status = GetComponent<DemoStatus>();
    }

    private void OnDisable()
    {
        mover.EndPhase(run);
    }

    private void Update()
    {
        isWanted = Input.GetKey(KeyCode.LeftShift) && status.CanUseSkills;

        if (Input.GetKeyDown(KeyCode.Space))
        {
            JumpOff();
        }
    }

    /// <summary>Along the wall that has been in the way in the last tick, more or less in this direction.</summary>
    public bool Begin(Vector3 direction)
    {
        if (!TryFindWall(out normal) || !TryProbeWall(Reach, out Vector3 wall, out distance))
        {
            return false;
        }

        normal = wall;
        away = distance;
        along = direction;
        TurnAlong();

        return along != Vector3.zero && mover.TryBeginPhase(new VelocityPhase(GetWay(), speed, duration, speed, GravityMode.Ignore, EntryVelocity.Drop,
            canceledBy: DemoStatus.Hit | DemoStatus.Stunning, keepsGround: false), DemoStatus.Skill, out run);
    }

    public bool JumpOff()
    {
        if (!IsRunning)
        {
            return false;
        }

        mover.EndPhase(run);
        mover.AddImpulse(Vector3.ProjectOnPlane(normal, mover.Up).normalized * jumpAway + mover.Up * jumpUp);
        return true;
    }

    private void FixedUpdate()
    {
        if (!IsRunning)
        {
            if (isWanted && !mover.IsGrounded)
            {
                Begin(mover.MoveInput);
            }

            return;
        }

        if (!TryProbeWall(distance + Reach, out Vector3 wall, out away) || IsSomethingAhead())
        {
            mover.EndPhase(run);
            return;
        }

        normal = wall;
        TurnAlong();
        mover.UpdatePhase(run, GetWay(), speed);
    }

    /// <summary>A wall it has touched in the last tick.</summary>
    private bool TryFindWall(out Vector3 wall)
    {
        foreach (MovementContact contact in mover.Contacts)
        {
            if (IsWall(contact.Normal, Vector3.zero) && !IsCharacter(contact.Collider.attachedRigidbody))
            {
                wall = contact.Normal;
                return true;
            }
        }

        wall = default;
        return false;
    }

    /// <summary>The wall beside it now, across from the middle of the capsule, no farther from it than that. Where it ends, there is none.</summary>
    /// <param name="apart">From the capsule to the face, straight: also where the wall leans, it is nearer to one end.</param>
    private bool TryProbeWall(float farthest, out Vector3 wall, out float apart)
    {
        Vector3 scale = transform.lossyScale;
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float spine = Mathf.Max(0.5f * capsule.height * Mathf.Abs(scale.y) - radius, 0f);
        Vector3 middle = mover.Position + mover.Rotation * Vector3.Scale(capsule.center, scale);

        // So far from the middle where a wall leans as much as it may, and farther along a ray that meets a face turned away from it.
        int count = gameObject.scene.GetPhysicsScene().Raycast(middle, -normal, hits, (farthest + radius + 0.5f * spine) / MinTurnDot,
            mover.CollisionMask, QueryTriggerInteraction.Ignore);
        RaycastHit nearest = default;
        nearest.distance = float.PositiveInfinity;

        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance < nearest.distance && hits[i].rigidbody != body && !Physics.GetIgnoreCollision(capsule, hits[i].collider)
                && !IsCharacter(hits[i].rigidbody))
            {
                nearest = hits[i];
            }
        }

        wall = nearest.normal;
        apart = Vector3.Dot(middle - nearest.point, wall) - radius - spine * Mathf.Abs(Vector3.Dot(wall, mover.Up));
        return nearest.collider != null && IsWall(wall, normal) && apart <= farthest;
    }

    private static bool IsCharacter(Rigidbody other)
    {
        return other != null && other.TryGetComponent(out CharacterMover _);
    }

    /// <param name="before">Where that one was, or zero for any.</param>
    private bool IsWall(Vector3 wall, Vector3 before)
    {
        return Mathf.Abs(Vector3.Dot(wall, mover.Up)) < 0.5f && (before == Vector3.zero || Vector3.Dot(wall, before) > MinTurnDot);
    }

    private bool IsSomethingAhead()
    {
        foreach (MovementContact contact in mover.Contacts)
        {
            if (Vector3.Dot(contact.Normal, along) < -0.5f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Level, whatever the wall does.</summary>
    private void TurnAlong()
    {
        Vector3 level = Vector3.Cross(mover.Up, normal);
        along = (level * Vector3.Dot(along, level)).normalized;
    }

    /// <summary>Level along the wall, and back to as far from it as at the start where it bulges away or comes closer.</summary>
    private Vector3 GetWay()
    {
        // Level, the way straight away from a leaning wall is longer.
        Vector3 level = Vector3.ProjectOnPlane(normal, mover.Up);
        return (along * (speed * Time.fixedDeltaTime) - level * ((away - distance) / level.sqrMagnitude)).normalized;
    }
}
