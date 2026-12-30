# Changelog
All notable changes to this project will be documented in this file.

## [1.0.0-beta.1] - 2026-12-30
Fixed
- Characters that push each other through a door are not thrown back any more by those behind them, and those that are stuck there stand still until their way is free. While such a crowd still moves, one may take a step back now and then, up to about 5 cm in tests. A door too narrow for all that come at once can still hold them there.
- A ceiling stops all of the rise after a jump off a lift, also what the lift has given, and one that slopes stops what leads into it. So does all else that is touched when leaving a platform, also a body, a sharp corner or another character, unless it goes along.
- Who only touches a moving platform and goes on in the air does not keep its own run as if it came from that platform, and is not led to where that platform goes.
- Who is pressed out of a gap between a lift and a ceiling does not fly off as fast as it has slipped out.
- After leaving a platform, two walls at once or a push that also leads aside do not turn what is kept of its speed to somewhere else, and none of it leads into a wall that was touched. A ceiling or a wall that leans takes only its share, whichever way the character runs by itself.
- Who jumps off a train next to a crate that lies on it keeps the speed of the train, however close the crate is.
- Who meets another character in the air and does not push it has no speed left towards it, as at a wall, whatever the rule of the other one is. Before, some was left in that tick, more or less by chance, and led on when the other one was suddenly gone. Who pushes still keeps some.
- A character that joins makes no garbage in the tick any more. The room for it is made when it is enabled, for twice as many each time.
- The first tick of a run does not set up about 400 KiB of memory any more. That is done when the first character is enabled.
- Two characters on a turning platform beside a wall, of which only the idle one would push, are not thrown apart.
- `LastResult.Landed` is told as well after the ground was left so slowly that the character still followed it, also when it goes over the edge in the same tick.
- `LastResult.Landed` is told as well when the ground is gone and the character comes down on something below in the same tick, as after a blow down that breaks the floor.
- Who jumps in the very tick in which a lift takes the place of the ground below goes up with the speed of the lift, as one tick later.
- A platform that lets the character through takes it nowhere any more in that tick: one that becomes a trigger, gets a layer that the character does not collide with, or is ignored with `Physics.IgnoreCollision`. The character still goes on with the speed that it had from the platform before.
- Who has just come down on a moving platform is not thrown back against its way when the platform breaks, stops or gets slower at once, also next to a wall, after a dash or with other ground just below.
- `LastResult.LandingSpeed` counts an impulse or acceleration down in the tick in which a lift arrives.
- No garbage when up to 90 characters come close together, turn or grow at the same time for the first time. See "Known issues" in the README for what still makes buffers grow.
- Who pushes whom does not depend on the order in which the characters were created, also far from the origin. The same goes for who turns or grows first. Only two at exactly the same place that are alike in size, motion, input and direction still need `TieBreaker` for that.
- Ticks that are played again give the same result bit by bit, also with platforms made of several parts, after platforms were switched on or off, and whatever has happened in the physics scene before. The same for the order in which characters, platforms and walls were created, except for platforms alike in shape at exactly the same place. See "Play again" in the README for what is left out.
- Who stands on a platform stays on it beside other ground of the same height, and does not change to that in one tick and back in the next.
- A platform that was put somewhere gives who stands on it no speed in the next tick, also when it is moved from there at once.
- A blow down on a platform that rolls or pitches is no landing for who already stood on it. One on a floor that has just gone down is.
- `LastResult.Landed` is told as well when a platform that rises catches up with who still rises more slowly.
- After ticks that are not drawn (`MovementRunner.Step` with `isLast: false`), platforms and the bodies of characters are not thrown back to where they were drawn last when anything syncs the Transforms: `Physics.SyncTransforms`, `Physics.Simulate`, or a new object on a platform. On Unity 6 that flung who stood on the platform.
- A platform that is switched on below a moving one, or gets it as parent, lies where it was built on it, wherever the moving one is drawn just then.
- Ticks that are played again give the same result as well when the game changes a collider of a platform that has turned.
- The same for ticks in FixedUpdate that are played again after the physics step, with platforms that move and characters that turn.
- A platform that is teleported takes those mounted on it along to their places on it.
- Nobody is held back before an open way any more, neither in a crowd that is stuck nor where no way was found for all of it.
- A platform or a character that is switched off stays where it was after its last tick, goes along with what it is below of, and is where the game puts it from then on. What is written to its Transform right before is lost: switch it off first. Before, a deck that was off stayed behind in the world while its mount went on, a character that was switched off after ticks that were not drawn came back where it was drawn last, and one that was off could be thrown back when a platform above it was moved. One that was switched off and on while it was drawn sliding lost the way of the last tick, and one that a `ContactRule` switched off went back to where that tick had begun.
- A tick that is played right after the physics step of Unity, for example after a `WaitForFixedUpdate`, stands and is drawn at its end at once. Before, a platform lost that move when the next tick came in a `FixedUpdate`, and its riders did not.
- A platform that a `ContactRule` switches off, puts elsewhere and switches on again stays there, and is not drawn where it was going any more.
- A platform whose component is switched off and on after ticks that were not drawn does not throw back what is mounted on it any more.
- A platform may have a `Source` or a mount that has never been active.
- Ticks that are played again give the same result as well when a parent without a platform gets another scale, and when a character turns above two platforms that move in that tick.
- Which of two platforms with different meshes at exactly the same place holds the character does not depend on which was created first.
- `RestoreState` with the platform only finds the collider that the character stood on.
- The first ticks of a run make no garbage of their own any more in a build with IL2CPP. For what Unity makes itself, there and in the Editor, see "Known issues" in the README.

