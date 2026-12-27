# Changelog
All notable changes to this project will be documented in this file.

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
