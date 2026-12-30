# Character Movement
Kinematic character movement for 3D games in Unity, for players and bots.

- Slopes, steps and stairs, without leaving the ground on the way down
- Moving platforms: lifts, turntables, rolling decks, platforms on platforms
- Characters that block, push or pass each other, by a rule of your game
- Dashes, root motion, crouching, impulses, wind, any gravity and up direction
- State that can be saved, restored and played again, for network games
- No garbage in ordinary ticks, see [Known issues](#known-issues)

> **Beta.** The API may still change, see the [changelog](https://github.com/ThanhDV143/CharacterMovement/blob/main/Packages/thanhdv.character-movement/CHANGELOG.md).

## Install
Requires Unity 2022.3 or newer. All tests run on 2022.3.62f2 and 6000.3.27f2.

- **Git URL** (*Package Manager → + → Add package from git URL*):
  `https://github.com/ThanhDV143/CharacterMovement.git?path=/Packages/thanhdv.character-movement`
- **Scoped registry** (*Project Settings → Package Manager*): name `ThanhDVs`, URL `https://upm.thanhdv.com`, scope `thanhdv`; then add `thanhdv.character-movement` by name.

To try it at once, import the sample **Getting Started** on the page of the package and play its scene `GettingStarted`. WASD walks, Space jumps, left Shift dashes while walking, C crouches.

## Quick start
1. Have a floor with a 3D collider.
2. Add **Character Mover** to an empty object above it. It brings a Rigidbody and a capsule for a person of 1.8 m, with the feet where the object is. Change the capsule if you need another size, but keep it along the Y axis.
3. Put the model on a **child object** and turn only that one. Never move the character by its own Transform or Rigidbody.
4. Add this script as `Player.cs` and press Play. It reads the old Input Manager, for the **Input System** see below.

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
        Vector2 stick = new(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        mover.MoveInput = new Vector3(stick.x, 0f, stick.y);

        if (Input.GetKeyDown(KeyCode.Space))
        {
            mover.Jump();
        }
    }
}
```

`MoveInput` is a direction in the world. It stays until it is changed. Only what of it lies across `Up` counts, and length 1 or more is full speed.

With the **Input System**, add `using UnityEngine.InputSystem;` and replace the two lines that read `Input`. The project-wide actions need a `Move` (`Vector2`) and a `Jump` (button) with keys, as in projects made from the templates of Unity 6:

```csharp
Vector2 stick = InputSystem.actions["Move"].ReadValue<Vector2>();
if (InputSystem.actions["Jump"].WasPressedThisFrame())
```

## Settings in the Inspector
| | Default | |
|---|---|---|
| Move Speed | 4 m/s | Along the ground |
| Jump Tolerance | 0.1 s | How much too early or too late a jump may be asked for |
| Gravity | (0, -20, 0) m/s² | In the world |
| **Motor Settings** | | Read once, when the character is created |
| Up | (0, 1, 0) | Where the head points at first |
| Step Height | 0.3 m | The highest step it walks up, and the farthest it follows the ground down |
| Max Slope Angle | 50° | What is steeper is a wall |
| Collision Mask | all but Ignore Raycast | The layers that are solid for it |
| **Locomotion Settings** | | |
| Jump Height | 1.2 m | |
| Ground Acceleration, Deceleration | 50, 40 m/s² | Deceleration is also how well it stands against wind |
| Air Acceleration, Deceleration | 15, 4 m/s² | Steering in the air, and slowing down there without input |
| Keep Climb Speed | on | Who jumps while running up a slope at full speed rises Jump Height above the slope, not above the takeoff |
| Keep Platform Velocity | on | Who jumps or walks off a platform goes on with its speed |

## Ticks, and what to read
Everything moves by itself once per `FixedUpdate`, at execution order 500, unless you switch that off (see [Play again](#play-again)). Scripts run before that by default: what they set in `FixedUpdate` counts at once, and what they read there is from the tick before. For a script that runs later it is the other way round.

| | |
|---|---|
| `IsGrounded`, `Support`, `SupportPlatform` | Whether it stands, on which collider and on which platform |
| `Velocity` | Seen from the ground it stands on |
| `OwnVelocity` | What it does by itself. **Use this for animations** |
| `PlatformVelocity`, `PlatformTurnSpeed` | How the platform moved that it stood on when the tick began |
| `Position`, `Rotation` | Where it is after the tick. The Transform is drawn a little behind |
| `Contacts` | Walls, ceilings and characters in the way, eight at most. Not the ground it walks on |
| `LastResult` | `Jumped`, `Landed`, `LandingSpeed` (seen from the ground), `Crushed` (no room left), `Wedged` (stuck between faces that are too steep), ... |

`Contacts` and `LastResult` are about one tick, and there may be several between two frames. So read them in `FixedUpdate`:

```csharp
private void FixedUpdate()
{
    if (mover.LastResult.Landed && mover.LastResult.LandingSpeed > 12f)
    {
        TakeFallDamage(mover.LastResult.LandingSpeed);
    }
}
```

## How to
### Jump, crouch, push, stop
```csharp
mover.Jump();                               // while CanJump is false, this does nothing
bool hasRoom = mover.TrySetHeight(1.2f);    // at least twice the radius. False: no room to get up, ask again later
mover.AddImpulse(Vector3.up * 8f);          // m/s, once
mover.AddAcceleration(wind);                // m/s², for one tick: call it in every FixedUpdate
mover.Frozen = true;                        // no walking, falling or jumping. Platforms and pushes still move it
mover.Teleport(position);                   // at once, and at rest
```

### Gravity and up
```csharp
mover.Gravity = -20f * up;    // up has length 1
mover.DesiredUp = up;
```

The character turns to `DesiredUp` in one tick, or as soon as there is room (`LastTurn` tells). For a smooth look, turn it little by little.

### Dash
A *phase* leads the character for a while. There is one at a time.

```csharp
private const uint Dash = 1, Stun = 2;    // one bit each

// 10 m/s for 0.2 s, at most 4 m/s are left at the end. The direction must not be zero.
bool hasBegun = mover.TryBeginPhase(new VelocityPhase(direction, 10f, 0.2f, 4f, canceledBy: Stun), Dash, out int id);

// When the character is stunned:
mover.TryCancelPhase(Stun);
```

Another phase, or `TryCancelPhase`, breaks it off only with a bit that is in `canceledBy`. Else `TryBeginPhase` is refused. With the `id`, `UpdatePhase` gives it another direction and speed, and `EndPhase` ends it in any case. `LastPhaseEnd` tells how it ended. The constructor has more: gravity, ending at a wall, leaving the ground.

### Root motion
On the object with the Animator, whose trigger `Attack` starts a clip with root motion:

```csharp
private void BeginAttack()
{
    // When it is refused, the id is 0. Do not lose the one of the attack that goes on.
    if (mover.TryBeginPhase(VelocityPhase.ByDisplacement(GravityMode.Apply), Attack, out int id))
    {
        attackId = id;
        animator.SetTrigger("Attack");
    }
}

private void OnAnimatorMove()
{
    mover.MovePhase(attackId, animator.deltaPosition);
}

private void EndAttack()
{
    mover.EndPhase(attackId);
}
```

Such a phase goes on until you end it: one tick after the clip is over, as the end drops what has not been moved yet, and at once when the clip is broken off and in `OnDisable`.

### Moving platforms
Add **Moving Platform** to an object with a collider and tell it once per tick where to go, here for a lift that is not below another platform:

```csharp
private void Awake()
{
    platform = GetComponent<MovingPlatform>();
    start = platform.Position;
}

private void FixedUpdate()
{
    platform.MoveTo(start + Vector3.up * Mathf.PingPong(Time.fixedTime, 3f), Quaternion.identity);
}
```

Never move it by its own Transform or Rigidbody while it is on.

- **Animated:** set **Source** to another object that an Animator moves in the update mode **Animate Physics** (**Fixed** in Unity 6). It goes before `MoveTo`. If it shall ride along with a platform below, put the source below that one as well.
- **Getting on and off:** who comes onto a platform slides until it has the speed of the platform, as fast as it can brake. Who jumps or walks off keeps what it has of that speed, also when the platform is gone all at once. Do not add it yourself.
- **Platforms on platforms:** below another platform in the hierarchy it rides along, and `MoveTo` and `Teleport` are relative to that one. To change the parent in play, use `platform.SetParent(parent)`.
- **Teleport** puts it elsewhere without who stands on it.
- **Scale:** no negative scale on a platform with others below it, and no uneven one where something below it is turned.
- **Colliders** may change at any time. Only after a mesh was changed in place, or a collider was switched off and on again within one tick, call `RefreshColliders`.

### Characters that meet
They block each other, unless a rule says otherwise. Both are asked: one `Pass` is enough to go through. `Push` moves the other one out of the way.

```csharp
mover.ContactRule = other => IsFriend(other) ? CharacterContact.Pass : CharacterContact.Block;
```

Only answer there. Do not deal damage, the two may not touch in the end, and do not change the level.

### Rigidbodies
A character stands on them and is stopped by them, but does not push them. The script `PushRigidbodies` in the sample does.

### Pools and scenes
- Switch a character or a platform off **first**, then write its Transform. What is written right before is lost. Switched on again, it starts there at rest.
- A character that is moved to another scene goes on there, also when that has physics of its own, but at rest. To keep its motion, call `CaptureState` before and `RestoreState` after.

### Characters of other players
```csharp
remote.IsDriven = true;                 // before its first tick
remote.MoveTo(positionFromServer);      // where it goes in the next tick, and stays
```

It goes there whatever is in the way, and is a moving wall for the others, unless a rule says `Pass`.

## Play again
For prediction, rollback and replays. Save this between two ticks:

```csharp
CharacterState state = mover.CaptureState();
Collider support = mover.Support;
MovingPlatform platform = mover.SupportPlatform;
```

Later put it back and play the ticks since then, here for one character that only walks:

```csharp
mover.RestoreState(state, support, platform);
bool wasAutomatic = MovementRunner.AutoSimulate;
MovementRunner.AutoSimulate = false;

try
{
    for (int i = 0; i < inputs.Count; i++)
    {
        mover.MoveInput = inputs[i];
        MovementRunner.Step(tickLength, isLast: i == inputs.Count - 1);
    }
}
finally
{
    MovementRunner.AutoSimulate = wasAutomatic;
}
```

`Step` moves all characters and platforms, or those of one physics scene, but no other rigidbodies. A game that makes all ticks itself leaves `AutoSimulate` off for good.

**The same ticks give exactly the same result** when the rest is the same as well: build, Unity version, kind of device, world, input, tick length, answers of `ContactRule`, and how often physics steps and frames come in between.

- **Order:** first put back what is switched on and who is whose parent, then the platforms with their own `RestoreState`, then the characters.
- **Support** is not part of the state. Left out, ground at about the same height is looked for, which may be another one or none.
- **Source** does not go back in time. Clear it and give `MoveTo` where it was while you play again.
- **TieBreaker:** give each character a number that stays the same, if two may start at exactly the same place and be created in another order later.
- **Same place, same shape:** of two platforms that lie in each other, the order of creation may decide which one bears a character. Use one platform and exchange its parts.
- **No Rigidbody of your game** below a platform in the hierarchy, or the last digits may differ. A part with a **Moving Platform** of its own is fine.

**`isLast`** says that this tick is drawn. With `false`, all bodies are in place at once and the Transforms stay behind, so go by `Position` then. With `true` it depends on when `Step` is called:

| | |
|---|---|
| In fixed time, before the physics step | That step moves the bodies, and they are drawn sliding |
| Outside of fixed time, or after the physics step of Unity | All is in place and drawn there at once |
| In fixed time, in a scene whose physics **your game** steps | Your step is taken to be still ahead, also after `WaitForFixedUpdate`. When it is over, pass `false` |

## Left to your game
Camera, input, animation, turning the model, sending state over the network.

## Known issues
- Only capsules along the Y axis, and only 3D physics.
- Who runs down stairs very fast, by default at about 14 m/s downwards, leaves the ground and flies until it lands.
- When everyone in a crowd pushes, a door that is too narrow for all that come at once can hold them there for good.
- Who jumps off a platform next to a rigidbody that rides on it may keep too much speed, when the physics stops that body in the same tick.
- Garbage is made when something happens for the first time, or more of it than ever before:
  - A script meets a collider. Call `GetComponentsInChildren<Collider>(true)` on the level while loading.
  - Characters are enabled. For a pool, enable all of them together once while loading. Within a `ContactRule` it falls into the tick.
  - A platform gets more parts.
  - About 4096 pairs of characters are close together, or 4096 colliders are around one character or part of one platform.
  - In the Editor, the first ticks after it was opened.

## License
MIT, see [LICENSE.md](https://github.com/ThanhDV143/CharacterMovement/blob/main/LICENSE.md).
