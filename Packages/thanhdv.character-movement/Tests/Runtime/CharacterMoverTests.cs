using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Runs in the default physics scene, because only that one is stepped by FixedUpdate.</summary>
    public class CharacterMoverTests
    {
        private static readonly Vector3 Origin = new(300f, 0f, 300f);
        private GameObject floor;
        private CharacterMover mover;

        [SetUp]
        public void CreateCharacter()
        {
            floor = new GameObject("Floor");
            floor.transform.position = Origin + new Vector3(0f, -0.5f, 0f);
            floor.AddComponent<BoxCollider>().size = new(100f, 1f, 100f);

            // Pivot at the feet, as usual for characters.
            GameObject go = new("Character");
            go.SetActive(false);
            go.transform.position = Origin;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 2f;
            capsule.radius = 0.5f;
            capsule.center = new(0f, 1f, 0f);
            mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            Physics.SyncTransforms();
        }

        [TearDown]
        public void DestroyCharacter()
        {
            Object.Destroy(mover.gameObject);
            Object.Destroy(floor);
        }

        private static IEnumerator WaitTicks(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Walks_WithoutHittingItsOwnCollider()
        {
            yield return WaitTicks(3);
            Assert.IsTrue(mover.IsGrounded);
            mover.MoveInput = Vector3.right;

            yield return WaitTicks(50);

            Vector3 moved = mover.GetComponent<Rigidbody>().position - Origin;
            Assert.AreEqual(4f, mover.Velocity.x, 1e-3f);
            Assert.That(moved.x, Is.InRange(3.5f, 4f));
            Assert.AreEqual(KinematicMotor.Skin, moved.y, 1e-3f, "feet on the floor");
        }

        /// <summary>One that is driven looks for no room, but it tells of its turn, and its collider follows as with anybody.</summary>
        [UnityTest]
        public IEnumerator Driven_TurnsAndGrows()
        {
            CapsuleCollider capsule = mover.GetComponent<CapsuleCollider>();
            mover.IsDriven = true;
            yield return WaitTicks(2);
            mover.MoveTo(Origin + Vector3.up * 3f, Vector3.right);
            yield return WaitTicks(1);
            Assert.AreEqual(TurnResult.Turned, mover.LastTurn);
            yield return WaitTicks(1);
            Assert.AreEqual(TurnResult.Unchanged, mover.LastTurn);
            Assert.IsTrue(mover.TrySetHeight(1.2f));
            Assert.AreEqual(1.2f, capsule.height, 1e-3f);
        }

        /// <summary>Put elsewhere from a platform on its way, nothing is told of that any more.</summary>
        [UnityTest]
        public IEnumerator Teleport_FromAPlatform_TellsNoneOfItsSpeed()
        {
            GameObject deck = new("Deck");
            deck.transform.position = Origin + Vector3.up * 5f;
            deck.AddComponent<BoxCollider>().size = new(20f, 1f, 20f);
            MovingPlatform platform = deck.AddComponent<MovingPlatform>();

            try
            {
                mover.Teleport(Origin + Vector3.up * 5.5f);

                for (int i = 1; i < 5; i++)
                {
                    platform.MoveTo(Origin + new Vector3(0.1f * i, 5f, 0f), Quaternion.Euler(0f, i, 0f));
                    yield return WaitTicks(1);
                }

                Assert.Greater(mover.PlatformVelocity.magnitude, 1f, "setup");
                Assert.AreNotEqual(0f, mover.PlatformTurnSpeed, "setup");
                mover.Teleport(Origin);
                Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
                Assert.AreEqual(0f, mover.PlatformTurnSpeed);
            }
            finally
            {
                Object.Destroy(deck);
            }
        }

        [UnityTest]
        public IEnumerator Jump_IsConsumedOnce()
        {
            yield return WaitTicks(3);
            mover.Jump();
            yield return WaitTicks(2);
            Assert.IsFalse(mover.IsGrounded);

            yield return WaitTicks(60);

            Assert.IsTrue(mover.IsGrounded, "must land and stay");
        }

        [UnityTest]
        public IEnumerator Jump_CalledShortlyBeforeLanding_Works([Values(1, 4, 5, 9)] int ticksBefore, [Values(0f, 0.1f)] float tolerance)
        {
            Rigidbody body = mover.GetComponent<Rigidbody>();
            mover.JumpTolerance = tolerance;
            yield return WaitTicks(3);
            mover.Jump();
            yield return WaitTicks(1);
            Assert.IsTrue(mover.LastResult.Jumped);
            int length = 0;

            for (; !mover.IsGrounded; length++)
            {
                yield return WaitTicks(1);
            }

            mover.Jump();
            yield return WaitTicks(length + 1 - ticksBefore);
            Assert.IsFalse(mover.IsGrounded);
            mover.Jump();
            float highest = 0f;
            int jumps = 0;

            for (int i = 0; i < ticksBefore + length / 2 + 3; i++)
            {
                yield return WaitTicks(1);
                jumps += mover.LastResult.Jumped ? 1 : 0;
                highest = i > ticksBefore ? Mathf.Max(highest, body.position.y) : 0f;
            }

            bool isInTime = ticksBefore * Time.fixedDeltaTime <= tolerance + 1e-4f;
            Assert.AreEqual(isInTime ? 1 : 0, jumps);
            Assert.AreEqual(isInTime ? 1.2f : 0f, highest, 0.02f);
        }

        [UnityTest]
        public IEnumerator Jump_CalledShortlyAfterTheGroundEnds_Works([Values(1, 4, 5, 9)] int ticksAfter, [Values(0f, 0.1f)] float tolerance)
        {
            Rigidbody body = mover.GetComponent<Rigidbody>();
            mover.JumpTolerance = tolerance;
            mover.Teleport(Origin + new Vector3(49f, 0.01f, 0f));
            yield return WaitTicks(3);
            mover.MoveInput = Vector3.right;

            for (int i = 0; mover.IsGrounded && i < 100; i++)
            {
                yield return WaitTicks(1);
            }

            // The first tick that ends in the air has passed already. The call counts for the one after these.
            yield return WaitTicks(ticksAfter - 1);
            float from = body.position.y;
            mover.Jump();
            float highest = float.NegativeInfinity;
            int jumps = 0;

            for (int i = 0; i < 25; i++)
            {
                yield return WaitTicks(1);
                jumps += mover.LastResult.Jumped ? 1 : 0;
                highest = Mathf.Max(highest, body.position.y - from);
                mover.Jump();
            }

            bool isInTime = ticksAfter * Time.fixedDeltaTime <= tolerance + 1e-4f;
            Assert.AreEqual(isInTime ? 1 : 0, jumps, "and never twice");
            Assert.AreEqual(isInTime ? 1.2f : 0f, Mathf.Max(0f, highest), 0.02f);
        }

        [UnityTest]
        public IEnumerator Jump_WhenTheGroundEndsRightAfterTheFirstLanding_IsAnOrdinaryOne([Values(0f, 30f)] float slope, [Values] bool isDestroyed)
        {
            floor.transform.rotation = Quaternion.Euler(0f, 0f, slope);
            mover.Teleport(Origin + Vector3.up * 1.5f);
            mover.AddImpulse(Vector3.down * 60f);

            for (int i = 0; !mover.IsGrounded && i < 10; i++)
            {
                yield return WaitTicks(1);
            }

            Assert.IsTrue(mover.IsGrounded);

            if (isDestroyed)
            {
                Object.DestroyImmediate(floor);
            }
            else
            {
                floor.SetActive(false);
            }

            mover.Jump();
            yield return WaitTicks(1);

            Assert.IsTrue(mover.LastResult.Jumped);
            Assert.AreEqual(6.728f, mover.Velocity.y, 0.01f);
        }

        /// <summary>The game may have fewer frames than there are ticks, so it calls every second tick only.</summary>
        [UnityTest]
        public IEnumerator Jump_WhileItCannot_IsLost([Values] bool isFrozen, [Values(1, 2)] int ticksPerFrame)
        {
            void Lock(bool isLocked)
            {
                if (isFrozen)
                {
                    mover.Frozen = isLocked;
                }
                else
                {
                    mover.CanJump = !isLocked;
                }
            }

            yield return WaitTicks(3);

            // Before the lock, also one that is taken back before the next tick.
            mover.Jump();
            Lock(true);
            Lock(false);

            for (int i = 0; i < 4; i++)
            {
                yield return WaitTicks(1);
                Assert.IsFalse(mover.LastResult.Jumped, "from before");
            }

            Lock(true);

            for (int i = 0; i < 10; i++)
            {
                if (i % ticksPerFrame == 0)
                {
                    mover.Jump();
                }

                yield return WaitTicks(1);
                Assert.IsFalse(mover.LastResult.Jumped, "meanwhile");
            }

            mover.Jump();
            Lock(false);
            yield return WaitTicks(4);
            Assert.IsFalse(mover.LastResult.Jumped, "from meanwhile");
            Assert.IsTrue(mover.IsGrounded);

            mover.Jump();
            yield return WaitTicks(1);
            Assert.IsTrue(mover.LastResult.Jumped, "afterwards");
        }

        /// <summary>One script hits it, then another one ends the freeze, both before the next tick.</summary>
        [UnityTest]
        public IEnumerator Frozen_LosesWhatComesMeanwhile_AlsoRightBeforeItEnds()
        {
            yield return WaitTicks(3);
            mover.Frozen = true;
            yield return WaitTicks(2);
            mover.AddImpulse(Vector3.right * 8f);
            mover.AddAcceleration(Vector3.right * 400f);
            mover.Frozen = false;
            yield return WaitTicks(1);
            TestAssert.AreEqual(Vector3.zero, mover.Velocity, "velocity");
            mover.AddImpulse(Vector3.right * 8f);
            yield return WaitTicks(1);
            Assert.Greater(mover.Velocity.x, 7f, "afterwards");
        }

        [UnityTest]
        public IEnumerator Jump_InTheLastTicksOfADash_ComesRightAfterIt([Values(1, 4, 9)] int ticksBefore)
        {
            yield return WaitTicks(3);
            mover.BeginPhase(new VelocityPhase(Vector3.right, 10f, 0.2f, 4f));
            yield return WaitTicks(10 - ticksBefore);
            Assert.AreNotEqual(0, mover.ActivePhaseId);
            mover.Jump();

            for (int i = 0; i < 12; i++)
            {
                yield return WaitTicks(1);
                Assert.AreEqual(ticksBefore < 6 && i == ticksBefore, mover.LastResult.Jumped, $"tick {i}");
            }
        }

        [UnityTest]
        public IEnumerator Jump_AfterADashOffTheEdge_IsALateOne([Values(1, 4, 9)] int ticksAfter)
        {
            mover.Teleport(Origin + new Vector3(49.9f, 0.01f, 0f));
            yield return WaitTicks(3);
            Assert.IsTrue(mover.IsGrounded, "setup");
            mover.BeginPhase(new VelocityPhase(Vector3.right, 60f, 0.02f, 4f));
            yield return WaitTicks(1);
            Assert.IsFalse(mover.IsGrounded, "setup");
            yield return WaitTicks(ticksAfter - 1);
            mover.Jump();
            yield return WaitTicks(1);
            Assert.AreEqual(ticksAfter < 6, mover.LastResult.Jumped);
        }

        [UnityTest]
        public IEnumerator Teleport_MovesPivot_AndStaysThere()
        {
            yield return WaitTicks(3);
            mover.MoveInput = Vector3.right;
            yield return WaitTicks(10);
            mover.MoveInput = Vector3.zero;
            Vector3 target = Origin + new Vector3(-20f, 0.01f, 5f);

            mover.Teleport(target);
            TestAssert.AreEqual(target, mover.transform.position, "immediately", 1e-3f);
            yield return WaitTicks(5);

            TestAssert.AreEqual(target, mover.GetComponent<Rigidbody>().position, "after ticks", 0.02f);
            Assert.IsTrue(mover.IsGrounded);
        }

        [UnityTest]
        public IEnumerator DisabledMover_DoesNotBankAcceleration()
        {
            yield return WaitTicks(3);
            mover.enabled = false;
            Vector3 wind = Vector3.right * 58.23547f;
            for (int i = 0; i < 50; i++)
            {
                mover.AddAcceleration(wind);
            }
            mover.enabled = true;

            yield return WaitTicks(1);

            Assert.AreEqual(0f, mover.Velocity.x, 1e-3f);
        }

        [UnityTest]
        public IEnumerator CompoundBody_DoesNotHitItsOwnChildCollider()
        {
            yield return WaitTicks(3);
            GameObject child = new("Compound shape");
            child.transform.SetParent(mover.transform, false);
            child.transform.localPosition = new(0.62f, 1f, 0f);
            child.AddComponent<BoxCollider>().size = new(0.2f, 4f, 1f);
            Physics.SyncTransforms();

            mover.BeginPhase(TestPhase.Endless(Vector3.right, 25f, GravityMode.Ignore, false));
            yield return WaitTicks(1);

            Assert.AreEqual(25f, mover.Velocity.x, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Teleport_InvalidatesThePreviousSupportImmediately()
        {
            yield return WaitTicks(3);
            Assert.IsNotNull(mover.LastResult.Support);

            mover.Teleport(Origin + Vector3.up * 10f);

            Assert.IsFalse(mover.IsGrounded);
            Assert.IsNull(mover.LastResult.Support);
            Assert.AreEqual(Vector3.zero, mover.LastResult.ActualDisplacement);
        }

        [UnityTest]
        public IEnumerator Disabling_EndsThePhaseOnce()
        {
            mover.TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 1f, float.PositiveInfinity), 0, out int id);
            yield return WaitTicks(3);
            Assert.AreEqual(id, mover.ActivePhaseId);
            mover.AddImpulse(Vector3.right * 5f);
            mover.enabled = false;
            Assert.AreEqual(0, mover.ActivePhaseId);
            Assert.AreEqual(Vector3.zero, mover.Velocity);
            mover.enabled = true;
            yield return WaitTicks(2);
            Assert.AreEqual(id, mover.LastPhaseEnd.Id);
            Assert.AreEqual(PhaseEndReason.Disabled, mover.LastPhaseEnd.Reason);
            Assert.AreEqual(0f, mover.Velocity.x, 1e-4f);
        }

        [UnityTest]
        public IEnumerator Reenabling_StartsAtRest_WhereTheObjectIsNow()
        {
            yield return WaitTicks(3);
            mover.MoveInput = Vector3.right;
            yield return WaitTicks(10);
            mover.MoveInput = Vector3.zero;
            mover.enabled = false;
            Vector3 target = Origin + new Vector3(-20f, 0.01f, 5f);
            mover.transform.position = target;
            yield return WaitTicks(3);

            mover.enabled = true;
            yield return WaitTicks(3);

            TestAssert.AreEqual(target, mover.GetComponent<Rigidbody>().position, "position", 0.02f);
            TestAssert.AreEqual(Vector3.zero, mover.Velocity, "velocity");
        }

        [UnityTest]
        public IEnumerator Teleport_IsNotInterpolated()
        {
            yield return WaitTicks(3);
            mover.MoveInput = Vector3.right;
            yield return WaitTicks(20);
            Vector3 target = Origin + new Vector3(-30f, 0.01f, 0f);

            // Several tries, because frames and ticks line up differently each time.
            for (int i = 0; i < 10; i++)
            {
                yield return null;
                mover.Teleport(i % 2 == 0 ? target : Origin);
                yield return null;
                TestAssert.AreEqual(i % 2 == 0 ? target : Origin, mover.transform.position, "drawn position", 0.5f);
            }
        }

        private CharacterMover CreatePeer(Vector3 offset)
        {
            GameObject go = new("Peer");
            go.SetActive(false);
            go.transform.position = Origin + offset;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 2f;
            capsule.radius = 0.5f;
            capsule.center = new(0f, 1f, 0f);
            CharacterMover peer = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            Physics.SyncTransforms();
            return peer;
        }

        [UnityTest]
        public IEnumerator OpposingMovers_StaySeparated_AndDoNotJitter([Values(7f, 18f)] float speed)
        {
            CharacterMover peer = CreatePeer(new(3f, 0f, 0f));
            Rigidbody left = mover.GetComponent<Rigidbody>();
            Rigidbody right = peer.GetComponent<Rigidbody>();
            yield return WaitTicks(3);
            mover.BeginPhase(TestPhase.Endless(Vector3.right, speed, GravityMode.Ignore, false));
            peer.BeginPhase(TestPhase.Endless(Vector3.left, speed, GravityMode.Ignore, false));

            for (int i = 0; i < 30; i++)
            {
                float before = left.position.x;
                yield return WaitTicks(1);
                Assert.Greater(right.position.x - left.position.x, 0.999f, $"tick {i}");

                if (i > 20)
                {
                    Assert.AreEqual(before, left.position.x, 1e-3f, "must stand still once they touch");
                }
            }

            Object.Destroy(peer.gameObject);
        }

        [UnityTest]
        public IEnumerator Movement_IsInterpolated_BetweenTicks()
        {
            mover.MoveInput = Vector3.right;
            yield return WaitTicks(20);
            yield return null; // Right after a tick the transform is at the tick pose, ahead of what is drawn.

            for (int i = 0; i < 100; i++)
            {
                float before = mover.transform.position.x;
                yield return null;
                Assert.Greater(mover.transform.position.x, before, $"frame {i}");
            }
        }

        [DefaultExecutionOrder(100)]
        private sealed class LocalPhysicsStep : MonoBehaviour
        {
            public float SteppedTo;

            private void FixedUpdate()
            {
                gameObject.scene.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
                SteppedTo = GetComponent<Rigidbody>().position.x;
            }
        }

        /// <summary>The scene with its own physics steps from a FixedUpdate. No move may be half done by then.</summary>
        [UnityTest]
        public IEnumerator LocalPhysicsScene_NeverSeesAHalfDoneMove()
        {
            Scene scene = SceneManager.CreateScene("LocalPhysics", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            GameObject go = new("Local");
            SceneManager.MoveGameObjectToScene(go, scene);
            CharacterMover local = go.AddComponent<CharacterMover>();
            LocalPhysicsStep step = go.AddComponent<LocalPhysicsStep>();
            local.BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Ignore, false));
            yield return WaitTicks(2);

            for (int i = 0; i < 5; i++)
            {
                float before = step.SteppedTo;
                yield return WaitTicks(1);
                Assert.AreEqual(0.2f, step.SteppedTo - before, 1e-3f, "one step per tick");
                Assert.AreEqual(step.SteppedTo, go.GetComponent<Rigidbody>().position.x, 1e-3f, "not taken back afterwards");
            }

            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
