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

        private CharacterMover CreateMover(Vector3 at, int collisionMask = ~0)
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
            JsonUtility.FromJsonOverwrite($"{{\"motorSettings\":{{\"collisionMask\":{{\"m_Bits\":{collisionMask}}}}}}}", mover);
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
                mover.BeginPhase(new VelocityPhase(direction, speed, GravityMode.Apply, false));
            }
            else
            {
                mover.SprintInput = speed > 4f;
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
                    Assert.Less(mover.Velocity.magnitude, 1e-3f, "carry became velocity");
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
                movers[2].BeginPhase(new VelocityPhase(Vector3.right, 1f, GravityMode.Apply, false));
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
            yield return Run(movers, 10, tick => movers[0].BeginPhase(new VelocityPhase(Vector3.right, 10f, GravityMode.Apply, false)), new Watched());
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
        public IEnumerator Crowd_AtADoor_IsTheSameInEitherOrder([Values(4f, 7f)] float speed, [Values(0, 1, 4)] int pushers)
        {
            for (int run = 0; run < 2; run++)
            {
                CreateFloor();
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
                yield return Run(movers, 500, tick =>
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

        /// <summary>Whether one is stuck depends on how it stood at first. And no crowd stirs up another one far away.</summary>
        [UnityTest]
        public IEnumerator Crowds_ThatPush_ComeToRest([Values(4f, 7f)] float speed)
        {
            const float Apart = 22f;
            CreateFloor();
            System.Random random = new(1);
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
            yield return Run(movers, 650, tick =>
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
            Assert.LessOrEqual(watched.Shakes, 5, "jitter");
        }

        [UnityTest]
        public IEnumerator Rule_TeleportsTheOneThatAsks()
        {
            CreateFloor();
            CharacterMover[] movers = CreateMovers(false, Vector3.zero, Vector3.right * 0.81f);
            Vector3 target = Vector3.left * 10f;
            movers[0].ContactRule = _ =>
            {
                movers[0].Teleport(Origin + target);
                return CharacterContact.Block;
            };
            yield return Run(movers, 1, _ => Walk(movers[0], Vector3.right, 18f), new Watched());
            TestAssert.AreEqual(target, GetPlace(movers[0]), "target", 1e-3f);
            Assert.Less(movers[0].Velocity.magnitude, 1e-3f);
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
                    movers[0].BeginPhase(new VelocityPhase(Vector3.right, 18f, GravityMode.Ignore, true));
                }

                wasBlocked |= movers[0].LastResult.IntentBlocked;
            }, new Watched());
            Assert.IsNull(movers[0].ActivePhase);
            Assert.IsTrue(wasBlocked);
            Assert.AreEqual(2f - 2f * Radius, GetPlace(movers[0]).x, 3e-3f);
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
