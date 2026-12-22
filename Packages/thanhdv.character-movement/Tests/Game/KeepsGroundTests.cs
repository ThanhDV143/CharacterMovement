using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests.Game
{
    /// <summary>Phases that go their own way, whatever the ground does.</summary>
    public class KeepsGroundTests : GameTestBase
    {
        /// <summary>Stays in place without a velocity.</summary>
        private static VelocityPhase Ignoring(Vector3 velocity, GravityMode gravityMode = GravityMode.Ignore, float duration = float.PositiveInfinity)
        {
            return new VelocityPhase(velocity == Vector3.zero ? Vector3.forward : velocity, velocity.magnitude, duration, 0f, gravityMode, EntryVelocity.Drop, false, Any, false, false);
        }

        [Test]
        public void IsKept_UnlessSaidOtherwise()
        {
            Assert.IsTrue(new VelocityPhase(Vector3.right, 1f, 1f, 0f).KeepsGround);
            Assert.IsFalse(Ignoring(Vector3.right).KeepsGround);
        }

        [UnityTest]
        public IEnumerator Ledge_DoesNotLeadItDown([Values(0f, 0.005f)] float above, [Values(0.1f, 0.25f)] float drop, [Values(50, 100)] int rate, [Values] bool isUpdated)
        {
            Time.fixedDeltaTime = 1f / rate;
            CreateFloor();
            CreateBox(new(-5f, 0.5f * drop, 0f), new(10f, drop, 10f));
            CharacterMover mover = CreateMover(new(-1f, drop + 0.005f + above, 0f));
            float height = 0f;
            int id = 0;

            yield return Run(rate, tick =>
            {
                if (tick == 1)
                {
                    height = GetPlace(mover).y;
                    id = BeginPhase(mover, Ignoring(Vector3.right * (isUpdated ? 1f : 2f)));
                }

                if (isUpdated)
                {
                    Assert.IsTrue(mover.UpdatePhase(id, Vector3.right, 2f));
                }
            }, tick => Assert.AreEqual(height, GetPlace(mover).y, 1e-3f, $"tick {tick}"));
            Assert.AreEqual(1f, GetPlace(mover).x, 1e-3f, "way");
            Assert.IsFalse(mover.IsGrounded);
            mover.EndPhase(id);
            yield return Run(rate);
            Assert.IsTrue(mover.IsGrounded, "falls afterwards");
        }

        [UnityTest]
        public IEnumerator Wall_StopsIt([Values] GravityMode gravityMode, [Values(50, 100)] int rate, [Values(2f, 0.5f)] float height)
        {
            Time.fixedDeltaTime = 1f / rate;
            CreateFloor();
            BoxCollider wall = CreateBox(new(5f + Radius + 0.5f, 0.5f * height, 0f), new(10f, height, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            yield return Run(rate, tick =>
            {
                if (tick == 1)
                {
                    BeginPhase(mover, Ignoring(Vector3.right * 2f, gravityMode));
                }
            });
            Assert.AreEqual(0.5f, GetPlace(mover).x, 0.01f, "stops at it");
            Assert.AreEqual(0.005f, GetPlace(mover).y, 0.006f, "is not lifted");
            Assert.IsTrue(mover.Contacts.ToArray().Any(c => c.Collider == wall && Vector3.Angle(c.Normal, Vector3.left) < 1f));
        }

        /// <summary>The round bottom slides up over its edge little by little. It does not step up, which is all at once.</summary>
        [UnityTest]
        public IEnumerator LowStep_LetsItSlideOver([Values(50, 100)] int rate)
        {
            Time.fixedDeltaTime = 1f / rate;
            CreateFloor();
            BoxCollider step = CreateBox(new(5f + Radius + 0.5f, 0.1f, 0f), new(10f, 0.2f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            float last = 0.005f;
            bool isTold = false;
            yield return Run(rate, tick =>
            {
                if (tick == 1)
                {
                    BeginPhase(mover, Ignoring(Vector3.right * 2f));
                }
            }, tick =>
            {
                Assert.That(GetPlace(mover).y - last, Is.InRange(-1e-3f, 2f / rate), $"tick {tick}");
                last = GetPlace(mover).y;
                isTold |= mover.Contacts.ToArray().Any(c => c.Collider == step);
            });
            Assert.AreEqual(0.2f, last, 0.01f);
            Assert.IsTrue(isTold);
        }

        [UnityTest]
        public IEnumerator Ramp_LetsItSlideAlong()
        {
            CreateFloor();
            Quaternion lean = Quaternion.Euler(0f, 0f, 30f);
            BoxCollider ramp = CreateBox(new Vector3(1f, 0f, 0f) + lean * new Vector3(5f, -0.5f, 0f), new(10f, 1f, 10f), lean);
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            yield return Run(50, tick =>
            {
                if (tick == 1)
                {
                    BeginPhase(mover, Ignoring(Vector3.right * 2f));
                }
            });

            // Along the ramp goes what is left of the way, cos² of it to the side. On the ground it would be all of it.
            Vector3 place = GetPlace(mover);
            Assert.Greater(place.y, 0.3f);
            Assert.Less(place.x, 1.9f);
            Assert.IsTrue(mover.Contacts.ToArray().Any(c => c.Collider == ramp && Vector3.Angle(c.Normal, lean * Vector3.up) < 1f), "floors are in the way");
        }

        /// <summary>The platform goes on right below it, and it stays where its own way leads.</summary>
        [UnityTest]
        public IEnumerator Platform_DoesNotTakeItAlong([Values(0f, 0.005f)] float above, [Values(0f, 2f)] float speed, [Values("goes", "turns", "sinks")] string way)
        {
            MovingPlatform deck = CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f)).gameObject.AddComponent<MovingPlatform>();
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Vector3 start = default;
            int from = 0;
            yield return Run(60, tick =>
            {
                float time = tick * Time.fixedDeltaTime;

                // It comes to the height above the deck by a phase as well.
                if (tick == 5)
                {
                    BeginPhase(mover, Ignoring(Vector3.up * above / Time.fixedDeltaTime, GravityMode.Ignore, Time.fixedDeltaTime));
                }
                else if (tick == 6)
                {
                    start = GetPlace(mover);
                    from = tick;
                    BeginPhase(mover, Ignoring(Vector3.forward * speed));
                }

                time = Mathf.Max(0f, time - 5f * Time.fixedDeltaTime);
                Vector3 to = way switch { "goes" => Vector3.right * 5f * time, "sinks" => Vector3.down * time, _ => Vector3.zero };
                deck.MoveTo(Origin + new Vector3(0f, -0.5f, 0f) + to, Quaternion.Euler(0f, way == "turns" ? 90f * time : 0f, 0f));
            }, tick =>
            {
                if (tick >= 6)
                {
                    AssertAreEqual(start + Vector3.forward * (speed * (tick - from + 1) * Time.fixedDeltaTime), GetPlace(mover), 2e-3f, $"tick {tick}");
                    Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
                }
            });
        }

        [UnityTest]
        public IEnumerator Platform_StillPushesIt([Values("up", "aside")] string way, [Values(1f, 5f)] float speed, [Values(0f, 2f)] float own)
        {
            CreateFloor();
            bool isUp = way == "up";
            Vector3 place = isUp ? new(0f, 0.7f, 0f) : new(-0.7f, 1.5f, 0f);
            MovingPlatform platform = CreateBox(place, isUp ? new(10f, 0.2f, 10f) : new(0.2f, 3f, 10f)).gameObject.AddComponent<MovingPlatform>();
            CharacterMover mover = CreateMover(Vector3.up * (isUp ? 1f : 0.2f));
            Vector3 to = isUp ? Vector3.up : Vector3.right;
            float deepest = 0f;
            int told = 0;
            yield return Run(50, tick =>
            {
                if (tick == 1)
                {
                    BeginPhase(mover, Ignoring(Vector3.forward * own));
                }

                platform.MoveTo(Origin + place + to * (speed * tick * Time.fixedDeltaTime), Quaternion.identity);
            }, tick =>
            {
                Vector3 apart = GetPlace(mover) - (platform.GetComponent<Rigidbody>().position - Origin);
                deepest = Mathf.Max(deepest, 0.1f + (isUp ? 0f : Radius) - Vector3.Dot(apart, to));
                told += mover.Contacts.ToArray().Any(c => c.Collider.gameObject == platform.gameObject && Vector3.Angle(c.Normal, to) < 1f) ? 1 : 0;
                Assert.IsFalse(mover.LastResult.Crushed);
            });
            Assert.Less(deepest, 2e-3f, "overlap");
            Assert.Greater(told, speed > 1f ? 40 : 20, "ticks in which it was told of the platform");
            Assert.AreEqual(own, GetPlace(mover).z, 0.01f, "its own way");
        }

        /// <summary>What it has stood on is like any other platform from the tick on in which the phase begins. Also what is mounted there.</summary>
        [UnityTest]
        public IEnumerator FormerGround_IsInTheWay([Values("wall comes by", "wall comes around", "rises")] string way)
        {
            MovingPlatform deck = CreateBox(new(0f, -0.5f, 0f), new(80f, 1f, 80f)).gameObject.AddComponent<MovingPlatform>();
            Vector3 place = way == "wall comes around" ? new(30f, 0f, 0f) : Vector3.zero;

            // Clear of it before and after the first tick in which it moves, but not in between.
            Vector3 mounted = place + (way == "wall comes around" ? new Vector3(0f, 1.5f, -0.47f) : new(0f, 1.5f, way == "rises" ? -20f : -0.45f));
            BoxCollider wall = CreateBox(mounted, new(10f, 3f, 0.02f), null, deck.transform);
            CharacterMover mover = CreateMover(place);
            Rigidbody body = deck.GetComponent<Rigidbody>();
            yield return Run(12, tick =>
            {
                if (tick == 5)
                {
                    Assert.AreEqual(deck.GetComponent<Collider>(), mover.LastResult.Support, "setup");
                    BeginPhase(mover, Ignoring(Vector3.zero, GravityMode.Ignore));
                }

                float step = Mathf.Max(0, tick - 4);
                deck.MoveTo(Origin + new Vector3(0f, -0.5f, 0f) + (way == "rises" ? Vector3.up * 0.1f : way == "wall comes by" ? Vector3.forward * 0.9f : Vector3.zero) * step,
                    Quaternion.Euler(0f, way == "wall comes around" ? -1.8f * step : 0f, 0f));
            }, tick =>
            {
                Vector3 seen = Quaternion.Inverse(body.rotation) * (GetPlace(mover) - (body.position - Origin));
                Assert.Greater(seen.y, 0.5f - 2e-3f, $"tick {tick}, above the deck");
                Assert.Greater(seen.z - mounted.z, way == "rises" ? 0f : 0.01f + Radius - 2e-3f, $"tick {tick}, in front of the wall");

                if (tick >= 5)
                {
                    Assert.IsTrue(mover.Contacts.ToArray().Any(c => c.Collider == (way == "rises" ? deck.GetComponent<Collider>() : wall)), $"tick {tick}, is told of it");
                }
            });
        }

        /// <summary>Pushed aside by another one over a ledge, it is not put down either.</summary>
        [UnityTest]
        public IEnumerator PushedByAnother_ItKeepsItsHeight()
        {
            CreateFloor();
            CreateBox(new(-5f, 0.1f, 0f), new(10f, 0.2f, 10f));
            CharacterMover mover = CreateMover(new(-0.2f, 0.21f, 0f));
            CharacterMover other = CreateMover(new(-1.5f, 0.205f, 0f));
            other.ContactRule = _ => CharacterContact.Push;
            float height = 0f;
            yield return Run(40, tick =>
            {
                if (tick == 1)
                {
                    height = GetPlace(mover).y;
                    BeginPhase(mover, Ignoring(Vector3.zero));
                }

                other.MoveInput = Vector3.right;
            }, tick => Assert.AreEqual(height, GetPlace(mover).y, 1e-3f, $"tick {tick}"));
            Assert.Greater(GetPlace(mover).x, 0.6f, "was pushed over the ledge");
        }

        /// <summary>With gravity it falls on its way, and what it falls on only stops the fall.</summary>
        [UnityTest]
        public IEnumerator Gravity_StillWorks()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.up * 1f);
            yield return Run(50, tick =>
            {
                if (tick == 1)
                {
                    BeginPhase(mover, Ignoring(Vector3.right * 3f, GravityMode.Apply));
                }
            });
            AssertAreEqual(new(3f, 0f, 0f), GetPlace(mover), 0.01f, "end");
            Assert.AreEqual(0f, mover.Velocity.y, 0.5f, "fall");
        }
    }
}
