# Changelog
All notable changes to this project will be documented in this file.

## [0.1.0-beta.1] - 2026-12-22
First beta. The API may still change before 1.0.0.

- `CharacterMover`: walking, jumping, slopes, steps, crouching, external forces, any up direction and gravity.
- `MovingPlatform`: lifts, turntables and decks that carry characters.
- `ContactRule`: characters block, push or pass each other.
- `VelocityPhase`: dashes, charges and root motion.
- State that can be saved, restored and played again, and characters driven from elsewhere, for network games.

Known issues
- Unity 6: characters in a physics scene of their own (`LocalPhysicsMode.Physics3D`) are not pushed out of what they overlap. The default physics scene is not affected by this. Unity 6 is not fully tested yet.