Added
- `CharacterMover.OwnVelocity`: what the character does by itself, for its animation. `Velocity` is as seen from the platform below.
- `CharacterMover.TieBreaker`: tells apart two characters at exactly the same place that are alike in all else, for games that create them again in another order.
- `MovingPlatform.SetParent`: gets another parent and stays where it really is, with who stands on it.
- `MovingPlatform.Position` and `Rotation`: where it is after the last tick, wherever it is drawn.
- `MovingPlatform.RefreshColliders`, after changes of a collider that nothing shows.
- `CharacterMover.SupportPlatform`, and it can be handed in to `RestoreState`.

Changed
- `RestoreState` puts the Transforms there at once, with those of platforms and characters below a platform. The states of platforms may be put back in any order.
- Who stands on a moving platform that is switched off or destroyed goes on with its speed, as after a jump, also right after it has walked there from another platform. Before, it fell straight down. To have that again, clear Keep Platform Velocity in the Inspector.
- One rule for the speed that comes from a platform: the ground takes the character along, and brakes it, by at most Ground Deceleration in each tick, whatever it does by itself.
  - Who has just landed on a belt and dashes is not at once as fast as the belt. The speed of the belt comes on top of the dash step by step.
  - Who steps from a belt onto still ground slides out: about 0.45 m from 6 m/s. The same for a belt that stops right after the landing. Who has come to rest on a belt stops with it.
  - A wall ends the slide for good, however shortly it is there. Who is let go of goes on with the belt at once if the belt had already brought it up to its speed. Otherwise it starts from a stand again.
  - In the air an impulse is braked as always, and the speed of the platform stays. Who is held by a wall there starts from a stand when steered away from it.
- `SimulationState` has `OwnVelocity`, `GivenVelocity`, `GroundVelocity`, `IsSettled` and `WayToSupport` instead of `KeptVelocity`. `Velocity` is worked out from them. `PlatformState` has the new fields `ShapePosition` and `ShapeRotation`. States that were saved before do not fit any more.
- Several walls that close in at once all push at the same time. Where they leave a way out, the character gets there, and it is crushed only where there is none.
- Less time for characters that stand close together: on stairs, beside walls and at doors, on slopes made of boxes and on level floors made of a mesh. Also for those that ride on platforms.

## [0.1.0-beta.2] - 2026-12-27
Added
- Unity 6.3 is supported, also with several physics scenes.
- Who jumps or walks off a moving platform keeps its speed. To switch that off, clear Keep Platform Velocity in the Inspector.
- `LastResult.Landed` and `LastResult.LandingSpeed`.
- Characters can be moved to a scene with other physics.
- Sample Getting Started. It also shows how to push rigidbodies.
- A new Character Mover comes with a capsule for a person. Tooltips in the Inspector.
- A capsule along another axis, a scale of zero and an Up without direction are told in the Console, and the character is switched off.

Changed
- `KinematicMotor`, `MovementSimulation`, their settings, `MovementRequest`, `MovementInput` and `PlatformCarry` are not public any more. Use `CharacterMover`.
- `CharacterMover` and `MovingPlatform` are awake before other scripts. Before that they can be read, and say clearly that they cannot be moved.

If you come from 0.1.0-beta.1
- Remove code that adds `PlatformVelocity` as an impulse in a jump. Otherwise that speed counts twice.
- States that were saved with it do not fit any more: `SimulationState` and `CharacterState` have new fields.

## [0.1.0-beta.1] - 2026-12-22
First beta. The API may still change before 1.0.0.

- `CharacterMover`: walking, jumping, slopes, steps, crouching, external forces, any up direction and gravity.
- `MovingPlatform`: lifts, turntables and decks that carry characters.
- `ContactRule`: characters block, push or pass each other.
- `VelocityPhase`: dashes, charges and root motion.
- State that can be saved, restored and played again, and characters driven from elsewhere, for network games.

Known issues
- Unity 6: characters in a physics scene of their own (`LocalPhysicsMode.Physics3D`) are not pushed out of what they overlap. The default physics scene is not affected by this. Unity 6 is not fully tested yet.
