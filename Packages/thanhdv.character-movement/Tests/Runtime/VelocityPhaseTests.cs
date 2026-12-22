using System;
using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Group 1, and the phase half of group 5.</summary>
    public class VelocityPhaseTests : PhysicsSceneTestBase
    {
        private const float DeltaTime = 0.02f;
        private static readonly Vector3 Gravity = new(0f, -10f, 0f);

        private MovementSimulation CreateSimulation(Vector3 position, Vector3 gravity)
        {
            return new MovementSimulation(new KinematicMotor(PhysicsScene, 0.5f, 2f, position), gravity);
        }

        [Test]
        public void ImpulseAlongPhase_LastsOneTick()
        {
            MovementSimulation simulation = CreateSimulation(Vector3.zero, Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Ignore, false));
            simulation.AddImpulse(new(-4f, 0f, 0f));

            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(new(6f, 0f, 0f), simulation.SelfVelocity, "first tick");

            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(new(10f, 0f, 0f), simulation.SelfVelocity, "second tick");
        }

        [Test]
        public void ImpulseAcrossPhase_Persists()
        {
            MovementSimulation simulation = CreateSimulation(Vector3.zero, Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Ignore, false));
            simulation.AddImpulse(new(0f, 0f, 3f));

            for (int i = 0; i < 5; i++)
            {
                simulation.Simulate(DeltaTime);
                TestAssert.AreEqual(new(10f, 0f, 3f), simulation.SelfVelocity, $"tick {i}");
            }
        }

        [TestCase(GravityMode.Apply, -1f)]
        [TestCase(GravityMode.Ignore, 0f)]
        public void GravityMode_DecidesWhetherGravityAccumulates(GravityMode mode, float expectedY)
        {
            MovementSimulation simulation = CreateSimulation(Vector3.zero, Gravity);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, mode, false));

            for (int i = 0; i < 5; i++)
            {
                simulation.Simulate(DeltaTime);
            }

            TestAssert.AreEqual(new(10f, expectedY, 0f), simulation.SelfVelocity, "velocity");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BlockedPhase_EndsOnlyWithContactCondition(bool endOnContact)
        {
            CreateBox(new(1f, 0f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = CreateSimulation(new(-0.2f, 0f, 0f), Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 2f, GravityMode.Ignore, endOnContact));

            // Fixture 5E: blocked in substep 1, pulled away in substep 2.
            MovementResult result = simulation.Simulate(1f, carryDisplacements: new Vector3[] { new(0.5f, 0f, 0f), new(-0.5f, 0f, 0f) });

            Assert.IsTrue(result.IntentBlocked);
            Assert.AreEqual(endOnContact, simulation.ActivePhaseId == 0);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity");
        }

        [Test]
        public void NegativeSpeed_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new VelocityPhase(Vector3.right, -2f, 1f, 0f));
        }

        [Test]
        public void GroundedPhase_OnFloor_DoesNotEndOnContact()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
            MovementSimulation simulation = CreateSimulation(new(0f, 1f + KinematicMotor.Skin, 0f), Gravity);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Apply, true));

            for (int i = 0; i < 20; i++)
            {
                simulation.Simulate(DeltaTime);
            }

            Assert.AreNotEqual(0, simulation.ActivePhaseId);
            TestAssert.AreEqual(new(10f, 0f, 0f), simulation.SelfVelocity, "velocity");
        }

        [Test]
        public void CancelledDownwardMove_DoesNotEndPhaseOnFloor()
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = CreateSimulation(
                new(0f, 1f + KinematicMotor.Skin, 0f), Vector3.zero);
            simulation.Simulate(DeltaTime);
            VelocityPhase phase = TestPhase.Endless(Vector3.down, 2f, GravityMode.Ignore, true);
            int id = simulation.BeginPhase(phase);
            simulation.AddImpulse(Vector3.up * 2f);

            MovementResult result = simulation.Simulate(DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(id, simulation.ActivePhaseId);
            Assert.AreEqual(phase, simulation.ActivePhase);
        }

        [Test]
        public void DownwardPhase_EndsOnUphillSlope_EvenWhenTheVelocityPointsUp()
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, 30f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(-normal * 0.5f, new(100f, 1f, 20f), rotation);
            MovementSimulation simulation = CreateSimulation(new(0f, 0.5f + (0.5f + KinematicMotor.Skin) / normal.y, 0f), Vector3.zero);
            Vector3 velocity = new(6f, -2f, 0f);
            simulation.BeginPhase(TestPhase.Endless(velocity, velocity.magnitude, GravityMode.Ignore, true));
            simulation.AddImpulse(Vector3.up * 3f);

            Assert.IsTrue(simulation.Simulate(DeltaTime).IntentBlocked);
            Assert.AreEqual(0, simulation.ActivePhaseId);
        }

        /// <summary>The part of the phase that a surface turns aside must not be added on top of the phase again.</summary>
        [Test]
        public void Phase_SlidingAlongSurface_DoesNotSpeedUp([Values(false, true)] bool ramp)
        {
            Vector3 phaseVelocity = ramp ? new(6f, 5f, 0f) : new(6f, 0f, 6f);
            Vector3 start;

            if (ramp)
            {
                Quaternion rotation = Quaternion.Euler(0f, 0f, 45f);
                Vector3 normal = rotation * Vector3.up;
                CreateBox(-normal * 0.5f, new(100f, 1f, 20f), rotation);
                start = new(0f, 0.5f + (0.5f + KinematicMotor.Skin) / normal.y, 0f);
            }
            else
            {
                CreateBox(new(1f + KinematicMotor.Skin, 0f, 0f), new(1f, 10f, 100f));
                start = Vector3.zero;
            }

            MovementSimulation simulation = CreateSimulation(start, Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(phaseVelocity, phaseVelocity.magnitude, GravityMode.Ignore, false));
            float first = simulation.Simulate(DeltaTime).ActualDisplacement.magnitude;
            float last = 0f;

            for (int i = 0; i < 20; i++)
            {
                last = simulation.Simulate(DeltaTime).ActualDisplacement.magnitude;
            }

            Assert.AreEqual(first, last, 1e-3f);
        }

        [Test]
        public void Phase_KeepsSidewaysSpeed_WhileSlidingAlongWall()
        {
            CreateBox(new(1f + KinematicMotor.Skin, 0f, 0f), new(1f, 10f, 100f));
            MovementSimulation simulation = CreateSimulation(Vector3.zero, Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Ignore, false));
            simulation.AddImpulse(Vector3.forward * 3f);

            for (int i = 0; i < 20; i++)
            {
                simulation.Simulate(DeltaTime);
            }

            TestAssert.AreEqual(new(0f, 0f, 3f), simulation.SelfVelocity, "velocity");
        }

        [Test]
        public void Phase_KeepsSidewaysSpeed_WhenOnlyTheCarryHitsTheWall()
        {
            CreateBox(new(1.02f, 0f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = CreateSimulation(Vector3.zero, Vector3.zero);
            Vector3 axis = new Vector3(-1f, 0f, 1f).normalized;
            Vector3 impulse = new Vector3(1f, 0f, 1f).normalized * 4f;
            simulation.BeginPhase(TestPhase.Endless(axis, 8f, GravityMode.Ignore, false));
            simulation.AddImpulse(impulse);

            simulation.Simulate(DeltaTime, carryDisplacements: new[] { Vector3.right * 0.15f });
            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(axis * 8f + impulse, simulation.SelfVelocity, "velocity", 1e-3f);
        }
    }
}
