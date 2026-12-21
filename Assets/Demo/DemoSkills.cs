using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>E dash, Q charge at the target, F leap, C mark a place and dash back there. 1 to 5 hit the target, or with T the player: knock back, stun, root, slow, freeze.</summary>
[DefaultExecutionOrder(1)] // After DemoPlayer, which says where the player wants to go in this frame.
[RequireComponent(typeof(CharacterMover), typeof(DemoStatus))]
public sealed class DemoSkills : MonoBehaviour
{
    [SerializeField] private float dashSpeed = 18f;
    [SerializeField] private float dashDuration = 0.2f;
    [SerializeField] private float chargeSpeed = 14f;
    [SerializeField] private float range = 12f;
    [SerializeField] private float leapSpeed = 9f;
    [SerializeField] private float leapRise = 7f;
    [SerializeField] private float statusDuration = 2f;

    private CharacterMover mover;
    private DemoStatus status;
    private DemoStatus[] everyone;
    private DemoStatus target;
    private int charge;
    private int dashBack;
    private bool hitsItself;
    private Vector3? mark;
    private Vector3 dashPlace;

    private bool IsCharging => charge != 0 && mover.ActivePhaseId == charge;
    private bool IsDashingBack => dashBack != 0 && mover.ActivePhaseId == dashBack;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
        status = GetComponent<DemoStatus>();
    }

    private void Start()
    {
        everyone = FindObjectsOfType<DemoStatus>();
    }

    /// <summary>Neither phase has a time limit: without this component nothing would end them.</summary>
    private void OnDisable()
    {
        mover.EndPhase(charge);
        mover.EndPhase(dashBack);
    }

    private void Update()
    {
        // Not somebody else in the middle of a charge.
        target = IsCharging ? target : FindTarget();
        hitsItself ^= Input.GetKeyDown(KeyCode.T);

        // Before the skills: a hit that breaks off a leap does not take back the impulse that the leap has begun with.
        bool isKnockedBack = (hitsItself || target != null) && HitWithStatus(hitsItself ? status : target) && hitsItself;

        if (status.CanUseSkills && !isKnockedBack)
        {
            UseSkills();
        }
    }

    private DemoStatus FindTarget()
    {
        DemoStatus nearest = null;
        float distance = range;

        foreach (DemoStatus one in everyone)
        {
            float toOne = Vector3.Distance(one.transform.position, transform.position);

            if (one != status && toOne < distance)
            {
                nearest = one;
                distance = toOne;
            }
        }

        return nearest;
    }

    /// <summary>Each of them is refused while another one is still going on, because none can be ended by a skill.</summary>
    private void UseSkills()
    {
        Vector3 ahead = Vector3.ProjectOnPlane(mover.MoveInput, mover.Up);

        if (Input.GetKeyDown(KeyCode.E) && ahead != Vector3.zero)
        {
            Dash(ahead);
        }

        if (Input.GetKeyDown(KeyCode.Q) && target != null && TryGetWay(out Vector3 way))
        {
            Charge(way);
        }

        if (Input.GetKeyDown(KeyCode.F) && ahead != Vector3.zero && mover.IsGrounded)
        {
            Leap(ahead);
        }

        if (Input.GetKeyDown(KeyCode.C))
        {
            if (!mark.HasValue)
            {
                mark = transform.position;
            }
            else if (TryDashTo(mark.Value))
            {
                mark = null;
            }
        }
    }

    /// <summary>Stops a fall, and follows the ground round a planet.</summary>
    private void Dash(Vector3 direction)
    {
        mover.TryBeginPhase(new VelocityPhase(direction, dashSpeed, dashDuration, mover.MoveSpeed, GravityMode.Ignore, EntryVelocity.DropVertical,
            endOnContact: true, canceledBy: DemoStatus.Hit | DemoStatus.Stunning, turnsWithUp: true), DemoStatus.Skill, out _);
    }

    /// <summary>
    /// At rest exactly above, below or at that place, unless something is in the way. Nothing breaks it off. On a slope the speed
    /// counts along the ground, so the way there is longer than the straight line: it is led there tick by tick.
    /// </summary>
    /// <returns>False when it is refused. The place stays marked then.</returns>
    private bool TryDashTo(Vector3 place)
    {
        Vector3 way = Vector3.ProjectOnPlane(place - transform.position, mover.Up);

        if (way.magnitude <= 0.1f)
        {
            return true;
        }

        if (!mover.TryBeginPhase(new VelocityPhase(way, GetDashSpeed(way), float.PositiveInfinity, 0f, GravityMode.Apply, EntryVelocity.Drop, endOnContact: true),
                DemoStatus.Skill, out int id))
        {
            return false;
        }

        dashBack = id;
        dashPlace = place;
        return true;
    }

    /// <summary>Not past the place in the next tick.</summary>
    private float GetDashSpeed(Vector3 way)
    {
        return Mathf.Min(dashSpeed, way.magnitude / Time.fixedDeltaTime);
    }

    /// <summary>Until it meets the target or loses it, also out of range. Only a stun breaks it off.</summary>
    private void Charge(Vector3 way)
    {
        if (mover.TryBeginPhase(new VelocityPhase(way, chargeSpeed, float.PositiveInfinity, 0f, GravityMode.Apply, EntryVelocity.Drop,
            endOnContact: true, canceledBy: DemoStatus.Stunning), DemoStatus.Skill, out int id))
        {
            charge = id;
        }
    }

    /// <summary>Takes until it is back at the same height.</summary>
    private void Leap(Vector3 direction)
    {
        float airTime = 2f * leapRise / mover.Gravity.magnitude;

        if (mover.TryBeginPhase(new VelocityPhase(direction, leapSpeed, airTime, mover.MoveSpeed, GravityMode.Apply, EntryVelocity.Drop,
            endOnContact: true, canceledBy: DemoStatus.Hit | DemoStatus.Stunning), DemoStatus.Skill, out _))
        {
            mover.AddImpulse(mover.Up * leapRise);
        }
    }

    /// <returns>Whether the victim was knocked back.</returns>
    private bool HitWithStatus(DemoStatus victim)
    {
        bool isKnockedBack = false;

        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            Vector3 up = victim.transform.up;
            Vector3 away = victim == status ? -mover.MoveInput : victim.transform.position - transform.position;
            isKnockedBack = victim.KnockBack(Vector3.ProjectOnPlane(away, up).normalized * 8f + up * 4f);
        }

        if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            victim.Stun(statusDuration);
        }

        if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            victim.Root(statusDuration);
        }

        if (Input.GetKeyDown(KeyCode.Alpha4))
        {
            victim.Slow(statusDuration);
        }

        if (Input.GetKeyDown(KeyCode.Alpha5))
        {
            victim.Freeze(statusDuration);
        }

        return isKnockedBack;
    }

    /// <summary>The target may walk on meanwhile, and the way back to the marked place may be on a slope.</summary>
    private void FixedUpdate()
    {
        if (IsDashingBack)
        {
            Vector3 back = Vector3.ProjectOnPlane(dashPlace - transform.position, mover.Up);

            if (back.magnitude <= 0.001f)
            {
                mover.EndPhase(dashBack);
            }
            else
            {
                mover.UpdatePhase(dashBack, back, GetDashSpeed(back));
            }
        }

        if (!IsCharging)
        {
            return;
        }

        if (target != null && TryGetWay(out Vector3 way) && way.magnitude <= range)
        {
            mover.UpdatePhase(charge, way, chargeSpeed);
        }
        else
        {
            mover.EndPhase(charge);
        }
    }

    /// <summary>False right above or below the target.</summary>
    private bool TryGetWay(out Vector3 way)
    {
        way = Vector3.ProjectOnPlane(target.transform.position - transform.position, mover.Up);
        return way.magnitude > 0.1f;
    }

    private void OnGUI()
    {
        GUILayout.Space(67f);
        GUILayout.Label($"E dash, Q charge at the target, F leap, C {(mark.HasValue ? "dash to the marked place" : "mark this place")}");
        GUILayout.Label($"1 knock back, 2 stun, 3 root, 4 slow, 5 freeze   on {(hitsItself ? "myself" : "the target")} (T)");
        GUILayout.Label($"last phase ended: {mover.LastPhaseEnd.Reason}   {status}");

        Vector3 place = target == null ? Vector3.zero : Camera.main.WorldToScreenPoint(target.transform.position + target.transform.up * 2.2f);

        if (place.z > 0f)
        {
            GUI.Label(new Rect(place.x - 60f, Screen.height - place.y, 300f, 25f), $"target   {target}");
        }
    }
}
