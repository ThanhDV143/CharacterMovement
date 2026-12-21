using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>
/// On a child of a character that a server corrects, above all that is seen of it. The character is at the right place at once, and
/// this child slides over there. Correct in a FixedUpdate, and before that tick is played: then the picture goes on without a jump.
/// </summary>
[DefaultExecutionOrder(-1)] // Before the camera, which follows it.
public sealed class DemoSmoothing : MonoBehaviour
{
    [Tooltip("In seconds, until about a third of the mistake is left.")]
    [SerializeField] private float time = 0.1f;

    [Tooltip("In metres. A greater mistake is not smoothed.")]
    [SerializeField] private float maxDistance = 2f;

    private CharacterMover mover;
    private Vector3 position;
    private Quaternion rotation;

    /// <summary>How far it is still off, as seen from what the character stands on: a ship may turn meanwhile.</summary>
    private Vector3 offset;
    private Quaternion turn = Quaternion.identity;
    private Rigidbody ground;

    private Rigidbody Ground => mover.Support == null ? null : mover.Support.attachedRigidbody;

    private void Awake()
    {
        mover = GetComponentInParent<CharacterMover>();
    }

    /// <summary>Before the state is restored.</summary>
    public void BeginCorrection()
    {
        position = mover.Position;
        rotation = mover.Rotation;
    }

    /// <summary>After all ticks have been played again.</summary>
    public void EndCorrection()
    {
        Quaternion frame = ground == null ? Quaternion.identity : ground.rotation;
        Vector3 newOffset = position + frame * offset - mover.Position;
        Quaternion newTurn = frame * turn * Quaternion.Inverse(frame) * rotation * Quaternion.Inverse(mover.Rotation);

        if (newOffset.magnitude > maxDistance)
        {
            Clear();
            return;
        }

        ground = Ground;
        frame = ground == null ? Quaternion.identity : ground.rotation;
        offset = Quaternion.Inverse(frame) * newOffset;
        turn = Quaternion.Inverse(frame) * newTurn * frame;
    }

    /// <summary>Also after a teleport.</summary>
    public void Clear()
    {
        offset = Vector3.zero;
        turn = Quaternion.identity;
    }

    private void LateUpdate()
    {
        Quaternion frame = ground == null ? Quaternion.identity : ground.transform.rotation;

        if (ground != Ground)
        {
            ground = Ground;
            Quaternion other = ground == null ? Quaternion.identity : ground.transform.rotation;
            Quaternion change = Quaternion.Inverse(other) * frame;
            offset = change * offset;
            turn = change * turn * Quaternion.Inverse(change);
            frame = other;
        }

        float left = Mathf.Exp(-Time.deltaTime / time);
        offset *= left;
        turn = Quaternion.Slerp(Quaternion.identity, turn, left);
        Transform body = mover.transform;
        transform.SetPositionAndRotation(body.position + frame * offset, frame * turn * Quaternion.Inverse(frame) * body.rotation);
    }
}
