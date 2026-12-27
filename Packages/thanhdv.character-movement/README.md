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
- Unity 2022.3. All tests run on 2022.3.62f2.
- Unity 6 is not fully tested yet, see [Known issues](#known-issues).

## Installation
### From a file
1. Open **Window** → **Package Manager**.
2. Press **+**, choose **Add package from tarball...** and pick `thanhdv.character-movement-0.1.0-beta.1.tgz`.

Keep the file where it is, best inside of the project: Unity reads it from there.

## Quick start
1. Create an empty object and add **Character Mover**. It adds a Rigidbody and a Capsule Collider.
2. Set the capsule, for example Radius `0.4`, Height `1.8`, Center `(0, 0.9, 0)`. The direction has to be the Y axis.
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

`MoveInput` is a direction in the world and stays until it is changed. The example uses the old Input Manager; with the Input System, set the same members.

## How to
### Read what happened
`Velocity`, `IsGrounded`, `LastResult` (`Jumped`, `Crushed`, `Wedged`, ...) and `Contacts` tell about the last tick.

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

### Keep the speed of a platform in a jump
```csharp
private void FixedUpdate()
{
    if (mover.LastResult.Jumped)
    {
        mover.AddImpulse(mover.PlatformVelocity);
    }
}
```

## Left to the game
- Pushing dynamic rigidbodies
- Landing events: compare `IsGrounded` with the tick before
- Camera, animation, turning the model, input
- Sending state over the network

## Known issues
- **Unity 6:** characters in a physics scene of their own (`LocalPhysicsMode.Physics3D`) are not pushed out of what they overlap. The default physics scene is not affected by this.
- Only capsules along the Y axis, and only 3D physics.
- Fast runs down stairs steeper than Max Slope Angle may leave the ground for a tick.

## Changelog
See [CHANGELOG.md](CHANGELOG.md).
