using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Decks that pitch and roll, with walls and the like mounted on them. Seen from there, a character leans over.</summary>
    public class RollingDeckTests
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float WalkFrom = 0.2f;
        private const float PassingAngle = 10f;

        /// <summary>How deep the head may get into what it passes, also within a tick.</summary>
        private const float MaxGraze = 5e-4f;
        private static readonly string[] Kinds = { "beside a wall", "into a wall", "along a wall", "corridor", "rail", "step", "ramp", "bank", "gentle bank", "below a beam" };
        private static readonly Vector3 PostSize = new(0.2f, 3f, 0.2f);
        private readonly List<GameObject> created = new();
        private float oldDeltaTime;

        /// <summary>What is up, and whether the characters keep their feet to the deck instead.</summary>
        private Quaternion world;
        private bool isDeckUp;

        [DefaultExecutionOrder(100)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        /// <summary>One walker on a deck of its own.</summary>
        private sealed class Ride
        {
            public Vector3 Origin;
            public Vector3 Axis;
            public float Rate;
            public float Speed;
            public float MaxSlope = 50f;

            /// <summary>Of the post, as seen from the deck, or none.</summary>
            public Vector3? Post;
            public readonly List<(Vector3 Center, Vector3 Size, float Lean)> Boxes = new();

            /// <summary>It walks from here, as seen from the deck.</summary>
            public Vector3 Start;
            public Vector3 Way = Vector3.forward;
            public Func<float, float> Angle;
            public MovingPlatform Deck;
            public CharacterMover Mover;

            /// <summary>Center of the round bottom after each tick, as seen from the deck.</summary>
            public readonly List<Vector3> Path = new();

            /// <summary>How long the walk takes to the post. Shorter where the deck turns fast, so that it does not turn over before.</summary>
            public float Approach => Mathf.Min(0.25f + 0.5f / Speed, 45f / Mathf.Abs(Rate));

            public Quaternion GetTurn(float time)
            {
                if (Angle != null)
                {
                    return Quaternion.AngleAxis(Angle(time), Axis);
                }

                // It starts to turn when the walk begins, and has the same angle whenever the walk gets to the post. It stops before
                // it is too steep to stand on.
                return Quaternion.AngleAxis(Mathf.Clamp(PassingAngle * Mathf.Sign(Rate) + Rate * (Mathf.Max(time, WalkFrom) - WalkFrom - Approach), -40f, 40f), Axis);
            }
        }

        [SetUp]
        public void SetUp()
        {
            oldDeltaTime = Time.fixedDeltaTime;
            world = Quaternion.identity;
            isDeckUp = false;
            Time.timeScale = 10f;
        }

        [TearDown]
        public void TearDown()
        {
            Time.fixedDeltaTime = oldDeltaTime;
            Time.timeScale = 1f;
            DestroyAll();
        }

        private void DestroyAll()
        {
            created.ForEach(Object.DestroyImmediate);
            created.Clear();
        }

        private static void AddBox(Transform parent, Vector3 center, Vector3 size, float lean = 0f)
        {
            GameObject go = new("Box");
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(center, Quaternion.Euler(0f, 0f, lean));
            go.AddComponent<BoxCollider>().size = size;
        }

        private void Create(Ride ride)
        {
            GameObject deck = new("Deck");
            created.Add(deck);
            deck.transform.SetPositionAndRotation(ride.Origin, world * ride.GetTurn(0f));
            AddBox(deck.transform, Vector3.up * 0.5f, new(ride.Start.x < -5f ? 36f : 12f, 1f, 12f));

            if (ride.Post.HasValue)
            {
                AddBox(deck.transform, ride.Post.Value, PostSize);
            }

            foreach ((Vector3 center, Vector3 size, float lean) in ride.Boxes)
            {
                AddBox(deck.transform, center, size, lean);
            }

            ride.Deck = deck.AddComponent<MovingPlatform>();
            GameObject go = new("Mover");
            created.Add(go);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = Height;
            capsule.radius = Radius;
            capsule.center = new(0f, Height * 0.5f, 0f);
            go.SetActive(false);
            ride.Mover = go.AddComponent<CharacterMover>();
            JsonUtility.FromJsonOverwrite($"{{\"motorSettings\":{{\"MaxSlopeAngle\":{ride.MaxSlope}}}}}", ride.Mover);
            go.SetActive(true);
            Vector3 up = world * Vector3.up;
            ride.Mover.Teleport(ride.Origin + deck.transform.rotation * ride.Start + deck.transform.up * (1f + Radius + KinematicMotor.Skin) - up * Radius, up);
            ride.Mover.Gravity = up * -20f;
        }

        private IEnumerator Run(List<Ride> rides, float time, Action<Ride> watch = null)
        {
            rides.ForEach(Create);
            Physics.SyncTransforms();
            GameObject go = new("Driver");
            created.Add(go);
            Driver driver = go.AddComponent<Driver>();
            int count = 0;
            int walkFrom = Mathf.RoundToInt(WalkFrom / Time.fixedDeltaTime);
            driver.Tick = () =>
            {
                count++;

                foreach (Ride ride in rides)
                {
                    Quaternion turn = world * ride.GetTurn(count * Time.fixedDeltaTime);
                    ride.Deck.MoveTo(ride.Origin, turn);

                    if (isDeckUp)
                    {
                        ride.Mover.DesiredUp = turn * Vector3.up;
                        ride.Mover.Gravity = turn * Vector3.down * 20f;
                    }

                    if (count > walkFrom && ride.Speed > 0f)
                    {
                        ride.Mover.BeginPhase(TestPhase.Endless((isDeckUp ? turn : world) * ride.Way, ride.Speed, GravityMode.Apply, false));
                    }
                }
            };

            while (count * Time.fixedDeltaTime < time)
            {
                int before = count;
                yield return new WaitForFixedUpdate();

                if (count == before)
                {
                    continue;
                }

                foreach (Ride ride in rides)
                {
                    Vector3 low = ride.Mover.GetComponent<Rigidbody>().position + ride.Mover.Up * Radius - ride.Origin;
                    ride.Path.Add(Quaternion.Inverse(world * ride.GetTurn(count * Time.fixedDeltaTime)) * low);
                    Assert.IsTrue(ride.Mover.IsGrounded && !ride.Mover.LastResult.Crushed,
                        $"tick {count}, grounded {ride.Mover.IsGrounded}, axis {ride.Axis} at {ride.Rate} degrees per second, post {ride.Post}, at {ride.Path.Last():F3}");
                    watch?.Invoke(ride);
                }
            }

            DestroyAll();
            yield return null;
        }

        /// <summary>How near the walker gets to a post, also within a tick. Negative inside.</summary>
        private static float GetLeastGap(Ride ride, Vector3 post)
        {
            float least = float.PositiveInfinity;

            for (int tick = 1; tick < ride.Path.Count; tick++)
            {
                // The deck turns at an even speed within a tick, whatever it does from one to the next. The walk keeps its heading,
                // and so turns the other way as seen from the deck, as far as that turns about up. The feet stay on the deck.
                Quaternion before = ride.GetTurn(tick * Time.fixedDeltaTime);
                Quaternion after = ride.GetTurn((tick + 1) * Time.fixedDeltaTime);
                Vector3 upAtEnd = Quaternion.Inverse(after) * Vector3.up;

                for (int i = 0; i < 40; i++)
                {
                    float share = i / 40f;
                    Quaternion turn = Quaternion.Slerp(before, after, share);
                    (Quaternion.Inverse(turn) * after).ToAngleAxis(out float angle, out Vector3 axis);
                    Quaternion rest = Quaternion.AngleAxis(Mathf.DeltaAngle(0f, angle) * Vector3.Dot(axis, upAtEnd), upAtEnd);
                    Vector3 low = ride.Path[tick - 1] + rest * (ride.Path[tick] - ride.Path[tick - 1]) * share - post;

                    if (Mathf.Abs(low.z) < 1f)
                    {
                        Vector3 up = Quaternion.Inverse(turn) * Vector3.up;
                        least = Mathf.Min(least, GetDistance(low, up * (Height - 2f * Radius)) - Radius);
                    }
                }
            }

            return least;
        }

        /// <summary>From the post to a line. The distance has a single minimum along it.</summary>
        private static float GetDistance(Vector3 from, Vector3 way)
        {
            float At(float share)
            {
                Vector3 point = from + way * share;
                Vector3 outside = new(Mathf.Abs(point.x) - PostSize.x * 0.5f, Mathf.Abs(point.y) - PostSize.y * 0.5f, Mathf.Abs(point.z) - PostSize.z * 0.5f);
                return Vector3.Max(outside, Vector3.zero).magnitude + Mathf.Min(0f, Mathf.Max(outside.x, Mathf.Max(outside.y, outside.z)));
            }

            float low = 0f;
            float high = 1f;

            for (int i = 0; i < 18; i++)
            {
                float third = (high - low) / 3f;

                if (At(low + third) < At(high - third))
                {
                    high -= third;
                }
                else
                {
                    low += third;
                }
            }

            return At((low + high) * 0.5f);
        }

        [UnityTest]
        public IEnumerator Frozen_RidesLikeOneThatStands([Values] bool turnsAlong, [Values(0f, 1f)] float pitch)
        {
            isDeckUp = turnsAlong;
            List<Ride> rides = new();

            for (int i = 0; i < 2; i++)
            {
                // Up to 20 degrees per second.
                rides.Add(new Ride { Axis = new(pitch, 0f, 1f), Angle = time => 10f * Mathf.Sin(2f * time), Start = new(3f, 0f, 2f), Origin = new(0f, 0f, 40f * i) });
            }

            yield return Run(rides, 3f, ride =>
            {
                ride.Mover.Frozen = ride == rides[1];
                ride.Mover.MoveInput = ride.Mover.Frozen ? new(1f, 0f, 1f) : Vector3.zero;
                Assert.AreEqual(Vector3.zero, ride.Mover.Frozen && ride.Path.Count > 1 ? ride.Mover.Velocity : Vector3.zero);
            });

            Assert.Less(rides[0].Path.Zip(rides[1].Path, (a, b) => (a - b).magnitude).Max(), 2e-3f);
        }

        /// <summary>
        /// The head of the walker gets to the side while it passes a post, by up to 5 cm per tick. It must not be stopped by a post
        /// that it misses, nor get through one that it does not miss.
        /// </summary>
        [UnityTest]
        public IEnumerator WalksPastAPost([Values(30, 50, 60)] int hertz, [Values(2f, 6f)] float speed)
        {
            Time.fixedDeltaTime = 1f / hertz;
            List<Ride> free = new();

            foreach (Vector3 axis in new[] { Vector3.forward, new Vector3(0.3f, 0.3f, 0.9f).normalized, new Vector3(0.9f, 0f, 0.4f).normalized, Vector3.up })
            {
                foreach (float rate in new[] { -240f, -90f, -30f, 10f, 30f, 60f, 90f, 120f, 240f })
                {
                    free.Add(new Ride { Axis = axis, Rate = rate, Speed = speed, Origin = new(0f, 0f, 20f * (free.Count - 9)) });
                }
            }

            yield return Run(free, 0.8f);
            List<Ride> rides = new();
            List<(Ride Free, float Aside)> compared = new();

            foreach (Ride ride in free)
            {
                foreach (float along in new[] { 0f, 0.4f / hertz * speed })
                {
                    float near = 0.2f;
                    float far = 1.2f;
                    Vector3 GetPost(float aside) => new(aside, 2f, speed * ride.Approach + along);

                    for (int i = 0; i < 20; i++)
                    {
                        float middle = (near + far) * 0.5f;
                        (near, far) = GetLeastGap(ride, GetPost(middle)) > KinematicMotor.Skin ? (near, middle) : (middle, far);
                    }

                    // From one that is just missed to one that the head would go far into.
                    foreach (float aside in new[] { 1e-3f, -7e-3f, -0.01f, -0.015f, -0.03f, -0.06f })
                    {
                        rides.Add(new Ride { Axis = ride.Axis, Rate = ride.Rate, Speed = speed, Post = GetPost(far + aside), Origin = new(20f * (rides.Count / 14 - 6), 0f, 20f * (rides.Count % 14 - 7)) });
                        compared.Add((ride, aside));
                    }
                }
            }

            // The same without the post, where each one is: far from the origin, the walk drifts a little.
            List<Ride> alone = rides.Select(ride => new Ride { Axis = ride.Axis, Rate = ride.Rate, Speed = speed, Origin = ride.Origin }).ToList();
            yield return Run(alone, 0.8f);
            yield return Run(rides, 0.8f);
            List<string> wrong = new();
            float deepest = 0f;

            for (int i = 0; i < rides.Count; i++)
            {
                (Ride before, float aside) = compared[i];
                float led = rides[i].Path.Zip(alone[i].Path, (a, b) => (a - b).magnitude).Max();
                float gap = GetLeastGap(rides[i], rides[i].Post.Value);
                deepest = Mathf.Min(deepest, gap);

                if (aside > 0f ? led > 1e-3f : gap < -MaxGraze)
                {
                    wrong.Add($"axis {before.Axis} at {before.Rate} degrees per second, post {aside * 1000f} mm aside: led {led * 1000f:F1} mm away, gap {gap * 1000f:F1} mm");
                }
            }

            TestContext.WriteLine($"deepest {deepest * 1000f:F2} mm, {wrong.Count} of {rides.Count} wrong");
            Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(40)));
        }

        /// <summary>
        /// The deck takes the rider aside while that slides along a wall on it, past a post of the world. Only the way of both
        /// together leads into the post. That the deck pitches a little makes no difference.
        /// </summary>
        [UnityTest]
        public IEnumerator MeetsAPostOfTheWorld_WhileItSlidesAlongAWall([Values(-1f, 1f)] float pitch)
        {
            Vector3[] reached = new Vector3[2];

            for (int run = 0; run < 2; run++)
            {
                GameObject deck = new("Deck");
                created.Add(deck);
                AddBox(deck.transform, Vector3.down * (Radius + KinematicMotor.Skin + 0.5f), new(20f, 1f, 20f));
                AddBox(deck.transform, new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 3f, 20f));
                MovingPlatform platform = deck.AddComponent<MovingPlatform>();
                GameObject post = new("Post");
                created.Add(post);
                AddBox(post.transform, new(-0.11f, 1.2f, 0.587f), new(0.2f, 3f, 0.2f));
                GameObject go = new("Mover");
                created.Add(go);
                go.transform.position = Vector3.down * Radius;
                CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
                capsule.height = Height;
                capsule.radius = Radius;
                capsule.center = new(0f, Height * 0.5f, 0f);
                CharacterMover mover = go.AddComponent<CharacterMover>();
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(mover.IsGrounded, "setup");

                Vector3 walk = new(0.2f, 0f, 0.4f);
                platform.MoveTo(Vector3.right * 0.4f, Quaternion.Euler(run * pitch, 0f, 0f));
                mover.BeginPhase(TestPhase.Endless(walk.normalized, walk.magnitude / Time.fixedDeltaTime, GravityMode.Apply, false));
                yield return new WaitForFixedUpdate();
                reached[run] = mover.GetComponent<Rigidbody>().position;
                DestroyAll();
                yield return null;
            }

            Assert.Less(reached[0].z, 0.35f, "setup: the post is in the way");
            TestAssert.AreEqual(reached[0], reached[1], "place", 0.01f);
        }

        public sealed class Corner
        {
            public string Name;
            public Vector3 Axis = Vector3.forward;
            public Vector3 Walk = new(0.4f, 0f, 0.6f);
            public float From;
            public float To;
            public float Wall = 0.155f;
            public Vector3 Carry = Vector3.left * 0.4f;
            public Vector3 Post = new(0.38f, 1.2f, 0.26f);
            public Vector3 Size = new(0.02f, 3f, 0.02f);
            public float PostYaw;

            /// <summary>In a single step, sliding past the post costs more of the way. Most where it is caught between the post and the wall.</summary>
            public float Tolerance = 0.07f;
            public bool IsInTheWay = true;
            public override string ToString() => Name;
        }

        private static readonly Corner[] Corners =
        {
            new() { Name = "before the wall" },
            new() { Name = "before the wall, rolling away", To = -1f },
            new() { Name = "before the wall, rolling to it", To = 1f },
            new() { Name = "beside a wall that gets upright", From = 7.5f, Wall = 0.16f, Carry = Vector3.right * 0.4f, Post = new(-0.026f, 1.2f, 0.51f), Tolerance = 0.3f },
            new() { Name = "where only the end of the carry leads", Wall = 0.205f, Carry = Vector3.back * 0.4f, Post = new(0.59f, 1.2f, -0.1f), Tolerance = 2e-3f, IsInTheWay = false },

            // At 60 degrees per second and 3.6 m/s.
            new()
            {
                Name = "where only the skin of the end of the carry leads", Axis = Vector3.right, From = 1.2f, Wall = 0.025f,
                Carry = Vector3.right * 0.04f, Walk = new(0.04f, 0f, 0.06f), Post = new(0.42447f, 1.2f, -0.15224f), Size = new(0.01f, 3f, 0.1f),
                PostYaw = 26.565f, Tolerance = 5e-4f, IsInTheWay = false,
            },
        };

        /// <summary>The post stands beside the corner between the way to the wall and the way along it. Compared with one in small steps.</summary>
        [UnityTest]
        public IEnumerator PassesAPostOfTheWorld_WhereAWallTurnsItAside([ValueSource(nameof(Corners))] Corner corner)
        {
            const int Finer = 20;
            Vector3[] reached = new Vector3[2];

            for (int run = 0; run < 2; run++)
            {
                int count = run == 0 ? 1 : Finer;
                Time.fixedDeltaTime = 0.02f / count;
                GameObject deck = new("Deck");
                created.Add(deck);
                deck.transform.rotation = Quaternion.AngleAxis(corner.From, corner.Axis);
                AddBox(deck.transform, Vector3.down * (Radius + KinematicMotor.Skin + 0.5f), new(20f, 1f, 20f));
                AddBox(deck.transform, new(Radius + corner.Wall + 0.5f, 1f, 0f), new(1f, 3f, 20f));
                MovingPlatform platform = deck.AddComponent<MovingPlatform>();
                GameObject post = new("Post");
                created.Add(post);
                post.transform.SetPositionAndRotation(corner.Post, Quaternion.Euler(0f, corner.PostYaw, 0f));
                AddBox(post.transform, Vector3.zero, corner.Size);
                GameObject go = new("Mover");
                created.Add(go);
                go.transform.position = Vector3.down * Radius;
                CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
                capsule.height = Height;
                capsule.radius = Radius;
                capsule.center = new(0f, Height * 0.5f, 0f);
                CharacterMover mover = go.AddComponent<CharacterMover>();
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(mover.IsGrounded, "setup");

                Vector3 walk = corner.Walk;
                mover.BeginPhase(TestPhase.Endless(walk.normalized, walk.magnitude / 0.02f, GravityMode.Apply, false));

                for (int i = 1; i <= count; i++)
                {
                    platform.MoveTo(corner.Carry * i / count, Quaternion.AngleAxis(Mathf.Lerp(corner.From, corner.To, (float)i / count), corner.Axis));
                    yield return new WaitForFixedUpdate();
                }

                reached[run] = mover.GetComponent<Rigidbody>().position;
                DestroyAll();
                yield return null;
            }

            Assert.AreEqual(corner.IsInTheWay, reached[1].z < corner.Carry.z + corner.Walk.z - 5e-3f, "setup: the post is in the way");
            Assert.Less(reached[0].z, reached[1].z + 2e-3f, "past the post");

            // Beside a wall that turns, small steps may wear away as much of its skin as one of them is long.
            reached[1].x = Mathf.Clamp(reached[0].x, reached[1].x - Mathf.Abs(corner.Walk.x) / Finer, reached[1].x);
            TestAssert.AreEqual(reached[1], reached[0], "place", corner.Tolerance);
        }

        /// <summary>
        /// The head gets away from the wall meanwhile, or towards it. Compared with one in small steps. A wall that is only as high as
        /// the head does not stop the walk while the head gets away from it faster: the head rests against it first.
        /// </summary>
        [UnityTest]
        public IEnumerator WalksIntoAWall_WhileTheDeckTurns([Values(50, 60)] int hertz, [Values(1f, 4f)] float speed, [Values] bool isHeadHigh)
        {
            const int Finer = 12;
            List<Ride>[] runs = { new(), new() };
            float hold = isHeadHigh ? 0.3f / speed : 0f;

            for (int run = 0; run < 2; run++)
            {
                Time.fixedDeltaTime = 1f / (run == 0 ? hertz : Finer * hertz);

                foreach (float rate in new[] { -90f, -60f, -30f, 30f, 60f, 90f })
                {
                    foreach (float ahead in new[] { 0.1f, 0.13f, 0.16f })
                    {
                        Ride ride = new()
                        {
                            Axis = Vector3.forward, Rate = rate, Speed = speed, Way = Vector3.right, Origin = new(0f, 0f, 20f * (runs[run].Count - 9)),
                            Angle = time => Mathf.Clamp(-Mathf.Sign(rate) * 10f + rate * Mathf.Max(0f, time - WalkFrom - hold), -10f, 10f),
                        };
                        ride.Boxes.Add((new(Radius + 0.2f + ahead + 0.5f, isHeadHigh ? 3.6f : 2.5f, 0f), new(1f, 3f, 8f), 0f));
                        runs[run].Add(ride);
                    }
                }

                yield return Run(runs[run], WalkFrom + 0.5f + hold);
            }

            float worst = 0f;
            float nearest = float.PositiveInfinity;
            Assert.Greater(runs[1][0].Path.Count, 33 * Finer, "setup");

            for (int i = 0; i < runs[0].Count; i++)
            {
                for (int tick = 0; (tick + 1) * Finer <= runs[1][i].Path.Count; tick++)
                {
                    Vector3 off = runs[0][i].Path[tick] - runs[1][i].Path[(tick + 1) * Finer - 1];
                    worst = Mathf.Max(worst, isHeadHigh ? Mathf.Max(Mathf.Abs(off.x), Mathf.Abs(off.y)) : off.magnitude);

                    Vector3 up = Quaternion.Inverse(runs[0][i].GetTurn((tick + 1f) / hertz)) * Vector3.up;
                    nearest = Mathf.Min(nearest, runs[0][i].Path[tick].y - 1f - Radius, GetGap(runs[0][i].Path[tick], (Height - 2f * Radius) * up, new(runs[0][i].Boxes[0].Center, runs[0][i].Boxes[0].Size)));
                }
            }

            // At the wall, how much of its skin is used up differs, and below a wall that comes down on the head, also of the floor's.
            Assert.Less(worst, KinematicMotor.Skin);
            Assert.Greater(nearest, 0f);
        }

        /// <summary>Between a box and a capsule, from the center of its lower end to the upper one.</summary>
        private static float GetGap(Vector3 low, Vector3 spine, Bounds box)
        {
            float from = 0f;
            float to = 1f;

            // Along the spine, the distance to a box first falls and then rises.
            for (int i = 0; i < 40; i++)
            {
                float third = (to - from) / 3f;

                if (box.SqrDistance(low + spine * (from + third)) < box.SqrDistance(low + spine * (to - third)))
                {
                    to -= third;
                }
                else
                {
                    from += third;
                }
            }

            return Mathf.Sqrt(box.SqrDistance(low + spine * from)) - Radius;
        }

        /// <summary>It sways to and fro, by 15 degrees to either side.</summary>
        [UnityTest]
        public IEnumerator WhatIsMounted_IsMetAsOnAFloor([Values(30, 50, 60, 120)] int hertz, [ValueSource(nameof(Kinds))] string kind)
        {
            return MeetMounted(hertz, kind);
        }

        [UnityTest]
        public IEnumerator WhatIsMounted_IsMet_WithAnotherUp([ValueSource(nameof(Kinds))] string kind)
        {
            world = Quaternion.Euler(0f, 0f, 90f);
            return MeetMounted(60, kind);
        }

        /// <summary>As on a ship with a gravity of its own.</summary>
        [UnityTest]
        public IEnumerator WhatIsMounted_IsMet_WithTheFeetToTheDeck([ValueSource(nameof(Kinds))] string kind)
        {
            isDeckUp = true;
            return MeetMounted(60, kind);
        }

        private IEnumerator MeetMounted(int hertz, string kind)
        {
            Time.fixedDeltaTime = 1f / hertz;
            List<Ride> rides = new();

            foreach (Vector3 axis in new[] { Vector3.forward, Vector3.right, new Vector3(0.6f, 0.5f, 0.6f).normalized })
            {
                foreach (float rate in new[] { 10f, 30f, 60f, 90f })
                {
                    // Near the axis, or so far that the deck goes up and down there by 10 cm, or by 40 cm per tick.
                    foreach (float from in new[] { 0f, -3.5f, -14f })
                    {
                        Ride ride = new()
                        {
                            Axis = axis,
                            Rate = rate,
                            MaxSlope = kind == "gentle bank" ? 20f : 50f,
                            Speed = kind == "beside a wall" ? 0f : 2f,
                            Start = new(from, 0f, kind == "along a wall" || kind == "corridor" ? -2f : 0f),
                            Angle = time => 15f * Mathf.Sin(Mathf.Max(0f, time - WalkFrom) * rate / 15f),
                            Way = kind switch { "along a wall" => new Vector3(0.6f, 0f, 0.8f), "corridor" => Vector3.forward, _ => Vector3.right },
                            Origin = new(50f * (rides.Count / 6 - 3), 0f, 20f * (rides.Count % 6 - 3)),
                        };
                        (Vector3, Vector3, float)[] boxes = kind switch
                        {
                            "beside a wall" => new[] { (new Vector3(Radius + 0.006f + 0.5f, 2.5f, 0f), new Vector3(1f, 3f, 8f), 0f) },
                            "corridor" => new[] { (new Vector3(1.1f, 2.5f, 0f), new Vector3(1f, 3f, 12f), 0f), (new Vector3(-1.1f, 2.5f, 0f), new Vector3(1f, 3f, 12f), 0f) },
                            "rail" => new[] { (new Vector3(1.5f, 2f, 0f), new Vector3(0.1f, 0.1f, 8f), 0f) },
                            "step" => new[] { (new Vector3(3f, 1.1f, 0f), new Vector3(3f, 0.25f, 8f), 0f) },
                            "ramp" => new[] { (new Vector3(3f, 1f, 0f), new Vector3(4f, 0.2f, 8f), 10f) },
                            // Always too steep to walk on, however the deck leans.
                            "bank" => new[] { (new Vector3(2.2f, 1f, 0f), new Vector3(3f, 0.2f, 8f), 70f) },
                            "gentle bank" => new[] { (new Vector3(2.2f, 1f, 0f), new Vector3(3f, 0.2f, 8f), 36f) },
                            "below a beam" => new[] { (new Vector3(1.5f, 3.2f, 0f), new Vector3(0.3f, 0.3f, 8f), 0f) },
                            _ => new[] { (new Vector3(1.9f, 2.5f, 0f), new Vector3(1f, 3f, 12f), 0f) },
                        };

                        foreach ((Vector3 center, Vector3 size, float lean) in boxes)
                        {
                            ride.Boxes.Add((center + Vector3.right * from, size, lean));
                        }

                        rides.Add(ride);
                    }
                }
            }

            float deepest = 0f;
            yield return Run(rides, kind is "beside a wall" or "along a wall" or "corridor" ? 2f : 1.4f, ride =>
            {
                CapsuleCollider capsule = ride.Mover.GetComponent<CapsuleCollider>();
                Rigidbody body = ride.Mover.GetComponent<Rigidbody>();

                foreach (Collider solid in ride.Deck.GetComponentsInChildren<Collider>())
                {
                    if (Physics.ComputePenetration(capsule, body.position, body.rotation, solid, solid.transform.position, solid.transform.rotation, out _, out float depth))
                    {
                        deepest = Mathf.Max(deepest, depth);
                    }
                }
            });
            Assert.Less(deepest, 5e-4f, "overlap");

            foreach (Ride ride in rides)
            {
                Vector3 went = ride.Path.Last() - ride.Start;
                string which = $"axis {ride.Axis}, from {ride.Start.x}, went {went:F3}";

                switch (kind)
                {
                    case "beside a wall":
                        Assert.Less(Mathf.Abs(went.x) + Mathf.Abs(went.z), 0.01f + Mathf.Abs(Height * Mathf.Sin(15f * Mathf.Deg2Rad)), which);
                        break;
                    case "along a wall":
                    case "corridor":
                        Assert.Greater(went.z, 2f, which);
                        break;
                    case "step":
                        Assert.That(went.y, Is.InRange(1.6f, 1.66f), which);
                        Assert.Greater(went.x, 1.5f, which);
                        break;
                    case "bank":
                    case "gentle bank":
                        Assert.That(went.x, Is.InRange(1.6f, 1.95f), which);
                        break;
                    case "ramp":
                    case "below a beam":
                        Assert.Greater(went.x, 1.9f, which);
                        break;
                    default:
                        // Below the rail it gets farther while it leans away from that.
                        Assert.Less(went.x, kind == "rail" ? 1.25f : 1.15f, which);
                        break;
                }
            }
        }
    }
}
