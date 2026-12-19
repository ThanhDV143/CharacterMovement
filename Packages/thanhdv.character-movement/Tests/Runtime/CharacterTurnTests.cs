using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Characters whose heads point to different sides.</summary>
    public class CharacterTurnTests
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private static readonly Vector3 Origin = new(300f, 0f, -300f);
        private readonly List<GameObject> created = new();

        [DefaultExecutionOrder(100)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        [SetUp]
        public void SetUp()
        {
            Time.timeScale = 10f;
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureFramerate = 0;
            Time.timeScale = 1f;
            DestroyAll();
        }

        private void DestroyAll()
        {
            created.ForEach(Object.DestroyImmediate);
            created.Clear();
        }

        private GameObject CreateBox(Vector3 center, Vector3 size, float lean = 0f)
        {
            GameObject go = new("Box");
            created.Add(go);
            go.transform.SetPositionAndRotation(Origin + center, Quaternion.Euler(0f, 0f, lean));
            go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        /// <param name="at">Its feet, without the skin.</param>
        private CharacterMover CreateMover(Vector3 at, float lean = 0f, int collisionMask = ~0)
        {
            GameObject go = new("Mover");
            created.Add(go);
            go.SetActive(false);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = Height;
            capsule.radius = Radius;
            capsule.center = new(0f, Height * 0.5f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            JsonUtility.FromJsonOverwrite($"{{\"motorSettings\":{{\"CollisionMask\":{{\"m_Bits\":{collisionMask}}}}}}}", mover);
            go.SetActive(true);
            Vector3 up = Lean(lean);
            mover.Teleport(Origin + at + up * KinematicMotor.Skin, up);
            mover.Gravity = up * -20f;
            Physics.SyncTransforms();
            return mover;
        }

        private static Vector3 Lean(float degrees) => Quaternion.Euler(0f, 0f, degrees) * Vector3.up;

        private static Vector3 GetFeet(CharacterMover mover) => mover.GetComponent<Rigidbody>().position - Origin;

        private IEnumerator Run(int ticks, Action<int> tick, Action after = null)
        {
            GameObject go = new("Driver");
            created.Add(go);
            Driver driver = go.AddComponent<Driver>();
            int count = 0;
            driver.Tick = () => tick(++count);

            while (count < ticks)
            {
                int before = count;
                yield return new WaitForFixedUpdate();

                if (count > before)
                {
                    after?.Invoke();
                }
            }

            driver.Tick = null;
        }

        /// <summary>From where the colliders are, not from what the library thinks.</summary>
        private static float GetOverlap(CharacterMover a, CharacterMover b)
        {
            float least = float.PositiveInfinity;
            Vector3 upA = a.GetComponent<Rigidbody>().rotation * Vector3.up;
            Vector3 upB = b.GetComponent<Rigidbody>().rotation * Vector3.up;
            Vector3 low = GetFeet(b) + upB * Radius;

            for (float at = Radius; at < Height - Radius + 1e-4f; at += 0.005f)
            {
                Vector3 point = GetFeet(a) + upA * at - low;
                least = Mathf.Min(least, (point - upB * Mathf.Clamp(Vector3.Dot(point, upB), 0f, Height - 2f * Radius)).magnitude);
            }

            return 2f * Radius - least;
        }

        [Test]
        public void Spines_AreAsFarApartAsTheyLook()
        {
            Random random = new(3);
            Vector3 Next(float size) => new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f) * size;

            for (int run = 0; run < 2000; run++)
            {
                Vector3 halfA = run % 10 == 1 ? Vector3.zero : Next(2f);
                Vector3 halfB = (run % 10) switch { 2 => Vector3.zero, 3 => halfA * 0.7f, 4 => halfA * -1.2f, 5 => halfA + Next(1e-3f), _ => Next(2f) };
                Vector3 apart = Next(run % 3 == 0 ? 0.5f : 3f);
                float least = float.PositiveInfinity;

                for (int i = -500; i <= 500; i++)
                {
                    Vector3 point = apart + halfA * (i / 500f);
                    float along = halfB == Vector3.zero ? 0f : Mathf.Clamp(Vector3.Dot(point, halfB) / halfB.sqrMagnitude, -1f, 1f);
                    least = Mathf.Min(least, (point - halfB * along).magnitude);
                }

                Assert.AreEqual(least, Spines.GetOffset(apart, halfA, halfB).magnitude, 2e-3f, $"run {run}");
                Assert.LessOrEqual(Spines.GetOffset(apart, halfA, halfB).magnitude, least + 2e-4f, $"run {run}");
            }
        }

        [Test]
        public void ShortestTurn_IsExact([Values(0f, 0.001f, 0.02f, 0.07f, 1f, 90f, 170f, 179.9f, 179.999f, 180f)] float degrees)
        {
            foreach (Vector3 from in new[] { Vector3.up, Vector3.right, Vector3.back, new Vector3(0.6f, 0f, 0.8f), new Vector3(1f, -2f, 3f).normalized })
            {
                double angle = degrees * Math.PI / 180d;
                Vector3 to = (from * (float)Math.Cos(angle) + Spines.GetSideways(from, from) * (float)Math.Sin(angle)).normalized;
                TestAssert.AreEqual(to, Spines.GetTurn(from, to) * from, $"from {from}", 2e-6f);
            }
        }

        [UnityTest]
        public IEnumerator BodyAndCollider_AreWhereTheMotorIs([Values(3f, 40f, 180f)] float perTick, [Values] bool isOnTheGround)
        {
            if (isOnTheGround)
            {
                CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
            }

            GameObject go = new("Mover");
            created.Add(go);
            go.transform.SetPositionAndRotation(Origin + Vector3.up * 0.5f, Quaternion.Euler(0f, 70f, 0f));
            go.transform.localScale = new(1.2f, 0.8f, 1.1f);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 2.2f;
            capsule.radius = 0.35f;
            capsule.center = new(0.12f, 0.3f, 0.08f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            mover.MoveInput = Vector3.right;
            int turned = 0;

            yield return Run(80, tick =>
            {
                mover.Gravity = isOnTheGround ? Vector3.down * 20f : Vector3.zero;
                mover.DesiredUp = Quaternion.AngleAxis(perTick, new Vector3(0.3f, 0.1f, isOnTheGround ? 0f : 1f)) * mover.Up;
            }, () =>
            {
                turned += mover.LastTurn == TurnResult.Turned ? 1 : 0;
                TestAssert.AreEqual(mover.Motor.Position, go.transform.TransformPoint(capsule.center), "center", 1e-3f);
                Assert.Less(Vector3.Distance(mover.Up, go.transform.up), 1.7e-4f, "up");
            });

            Assert.Greater(turned, 1);
        }

        /// <summary>Round a corner of a cube and back there is nothing left of the turn.</summary>
        [UnityTest]
        public IEnumerator ThereAndBack_FacesTheSameWay()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            mover.transform.rotation = Quaternion.Euler(0f, 37f, 0f);
            mover.Teleport(Origin);
            mover.Gravity = Vector3.zero;
            yield return Run(120, tick => mover.DesiredUp = Lean(tick < 60 ? tick * 3f : 360f - tick * 3f));
            yield return Run(1, tick => mover.DesiredUp = Vector3.up);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 37f, 0f), mover.GetComponent<Rigidbody>().rotation), 0.1f);
        }

        /// <summary>A whole number of frames does not fit into a tick, as on most screens.</summary>
        [UnityTest]
        public IEnumerator Turn_IsDrawnSmoothly([Values(90f, 360f)] float speed)
        {
            CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
            CharacterMover mover = CreateMover(Vector3.zero);
            yield return Run(5, _ => { });
            Time.timeScale = 1f;
            Time.captureFramerate = 144;

            // Ticks that are left over from before would come all at once.
            for (int i = 0; i < 10; i++)
            {
                yield return null;
            }

            GameObject go = new("Driver");
            created.Add(go);
            float angle = 0f;
            go.AddComponent<Driver>().Tick = () =>
            {
                angle = Mathf.Min(angle + speed * Time.fixedDeltaTime, 45f);
                mover.DesiredUp = Lean(angle);
            };

            yield return null;
            yield return null;
            Vector3 low = mover.transform.position + mover.transform.up * Radius;
            float last = Vector3.Angle(Vector3.up, mover.transform.up);

            while (last < 44.9f)
            {
                yield return null;
                float now = Vector3.Angle(Vector3.up, mover.transform.up);
                Assert.That(now - last, Is.InRange(last < 1e-2f || now > 45f - 0.02f * speed ? -1e-2f : 0.7f * speed / 144f, 1.3f * speed / 144f), $"at {last} degrees");
                TestAssert.AreEqual(low, mover.transform.position + mover.transform.up * Radius, "center of the round bottom", 3e-3f);
                last = now;
            }
        }

        [UnityTest]
        public IEnumerator Teleport_TurnsAtOnce()
        {
            CreateBox(Vector3.right * 0.5f, new(1f, 20f, 20f));
            CharacterMover mover = CreateMover(Vector3.left * 8f);
            yield return Run(2, _ => { });
            mover.Teleport(Origin + Vector3.left * KinematicMotor.Skin, Vector3.left);
            mover.Gravity = Vector3.right * 20f;
            yield return null;
            TestAssert.AreEqual(Vector3.left, mover.transform.up, "drawn", 1e-3f);
            yield return Run(3, _ => { });
            TestAssert.AreEqual(Vector3.left, mover.DesiredUp, "wanted", 1e-3f);
            Assert.AreEqual(TurnResult.Unchanged, mover.LastTurn);
            Assert.IsTrue(mover.IsGrounded);

            // Without one it keeps the old one.
            mover.Teleport(Origin + new Vector3(-KinematicMotor.Skin, 3f, 0f));
            yield return Run(3, _ => { });
            TestAssert.AreEqual(Vector3.left, mover.Up, "up", 1e-3f);
            Assert.IsTrue(mover.IsGrounded);
        }

        [UnityTest]
        public IEnumerator TurnedWhileDisabled_StandsUprightAgain()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            mover.enabled = false;
            mover.transform.rotation = Quaternion.Euler(0f, 20f, 50f);
            mover.enabled = true;
            yield return null;
            TestAssert.AreEqual(Vector3.up, mover.transform.up, "up", 1e-3f);
        }

        /// <summary>The other one stands on a slope, on a wall, or on the ceiling.</summary>
        [UnityTest]
        public IEnumerator WalksIntoOneWithAnotherUp(
            [Values(0f, 45f, 90f, 180f)] float lean,
            [Values(CharacterContact.Block, CharacterContact.Push, CharacterContact.Pass)] CharacterContact rule,
            [Values(0f, 0.3f)] float aside,
            [Values] bool doBothWalk)
        {
            Vector3[] firstEnds = null;

            for (int order = 0; order < 2; order++)
            {
                CreateBox(Vector3.down * 0.5f, new(60f, 1f, 60f));
                Vector3 up = Lean(lean);
                Vector3 place = lean switch { 45f => new(3f, 1f, 0f), 90f => new(3f, 1.4f, 0f), 180f => new(1.5f, 3f, 0f), _ => Vector3.right };

                if (lean > 0f)
                {
                    // Its own ground ends above the head of the one on the floor.
                    CreateBox(place - up * 0.5f + (lean == 45f ? new Vector3(1.5f, 1.5f) : lean == 90f ? Vector3.up * 4.5f : Vector3.zero), new(10f, 1f, 10f), lean);
                }

                CharacterMover[] movers = new CharacterMover[2];
                movers[order] = order == 0 ? CreateMover(new(-1f, 0f, aside)) : CreateMover(place, lean);
                movers[1 - order] = order == 0 ? CreateMover(place, lean) : CreateMover(new(-1f, 0f, aside));
                movers[0].ContactRule = _ => rule;
                float overlap = 0f;

                yield return Run(60, tick =>
                {
                    movers[0].MoveInput = Vector3.right;
                    movers[1].MoveInput = doBothWalk ? Vector3.Cross(up, Vector3.back) : Vector3.zero;
                }, () => overlap = Mathf.Max(overlap, GetOverlap(movers[0], movers[1])));

                Vector3[] ends = movers.Select(GetFeet).ToArray();

                if (rule == CharacterContact.Pass)
                {
                    Assert.Greater(ends[0].x, lean is 45f or 90f ? 1.5f : 3.5f);
                }
                else
                {
                    Assert.Less(overlap, 1e-3f, "overlap");
                }

                Assert.IsTrue(movers[0].IsGrounded, "on the floor");

                for (int i = 0; firstEnds != null && i < 2; i++)
                {
                    TestAssert.AreEqual(firstEnds[i], ends[i], $"end of {i} in the other order", 1e-3f);
                }

                firstEnds = ends;
                DestroyAll();
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator DoesNotTurnIntoAnother([Values(CharacterContact.Block, CharacterContact.Push, CharacterContact.Pass)] CharacterContact rule, [Values] bool isFirst)
        {
            CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
            CharacterMover other = isFirst ? null : CreateMover(Vector3.right * 1.2f);
            CharacterMover mover = CreateMover(Vector3.zero);
            other ??= CreateMover(Vector3.right * 1.2f);
            mover.ContactRule = _ => rule;
            float overlap = 0f;
            void Watch() => overlap = Mathf.Max(overlap, GetOverlap(mover, other));

            yield return Run(5, _ => mover.DesiredUp = Lean(-90f), Watch);
            Assert.AreEqual(rule == CharacterContact.Pass ? -90f : 0f, -Vector3.Angle(Vector3.up, mover.Up), 0.01f);
            Assert.AreEqual(rule == CharacterContact.Pass ? TurnResult.Unchanged : TurnResult.Blocked, mover.LastTurn);
            Assert.IsFalse(mover.LastResult.Crushed);

            if (rule != CharacterContact.Pass)
            {
                yield return Run(40, _ => other.MoveInput = Vector3.right, Watch);
                Assert.AreEqual(90f, Vector3.Angle(Vector3.up, mover.Up), 0.01f, "once there is room");
                Assert.Less(overlap, 1e-3f);
            }
        }

        /// <summary>There is room for either of them, but not for both.</summary>
        [UnityTest]
        public IEnumerator TwoThatTurnToEachOther_DoNotMeet([Values(5f, 30f, 90f)] float perTick)
        {
            float[] firstAngles = null;

            for (int order = 0; order < 2; order++)
            {
                CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
                CharacterMover[] movers = new CharacterMover[2];
                movers[order] = CreateMover(Vector3.right * 1.5f * order);
                movers[1 - order] = CreateMover(Vector3.right * 1.5f * (1 - order));
                float overlap = 0f;
                yield return Run(40, _ =>
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Vector3 target = Lean(i == 0 ? -90f : 90f);
                        movers[i].DesiredUp = Vector3.RotateTowards(movers[i].Up, target, perTick * Mathf.Deg2Rad, 0f);
                    }
                }, () => overlap = Mathf.Max(overlap, GetOverlap(movers[0], movers[1])));

                float[] angles = movers.Select(mover => Vector3.Angle(Vector3.up, mover.Up)).ToArray();
                Assert.Less(overlap, 1e-3f);
                Assert.Greater(angles.Max(), 15f);
                Assert.Less(angles.Min(), 89f);

                for (int i = 0; firstAngles != null && i < 2; i++)
                {
                    Assert.AreEqual(firstAngles[i], angles[i], 0.01f, "in the other order");
                }

                firstAngles = angles;
                DestroyAll();
                yield return new WaitForFixedUpdate();
            }
        }

        /// <summary>Nobody stays lying on somebody else.</summary>
        [UnityTest]
        public IEnumerator FallsOntoOneThatLies_AndSlipsOff([Values(0f, 0.005f)] float aside)
        {
            CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
            CreateBox(new(0.5f, 3f, 0f), new(1f, 6f, 20f));
            CharacterMover lying = CreateMover(Vector3.up, 90f);
            CharacterMover mover = CreateMover(new(-0.9f, 2f, aside));
            float overlap = 0f;
            yield return Run(150, _ => { }, () => overlap = Mathf.Max(overlap, GetOverlap(lying, mover)));
            Assert.Less(overlap, 1e-3f);
            Assert.IsTrue(mover.IsGrounded && lying.IsGrounded);
            Assert.Less(GetFeet(mover).y, 0.01f);
        }

        [UnityTest]
        public IEnumerator CrowdOnASmallPlanet([Values(CharacterContact.Block, CharacterContact.Push)] CharacterContact rule)
        {
            GameObject ball = new("Ball");
            created.Add(ball);
            ball.transform.position = Origin;
            ball.AddComponent<SphereCollider>().radius = 4f;
            List<CharacterMover> movers = new();

            for (int i = 0; i < 12; i++)
            {
                Vector3 up = Quaternion.Euler(0f, 30f * i, 0f) * Lean(20f + 10f * (i % 3));
                CharacterMover mover = CreateMover(up * 4f);
                mover.Teleport(Origin + up * (4f + KinematicMotor.Skin), up);
                mover.ContactRule = _ => rule;
                movers.Add(mover);
            }

            float overlap = 0f;
            int airborne = 0;
            int blocked = 0;
            int ticks = 0;
            yield return Run(250, _ =>
            {
                for (int i = 0; i < movers.Count; i++)
                {
                    CharacterMover mover = movers[i];
                    Vector3 up = GetFeet(mover).normalized;
                    mover.DesiredUp = up;
                    mover.Gravity = up * -20f;

                    // Two ways round that cross each other.
                    mover.MoveInput = Vector3.Cross(i % 2 == 0 ? Vector3.forward : Vector3.right, up).normalized;
                }
            }, () =>
            {
                ticks++;

                for (int i = 0; i < movers.Count; i++)
                {
                    airborne += ticks > 5 && !movers[i].IsGrounded ? 1 : 0;
                    blocked += movers[i].LastTurn == TurnResult.Blocked ? 1 : 0;

                    for (int k = 0; k < i; k++)
                    {
                        overlap = Mathf.Max(overlap, GetOverlap(movers[i], movers[k]));
                    }
                }
            });

            TestContext.WriteLine($"overlap {overlap * 1000f} mm, airborne {airborne}, blocked {blocked}");
            Assert.Less(overlap, 1e-3f);
            Assert.Zero(airborne);
        }

        /// <summary>Who is removed is out of the way at once, and does not turn itself.</summary>
        [UnityTest]
        public IEnumerator Rule_MayRemoveSomeone([Values] bool isItself, [Values] bool isDestroyed, [Values] bool isAskedByTheOther)
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(Vector3.right);
            mover.Gravity = other.Gravity = Vector3.zero;
            CharacterMover removed = isItself ? mover : other;
            (isAskedByTheOther ? other : mover).ContactRule = met =>
            {
                Assert.IsTrue(met.transform.position.x < 100000f, "can still be looked at");

                if (isDestroyed)
                {
                    Object.DestroyImmediate(removed.gameObject);
                }
                else
                {
                    removed.gameObject.SetActive(false);
                }

                return CharacterContact.Block;
            };
            mover.DesiredUp = other.DesiredUp = Lean(-90f);
            yield return Run(3, _ => { });
            Assert.IsTrue(removed == null || !removed.isActiveAndEnabled);
            Assert.AreEqual(isItself ? 0f : 90f, Vector3.Angle(Vector3.up, mover.Up), 0.01f);
        }

        [UnityTest]
        public IEnumerator Rule_MayPutSomeoneInTheWay()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(new(0f, 0f, 1.5f));
            CharacterMover third = CreateMover(new(-20f, 0f, 0f));
            mover.Gravity = other.Gravity = third.Gravity = Vector3.zero;
            bool isPut = false;
            mover.ContactRule = _ =>
            {
                if (!isPut)
                {
                    isPut = true;
                    third.Teleport(Origin + Vector3.right);
                }

                return CharacterContact.Pass;
            };
            mover.DesiredUp = Lean(-90f);
            yield return Run(1, _ => { });
            Assert.IsTrue(isPut);
            Assert.AreEqual(TurnResult.Blocked, mover.LastTurn);

            // Asked from now on.
            yield return Run(1, _ => { });
            Assert.AreEqual(90f, Vector3.Angle(Vector3.up, mover.Up), 0.01f);
        }

        /// <summary>Only who says so is passed.</summary>
        [UnityTest]
        public IEnumerator Rule_MaySwitchACapsuleOffAndOnAgain()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover near = CreateMover(Vector3.right * 0.9f);
            CharacterMover far = CreateMover(Vector3.right * 2f);
            mover.Gravity = near.Gravity = far.Gravity = Vector3.zero;
            CapsuleCollider capsule = near.GetComponent<CapsuleCollider>();
            List<CharacterMover> asked = new();
            mover.ContactRule = other =>
            {
                asked.Add(other);
                capsule.enabled = other == far;
                return CharacterContact.Block;
            };
            mover.DesiredUp = Lean(-90f);
            yield return Run(1, _ => { });
            Assert.AreEqual(near, asked[0], "setup");
            Assert.AreEqual(far, asked[1], "setup");
            Assert.AreEqual(TurnResult.Blocked, mover.LastTurn);
        }

        /// <summary>As when they walk into each other: one that does not see the other one is enough.</summary>
        [UnityTest]
        public IEnumerator OneThatDoesNotSeeTheOther_IsNotInTheWay([Values] bool isBlind)
        {
            CharacterMover mover = CreateMover(Vector3.zero, 0f, isBlind ? 1 : ~0);
            CharacterMover other = CreateMover(Vector3.right, 0f, isBlind ? ~0 : 1);
            (isBlind ? other : mover).gameObject.layer = 1;
            mover.Gravity = other.Gravity = Vector3.zero;
            mover.DesiredUp = Lean(-90f);
            yield return Run(2, _ => { });
            Assert.AreEqual(90f, Vector3.Angle(Vector3.up, mover.Up), 0.01f);
        }

        /// <summary>From a wall down onto the head of one that stands on the floor, or rides there.</summary>
        [UnityTest]
        public IEnumerator PushesDownOntoAHead([Values] bool isRiding, [Values(CharacterContact.Block, CharacterContact.Push)] CharacterContact rule)
        {
            GameObject floor = CreateBox(new(-10f, -0.5f, 0f), new(20f, 1f, 50f));
            CreateBox(new(0.5f, 5f, 0f), new(1f, 10f, 50f));
            MovingPlatform platform = isRiding ? floor.AddComponent<MovingPlatform>() : null;
            CharacterMover low = CreateMover(Vector3.left * 0.9f);
            CharacterMover high = CreateMover(Vector3.up * 3f, 90f);
            high.ContactRule = _ => rule;
            float overlap = 0f;
            float lowest = float.PositiveInfinity;
            bool isCrushed = false;
            bool isLifted = false;
            yield return Run(80, tick =>
            {
                high.MoveInput = Vector3.down;

                if (isRiding)
                {
                    platform.MoveTo(Origin + new Vector3(-10f - 0.002f * tick, -0.5f, 0f), Quaternion.identity);
                }
            }, () =>
            {
                overlap = Mathf.Max(overlap, GetOverlap(low, high));
                lowest = Mathf.Min(lowest, GetFeet(high).y);
                isCrushed |= low.LastResult.Crushed || high.LastResult.Crushed;
                isLifted |= !low.IsGrounded || Mathf.Abs(GetFeet(low).y - KinematicMotor.Skin) > 1e-3f;
            });
            Assert.Less(overlap, 1e-3f);
            Assert.IsFalse(isCrushed, "crushed");
            Assert.IsFalse(isLifted, "off the floor");
            Assert.That(lowest, Is.InRange(Height + Radius - 1e-3f, Height + Radius + 0.02f), "gets to the head");
        }

        /// <summary>The floor takes only a part of such a push.</summary>
        [UnityTest]
        public IEnumerator FliesDownOntoAHead_AtAnAngle([Values(15f, 30f, 45f, 60f, 75f)] float angle, [Values] bool isByAWall)
        {
            CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
            CharacterMover low = CreateMover(Vector3.zero);
            Vector3 way = Quaternion.Euler(0f, 0f, -angle) * Vector3.right;
            CharacterMover high = CreateMover(Vector3.up * (Height - 2f * Radius) - way * 2f);
            high.Gravity = Vector3.zero;
            high.ContactRule = _ => CharacterContact.Push;

            if (isByAWall)
            {
                CreateBox(new(Radius + 0.5f + 0.1f, 5f, 0f), new(1f, 10f, 50f));
            }

            float overlap = 0f;
            bool isLifted = false;
            yield return Run(40, _ => high.BeginPhase(new VelocityPhase(way, 4f, GravityMode.Ignore, false)), () =>
            {
                overlap = Mathf.Max(overlap, GetOverlap(low, high));

                // It may be pressed down into the skin.
                isLifted |= !low.IsGrounded || GetFeet(low).y < 0f || GetFeet(low).y > KinematicMotor.Skin + 1e-3f;
            });
            Assert.Less(overlap, 1e-3f);
            Assert.IsFalse(isLifted, "off the floor");
        }

        [UnityTest]
        public IEnumerator Passing_ChangesNothing([Values(0f, 60f, 90f, 180f)] float lean)
        {
            List<Vector3>[] ways = { new(), new() };

            for (int run = 0; run < 2; run++)
            {
                CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
                CharacterMover mover = CreateMover(Vector3.zero);
                CharacterMover other = CreateMover(new(1.5f + 10f * run, 1f, 0f), lean);
                other.Gravity = Vector3.zero;
                other.ContactRule = _ => CharacterContact.Pass;
                yield return Run(50, _ => mover.MoveInput = Vector3.right, () => ways[run].Add(GetFeet(mover)));
                DestroyAll();
                yield return new WaitForFixedUpdate();
            }

            Assert.AreEqual(ways[0].Last().x, ways[1].Last().x, 1e-5f);
            Assert.Greater(ways[0].Last().x, 3f);
            Assert.Less(ways[0].Max(place => place.z) - ways[0].Min(place => place.z), 1e-5f);
        }

        [UnityTest]
        public IEnumerator Teleport_IgnoresWhatIsNoDirection([Values(float.NaN, float.PositiveInfinity, 0f)] float value)
        {
            CharacterMover mover = CreateMover(Vector3.zero, 30f);
            mover.Gravity = Vector3.zero;
            mover.Teleport(Origin + Vector3.right, new(0f, value, 0f));
            yield return Run(2, _ => { });
            TestAssert.AreEqual(Lean(30f), mover.Up, "up", 1e-5f);
            TestAssert.AreEqual(Lean(30f), mover.DesiredUp, "wanted", 1e-5f);
            TestAssert.AreEqual(Vector3.right, GetFeet(mover), "place", 1e-4f);

            mover.DesiredUp = Lean(60f);
            mover.Teleport(Origin, new(0f, value, 0f));
            TestAssert.AreEqual(Lean(60f), mover.DesiredUp, "still wanted", 1e-5f);
        }

        [UnityTest]
        public IEnumerator Turns_LeaveNoGarbage()
        {
            CreateBox(Vector3.down * 0.5f, new(50f, 1f, 50f));
            CharacterMover[] movers = Enumerable.Range(0, 6).Select(i => CreateMover(new(1.1f * (i % 3), 0f, 1.1f * (i / 3)))).ToArray();
            CharacterContact rule = CharacterContact.Push;
            Func<CharacterMover, CharacterContact> answer = _ => rule;
            int turned = 0;

            foreach (CharacterMover mover in movers)
            {
                mover.ContactRule = answer;
            }

            void Turn(int tick)
            {
                foreach (CharacterMover mover in movers)
                {
                    turned += mover.LastTurn == TurnResult.Turned ? 1 : 0;
                    mover.DesiredUp = Quaternion.AngleAxis(tick % 2 == 0 ? 2f : -2f, Vector3.forward) * mover.Up;
                    mover.MoveInput = Vector3.right;
                }
            }

            yield return Run(60, Turn);
            Assert.Greater(turned, 100);
            MonoBehaviour runner = (MonoBehaviour)Object.FindObjectOfType(typeof(MoverRunner));
            System.Reflection.MethodInfo method = typeof(MoverRunner).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Action simulate = (Action)method.CreateDelegate(typeof(Action), runner);
            Turn(0);
            Assert.That(() => simulate(), new NUnit.Framework.Constraints.NotConstraint(new UnityEngine.TestTools.Constraints.AllocatingGCMemoryConstraint()));
            Assert.IsTrue(movers.Any(mover => mover.LastTurn == TurnResult.Turned));
        }
    }
}
