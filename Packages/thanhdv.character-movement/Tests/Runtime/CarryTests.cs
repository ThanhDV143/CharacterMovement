using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Groups 3, 4 and the motor half of group 5: self velocity combined with carry.</summary>
    public class CarryTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.5f;
        private const float Height = 2f;
        private const float DeltaTime = 0.02f;
        private const float Tolerance = 0.01f;
        private static readonly Vector3 Gravity = new(0f, -9.81f, 0f);

        private KinematicMotor CreateMotor(Vector3 position)
        {
            return new KinematicMotor(PhysicsScene, Radius, Height, position);
        }

        // The capsule touches the wall when its center is at x = 0.
        private void CreateWallAtZero()
        {
            CreateBox(new(Radius + 0.5f, 0f, 0f), new(1f, 10f, 10f));
        }

        [Test]
        public void OpposedSelfAndCarry_CancelOut()
        {
            KinematicMotor motor = CreateMotor(Vector3.zero);
            MovementRequest request = new()
            {
                SelfVelocity = new(2f, 0f, 0f),
                TrackedIntent = Vector3.right,
                CarryDisplacements = new Vector3[] { new(-1f, 0f, 0f), new(-1f, 0f, 0f) },
            };

            MovementResult result = motor.Move(request, 1f);

            TestAssert.AreEqual(Vector3.zero, result.ActualDisplacement, "displacement");
            TestAssert.AreEqual(request.SelfVelocity, result.ResolvedVelocity, "velocity");
            Assert.IsFalse(result.IntentBlocked);
        }

        [Test]
        public void CarryAlone_IsStoppedByWall_WithoutTouchingVelocity()
        {
            CreateWallAtZero();
            KinematicMotor motor = CreateMotor(new(-1f, 0f, 0f));

            MovementResult result = motor.Move(new MovementRequest { CarryDisplacements = new Vector3[] { new(3f, 0f, 0f) } }, DeltaTime);

            TestAssert.AreEqual(Vector3.zero, motor.Position, "position", Tolerance);
            TestAssert.AreEqual(Vector3.zero, result.ResolvedVelocity, "velocity");
        }

        [Test]
        public void IntentAwayFromWall_IsNotBlocked_WhenCarryPushesIntoIt()
        {
            CreateWallAtZero();
            KinematicMotor motor = CreateMotor(new(-0.2f, 0f, 0f));
            MovementRequest request = new()
            {
                SelfVelocity = new(-1f, 0f, 0f),
                TrackedIntent = Vector3.left,
                CarryDisplacements = new Vector3[] { new(3f, 0f, 0f) },
            };

            MovementResult result = motor.Move(request, 1f);

            TestAssert.AreEqual(Vector3.zero, motor.Position, "position", Tolerance);
            TestAssert.AreEqual(request.SelfVelocity, result.ResolvedVelocity, "velocity");
            Assert.IsFalse(result.IntentBlocked);
        }

        [Test]
        public void ImpulsesAndVelocity_DoNotDependOnSubstepCount()
        {
            KinematicMotor motor = CreateMotor(Vector3.zero);
            MovementSimulation simulation = new(motor, Gravity);
            simulation.AddImpulse(new(1f, 0f, 0f));

            MovementResult result = simulation.Simulate(DeltaTime, carryDisplacements: new Vector3[8]);

            TestAssert.AreEqual(new(1f, -9.81f * DeltaTime, 0f), simulation.SelfVelocity, "velocity");
            TestAssert.AreEqual(simulation.SelfVelocity * DeltaTime, result.ActualDisplacement, "displacement");
        }

        [TestCase(0.1f, 0f)]
        [TestCase(0f, 0.1f)]
        [TestCase(0.1f, -0.1f)]
        public void MovingPlatform_CarriesRider_AndLeavesNoVelocityWhenItStops(float stepX, float stepY)
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(10f, 1f, 10f));
            KinematicMotor motor = CreateMotor(new(0f, 1f + KinematicMotor.Skin, 0f));
            MovementSimulation simulation = new(motor, Gravity);
            Vector3 step = new(stepX, stepY, 0f);
            Vector3 start = motor.Position;

            for (int i = 0; i < 20; i++)
            {
                platform.transform.position += step;
                Physics.SyncTransforms();
                MovementResult result = simulation.Simulate(DeltaTime, carryDisplacements: new[] { step * 0.5f, step * 0.5f });

                Assert.AreSame(platform, result.Support, $"support, tick {i}");
                TestAssert.AreEqual(start + step * (i + 1), motor.Position, $"position, tick {i}", Tolerance);
                TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, $"velocity, tick {i}");
            }

            Vector3 stopped = motor.Position;
            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(stopped, motor.Position, "position after stop", 1e-3f);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity after stop");
        }

        [Test]
        public void RisingPlatform_CarriesRiderOverNearbyStep()
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(3f, 0.14f, 0f), new(4f, 0.28f, 10f));
            KinematicMotor motor = CreateMotor(new(0.5f, 1f + KinematicMotor.Skin, 0f));
            platform.transform.position += new Vector3(0f, 0.5f, 0f);
            Physics.SyncTransforms();

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = new(100f, 0f, 0f),
                CarryDisplacements = new Vector3[] { new(0f, 0.5f, 0f) },
            }, DeltaTime);

            TestAssert.AreEqual(new(2.5f, 1.5f, 0f), motor.Position, "position", Tolerance);
            Assert.AreSame(platform, result.Support);
        }

        [Test]
        public void RisingPlatform_RiderStepsOntoStaticLedge()
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            BoxCollider ledge = CreateBox(new(3f, 0.15f, 0f), new(4f, 0.3f, 10f));
            KinematicMotor motor = CreateMotor(new(0.4f, 1f + KinematicMotor.Skin, 0f));
            platform.transform.position += new Vector3(0f, 0.1f, 0f);
            Physics.SyncTransforms();

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = new(100f, 0f, 0f),
                TrackedIntent = Vector3.right,
                CarryDisplacements = new Vector3[] { new(0f, 0.1f, 0f) },
            }, DeltaTime);

            TestAssert.AreEqual(new(2.4f, 1.3f, 0f), motor.Position, "position", Tolerance);
            Assert.AreSame(ledge, result.Support);
            Assert.IsFalse(result.IntentBlocked);
        }

        [Test]
        public void DescendingPlatform_CarriesRiderUnderOverhang()
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(1.75f, 2.253f, 0f), new(3f, 0.5f, 10f));
            KinematicMotor motor = CreateMotor(new(0f, 1f + KinematicMotor.Skin, 0f));
            Vector3 carry = new(0.3f, -0.009f, 0f);
            platform.transform.position += carry;
            Physics.SyncTransforms();

            MovementResult result = motor.Move(new MovementRequest { CarryDisplacements = new[] { carry } }, DeltaTime);

            TestAssert.AreEqual(carry, result.ActualDisplacement, "carry", 1e-3f);
            Assert.AreSame(platform, result.Support);
        }

        [Test]
        public void WallOverlap_IsCleared_WhenSelfMovementCancelsCarry()
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(1f, 1f, -5f), new(1f, 6f, 10f));
            KinematicMotor motor = CreateMotor(new(0.1f, 1f + KinematicMotor.Skin, -1f));
            Vector3[] carry = { new(-0.2f, 0f, 0f), new(0.05f, 0f, 0f) };
            platform.transform.position += carry[0] + carry[1];
            Physics.SyncTransforms();

            motor.Move(new MovementRequest { SelfVelocity = new(20f, 0f, 200f), CarryDisplacements = carry }, DeltaTime);

            TestAssert.AreEqual(new(0.245f, 1f + KinematicMotor.Skin, 3f), motor.Position, "position", 1e-3f);
        }

        [TestCase(0.2f)]
        [TestCase(1f)]
        public void CrushedCharacter_IsNotPushedThroughFloor(float floorThickness)
        {
            CreateBox(new(0f, -0.5f * floorThickness, 0f), new(20f, floorThickness, 20f));
            BoxCollider press = CreateBox(new(0f, 3f, 0f), new(4f, 1f, 4f));
            KinematicMotor motor = CreateMotor(new(0f, 1f + KinematicMotor.Skin, 0f));
            MovementSimulation simulation = new(motor, Gravity);

            for (int i = 0; i < 100; i++)
            {
                press.transform.position += new Vector3(0f, i < 50 ? -0.03f : 0.03f, 0f);
                Physics.SyncTransforms();
                simulation.Simulate(DeltaTime);
                Assert.Greater(motor.Position.y, 0.9f, $"tick {i}");
            }

            TestAssert.AreEqual(new(0f, 1f + KinematicMotor.Skin, 0f), motor.Position, "after the press lifts", Tolerance);
        }

        [Test]
        public void SmallMove_SurvivesSubdivision()
        {
            KinematicMotor motor = CreateMotor(Vector3.zero);
            MovementRequest request = new() { SelfVelocity = new(0.003f, 0f, 0f), CarryDisplacements = new Vector3[8] };

            MovementResult result = motor.Move(request, DeltaTime);

            TestAssert.AreEqual(new(0.00006f, 0f, 0f), result.ActualDisplacement, "displacement", 1e-7f);
        }

        // The second carry leaves the wall, so only the first substep is blocked.
        [Test]
        public void ObstructionInOneSubstep_BlocksIntentForTheTick()
        {
            CreateWallAtZero();
            KinematicMotor motor = CreateMotor(new(-0.2f, 0f, 0f));
            MovementRequest request = new()
            {
                SelfVelocity = new(2f, 0f, 0f),
                TrackedIntent = Vector3.right,
                CarryDisplacements = new Vector3[] { new(0.5f, 0f, 0f), new(-2f, 0f, 0f) },
            };

            MovementResult result = motor.Move(request, 1f);

            Assert.IsTrue(result.IntentBlocked);
            Assert.AreEqual(-2f, motor.Position.x, Tolerance);
        }

        /// <summary>
        /// Fixture 5E. Velocity lost at a collision stays lost in later substeps, so the second carry pulls the
        /// character to -0.5. Keeping it until the end of the tick would hold the character at 0.
        /// </summary>
        [Test]
        public void Fixture5E_VelocityIsResolvedAtTheCollision()
        {
            CreateWallAtZero();
            KinematicMotor motor = CreateMotor(new(-0.2f, 0f, 0f));
            MovementRequest request = new()
            {
                SelfVelocity = new(2f, 0f, 0f),
                TrackedIntent = Vector3.right,
                CarryDisplacements = new Vector3[] { new(0.5f, 0f, 0f), new(-0.5f, 0f, 0f) },
            };

            MovementResult result = motor.Move(request, 1f);

            Assert.AreEqual(-0.5f, motor.Position.x, Tolerance);
            TestAssert.AreEqual(Vector3.zero, result.ResolvedVelocity, "velocity");
            Assert.IsTrue(result.IntentBlocked);
        }

        [Test]
        public void Carry_DrivingIntoGround_KeepsUpwardPhase()
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = new(CreateMotor(new(0f, 1.035f, 0f)), Vector3.zero);
            VelocityPhase phase = TestPhase.Endless(Vector3.up, 2f, GravityMode.Ignore, true);
            int id = simulation.BeginPhase(phase);

            MovementResult result = simulation.Simulate(DeltaTime, carryDisplacements: new[] { Vector3.down * 0.08f, Vector3.zero });

            Assert.AreEqual(id, simulation.ActivePhaseId);
            Assert.AreEqual(phase, simulation.ActivePhase);
            Assert.AreEqual(2f, result.ResolvedVelocity.y, 1e-3f);
            Assert.AreEqual(1f + KinematicMotor.Skin + 0.02f, simulation.Position.y, 2e-3f);
        }

        [Test]
        public void Carry_IntoStepEdge_KeepsUpwardSelfVelocity()
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(2f, 0.125f, 0f), new(4f, 0.25f, 10f));
            KinematicMotor motor = CreateMotor(new(-0.42f, 1.17f, 0f));

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = Vector3.up * 2f,
                CarryDisplacements = new[] { Vector3.right * 0.4f, Vector3.zero },
            }, DeltaTime);

            Assert.AreEqual(2f, result.ResolvedVelocity.y, 1e-3f);
        }

        [Test]
        public void Carry_OntoGroundBelowSlantedCeiling_KeepsNoVelocityIntoTheCeiling()
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            Quaternion rotation = Quaternion.Euler(0f, 0f, -30f);
            Vector3 normal = rotation * Vector3.down;
            Vector3 face = Vector3.up * (1.5f + KinematicMotor.Skin) - normal * (0.54f + KinematicMotor.Skin);
            CreateBox(face - normal * 0.5f, new(10f, 1f, 10f), rotation);
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, 1.02f, 0f), new KinematicMotorSettings { StepHeight = 0f });

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = new(6f, 4f, 0f),
                CarryDisplacements = new[] { Vector3.down * 0.15f },
            }, DeltaTime);

            Assert.GreaterOrEqual(Vector3.Dot(result.ResolvedVelocity, normal), -1e-3f);
        }
    }
}
