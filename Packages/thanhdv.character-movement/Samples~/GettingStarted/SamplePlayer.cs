using ThanhDV.CharacterMovement;
using UnityEngine;
#if !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

/// <summary>WASD walks, Space jumps, left Shift dashes, C crouches.</summary>
[RequireComponent(typeof(CharacterMover))]
public sealed class SamplePlayer : MonoBehaviour
{
    [SerializeField] private float dashSpeed = 12f;
    [SerializeField] private float dashTime = 0.2f;
    [SerializeField] private float height = 1.8f;
    [SerializeField] private float crouchHeight = 1.1f;

    [Tooltip("A child object, so that turning it does not turn the character itself.")]
    [SerializeField] private Transform model;

    private CharacterMover mover;
    private bool wantsToCrouch;
    private bool isCrouched;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
    }

    private void Update()
    {
        // Forward is where the camera looks.
        Quaternion view = Quaternion.Euler(0f, Camera.main.transform.eulerAngles.y, 0f);
        mover.MoveInput = view * Vector3.ClampMagnitude(ReadMove(), 1f);

        if (WasPressed(KeyCode.Space))
        {
            mover.Jump();
        }

        if (WasPressed(KeyCode.LeftShift) && mover.MoveInput != Vector3.zero)
        {
            // Nothing cancels it, so asking again before it has ended does nothing.
            mover.TryBeginPhase(new VelocityPhase(mover.MoveInput.normalized, dashSpeed, dashTime, mover.MoveSpeed), 0, out _);
        }

        wantsToCrouch ^= WasPressed(KeyCode.C);

        if (mover.MoveInput != Vector3.zero)
        {
            model.rotation = Quaternion.LookRotation(mover.MoveInput);
        }
    }

    private void FixedUpdate()
    {
        // Below something low there is no room to stand up yet, so it is tried again.
        if (isCrouched != wantsToCrouch && mover.TrySetHeight(wantsToCrouch ? crouchHeight : height))
        {
            isCrouched = wantsToCrouch;
            model.localScale = new Vector3(1f, isCrouched ? crouchHeight / height : 1f, 1f);
        }

        if (mover.LastResult.Landed && mover.LastResult.LandingSpeed > 8f)
        {
            Debug.Log($"Landed at {mover.LastResult.LandingSpeed:F1} m/s");
        }
    }

#if ENABLE_LEGACY_INPUT_MANAGER
    private static Vector3 ReadMove() => new(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));

    private static bool WasPressed(KeyCode key) => Input.GetKeyDown(key);
#else
    private static Vector3 ReadMove()
    {
        Keyboard keys = Keyboard.current;
        return keys == null ? Vector3.zero : new Vector3(keys.dKey.value - keys.aKey.value, 0f, keys.wKey.value - keys.sKey.value);
    }

    private static bool WasPressed(KeyCode key)
    {
        Keyboard keys = Keyboard.current;
        return keys != null && (key == KeyCode.Space ? keys.spaceKey : key == KeyCode.C ? keys.cKey : keys.leftShiftKey).wasPressedThisFrame;
    }
#endif
}
