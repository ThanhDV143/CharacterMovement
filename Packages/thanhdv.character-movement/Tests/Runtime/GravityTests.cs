using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Gravity that changes, pulls aside, is none at all or points up.</summary>
    public class GravityTests : PhysicsSceneTestBase
    {
        private const float DeltaTime = 0.02f;

        private MovementSimulation CreateGrounded(LocomotionSettings settings = null)
        {
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 200f));
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, 0.4f, 1.8f, new(0f, 0.9f + KinematicMotor.Skin, 0f)), Vector3.down * 20f, settings);
            simulation.Simulate(DeltaTime);
            Assert.IsTrue(simulation.IsGrounded, "setup");
            return simulation;
        }

        [TestCase(10f, 0f)]
        [TestCase(39f, 0f)]
        [TestCase(50f, 10f)]
        public void PullAside_OnTheGround_MovesOnlyWhatIsTooWeakToHold(float aside, float acceleration)
        {
            MovementSimulation simulation = CreateGrounded();
            Vector3 start = simulation.Position;
            simulation.Gravity = new(aside, -20f, 0f);

            for (int i = 0; i < 100; i++)
            {
                MovementResult result = simulation.Simulate(DeltaTime);
                Assert.IsFalse(result.Jumped);
            }

            Assert.AreEqual(2f * acceleration, simulation.SelfVelocity.x, 0.04f * acceleration + 1e-4f);
            Assert.AreEqual(2f * acceleration, simulation.Position.x - start.x, 0.04f * acceleration + 1e-3f);
            Assert.IsTrue(simulation.IsGrounded);
        }

        [Test]
        public void PullAside_InTheAir_IsAFall([Values(30, 50, 120)] int rate)
        {
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, 0.4f, 1.8f, Vector3.zero), Vector3.zero, new() { AirDeceleration = 0f })
            {
                Gravity = Vector3.right * 20f,
            };

            for (int i = 0; i < rate; i++)
            {
                simulation.Simulate(1f / rate);
            }

            TestAssert.AreEqual(Vector3.right * 20f, simulation.SelfVelocity, "velocity", 1e-2f);
        }

        /// <summary>Only along the ground it pulls it nowhere that it could jump off from.</summary>
        [Test]
        public void PullAsideOnly_DoesNotJump()
        {
            MovementSimulation simulation = CreateGrounded();
            simulation.Gravity = Vector3.right * 20f;
            Assert.IsFalse(simulation.Simulate(DeltaTime, new() { Jump = true }).Jumped);
        }

        [Test]
        public void NoGravity_StandsAndWalks_ButDoesNotJump()
        {
            MovementSimulation simulation = CreateGrounded();
            simulation.Gravity = Vector3.zero;

            for (int i = 0; i < 50; i++)
            {
                MovementResult result = simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 4f, Jump = true });
                Assert.IsFalse(result.Jumped);
                Assert.IsTrue(simulation.IsGrounded);
            }

            TestAssert.AreEqual(Vector3.right * 4f, simulation.SelfVelocity, "velocity");

            // The game may push it off by itself.
            simulation.AddImpulse(Vector3.up * 4f);
            simulation.Simulate(DeltaTime);
            float height = simulation.Position.y;

            for (int i = 0; i < 50; i++)
            {
                simulation.Simulate(DeltaTime);
            }

            Assert.AreEqual(4f, simulation.Position.y - height, 1e-2f);
        }

        [Test]
        public void PullUp_TakesItOffTheGroundAtOnce([Values(30, 50, 120)] int rate)
        {
            MovementSimulation simulation = CreateGrounded();
            simulation.Gravity = Vector3.up * 5f;

            MovementResult result = simulation.Simulate(1f / rate, new() { Jump = true });

            Assert.IsFalse(result.Jumped);
            Assert.IsFalse(simulation.IsGrounded);
            Assert.AreEqual(5f / rate, simulation.SelfVelocity.y, 1e-3f);
        }

        [Test]
        public void Jump_IsAsHighUnderEveryPull([Values(5f, 20f, 60f)] float pull)
        {
            MovementSimulation simulation = CreateGrounded();
            simulation.Gravity = Vector3.down * pull;
            float start = simulation.Position.y;
            float highest = start;

            for (int i = 0; i < 100; i++)
            {
                simulation.Simulate(DeltaTime, new() { Jump = i == 0 });
                highest = Mathf.Max(highest, simulation.Position.y);
            }

            Assert.AreEqual(1.2f, highest - start, 0.02f);
        }

        [Test]
        public void WhatIsNotFinite_IsIgnored()
        {
            MovementSimulation simulation = CreateGrounded();
            simulation.Gravity = new(0f, float.NaN, 0f);
            simulation.Gravity = new(0f, float.NegativeInfinity, 0f);
            Assert.AreEqual(Vector3.down * 20f, simulation.Gravity);
        }
    }
}
