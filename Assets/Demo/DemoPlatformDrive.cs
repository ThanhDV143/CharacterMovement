using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Moves a platform to and fro and turns it: a lift, a turntable, a sliding or a revolving door.</summary>
[RequireComponent(typeof(MovingPlatform))]
public sealed class DemoPlatformDrive : MonoBehaviour
{
    [SerializeField] private Vector3 travel;
    [SerializeField] private float period = 6f;
    [SerializeField] private float turnSpeed;

    private MovingPlatform platform;
    private Vector3 position;
    private Quaternion rotation;
    private float time;

    private void Awake()
    {
        platform = GetComponent<MovingPlatform>();
        position = transform.localPosition;
        rotation = transform.localRotation;
    }

    private void FixedUpdate()
    {
        time += Time.fixedDeltaTime;
        float share = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * time / period);
        platform.MoveTo(position + travel * share, rotation * Quaternion.Euler(0f, turnSpeed * time, 0f));
    }
}
