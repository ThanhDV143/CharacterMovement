using ThanhDV.CharacterMovement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// Left mouse button: an attack that goes as far as its animation says. A light hit does not break it off, a stun does.
/// On the child that has the Animator, which must not be scaled: Unity scales what the animation says along with it.
/// </summary>
[RequireComponent(typeof(Animator))]
public sealed class DemoAttack : MonoBehaviour
{
    [SerializeField] private AnimationClip clip;

    private CharacterMover mover;
    private DemoStatus status;
    private Animator animator;
    private PlayableGraph graph;
    private int attack;
    private bool isOver;

    /// <summary>Its root moves ahead, along z.</summary>
    public AnimationClip Clip
    {
        get => clip;
        set => clip = value;
    }

    private bool IsAttacking => attack != 0 && mover.ActivePhaseId == attack;

    private void Awake()
    {
        mover = GetComponentInParent<CharacterMover>();
        status = GetComponentInParent<DemoStatus>();
        animator = GetComponent<Animator>();
    }

    private void OnDisable()
    {
        mover.EndPhase(attack);
        Stop();
    }

    private void Update()
    {
        if (Input.GetMouseButtonDown(0) && status.CanUseSkills && mover.IsGrounded)
        {
            Begin(mover.MoveInput);
        }
    }

    /// <param name="direction">Ahead if it is none.</param>
    public bool Begin(Vector3 direction)
    {
        if (!mover.TryBeginPhase(VelocityPhase.ByDisplacement(GravityMode.Apply, canceledBy: DemoStatus.Stunning), DemoStatus.Skill, out int id))
        {
            return false;
        }

        Stop();
        attack = id;
        isOver = false;
        direction = Vector3.ProjectOnPlane(direction, mover.Up);

        if (direction != Vector3.zero)
        {
            transform.rotation = Quaternion.LookRotation(direction, mover.Up);
        }

        AnimationPlayableUtilities.PlayClip(animator, clip, out graph);
        return true;
    }

    /// <summary>In whatever rhythm the Animator has.</summary>
    private void OnAnimatorMove()
    {
        mover.MovePhase(attack, animator.deltaPosition);
    }

    private void FixedUpdate()
    {
        if (!graph.IsValid())
        {
            return;
        }

        // One tick later, so that the last piece of the animation still counts.
        if (isOver || !IsAttacking)
        {
            mover.EndPhase(attack);
            Stop();
            return;
        }

        isOver = graph.GetRootPlayable(0).GetTime() >= clip.length;
    }

    private void Stop()
    {
        if (graph.IsValid())
        {
            graph.Destroy();
        }
    }
}
