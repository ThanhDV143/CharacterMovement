using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Moves a platform to and fro, turns it, or both. Characters ride along.</summary>
[RequireComponent(typeof(MovingPlatform))]
public sealed class SampleLift : MonoBehaviour
{
    [SerializeField] private Vector3 travel = Vector3.up * 3f;

    [Tooltip("In seconds, to the other end and back.")]
    [SerializeField] private float period = 6f;

    [Tooltip("In degrees per second.")]
    [SerializeField] private float turnSpeed;

    private MovingPlatform platform;
    private Vector3 start;
    private float time;

    private void Awake()
    {
        platform = GetComponent<MovingPlatform>();
        start = transform.position;
    }

    private void FixedUpdate()
    {
        time += Time.fixedDeltaTime;
        float share = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * time / period);
        platform.MoveTo(start + travel * share, Quaternion.Euler(0f, turnSpeed * time, 0f));
    }
}
