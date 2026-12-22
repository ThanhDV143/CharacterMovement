using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests.Game
{
    /// <summary>Crouching and getting up again.</summary>
    public class HeightTests : GameTestBase
    {
        private const float Low = 1f;

        private static void AssertHeight(float height, CharacterMover mover)
        {
            CapsuleCollider capsule = mover.GetComponent<CapsuleCollider>();
            Assert.AreEqual(height, capsule.height * mover.transform.lossyScale.y, 1e-4f, "height");
            Assert.AreEqual(0.5f * height, mover.transform.TransformVector(capsule.center).magnitude, 1e-4f, "center");
        }

        [Test]
        public void WrongHeight_IsRefused([Values(0.79f, 0f, -1f, float.NaN, float.PositiveInfinity)] float height)
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => mover.TrySetHeight(height));
            AssertHeight(Height, mover);
        }

        [UnityTest]
        public IEnumerator Beam_LetsItPassLowOnly_AndGetUpBehindIt([Values(0.5f, 1f, 2f)] float scale)
        {
            CreateFloor();
            BoxCollider beam = CreateBox(new(2f, 2.2f, 0f), new(1f, 2f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);

            if (scale != 1f)
            {
                // The same capsule in the world.
                GameObject go = mover.gameObject;
                UnityEngine.Object.DestroyImmediate(mover);
                go.SetActive(false);
                go.transform.localScale = Vector3.one * scale;
                CapsuleCollider capsule = go.GetComponent<CapsuleCollider>();
                capsule.height = Height / scale;
                capsule.radius = Radius / scale;
                capsule.center = Vector3.up * (0.5f * Height / scale);
                mover = go.AddComponent<CharacterMover>();
                go.SetActive(true);
            }

            bool gotUp = false;
            yield return Run(200, tick =>
            {
                mover.MoveInput = Vector3.right;

                if (tick == 40)
                {
                    Assert.Less(GetPlace(mover).x, 1.5f, "stopped by the beam");
                    Assert.IsTrue(mover.Contacts.ToArray().Any(c => c.Collider == beam));
                    Vector3 before = GetPlace(mover);
                    Assert.IsTrue(mover.TrySetHeight(Low));
                    AssertHeight(Low, mover);
                    AssertAreEqual(before, GetPlace(mover), 1e-4f, "feet");
                }

                if (tick > 40 && !gotUp)
                {
                    float x = GetPlace(mover).x;
                    gotUp = mover.TrySetHeight(Height);
                    Assert.AreEqual(gotUp, x > 2.5f + Radius || x < 1.5f - Radius, $"gets up at {x}");

                    if (x < 1.5f - Radius)
                    {
                        gotUp = false;
                        mover.TrySetHeight(Low);
                    }

                    AssertHeight(gotUp ? Height : Low, mover);
                }
            }, tick =>
            {
                Assert.IsTrue(mover.IsGrounded, $"tick {tick}");
                Assert.AreEqual(0.005f, GetPlace(mover).y, 1e-3f, $"tick {tick}");
                Assert.IsFalse(mover.LastResult.Crushed);
            });
            Assert.IsTrue(gotUp);
            AssertHeight(Height, mover);
        }

        [UnityTest]
        public IEnumerator Feet_Stay([Values("floor", "slope", "platform", "air", "turned")] string place)
        {
            Quaternion lean = place == "slope" ? Quaternion.Euler(0f, 0f, 30f) : Quaternion.identity;
            BoxCollider floor = CreateBox(lean * Vector3.down * 0.5f, new(100f, 1f, 20f), lean);
            MovingPlatform platform = place == "platform" ? floor.gameObject.AddComponent<MovingPlatform>() : null;
            CharacterMover mover = CreateMover(place is "air" or "turned" ? Vector3.up * 20f : place == "slope" ? Vector3.up * 0.1f : Vector3.zero);
            CharacterMover other = CreateMover((place is "air" or "turned" ? Vector3.up * 20f : place == "slope" ? Vector3.up * 0.1f : Vector3.zero) + Vector3.forward * 3f);

            if (place == "turned")
            {
                Vector3 up = new(1f, 1f, 0.3f);
                mover.Teleport(mover.transform.position, up);
                other.Teleport(other.transform.position, up);
            }

            yield return Run(40, tick =>
            {
                if (platform != null)
                {
                    platform.MoveTo(Origin + new Vector3(5f * tick * Time.fixedDeltaTime, -0.5f, 0f), Quaternion.identity);
                }

                if (tick > 10)
                {
                    Assert.IsTrue(mover.TrySetHeight(tick % 2 == 0 ? Low : Height));
                }
            }, tick => AssertAreEqual(GetPlace(other), GetPlace(mover) + Vector3.forward * 3f, 1e-4f, $"tick {tick}"));
        }

        /// <summary>Who stands on the one that is low, or leans over it, keeps it down. Unless one of them passes the other.</summary>
        [UnityTest]
        public IEnumerator AnotherCharacter_IsInTheWay([Values] CharacterContact rule, [Values] bool isRuleOfOther, [Values("before the first tick", "new", "known")] string when)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.IsTrue(mover.TrySetHeight(Low));

            if (when == "new")
            {
                yield return Run(1);
            }

            CharacterMover other = CreateMover(Vector3.up * (Low + 0.02f));
            (isRuleOfOther ? other : mover).ContactRule = _ => rule;
            other.Frozen = true;

            if (when == "known")
            {
                yield return Run(1);
            }

            Assert.AreEqual(rule == CharacterContact.Pass, mover.TrySetHeight(Height));
            AssertHeight(rule == CharacterContact.Pass ? Height : Low, mover);
            Assert.IsTrue(mover.TrySetHeight(Low));
            other.enabled = false;
            Assert.IsFalse(mover.TrySetHeight(Height), "its capsule is an obstacle like any other then");
            other.gameObject.SetActive(false);
            Assert.IsTrue(mover.TrySetHeight(Height), "it is gone");
        }

        /// <summary>Then its capsule is an obstacle like any other, also for what is asked right now.</summary>
        [UnityTest]
        public IEnumerator AnotherCharacter_DisabledByTheRule_IsStillInTheWay([Values] bool isKnown)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.IsTrue(mover.TrySetHeight(Low));
            CharacterMover other = CreateMover(Vector3.up * (Low + 0.02f));
            other.Frozen = true;

            if (isKnown)
            {
                yield return Run(1);
            }

            mover.ContactRule = _ =>
            {
                other.enabled = false;
                return CharacterContact.Block;
            };
            Assert.IsFalse(mover.TrySetHeight(Height));
            Assert.IsFalse(other.enabled, "setup");
        }

        /// <summary>It has not been asked whether it passes.</summary>
        [UnityTest]
        public IEnumerator AnotherCharacter_EnabledByARule_IsStillInTheWay([Values] bool isKnown)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.IsTrue(mover.TrySetHeight(Low));
            CharacterMover other = CreateMover(Vector3.up * (Low + 0.02f));
            other.enabled = false;
            CreateMover(Vector3.right * 2f);

            if (isKnown)
            {
                yield return Run(1);
            }

            mover.ContactRule = _ =>
            {
                other.enabled = true;
                return CharacterContact.Block;
            };
            Assert.IsFalse(mover.TrySetHeight(Height));
            Assert.IsTrue(other.enabled, "setup");
        }

        /// <summary>Others meet it as it is now.</summary>
        [UnityTest]
        public IEnumerator Others_MeetItsNewHeight()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(new(0.01f, Height + 0.5f, 0f));
            mover.TrySetHeight(Low);
            float lowest = float.PositiveInfinity;
            yield return Run(30, null, _ => lowest = Mathf.Min(lowest, GetPlace(other).x < 0.1f ? GetPlace(other).y : lowest));
            Assert.AreEqual(Low, lowest, 0.05f);
        }

        /// <summary>On the ground about the center of the round bottom, which is where it was before.</summary>
        [UnityTest]
        public IEnumerator Turn_AfterCrouching([Values] bool isLow)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            yield return Run(10, tick =>
            {
                if (tick == 5 && isLow)
                {
                    Assert.IsTrue(mover.TrySetHeight(Low));
                }
                else if (tick == 8)
                {
                    mover.DesiredUp = Vector3.left;
                }
            }, tick => Assert.AreEqual(tick == 8 ? TurnResult.Turned : TurnResult.Unchanged, mover.LastTurn, $"tick {tick}"));
            AssertAreEqual(Vector3.left, mover.Up, 1e-3f, "up");
            AssertAreEqual(new(Radius, Radius, 0f), GetPlace(mover), 0.02f, "feet");
            AssertHeight(isLow ? Low : Height, mover);
        }

        [UnityTest]
        public IEnumerator DoesNotChangeAPhase()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            yield return Run(30, tick =>
            {
                if (tick == 1)
                {
                    BeginPhase(mover, new VelocityPhase(Vector3.right, 5f, 0.4f, 0f));
                }

                mover.TrySetHeight(tick is > 5 and < 15 ? Low : Height);
            });
            Assert.AreEqual(2f, GetPlace(mover).x, 1e-3f);
        }
    }
}
