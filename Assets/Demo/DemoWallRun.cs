using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Shift in the air beside a wall: runs along it for a while. Space jumps off.</summary>
[DefaultExecutionOrder(1)] // After DemoPlayer, which says where the player wants to go in this frame.
[RequireComponent(typeof(CharacterMover), typeof(DemoStatus))]
public sealed class DemoWallRun : MonoBehaviour
{
    /// <summary>It runs a little into the wall, so that it is told of it, also where the wall bulges: what it knows is a tick old.</summary>
    private const float Lean = 5f * Mathf.Deg2Rad;

    [SerializeField] private float speed = 8f;
    [SerializeField] private float duration = 1f;
    [SerializeField] private float jumpAway = 4f;
    [SerializeField] private float jumpUp = 6f;

    private CharacterMover mover;
    private DemoStatus status;
    private bool isWanted;
    private int run;
    private Vector3 normal;
    private Vector3 along;
    private int missed;

    public bool IsRunning => run != 0 && mover.ActivePhaseId == run;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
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
        if (!TryFindWall(Vector3.zero, out normal))
        {
            return false;
        }

        along = direction;
        TurnAlong();
        missed = 0;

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

        if (TryFindWall(normal, out Vector3 found))
        {
            normal = found;
            missed = 0;
        }
        else
        {
            missed++;
        }

        if (missed > 1 || IsSomethingAhead())
        {
            mover.EndPhase(run);
            return;
        }

        TurnAlong();
        mover.UpdatePhase(run, GetWay(), speed);
    }

    /// <param name="before">Where that one was, or zero for any.</param>
    private bool TryFindWall(Vector3 before, out Vector3 wall)
    {
        foreach (MovementContact contact in mover.Contacts)
        {
            if (Mathf.Abs(Vector3.Dot(contact.Normal, mover.Up)) < 0.5f && (before == Vector3.zero || Vector3.Dot(contact.Normal, before) > 0.7f)
                && !contact.Collider.TryGetComponent(out CharacterMover _))
            {
                wall = contact.Normal;
                return true;
            }
        }

        wall = default;
        return false;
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

    private Vector3 GetWay()
    {
        return along * Mathf.Cos(Lean) - normal * Mathf.Sin(Lean);
    }
}
