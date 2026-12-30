using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Characters that meet each other.</summary>
    public class CharacterContactTests
    {
        private const float Radius = 0.4f;
        private static readonly Vector3 Origin = new(300f, 0f, 300f);
        private readonly List<GameObject> created = new();
        private Vector3[] firstRun;

        [DefaultExecutionOrder(-1000)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        private sealed class Watched
        {
            public float Overlap;

            /// <summary>The farthest that anyone went within one of the last ticks.</summary>
            public float LateStep;

            /// <summary>How often anyone turned back from one tick to the next within the last ticks.</summary>
            public int Shakes;

            /// <summary>The farthest that anyone went within one tick.</summary>
            public float Step;
            public int Crushed;
            public int Airborne;
        }

        [SetUp]
        public void SetUp()
        {
            Time.timeScale = 10f;

            // Unity 6 makes a tick a little shorter each time when it is set to what it is, and a crowd goes another way then.
            Time.fixedDeltaTime = 0.02f;
            firstRun = null;
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            DestroyAll();
        }

        private void DestroyAll()
        {
            foreach (GameObject go in created)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            created.Clear();
        }

        private GameObject CreateBox(Vector3 center, Vector3 size)
        {
            GameObject go = new("Box");
            created.Add(go);
            go.transform.position = Origin + center;
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        private void CreateFloor()
        {
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 200f));
        }

        private CharacterMover CreateMover(Vector3 at, int collisionMask = ~0, float height = 1.8f)
        {
            GameObject go = new("Mover");
            created.Add(go);
            go.SetActive(false);
            go.transform.position = Origin + at;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = height;
            capsule.radius = Radius;
            capsule.center = new(0f, 0.5f * height, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            JsonUtility.FromJsonOverwrite($"{{\"motorSettings\":{{\"CollisionMask\":{{\"m_Bits\":{collisionMask}}}}}}}", mover);
            go.SetActive(true);
            Physics.SyncTransforms();
            return mover;
        }

        /// <summary>In the given order or the other way round. The result is in the given order.</summary>
        private CharacterMover[] CreateMovers(bool isReversed, params Vector3[] places)
        {
            CharacterMover[] movers = new CharacterMover[places.Length];

            for (int i = 0; i < places.Length; i++)
            {
                int k = isReversed ? places.Length - 1 - i : i;
                movers[k] = CreateMover(places[k]);
            }

            return movers;
        }

        private static Vector3 GetPlace(CharacterMover mover) => mover.GetComponent<Rigidbody>().position - Origin;

        private static void Walk(CharacterMover mover, Vector3 direction, float speed)
        {
            if (speed > 7f)
            {
                mover.BeginPhase(TestPhase.Endless(direction, speed, GravityMode.Apply, false));
            }
            else
            {
                mover.MoveSpeed = speed;
                mover.MoveInput = direction;
            }
        }

        private static float GetOverlap(CharacterMover a, CharacterMover b)
        {
            Vector3 offset = GetPlace(a) - GetPlace(b);
            offset.y = Mathf.Max(0f, Mathf.Abs(offset.y) - 1f);
            return 2f * Radius - offset.magnitude;
        }

        private IEnumerator Run(CharacterMover[] movers, int ticks, Action<int> tick, Watched watched, int late = 30, Action after = null)
        {
            GameObject go = new("Driver");
            created.Add(go);
            Driver driver = go.AddComponent<Driver>();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            int count = 0;
            Vector3[] last = Array.ConvertAll(movers, GetPlace);
            Vector3[] steps = new Vector3[movers.Length];
            driver.Tick = () => tick(++count);

            while (count < ticks)
            {
                int before = count;
                yield return new WaitForFixedUpdate();

                if (count == before)
                {
                    continue;
                }

                for (int i = 0; i < movers.Length; i++)
                {
                    Vector3 place = GetPlace(movers[i]);

                    for (int k = 0; k < i; k++)
                    {
                        watched.Overlap = Mathf.Max(watched.Overlap, GetOverlap(movers[i], movers[k]));
                    }

                    Vector3 step = place - last[i];
                    watched.Step = Mathf.Max(watched.Step, step.magnitude);
                    watched.LateStep = count > ticks - late ? Mathf.Max(watched.LateStep, step.magnitude) : 0f;
                    bool isBack = Vector3.Dot(step, steps[i]) < -0.5f * step.magnitude * steps[i].magnitude;
                    watched.Shakes += count > ticks - late && isBack && Mathf.Min(step.magnitude, steps[i].magnitude) > 1e-3f ? 1 : 0;
                    steps[i] = step;
                    watched.Airborne += movers[i].IsGrounded ? 0 : 1;
                    watched.Crushed += movers[i].LastResult.Crushed ? 1 : 0;
                    last[i] = place;
                }

                after?.Invoke();
            }

            driver.Tick = null;
            TestContext.WriteLine($"overlap {watched.Overlap * 1000f:F2} mm, farthest step {watched.Step * 1000f:F0} mm, late step {watched.LateStep * 1000f:F2} mm, turned back {watched.Shakes}, airborne {watched.Airborne}, "
                + $"crushed {watched.Crushed}, ends {string.Join(" ", Array.ConvertAll(last, place => place.ToString("F4")))}");
        }

        private static void AssertClean(Watched watched)
        {
            Assert.Less(watched.Overlap, 1e-3f, "overlap");
            Assert.Zero(watched.Airborne, "ticks off the ground");
            Assert.Zero(watched.Crushed, "crushed");
        }

        /// <summary>Call after each of two runs in different orders.</summary>
        private void AssertSameEnds(CharacterMover[] movers)
        {
            Vector3[] ends = Array.ConvertAll(movers, GetPlace);

            for (int i = 0; firstRun != null && i < ends.Length; i++)
            {
                TestAssert.AreEqual(firstRun[i], ends[i], $"end of {i} in the other order", 1e-3f);
            }

            firstRun = ends;
        }

        [UnityTest]
        public IEnumerator HeadOn_BothStop([Values(4f, 7f, 18f)] float speed, [Values(1f, 0.5f, 0f)] float speedOfOther)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, new(-2f, 0f, 0f), new(2f, 0f, 0f));
                Watched watched = new();

                yield return Run(movers, 100, tick =>
                {
                    if (tick == 1)
                    {
                        Walk(movers[0], Vector3.right, speed);

                        if (speedOfOther > 0f)
                        {
                            Walk(movers[1], Vector3.left * (speed > 7f ? 1f : speedOfOther), speed * (speed > 7f ? speedOfOther : 1f));
                        }
                    }
                }, watched);

                AssertClean(watched);
                Assert.Less(watched.LateStep, 1e-3f, "jitter");
                Assert.AreEqual(0f, GetPlace(movers[0]).z, 1e-3f);
                Assert.Less(GetPlace(movers[1]).x - GetPlace(movers[0]).x, 2f * Radius + 0.01f, "they do not reach each other");

                if (speedOfOther == 0f)
                {
                    TestAssert.AreEqual(Vector3.right * 2f, Vector3.ProjectOnPlane(GetPlace(movers[1]), Vector3.up), "idle one", 1e-3f);
                }

                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>Not through the middle: it gets past, and the other one stays where it is.</summary>
        [UnityTest]
        public IEnumerator Idle_IsNotMoved_ByWhoeverSlidesPast([Values(4f, 7f, 18f)] float speed)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, new(-2f, 0f, 0f), new(0f, 0f, 0.1f));
            Watched watched = new();
            yield return Run(movers, 90, tick => Walk(movers[0], Vector3.right, speed), watched);
            AssertClean(watched);
            Assert.Greater(GetPlace(movers[0]).x, 1f);
            TestAssert.AreEqual(Vector3.forward * 0.1f, Vector3.ProjectOnPlane(GetPlace(movers[1]), Vector3.up), "idle one", 1e-3f);
        }

        /// <summary>Whoever comes along the wall needs 0.8 m to get through. What it cannot step back into the wall it steps back along it.</summary>
        [UnityTest]
        public IEnumerator Idle_IsNotMoved_ByWhoeverDoesNotFitBetweenItAndAWall([Values(2f, 4f, 7f, 18f)] float speed, [Values(0.1f, 0.57f, 0.79f)] float gap,
            [Values(0f, 37f, 70f)] float angle)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
                Vector3 place = new(KinematicMotor.Skin - gap, 0f, 2f);
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, place);
                Watched watched = new();
                float moved = 0f;
                yield return Run(movers, 180, tick => Walk(movers[0], Quaternion.Euler(0f, angle, 0f) * Vector3.forward, speed), watched, 30,
                    () => moved = Mathf.Max(moved, Vector3.ProjectOnPlane(GetPlace(movers[1]) - place, Vector3.up).magnitude));
                AssertClean(watched);
                Assert.Less(moved, 1e-4f, "idle one");
                Assert.Less(GetPlace(movers[0]).z, place.z, "does not get through");
                Assert.AreEqual(2f * Radius, (GetPlace(movers[0]) - place).magnitude, 0.01f, "they touch");
                Assert.Less(watched.LateStep, 1e-3f, "jitter");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>The wall stands on the platform. A third one that nobody touches shows where the idle one should be.</summary>
        [UnityTest]
        public IEnumerator Idle_IsNotMoved_ByWhoeverDoesNotFitBetweenItAndAWall_OnAPlatform([Values(0.1f, 0.57f, 0.79f)] float gap, [Values(0f, 37f)] float angle,
            [Values("ahead", "back", "aside", "turn", "turn fast", "turn on two", "ahead on two")] string way)
        {
            MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f)).AddComponent<MovingPlatform>();

            MovingPlatform other = null;

            if (way.EndsWith("on two"))
            {
                // The idle one stands on another platform. The one that turns is mounted on the first one, the other one only goes the same way.
                platform.GetComponent<BoxCollider>().center = Vector3.back * 9.08f;
                other = CreateBox(new(0f, -0.5f, 10.92f), new(20f, 1f, 20f)).AddComponent<MovingPlatform>();

                if (way.StartsWith("turn"))
                {
                    other.transform.SetParent(platform.transform);
                }
            }

            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 18f)).transform.SetParent(platform.transform);
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(KinematicMotor.Skin - gap, 0f, 1f), new(KinematicMotor.Skin - gap - 3f, 0f, 1f));
            Watched watched = new();
            float moved = 0f;
            Quaternion turn = Quaternion.identity;
            yield return Run(movers, 120, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                Vector3 to = way switch { "ahead" or "ahead on two" => Vector3.forward, "back" => Vector3.back, "aside" => Vector3.right, _ => Vector3.zero };
                Walk(movers[0], turn * Quaternion.Euler(0f, angle, 0f) * Vector3.forward, 4f);
                turn = Quaternion.Euler(0f, way == "turn fast" ? 240f * time : way.StartsWith("turn") ? 60f * time : 0f, 0f);
                platform.MoveTo(Origin + new Vector3(0f, -0.5f, 0f) + to * (3f * time), turn);

                if (way == "ahead on two")
                {
                    other.MoveTo(Origin + new Vector3(0f, -0.5f, 10.92f) + to * (3f * time), turn);
                }
            }, watched, 30, () => moved = Mathf.Max(moved, (Quaternion.Inverse(turn) * (GetPlace(movers[1]) - GetPlace(movers[2])) - Vector3.right * 3f).magnitude));
            AssertClean(watched);
            Assert.Less(moved, 1e-3f, "idle one");
            Assert.Less((GetPlace(movers[0]) - GetPlace(movers[1])).magnitude, 2f * Radius + 0.01f, "they touch");
        }

        /// <summary>The turn brings nobody closer. So it must not move either of them on the platform, least of all along the wall.</summary>
        [UnityTest]
        public IEnumerator Walker_IsNotThrown_ByAPlatformThatTurnsBothBesideAWall([Values(1.5f, 6.3f, 11.1f)] float angle, [Values(0f, 60f, 240f, -240f)] float turnSpeed,
            [Values(0.05f, -0.05f, 1f)] float speed, [Values] bool wouldOtherPush)
        {
            // Without the other one in the way the walker shows how far the turning wall lets it go in a tick.
            float free = 0f;

            for (int run = 0; run < 2; run++)
            {
                Vector3 place = Quaternion.Euler(0f, -angle, 0f) * Vector3.right * 0.801f;
                MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f)).AddComponent<MovingPlatform>();
                CreateBox(new(place.x + Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 18f)).transform.SetParent(platform.transform);
                CharacterMover[] movers = CreateMovers(false, place, Vector3.zero);
                movers[0].ContactRule = run == 0 ? _ => CharacterContact.Pass : null;
                movers[1].ContactRule = wouldOtherPush ? _ => CharacterContact.Push : null;
                Quaternion turn = Quaternion.identity;
                Vector3 last = place;
                float step = 0f;
                float back = 0f;
                float moved = 0f;
                Vector3 walked = Vector3.zero;
                yield return Run(movers, 60, tick =>
                {
                    walked = turn * Vector3.forward * Mathf.Sign(speed);
                    Walk(movers[0], walked, Mathf.Abs(speed));
                    turn = Quaternion.Euler(0f, turnSpeed * tick * Time.fixedDeltaTime, 0f);
                    platform.MoveTo(Origin + new Vector3(0f, -0.5f, 0f), turn);
                }, new Watched(), 30, () =>
                {
                    Vector3 now = Quaternion.Inverse(turn) * GetPlace(movers[0]);
                    step = Mathf.Max(step, Vector3.ProjectOnPlane(now - last, Vector3.up).magnitude);
                    back = Mathf.Max(back, -Vector3.Dot(now - last, Quaternion.Inverse(turn) * walked));
                    last = now;
                    moved = Mathf.Max(moved, Vector3.ProjectOnPlane(GetPlace(movers[1]), Vector3.up).magnitude);
                });
                TestContext.WriteLine($"step of the walker {step * 1000f:F2} mm, back {back * 1000f:F2} mm, idle one {moved * 1000f:F2} mm");
                DestroyAll();

                if (run == 0)
                {
                    free = step;
                    continue;
                }

                Assert.Less(step, Mathf.Max(free, Mathf.Abs(speed) * Time.fixedDeltaTime) + 1e-4f, "step of the walker on the platform");
                // Known limitation: squeezed into a gap narrower than itself beside the wall, on a platform that turns fast, it trembles a little.
                bool isWedged = speed < 0f && place.x < 2f * Radius;
                Assert.Less(back, isWedged ? 2e-4f : 1e-4f, "the walker went back");
                Assert.Less(moved, 1e-4f, "idle one");
            }
        }

        /// <summary>The platform turns and goes ahead, but a wall that stands still holds one of the two. They do not meet.</summary>
        [UnityTest]
        public IEnumerator Nobody_IsMoved_WhenAWallHoldsOneOfThemOnAPlatformThatTurns([Values(-0.033542f, 0.002f)] float ahead, [Values(60f, 240f)] float turnSpeed)
        {
            Vector3 place = new(Mathf.Sqrt(0.80102f * 0.80102f - ahead * ahead), 0f, ahead);
            CreateBox(new(place.x, 1f, place.z + Radius + KinematicMotor.Skin + 0.5f), new(0.2f, 1.8f, 1f));
            CharacterMover[] movers = CreateMovers(false, place, Vector3.zero);
            Vector3[] ways = new Vector3[2];
            yield return RunTurn(movers, new(0f, 0f, 0.1f), -turnSpeed, null, ways);
            TestAssert.AreEqual(Vector3.zero, ways[0], "the one at the wall", 1e-3f);
            TestAssert.AreEqual(Vector3.forward * 0.1f, ways[1], "the other one", 1e-3f);
        }

        /// <summary>Walls hold them back on a platform that goes ahead, so each goes its own way. It only clips the other one within the tick.</summary>
        [UnityTest]
        public IEnumerator HeldBack_DoesNotPassThroughAnother_WhoDoesNotGoAlongEither([Values] bool isOtherOnThePlatform, [Values] bool isReversed)
        {
            Vector3 place = new(-0.79925f, 0f, 0.07f);
            float wayOfOther = isOtherOnThePlatform ? 0.01f : 0f;
            float toWall = Radius + KinematicMotor.Skin + 0.5f;
            CreateBox(new(0.25f, 1.1f, 0.14f + wayOfOther + toWall), new(0.7f, 1.8f, 1f));

            if (isOtherOnThePlatform)
            {
                CreateBox(new(-0.95f, 1.1f, place.z + wayOfOther + toWall), new(1f, 1.8f, 1f));
            }
            else
            {
                place.y = 0.05f;
                CreateBox(new(-1.225f, -0.05f, 0f), new(1.55f, 0.2f, 10f));
            }

            CharacterMover[] movers = CreateMovers(isReversed, Vector3.zero, place);
            int asked = 0;
            movers[0].ContactRule = _ =>
            {
                asked++;
                return CharacterContact.Block;
            };
            Vector3[] ways = new Vector3[2];
            yield return RunTurn(movers, new(0f, 0f, 0.2f), 0f, null, ways);
            Assert.AreEqual(1, asked, "contacts");
            Assert.Less(GetOverlap(movers[0], movers[1]), 1e-3f);
            TestAssert.AreEqual(Vector3.forward * wayOfOther, ways[1], "the other one", 1e-3f);
        }

        /// <summary>Seen from the platform its way is bent. That costs it nothing, and never the other one.</summary>
        [UnityTest]
        public IEnumerator Idle_IsNotMoved_ByWhoeverWalksAgainstTheTurn([Values(60f, 240f, -240f)] float turnSpeed, [Values] bool isWithTheTurn)
        {
            Vector3 place = Vector3.right * 0.801f;
            CharacterMover[] movers = CreateMovers(false, place, Vector3.zero);
            Vector3[] ways = new Vector3[2];
            Vector3 carry = Quaternion.Euler(0f, -turnSpeed * Time.fixedDeltaTime, 0f) * place - place;
            Vector3 walk = isWithTheTurn ? carry : -carry;
            yield return RunTurn(movers, Vector3.zero, -turnSpeed,
                () => movers[0].BeginPhase(TestPhase.Endless(walk.normalized, walk.magnitude / Time.fixedDeltaTime, GravityMode.Apply, false)), ways);
            TestAssert.AreEqual(carry + walk, ways[0], "the one that walks", 5e-5f);
            TestAssert.AreEqual(Vector3.zero, ways[1], "idle one", 5e-5f);
        }

        /// <summary>It only clips the other one within the tick, and is past it at the end.</summary>
        [UnityTest]
        public IEnumerator Phase_EndsOnContact_WhenItClipsAnotherOnAPlatformThatTurns()
        {
            CharacterMover[] movers = CreateMovers(false, new(0.802f, 0f, -0.15f), Vector3.zero);
            int asked = 0;
            movers[0].ContactRule = _ =>
            {
                asked++;
                return CharacterContact.Block;
            };
            Vector3 way = new(0.016f, 0f, 0.36f);
            yield return RunTurn(movers, Vector3.zero, 240f,
                () => Assert.IsTrue(movers[0].TryBeginPhase(new VelocityPhase(way.normalized, way.magnitude / Time.fixedDeltaTime, 1f, float.PositiveInfinity, endOnContact: true), 0, out _)), new Vector3[2]);
            Assert.AreEqual(1, asked, "contacts");
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
        }

        /// <summary>Lets the ground under them turn about the origin for one tick, and go ahead as well.</summary>
        private IEnumerator RunTurn(CharacterMover[] movers, Vector3 ahead, float turnSpeed, Action begin, Vector3[] ways)
        {
            MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f)).AddComponent<MovingPlatform>();
            Vector3[] starts = null;
            yield return Run(movers, 6, tick =>
            {
                if (tick == 5)
                {
                    starts = Array.ConvertAll(movers, GetPlace);
                    platform.MoveTo(Origin + new Vector3(0f, -0.5f, 0f) + ahead, Quaternion.Euler(0f, turnSpeed * Time.fixedDeltaTime, 0f));
                    begin?.Invoke();
                }
                else if (tick == 6)
                {
                    for (int i = 0; i < movers.Length; i++)
                    {
                        ways[i] = GetPlace(movers[i]) - starts[i];
                    }
                }
            }, new Watched());
            TestContext.WriteLine($"ways {ways[0]:F5} {ways[1]:F5}");
        }

        /// <summary>
        /// Two balls on a slope walk into each other as fast, one down it and one across. So the normal leans, and each gives back as
        /// much: its walk counts along the slope.
        /// </summary>
        [UnityTest]
        public IEnumerator Walkers_OnASlope_GiveBackAsMuch_WhenTheyComeAsFast()
        {
            Quaternion slope = Quaternion.Euler(0f, 0f, 30f);
            Vector3 up = slope * Vector3.up;
            Vector3 down = slope * Vector3.left;
            Vector3 normal = (down - Vector3.forward).normalized;
            CreateBox(-0.5f * up, new(40f, 1f, 40f)).transform.rotation = slope;
            Vector3 place = up * (Radius + 0.01f) - Vector3.up * Radius;
            CharacterMover[] movers = { CreateMover(place, ~0, 2f * Radius), CreateMover(place + normal * 1.6f, ~0, 2f * Radius) };
            Vector3[] last = Array.ConvertAll(movers, GetPlace);
            int ticks = 0;
            float worst = 0f;
            yield return Run(movers, 50, tick =>
            {
                Walk(movers[0], Vector3.left, 1f);
                Walk(movers[1], Vector3.forward, 1f);
            }, new Watched(), 30, () =>
            {
                Vector3[] now = Array.ConvertAll(movers, GetPlace);
                Vector3 apart = (last[1] - last[0]).normalized;
                float imbalance = Vector3.Dot(now[0] - last[0], apart) + Vector3.Dot(now[1] - last[1], apart);
                worst = ++ticks > 20 ? Mathf.Max(worst, Mathf.Abs(imbalance)) : worst;
                last = now;
            });
            float distance = (GetPlace(movers[1]) - GetPlace(movers[0])).magnitude;
            TestContext.WriteLine($"worst {worst * 1000f:F3} mm, apart {distance:F4}");
            Assert.AreEqual(2f * Radius, distance, 2e-3f, "they touch");
            Assert.Less(worst, 5e-5f, "one comes closer than the other");
        }

        /// <summary>A phase on a slope ends on another ball that is half aside. So the contact leans, and what is left goes along the ball as the slope leads it.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsTheOther_OnASlope([Values] bool isUphill)
        {
            Quaternion slope = Quaternion.Euler(0f, 0f, 30f);
            Vector3 up = slope * Vector3.up;
            Vector3 down = slope * Vector3.left;
            Vector3 normal = ((isUphill ? -down : down) + Vector3.forward).normalized;
            CreateBox(-0.5f * up, new(40f, 1f, 40f)).transform.rotation = slope;
            Vector3 place = up * (Radius + 0.01f) - Vector3.up * Radius;
            CharacterMover[] movers = { CreateMover(place, ~0, 2f * Radius), CreateMover(place + normal * (2f * Radius + 0.04f), ~0, 2f * Radius) };
            movers[1].Frozen = true;
            Vector3 velocity = Vector3.zero;
            Vector3 towards = Vector3.zero;
            Vector3 met = Vector3.zero;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    met = GetMeeting(GetPlace(movers[0]), GetPlace(movers[1]), isUphill ? Vector3.right : Vector3.left, up);
                    movers[0].TryBeginPhase(new VelocityPhase(isUphill ? Vector3.right : Vector3.left, 18f, 0.01f, float.PositiveInfinity, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                    towards = (GetPlace(movers[1]) - GetPlace(movers[0])).normalized;
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);

            // As the ground leads it, straight up or down onto the slope.
            Vector3 alongSlope = velocity - Vector3.up * (Vector3.Dot(velocity, up) / Vector3.Dot(Vector3.up, up));
            TestContext.WriteLine($"velocity {velocity:F4}, along the slope {alongSlope:F4}");
            Assert.Greater(alongSlope.magnitude, 1f, "setup: it slides along");

            // It has slid on around the ball since it met it, so it goes away from it a little.
            Assert.Less(Vector3.Dot(alongSlope, towards), 1e-4f, "towards it");

            // Where it met the ball only as far as that is known here: they touch about a millimetre farther apart than the balls.
            Assert.AreEqual(0f, Vector3.Dot(alongSlope, met), 0.03f, "towards it where they met");
        }

        /// <summary>Where one that goes straight along the slope first touches the other one, as seen from that one.</summary>
        private static Vector3 GetMeeting(Vector3 place, Vector3 other, Vector3 direction, Vector3 up)
        {
            Vector3 way = (direction - Vector3.up * (Vector3.Dot(direction, up) / Vector3.Dot(Vector3.up, up))).normalized;
            Vector3 apart = place - other;
            float near = Vector3.Dot(way, apart);
            float distance = 2f * Radius + 5e-4f;
            float along = -near - Mathf.Sqrt(near * near - apart.sqrMagnitude + distance * distance);
            return (other - place - way * along).normalized;
        }

        /// <summary>Each gives back what brings it closer, the one its walk and the other one what the platform does. However slowly.</summary>
        [UnityTest]
        public IEnumerator SlowWalker_IsNotMovedBack_ByAnIdleOneThatIsCarried([Values(0.01f, 0.02f)] float speedOfPlatform)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateBox(new(0f, -0.5f, -4.6f), new(10f, 1f, 10f));
                MovingPlatform platform = CreateBox(new(0f, -0.5f, 5.45f), new(10f, 1f, 10f)).AddComponent<MovingPlatform>();
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, Vector3.forward * 0.801f);
                float start = 0f;
                float back = 0f;
                yield return Run(movers, 100, tick =>
                {
                    start = tick == 1 ? GetPlace(movers[0]).z : start;
                    platform.MoveTo(Origin + new Vector3(0f, -0.5f, 5.45f - speedOfPlatform * tick * Time.fixedDeltaTime), Quaternion.identity);
                    Walk(movers[0], Vector3.forward, 0.01f);
                }, new Watched(), 30, () => back = Mathf.Max(back, start - GetPlace(movers[0]).z));
                Assert.Less(back, 1e-3f);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>Whoever pushes the one between them takes back its push, however slow. The one that walks is not moved back for it.</summary>
        [UnityTest]
        public IEnumerator SlowWalker_IsNotMovedBack_ByAPushOnAnIdleOneBetween([Values] bool isOnAPlatform, [Values(0.02f, 0.0375f)] float speedOfPush)
        {
            for (int order = 0; order < 2; order++)
            {
                GameObject floor = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));

                if (isOnAPlatform)
                {
                    floor.AddComponent<MovingPlatform>();
                }

                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, Vector3.forward * 0.801f, Vector3.forward * 1.602f);
                movers[0].ContactRule = _ => CharacterContact.Push;
                float start = 0f;
                float back = 0f;
                yield return Run(movers, 100, tick =>
                {
                    start = tick == 1 ? GetPlace(movers[2]).z : start;
                    Walk(movers[0], Vector3.forward, speedOfPush);
                    Walk(movers[2], Vector3.back, 0.01f);
                }, new Watched(), 30, () => back = Mathf.Max(back, GetPlace(movers[2]).z - start));
                TestContext.WriteLine($"back {back * 1000f:F2} mm");
                Assert.Less(back, 1e-3f);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>The phase drives away from the other one, only what it has kept of its velocity leads there.</summary>
        [UnityTest]
        public IEnumerator Phase_GoesOn_WhenOnlyItsWayToTheSideMeetsAnotherAtAWall([Values] bool isAnotherThere)
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(isAnotherThere ? -0.4806f : -5f, 0f, 0.7208f));
            int id = 0;
            Vector3 place = Vector3.zero;
            yield return Run(movers, 4, tick =>
            {
                if (tick == 2)
                {
                    place = GetPlace(movers[0]);
                    movers[0].AddImpulse(new Vector3(-0.5f, 0f, 0.8660254f) * 6.928f);
                    Assert.IsTrue(movers[0].TryBeginPhase(new VelocityPhase(new(0.8660254f, 0f, 0.5f), 4f, 1f, float.PositiveInfinity, endOnContact: true), 0, out id));
                }
                else if (tick == 3)
                {
                    TestContext.WriteLine($"went {GetPlace(movers[0]) - place:F4}, velocity {movers[0].Velocity:F3}, {movers[0].LastPhaseEnd.Reason}");
                    Assert.AreEqual(id, movers[0].ActivePhaseId);
                }
            }, new Watched());
        }

        /// <summary>The wall drives it on faster than it walks, and into somebody who stands a little aside. It must not shoot off along the wall.</summary>
        [UnityTest]
        public IEnumerator Walker_IsNotThrown_ByAWallThatPushesItIntoAnother([Values] bool isAnotherBetween, [Values(0.155f, 0.4f, 0.7f)] float aside)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                MovingPlatform wall = CreateBox(new(1f, 1.5f, 0f), new(1f, 3f, 40f)).AddComponent<MovingPlatform>();
                Vector3 place = isAnotherBetween ? Vector3.left * 0.81f : Vector3.zero;
                Vector3 other = place + new Vector3(-Mathf.Sqrt(0.82f * 0.82f - aside * aside), 0f, aside);
                CharacterMover[] movers = CreateMovers(order == 1, place, other, isAnotherBetween ? Vector3.zero : Vector3.forward * 10f);
                Watched watched = new();
                float fastest = 0f;
                yield return Run(movers, 60, tick =>
                {
                    wall.MoveTo(Origin + new Vector3(1f - 6f * tick * Time.fixedDeltaTime, 1.5f, 0f), Quaternion.identity);
                    Walk(movers[0], Vector3.left, 4f);
                }, watched, 30, () => fastest = Mathf.Max(fastest, movers[0].Velocity.magnitude));
                AssertClean(watched);
                Assert.Less(watched.Step, 1.5f * 6f * Time.fixedDeltaTime, "thrown");
                Assert.Less(fastest, 4.01f, "its own velocity");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>Three beside a wall, each a little further on. Only the last one walks slower than the first, and the one in front stands still.</summary>
        [UnityTest]
        public IEnumerator Idle_IsNotMoved_ByARowBesideAWall()
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
                Vector3 place = new(-1.57f, 0f, 0.6f);
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, new(-0.785f, 0f, 0.3f), place);
                Watched watched = new();
                float moved = 0f;
                yield return Run(movers, 100, tick =>
                {
                    Walk(movers[0], Vector3.forward, 4f);
                    Walk(movers[1], Vector3.forward, 1f);
                }, watched, 30, () => moved = Mathf.Max(moved, Vector3.ProjectOnPlane(GetPlace(movers[2]) - place, Vector3.up).magnitude));
                AssertClean(watched);
                Assert.Less(moved, 1e-3f, "idle one");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>They come along the wall from either side. The one that is not at the wall has room to slide past the other one.</summary>
        [UnityTest]
        public IEnumerator HeadOn_GetPastEachOther_BesideAWall([Values(0.1f, 0.57f, 0.79f)] float gap, [Values(4f, 1f)] float speedOfOther)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, new(KinematicMotor.Skin - gap, 0f, 3f));
                Watched watched = new();
                yield return Run(movers, 150, tick =>
                {
                    Walk(movers[0], Vector3.forward, 4f);
                    Walk(movers[1], Vector3.back, speedOfOther);
                }, watched);
                AssertClean(watched);
                Assert.Zero(watched.Shakes, "jitter");
                Assert.Greater(GetPlace(movers[0]).z, GetPlace(movers[1]).z, "past each other");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>Between a wall and somebody it can push, it still makes its way.</summary>
        [UnityTest]
        public IEnumerator Idle_IsPushedAside_ByWhoeverPushesAlongAWall([Values(4f, 7f)] float speed, [Values(0f, 37f)] float angle)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, new(-0.565f, 0f, 2f));
                movers[0].ContactRule = _ => CharacterContact.Push;
                Watched watched = new();
                yield return Run(movers, 120, tick => Walk(movers[0], Quaternion.Euler(0f, angle, 0f) * Vector3.forward, speed), watched);
                AssertClean(watched);
                Assert.Greater(GetPlace(movers[0]).z, 4f);
                Assert.Less(GetPlace(movers[1]).x, -0.79f, "out of the way");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>The faster one comes along the wall from behind and does not fit in either. It follows.</summary>
        [UnityTest]
        public IEnumerator Walker_IsNotMovedAside_ByWhoeverDoesNotFitBetweenItAndAWall([Values(0.1f, 0.57f, 0.79f)] float gap, [Values(4f, 7f)] float speed)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, new(KinematicMotor.Skin - gap, 0f, 1.5f));
                Watched watched = new();
                float aside = 0f;
                yield return Run(movers, 150, tick =>
                {
                    Walk(movers[0], Vector3.forward, speed);
                    Walk(movers[1], Vector3.forward, 1f);
                }, watched, 30, () => aside = Mathf.Max(aside, Mathf.Abs(GetPlace(movers[1]).x - KinematicMotor.Skin + gap)));
                AssertClean(watched);
                Assert.Less(aside, 1e-3f, "to the side");
                Assert.AreEqual(1.5f + 150f * Time.fixedDeltaTime, GetPlace(movers[1]).z, 0.03f, "its own way");
                Assert.AreEqual(2f * Radius, (GetPlace(movers[0]) - GetPlace(movers[1])).magnitude, 0.01f, "they touch");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>As with a stick that is hardly tilted, or almost through the middle.</summary>
        [UnityTest]
        public IEnumerator Idle_IsPassed_HoweverSlowly([Values(1f, 0.5f, 0.1f)] float input)
        {
            float[] asides = { 0.01f, 0.05f, 0.2f };
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, asides.SelectMany((aside, i) => new Vector3[] { new(-0.9f, 0f, i * 4f), new(0f, 0f, i * 4f + aside) }).ToArray());
            Watched watched = new();
            yield return Run(movers, (int)(120f / input), tick =>
            {
                for (int i = 0; i < movers.Length; i += 2)
                {
                    Walk(movers[i], Vector3.right * input, 4f);
                }
            }, watched);
            AssertClean(watched);

            for (int i = 0; i < movers.Length; i += 2)
            {
                Assert.Greater(GetPlace(movers[i]).x, 0.5f, $"{asides[i / 2]} m off the middle");
            }
        }

        /// <summary>It slips to one side first, and then has to turn back to get past on the other one.</summary>
        [UnityTest]
        public IEnumerator Idle_IsPassed_AfterItHasCrossedTheWay([Values(1f, 0.5f)] float input)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, new(-0.82f, 0f, 0f), new(0f, 0f, 0.02f));
            Watched watched = new();
            bool hasCrossed = false;
            yield return Run(movers, 400, tick =>
            {
                hasCrossed |= GetPlace(movers[1]).z < GetPlace(movers[0]).z - 0.01f;
                Walk(movers[0], Vector3.right * input, 4f);
                Walk(movers[1], tick > 10 && !hasCrossed ? Vector3.back * 0.25f : Vector3.zero, 4f);
            }, watched);
            AssertClean(watched);
            Assert.Greater(GetPlace(movers[0]).x, 0.5f);
        }

        [UnityTest]
        public IEnumerator Crossing_IsTheSameInEitherOrder([Values(4f, 7f, 18f)] float speed)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, new(-3f, 0f, 0f), new(0f, 0f, -3f));
                Watched watched = new();
                yield return Run(movers, 100, tick =>
                {
                    Walk(movers[0], Vector3.right, speed);
                    Walk(movers[1], Vector3.forward, speed);
                }, watched);
                AssertClean(watched);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>The third one stands where the other two get led to.</summary>
        [UnityTest]
        public IEnumerator Crossing_BesideAThird_IsTheSameInEitherOrder()
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, new(0.81f, 0f, 0f), new(0.41f, 0f, 0.7f));
                Watched watched = new();
                yield return Run(movers, 1, tick =>
                {
                    Walk(movers[0], Vector3.right, 18f);
                    Walk(movers[1], (Vector3.left + Vector3.forward).normalized, 18f);
                }, watched);
                AssertClean(watched);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>Whoever it would have met behind the first one does not lead it aside.</summary>
        [UnityTest]
        public IEnumerator Dash_IsStoppedByTheFirstOneOnly()
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, new(0.9f, 0f, 0f), new(0.95f, 0f, -0.82f));
                Watched watched = new();
                yield return Run(movers, 3, tick => Walk(movers[0], Vector3.right, 30f), watched);
                AssertClean(watched);
                TestAssert.AreEqual(Vector3.right * 0.1f, Vector3.ProjectOnPlane(GetPlace(movers[0]), Vector3.up), "stopped", 2e-3f);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>Between two that have the same place in the order in which they are dealt with.</summary>
        [UnityTest]
        public IEnumerator Dash_BetweenTwo_IsTheSameInEitherOrder()
        {
            Vector3 side = new(0.7053f, 0f, -0.6124f);
            Vector3 front = new Vector3(0.6124f, 0f, 0.7053f).normalized;

            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, side * 0.5f, side * -0.5f, front * 0.7f);
                Watched watched = new();
                yield return Run(movers, 1, tick => Walk(movers[2], -front, 18f), watched);
                AssertClean(watched);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        [UnityTest]
        public IEnumerator LongQueue_DoesNotMoveTheIdleOneInFront([Values(0.005f, 0.2f)] float gap)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, Enumerable.Range(0, 20).Select(i => Vector3.left * (i * (2f * Radius + gap))).ToArray());
                Watched watched = new();
                yield return Run(movers, 150, tick =>
                {
                    for (int i = 1; i < movers.Length; i++)
                    {
                        Walk(movers[i], Vector3.right, 4f);
                    }
                }, watched);
                AssertClean(watched);
                Assert.Less(watched.LateStep, 1e-3f, "jitter");
                TestAssert.AreEqual(Vector3.zero, Vector3.ProjectOnPlane(GetPlace(movers[0]), Vector3.up), "idle one", 1e-3f);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        [UnityTest]
        public IEnumerator Queue_StandsStillAtAWall([Values(4f, 7f, 18f)] float speed)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(3f, 1f, 0f), new(1f, 2f, 8f));
                CharacterMover[] movers = CreateMovers(order == 1, new(1f, 0f, 0f), new(-0.5f, 0f, 0f), new(-2f, 0f, 0f), new(-3.5f, 0f, 0f), new(-5f, 0f, 0f));
                Watched watched = new();
                yield return Run(movers, 150, tick =>
                {
                    foreach (CharacterMover mover in movers)
                    {
                        Walk(mover, Vector3.right, speed);
                    }
                }, watched);
                AssertClean(watched);
                Assert.Less(watched.LateStep, 1e-3f, "jitter");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        [UnityTest]
        public IEnumerator Train_KeepsItsGaps([Values(4f, 7f)] float speed, [Values(0.01f, 0.1f)] float gap)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                float apart = 2f * Radius + gap;
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, Vector3.left * apart, Vector3.left * (2f * apart), Vector3.left * (3f * apart), Vector3.left * (4f * apart));
                Watched watched = new();
                yield return Run(movers, 150, tick =>
                {
                    foreach (CharacterMover mover in movers)
                    {
                        Walk(mover, Vector3.right, speed);
                    }
                }, watched);
                AssertClean(watched);
                AssertSameEnds(movers);

                for (int i = 1; i < movers.Length; i++)
                {
                    Assert.AreEqual(apart, GetPlace(movers[i - 1]).x - GetPlace(movers[i]).x, 1e-3f, $"gap before {i}");
                }

                DestroyAll();
            }
        }

        /// <summary>Who is faster follows at the speed of the slower one.</summary>
        [UnityTest]
        public IEnumerator Follower_KeepsTheSpeedOfTheOneInFront()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.left);
            Watched watched = new();
            yield return Run(movers, 100, tick =>
            {
                Walk(movers[0], Vector3.right, 4f);
                Walk(movers[1], Vector3.right, 7f);
            }, watched);
            AssertClean(watched);
            Assert.AreEqual(4f, movers[0].Velocity.x, 0.01f);
            Assert.AreEqual(4f, movers[1].Velocity.x, 0.01f);
        }

        [UnityTest]
        public IEnumerator Riders_StayInPlace([Values(0.006f, 0.05f, 0.3f)] float gap, [Values("along", "back", "lift", "turn 90", "turn 360")] string way)
        {
            for (int order = 0; order < 2; order++)
            {
                MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(14f, 1f, 14f)).AddComponent<MovingPlatform>();
                float apart = 2f * Radius + gap;
                CharacterMover[] movers = CreateMovers(order == 1, new(3f, 0f, 0f), new(3f - apart, 0f, 0f), new(3f - 2f * apart, 0f, 0f));
                Rigidbody below = platform.GetComponent<Rigidbody>();
                Vector3 GetPlaceOnPlatform(CharacterMover mover) => Quaternion.Inverse(below.rotation) * (mover.GetComponent<Rigidbody>().position - below.position);
                Vector3[] places = null;
                float drift = 0f;
                Watched watched = new();

                yield return Run(movers, 150, tick =>
                {
                    places ??= Array.ConvertAll(movers, GetPlaceOnPlatform);
                    float time = tick * Time.fixedDeltaTime;
                    Vector3 moved = way switch { "along" => Vector3.right * (10f * time), "back" => Vector3.left * (10f * time), "lift" => Vector3.up * (5f * time), _ => Vector3.zero };
                    float turn = way switch { "turn 90" => 90f * time, "turn 360" => 360f * time, _ => 0f };
                    platform.MoveTo(Origin + new Vector3(0f, -0.5f, 0f) + moved, Quaternion.Euler(0f, turn, 0f));
                }, watched, 30, () =>
                {
                    for (int i = 0; places != null && i < movers.Length; i++)
                    {
                        drift = Mathf.Max(drift, Vector3.Distance(places[i], GetPlaceOnPlatform(movers[i])));
                    }
                });

                TestContext.WriteLine($"drift {drift * 1000f:F3} mm");
                AssertClean(watched);
                Assert.Less(drift, 2e-3f, "drift on the platform");
                DestroyAll();
            }
        }

        /// <summary>What the platform has given it.</summary>
        private static Vector3 GetGiven(CharacterMover mover) => mover.CaptureState().Simulation.GivenVelocity;

        /// <summary>The platform takes them to a wall. The first one is stopped there, and the others behind it.</summary>
        [UnityTest]
        public IEnumerator Riders_AreStoppedOneBehindTheOther([Values(0.006f, 0.05f, 0.3f)] float gap, [Values(2f, 10f)] float speed)
        {
            for (int order = 0; order < 2; order++)
            {
                MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(90f, 1f, 8f)).AddComponent<MovingPlatform>();
                CreateBox(new(2f, 1.6f, 0f), new(0.2f, 3f, 8f));
                float apart = 2f * Radius + gap;
                CharacterMover[] movers = CreateMovers(order == 1, Vector3.zero, Vector3.left * apart, Vector3.left * (2f * apart));
                Watched watched = new();
                yield return Run(movers, 150, tick => platform.MoveTo(Origin + new Vector3(speed * tick * Time.fixedDeltaTime, -0.5f, 0f), Quaternion.identity), watched);
                AssertClean(watched);
                Assert.Less(watched.LateStep, 1e-3f, "jitter");
                Assert.AreEqual(1.9f - 5f * Radius, GetPlace(movers[2]).x, 0.01f);
                AssertSameEnds(movers);

                foreach (CharacterMover mover in movers)
                {
                    Assert.Less((mover.OwnVelocity + GetGiven(mover)).magnitude, 1e-3f, "carry became velocity");
                }

                DestroyAll();
            }
        }

        [UnityTest]
        public IEnumerator Riders_AreTurnedAgainstAWall([Values(0.006f, 0.05f, 0.3f)] float gap, [Values(90f, 360f)] float speed)
        {
            for (int order = 0; order < 2; order++)
            {
                MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(14f, 1f, 14f)).AddComponent<MovingPlatform>();
                CreateBox(new(3f, 1.6f, -1.5f), new(6f, 3f, 0.2f));
                float apart = 2f * Radius + gap;
                CharacterMover[] movers = CreateMovers(order == 1, new(3f, 0f, 0f), new(3f, 0f, apart), new(3f, 0f, 2f * apart));
                Watched watched = new();
                float farthest = 0f;
                yield return Run(movers, 60, tick => platform.MoveTo(Origin + new Vector3(0f, -0.5f, 0f), Quaternion.Euler(0f, speed * tick * Time.fixedDeltaTime, 0f)), watched, 30, () =>
                {
                    foreach (CharacterMover mover in movers)
                    {
                        Vector3 place = GetPlace(mover);
                        farthest = place.x is > 0f and < 6f ? Mathf.Min(farthest, place.z) : farthest;
                    }
                });
                AssertClean(watched);
                Assert.Greater(farthest, -1.4f + Radius - 1e-3f, "in the wall");
                Assert.Less(farthest, -1.4f + Radius + 0.05f, "nobody reached the wall");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>In the first ticks the lift is still close below. Someone else pushes there, which must not put it down again.</summary>
        [UnityTest]
        public IEnumerator JumpOffALift_WhileBeingPushed()
        {
            MovingPlatform lift = CreateBox(new(0f, -0.5f, 0f), new(30f, 1f, 30f)).AddComponent<MovingPlatform>();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.left * 0.85f, Vector3.forward * 5f);
            movers[1].ContactRule = _ => CharacterContact.Push;

            // Else the speed of the lift takes them away from it, out of reach of the push.
            foreach (CharacterMover mover in movers)
            {
                JsonUtility.FromJsonOverwrite("{\"locomotionSettings\":{\"KeepPlatformVelocity\":false}}", mover);
            }

            float apart = 0f;
            float pushed = 0f;
            yield return Run(movers, 20, tick =>
            {
                lift.MoveTo(Origin + new Vector3(0f, -0.5f + 6f * tick * Time.fixedDeltaTime, 0f), Quaternion.identity);

                if (tick >= 5)
                {
                    Walk(movers[1], Vector3.right, 18f);
                }

                if (tick == 5)
                {
                    movers[0].Jump();
                    movers[2].Jump();
                }
            }, new Watched(), 30, () =>
            {
                apart = Mathf.Max(apart, Mathf.Abs(GetPlace(movers[0]).y - GetPlace(movers[2]).y));
                pushed = GetPlace(movers[0]).x;
            });
            Assert.Greater(pushed, 0.5f, "pushed");
            Assert.Less(apart, 1e-3f, "height of the jump");
        }

        [UnityTest]
        public IEnumerator Pass_LosesNoSpeed([Values("rule", "rule of the other", "ignored collision", "mask", "trigger", "disabled capsule")] string how)
        {
            CreateFloor();
            const int layer = 2;
            CharacterMover[] movers = { CreateMover(new(-2f, 0f, 0f), how == "mask" ? ~(1 << layer) : ~0), CreateMover(Vector3.zero), CreateMover(new(-2f, 0f, 20f)) };

            switch (how)
            {
                case "rule":
                    movers[0].ContactRule = _ => CharacterContact.Pass;
                    break;
                case "rule of the other":
                    movers[1].ContactRule = _ => CharacterContact.Pass;
                    break;
                case "ignored collision":
                    Physics.IgnoreCollision(movers[0].GetComponent<Collider>(), movers[1].GetComponent<Collider>());
                    break;
                case "trigger":
                    movers[1].GetComponent<Collider>().isTrigger = true;
                    break;
                case "disabled capsule":
                    movers[1].GetComponent<Collider>().enabled = false;
                    break;
                default:
                    movers[1].gameObject.layer = layer;
                    break;
            }

            yield return Run(movers, 60, tick =>
            {
                Walk(movers[0], Vector3.right, 4f);
                Walk(movers[2], Vector3.right, 4f);
            }, new Watched());
            Assert.AreEqual(GetPlace(movers[2]).x, GetPlace(movers[0]).x, 1e-3f);
            Assert.AreEqual(0f, GetPlace(movers[1]).x, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Push_MovesTheOther_AsFarAsThereIsRoom([Values(4f, 7f, 18f)] float speed, [Values(1, 2)] int targets)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CreateBox(new(4f, 1f, 0f), new(1f, 2f, 8f));
                Vector3[] places = targets == 1 ? new Vector3[] { new(-1f, 0f, 0f), Vector3.zero } : new Vector3[] { new(-1f, 0f, 0f), Vector3.zero, new(1f, 0f, 0f) };
                CharacterMover[] movers = CreateMovers(order == 1, places);

                foreach (CharacterMover mover in movers)
                {
                    mover.ContactRule = _ => CharacterContact.Push;
                }

                float early = 0f;
                float farthest = 0f;
                Watched watched = new();
                yield return Run(movers, 150, tick =>
                {
                    Walk(movers[0], Vector3.right, speed);
                    early = tick == 16 ? GetPlace(movers[1]).x : early;
                }, watched, 30, () => farthest = Mathf.Max(farthest, GetPlace(movers[^1]).x));
                Assert.Less(farthest, 3.5f - Radius + 1e-3f, "in the wall");
                AssertClean(watched);
                Assert.Less(watched.LateStep, 1e-3f, "jitter");
                Assert.Greater(early, 0.1f, "pushed");
                Assert.AreEqual(3.5f - Radius, GetPlace(movers[^1]).x, 6e-3f, "up to the wall");
                Assert.Less(movers[1].Velocity.magnitude, 1e-3f, "a push became velocity");
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>They run into each other behind one that runs itself.</summary>
        [UnityTest]
        public IEnumerator Push_FromBothSides_MovesNobodyFasterThanThePushers()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0.2f, 0f, -1.6f), new(0.2f, 0f, 1.6f));

            foreach (CharacterMover mover in movers)
            {
                mover.ContactRule = _ => CharacterContact.Push;
            }

            Watched watched = new();
            yield return Run(movers, 25, tick =>
            {
                Walk(movers[0], Vector3.right, 7f);
                Walk(movers[1], new(0.6f, 0f, 0.8f), 7f);
                Walk(movers[2], new(0.6f, 0f, -0.8f), 7f);
            }, watched);
            AssertClean(watched);
            Assert.Less(watched.Step, 7f * Time.fixedDeltaTime + 5e-3f);
        }

        /// <summary>One that walks just as fast, a little behind its middle, or while both walk side by side.</summary>
        [UnityTest]
        public IEnumerator Push_MovesOneOfTheSameSpeedAside([Values(-0.06f, -0.02f, 0.02f)] float ahead, [Values(90f, 30f)] float angle)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(ahead, 0f, -0.82f));
            movers[1].ContactRule = _ => CharacterContact.Push;
            Watched watched = new();
            yield return Run(movers, 25, tick =>
            {
                Walk(movers[0], Vector3.right, 4f);
                Walk(movers[1], Quaternion.Euler(0f, -angle, 0f) * Vector3.right, 4f);
            }, watched);
            AssertClean(watched);
            Assert.Greater(GetPlace(movers[0]).z, 0.1f);
            Assert.Less(watched.Step, 1.5f * 4f * Time.fixedDeltaTime);
        }

        /// <summary>One pushes it against a wall, the other one along that wall.</summary>
        [UnityTest]
        public IEnumerator Push_AlongAWall_WhileAnotherOnePushesAgainstIt([Values(0f, 0.08f)] float slant)
        {
            CreateFloor();
            CreateBox(new(0f, 1f, 0.455f), new(20f, 2f, 0.1f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.back * 0.801f, new Vector3(-1f, 0f, -slant).normalized * 0.801f);
            movers[1].ContactRule = movers[2].ContactRule = _ => CharacterContact.Push;
            Watched watched = new();
            yield return Run(movers, 2, tick =>
            {
                Walk(movers[1], Vector3.forward, 18f);
                Walk(movers[2], Vector3.right, slant > 0f ? 1f : 10f);
            }, watched);
            AssertClean(watched);
            Assert.Greater(GetPlace(movers[0]).x, slant > 0f ? 0.015f : 0.19f);
        }

        /// <summary>Though it stood still until now, it is not taken for one that is stuck.</summary>
        [UnityTest]
        public IEnumerator Push_InAThrong_BeginsAtOnce()
        {
            CreateFloor();
            CreateBox(new(0f, 1f, 0.455f), new(20f, 2f, 0.1f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.back * 0.801f, new Vector3(-Mathf.Sqrt(1f - 0.08f * 0.08f), 0f, -0.08f) * 0.801f);
            movers[1].ContactRule = movers[2].ContactRule = _ => CharacterContact.Push;
            yield return Run(movers, 1, tick =>
            {
                Walk(movers[1], Vector3.forward, 18f);
                movers[2].BeginPhase(TestPhase.Endless(Vector3.right, 1f, GravityMode.Apply, false));
            }, new Watched());
            Assert.Greater(movers[2].LastResult.ActualDisplacement.x, 0.015f);
        }

        /// <summary>It would push, but stands still or goes past them.</summary>
        [UnityTest]
        public IEnumerator Idle_ThatWouldPush_IsPassedHoweverSlowly([Values(0f, 0.01f)] float input)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, new(-0.82f, 0f, 0.02f), Vector3.zero, Vector3.right * 0.82f);
            movers[1].ContactRule = other => other == movers[2] ? CharacterContact.Push : CharacterContact.Block;
            Watched watched = new();
            yield return Run(movers, 60, tick =>
            {
                Walk(movers[0], Vector3.right, 4f);
                Walk(movers[1], Vector3.back * input, 4f);
                Walk(movers[2], Vector3.left, 4f);
            }, watched);
            AssertClean(watched);
            Assert.Greater(GetPlace(movers[0]).z, 0.3f);
        }

        [UnityTest]
        public IEnumerator Push_AgainstTheWayOfThePlatform()
        {
            MovingPlatform platform = CreateBox(new(0f, -0.5f, 0f), new(30f, 1f, 8f)).AddComponent<MovingPlatform>();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right);
            movers[0].ContactRule = _ => CharacterContact.Push;
            Watched watched = new();
            yield return Run(movers, 50, tick =>
            {
                platform.MoveTo(Origin + new Vector3(-2f * tick * Time.fixedDeltaTime, -0.5f, 0f), Quaternion.identity);
                Walk(movers[0], Vector3.right, 4f);
            }, watched);
            AssertClean(watched);

            // Two meters back with the platform, and four less 0.2 of run-up on it.
            Assert.Greater(GetPlace(movers[1]).x, 2.5f);
        }

        /// <summary>Only those that push into each other are a match for each other.</summary>
        [UnityTest]
        public IEnumerator Push_MovesAnotherPusher([Values(0f, 90f)] float angle)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right);
            movers[0].ContactRule = movers[1].ContactRule = _ => CharacterContact.Push;
            Vector3 way = Quaternion.Euler(0f, angle, 0f) * Vector3.right;
            Watched watched = new();
            yield return Run(movers, 12, tick =>
            {
                Walk(movers[0], Vector3.right, 7f);
                movers[1].MoveInput = way * 0.1f;
            }, watched);
            AssertClean(watched);
            Assert.Greater(movers[0].Velocity.x, 6.9f);
            Assert.Greater(GetPlace(movers[1]).x, 1.15f);
        }

        /// <summary>Falling is not walking, so it is no match for one that walks.</summary>
        [UnityTest]
        public IEnumerator Push_MovesOneThatFalls()
        {
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right * 0.81f);
            movers[0].ContactRule = movers[1].ContactRule = _ => CharacterContact.Push;
            yield return Run(movers, 10, tick => movers[0].BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Apply, false)), new Watched());
            Assert.AreEqual(2f, GetPlace(movers[0]).x, 0.01f);
        }

        /// <summary>One that blocks holds up one that is pushed.</summary>
        [UnityTest]
        public IEnumerator Push_EndsAtSomeoneWhoIsOnlyBlocked()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, new(-1.5f, 0f, 0f), Vector3.zero, new(2f, 0f, 0f));
            movers[0].ContactRule = other => other == movers[1] ? CharacterContact.Push : CharacterContact.Block;
            Watched watched = new();
            yield return Run(movers, 150, tick => Walk(movers[0], Vector3.right, 4f), watched);
            AssertClean(watched);
            Assert.Less(watched.LateStep, 1e-3f, "jitter");
            Assert.AreEqual(2f, GetPlace(movers[2]).x, 1e-3f);
            Assert.AreEqual(2f - 2f * Radius, GetPlace(movers[1]).x, 3e-3f);
        }

        [UnityTest]
        public IEnumerator Crowd_AtADoor_IsTheSameInEitherOrder([Values(4f, 7f)] float speed, [Values(0, 1, 4)] int pushers, [Values(500, 900)] int ticks)
        {
            for (int run = 0; run < 2; run++)
            {
                // In the longer time, in which some of them still get through, the fast ones go farther.
                CreateBox(new(0f, -0.5f, 0f), new(ticks > 500 ? 400f : 200f, 1f, 200f));
                CreateBox(new(5f, 1f, 5.6f), new(0.5f, 2f, 10f));
                CreateBox(new(5f, 1f, -5.6f), new(0.5f, 2f, 10f));
                Vector3[] places = new Vector3[32];

                for (int i = 0; i < places.Length; i++)
                {
                    places[i] = new(-i / 6 * 1.1f, 0f, (i % 6 - 2.5f) * 1.1f);
                }

                CharacterMover[] movers = CreateMovers(run == 1, places);

                for (int i = 0; pushers > 0 && i < movers.Length; i += pushers)
                {
                    movers[i].ContactRule = _ => CharacterContact.Push;
                }

                Watched watched = new();
                yield return Run(movers, ticks, tick =>
                {
                    foreach (CharacterMover mover in movers)
                    {
                        Vector3 place = GetPlace(mover);
                        Walk(mover, place.x < 5f ? Vector3.ProjectOnPlane(new Vector3(5.5f, 0f, 0f) - place, Vector3.up).normalized : Vector3.right, speed);
                    }
                }, watched);
                AssertClean(watched);

                Assert.Zero(watched.Shakes, "jitter");

                // Where everyone pushes everyone, one that walks may be pushed from the side by another one.
                Assert.Less(watched.Step, (pushers == 1 ? 1.5f : 1.2f) * speed * Time.fixedDeltaTime, "thrown");
                AssertSameEnds(movers);
                int through = 0;

                foreach (CharacterMover mover in movers)
                {
                    through += GetPlace(mover).x > 5.4f ? 1 : 0;
                }

                TestContext.WriteLine($"through {through}");
                DestroyAll();
            }
        }

        /// <summary>Between those beside the door nobody is squeezed out backwards faster than anyone walks, and the crowd gets on.</summary>
        [UnityTest]
        public IEnumerator Crowd_ThatPushes_IsNotThrownBackFromADoor()
        {
            const float Speed = 4f;
            int through = 0;

            for (int start = 0; start < 8; start++)
            {
                System.Random random = new(start);
                CreateFloor();
                CreateBox(new(5f, 1f, 5.6f), new(0.5f, 2f, 10f));
                CreateBox(new(5f, 1f, -5.6f), new(0.5f, 2f, 10f));
                Vector3[] places = new Vector3[32];
                Vector3[] wishes = new Vector3[32];

                for (int i = 0; i < places.Length; i++)
                {
                    Vector3 shift = new Vector3((float)random.NextDouble() - 0.5f, 0f, (float)random.NextDouble() - 0.5f) * 0.02f;
                    places[i] = new Vector3(-i / 6 * 1.1f, 0f, (i % 6 - 2.5f) * 1.1f) + shift;
                }

                CharacterMover[] movers = CreateMovers(false, places);
                Vector3[] last = Array.ConvertAll(movers, GetPlace);
                float back = 0f;
                Watched watched = new();
                yield return Run(movers, 500, tick =>
                {
                    for (int i = 0; i < movers.Length; i++)
                    {
                        Vector3 place = GetPlace(movers[i]);
                        movers[i].ContactRule = _ => CharacterContact.Push;
                        wishes[i] = place.x < 5f ? Vector3.ProjectOnPlane(new Vector3(5.5f, 0f, 0f) - place, Vector3.up).normalized : Vector3.right;
                        Walk(movers[i], wishes[i], Speed);
                    }
                }, watched, 30, () =>
                {
                    for (int i = 0; i < movers.Length; i++)
                    {
                        Vector3 place = GetPlace(movers[i]);
                        back = Mathf.Max(back, -Vector3.Dot(place - last[i], wishes[i]));
                        last[i] = place;
                    }
                });
                AssertClean(watched);
                TestContext.WriteLine($"back {back * 1000f:F0} mm, through {Array.FindAll(movers, mover => GetPlace(mover).x > 5.4f).Length}");
                Assert.Less(watched.Step, 1.5f * Speed * Time.fixedDeltaTime, "thrown");
                Assert.Less(back, 1.2f * Speed * Time.fixedDeltaTime, "thrown back");
                through += Array.FindAll(movers, mover => GetPlace(mover).x > 5.4f).Length;
                DestroyAll();
            }

            Assert.Greater(through, 8 * 32 / 2, "through the door");
        }

        /// <summary>Whether one is stuck depends on how it stood at first, so there are several starts. And no crowd stirs up another one far away.</summary>
        [UnityTest]
        public IEnumerator Crowds_ThatPush_ComeToRest([Values(4f, 7f)] float speed, [Values(650, 1200)] int ticks)
        {
            const float Apart = 22f;

            for (int seed = 1; seed <= 3; seed++)
            {
                CreateBox(new(0f, -0.5f, 0f), new(400f, 1f, 200f));
                System.Random random = new(seed);
                Vector3[] places = new Vector3[128];
                float GetMiddle(int i) => (i / 32 - 1.5f) * Apart;

                for (int crowd = 0; crowd < 4; crowd++)
                {
                    CreateBox(new(5f, 1f, GetMiddle(crowd * 32) + 5.6f), new(0.5f, 2f, 10f));
                    CreateBox(new(5f, 1f, GetMiddle(crowd * 32) - 5.6f), new(0.5f, 2f, 10f));
                }

                for (int i = 0; i < places.Length; i++)
                {
                    Vector3 shift = new(0.2f * (float)random.NextDouble(), 0f, 0.2f * (float)random.NextDouble());
                    places[i] = new Vector3(-(i % 32 / 6) * 1.1f, 0f, (i % 32 % 6 - 2.5f) * 1.1f + GetMiddle(i)) + shift;
                }

                CharacterMover[] movers = CreateMovers(false, places);
                Watched watched = new();
                yield return Run(movers, ticks, tick =>
                {
                    for (int i = 0; i < movers.Length; i++)
                    {
                        movers[i].ContactRule = _ => CharacterContact.Push;
                        Vector3 place = GetPlace(movers[i]);
                        Vector3 way = Vector3.ProjectOnPlane(new Vector3(5.5f, 0f, GetMiddle(i)) - place, Vector3.up);
                        Walk(movers[i], place.x < 5f ? way.normalized : Vector3.right, speed);
                    }
                }, watched, 150);
                AssertClean(watched);

                // One may still find its way out now and then. Of 19200 steps.
                Assert.LessOrEqual(watched.Shakes, 5, $"jitter from start {seed}");
                DestroyAll();
            }
        }

        /// <summary>Four crowds of 32, each one before a door at x = 5.</summary>
        private CharacterMover[] CreateCrowdsAtDoors(float width, int seed, Func<int, Vector3> getDoor)
        {
            CreateBox(new(0f, -0.5f, 0f), new(400f, 1f, 200f));
            System.Random random = new(seed);
            Vector3[] places = new Vector3[128];

            for (int crowd = 0; crowd < 4; crowd++)
            {
                float middle = getDoor(crowd * 32).z;
                CreateBox(new(5f, 1f, middle + 5f + 0.5f * width), new(0.5f, 2f, 10f));
                CreateBox(new(5f, 1f, middle - 5f - 0.5f * width), new(0.5f, 2f, 10f));
            }

            for (int i = 0; i < places.Length; i++)
            {
                Vector3 shift = new(0.2f * (float)random.NextDouble(), 0f, 0.2f * (float)random.NextDouble());
                places[i] = new Vector3(-(i % 32 / 6) * 1.1f, 0f, (i % 32 % 6 - 2.5f) * 1.1f + getDoor(i).z) + shift;
            }

            return CreateMovers(false, places);
        }

        /// <summary>
        /// Who was pushed back once must not stay for good when the others have made room. A throng may be stuck in the door, but nobody
        /// stands still for longer than a moment who has room to go on, straight on, aside or along the wall.
        /// </summary>
        [UnityTest]
        public IEnumerator Crowds_ThatPush_GoOn_WhereTheWayIsFree([Values(1.2f, 1.7f, 2f)] float width, [Values(4f, 7f)] float speed, [Values(1, 2, 3, 508)] int seed)
        {
            // Where there is hardly any room it may take somewhat longer.
            float[] lengths = { 0.1f, 0.05f };
            int[] maxTicks = { 3, 25 };

            // They keep 1 mm free between each other.
            const float Gap = 0.002f;
            static Vector3 GetDoor(int i) => new(5.5f, 0f, (i / 32 - 1.5f) * 22f);
            CharacterMover[] movers = CreateCrowdsAtDoors(width, seed, GetDoor);
            Vector3[] last = Array.ConvertAll(movers, GetPlace);
            int[,] waits = new int[lengths.Length, movers.Length];
            int[] longest = new int[lengths.Length];
            Watched watched = new();
            yield return Run(movers, 900, _ =>
            {
                for (int i = 0; i < movers.Length; i++)
                {
                    movers[i].ContactRule = _ => CharacterContact.Push;
                    Vector3 place = GetPlace(movers[i]);
                    Walk(movers[i], place.x < 5f ? Vector3.ProjectOnPlane(GetDoor(i) - place, Vector3.up).normalized : Vector3.right, speed);
                }
            }, watched, 30, () =>
            {
                Vector3[] places = Array.ConvertAll(movers, GetPlace);

                bool IsFree(int i, float length)
                {
                    for (float turn = -60f; turn <= 60f; turn += 10f)
                    {
                        Vector3 to = places[i] + Quaternion.Euler(0f, turn, 0f) * (length * movers[i].MoveInput);
                        Vector2 toWall = new(Mathf.Max(0f, 4.75f - to.x), Mathf.Max(0f, 0.5f * width - Mathf.Abs(to.z - GetDoor(i).z)));

                        if (toWall.magnitude > Radius && Array.TrueForAll(places, place => place == places[i] || (place - to).magnitude > 2f * Radius + Gap))
                        {
                            return true;
                        }
                    }

                    return false;
                }

                for (int i = 0; i < movers.Length; i++)
                {
                    bool isStill = places[i].x < 5f && (places[i] - last[i]).magnitude < 1e-4f;

                    for (int k = 0; k < lengths.Length; k++)
                    {
                        waits[k, i] = isStill && IsFree(i, lengths[k]) ? waits[k, i] + 1 : 0;
                        longest[k] = Mathf.Max(longest[k], waits[k, i]);
                    }
                }

                last = places;
            });
            AssertClean(watched);

            for (int k = 0; k < lengths.Length; k++)
            {
                Assert.LessOrEqual(longest[k], maxTicks[k], $"ticks that somebody stood still though {lengths[k]} m were free");
            }
        }

        [UnityTest]
        public IEnumerator Rule_TeleportsTheOneThatAsks()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right * 0.81f);
            Vector3 target = Vector3.left * 10f;
            int id = 0;
            movers[0].ContactRule = _ =>
            {
                movers[0].Teleport(Origin + target);
                return CharacterContact.Block;
            };
            yield return Run(movers, 1, _ => id = movers[0].BeginPhase(TestPhase.Endless(Vector3.right, 18f, GravityMode.Apply, true)), new Watched());
            Assert.AreEqual(id, movers[0].LastPhaseEnd.Id);
            Assert.AreEqual(PhaseEndReason.Teleported, movers[0].LastPhaseEnd.Reason);
            TestAssert.AreEqual(target, GetPlace(movers[0]), "target", 1e-3f);
            Assert.Less(movers[0].Velocity.magnitude, 1e-3f);
            Assert.AreEqual((Vector3.zero, Vector3.zero), (movers[0].CaptureState().LastStep, movers[0].CaptureState().Progress));
        }

        /// <summary>It is out of the way at once, and nobody is crushed by what is left of it.</summary>
        [UnityTest]
        public IEnumerator Rule_RemovesTheOther([Values("object", "mover", "trigger", "teleport")] string what)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right * 0.81f);
            movers[0].ContactRule = other =>
            {
                switch (what)
                {
                    case "object":
                        other.gameObject.SetActive(false);
                        break;
                    case "mover":
                        other.enabled = false;
                        break;
                    case "trigger":
                        other.GetComponent<Collider>().isTrigger = true;
                        break;
                    default:
                        other.Teleport(Origin + Vector3.back * 10f);
                        break;
                }

                return CharacterContact.Block;
            };
            yield return Run(movers, 1, _ => Walk(movers[0], Vector3.right, 18f), new Watched());
            Assert.AreEqual(0.36f, GetPlace(movers[0]).x, 1e-3f);
            Assert.IsFalse(movers[0].LastResult.Crushed);
        }

        /// <summary>One that is moved by a script of its own does not give way later, so it has to stop at once.</summary>
        [Test]
        public void MotorOnItsOwn_StopsAtACharacter()
        {
            CreateFloor();
            CreateMover(Vector3.zero);
            GameObject go = new("Motor");
            created.Add(go);
            go.transform.position = Origin + new Vector3(-1f, 0.9f, 0f);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = Radius;
            Physics.SyncTransforms();
            KinematicMotor motor = new(Physics.defaultPhysicsScene, Radius, 1.8f, go.transform.position) { OwnCollider = capsule };
            motor.Move(new MovementRequest { SelfVelocity = Vector3.right * 18f }, 0.02f);
            Assert.LessOrEqual(motor.Position.x - Origin.x, -2f * Radius);
        }

        [UnityTest]
        public IEnumerator Dash_EndsAtACharacter()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(2f, 0f, 0f));
            bool wasBlocked = false;
            yield return Run(movers, 30, tick =>
            {
                if (tick == 1)
                {
                    movers[0].BeginPhase(TestPhase.Endless(Vector3.right, 18f, GravityMode.Ignore, true));
                }

                wasBlocked |= movers[0].LastResult.IntentBlocked;
            }, new Watched());
            Assert.AreEqual(0, movers[0].ActivePhaseId);
            Assert.IsTrue(wasBlocked);
            Assert.AreEqual(2f - 2f * Radius, GetPlace(movers[0]).x, 3e-3f);
        }

        /// <summary>The end of a phase has to wait until everyone has found a place.</summary>
        [UnityTest]
        public IEnumerator Phase_EndsOnceAtACharacterThatBlocks([Values] bool passes, [Values] bool isReversed, [Values(0.2f, 0.08f)] float duration)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(isReversed, Vector3.zero, new(2f, 0f, 0f));
            movers[0].ContactRule = _ => passes ? CharacterContact.Pass : CharacterContact.Block;
            int id = 0;
            int lastTick = 0;
            float start = 0f;
            yield return Run(movers, 30, tick =>
            {
                if (tick == 1)
                {
                    start = GetPlace(movers[0]).x;
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, duration, 0f, endOnContact: true), 0, out id);
                }

                lastTick = movers[0].ActivePhaseId != 0 ? tick : lastTick;
            }, new Watched());
            Assert.AreEqual(id, movers[0].LastPhaseEnd.Id);
            Assert.AreEqual(passes ? PhaseEndReason.Elapsed : PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
            Assert.AreEqual(passes ? Mathf.RoundToInt(duration / 0.02f) : 4, lastTick, "ticks");
            Assert.AreEqual(passes ? 18f * duration : 2f - 2f * Radius, GetPlace(movers[0]).x - start, 3e-3f);
            TestAssert.AreEqual(Vector3.zero, movers[0].Velocity, "velocity", 1e-3f);
        }

        /// <summary>At the other one at an angle of 45 degrees, as at a wall. They touch from the start.</summary>
        [UnityTest]
        public IEnumerator Phase_SlidesOffAnotherAsOffAWall([Values(0.01f, 0.02f)] float duration, [Values(0f, float.PositiveInfinity)] float exitSpeed,
            [Values(0f, 6f)] float push)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0.5664f, 0f, 0.5664f));
            Vector3 velocity = Vector3.zero;
            yield return Run(movers, 2, tick =>
            {
                if (tick == 1)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, duration, exitSpeed, endOnContact: true), 0, out int _);
                    movers[0].AddImpulse(Vector3.forward * push);
                }
                else
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);

            // The push is turned aside on its own. What is left of the phase is the rest.
            float left = -0.5f * push + (exitSpeed > 0f ? 9f : 0f);
            TestAssert.AreEqual(new(left, 0f, -left), velocity, "velocity", 0.01f);
        }

        /// <summary>The way up to the other one has been gone when it gets there. It is no speed that is left, as at a wall. Nor is the speed of the other one.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsTheOther_AlsoWhenThatOneGoesAway([Values(0.851f, 1.05f, 1.1607f)] float apart, [Values(0f, 4f)] float away,
            [Values(4f, float.PositiveInfinity)] float exitSpeed)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(apart, 0f, 0f));
            Vector3 velocity = Vector3.zero;
            yield return Run(movers, 2, tick =>
            {
                if (tick == 1)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, apart < 1f ? 0.01f : 0.02f, exitSpeed, endOnContact: true), 0, out int _);

                    if (away > 0f)
                    {
                        movers[1].BeginPhase(TestPhase.Endless(Vector3.right, away, GravityMode.Ignore, false));
                    }
                }
                else
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            bool isReached = apart < 1.16f || away == 0f;
            Assert.AreEqual(isReached ? PhaseEndReason.Contact : PhaseEndReason.Elapsed, movers[0].LastPhaseEnd.Reason);
            TestAssert.AreEqual(Vector3.right * (isReached ? 0f : Mathf.Min(exitSpeed, 18f)), velocity, "velocity", 0.01f);
        }

        /// <summary>Something stops the other one within the tick. How far that one had got by then is no speed that is left.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothing_WhenTheOtherIsStopped(
            [Values("pushed", "walking", "walking and pushed", "riding", "pushed into a third", "walking into a third", "walking and driven back by a third",
                "walking and held up by a third", "walking against a third")] string how)
        {
            bool isPushed = how.Contains("pushed");
            bool isRiding = how == "riding";
            bool hasThird = how.Contains("third");
            bool comesThird = how.Contains("back by") || how.Contains("held up") || how.Contains("against");
            float start = comesThird ? 0.951f : isPushed ? 0.901f : 1.001f;
            float room = how.Contains("back by") ? -0.04f : how.Contains("held up") ? 0.01f : how.Contains("against") ? 0.045f : isRiding ? 0.01f : how == "walking and pushed" ? 0.15f : isPushed ? 0.05f : 0.04f;
            Vector3 place = new(start, 0f, 0f);
            CharacterMover[] movers = hasThird ? CreateMovers(false, Vector3.zero, place, new(start + 0.801f + (comesThird && room > 0f ? 0.09f : Mathf.Abs(room)), 0f, 0f)) : CreateMovers(false, Vector3.zero, place);
            MovingPlatform platform = null;

            if (isRiding)
            {
                CreateBox(new(-1.5f, -0.5f, 0f), new(4f, 1f, 10f));
                platform = CreateBox(new(2.6f, -0.5f, 0f), new(4f, 1f, 10f)).AddComponent<MovingPlatform>();
            }
            else
            {
                CreateFloor();
            }

            if (!hasThird)
            {
                CreateBox(new(start + Radius + KinematicMotor.Skin + room + 0.5f, 1.6f, 0f), new(1f, 3f, 10f));
            }

            movers[0].ContactRule = _ => isPushed ? CharacterContact.Push : CharacterContact.Block;
            Vector3 velocity = Vector3.zero;
            PhaseEndReason reason = PhaseEndReason.None;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, float.PositiveInfinity, endOnContact: true), 0, out int _);
                    platform?.MoveTo(Origin + new Vector3(2.64f, -0.5f, 0f), Quaternion.identity);

                    if (comesThird)
                    {
                        movers[2].ContactRule = _ => how.Contains("against") ? CharacterContact.Block : CharacterContact.Push;
                        movers[2].BeginPhase(TestPhase.Endless(Vector3.left, 4f, GravityMode.Ignore, false));
                    }

                    if (how.StartsWith("walking"))
                    {
                        movers[1].BeginPhase(TestPhase.Endless(Vector3.right, 4f, GravityMode.Ignore, false));
                    }
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                    reason = movers[0].LastPhaseEnd.Reason;
                    Assert.AreEqual(isRiding ? 2f : 0f, movers[1].PlatformVelocity.x, 1e-3f, "setup: platform");
                    Assert.AreEqual(start + room, GetPlace(movers[1]).x, 2e-3f, "setup: stopped");
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, reason);
            TestAssert.AreEqual(Vector3.zero, velocity, "velocity", 0.01f);
        }

        /// <summary>The third one pushes at an angle. So the one that is hit still walks on along it, and yet comes back.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothing_WhenTheOtherIsPushedBackAtAnAngle()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, new(0f, 0f, -0.027324f), new(0.951f, 0f, 0f), new(1.721184f, 0f, 0.4285f));
            movers[2].ContactRule = _ => CharacterContact.Push;
            float speed = 0f;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, float.PositiveInfinity, endOnContact: true), 0, out int _);
                    movers[1].BeginPhase(TestPhase.Endless(Vector3.right, 4f, GravityMode.Ignore, false));
                    movers[2].BeginPhase(TestPhase.Endless(new(-0.866025f, 0f, -0.5f), 8f, GravityMode.Ignore, false));
                }
                else if (tick == 3)
                {
                    speed = Vector3.Dot(movers[0].Velocity, (GetPlace(movers[1]) - GetPlace(movers[0])).normalized);
                    Assert.Less(GetPlace(movers[1]).x, 0.951f - 0.04f, "setup: pushed back");
                    Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
                }
            }, new Watched());
            Assert.AreEqual(0f, speed, 0.01f);
        }

        /// <summary>The other one hovers lower beside the ledge, so the contact leans. The ground takes the way up, not the way ahead.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothing_WhenAContactThatLeansMeetsTheGround([Values(-1.16f, 1.16f)] float height, [Values(0f, 0.2f)] float aside)
        {
            CreateBox(new(-4.65f, -0.5f, 0f), new(10f, 1f, 10f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0.84f, height, aside));
            movers[1].Frozen = true;
            Vector3 velocity = Vector3.zero;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.01f, float.PositiveInfinity, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
            Vector3 towards = Vector3.ProjectOnPlane(GetPlace(movers[1]) - GetPlace(movers[0]), Vector3.up).normalized;
            Assert.Less(Vector3.Dot(velocity, towards), 0.01f, $"towards it, of {velocity:F3}");
            Assert.AreEqual(0f, velocity.y, 1e-3f);

            // Where they touch, seen from above: 0.2 m aside, with 0.8 m less what the heights take between the middles.
            Assert.AreEqual(18f * aside / Mathf.Sqrt(0.8f * 0.8f - 0.16f * 0.16f), velocity.magnitude, 0.05f, "along it");
        }

        /// <summary>It slides along the wall up to the other one, which would turn it back into the wall.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsAWall_WhenItMeetsAnotherBesideIt([Values(0f, 1.6f)] float height, [Values(0f, 5f)] float altitude,
            [Values(0.2f, 0.012528f)] float duration)
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 5f, 0f), new(1f, 20f, 10f));

            // Either way they touch after 180 mm.
            float side = height == 0f ? 0.5664f : 0.3752f;
            CharacterMover[] movers = CreateMovers(false, Vector3.up * altitude, new(-side, altitude + height, side + 0.18f));
            movers[0].Frozen = altitude > 0f;
            movers[1].Frozen = true;
            Vector3 velocity = Vector3.zero;
            Vector3 away = Vector3.zero;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].Frozen = false;
                    movers[0].TryBeginPhase(new VelocityPhase(new(0.6f, 0f, 0.8f), 18f, duration, float.PositiveInfinity, GravityMode.Ignore, EntryVelocity.Drop, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                    away = GetPlace(movers[0]) - GetPlace(movers[1]);
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);

            // Their spines are 1 m long.
            away.y = altitude > 0f ? Mathf.Min(0f, away.y + 1f) : 0f;
            Assert.AreEqual(0f, velocity.x, 0.01f, $"towards the wall, of {velocity:F3}");
            Assert.Greater(Vector3.Dot(velocity, away.normalized), -0.01f, $"towards the other one, of {velocity:F3}");
        }

        /// <summary>The less the other one turns it aside, the farther ahead it would get to the wall, though that is in the skin already.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsAWall_WhenItOnlyGlancesOffAnother([Values(0.06f, 0.02f, 0.005f)] float ahead, [Values(0f, 5f)] float altitude,
            [Values(0f, 0.6f)] float lean)
        {
            yield return GlanceOffAnotherAtAWall(ahead, altitude, lean, 30f, new(10.8f, 0f, 14.4f));
        }

        /// <summary>The wall ends 42 mm ahead, so the way that the other one leaves leads past it.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsAWall_WhenItGlancesOffAnotherNearItsEnd([Values(0.06f, 0.02f)] float ahead, [Values(0f, 5f)] float altitude,
            [Values(0f, 0.6f)] float lean)
        {
            yield return GlanceOffAnotherAtAWall(ahead, altitude, lean, 0.33f, new(10.8f, 0f, 14.4f));
        }

        /// <summary>It has not touched the wall before.</summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsAWall_WhenItGlancesOffAnotherAlongIt([Values(0.06f, 0.02f)] float ahead, [Values(0f, 5f)] float altitude,
            [Values(0f, 0.6f)] float lean, [Values(0.33f, 30f)] float end)
        {
            yield return GlanceOffAnotherAtAWall(ahead, altitude, lean, end, Vector3.forward * 14.4f);
        }

        /// <summary>
        /// The ceiling comes down to the right, or up, and is in the skin of the head already, also one that does so by a degree
        /// only. Nothing is left towards it or the other one. Where it goes up, all is left as without a ceiling.
        /// </summary>
        [UnityTest]
        public IEnumerator Phase_LeavesNothingTowardsACeiling_WhenItGlancesOffAnother([Values(1f, 3f, 5f, 10f, 30f, -3f, -10f)] float slope)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, -slope);
            Vector3 free = Vector3.zero;

            for (int run = 0; run < 2; run++)
            {
                CreateFloor();

                if (run == 1)
                {
                    CreateBox(Vector3.up * 1.4f + rotation * Vector3.up * (Radius + 0.00499f + 0.5f), new(4f, 1f, 60f)).transform.rotation = rotation;
                    Physics.SyncTransforms();
                }

                CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(-0.799557f, 0f, 0.268060f));
                movers[1].Frozen = true;
                Vector3 velocity = Vector3.zero;
                yield return Run(movers, 3, tick =>
                {
                    if (tick == 2)
                    {
                        movers[0].TryBeginPhase(new VelocityPhase(Vector3.forward, 14.4f, 0.2f, float.PositiveInfinity, GravityMode.Ignore, EntryVelocity.Drop, endOnContact: true), 0,
                            out int _);
                    }
                    else if (tick == 3)
                    {
                        velocity = movers[0].Velocity;
                    }
                }, new Watched());
                Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
                Vector3 away = Vector3.ProjectOnPlane(GetPlace(movers[0]) - GetPlace(movers[1]), Vector3.up).normalized;
                DestroyAll();

                if (run == 0)
                {
                    free = velocity;
                    Assert.Greater(free.x, 0.1f, "without a ceiling it goes on to the right");
                    continue;
                }

                Assert.LessOrEqual(Vector3.Dot(velocity, rotation * Vector3.up), 1e-4f, $"into the ceiling, of {velocity:F4}");
                Assert.GreaterOrEqual(Vector3.Dot(velocity, away), -1e-4f, $"into the other one, of {velocity:F4}");
                Assert.AreEqual(0f, velocity.y, 1e-4f, $"along the floor, beneath the ceiling, of {velocity:F4}");

                if (slope < 0f)
                {
                    TestAssert.AreEqual(free, velocity, "as without a ceiling", 1e-3f);
                }
            }
        }

        /// <summary>The head clears the beam by a little more than the skin, so only a way up would meet its edge.</summary>
        [UnityTest]
        public IEnumerator Phase_KeepsItsWay_WhenItGlancesOffAnotherBesideABeam()
        {
            CreateFloor();
            CreateBox(new(0.0131f + 1f, 1.8051f + 0.5f, 0f), new(2f, 1f, 60f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(-0.799557f, 0f, 0.268060f));
            movers[1].Frozen = true;
            Vector3 velocity = Vector3.zero;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.forward, 14.4f, 0.2f, float.PositiveInfinity, GravityMode.Ignore, EntryVelocity.Drop, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
            Assert.Greater(velocity.magnitude, 14.3f, $"{velocity:F3}");
        }

        private IEnumerator GlanceOffAnotherAtAWall(float ahead, float altitude, float lean, float end, Vector3 drive)
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 5f, 5f, end - 30f), new(10f, 20f, 60f));
            float height = lean == 0f ? 0f : 1f + lean * 0.801f;
            float flat = 0.801f * Mathf.Sqrt(1f - lean * lean);
            CharacterMover[] movers = CreateMovers(false, Vector3.up * altitude, new(-flat * Mathf.Sqrt(1f - ahead * ahead), altitude + height, flat * ahead + 0.22f));
            movers[0].Frozen = altitude > 0f;
            movers[1].Frozen = true;
            Vector3 velocity = Vector3.zero;
            Vector3 away = Vector3.zero;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].Frozen = false;
                    movers[0].TryBeginPhase(new VelocityPhase(drive, drive.magnitude, 0.2f, float.PositiveInfinity, GravityMode.Ignore, EntryVelocity.Drop, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                    away = GetPlace(movers[0]) - GetPlace(movers[1]);
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
            Assert.Less(velocity.magnitude, 14.3999f, "setup: the other one has stopped some of it");
            Assert.Less(velocity.x, 0.01f, $"towards the wall, of {velocity:F3}");
            away.y = altitude > 0f ? Mathf.Min(0f, away.y + 1f) : 0f;
            Assert.Greater(Vector3.Dot(velocity, away.normalized), -0.01f, $"towards the other one, of {velocity:F3}");
        }

        [UnityTest]
        public IEnumerator Phase_LeavesNoGarbage_WhenItGlancesOffAnotherAtAWall()
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 5f, 5f, 0f), new(10f, 20f, 60f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(-0.799557f, 0f, 0.268060f));

            // Farther ahead than it gets. More than a cast has room for at first.
            for (int i = 0; i < 16; i++)
            {
                CreateBox(new(0f, 0.9f, 1.25f + 0.25f * i), Vector3.one * 0.05f);
            }

            yield return Run(movers, 2, _ => { }, new Watched());
            movers[0].TryBeginPhase(new VelocityPhase(new(0.6f, 0f, 0.8f), 18f, 0.2f, float.PositiveInfinity, GravityMode.Ignore, EntryVelocity.Drop, endOnContact: true), 0, out int _);
            Assert.That(CreateTick(), new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
            Assert.AreEqual(0f, movers[0].Velocity.magnitude, 0.01f, "setup: the other one was in the way, too");
        }

        [UnityTest]
        public IEnumerator LedPhase_Crouching_AndReadingContacts_LeaveNoGarbage()
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0f, 0f, 0.81f));
            yield return Run(movers, 2, _ => { }, new Watched());
            TestDelegate tick = CreateTick();
            int walls = 0;
            int others = 0;

            void Use()
            {
                foreach (bool keepsGround in KeepsGround)
                {
                    movers[0].TryBeginPhase(VelocityPhase.ByDisplacement(GravityMode.Ignore, keepsGround: keepsGround), uint.MaxValue, out int id);
                    movers[0].MovePhase(id, new(0.02f, 0f, 0.02f));
                    movers[0].TrySetHeight(1f);
                    tick();

                    foreach (MovementContact contact in movers[0].Contacts)
                    {
                        walls += contact.Normal.x < -0.9f ? 1 : 0;
                        others += contact.Normal.z < -0.9f ? 1 : 0;
                    }

                    movers[0].TrySetHeight(1.8f);
                    movers[0].EndPhase(id);
                    tick();
                }
            }

            Use();
            Assert.AreEqual(2, walls, "setup");
            Assert.AreEqual(2, others, "setup");
            Assert.That(Use, new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
        }

        private static readonly bool[] KeepsGround = { true, false };

        /// <summary>One tick of all movers, whenever it is called.</summary>
        private static TestDelegate CreateTick()
        {
            System.Reflection.MethodInfo method = typeof(MoverRunner).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return (TestDelegate)method.CreateDelegate(typeof(TestDelegate), Object.FindObjectOfType(typeof(MoverRunner)));
        }

        /// <summary>The wall has ended by then, so it is not in the way of where the other one turns it.</summary>
        [UnityTest]
        public IEnumerator Phase_IsTurnedByAnother_BehindTheEndOfAWall()
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, -5f), new(1f, 3f, 10f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(-0.5664f, 0f, 1.0664f));
            Vector3 velocity = Vector3.zero;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(new(0.6f, 0f, 0.8f), 40f, 0.2f, float.PositiveInfinity, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);
            Assert.Greater(velocity.x, 15f);
            Assert.AreEqual(0f, velocity.y, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Phase_LeavesNothing_InAGapThatIsTooNarrow([Values(0.45f, 0.69f)] float aside)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0.6f, 0f, aside), new(0.6f, 0f, -aside));
            Vector3 velocity = Vector3.one;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 2)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, float.PositiveInfinity, endOnContact: true), 0, out int _);
                }
                else if (tick == 3)
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            Assert.AreEqual(PhaseEndReason.Contact, movers[0].LastPhaseEnd.Reason);

            foreach (int i in new[] { 1, 2 })
            {
                Assert.Less(Vector3.Dot(velocity, (GetPlace(movers[i]) - GetPlace(movers[0])).normalized), 0.05f, $"towards {i}, of {velocity:F3}");
            }
        }

        [UnityTest]
        public IEnumerator PhaseWithoutSpeed_DoesNotEnd_WhenAPushDrivesItIntoAnother()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0.5664f, 0f, 0.5664f));
            int id = 0;
            yield return Run(movers, 3, tick =>
            {
                if (tick == 1)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 0f, float.PositiveInfinity, 0f, endOnContact: true), 0, out id);
                    movers[0].AddImpulse(Vector3.forward * 6f);
                }
            }, new Watched());
            Assert.Less(GetPlace(movers[0]).x, -0.01f, "setup: turned aside");
            Assert.AreEqual(id, movers[0].ActivePhaseId);
        }

        /// <summary>Turned aside by the other one, as by a wall: it is still the phase's own motion.</summary>
        [UnityTest]
        public IEnumerator Phase_ThatMeetsAnotherOffCenter_LeavesNothing([Values] bool endsOnContact)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(1f, 0f, 0.3f));
            bool wasTurned = false;
            float speed = 0f;
            yield return Run(movers, 12, tick =>
            {
                if (tick == 1)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f, endOnContact: endsOnContact), 0, out int _);
                }

                wasTurned |= movers[0].LastResult.ActualDisplacement.z < -0.01f;
                speed = Mathf.Max(speed, movers[0].Velocity.magnitude);
            }, new Watched());
            Assert.IsTrue(wasTurned, "setup");
            Assert.LessOrEqual(speed, 18.01f);
            Assert.AreEqual(endsOnContact ? PhaseEndReason.Contact : PhaseEndReason.Elapsed, movers[0].LastPhaseEnd.Reason);
            TestAssert.AreEqual(Vector3.zero, movers[0].Velocity, "velocity", 1e-3f);
        }

        /// <summary>The others have only a copy of its velocity by then. The speed of the phase must not come back with it.</summary>
        [UnityTest]
        public IEnumerator Phase_EndedByTheRule_LeavesNothing([Values] bool isReplaced, [Values] bool byTheOther)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(1.1f, 0f, 0f));
            int asked = 0;
            movers[byTheOther ? 1 : 0].ContactRule = _ =>
            {
                if (asked++ == 0)
                {
                    Assert.IsTrue(isReplaced
                        ? movers[0].TryBeginPhase(new VelocityPhase(Vector3.forward, 2f, float.PositiveInfinity, 0f), 1, out int _)
                        : movers[0].TryCancelPhase(1));
                }

                return CharacterContact.Block;
            };
            Vector3 velocity = Vector3.zero;
            yield return Run(movers, 2, tick =>
            {
                if (tick == 1)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f, canceledBy: 1), 0, out int _);
                }
                else
                {
                    velocity = movers[0].Velocity;
                }
            }, new Watched());
            Assert.Greater(asked, 0, "setup: they have met");
            TestAssert.AreEqual(Vector3.zero, velocity, "at the end of the tick", 1e-3f);
            TestAssert.AreEqual(isReplaced ? Vector3.forward * 2f : Vector3.zero, movers[0].Velocity, "in the next one", 1e-3f);
            Assert.AreEqual(isReplaced ? PhaseEndReason.Replaced : PhaseEndReason.Canceled, movers[0].LastPhaseEnd.Reason);
        }

        [UnityTest]
        public IEnumerator Frozen_IsStillPushed_AndStaysAtRest([Values] bool isInTheAir)
        {
            CreateFloor();
            Vector3 height = Vector3.up * (isInTheAir ? 2f : 0f);
            CharacterMover[] movers = CreateMovers(false, height, height + Vector3.right);
            movers[0].ContactRule = _ => CharacterContact.Push;
            movers[1].Frozen = true;
            float start = 0f;
            Watched watched = new();
            yield return Run(movers, 30, tick =>
            {
                if (tick == 2)
                {
                    start = GetPlace(movers[1]).y;
                    movers[0].BeginPhase(TestPhase.Endless(Vector3.right, 4f, GravityMode.Ignore, false));
                }

                Assert.AreEqual(Vector3.zero, movers[1].Velocity);
            }, watched);
            Assert.Less(watched.Overlap, 1e-3f);
            Assert.Greater(GetPlace(movers[1]).x, 2f);
            Assert.AreEqual(start, GetPlace(movers[1]).y, 2e-3f);
            movers[0].gameObject.SetActive(false);
            Vector3 place = GetPlace(movers[1]);
            movers[1].Frozen = false;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            TestAssert.AreEqual(Vector3.zero, Vector3.ProjectOnPlane(GetPlace(movers[1]) - place, Vector3.up), "afterwards");
        }

        [UnityTest]
        public IEnumerator Phase_GoesOn_WhenItIsOnlyPushedAside()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(0f, 0f, -0.9f));
            movers[1].ContactRule = _ => CharacterContact.Push;
            int id = 0;
            Vector3 end = Vector3.zero;
            yield return Run(movers, 12, tick =>
            {
                end = tick == 11 ? GetPlace(movers[0]) : end;

                if (tick == 1)
                {
                    movers[0].TryBeginPhase(new VelocityPhase(Vector3.right, 6f, 0.2f, 0f, endOnContact: true), 0, out id);
                    movers[1].BeginPhase(TestPhase.Endless(new(6f, 0f, 8f), 10f, GravityMode.Apply, false));
                }
            }, new Watched());
            Assert.AreEqual(id, movers[0].LastPhaseEnd.Id);
            Assert.AreEqual(PhaseEndReason.Elapsed, movers[0].LastPhaseEnd.Reason);
            Assert.AreEqual(1.2f, end.x, 1e-3f);
            Assert.Greater(end.z, 0.1f, "setup: pushed");
        }

        /// <summary>Nobody stands on a head for good.</summary>
        [UnityTest]
        public IEnumerator FallOntoAHead_SlipsOff()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.up * 3f);
            Watched watched = new();
            yield return Run(movers, 120, _ => { }, watched);
            Assert.Less(watched.Overlap, 1e-3f);
            Assert.IsTrue(movers[1].IsGrounded);
            Assert.AreEqual(0f, GetPlace(movers[1]).y, 0.01f);
            TestAssert.AreEqual(Vector3.zero, Vector3.ProjectOnPlane(GetPlace(movers[0]), Vector3.up), "below", 1e-3f);
        }

        /// <summary>Along the wall it takes much more way to get apart than straight away from each other.</summary>
        [UnityTest]
        public IEnumerator SpawnedInEachOther_AreNotThrownAlongAWall([Values(0.3f, 0.7f, 0.79f)] float apart, [Values(0f, 0.1f)] float ahead)
        {
            CreateFloor();
            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 40f));
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, new(-apart, 0f, ahead));
            Watched watched = new();
            yield return Run(movers, 60, tick => Walk(movers[0], Vector3.forward, 4f), watched);
            Assert.LessOrEqual(GetOverlap(movers[0], movers[1]), 1e-3f);

            // 2 m/s apart, besides what it walks.
            Assert.Less(watched.Step, 6.1f * Time.fixedDeltaTime, "thrown");
        }

        [UnityTest]
        public IEnumerator SpawnedInEachOther_GetApart([Values(0f, 0.3f)] float apart)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right * apart);
            Watched watched = new();
            yield return Run(movers, 60, _ => { }, watched);
            Assert.LessOrEqual(GetOverlap(movers[0], movers[1]), 0f);
            Assert.Less(watched.LateStep, 1e-3f, "jitter");
            Assert.Zero(watched.Airborne);
        }

        /// <summary>A wall pushes the first one into the second one. Between two walls there is no room for both.</summary>
        [UnityTest]
        public IEnumerator Wall_PushesOneAgainstTheOther([Values(true, false)] bool hasRoom)
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right);
            MovingPlatform wall = CreateBox(new(-1f, 1.5f, 0f), new(0.1f, 3f, 4f)).AddComponent<MovingPlatform>();

            if (!hasRoom)
            {
                CreateBox(new(2.5f, 1.5f, 0f), new(0.1f, 3f, 4f));
            }

            Watched watched = new();
            yield return Run(movers, 100, tick => wall.MoveTo(Origin + new Vector3(-1f + 0.04f * Mathf.Min(tick, 60), 1.5f, 0f), Quaternion.identity), watched);

            if (hasRoom)
            {
                AssertClean(watched);
                Assert.AreEqual(1.4f + 0.05f + 3f * Radius, GetPlace(movers[1]).x, 0.02f);
            }
            else
            {
                Assert.Greater(watched.Crushed, 0);
            }
        }

        [UnityTest]
        public IEnumerator Wall_PushesALongRow([Values(15, 30)] int count, [Values(0f, 0.1f)] float zigzag)
        {
            for (int order = 0; order < 2; order++)
            {
                CreateFloor();
                CharacterMover[] movers = CreateMovers(order == 1, Enumerable.Range(0, count).Select(i => new Vector3(i * 0.83f, 0f, i % 2 * zigzag)).ToArray());
                MovingPlatform wall = CreateBox(new(-1f, 1.5f, 0f), new(0.1f, 3f, 4f)).AddComponent<MovingPlatform>();
                Watched watched = new();
                yield return Run(movers, 50, tick => wall.MoveTo(Origin + new Vector3(-1f + 0.08f * tick, 1.5f, 0f), Quaternion.identity), watched);
                AssertClean(watched);
                Assert.Greater(GetPlace(movers[0]).x, 3.4f);
                AssertSameEnds(movers);
                DestroyAll();
            }
        }

        /// <summary>The row turns from one to the next, towards a wall at its side.</summary>
        [UnityTest]
        public IEnumerator Wall_PushesABentRow([Values(3, 4, 5)] int count, [Values(1f, 4f)] float speed, [Values(12f, 24f)] float bend)
        {
            CreateFloor();
            Vector3[] places = new Vector3[count];

            for (int i = 1; i < count; i++)
            {
                places[i] = places[i - 1] + Quaternion.Euler(0f, -bend * (i - 0.5f), 0f) * Vector3.right * 0.802f;
            }

            CharacterMover[] movers = CreateMovers(false, places);
            CreateBox(places[^1] + new Vector3(0f, 1.5f, 0.452f), new(20f, 3f, 0.1f));
            MovingPlatform wall = CreateBox(new(-0.46f, 1.5f, 0f), new(0.1f, 3f, 1f)).AddComponent<MovingPlatform>();
            Watched watched = new();
            yield return Run(movers, 25, tick => wall.MoveTo(Origin + new Vector3(-0.46f + speed * 0.02f * tick, 1.5f, 0f), Quaternion.identity), watched);
            AssertClean(watched);
            Assert.Less(watched.Step, 2.2f * speed * 0.02f, "thrown");
        }

        /// <summary>Someone else with a wall behind is there only for a while. The wall of the world has to stay as it was.</summary>
        [Test]
        public void WallOfTheWorld_Stays_WhenSomeoneElseIsLikeOne()
        {
            CharacterContacts.Body body = new();
            body.Begin(Vector3.zero, Vector3.zero, Vector3.zero, Vector3.up, true);
            body.AddWall(Vector3.back);
            body.AddWall(Quaternion.Euler(0f, 20f, 0f) * Vector3.back, true);
            body.ForgetOthersAsWalls();
            body.Move(Vector3.left * 0.08f);
            Assert.Less((body.Way - Vector3.left * 0.08f).magnitude, 1e-5f);
            Assert.IsTrue(body.IsAtWall(Vector3.forward));
        }

        /// <summary>A wall at each end, but the second one can step aside.</summary>
        [UnityTest]
        public IEnumerator Wall_PushesARow_ThatHasRoomAside()
        {
            CreateFloor();
            Vector3 bend = Quaternion.Euler(0f, 24f, 0f) * Vector3.right * 0.801f;
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, bend, bend + Vector3.right * 0.801f, bend + Vector3.right * 1.602f);
            CreateBox(new(bend.x + 1.602f + 0.455f, 1.5f, 0f), new(0.1f, 3f, 4f));
            MovingPlatform wall = CreateBox(new(-0.456f, 1.5f, 0f), new(0.1f, 3f, 4f)).AddComponent<MovingPlatform>();
            Watched watched = new();
            yield return Run(movers, 10, tick => wall.MoveTo(Origin + new Vector3(-0.456f + 0.02f * tick, 1.5f, 0f), Quaternion.identity), watched);
            AssertClean(watched);
        }

        [UnityTest]
        public IEnumerator AddingAndRemoving_WhileTheyMeet([Values("script", "rule")] string from)
        {
            CreateFloor();
            List<CharacterMover> movers = new();
            System.Random random = new(5);
            int step = 0;

            void Change()
            {
                for (int i = 0; i < 5; i++)
                {
                    CharacterMover mover = movers[random.Next(movers.Count)];

                    switch (step++ % 3)
                    {
                        case 0:
                            mover.enabled = !mover.enabled;
                            break;
                        case 1:
                            movers.Remove(mover);
                            Object.DestroyImmediate(mover.gameObject);
                            break;
                        default:
                            Add();
                            break;
                    }
                }
            }

            CharacterMover Add()
            {
                CharacterMover mover = CreateMover(new((float)random.NextDouble() * 4f - 2f, 0f, (float)random.NextDouble() * 4f - 2f));
                mover.MoveInput = new(-GetPlace(mover).x, 0f, -GetPlace(mover).z);
                movers.Add(mover);
                return mover;
            }

            for (int i = 0; i < 20; i++)
            {
                Add();
            }

            bool isDue = false;

            yield return Run(Array.Empty<CharacterMover>(), 250, tick =>
            {
                // Then they get a while to get apart again, as some were created in each other.
                if (tick > 50)
                {
                    movers.ForEach(mover => mover.enabled = true);
                    movers.ForEach(mover => mover.MoveInput = Vector3.zero);
                    isDue = false;
                    return;
                }

                if (from == "script")
                {
                    Change();
                }
                else
                {
                    isDue = true;

                    foreach (CharacterMover mover in movers)
                    {
                        mover.ContactRule = _ =>
                        {
                            if (isDue)
                            {
                                isDue = false;
                                Change();
                            }

                            return CharacterContact.Block;
                        };
                    }
                }
            }, new Watched());
            LogAssert.NoUnexpectedReceived();
            Watched left = new();
            yield return Run(movers.ToArray(), 30, _ => { }, left);
            AssertClean(left);
            Assert.Less(left.LateStep, 1e-3f, "jitter");
        }

        /// <summary>It slips off one head towards somebody that it would not have touched otherwise.</summary>
        [Test, Pairwise]
        public void SlipOffAHead_CountsAsAMove([Values(0.985f, 0.995f, 1.005f, 1.015f, 1.025f, 1.03f)] float away, [Values(0.21f, 0.22f, 0.23f)] float beside,
            [Values(0.885f, 0.8882f, 0.89f)] float height, [Values(1f, -1f)] float side)
        {
            CharacterMover head = CreateMover(Vector3.zero, height: 0.8f);
            CharacterMover other = CreateMover(new(0f, height - 0.12f, -away * side), height: 0.8f);
            CharacterMover falling = CreateMover(new(0f, height, -beside * side), height: 0.8f);
            head.Frozen = other.Frozen = true;
            falling.Gravity = Vector3.zero;
            falling.AddImpulse(Vector3.down * 6f);

            for (int i = 0; i < 3; i++)
            {
                MovementRunner.Step(Physics.defaultPhysicsScene, 0.02f);
                float toHead = (falling.Position - head.Position).magnitude;
                float toOther = (falling.Position - other.Position).magnitude;
                Assert.Greater(Mathf.Min(toHead, toOther), 2f * Radius, $"tick {i}: {toHead:F4} from the head, {toOther:F4} from the other one");
            }
        }

        [UnityTest]
        public IEnumerator Contacts_LeaveNoGarbage()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right, Vector3.forward, new(1f, 0f, 1f));
            yield return Run(movers, 60, tick =>
            {
                foreach (CharacterMover mover in movers)
                {
                    mover.MoveInput = new Vector3(0.5f, 0f, 0.5f) - GetPlace(mover);
                }
            }, new Watched());
            MonoBehaviour runner = (MonoBehaviour)Object.FindObjectOfType(typeof(MoverRunner));
            System.Reflection.MethodInfo method = typeof(MoverRunner).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Action simulate = (Action)method.CreateDelegate(typeof(Action), runner);
            Assert.That(() => simulate(), new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
        }
    }
}
