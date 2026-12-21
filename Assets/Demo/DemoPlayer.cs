using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>WASD move, Shift sprint, Space jump, R respawn, B as if a server corrects it, mouse look.</summary>
[RequireComponent(typeof(CharacterMover), typeof(DemoStatus), typeof(DemoWallRun))]
public sealed class DemoPlayer : MonoBehaviour
{
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private float cameraDistance = 7f;
    [SerializeField] private float lookSpeed = 2f;
    [SerializeField] private float walkSpeed = 4f;
    [SerializeField] private float sprintSpeed = 7f;

    private CharacterMover mover;
    private DemoStatus status;
    private DemoWallRun wallRun;
    private DemoSmoothing smoothing;
    private bool isWrong;
    private Vector3 spawn;
    private float yaw;
    private float pitch = 20f;

    /// <summary>Follows the character when it turns to another up, by the shortest way.</summary>
    private Quaternion frame = Quaternion.identity;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
        status = GetComponent<DemoStatus>();
        wallRun = GetComponent<DemoWallRun>();
        smoothing = GetComponentInChildren<DemoSmoothing>();
        spawn = transform.position;
    }

    private void Update()
    {
        yaw += Input.GetAxis("Mouse X") * lookSpeed;
        pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * lookSpeed, -10f, 80f);

        Vector3 input = new(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
        Vector3 move = frame * Quaternion.Euler(0f, yaw, 0f) * Vector3.ClampMagnitude(input, 1f);
        mover.MoveInput = status.Hinder(move);
        mover.MoveSpeed = Input.GetKey(KeyCode.LeftShift) ? sprintSpeed : walkSpeed;

        // Otherwise it would jump off the wall and off the ground that is right below it.
        if (Input.GetKeyDown(KeyCode.Space) && !wallRun.IsRunning)
        {
            mover.Jump();
        }

        if (Input.GetKeyDown(KeyCode.R))
        {
            mover.Teleport(spawn, Vector3.up);
            smoothing.Clear();
            status.Clear();
            frame = Quaternion.identity;
        }

        isWrong |= Input.GetKeyDown(KeyCode.B);
    }

    /// <summary>With a real server the state is an older one, and all ticks since then are played again in between.</summary>
    private void FixedUpdate()
    {
        if (isWrong)
        {
            isWrong = false;
            CharacterState state = mover.CaptureState();
            state.Simulation.Motor.Position += frame * Quaternion.Euler(0f, yaw, 0f) * Vector3.right * 0.5f;
            smoothing.BeginCorrection();
            mover.RestoreState(state, mover.Support);
            smoothing.EndCorrection();
        }
    }

    private void LateUpdate()
    {
        frame = (Quaternion.FromToRotation(frame * Vector3.up, transform.up) * frame).normalized;
        Quaternion look = frame * Quaternion.Euler(pitch, yaw, 0f);
        Vector3 target = smoothing.transform.position + smoothing.transform.up * 1.5f;
        cameraTransform.SetPositionAndRotation(target - look * Vector3.forward * cameraDistance, look);
    }

    private void OnGUI()
    {
        GUILayout.Label($"speed {mover.Velocity.magnitude:F1} m/s   grounded {mover.IsGrounded}   phase {mover.ActivePhaseId != 0}   crushed {mover.LastResult.Crushed}   turn {mover.LastTurn}");
        GUILayout.Label("WASD move, Shift sprint, Space jump, R respawn, B as if a server moves it by half a metre");
        GUILayout.Label("left mouse attack, X climb, left Control crouch, Shift in the air beside a wall runs along it and Space jumps off");
    }
}
