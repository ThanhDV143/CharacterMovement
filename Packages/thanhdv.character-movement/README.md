# Character Movement
Kinematic character movement for 3D games in Unity, for players and bots.

> **Beta.** The API may still change. Call `CharacterMover` through a class of your own game, so that a change touches one place.

- Slopes, steps and stairs, without leaving the ground on the way down
- Moving platforms: lifts, turntables, rolling decks
- Characters block, push or pass each other, by a rule that the game gives
- Dashes, charges and root motion
- Crouching, impulses, wind, any up direction and gravity
- State that can be saved, restored and played again, for network games
- No garbage per tick, once the buffers are large enough (see [Known issues](#known-issues))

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

With the **Input System**, which new projects in Unity 6 use, add `using UnityEngine.InputSystem;` and read the input like this instead. It needs the actions `Move` (a `Vector2`) and `Jump` (a button) among the project-wide actions. Projects made from the templates of Unity 6 have them, in others add them in **Project Settings > Input System Package**:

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

Characters move once per `FixedUpdate`, late in it: after all scripts whose execution order is below 500, as it is unless you change it. So what a script sets there counts at once, and what it reads there is from the tick before. Read what lasts for one tick only, like `Jumped` and `Landed`, in `FixedUpdate`: there may be several ticks between two frames.

### Moving platforms
Add **Moving Platform** to a platform with a collider, then move it once per tick:

```csharp
private void FixedUpdate()
{
    platform.MoveTo(start + Vector3.up * Mathf.PingPong(Time.fixedTime, 3f), Quaternion.identity);
}
```

Or set **Source** to an object that an animation moves.

Who comes onto a platform is taken along as fast as the character could brake: at 40 m/s² a platform at 6 m/s has it after 0.15 s. The same goes for who leaves it for other ground, and slides out there. Then it stands still on the platform, however that moves. A wall in the way ends such a slide.

`Velocity` is as seen from the platform. For animations use `OwnVelocity`, what the character does by itself: who is held by a wall while a belt runs below has a velocity, but does not walk.

A platform below another one in the hierarchy rides on it. Where it stands there is what its Transform says seen from the other one, when it is switched on or gets that parent. Platforms that others stand on in the hierarchy must not be mirrored by a negative scale, nor scaled unevenly where something below them is turned. A Transform is drawn between two ticks, or stays behind in ticks that are not drawn. To change the parent while playing and keep the real place, with who stands on it, use the method of the platform:

```csharp
deck.SetParent(ferry.transform);
```

`Position` and `Rotation` tell where a platform is after the last tick, wherever it is drawn.

A platform or a character whose object is switched off is an object like any other: it stands where it was after its last tick (switched off by a `ContactRule`, where it is in that tick), and goes along with what it is below of. On again it starts from where its Transform is by then, at rest. To put it elsewhere, for example into a pool, switch it off first and then write its Transform, or use `Teleport`. What is written to its Transform right before it is switched off is lost. `CaptureState` and `RestoreState` of a platform that is off save and put back its place, and leave it off.

Colliders and children of a platform may be changed at any time. Two changes show nowhere: a collider that is switched off and on again before the next tick, and a mesh that is changed in place. Call `RefreshColliders` after those, otherwise ticks that are played again may differ in the last digits.

After ticks that are not drawn, the Transforms of platforms may stand elsewhere until the next drawn tick. So do not place anything by them there. Nor move a platform or a character that is on by its Transform there: use `Teleport` or `MoveTo` (of a character only while it `IsDriven`), because Unity 2022 and Unity 6 take such a move over at different times. While a platform is on, it sets the center of mass and the inertia of its body, and gives back what was there when it is switched off. The same goes for characters.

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

Who jumps or walks off a moving platform goes on with its speed. So a jump straight up lands where it began, as long as the platform goes straight on at the same speed. To switch that off, clear **Keep Platform Velocity** in the Inspector.

The same goes when the platform is gone under the character: switched off, destroyed, or let through, for example with `Physics.IgnoreCollision`.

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

### Play again
`CaptureState` and `RestoreState` save a character and put it back. The same ticks then give exactly the same result, when all of this is the same as well: the build, the Unity version and the kind of device, the state of the world, input and tick length, the answers of `ContactRule`, and how often physics steps and frames are drawn in between.

When you play several ticks in a row, pass `isLast: false` to `MovementRunner.Step` for all but the last one: the bodies are in place at once, and a later tick draws them. The last one, played in fixed time before the physics step, leaves its move to that step, so that it is drawn sliding. Outside of fixed time, or after the physics step that Unity makes, it puts and draws everything in place at once.

In a physics scene that the game steps itself, `Step` cannot know whether that is done already. In fixed time, also after `WaitForFixedUpdate`, it takes the physics step to be still ahead. When it is not, for example within the `OnTriggerEnter` that comes from it, pass `isLast: false`.

One thing is left out: a platform with a Rigidbody of the game somewhere below it in the hierarchy may come out different in the last digits. Keep such a body out of that hierarchy. A part with a **Moving Platform** of its own is fine.

Two characters that start at exactly the same place and are alike in all else go apart to the side that the order of their creation gives. When a game may create them in another order later, give each one a number that stays the same:

```csharp
mover.TieBreaker = playerId;
```

A state does not hold the collider that the character stands on, as a state is made of values only. Save `Support` and `SupportPlatform` with it and hand them in again: `mover.RestoreState(state, support, platform)`. Left out, whatever lies at the same height now counts as what it stood on.

`RestoreState` puts the Transform there at once, and with that of a platform all platforms and characters below it. The states of the platforms may be put back in any order, and those of the characters after them. A character that is told what it stood on may come first as well. Which platforms are switched on, and what their parents are, is for the game to put back, before the states.

A character stands on one platform, also when others lie in exactly the same place, and stays with it as long as that bears it. When that one goes, the others are new ground. Which of several it comes down on is told by where they are, how they move in that tick and by their shape; only for those that are alike in all of that, by the order in which they were created. Meshes count as alike when they have the same size and the same number of corners and cannot be read (**Read/Write** is off in their import settings). For decks that shall stand in for each other, use one platform and exchange its parts.

## Left to the game
- Camera, animation, turning the model, input
- Sending state over the network

## Known issues
- Only capsules along the Y axis, and only 3D physics.
- Buffers grow, which makes garbage in that tick, when there is more than ever before of these: pairs of characters close together (from 4096 on), colliders around one character (from 4096 on), and parts of one platform (above 4096).
- Unity makes a small object for each collider when a script meets it for the first time, so the first touch of a collider makes garbage once. To have that while loading, call `GetComponentsInChildren<Collider>(true)` on the level.
- In the Unity Editor the first ticks after it was opened make a little garbage once, where functions of Unity are called for the first time. A build with IL2CPP makes none there.
- A character that is enabled within a `ContactRule` makes garbage in that tick and the next when there is no room for it yet. The room grows with the most characters that were ever enabled at once, so for a pool, enable all of them together once while loading.
- Who jumps off a platform next to a rigidbody that rides on it keeps the speed that this body had before the physics step. When the physics stops or turns the body in that same tick, that may be too much.
- When everyone in a crowd pushes, a door that is too narrow for all that come at once can hold them there for good.
- Who runs down stairs so fast that they fall away by about Step Height in one tick leaves the ground and flies until it lands. With 0.3 m and 50 ticks per second that begins at about 14 m/s downwards: a run of 12 m/s on stairs of 51°, or of 24 m/s on stairs of 30°.

## Changelog
See [CHANGELOG.md](CHANGELOG.md).

## License
MIT, see [LICENSE.md](LICENSE.md).
