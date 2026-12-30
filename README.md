# ThanhDV.CharacterMovement
Kinematic character movement for 3D games in Unity: slopes, steps, moving platforms, contacts between characters, dashes and root motion, any up direction.

This is the Unity project in which the package is made. **How to install and use it is in the [README of the package](Packages/thanhdv.character-movement/README.md)**, what has changed is in its [changelog](Packages/thanhdv.character-movement/CHANGELOG.md).

## What is where
| | |
|---|---|
| `Packages/thanhdv.character-movement` | The package: `Runtime`, `Tests`, and a sample to start from in `Samples~` |
| `Assets/Demo` | A scene with everything the package can do, and scripts that show how |

## Try the demo
Open the project with Unity 2022.3 and play `Assets/Demo/Demo.unity`.

| Key | |
|---|---|
| W A S D, mouse | Walk, look around |
| Left Shift | Sprint. In the air beside a wall: run along it |
| Space | Jump, also off a wall |
| Left Control | Crouch |
| X | Climb up onto what is in the way you walk |
| Left mouse button | Attack |
| E, F, Q | Dash or leap where you walk, charge at the target |
| C | Mark a place, then dash back there |
| 1 to 5 | Knock back, stun, root, slow or freeze the target. T: the player instead |
| B | As if a server puts the player somewhere else |
| R | Start again |

## Run the tests
**Window** > **General** > **Test Runner** > **PlayMode**. All of them run on Unity 2022.3 and Unity 6.3.

## License
[MIT](LICENSE.md)
