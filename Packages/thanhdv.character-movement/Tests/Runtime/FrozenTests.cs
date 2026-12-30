using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>A character that does nothing on its own account. Among others and on a deck that rolls: see the tests of these.</summary>
    public class FrozenTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float DeltaTime = 0.02f;
        private static readonly MovementInput Frozen = new() { Move = Vector3.right, Speed = 4f, Jump = true, Frozen = true };

        private MovementSimulation Create(Vector3 feet)
        {
            return new MovementSimulation(new KinematicMotor(PhysicsScene, Radius, Height, feet + Vector3.up * (Height * 0.5f + KinematicMotor.Skin)), Vector3.down * 20f);
        }

        [Test, Pairwise]
        public void StaysInPlace_AndIsAtRestAfterwards([Values(0f, 0.02f, 0.1f, 5f)] float height, [Values(0f, 30f, 60f)] float slope, [Values] bool isTurned)
        {
            Quaternion lean = Quaternion.Euler(0f, 0f, slope);
            CreateBox(lean * Vector3.down * 0.5f, new(40f, 1f, 10f), lean);
            MovementSimulation simulation = Create(Vector3.up * (height + (Radius + KinematicMotor.Skin) * (1f / Mathf.Cos(slope * Mathf.Deg2Rad) - 1f)));
            simulation.AddImpulse(new(4f, 3f, 1f));
            Vector3 place = simulation.Position;

            for (int i = 0; i < 25; i++)
            {
                simulation.AddAcceleration(new(50f, -10f, 0f));

                if (i % 5 == 0)
                {
                    simulation.AddImpulse(new(4f, -0.5f, 2f));
                }

                if (isTurned && height > 1f)
                {
                    Assert.AreEqual(TurnResult.Turned, simulation.Turn(Quaternion.Euler(0f, 0f, 3f * (i + 1)) * Vector3.up));
                }

                MovementResult result = simulation.Simulate(DeltaTime, Frozen);
                TestAssert.AreEqual(place, simulation.Position, $"tick {i}", 2e-4f);
                Assert.AreEqual(Vector3.zero, simulation.SelfVelocity);
                Assert.IsFalse(result.Jumped);
            }

            simulation.Gravity = Vector3.zero;
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "afterwards");
            TestAssert.AreEqual(place, simulation.Position, "afterwards", 1e-3f);
        }

        [Test]
        public void DropsTheVelocityItHad()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            simulation.AddImpulse(new(4f, -8f, 1f));
            simulation.Simulate(DeltaTime);
            Vector3 place = simulation.Position;

            simulation.Simulate(DeltaTime, Frozen);
            TestAssert.AreEqual(place, simulation.Position, "frozen");

            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Vector3.down * 0.4f, simulation.SelfVelocity, "it begins to fall");
        }

        [Test]
        public void GoesWithItsPlatform([Values(0, 1, 2)] int axis, [Values(-1f, 1f)] float sign)
        {
            BoxCollider deck = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = Create(Vector3.zero);
            simulation.Simulate(DeltaTime);
            Vector3 place = simulation.Position;
            Vector3 step = Vector3.zero;
            step[axis] = sign * 2f * DeltaTime;

            for (int i = 0; i < 50; i++)
            {
                deck.transform.position += step;
                Physics.SyncTransforms();
                simulation.Simulate(DeltaTime, Frozen, new[] { step });
                TestAssert.AreEqual(place + step * (i + 1), simulation.Position, $"tick {i}", 2e-3f);
                Assert.IsTrue(simulation.IsGrounded);
                Assert.AreEqual(Vector3.zero, simulation.SelfVelocity);
            }
        }

        /// <summary>The time of the phase goes on, so it has that much less of its way.</summary>
        [TestCase(0, 5, 0.9f)]
        [TestCase(3, 5, 0.9f)]
        [TestCase(5, 5, 0.9f)]
        [TestCase(5, 20, 0.9f)]
        [TestCase(0, 20, 0f)]
        public void Phase_LosesTheTime(int from, int count, float way)
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            simulation.AddImpulse(Vector3.forward * 3f);
            simulation.Simulate(DeltaTime, Frozen);
            float start = simulation.Position.x;
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 9f, 0.2f, float.PositiveInfinity, endOnContact: true));
            int ticks = 0;

            for (; simulation.ActivePhaseId != 0 && ticks < 50; ticks++)
            {
                simulation.Simulate(DeltaTime, ticks >= from && ticks < from + count ? Frozen : default);
            }

            Assert.AreEqual(10, ticks);
            Assert.AreEqual(way, simulation.Position.x - start, 1e-3f);
            Assert.AreEqual(id, simulation.LastPhaseEnd.Id);
            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
            TestAssert.AreEqual(from + count < 10 ? Vector3.right * 9f : Vector3.zero, simulation.SelfVelocity, "velocity");
        }

        /// <summary>It does not want to go anywhere then.</summary>
        [Test]
        public void Phase_DoesNotMeetAWall_ThatAPlatformTakesItTo()
        {
            CreateBox(new(0.92f, 50f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = Create(Vector3.up * 49f);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 6f, 0.2f, 0f, endOnContact: true));

            MovementResult result = simulation.Simulate(DeltaTime, Frozen, new[] { Vector3.right * 0.04f });

            Assert.Less(result.ActualDisplacement.x, 0.039f, "setup: reached");
            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(id, simulation.ActivePhaseId);
        }
    }
}
