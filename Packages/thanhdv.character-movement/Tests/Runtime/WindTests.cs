using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>
    /// With response 3, a wind of 13.74 m/s matches the ground deceleration of 40 m/s².
    /// </summary>
    public class WindTests : PhysicsSceneTestBase
    {
        private const float DeltaTime = 0.02f;
        private const float Response = 3f;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);
        private static readonly Vector3 Standing = new(0f, 1f + KinematicMotor.Skin, 0f);

        private MovementSimulation CreateSimulation(Vector3 position)
        {
            LocomotionSettings settings = new() { GroundAcceleration = 50f, GroundDeceleration = 40f, AirAcceleration = 15f, AirDeceleration = 4f };
            return new MovementSimulation(new KinematicMotor(PhysicsScene, 0.5f, 2f, position), Gravity, settings);
        }

        private MovementSimulation CreateGrounded()
        {
            CreateBox(new(0f, -0.5f, 0f), new(1000f, 1f, 1000f));
            MovementSimulation simulation = CreateSimulation(Standing);
            simulation.Simulate(DeltaTime);
            return simulation;
        }

        private static void Blow(MovementSimulation simulation, Vector3 wind, int ticks, Vector3 move = default)
        {
            for (int i = 0; i < ticks; i++)
            {
                simulation.AddAcceleration(Wind.GetAcceleration(simulation.SelfVelocity, wind, Response, DeltaTime));
                simulation.Simulate(DeltaTime, new MovementInput { Move = move });
            }
        }

        [Test]
        public void LightWind_DoesNotMoveStandingCharacter()
        {
            MovementSimulation simulation = CreateGrounded();

            Blow(simulation, new(8f, 0f, 0f), 200);
            TestAssert.AreEqual(Standing, simulation.Position, "position", 1e-3f);

            // The wind is there all the same: it helps a character that starts walking.
            Blow(simulation, new(8f, 0f, 0f), 1, Vector3.right);
            Assert.Greater(simulation.SelfVelocity.x, 1.4f, "calm air gives 1");
        }

        [Test]
        public void StrongWind_PushesStandingCharacter_AndStrongerWindPushesFaster()
        {
            MovementSimulation simulation = CreateGrounded();

            Blow(simulation, new(18f, 0f, 0f), 200);
            float strong = simulation.SelfVelocity.x;
            Blow(simulation, new(25f, 0f, 0f), 200);
            float stronger = simulation.SelfVelocity.x;

            Assert.Greater(strong, 2f);
            Assert.Greater(stronger, strong + 5f);
            Assert.IsTrue(simulation.IsGrounded);
        }

        [Test]
        public void LightWind_MovesAirborneCharacter()
        {
            MovementSimulation simulation = CreateSimulation(new(0f, 1000f, 0f));

            Blow(simulation, new(8f, 0f, 0f), 200);

            Assert.Greater(simulation.SelfVelocity.x, 5f);
            Assert.Less(simulation.SelfVelocity.x, 8f, "wind must not push faster than itself");
        }

        [Test]
        public void StrongWind_SlowsWalkingAgainstIt()
        {
            MovementSimulation simulation = CreateGrounded();

            Blow(simulation, new(15f, 0f, 0f), 200, Vector3.left);

            Assert.That(simulation.SelfVelocity.x, Is.InRange(-2.3f, -2f), "calm air gives -4");
        }

        [Test]
        public void Updraft_LiftsCharacter_OnlyWhenStrongerThanGravity()
        {
            MovementSimulation simulation = CreateGrounded();

            Blow(simulation, new(0f, 6f, 0f), 50);
            Assert.IsTrue(simulation.IsGrounded, "18 m/s² against 20");
            Assert.AreEqual(Standing.y, simulation.Position.y, 1e-3f);

            Blow(simulation, new(0f, 12f, 0f), 50);
            Assert.IsFalse(simulation.IsGrounded);
            Assert.Greater(simulation.Position.y, Standing.y + 1f);
        }

        [Test]
        public void Momentum_RemainsInAir_AfterLeavingWind()
        {
            MovementSimulation simulation = CreateSimulation(new(0f, 1000f, 0f));
            Blow(simulation, new(20f, 0f, 0f), 100);
            float speed = simulation.SelfVelocity.x;

            simulation.Simulate(DeltaTime);

            Assert.AreEqual(speed - 4f * DeltaTime, simulation.SelfVelocity.x, 1e-3f);
        }

        [Test]
        public void Wind_NeverSlowsFasterCharacter()
        {
            Assert.AreEqual(Vector3.zero, Wind.GetAcceleration(new(30f, 0f, 0f), new(20f, 0f, 0f), Response, DeltaTime));
            Assert.AreEqual(Vector3.zero, Wind.GetAcceleration(new(30f, 0f, 0f), Vector3.zero, Response, DeltaTime));
        }
    }
}
