using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>A character takes rigidbodies for walls. This one pushes them away, as fast as it wants to walk and as hard as it may.</summary>
[RequireComponent(typeof(CharacterMover))]
public sealed class PushRigidbodies : MonoBehaviour
{
    [Tooltip("In newtons. What is too heavy stays where it is.")]
    [SerializeField] private float strength = 400f;

    private CharacterMover mover;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
    }

    private void FixedUpdate()
    {
        System.ReadOnlySpan<MovementContact> contacts = mover.Contacts;

        for (int i = 0; i < contacts.Length; i++)
        {
            MovementContact contact = contacts[i];
            Rigidbody body = GetBody(contact);
            bool isPushed = false;

            // Several parts of the same one do not make it stronger.
            for (int j = 0; j < i && !isPushed; j++)
            {
                isPushed = GetBody(contacts[j]) == body;
            }

            if (body == null || body.isKinematic || isPushed)
            {
                continue;
            }

            Vector3 direction = Vector3.ProjectOnPlane(-contact.Normal, mover.Up).normalized;
            Vector3 at = contact.HasPoint ? contact.Point : contact.Collider.ClosestPoint(mover.Position + mover.Up * 0.9f);

            // At the height of its center, so that it does not fall over.
            at += mover.Up * Vector3.Dot(body.worldCenterOfMass - at, mover.Up);
            float missing = Vector3.Dot(mover.MoveInput * mover.MoveSpeed - body.GetPointVelocity(at), direction);

            if (missing > 0f)
            {
                body.AddForceAtPosition(direction * Mathf.Min(strength, missing * body.mass / Time.fixedDeltaTime), at);
            }
        }
    }

    private static Rigidbody GetBody(in MovementContact contact)
    {
        return contact.Collider == null ? null : contact.Collider.attachedRigidbody;
    }
}
