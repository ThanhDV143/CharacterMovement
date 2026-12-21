using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What is seen of ticks that are played again, in the physics scene that Unity simulates.</summary>
    public class ReplayDrawnTests
    {
        private const int Length = 16;
        private static readonly Vector3 Origin = new(-300f, 0f, -300f);
        private readonly List<GameObject> created = new();
        private CharacterMover mover;
        private MovingPlatform platform;
        private MovingPlatform mounted;

        [DefaultExecutionOrder(-1000)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        [SetUp]
        public void SetUp()
        {
            GameObject floor = Create("Floor", Origin + Vector3.down * 0.5f);
            floor.AddComponent<BoxCollider>().size = new(200f, 1f, 200f);
            GameObject go = Create("Mover", Origin);
            go.SetActive(false);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.center = new(0f, 0.9f, 0f);
            mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            mover.MoveInput = Vector3.right;
            platform = CreatePlatform(Origin + Vector3.forward * 10f, null);
            mounted = CreatePlatform(Origin + new Vector3(3f, 1f, 10f), platform.transform);
            Physics.SyncTransforms();
        }

        private GameObject Create(string name, Vector3 at)
        {
            GameObject go = new(name);
            go.transform.position = at;
            created.Add(go);
            return go;
        }

        private MovingPlatform CreatePlatform(Vector3 at, Transform parent)
        {
            GameObject go = Create("Platform", at);
            go.transform.SetParent(parent, true);
            go.AddComponent<BoxCollider>();
            return go.AddComponent<MovingPlatform>();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            MovementRunner.AutoSimulate = true;
            created.Where(go => go != null).ToList().ForEach(Object.DestroyImmediate);
            created.Clear();
        }

        private static Vector3 GetWay(int tick) => Origin + new Vector3(0.05f * tick, 0f, 10f);

        private static Quaternion GetTurn(int tick) => Quaternion.Euler(0f, 1.5f * tick, 0f);

        /// <summary>Goes back so far that the last tick is this one, and plays all of them.</summary>
        private void Play(CharacterState[] states, PlatformState[] places, PlatformState[] mountedPlaces, int last)
        {
            int from = last - Length;
            platform.RestoreState(places[from]);
            mounted.RestoreState(mountedPlaces[from]);
            mover.RestoreState(states[from]);

            for (int tick = from + 1; tick <= last; tick++)
            {
                platform.MoveTo(GetWay(tick), GetTurn(tick));
                MovementRunner.Step(Time.fixedDeltaTime, tick == last);
                states[tick] = mover.CaptureState();
                places[tick] = platform.CaptureState();
                mountedPlaces[tick] = mounted.CaptureState();
            }
        }

        private static Vector3 GetPivot(CharacterState state) => state.Simulation.Motor.Position + Vector3.down * 0.9f;

        [UnityTest]
        public IEnumerator InAFixedUpdate_TheLastTickIsDrawnAsUsual()
        {
            const int Ticks = 60;
            CharacterState[] states = new CharacterState[Ticks + 1];
            PlatformState[] places = new PlatformState[Ticks + 1];
            PlatformState[] mountedPlaces = new PlatformState[Ticks + 1];
            states[0] = mover.CaptureState();
            places[0] = platform.CaptureState();
            mountedPlaces[0] = mounted.CaptureState();
            MovementRunner.AutoSimulate = false;
            int now = 0;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () =>
            {
                if (now == Ticks)
                {
                    return;
                }

                now++;

                if (now > Length)
                {
                    Play(states, places, mountedPlaces, now);
                    return;
                }

                platform.MoveTo(GetWay(now), GetTurn(now));
                MovementRunner.Step(Time.fixedDeltaTime);
                states[now] = mover.CaptureState();
                places[now] = platform.CaptureState();
                mountedPlaces[now] = mounted.CaptureState();
            };
            int frames = 0;

            while (now < Ticks)
            {
                yield return null;

                if (now <= Length + 1)
                {
                    continue;
                }

                frames++;
                float share = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
                TestAssert.AreEqual(Vector3.Lerp(GetPivot(states[now - 1]), GetPivot(states[now]), share), mover.transform.position, $"character, tick {now}", 2e-3f);
                TestAssert.AreEqual(Vector3.Lerp(places[now - 1].Position, places[now].Position, share), platform.transform.position, $"platform, tick {now}", 2e-3f);
                TestAssert.AreEqual(Vector3.Lerp(mountedPlaces[now - 1].Position, mountedPlaces[now].Position, share), mounted.transform.position, $"mounted, tick {now}", 2e-3f);
                Assert.Less(Quaternion.Angle(Quaternion.Slerp(places[now - 1].Rotation, places[now].Rotation, share), platform.transform.rotation), 0.1f, $"platform, tick {now}");
            }

            Assert.Greater(frames, 5, "setup");
        }

        /// <summary>It was drawn somewhere else before that, and turned otherwise.</summary>
        [UnityTest]
        public IEnumerator InAFixedUpdate_WhatRestsInTheLastTick_IsDrawnWhereItIs([Values(0, 1, 3)] int before, [Values] bool isMovedBefore)
        {
            MovementRunner.AutoSimulate = false;
            mover.MoveInput = Vector3.zero;
            CharacterState state = mover.CaptureState();
            state.Simulation.Velocity = Vector3.zero;
            PlatformState place = platform.CaptureState();
            PlatformState mountedPlace = mounted.CaptureState();
            Vector3 there = Vector3.left * 5f;
            Quaternion turn = Quaternion.Euler(0f, 90f, 0f);
            int steps = 0;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () =>
            {
                steps++;

                if (steps < 5)
                {
                    MovementRunner.Step(Time.fixedDeltaTime);
                }

                if (steps != 5)
                {
                    return;
                }

                state.Simulation.Motor.Position += there;
                state.Rotation = turn;
                place.Position += there;
                place.Rotation = turn;
                mountedPlace.Position = place.Position + turn * new Vector3(3f, 1f, 0f);
                mountedPlace.Rotation = turn;
                platform.RestoreState(place);
                mounted.RestoreState(mountedPlace);
                mover.RestoreState(state);

                for (int i = 0; i < before; i++)
                {
                    if (isMovedBefore)
                    {
                        place.Position += Vector3.forward;
                        mountedPlace.Position += Vector3.forward;
                        platform.MoveTo(place.Position, turn);
                    }

                    MovementRunner.Step(Time.fixedDeltaTime, false);
                }

                MovementRunner.Step(Time.fixedDeltaTime);
            };

            while (steps < 5)
            {
                yield return null;
            }

            for (int frame = 0; frame < 6; frame++)
            {
                TestAssert.AreEqual(place.Position, platform.transform.position, $"platform, frame {frame}", 1e-3f);
                TestAssert.AreEqual(mountedPlace.Position, mounted.transform.position, $"mounted, frame {frame}", 1e-3f);

                // It keeps a little away from the floor.
                TestAssert.AreEqual(GetPivot(state), mover.transform.position, $"character, frame {frame}", 6e-3f);
                Assert.Less(Quaternion.Angle(turn, platform.transform.rotation), 0.1f, $"platform, frame {frame}");
                Assert.Less(Quaternion.Angle(turn, mover.transform.rotation), 0.1f, $"character, frame {frame}");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator InAnUpdate_ItIsDrawnWhereItIs()
        {
            const int Ticks = 40;
            CharacterState[] states = new CharacterState[Ticks + 1];
            PlatformState[] places = new PlatformState[Ticks + 1];
            PlatformState[] mountedPlaces = new PlatformState[Ticks + 1];
            states[0] = mover.CaptureState();
            places[0] = platform.CaptureState();
            mountedPlaces[0] = mounted.CaptureState();
            MovementRunner.AutoSimulate = false;

            for (int tick = 1; tick <= Length; tick++)
            {
                platform.MoveTo(GetWay(tick), GetTurn(tick));
                MovementRunner.Step(Time.fixedDeltaTime);
                states[tick] = mover.CaptureState();
                places[tick] = platform.CaptureState();
                mountedPlaces[tick] = mounted.CaptureState();
            }

            for (int tick = Length; tick <= Ticks; tick++)
            {
                yield return null;
                Assert.IsFalse(Time.inFixedTimeStep, "setup");
                Play(states, places, mountedPlaces, tick);

                // Also some frames later, and after physics steps.
                for (int frame = 0; frame < 4; frame++)
                {
                    TestAssert.AreEqual(mover.Position, mover.transform.position, $"character, tick {tick}, frame {frame}", 1e-4f);
                    TestAssert.AreEqual(GetWay(tick), platform.transform.position, $"platform, tick {tick}, frame {frame}", 1e-4f);
                    TestAssert.AreEqual(mountedPlaces[tick].Position, mounted.transform.position, $"mounted, tick {tick}, frame {frame}", 1e-4f);
                    TestAssert.AreEqual(mountedPlaces[tick].Position, mounted.GetComponent<Rigidbody>().position, $"body of mounted, tick {tick}, frame {frame}", 1e-4f);
                    yield return null;
                }
            }
        }

        /// <summary>As it goes in a game: ticks that Unity draws and moves between, and then so many again in one of them.</summary>
        [UnityTest]
        public IEnumerator OnADeckThatRolls_ItEndsInTheSamePlace()
        {
            const int Ticks = 200;
            Object.DestroyImmediate(mounted.gameObject);
            platform.GetComponent<BoxCollider>().size = new(12f, 1f, 12f);
            platform.GetComponent<BoxCollider>().center = Vector3.down * 0.5f;
            platform.Teleport(Origin + Vector3.up * 5f, Quaternion.identity);
            mover.Teleport(Origin + new Vector3(3f, 5.01f, 2f));
            MovementRunner.AutoSimulate = false;
            CharacterState[] states = new CharacterState[Ticks + 1];
            PlatformState[] places = new PlatformState[Ticks + 1];
            Collider[] supports = new Collider[Ticks + 1];
            MovementContact[][] contacts = new MovementContact[Ticks + 1][];
            List<string> different = new();
            int now = 0;
            int carried = 0;
            Time.timeScale = 10f;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () =>
            {
                now++;

                if (now <= Ticks)
                {
                    Step(now);
                    states[now] = mover.CaptureState();
                    places[now] = platform.CaptureState();
                    supports[now] = mover.Support;
                    contacts[now] = mover.Contacts.ToArray();
                    carried += mover.PlatformVelocity == Vector3.zero ? 0 : 1;
                    return;
                }

                int from = (now - Ticks) * 10;

                if (from + Length > Ticks)
                {
                    return;
                }

                platform.RestoreState(places[from]);
                mover.RestoreState(states[from], supports[from]);

                for (int tick = from + 1; tick <= from + Length; tick++)
                {
                    Step(tick, tick == from + Length);

                    ReplayTests.Compare(states[tick], mover.CaptureState(), $"tick {tick}, mover", different);
                    ReplayTests.Compare(places[tick], platform.CaptureState(), $"tick {tick}, platform", different);
                    ReplayTests.Compare(contacts[tick], mover.Contacts.ToArray(), $"tick {tick}", different);

                    if (!ReferenceEquals(mover.Support, supports[tick]))
                    {
                        different.Add($"tick {tick}, support");
                    }
                }
            };

            void Step(int tick, bool isLast = true)
            {
                float time = tick * 0.02f;
                platform.MoveTo(Origin + new Vector3(Mathf.Sin(time) * 2f, 5f, 0f), Quaternion.Euler(8f * Mathf.Sin(time * 1.1f), time * 10f, 6f * Mathf.Sin(time * 1.4f)));
                mover.MoveInput = tick % 60 < 30 ? Vector3.zero : Quaternion.Euler(0f, tick / 60 * 90f, 0f) * Vector3.right;
                MovementRunner.Step(Time.fixedDeltaTime, isLast);
            }

            while (now < Ticks + Ticks / 10)
            {
                yield return null;
            }

            Assert.Greater(carried, 150, "setup");
            Assert.IsEmpty(different);
        }

        /// <summary>Unity does not simulate that by itself. Until somebody does, what is given to the physics step waits for it.</summary>
        [UnityTest]
        public IEnumerator InAnotherPhysicsScene_TheGameMakesThePhysicsStep([Values] bool isSimulated, [Values] bool isLast)
        {
            Scene other = SceneManager.CreateScene($"ReplayDrawnOther {isSimulated} {isLast}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            Object.DestroyImmediate(mounted.gameObject);
            SceneManager.MoveGameObjectToScene(platform.gameObject, other);

            // It finds its physics scene when it is enabled.
            GameObject rider = Object.Instantiate(mover.gameObject, Origin + new Vector3(0f, 0.502f, 10f), Quaternion.identity);
            created.Add(rider);
            rider.SetActive(false);
            SceneManager.MoveGameObjectToScene(rider, other);
            Object.DestroyImmediate(rider.GetComponent<CharacterMover>());
            CharacterMover riding = rider.AddComponent<CharacterMover>();
            rider.SetActive(true);
            MovementRunner.AutoSimulate = false;
            Rigidbody body = platform.GetComponent<Rigidbody>();
            int steps = -5;
            List<string> wrong = new();
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () =>
            {
                if (steps == 20)
                {
                    return;
                }

                steps++;
                Vector3 there = Origin + new Vector3(0.1f * Mathf.Max(steps, 0), 0f, 10f);
                platform.MoveTo(there, Quaternion.identity);
                MovementRunner.Step(other.GetPhysicsScene(), Time.fixedDeltaTime, isLast);

                if (isSimulated)
                {
                    other.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
                }

                // Only comes to rest until then.
                if (steps <= 0)
                {
                    return;
                }

                // The states are right either way.
                Expect(there, platform.CaptureState().Position, "platform");
                Expect(there + Vector3.up * 0.505f, riding.Position, "rider");
                bool isWaiting = isLast && !isSimulated;
                Expect(isWaiting ? there + Vector3.left * 0.1f : there, body.position, "body");
                Expect((isWaiting ? Origin + Vector3.forward * 10f : there) + Vector3.up * 0.505f, rider.GetComponent<Rigidbody>().position, "body of rider");
            };

            void Expect(Vector3 expected, Vector3 actual, string name)
            {
                if (Vector3.Distance(expected, actual) > 6e-3f)
                {
                    wrong.Add($"{steps} {name} {expected:F4} {actual:F4}");
                }
            }

            while (steps < 20)
            {
                yield return null;
            }

            yield return SceneManager.UnloadSceneAsync(other);
            Assert.IsEmpty(wrong);
        }

        /// <summary>Two ticks in one FixedUpdate, both as if they were the last one.</summary>
        [UnityTest]
        public IEnumerator APlatformThatWaitsForThePhysicsStep_GoesOnFromTheEndOfItsWay()
        {
            MovementRunner.AutoSimulate = false;
            int tick = 0;
            PlatformState captured = default;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () =>
            {
                for (int i = 0; i < 2; i++)
                {
                    // Relative to where it is, as nothing else tells where it starts.
                    PlatformState place = platform.CaptureState();
                    platform.MoveTo(place.Position + Vector3.right, Quaternion.Euler(0f, 10f, 0f) * place.Rotation);
                    MovementRunner.Step(Time.fixedDeltaTime);
                    tick++;
                }

                captured = platform.CaptureState();
            };

            for (int i = 0; i < 5; i++)
            {
                yield return new WaitForFixedUpdate();
                TestAssert.AreEqual(Origin + new Vector3(tick, 0f, 10f), captured.Position, $"tick {tick}", 1e-3f);
                TestAssert.AreEqual(captured.Position, platform.GetComponent<Rigidbody>().position, $"body, tick {tick}", 1e-3f);
                Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 10f * tick, 0f), captured.Rotation), 0.1f);
            }
        }
    }
}
