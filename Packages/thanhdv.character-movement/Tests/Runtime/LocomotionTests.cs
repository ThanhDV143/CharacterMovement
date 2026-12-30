using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    public class LocomotionTests : PhysicsSceneTestBase
    {
        private const float DeltaTime = 0.02f;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);
        private static readonly Vector3 Standing = new(0f, 1f + KinematicMotor.Skin, 0f);
        private static readonly LocomotionSettings Settings = new()
        {
            GroundAcceleration = 50f,
            GroundDeceleration = 40f,
            AirAcceleration = 15f,
            AirDeceleration = 4f,
            JumpHeight = 1.2f,
        };

        private static readonly MovementInput Sprint = new() { Move = Vector3.right, Speed = 7f };

        private MovementSimulation CreateSimulation(Vector3 position)
        {
            return new MovementSimulation(new KinematicMotor(PhysicsScene, 0.5f, 2f, position), Gravity, Settings);
        }

        private MovementSimulation CreateGrounded()
        {
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 200f));
            MovementSimulation simulation = CreateSimulation(Standing);
            simulation.Simulate(DeltaTime);
            Assert.IsTrue(simulation.IsGrounded, "setup: must be grounded");
            return simulation;
        }

        private static void Run(MovementSimulation simulation, MovementInput input, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                simulation.Simulate(DeltaTime, input);
            }
        }

        /// <summary>How a game slows a character: half of the input counts in the air as well, another speed only from the ground on.</summary>
        [TestCase(0.5f, 6f, 5.2f, 3f)]
        [TestCase(1f, 3f, 6f, 6f)]
        public void HalfTheInput_SlowsInTheAirAsWell(float move, float speed, float soon, float late)
        {
            MovementSimulation simulation = CreateSimulation(Standing + Vector3.up * 50f);
            CreateBox(new(0f, 49.5f, 0f), new(8f, 1f, 8f));
            Run(simulation, new() { Move = Vector3.right, Speed = 6f }, 10);
            Assert.AreEqual(6f, simulation.SelfVelocity.x, 1e-3f, "setup");
            simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 6f, Jump = true });
            Assert.Greater(simulation.SelfVelocity.y, 1f, "setup: jumps");

            Run(simulation, new() { Move = Vector3.right * move, Speed = speed }, 1);
            Assert.AreEqual(move < 1f ? 5.92f : 6f, simulation.SelfVelocity.x, 1e-3f, "at once");
            Run(simulation, new() { Move = Vector3.right * move, Speed = speed }, 9);
            Assert.AreEqual(soon, simulation.SelfVelocity.x, 1e-3f);
            Run(simulation, new() { Move = Vector3.right * move, Speed = speed }, 40);
            Assert.AreEqual(late, simulation.SelfVelocity.x, 1e-3f);
            Assert.IsFalse(simulation.IsGrounded, "setup");
        }

        [Test]
        public void HalfTheInput_IsHalfTheSpeedOnASlope([Values(-30f, 0f, 30f)] float slope)
        {
            Quaternion lean = Quaternion.Euler(0f, 0f, slope);
            CreateBox(lean * Vector3.down * 0.5f, new(60f, 1f, 10f), lean);
            MovementSimulation simulation = CreateSimulation(Vector3.up * (0.5f + (0.5f + KinematicMotor.Skin) / Mathf.Cos(slope * Mathf.Deg2Rad)));
            float[] ways = new float[2];

            for (int i = 0; i < 2; i++)
            {
                MovementInput input = new() { Move = Vector3.right * (i == 0 ? 1f : 0.5f), Speed = 6f };
                Run(simulation, input, 20);
                Vector3 from = simulation.Position;
                Run(simulation, input, 10);
                ways[i] = (simulation.Position - from).magnitude;
            }

            Assert.AreEqual(1.2f, ways[0], 1e-3f);
            Assert.AreEqual(0.6f, ways[1], 1e-3f);
        }

        [TestCase(false, 4f)]
        [TestCase(true, 7f)]
        public void Walk_AcceleratesToSpeed_ThenBrakesToRest(bool sprint, float speed)
        {
            MovementSimulation simulation = CreateGrounded();
            MovementInput input = new() { Move = Vector3.right, Speed = sprint ? 7f : 4f };

            simulation.Simulate(DeltaTime, input);
            TestAssert.AreEqual(new(1f, 0f, 0f), simulation.SelfVelocity, "first tick: 50 * 0.02");

            Run(simulation, input, 20);
            TestAssert.AreEqual(new(speed, 0f, 0f), simulation.SelfVelocity, "full speed");

            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(new(speed - 0.8f, 0f, 0f), simulation.SelfVelocity, "braking: 40 * 0.02");

            Run(simulation, default, 20);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "rest");
        }

        [Test]
        public void Move_IsClamped_AndIgnoresUp()
        {
            MovementSimulation simulation = CreateGrounded();

            Run(simulation, new MovementInput { Move = new(5f, 3f, 5f), Speed = 4f }, 30);

            Assert.AreEqual(4f, simulation.SelfVelocity.magnitude, 1e-3f);
            Assert.AreEqual(0f, simulation.SelfVelocity.y, 1e-3f);
        }

        [TestCase(0.02f)]
        [TestCase(0.005f)]
        public void Jump_ReachesJumpHeight_AtAnyTickRate(float deltaTime)
        {
            MovementSimulation simulation = CreateGrounded();
            float highest = 0f;
            simulation.Simulate(deltaTime, new MovementInput { Jump = true });

            for (float time = 0f; time < 1.5f; time += deltaTime)
            {
                highest = Mathf.Max(highest, simulation.Position.y - Standing.y);
                simulation.Simulate(deltaTime);
            }

            Assert.AreEqual(1.2f, highest, 0.01f);
            Assert.IsTrue(simulation.IsGrounded, "must land");
        }

        [Test]
        public void Jump_InAir_DoesNothing()
        {
            MovementSimulation simulation = CreateGrounded();
            MovementInput jump = new() { Jump = true };

            simulation.Simulate(DeltaTime, jump);
            float speed = simulation.SelfVelocity.y;
            simulation.Simulate(DeltaTime, jump);

            Assert.AreEqual(speed - 20f * DeltaTime, simulation.SelfVelocity.y, 1e-3f);
        }

        [Test]
        public void AirControl_IsWeakerThanGroundControl()
        {
            MovementSimulation simulation = CreateSimulation(new(0f, 100f, 0f));

            simulation.Simulate(DeltaTime, new MovementInput { Move = Vector3.right, Speed = 4f });

            Assert.AreEqual(15f * DeltaTime, simulation.SelfVelocity.x, 1e-4f);
        }

        [Test]
        public void Locomotion_IsSuspended_DuringPhase()
        {
            MovementSimulation simulation = CreateGrounded();
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, GravityMode.Apply, false));
            simulation.AddImpulse(new(0f, 0f, 3f));

            Run(simulation, new MovementInput { Move = Vector3.left, Jump = true, Speed = 4f }, 5);

            TestAssert.AreEqual(new(10f, 0f, 3f), simulation.SelfVelocity, "velocity");
        }

        [Test]
        public void Teleport_DropsMotion()
        {
            MovementSimulation simulation = CreateGrounded();
            Run(simulation, new MovementInput { Move = Vector3.right, Speed = 4f }, 10);
            simulation.AddImpulse(Vector3.up * 5f);

            simulation.Teleport(new(50f, 30f, 0f));

            TestAssert.AreEqual(new(50f, 30f, 0f), simulation.Position, "position");
            Assert.IsFalse(simulation.IsGrounded);
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Gravity * DeltaTime, simulation.SelfVelocity, "velocity");
        }

        [Test]
        public void UphillSprintJump_SeparatesFromTheSlope()
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, 45f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(-normal * 0.5f, new(100f, 1f, 100f), rotation);
            MovementSimulation simulation = CreateSimulation(
                new(0f, 0.5f + (0.5f + KinematicMotor.Skin) / normal.y, 0f));
            MovementInput sprint = new() { Move = Vector3.right, Speed = 7f };
            simulation.Simulate(DeltaTime);
            Run(simulation, sprint, 10);
            Assert.IsTrue(simulation.IsGrounded);
            Vector3 start = simulation.Position;

            sprint.Jump = true;
            MovementResult result = simulation.Simulate(DeltaTime, sprint);

            Assert.Greater(Vector3.Dot(simulation.Position - start, normal), 0.02f);
            Assert.IsNull(result.Support);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Jump_UsesSupportAtTickStart(bool removeFloorAfterSampling)
        {
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = CreateSimulation(Standing);
            if (removeFloorAfterSampling)
            {
                simulation.Simulate(DeltaTime);
                Assert.IsTrue(simulation.IsGrounded);
                floor.transform.position += Vector3.down * 5f;
                Physics.SyncTransforms();
            }

            simulation.Simulate(DeltaTime, new MovementInput { Jump = true });

            Assert.AreEqual(removeFloorAfterSampling ? -0.4f : 6.728203f,
                simulation.SelfVelocity.y, 1e-3f);
        }

        [TestCase(false, 1f)]
        [TestCase(true, 6.2f)]
        public void Jump_KeepsGroundControl_InTheTakeoffTick(bool running, float expectedSpeed)
        {
            MovementSimulation simulation = CreateGrounded();
            Run(simulation, running ? Sprint : default, 20);
            MovementInput jump = running ? default : Sprint;
            jump.Jump = true;

            simulation.Simulate(DeltaTime, jump);

            TestAssert.AreEqual(new(expectedSpeed, 6.728f, 0f), simulation.SelfVelocity, "takeoff", 1e-3f);
        }

        private MovementSimulation CreateRunningUphill(float angle, bool keepClimbSpeed, float airAcceleration = 15f)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, angle);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(-normal * 0.5f, new(200f, 1f, 20f), rotation);
            Vector3 start = new(0f, 0.5f + (0.5f + KinematicMotor.Skin) / normal.y, 0f);
            MovementSimulation simulation = new(
                new KinematicMotor(PhysicsScene, 0.5f, 2f, start), Gravity, new LocomotionSettings { KeepClimbSpeed = keepClimbSpeed, AirAcceleration = airAcceleration });
            Run(simulation, Sprint, 20);
            Assert.IsTrue(simulation.IsGrounded, "setup");
            return simulation;
        }

        [Test]
        public void Run_CountsSpeedAlongTheSlope([Values(20f, 45f)] float angle, [Values(0f, 60f, 90f, 180f)] float heading)
        {
            MovementSimulation simulation = CreateRunningUphill(angle, true);
            MovementInput input = new() { Move = Quaternion.Euler(0f, heading, 0f) * Vector3.right, Speed = 7f };
            Run(simulation, input, 20);

            Vector3 moved = simulation.Simulate(DeltaTime, input).ActualDisplacement;

            Assert.AreEqual(7f * DeltaTime, moved.magnitude, 1e-4f, "speed");
            Assert.AreEqual(0f, Vector3.Angle(input.Move, Vector3.ProjectOnPlane(moved, Vector3.up)), 0.1f, "heading");
        }

        [Test]
        public void Jump_PressedAgainstWall_OnSlope_IsNotHigher()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            CreateBox(simulation.Position + Vector3.right * 1.02f, new(1f, 30f, 20f));
            Run(simulation, Sprint, 20);
            MovementInput jump = Sprint;
            jump.Jump = true;

            simulation.Simulate(DeltaTime, jump);

            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f);
        }

        [Test]
        public void Jump_OffSlope_LimitsSteeringUphill_OnlyWhileRising()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            MovementInput jump = Sprint;
            jump.Jump = true;
            simulation.Simulate(DeltaTime, jump);
            Run(simulation, Sprint, 5);
            Assert.AreEqual(7f * Mathf.Cos(45f * Mathf.Deg2Rad), simulation.SelfVelocity.x, 1e-3f, "uphill");

            for (int i = 0; simulation.SelfVelocity.y > 2f && i < 100; i++)
            {
                simulation.Simulate(DeltaTime, Sprint);
            }

            Assert.IsFalse(simulation.IsGrounded);
            Assert.Greater(simulation.SelfVelocity.x, 5.5f, "once it no longer rises from the slope");
        }

        [TestCase(90f)]
        [TestCase(180f)]
        public void Jump_OffSlope_SteersFreely_SidewaysAndBack(float heading)
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true, 1000f);
            MovementInput jump = Sprint;
            jump.Jump = true;
            simulation.Simulate(DeltaTime, jump);
            Vector3 direction = Quaternion.Euler(0f, heading, 0f) * Vector3.right;

            simulation.Simulate(DeltaTime, new MovementInput { Move = direction, Speed = 7f });

            Assert.AreEqual(7f, Vector3.Dot(simulation.SelfVelocity, direction), 1e-3f);
        }

        [Test]
        public void Jump_StartingToRunUphill_AddsTheSpeedGainedAtTakeoff()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            Run(simulation, default, 20);
            MovementInput jump = Sprint;
            jump.Jump = true;

            MovementResult result = simulation.Simulate(DeltaTime, jump);

            TestAssert.AreEqual(new(1f, 7.728f, 0f), simulation.SelfVelocity, "1 m/s forward is 1 m/s of climb", 1e-3f);
            TestAssert.AreEqual(simulation.SelfVelocity, result.ResolvedVelocity, "result");
        }

        [Test]
        public void Jump_CancelledByDownwardImpulse_StaysOnTheGround()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            Run(simulation, default, 20);
            simulation.AddImpulse(Vector3.down * 6.728204f);
            MovementInput jump = Sprint;
            jump.Jump = true;

            simulation.Simulate(DeltaTime, jump);

            Assert.IsTrue(simulation.IsGrounded);
            TestAssert.AreEqual(Vector3.right, simulation.SelfVelocity, "velocity", 1e-3f);
        }

        [Test]
        public void Jump_StartingToRunUphill_BrushingWallBeside_KeepsTheSpeedGained()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            Run(simulation, default, 20);
            CreateBox(simulation.Position + Vector3.forward * 1.006f, new(10f, 10f, 1f));
            simulation.AddImpulse(Vector3.forward * 0.5f);
            MovementInput jump = Sprint;
            jump.Jump = true;

            simulation.Simulate(DeltaTime, jump);

            TestAssert.AreEqual(new(1f, 7.728f, 0f), simulation.SelfVelocity, "velocity", 1e-3f);
        }

        [Test]
        public void Jump_IntoSlantedCeiling_LeavesNoVelocityIntoIt()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            Run(simulation, default, 20);
            Quaternion rotation = Quaternion.Euler(0f, 0f, 45f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(simulation.Position + Vector3.up * 0.5f + normal * 1.03f, new(10f, 1f, 10f), rotation);

            simulation.Simulate(DeltaTime, new MovementInput { Jump = true });

            Assert.Greater(simulation.SelfVelocity.x, 3f, "setup: turned aside by the ceiling");
            Assert.AreEqual(0f, Vector3.Dot(simulation.SelfVelocity, normal), 1e-3f);
        }

        /// <summary>The two surfaces only take the sideways speed away. The climb speed then must not push into the upper one.</summary>
        [Test]
        public void Jump_IntoCreaseUnderCeiling_LeavesNoVelocityIntoIt()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            Run(simulation, default, 20);
            Vector3 across = new Vector3(6.728204f, -1f, 0f).normalized;
            Vector3 ceiling = (Vector3.forward + across).normalized;
            Vector3 wall = (Vector3.forward - across).normalized;
            CreateBox(simulation.Position + Vector3.up * 0.5f - ceiling * 1.01f, new(10f, 1f, 10f), Quaternion.FromToRotation(Vector3.up, ceiling));
            CreateBox(simulation.Position - Vector3.up * 0.5f - wall * 1.02f, new(10f, 1f, 10f), Quaternion.FromToRotation(Vector3.up, wall));
            simulation.AddImpulse(Vector3.back * 2f);
            MovementInput jump = Sprint;
            jump.Jump = true;

            simulation.Simulate(DeltaTime, jump);

            Assert.Greater(simulation.SelfVelocity.z, -1e-3f, "setup: stopped by the crease");
            Assert.Greater(simulation.SelfVelocity.y, 6.7f, "setup: still rising");
            Assert.GreaterOrEqual(Vector3.Dot(simulation.SelfVelocity, ceiling), -1e-3f);
        }

        // Two faces that are too steep to stand on meet in a line along z through the origin.
        private MovementSimulation CreateAboveTrough(float leftAngle, float rightAngle, float descent)
        {
            Quaternion tilt = Quaternion.Euler(descent, 0f, 0f);

            foreach (float angle in new[] { -leftAngle, rightAngle })
            {
                Quaternion rotation = tilt * Quaternion.Euler(0f, 0f, angle);
                CreateBox(rotation * new Vector3(Mathf.Sign(angle) * 10f, -0.5f, 0f), new(20f, 1f, 60f), rotation);
            }

            return CreateSimulation(Vector3.up * 8f);
        }

        [TestCase(60f, 60f)]
        [TestCase(85f, 85f)]
        [TestCase(55f, 75f)]
        [TestCase(55f, 89.9f)]
        public void Trough_ReportsWedged_UntilPushedOut(float leftAngle, float rightAngle)
        {
            MovementSimulation simulation = CreateAboveTrough(leftAngle, rightAngle, 0f);
            Run(simulation, default, 60);

            foreach (Vector3 move in new[] { Vector3.zero, Vector3.right, Vector3.left, Vector3.forward })
            {
                for (int i = 0; i < 20; i++)
                {
                    MovementResult result = simulation.Simulate(DeltaTime, new MovementInput { Move = move, Jump = true, Speed = 4f }, new Vector3[2]);
                    Assert.IsTrue(result.Wedged, $"move {move}, tick {i}");
                    Assert.IsFalse(simulation.IsGrounded);
                }
            }

            simulation.AddImpulse(Vector3.up * 5f);

            Assert.IsFalse(simulation.Simulate(DeltaTime).Wedged, "pushed out");
            Assert.Greater(simulation.SelfVelocity.y, 4f);
        }

        [TestCase(60f, 60f, 20f)]
        [TestCase(60f, 60f, 5f)]
        [TestCase(60f, 5f, 0f)]
        public void Trough_ThatLeadsDown_OrCanBeStoodOn_IsNotWedged(float leftAngle, float rightAngle, float descent)
        {
            MovementSimulation simulation = CreateAboveTrough(leftAngle, rightAngle, descent);
            Vector3 start = simulation.Position;

            for (int i = 0; i < 60; i++)
            {
                Assert.IsFalse(simulation.Simulate(DeltaTime, new MovementInput { Move = Vector3.forward, Speed = 4f }).Wedged, $"tick {i}");
            }

            Assert.IsTrue(simulation.IsGrounded || simulation.Position.z > start.z + 0.5f);
        }

        [Test]
        public void SlidingDownSteepSlope_IsNotWedged()
        {
            CreateBox(Vector3.down * 0.5f, new(60f, 1f, 20f), Quaternion.Euler(0f, 0f, 60f));
            MovementSimulation simulation = CreateSimulation(Vector3.up * 2.5f);

            for (int i = 0; i < 60; i++)
            {
                Assert.IsFalse(simulation.Simulate(DeltaTime, Sprint).Wedged, $"tick {i}");
            }

            Assert.Less(simulation.Position.y, 0f);
        }

        [Test]
        public void KeepClimbSpeed_SwitchedOffInTheAir_FreesTheSteering()
        {
            LocomotionSettings settings = new();
            CreateBox(Vector3.down * 0.5f, new(200f, 1f, 20f), Quaternion.Euler(0f, 0f, 45f));
            MovementSimulation simulation = new(
                new KinematicMotor(PhysicsScene, 0.5f, 2f, Vector3.up * 1.2f), Gravity, settings);
            Run(simulation, Sprint, 40);
            MovementInput jump = Sprint;
            jump.Jump = true;
            simulation.Simulate(DeltaTime, jump);
            float before = simulation.SelfVelocity.x;

            settings.KeepClimbSpeed = false;
            simulation.Simulate(DeltaTime, Sprint);

            Assert.AreEqual(before + 15f * DeltaTime, simulation.SelfVelocity.x, 1e-3f);
        }

        [TestCase(0f)]
        [TestCase(20f)]
        [TestCase(30f)]
        [TestCase(45f)]
        public void Jump_RunningUphill_IsAsHighAboveTheSlope_AsOnFlatGround(float angle)
        {
            MovementSimulation simulation = CreateRunningUphill(angle, true);
            float slope = Mathf.Tan(angle * Mathf.Deg2Rad);
            float ground = simulation.Position.y - simulation.Position.x * slope;
            MovementInput jump = Sprint;
            jump.Jump = true;
            simulation.Simulate(DeltaTime, jump);
            float highest = 0f;
            int ticks = 0;

            for (; !simulation.IsGrounded && ticks < 100; ticks++)
            {
                highest = Mathf.Max(highest, simulation.Position.y - simulation.Position.x * slope - ground);
                simulation.Simulate(DeltaTime, Sprint);
            }

            Assert.AreEqual(1.2f, highest, 0.01f);
            Assert.That(ticks, Is.InRange(31, 35), "grounded as soon as it lands");
        }

        [Test]
        public void Jump_WithoutClimbSpeed_IsLimitedToJumpHeight()
        {
            MovementSimulation simulation = CreateRunningUphill(20f, false);
            MovementInput jump = Sprint;
            jump.Jump = true;

            simulation.Simulate(DeltaTime, jump);

            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f, "same as on flat ground");
        }

        [Test]
        public void Jump_SwallowedBySlope_LeavesNothingBehind()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, false);
            MovementInput jump = new() { Move = Vector3.right, Speed = 7f, Jump = true };

            simulation.Simulate(DeltaTime, jump);
            float lastRise = 0f;
            for (int i = 0; !simulation.IsGrounded && i < 100; i++)
            {
                lastRise = simulation.SelfVelocity.y;
                simulation.Simulate(DeltaTime, Sprint);
            }

            Assert.Greater(lastRise, 1f, "setup: the slope must catch it while it still rises");
            Assert.AreEqual(0f, simulation.SelfVelocity.y, 1e-3f);

            Run(simulation, default, 20);
            simulation.Simulate(DeltaTime, new MovementInput { Jump = true });
            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f, "the next jump is a normal one");
        }

        [Test]
        public void Updraft_LiftsCharacter_RunningUphill()
        {
            MovementSimulation simulation = CreateRunningUphill(20f, true);

            for (int i = 0; i < 50; i++)
            {
                simulation.AddAcceleration(GetWindAcceleration(simulation.SelfVelocity, Vector3.up * 14f, 3f, DeltaTime));
                simulation.Simulate(DeltaTime, Sprint);
            }

            Assert.IsFalse(simulation.IsGrounded);
        }

        [Test]
        public void Updraft_WithUphillWind_LiftsCharacterOffTheSlope()
        {
            MovementSimulation simulation = CreateRunningUphill(45f, true);
            Run(simulation, default, 20);
            simulation.AddAcceleration(new(150f, 50f, 0f));

            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(new(2.2f, 2.8f, 0f), simulation.SelfVelocity, "up 0.6 after gravity, climb 2.2", 1e-3f);
        }

        [TestCase(-0.1f)]
        [TestCase(0.1f)]
        public void Jump_WorksOnMovingPlatform_AlreadyAtItsEndPose(float rise)
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = CreateSimulation(Standing);
            simulation.Simulate(DeltaTime);
            platform.transform.position += Vector3.up * rise;
            Physics.SyncTransforms();

            simulation.Simulate(DeltaTime, new MovementInput { Jump = true }, new[] { Vector3.up * rise });

            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f);
        }

        [Test]
        public void Jump_SeparatesFromSlope_WithUphillImpulseInTheSameTick()
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, 45f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(-normal * 0.5f, new(100f, 1f, 20f), rotation);
            MovementSimulation simulation = CreateSimulation(new(0f, 0.5f + (0.5f + KinematicMotor.Skin) / normal.y, 0f));
            simulation.Simulate(DeltaTime);
            simulation.AddImpulse(Vector3.right * 10f);

            MovementResult result = simulation.Simulate(DeltaTime, new MovementInput { Jump = true });

            Assert.Greater(Vector3.Dot(result.ActualDisplacement, normal), 0.02f);
        }

        [Test]
        public void Jump_WorksOnPlatform_WhenSomethingBlocksTheCarry()
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            Vector3 carry = Vector3.right * 0.2f;
            Quaternion rotation = Quaternion.Euler(0f, 0f, 75f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(Standing + carry - Vector3.up * 0.5f - normal * 0.95f, new(4f, 1f, 20f), rotation);
            MovementSimulation simulation = CreateSimulation(Standing);
            Assert.AreSame(platform, simulation.Simulate(DeltaTime).Support, "setup");
            platform.transform.position += carry;
            Physics.SyncTransforms();

            MovementResult result = simulation.Simulate(DeltaTime, new MovementInput { Jump = true }, new[] { carry });

            Assert.Greater(result.ActualDisplacement.y, 0.08f);
        }

        [Test]
        public void Jump_IgnoresSlopeBehindWall_WhenTheWallBlocksTheCarry()
        {
            CreateBox(new(0f, -0.5f, -10f), new(20f, 1f, 20f));
            CreateBox(new(0f, 2f, 0f), new(20f, 10f, 0.04f));
            Quaternion rotation = Quaternion.Euler(0f, 0f, 20f);
            Vector3 normal = rotation * Vector3.up;
            float offset = 0.5f + KinematicMotor.Skin - (0.5f + KinematicMotor.Skin) / normal.y;
            CreateBox(new Vector3(0f, offset, 5.1f) - normal * 0.5f, new(20f, 1f, 10f), rotation);
            MovementSimulation simulation = CreateSimulation(new(0f, 1f + KinematicMotor.Skin, -0.6f));
            simulation.AddImpulse(Vector3.right * 7f);

            simulation.Simulate(DeltaTime, new MovementInput { Jump = true }, new[] { Vector3.forward * 1.25f });

            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f);
        }

        [Test]
        public void Jump_UsesPlatform_NotSlopeLeftBehind()
        {
            BoxCollider platform = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 1.5f));
            Quaternion rotation = Quaternion.Euler(0f, 0f, 20f);
            Vector3 normal = rotation * Vector3.up;
            float slopeY = 0.5f - (0.5f + KinematicMotor.Skin) / normal.y;
            CreateBox(Vector3.up * slopeY - normal * 0.5f, new(20f, 1f, 0.8f), rotation);
            MovementSimulation simulation = CreateSimulation(Standing);
            Assert.AreSame(platform, simulation.Simulate(DeltaTime).Support, "setup");
            Vector3 carry = Vector3.forward * 2f;
            platform.transform.position += carry;
            Physics.SyncTransforms();
            simulation.AddImpulse(Vector3.right * 7f);

            simulation.Simulate(DeltaTime, new MovementInput { Jump = true }, new[] { carry });

            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f);
        }

        [Test]
        public void Jump_NeedsGround_OnThisSideOfTheWallThatBlocksTheCarry()
        {
            CreateBox(new(0f, 2f, 0f), new(20f, 10f, 0.04f));
            CreateBox(new(0f, -0.5f, 5.1f), new(20f, 1f, 10f));
            MovementSimulation simulation = CreateSimulation(Standing + Vector3.back * 0.6f);

            simulation.Simulate(DeltaTime, new MovementInput { Jump = true }, new[] { Vector3.forward * 1.25f });

            Assert.LessOrEqual(simulation.SelfVelocity.y, 0f);
        }

        [TestCase(7f, 4f)]
        [TestCase(4f, 7f)]
        public void SpeedInTheAir_IsTheOneOfTheTakeoff(float onGround, float inAir)
        {
            MovementSimulation simulation = CreateGrounded();
            Run(simulation, new() { Move = Vector3.right, Speed = onGround }, 25);
            simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = onGround, Jump = true });
            int ticks = 0;

            for (; !simulation.IsGrounded && ticks < 100; ticks++)
            {
                Assert.AreEqual(onGround, simulation.SelfVelocity.x, 1e-3f, $"tick {ticks}");
                simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = inAir });
            }

            Assert.Greater(ticks, 30);
            Run(simulation, new() { Move = Vector3.right, Speed = inAir }, 20);
            Assert.AreEqual(inAir, simulation.SelfVelocity.x, 1e-3f, "on the ground again");
        }

        [Test, Pairwise]
        public void SteepBank_IsNotClimbed_BySteering(
            [Values(51f, 52f, 60f, 75f, 85f)] float angle, [Values(-9.81f, -20f)] float pull, [Values(30, 50, 120, 240)] int rate, [Values(0f, 45f)] float heading)
        {
            Quaternion lean = Quaternion.Euler(0f, 0f, angle);
            Vector3 normal = lean * Vector3.up, uphill = lean * Vector3.right;
            CreateBox(-normal * 0.5f, new(200f, 1f, 200f), lean);
            Vector3 start = normal * (0.5f + 1e-4f) + Vector3.up * 0.5f;
            MovementSimulation simulation = new(new(PhysicsScene, 0.5f, 2f, start), new(0f, pull, 0f), Settings);
            MovementInput input = new() { Move = Quaternion.Euler(0f, heading, 0f) * Vector3.right, Speed = 7f };
            float highest = 0f;

            for (int i = 0; i < 2 * rate; i++)
            {
                simulation.Simulate(1f / rate, input);
                highest = Mathf.Max(highest, Vector3.Dot(simulation.Position - start, uphill));
            }

            // As without any steering: that is what gravity pulls along the face in two seconds.
            float slide = -0.5f * pull * Mathf.Sin(angle * Mathf.Deg2Rad) * 4f;
            Assert.Less(highest, 1e-3f);
            Assert.Greater(Vector3.Dot(start - simulation.Position, uphill), 0.95f * slide);
            Assert.AreEqual(heading == 0f ? 0f : -7f * Mathf.Sin(heading * Mathf.Deg2Rad), simulation.SelfVelocity.z, 0.5f, "free to steer along the bank");
        }

        [Test]
        public void Wall_IsReached_BySteeringInTheAir([Values(0.006f, 0.008f, 0.016f, 0.04f)] float gap, [Values(30, 50, 120)] int rate)
        {
            CreateBox(new(1f + gap, 0f, 0f), new(1f, 2000f, 10f));
            MovementSimulation simulation = CreateSimulation(new(0f, 500f, 0f));

            for (int i = 0; i < rate / 2; i++)
            {
                simulation.Simulate(1f / rate, new() { Move = Vector3.right, Speed = 4f });
            }

            Assert.That(gap - simulation.Position.x, Is.InRange(0f, KinematicMotor.Skin + 6e-4f));
        }

        [Test]
        public void LateJump_CountsWithTheGroundItWasLeftOn_NotWithOneItWasPushedOff()
        {
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = CreateSimulation(Standing);
            Run(simulation, new() { Move = Vector3.right, Speed = 4f }, 20);
            floor.enabled = false;
            Quaternion lean = Quaternion.Euler(0f, 0f, 30f);
            BoxCollider ramp = CreateBox(new Vector3(simulation.Position.x, -0.08f, 0f) + lean * Vector3.down * 0.5f, new(20f, 1f, 20f), lean);

            MovementResult result = simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 4f });
            Assert.AreSame(ramp, result.Support, "setup: ends on the ramp");
            simulation.EndContact(simulation.SelfVelocity, null, Vector3.up, ref result);
            ramp.enabled = false;
            simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 4f, Jump = true, JumpsLate = true });

            Assert.AreEqual(6.728f, simulation.SelfVelocity.y, 1e-3f, "no climb from the ramp");
        }

        /// <summary>What one wall leaves of the walk leads back along the other one, from one side to the other in turn.</summary>
        [Test, Pairwise]
        public void Corner_IsRestedIn_WithoutShaking([Values(60f, 90f, 91f, 100f, 120f, 150f)] float corner, [Values(0f, 5f)] float aside, [Values(1f, 4f)] float speed)
        {
            MovementSimulation simulation = CreateGrounded();

            foreach (float side in new[] { 1f, -1f })
            {
                Quaternion along = Quaternion.Euler(0f, side * 0.5f * corner, 0f);
                CreateBox(new Vector3(3f, 1f, 0f) + along * new Vector3(-3f, 0f, side * 0.25f), new(6f, 2f, 0.5f), along);
            }

            MovementInput input = new() { Move = Quaternion.Euler(0f, aside, 0f) * Vector3.right, Speed = speed };
            Run(simulation, input, 300);

            for (int i = 0; i < 20; i++)
            {
                Vector3 before = simulation.Position;
                simulation.Simulate(DeltaTime, input);
                Assert.Less((simulation.Position - before).magnitude, 1e-4f, $"tick {i} at {before:F4}");
                Assert.Less(simulation.SelfVelocity.magnitude, 0.01f);
            }

            Assert.AreEqual(3f - (0.5f + KinematicMotor.Skin) / Mathf.Sin(0.5f * corner * Mathf.Deg2Rad), simulation.Position.x, 0.01f, "in the corner");
        }

        /// <summary>The slope leads up where the walk goes, and down along the wall.</summary>
        [Test]
        public void WallOnASlope_IsFollowedDown_WhereTheWalkLeadsUp([Values(0.1f, 0.15f, 0.2f)] float aside)
        {
            Vector3 normal = new Vector3(-0.6f, 1f, 0.45f).normalized;
            Quaternion slope = Quaternion.FromToRotation(Vector3.up, normal);
            CreateBox(slope * Vector3.down * 0.5f, new(40f, 1f, 40f), slope);
            CreateBox(new(1.505f, 0f, 0f), new(2f, 40f, 40f));
            KinematicMotor motor = new(PhysicsScene, 0.5f, 2f, new(0f, (0.5f + KinematicMotor.Skin) / normal.y + 0.5f, 0f));
            Vector3 walk = new Vector3(1f, 0f, aside) * 4f;

            for (int i = 0; i < 20; i++)
            {
                motor.Move(new MovementRequest { SelfVelocity = walk }, DeltaTime);
            }

            Assert.AreEqual(walk.z * DeltaTime * 20f, motor.Position.z, 0.01f);
        }

        /// <summary>The fall turns into a way up the slope, in a corner of two walls or not.</summary>
        [Test]
        public void Landing_OnASlope_GoesOnUphill([Values(20f, 40f)] float angle, [Values] bool isAlongAWall)
        {
            Quaternion slope = Quaternion.Euler(0f, 0f, angle);
            CreateBox(slope * Vector3.down * 0.5f, new(40f, 1f, 40f), slope);

            if (isAlongAWall)
            {
                CreateBox(new(0f, 0f, 1.505f), new(40f, 40f, 2f));
            }

            KinematicMotor motor = new(PhysicsScene, 0.5f, 2f, new(0f, 0.5f + (0.5f + KinematicMotor.Skin) / Mathf.Cos(angle * Mathf.Deg2Rad) + 0.02f, 0f));
            motor.Move(new MovementRequest { SelfVelocity = new(4f, -10f, isAlongAWall ? 1f : 0f) }, DeltaTime);
            Assert.AreEqual(4f * DeltaTime, motor.Position.x, 0.01f);
            Assert.Greater(motor.Position.y, 0.5f + (0.5f + KinematicMotor.Skin) / Mathf.Cos(angle * Mathf.Deg2Rad), "uphill");
        }
    }
}
