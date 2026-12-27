# Character Movement
Kinematic character movement for 3D games in Unity, for players and bots.

> **Beta.** The API may still change. Call `CharacterMover` through a class of your own game, so that a change touches one place.

- Slopes, steps and stairs, without leaving the ground on the way down
- Moving platforms: lifts, turntables, rolling decks
- Characters block, push or pass each other, by a rule that the game gives
- Dashes, charges and root motion
- Crouching, impulses, wind, any up direction and gravity
- State that can be saved, restored and played again, for network games
- No garbage per tick

## Requirements
Unity 2022.3 or Unity 6.3. All tests run on 2022.3.62f2 and 6000.3.27f2.

## Installation
### From a file
1. Open **Window** → **Package Manager**.
2. Press **+**, choose **Add package from tarball...** and pick `thanhdv.character-movement-0.1.0-beta.2.tgz`.

Keep the file where it is, best inside of the project: Unity reads it from there.

## Quick start
1. Create an empty object and add **Character Mover**. It adds a Rigidbody and a Capsule Collider for a person of 1.8 m, whose feet are where the object is.
2. Change the capsule if you need another size. Its direction has to stay the Y axis.
3. Put the model on a **child object** and turn only that one. Do not write to the transform of the character itself.
4. Add this script and press Play:

```csharp
using ThanhDV.CharacterMovement;
using UnityEngine;

[RequireComponent(typeof(CharacterMover))]
public sealed class Player : MonoBehaviour
{
    private CharacterMover mover;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
    }

    private void Update()
    {
        Vector3 input = new(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
        mover.MoveInput = Vector3.ClampMagnitude(input, 1f);

        if (Input.GetKeyDown(KeyCode.Space))
        {
            mover.Jump();
        }
    }
}
```

With the **Input System**, which new projects in Unity 6 use, read the input like this instead:

```csharp
Vector2 stick = InputSystem.actions["Move"].ReadValue<Vector2>();
mover.MoveInput = new Vector3(stick.x, 0f, stick.y);

if (InputSystem.actions["Jump"].WasPressedThisFrame())
{
    mover.Jump();
}
```

- `MoveInput` is a direction in the world and stays until it is changed. Length 1 is full speed.
- `MoveSpeed` is that speed in m/s, also in the Inspector. Jump Height is below **Locomotion Settings**, slopes, steps and layers below **Motor Settings**.
- To see more, import the sample **Getting Started** in the Package Manager.

## How to
### Read what happened
`Velocity`, `IsGrounded`, `LastResult` (`Jumped`, `Landed`, `Crushed`, `Wedged`, ...) and `Contacts` tell about the last tick.

Characters move once per `FixedUpdate`, after the `FixedUpdate` of all other scripts. So what a script sets there counts at once, and what it reads there is from the tick before. Read what lasts for one tick only, like `Jumped` and `Landed`, in `FixedUpdate`: there may be several ticks between two frames.

### Moving platforms
Add **Moving Platform** to a platform with a collider, then move it once per tick:

```csharp
private void FixedUpdate()
{
    platform.MoveTo(start + Vector3.up * Mathf.PingPong(Time.fixedTime, 3f), Quaternion.identity);
}
```

Or set **Source** to an object that an animation moves.

### Characters that meet
They block each other unless a rule says otherwise:

```csharp
mover.ContactRule = other => CharacterContact.Pass;
```

### Dash
```csharp
// 10 m/s for 0.2 s, at most 4 m/s are left at the end.
mover.TryBeginPhase(new VelocityPhase(direction, 10f, 0.2f, 4f), 1u, out int id);
```

For root motion use `VelocityPhase.ByDisplacement` with `MovePhase`.

### Teleport, crouch, push
```csharp
mover.Teleport(position);
bool hasRoom = mover.TrySetHeight(1.2f);
mover.AddImpulse(Vector3.up * 8f);
```

Who jumps or walks off a moving platform goes on with its speed, and lands on it where it jumped. To switch that off, clear **Keep Platform Velocity** in the Inspector.

### Landing
```csharp
private void FixedUpdate()
{
    if (mover.LastResult.Landed && mover.LastResult.LandingSpeed > 12f)
    {
        TakeFallDamage(mover.LastResult.LandingSpeed);
    }
}
```

### Push rigidbodies
For a character they are like walls. The script `PushRigidbodies` in the sample **Getting Started** pushes them.

### Another scene
A character that is moved to another scene goes on there, also when that has physics of its own. Unity switches it off and on for that, which drops its motion. To keep it, call `CaptureState` before and `RestoreState` after.

## Left to the game
- Camera, animation, turning the model, input
- Sending state over the network

## Known issues
- Only capsules along the Y axis, and only 3D physics.
- Fast runs down stairs steeper than Max Slope Angle may leave the ground for a tick.

## Changelog
See [CHANGELOG.md](CHANGELOG.md).
