using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Walks to and fro between its place and another one. Contact says what it does to whoever is in its way.</summary>
[RequireComponent(typeof(CharacterMover), typeof(DemoStatus))]
public sealed class DemoWalker : MonoBehaviour
{
    [SerializeField] private Vector3 walk = new(6f, 0f, 0f);
    [SerializeField] private CharacterContact contact;

    private CharacterMover mover;
    private DemoStatus status;
    private Vector3 from;
    private bool isGoingBack;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
        status = GetComponent<DemoStatus>();
        mover.ContactRule = _ => contact;
        from = transform.position;
    }

    private void FixedUpdate()
    {
        Vector3 way = Vector3.ProjectOnPlane(from + (isGoingBack ? Vector3.zero : walk) - transform.position, Vector3.up);

        if (walk != Vector3.zero && way.magnitude < 0.2f)
        {
            isGoingBack = !isGoingBack;
        }

        // Slower on the last bit, so one that stands does not step over its place all the time.
        mover.MoveInput = status.Hinder(Vector3.ClampMagnitude(way * 2f, 1f));
    }
}
