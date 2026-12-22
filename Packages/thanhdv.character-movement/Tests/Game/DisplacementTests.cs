using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests.Game
{
    /// <summary>Phases that go as far as the game says from tick to tick, as an animation does.</summary>
    public class DisplacementTests : GameTestBase
    {
        private const uint Light = 1;
        private const uint Heavy = 2;

        private static VelocityPhase Led(GravityMode gravityMode = GravityMode.Apply, float duration = float.PositiveInfinity, EntryVelocity entry = EntryVelocity.Drop,
            bool endOnContact = false, bool keepsGround = true)
        {
            return VelocityPhase.ByDisplacement(gravityMode, duration, entry, endOnContact, Heavy, keepsGround);
        }

        [Test]
        public void WrongUse_IsRefused()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => VelocityPhase.ByDisplacement(GravityMode.Apply, 0f));
            Assert.Throws<ArgumentException>(() => mover.TryBeginPhase(default, Any, out _));
            Assert.IsFalse(mover.MovePhase(0, Vector3.right), "none has begun");

            int id = BeginPhase(mover, Led());
            Assert.IsTrue(mover.MovePhase(id, Vector3.right));
            Assert.IsFalse(mover.MovePhase(id + 1, Vector3.right));
            Assert.Throws<ArgumentException>(() => mover.MovePhase(id, Vector3.right * float.NaN));
            Assert.Throws<InvalidOperationException>(() => mover.UpdatePhase(id, Vector3.right, 1f));

            id = BeginPhase(mover, new VelocityPhase(Vector3.right, 1f, 1f, 0f));
            Assert.Throws<InvalidOperationException>(() => mover.MovePhase(id, Vector3.right));
        }

        /// <summary>Once only, whenever it comes: also late after the tick, or when nothing more comes after it.</summary>
        [UnityTest]
        public IEnumerator Displacement_CountsOnce([Values] bool comesAfterTheTick, [Values] GravityMode gravityMode)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            int id = 0;

            void Move(int tick)
            {
                if (tick == 5)
                {
                    Assert.IsTrue(mover.MovePhase(id, Vector3.right * 0.03f));
                    Assert.IsTrue(mover.MovePhase(id, Vector3.right * 0.01f));
                }
            }

            yield return Run(14, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led(gravityMode)) : id;
                mover.MoveInput = Vector3.forward;

                if (!comesAfterTheTick)
                {
                    Move(tick);
                }
            }, tick =>
            {
                if (comesAfterTheTick)
                {
                    Move(tick);
                }

                Assert.AreEqual(tick == (comesAfterTheTick ? 6 : 5) ? 2f : 0f, mover.Velocity.x, 1e-3f, $"tick {tick}");
            });
            AssertAreEqual(new(0.04f, 0f, 0f), Vector3.ProjectOnPlane(GetPlace(mover), Vector3.up), 1e-3f, "place");
            Assert.AreEqual(id, mover.ActivePhaseId);
        }

        [UnityTest]
        public IEnumerator Interrupted_ByAHeavyHitOnly()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            VelocityPhase hit = new(Vector3.left, 2f, 0.1f, 0f);
            int id = 0;
            float place = 0f;
            yield return Run(20, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led()) : id;
                bool isLed = mover.MovePhase(id, Vector3.right * 0.04f);
                Assert.AreEqual(tick <= 10, isLed, $"tick {tick}");

                if (tick == 5)
                {
                    Assert.IsFalse(mover.TryBeginPhase(hit, Light, out _), "light");
                }
                else if (tick == 10)
                {
                    Assert.IsTrue(mover.TryBeginPhase(hit, Heavy, out int other), "heavy");
                    Assert.AreEqual(PhaseEndReason.Replaced, mover.LastPhaseEnd.Reason);
                    Assert.AreEqual(id, mover.LastPhaseEnd.Id);
                    Assert.AreNotEqual(id, other);
                }
            }, tick =>
            {
                place += tick < 10 ? 0.04f : tick < 15 ? -0.04f : 0f;
                Assert.AreEqual(place, GetPlace(mover).x, 1e-3f, $"tick {tick}");
            });
        }

        /// <summary>Gravity does what it does without the phase, and the animation comes on top of it.</summary>
        [UnityTest]
        public IEnumerator InTheAir_FallsAndIsLed([Values("up", "bob", "none")] string path, [Values] bool keepsGround, [Values(30, 50, 100)] int rate)
        {
            Time.fixedDeltaTime = 1f / rate;
            CharacterMover mover = CreateMover(Vector3.up * 5f);
            int ticks = rate / 2;
            Vector3 Path(float share) => path switch { "up" => new Vector3(1f, 1f, 0f) * share, "bob" => new(share, 0.03f * Mathf.Sin(share * 2f * Mathf.PI), 0f), _ => Vector3.zero };
            Vector3 start = default;
            int id = 0;
            yield return Run(ticks, tick =>
            {
                if (tick == 1)
                {
                    start = GetPlace(mover);
                    id = BeginPhase(mover, Led(keepsGround: keepsGround));
                }

                mover.MovePhase(id, Path((float)tick / ticks) - Path((tick - 1f) / ticks));
            }, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                Vector3 fall = Vector3.down * (10f * time * (time + Time.fixedDeltaTime));
                AssertAreEqual(start + fall + Path((float)tick / ticks), GetPlace(mover), 2e-3f, $"tick {tick}");
            });
            mover.EndPhase(id);
            AssertAreEqual(Vector3.down * 10f, mover.Velocity, 0.02f, "what is left");
        }

        [UnityTest]
        public IEnumerator Fall_IsNotTurnedRound_ByAnAnimationThatGoesUp()
        {
            CharacterMover mover = CreateMover(Vector3.up * 50f);
            mover.Gravity = Vector3.zero;
            int id = 0;
            yield return Run(25, tick =>
            {
                if (tick == 1)
                {
                    mover.AddImpulse(Vector3.down * 5f);
                }
                else if (tick == 2)
                {
                    id = BeginPhase(mover, Led(entry: EntryVelocity.Keep));
                }

                mover.MovePhase(id, Vector3.up * (2f * Time.fixedDeltaTime));
            }, tick => Assert.AreEqual(tick == 1 ? -5f : -3f, mover.Velocity.y, 1e-3f, $"tick {tick}"));
            mover.EndPhase(id);
            AssertAreEqual(Vector3.down * 5f, mover.Velocity, 1e-3f, "what is left");
        }

        [UnityTest]
        public IEnumerator EntryVelocity_IsOfAllOfIt([Values] EntryVelocity entry)
        {
            CharacterMover mover = CreateMover(Vector3.up * 50f);
            mover.Gravity = Vector3.zero;
            yield return Run(3, tick =>
            {
                if (tick == 1)
                {
                    mover.AddImpulse(new(3f, -4f, 0f));
                }
                else if (tick == 2)
                {
                    BeginPhase(mover, Led(entry: entry));
                }
            });
            Vector3 left = entry switch { EntryVelocity.Keep => new(3f, -4f, 0f), EntryVelocity.DropVertical => new(3f, 0f, 0f), _ => Vector3.zero };
            AssertAreEqual(left, mover.Velocity, 1e-2f, "velocity");
        }

        /// <summary>A push is not the animation's, so it goes on and is what is left at the end.</summary>
        [UnityTest]
        public IEnumerator Impulse_ComesOnTop([Values] bool isLed)
        {
            CharacterMover mover = CreateMover(Vector3.up * 50f);
            mover.Gravity = Vector3.zero;
            Vector3 start = GetPlace(mover);
            int id = 0;
            yield return Run(26, tick =>
            {
                if (tick == 1)
                {
                    id = BeginPhase(mover, Led());
                    return;
                }

                if (tick == 2)
                {
                    mover.AddImpulse(Vector3.forward * 2f);
                }

                mover.MovePhase(id, isLed ? Vector3.right * 0.04f : Vector3.zero);
            });
            AssertAreEqual(start + new Vector3(isLed ? 1f : 0f, 0f, 1f), GetPlace(mover), 1e-3f, "place");
            mover.EndPhase(id);
            AssertAreEqual(Vector3.forward * 2f, mover.Velocity, 1e-3f, "what is left");
        }

        [UnityTest]
        public IEnumerator Duration_EndsItWithoutCuttingTheLastPiece()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            int id = 0;
            yield return Run(10, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led(duration: 0.07f)) : id;
                mover.MovePhase(id, Vector3.right * 0.04f);
            });
            Assert.AreEqual(0.16f, GetPlace(mover).x, 1e-3f, "four ticks");
            Assert.AreEqual(PhaseEndReason.Elapsed, mover.LastPhaseEnd.Reason);
        }

        /// <summary>What the wall has cut off is gone. When the wall is gone, the character stays where it is.</summary>
        [UnityTest]
        public IEnumerator Wall_StopsIt([Values] bool endOnContact, [Values] GravityMode gravityMode, [Values(0f, 40f)] float yaw)
        {
            CreateFloor();
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            BoxCollider wall = CreateBox(turn * new Vector3(0.6f + Radius + 0.5f, 1.5f, 0f), new(1f, 3f, 20f), turn);
            CharacterMover mover = CreateMover(Vector3.zero);
            Vector3 stopped = default;
            int id = 0;
            int ended = 0;
            yield return Run(50, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led(gravityMode, endOnContact: endOnContact)) : id;

                if (tick <= 30)
                {
                    mover.MovePhase(id, turn * Vector3.right * 0.04f);
                }
                else if (tick == 31)
                {
                    wall.gameObject.SetActive(false);
                    stopped = GetPlace(mover);
                }
            }, tick =>
            {
                if (tick == 30)
                {
                    Assert.AreEqual(0.6f, Vector3.Dot(GetPlace(mover), turn * Vector3.right), 0.01f, "stops at it");
                }

                if (endOnContact ? mover.LastPhaseEnd.Id != 0 && ended++ == 0 : tick is > 20 and <= 30)
                {
                    Assert.AreEqual(1, mover.Contacts.Length);
                    Assert.AreEqual(wall, mover.Contacts[0].Collider);
                    Assert.Less(Vector3.Angle(mover.Contacts[0].Normal, turn * Vector3.left), 1f);
                    Assert.IsTrue(mover.LastResult.IntentBlocked);
                }
            });
            AssertAreEqual(stopped, GetPlace(mover), 1e-3f, "afterwards");
            Assert.AreEqual(endOnContact ? PhaseEndReason.Contact : PhaseEndReason.None, mover.LastPhaseEnd.Reason);
        }

        /// <summary>As seen from the platform, it goes the same way as on one that stands still.</summary>
        [UnityTest]
        public IEnumerator OnAPlatform_GoesTheSameWay([Values("goes", "turns", "rises")] string way)
        {
            MovingPlatform deck = CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f)).gameObject.AddComponent<MovingPlatform>();
            CharacterMover mover = CreateMover(Vector3.zero);
            int id = 0;
            Quaternion turn = Quaternion.identity;
            Vector3 to = Vector3.zero;
            Vector3 expected = Vector3.zero;
            yield return Run(50, tick =>
            {
                if (tick == 10)
                {
                    id = BeginPhase(mover, Led());
                }

                Quaternion before = turn;
                float time = tick * Time.fixedDeltaTime;
                turn = Quaternion.Euler(0f, way == "turns" ? 90f * time : 0f, 0f);
                to = way switch { "goes" => new Vector3(3f, 0f, 4f) * time, "rises" => Vector3.up * time, _ => Vector3.zero };
                deck.MoveTo(Origin + to + Vector3.down * 0.5f, turn);

                if (tick is >= 10 and < 40)
                {
                    mover.MovePhase(id, turn * Vector3.right * 0.04f);
                    expected += Vector3.right * 0.04f;
                }
            }, tick =>
            {
                Vector3 place = Quaternion.Inverse(turn) * (GetPlace(mover) - to);
                AssertAreEqual(expected, Vector3.ProjectOnPlane(place, Vector3.up), 5e-3f, $"tick {tick}");
                Assert.AreEqual(0f, place.y, 0.01f);
                Assert.IsTrue(mover.IsGrounded);
            });
        }

        [UnityTest]
        public IEnumerator Frozen_LosesWhatComesMeanwhile()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            int id = 0;
            yield return Run(20, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led()) : id;
                mover.Frozen = tick is >= 6 and <= 15;

                if (tick <= 15)
                {
                    mover.MovePhase(id, Vector3.right * 0.04f);
                }
            });
            Assert.AreEqual(0.2f, GetPlace(mover).x, 1e-3f, "five ticks");
        }

        [UnityTest]
        public IEnumerator TeleportAndDisabling_DropWhatIsStillToCome([Values] bool isDisabled)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            yield return Run(1);
            int id = BeginPhase(mover, Led());
            mover.MovePhase(id, Vector3.right);

            if (isDisabled)
            {
                mover.enabled = false;
                mover.enabled = true;
            }
            else
            {
                mover.Teleport(Origin);
            }

            Assert.AreEqual(isDisabled ? PhaseEndReason.Disabled : PhaseEndReason.Teleported, mover.LastPhaseEnd.Reason);
            BeginPhase(mover, Led());
            yield return Run(3);
            Assert.AreEqual(0f, GetPlace(mover).x, 1e-3f);
        }

        /// <summary>The animation stops at the other one, and what gravity has made of the velocity stays.</summary>
        [UnityTest]
        public IEnumerator AnotherCharacter_StopsIt([Values] bool isReversed, [Values] bool isInTheAir, [Values] bool endOnContact)
        {
            CreateFloor();
            float height = isInTheAir ? 20f : 0f;
            CharacterMover second = isReversed ? CreateMover(new(1f, height, 0f)) : null;
            CharacterMover mover = CreateMover(new(0f, height, 0f));
            CharacterMover other = second != null ? second : CreateMover(new(1f, height, 0f));
            int id = 0;
            yield return Run(20, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led(entry: EntryVelocity.Keep, endOnContact: endOnContact)) : id;
                mover.MovePhase(id, Vector3.right * 0.04f);
            });
            Assert.Less(Vector3.Distance(GetPlace(mover), GetPlace(other)), 2f * Radius + 0.01f);
            Assert.AreEqual(1f, GetPlace(other).x, 1e-3f, "the other one");
            Assert.AreEqual(endOnContact ? PhaseEndReason.Contact : PhaseEndReason.None, mover.LastPhaseEnd.Reason);
            mover.EndPhase(id);
            AssertAreEqual(isInTheAir ? other.Velocity : Vector3.zero, mover.Velocity, 0.02f, "what is left");
        }

        /// <summary>The way stays the same in the world, also when the character is turned meanwhile.</summary>
        [UnityTest]
        public IEnumerator Turn_DoesNotTurnTheWay()
        {
            CharacterMover mover = CreateMover(Vector3.up * 20f);
            mover.Gravity = Vector3.zero;
            int id = 0;
            Vector3 start = default;
            yield return Run(20, tick =>
            {
                id = tick == 1 ? BeginPhase(mover, Led()) : id;
                start = tick == 1 ? GetCenter(mover) : start;
                mover.DesiredUp = Quaternion.Euler(0f, 0f, 4f * tick) * Vector3.up;
                mover.MovePhase(id, new(0.02f, 0.02f, 0f));
            });
            AssertAreEqual(start + new Vector3(0.4f, 0.4f, 0f), GetCenter(mover), 1e-3f, "center");

            static Vector3 GetCenter(CharacterMover mover) => GetPlace(mover) + mover.Up * (0.5f * Height);
        }
    }
}
