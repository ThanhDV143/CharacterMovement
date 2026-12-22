using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Walls, doors and lifts that come by a character which does not stand on them.</summary>
    public class MovingWallTests
    {
        private const float Radius = 0.4f;
        private static readonly Vector3 Origin = new(-300f, 0f, 300f);
        private readonly List<GameObject> created = new();
        private float fixedDeltaTime;

        [DefaultExecutionOrder(-1000)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        private struct Watched
        {
            /// <summary>Except while crushed.</summary>
            public float Overlap;
            public int Crushed;
            public int FirstCrushed;
            public float LargestStep;
            public int Airborne;
        }

        [SetUp]
        public void SetUp()
        {
            fixedDeltaTime = Time.fixedDeltaTime;
            Time.timeScale = 10f;
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = fixedDeltaTime;

            foreach (GameObject go in created)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            created.Clear();
        }

        private GameObject CreateBox(Vector3 center, Vector3 size, Vector3 pivot = default, Transform parent = null)
        {
            GameObject go = new("Box");
            created.Add(go);
            go.transform.SetParent(parent, false);
            go.transform.position = Origin + center + pivot;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.center = -pivot;
            return go;
        }

        private MovingPlatform CreateMoving(Vector3 center, Vector3 size, Vector3 pivot = default, Transform parent = null)
        {
            return CreateBox(center, size, pivot, parent).AddComponent<MovingPlatform>();
        }

        private void CreateFloor()
        {
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 200f));
        }

        private CharacterMover CreateMover(Vector3 at)
        {
            GameObject go = new("Mover");
            created.Add(go);
            go.SetActive(false);
            go.transform.position = Origin + at;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = Radius;
            capsule.center = new(0f, 0.9f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            Physics.SyncTransforms();
            return mover;
        }

        private static Vector3 GetPlace(CharacterMover mover) => mover.GetComponent<Rigidbody>().position - Origin;

        /// <summary>Against everything that was created, where the bodies are after the tick.</summary>
        private float GetOverlap(CharacterMover mover)
        {
            CapsuleCollider capsule = mover.GetComponent<CapsuleCollider>();
            Rigidbody body = mover.GetComponent<Rigidbody>();
            float deepest = 0f;

            foreach (GameObject go in created)
            {
                if (go == null || go == mover.gameObject || !go.TryGetComponent(out Collider other))
                {
                    continue;
                }

                Rigidbody otherBody = other.attachedRigidbody;
                Vector3 position = otherBody != null ? otherBody.position : go.transform.position;
                Quaternion rotation = otherBody != null ? otherBody.rotation : go.transform.rotation;

                if (Physics.ComputePenetration(capsule, body.position, body.rotation, other, position, rotation, out _, out float depth))
                {
                    deepest = Mathf.Max(deepest, depth);
                }
            }

            return deepest;
        }

        /// <param name="tick">Called before each tick with its number, from 1.</param>
        private IEnumerator Run(CharacterMover mover, int ticks, Action<int> tick, Action<Watched> done, Action<int> after = null)
        {
            GameObject go = new("Driver");
            created.Add(go);
            Driver driver = go.AddComponent<Driver>();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Watched watched = default;
            int count = 0;
            Vector3 last = GetPlace(mover);
            driver.Tick = () => tick(++count);

            while (count < ticks)
            {
                int before = count;
                yield return new WaitForFixedUpdate();

                if (count == before)
                {
                    continue;
                }

                watched.Overlap = mover.LastResult.Crushed ? watched.Overlap : Mathf.Max(watched.Overlap, GetOverlap(mover));
                watched.LargestStep = Mathf.Max(watched.LargestStep, Vector3.Distance(last, GetPlace(mover)));
                last = GetPlace(mover);
                watched.Airborne += mover.IsGrounded ? 0 : 1;

                if (mover.LastResult.Crushed)
                {
                    watched.Crushed++;
                    watched.FirstCrushed = watched.FirstCrushed == 0 ? count : watched.FirstCrushed;
                }

                after?.Invoke(count);
            }

            driver.Tick = null;
            TestContext.WriteLine($"overlap {watched.Overlap * 1000f:F2} mm, crushed {watched.Crushed} from {watched.FirstCrushed}, "
                + $"largest step {watched.LargestStep:F3}, airborne {watched.Airborne}, ends at {last:F4}");
            done(watched);
        }

        private static void AssertClean(Watched watched)
        {
            Assert.Less(watched.Overlap, 1e-3f, "overlap");
            Assert.Zero(watched.Crushed, "crushed");
            Assert.Zero(watched.Airborne, "ticks off the ground");
        }

        /// <summary>A wall sweeps 6 m along x, past the character at 0.</summary>
        [UnityTest]
        public IEnumerator Wall_TakesTheCharacterAlong([Values(2f, 10f, 30f)] float speed, [Values(0.05f, 0.1f)] float thickness,
            [Values(0f, 35f)] float yaw, [Values("idle", "towards", "away", "along")] string walk, [Values(30, 50, 120)] int rate)
        {
            Time.fixedDeltaTime = 1f / rate;
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Vector3 from = new(-3f, 1.5f, 0f);
            MovingPlatform wall = CreateMoving(from, new(thickness, 3f, 40f));
            wall.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Physics.SyncTransforms();
            Vector3 normal = wall.transform.right;
            mover.MoveInput = walk switch { "towards" => Vector3.left, "away" => Vector3.right, "along" => Vector3.forward, _ => Vector3.zero };
            int ticks = Mathf.RoundToInt(6f / speed * rate);
            float closest = float.PositiveInfinity;
            Watched watched = default;

            yield return Run(mover, ticks, tick => wall.MoveTo(Origin + from + Vector3.right * (6f * tick / ticks), wall.transform.rotation), w => watched = w,
                _ => closest = Mathf.Min(closest, Vector3.Dot(mover.GetComponent<Rigidbody>().position - wall.GetComponent<Rigidbody>().position, normal)));

            AssertClean(watched);
            float touching = 0.5f * thickness + Radius;
            Assert.Greater(closest, touching - 1e-3f, "passed through");

            if (walk is "idle" or "towards")
            {
                Vector3 place = mover.GetComponent<Rigidbody>().position - wall.GetComponent<Rigidbody>().position;
                Assert.Less(Vector3.Dot(place, normal), touching + 0.02f, "thrown ahead of the wall");
            }
        }

        [UnityTest]
        public IEnumerator Door_TakesTheCharacterAlong([Values(45f, 180f, 720f)] float speed, [Values(0.6f, 1.2f, 1.8f)] float distance, [Values(-1f, 1f)] float side,
            [Values(0f, 1f)] float input)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(new(distance, 0f, side * 0.9f));
            mover.MoveInput = new(0f, 0f, -side * input);
            // The hinge is at the origin, and the leaf lies along x.
            MovingPlatform door = CreateMoving(new(1.1f, 1.25f, 0f), new(2.2f, 2.5f, 0.06f), new(-1.1f, 0f, 0f));
            int ticks = Mathf.RoundToInt(90f / speed / Time.fixedDeltaTime);
            Watched watched = default;
            float closest = float.PositiveInfinity;

            yield return Run(mover, ticks, tick => door.MoveTo(Origin + new Vector3(0f, 1.25f, 0f), Quaternion.Euler(0f, -side * 90f * tick / ticks, 0f)), w => watched = w,
                _ =>
                {
                    Rigidbody body = door.GetComponent<Rigidbody>();
                    Vector3 place = Quaternion.Inverse(body.rotation) * (mover.GetComponent<Rigidbody>().position - body.position);
                    closest = place.x is > 0f and < 2.2f ? Mathf.Min(closest, side * place.z) : closest;
                });

            AssertClean(watched);
            Assert.Greater(closest, 0.03f + Radius - 1e-3f, "passed through");
        }

        [UnityTest]
        public IEnumerator RecedingWall_LeavesTheCharacterAlone()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform wall = CreateMoving(new(Radius + 0.06f, 1.5f, 0f), new(0.1f, 3f, 4f));
            Watched watched = default;
            yield return Run(mover, 50, tick => wall.MoveTo(Origin + new Vector3(Radius + 0.06f + 0.2f * tick, 1.5f, 0f), Quaternion.identity), w => watched = w);
            AssertClean(watched);
            TestAssert.AreEqual(Vector3.zero, Vector3.ProjectOnPlane(GetPlace(mover), Vector3.up), "place", 1e-4f);
        }

        /// <summary>Walks after a wall that is faster, and is not slowed down by it.</summary>
        [UnityTest]
        public IEnumerator RecedingWall_DoesNotBlock()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform wall = CreateMoving(new(Radius + 1f, 1.5f, 0f), new(0.1f, 3f, 4f));
            mover.MoveInput = Vector3.right;
            float slowest = float.PositiveInfinity;
            Watched watched = default;
            float speed = 0f;
            float x = Radius + 1f;

            yield return Run(mover, 100, tick =>
            {
                x += tick > 40 ? 0.2f : 0f;
                wall.MoveTo(Origin + new Vector3(x, 1.5f, 0f), Quaternion.identity);
            }, w => watched = w, tick =>
            {
                speed = mover.Velocity.x;
                slowest = tick > 70 ? Mathf.Min(slowest, speed) : slowest;
            });

            AssertClean(watched);
            Assert.AreEqual(speed, slowest, 0.05f);
            Assert.Greater(speed, 1f);
        }

        /// <summary>Crushed in the first tick that leaves too little room, and not before.</summary>
        [UnityTest]
        public IEnumerator Wall_CrushesAgainstAWall([Values(1f, 5f, 30f)] float speed, [Values(0f, 1f, -1f)] float input)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            mover.MoveInput = Vector3.right * input;
            CreateBox(new(2f, 1.5f, 0f), new(0.1f, 3f, 8f));
            // So that 2 mm are left in the tick before at most speeds.
            MovingPlatform wall = CreateMoving(new(-2.002f, 1.5f, 0f), new(0.1f, 3f, 8f));
            float step = speed * Time.fixedDeltaTime;
            int tooNarrow = Mathf.FloorToInt((4.002f - 0.1f - 2f * Radius) / step) + 1;
            Watched watched = default;
            yield return Run(mover, tooNarrow, tick => wall.MoveTo(Origin + new Vector3(-2.002f + step * tick, 1.5f, 0f), Quaternion.identity), w => watched = w);
            Assert.AreEqual(tooNarrow, watched.FirstCrushed);
            Assert.Less(watched.Overlap, 1e-3f);
        }

        [UnityTest]
        public IEnumerator DoubleDoor_ClosesOnTheCharacter([Values(1f, 5f, 20f)] float speed, [Values(0f, 0.5f, -0.9f)] float at, [Values(true, false)] bool isWide)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(new(at, 0f, 0f));
            MovingPlatform left = CreateMoving(new(-2f, 1.5f, 0f), new(0.1f, 3f, 4f));
            MovingPlatform right = CreateMoving(new(2f, 1.5f, 0f), new(0.1f, 3f, 4f));
            float step = speed * Time.fixedDeltaTime;
            float room = Radius + 0.05f;
            int tooNarrow = Mathf.FloorToInt((2f - room) / step) + 1;
            int ticks = isWide ? tooNarrow - 1 : tooNarrow;
            Watched watched = default;

            yield return Run(mover, ticks, tick =>
            {
                left.MoveTo(Origin + new Vector3(-2f + step * tick, 1.5f, 0f), Quaternion.identity);
                right.MoveTo(Origin + new Vector3(2f - step * tick, 1.5f, 0f), Quaternion.identity);
            }, w => watched = w);

            if (isWide)
            {
                AssertClean(watched);
            }
            else
            {
                Assert.AreEqual(tooNarrow, watched.FirstCrushed);
            }
        }

        /// <summary>Two walls that cross each other push it at once, also past their ends. There is always a way out.</summary>
        [UnityTest]
        public IEnumerator TwoWalls_PushAtOnce([Values(2f, 10f, 30f)] float speed, [Values(60f, 90f, 120f)] float between, [Values(true, false)] bool isSwapped,
            [Values(0f, 2.3f, -2.3f)] float aside)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Quaternion[] turns = { Quaternion.Euler(0f, isSwapped ? between : 0f, 0f), Quaternion.Euler(0f, isSwapped ? 0f : between, 0f) };
            MovingPlatform[] walls = new MovingPlatform[2];
            Vector3 GetCenter(int i, float share) => turns[i] * new Vector3(4f * share - 1f, 1.5f, i == 0 ? 0f : aside);

            for (int i = 0; i < 2; i++)
            {
                walls[i] = CreateMoving(GetCenter(i, 0f), new(0.1f, 3f, i == 0 ? 40f : 4f));
                walls[i].transform.rotation = turns[i];
            }

            Physics.SyncTransforms();
            int ticks = Mathf.RoundToInt(4f / speed / Time.fixedDeltaTime);
            Watched watched = default;

            yield return Run(mover, ticks, tick =>
            {
                for (int i = 0; i < 2; i++)
                {
                    walls[i].MoveTo(Origin + GetCenter(i, (float)tick / ticks), turns[i]);
                }
            }, w => watched = w);

            AssertClean(watched);
        }

        /// <summary>Pushed into a static wall that stands at an angle, it gets out along that.</summary>
        [UnityTest]
        public IEnumerator Wall_PushesAlongASlantedWall([Values(2f, 10f, 30f)] float speed, [Values(30f, 45f, 60f)] float yaw)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            GameObject slanted = CreateBox(new(1.5f, 1.5f, 0f), new(0.2f, 3f, 20f));
            slanted.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            MovingPlatform wall = CreateMoving(new(-1f, 1.5f, 0f), new(0.1f, 3f, 40f));
            int ticks = Mathf.RoundToInt(3f / speed / Time.fixedDeltaTime);
            Watched watched = default;
            yield return Run(mover, ticks, tick => wall.MoveTo(Origin + new Vector3(-1f + 3f * tick / ticks, 1.5f, 0f), Quaternion.identity), w => watched = w);
            AssertClean(watched);
            Assert.Greater(GetPlace(mover).x, 2f, "passed through");
        }

        [UnityTest]
        public IEnumerator Lift_TakesUpTheCharacterAboveIt([Values(2f, 10f, 30f)] float speed, [Values(0.1f, 0.5f)] float thickness)
        {
            CharacterMover mover = CreateMover(new(0f, 3f, 0f));
            MovingPlatform lift = CreateMoving(new(0f, -0.5f * thickness, 0f), new(4f, thickness, 4f));
            int ticks = Mathf.RoundToInt(6f / speed / Time.fixedDeltaTime);
            Watched watched = default;
            yield return Run(mover, ticks, tick => lift.MoveTo(Origin + new Vector3(0f, -0.5f * thickness + 6f * tick / ticks, 0f), Quaternion.identity), w => watched = w);
            Assert.Less(watched.Overlap, 1e-3f);
            Assert.Zero(watched.Crushed);
            Assert.AreEqual(6f, GetPlace(mover).y, 0.02f);
            Assert.IsTrue(mover.IsGrounded);
        }

        /// <summary>A flat press comes down. It does not shove the character out sideways.</summary>
        [UnityTest]
        public IEnumerator Press_CrushesFromAbove([Values(1f, 10f, 30f)] float speed)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform press = CreateMoving(new(0f, 5.502f, 0f), new(3f, 1f, 3f));
            float step = speed * Time.fixedDeltaTime;
            int tooLow = Mathf.FloorToInt((5.002f - 1.8f) / step) + 1;
            Watched watched = default;
            yield return Run(mover, tooLow, tick => press.MoveTo(Origin + new Vector3(0f, 5.502f - step * tick, 0f), Quaternion.identity), w => watched = w);
            Assert.AreEqual(tooLow, watched.FirstCrushed);
            Assert.Less(watched.Overlap, 1e-3f);
            Assert.AreEqual(0f, new Vector2(GetPlace(mover).x, GetPlace(mover).z).magnitude, 1e-3f);
        }

        /// <summary>Of the platform and of the wall, which has to gain on it.</summary>
        private static readonly (float, float)[] MeetingSpeeds = { (-20f, -5f), (-20f, 0f), (-20f, 20f), (-5f, 0f), (-5f, 20f), (5f, 20f) };

        /// <summary>The platform under the character and the wall that meets it both move.</summary>
        [UnityTest]
        public IEnumerator Wall_MeetsARider([ValueSource(nameof(MeetingSpeeds))] (float, float) speeds)
        {
            (float platformSpeed, float wallSpeed) = speeds;
            MovingPlatform platform = CreateMoving(new(0f, -0.5f, 0f), new(30f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform wall = CreateMoving(new(-3f, 1.6f, 0f), new(0.1f, 3f, 6f));
            float seconds = 8f / (wallSpeed - platformSpeed);
            int ticks = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
            Watched watched = default;
            yield return Run(mover, ticks, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                platform.MoveTo(Origin + new Vector3(platformSpeed * time, -0.5f, 0f), Quaternion.identity);
                wall.MoveTo(Origin + new Vector3(-3f + wallSpeed * time, 1.6f, 0f), Quaternion.identity);
            }, w => watched = w);
            AssertClean(watched);
            Assert.AreEqual(Radius + 0.05f, GetPlace(mover).x - (-3f + wallSpeed * ticks * Time.fixedDeltaTime), 0.02f);
        }

        /// <summary>The wall starts 5 cm behind the character and comes no closer, even if it ends each tick where the character was before.</summary>
        [UnityTest]
        public IEnumerator Wall_RightBehindARider_ChangesNothing([Values(20f, -20f)] float wallSpeed)
        {
            MovingPlatform platform = CreateMoving(new(0f, -0.5f, 0f), new(30f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform wall = CreateMoving(new(-0.5f, 1.6f, 0f), new(0.1f, 3f, 6f));
            float furthest = 0f;
            Watched watched = default;
            yield return Run(mover, 20, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                platform.MoveTo(Origin + new Vector3(20f * time, -0.5f, 0f), Quaternion.identity);
                wall.MoveTo(Origin + new Vector3(-0.5f + wallSpeed * time, 1.6f, 0f), Quaternion.identity);
            }, w => watched = w, _ =>
            {
                Vector3 place = mover.GetComponent<Rigidbody>().position - platform.GetComponent<Rigidbody>().position;
                furthest = Mathf.Max(furthest, new Vector2(place.x, place.z).magnitude);
            });
            AssertClean(watched);
            Assert.Less(furthest, 1e-3f, "moved on the platform");
        }

        /// <summary>The floor drives over a fast one, close to walls of that.</summary>
        [UnityTest]
        public IEnumerator UpperPlatform_DrivesAgainstAWallOfAFastLowerOne([Values(0f, 30f)] float lowerSpeed, [Values(1f, 10f)] float upperSpeed)
        {
            MovingPlatform lower = CreateMoving(new(0f, -2.5f, 0f), new(30f, 1f, 8f));
            CreateBox(new(3f, 0f, 0f), new(0.1f, 4f, 8f), default, lower.transform);
            MovingPlatform upper = CreateMoving(new(-1f, -0.5f, 0f), new(5f, 1f, 4f), default, lower.transform);
            CharacterMover mover = CreateMover(Vector3.zero);
            Vector3 from = upper.transform.localPosition;
            int ticks = Mathf.RoundToInt(4f / upperSpeed / Time.fixedDeltaTime);
            Watched watched = default;
            yield return Run(mover, ticks, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                lower.MoveTo(Origin + new Vector3(lowerSpeed * time, -2.5f, 0f), Quaternion.identity);
                upper.MoveTo(from + Vector3.right * (4f * tick / ticks), Quaternion.identity);
            }, w => watched = w);
            AssertClean(watched);
            Assert.AreEqual(3f - 0.05f - Radius, GetPlace(mover).x - lowerSpeed * ticks * Time.fixedDeltaTime, 0.02f);
        }

        /// <summary>Tight, but it fits.</summary>
        [UnityTest]
        public IEnumerator Wall_ClosesToANarrowGap([Values(0.002f, 0.005f, 0.008f)] float spare)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            float half = Radius + 0.5f * spare + 0.05f;
            CreateBox(new(half + 0.05f, 1.5f, 0f), new(0.1f, 3f, 4f));
            MovingPlatform wall = CreateMoving(new(-half - 0.15f, 1.5f, 0f), new(0.1f, 3f, 4f));
            Watched watched = default;
            yield return Run(mover, 20, tick => wall.MoveTo(Origin + new Vector3(tick == 1 ? -half - 0.05f : -half + 0.05f, 1.5f, 0f), Quaternion.identity), w => watched = w);
            AssertClean(watched);
            Assert.AreEqual(0.05f, GetPlace(mover).x, 5e-3f);
        }

        /// <summary>Carried against a wall and walking away from it, also while something goes by that does not touch the character.</summary>
        [UnityTest]
        public IEnumerator WallNearby_ChangesNothingForARider([Values(true, false)] bool hasNeighbour)
        {
            MovingPlatform platform = CreateMoving(new(0f, -0.5f, 0f), new(60f, 1f, 8f));
            CreateBox(new(0.6f, 1.6f, 0f), new(0.1f, 3f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            mover.MoveInput = Vector3.left;
            MovingPlatform neighbour = hasNeighbour ? CreateMoving(new(0f, 1.6f, -0.5f), new(20f, 3f, 0.05f)) : null;
            Watched watched = default;

            yield return Run(mover, 40, tick =>
            {
                platform.MoveTo(Origin + new Vector3(0.2f * tick, -0.5f, 0f), Quaternion.identity);

                if (hasNeighbour)
                {
                    neighbour.MoveTo(Origin + new Vector3(tick % 2, 1.6f, -0.5f), Quaternion.identity);
                }
            }, w => watched = w);

            AssertClean(watched);
            Assert.AreEqual(0.55f - Radius, GetPlace(mover).x, 0.01f);
        }

        [UnityTest]
        public IEnumerator Lift_TakesUpAJumpingCharacter()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform lift = CreateMoving(new(0f, -0.2f, 0f), new(4f, 0.2f, 4f));
            Watched watched = default;

            yield return Run(mover, 10, tick =>
            {
                if (tick == 1)
                {
                    mover.Jump();
                }

                lift.MoveTo(Origin + new Vector3(0f, -0.2f + 0.2f * tick, 0f), Quaternion.identity);
            }, w => watched = w);

            Assert.Zero(watched.Crushed);
            Assert.Less(watched.Overlap, 1e-3f);
            Assert.Greater(GetPlace(mover).y, 1.9f);
        }

        /// <summary>The post holds the rider back, so the wall that keeps pace with the platform catches up.</summary>
        [UnityTest]
        public IEnumerator Wall_AsFastAsThePlatform_MeetsARiderThatIsHeldBack([Values(0.1f, 0.4f, 1f)] float step)
        {
            MovingPlatform platform = CreateMoving(new(0f, -0.5f, 0f), new(60f, 1f, 8f));
            CreateBox(new(1f, 1.6f, 0f), new(0.05f, 3f, 6f));
            MovingPlatform wall = CreateMoving(new(-0.5f, 1.6f, 0f), new(0.05f, 3f, 6f));
            CharacterMover mover = CreateMover(Vector3.zero);
            // The room between both is 1.45 m at first.
            int tooNarrow = Mathf.FloorToInt((1.45f - 2f * Radius) / step) + 1;
            Watched watched = default;

            yield return Run(mover, tooNarrow, tick =>
            {
                platform.MoveTo(Origin + new Vector3(step * tick, -0.5f, 0f), Quaternion.identity);
                wall.MoveTo(Origin + new Vector3(-0.5f + step * tick, 1.6f, 0f), Quaternion.identity);
            }, w => watched = w);

            Assert.AreEqual(tooNarrow, watched.FirstCrushed);
            Assert.Less(watched.Overlap, 1e-3f);
        }

        /// <summary>At 1.8 degrees per tick the corner is wide enough until tick 28.</summary>
        [UnityTest]
        public IEnumerator Door_CrushesInACorner()
        {
            CreateFloor();
            CreateBox(new(-0.05f, 1.5f, 2.5f), new(0.1f, 3f, 5f));
            CreateBox(new(1.5f, 1.5f, 1.65f), new(3f, 3f, 0.1f));
            CharacterMover mover = CreateMover(new(0.45f, 0f, 1.15f));
            MovingPlatform door = CreateMoving(new(1.1f, 1.25f, 0f), new(2.2f, 2.5f, 0.06f), new(-1.1f, 0f, 0f));
            Watched watched = default;
            yield return Run(mover, 29, tick => door.MoveTo(Origin + new Vector3(0f, 1.25f, 0f), Quaternion.Euler(0f, -1.8f * tick, 0f)), w => watched = w);
            Assert.AreEqual(29, watched.FirstCrushed);
            Assert.Less(watched.Overlap, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Wall_LeavesNoGarbage()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform wall = CreateMoving(new(-1f, 1.5f, 0f), new(0.1f, 3f, 4f));
            int count = 0;
            Action<int> move = tick => wall.MoveTo(Origin + new Vector3(-1f + 0.04f * tick, 1.5f, 0f), Quaternion.identity);
            yield return Run(mover, 60, tick => move(count = tick), _ => { });
            MonoBehaviour runner = (MonoBehaviour)Object.FindObjectOfType(typeof(MoverRunner));
            System.Reflection.MethodInfo method = typeof(MoverRunner).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Action simulate = (Action)method.CreateDelegate(typeof(Action), runner);

            Assert.That(() =>
            {
                move(count + 1);
                simulate();
            }, new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
            Assert.Greater(GetPlace(mover).x, 0f);
        }
    }
}
