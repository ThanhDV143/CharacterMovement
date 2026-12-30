using System;
using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>How a phase begins, how long it lasts, what may replace it and what is left of it.</summary>
    public class PhaseTimingTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float DeltaTime = 0.02f;
        private const float Forever = float.PositiveInfinity;
        private const uint Hit = 1;
        private const uint Dash = 2;
        private static readonly Vector3 Gravity = Vector3.down * 20f;

        private MovementSimulation Create(Vector3 feet, Vector3? gravity = null)
        {
            return new MovementSimulation(new KinematicMotor(PhysicsScene, Radius, Height, feet + Vector3.up * (Height * 0.5f + KinematicMotor.Skin)), gravity ?? Gravity);
        }

        private static int RunToEnd(MovementSimulation simulation, float deltaTime, int limit = 100)
        {
            int ticks = 0;

            while (simulation.ActivePhaseId != 0 && ticks < limit)
            {
                simulation.Simulate(deltaTime);
                ticks++;
            }

            return ticks;
        }

        private static void AssertEnd(int id, PhaseEndReason reason, MovementSimulation simulation)
        {
            Assert.AreEqual(id, simulation.LastPhaseEnd.Id);
            Assert.AreEqual(reason, simulation.LastPhaseEnd.Reason);
        }

        [TestCase(0.2f, 30, 6)]
        [TestCase(0.2f, 50, 10)]
        [TestCase(0.2f, 60, 12)]
        [TestCase(0.25f, 30, 8)]
        [TestCase(0.25f, 50, 13)]
        [TestCase(0.25f, 60, 15)]
        [TestCase(0.005f, 50, 1)]
        public void Duration_GivesTheSameDistanceAtAnyTickRate(float duration, int rate, int expectedTicks)
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            float start = simulation.Position.x;
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, duration, 4f));

            Assert.AreEqual(expectedTicks, RunToEnd(simulation, 1f / rate));

            Assert.AreEqual(18f * duration, simulation.Position.x - start, 1e-3f);
            AssertEnd(id, PhaseEndReason.Elapsed, simulation);
            Assert.AreEqual(4f, simulation.SelfVelocity.x, 1e-3f, "left");
        }

        [Test]
        public void Duration_MayBeInfinite()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 1f, Forever, 0f));

            Assert.AreEqual(100, RunToEnd(simulation, DeltaTime));
            Assert.AreEqual(id, simulation.ActivePhaseId);
            Assert.IsTrue(simulation.EndPhase(id));
            AssertEnd(id, PhaseEndReason.Canceled, simulation);
            Assert.AreEqual(0f, simulation.SelfVelocity.x, 1e-4f);
        }

        private void CreateRamp(float degrees)
        {
            CreateBox(new(-2f, -2f, 0f), new(6f, 4f, 4f));
            Quaternion lean = Quaternion.Euler(0f, 0f, degrees);
            CreateBox(new Vector3(1f, 0f, 0f) + lean * new Vector3(10f, -0.5f, 0f), new(20f, 1f, 4f), lean);
        }

        [Test, Pairwise]
        public void Distance_IsExactOnTheGround([Values("flat", "step", "stairs")] string course, [Values(30, 50, 60)] int rate, [Values] GravityMode gravity)
        {
            CreateBox(new(0f, -2f, 0f), new(30f, 4f, 4f));

            for (int i = 0; i < (course == "flat" ? 0 : course == "step" ? 1 : 10); i++)
            {
                CreateBox(new(11f + i * 0.3f, 0.2f * i - 1.8f, 0f), new(20f, 4f, 4f));
            }

            float deltaTime = 1f / rate;
            MovementSimulation simulation = Create(Vector3.zero);
            simulation.Simulate(deltaTime);
            Vector3 start = simulation.Position;
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 2.35f / 18f, 0f, gravity, endOnContact: true));

            RunToEnd(simulation, deltaTime);

            AssertEnd(id, PhaseEndReason.Elapsed, simulation);
            TestAssert.AreEqual(Vector3.right * 2.35f, Vector3.ProjectOnPlane(simulation.Position - start, Vector3.up), "way", 1e-3f);
            Assert.IsTrue(simulation.IsGrounded);
        }

        /// <summary>As for walking, the speed counts along the surface: up, down or across a slope the way is as long as on the flat.</summary>
        [Test, Pairwise]
        public void Distance_CountsAlongASlope([Values(30f, 45f)] float degrees, [Values("up", "down", "across")] string way, [Values(30, 50, 60)] int rate,
            [Values] GravityMode gravity)
        {
            CreateRamp(degrees);
            float tan = Mathf.Tan(degrees * Mathf.Deg2Rad);
            float x = way == "down" ? 6f : 3f;
            MovementSimulation simulation = Create(new(x, (x - 1f) * tan + 0.3f, 0f));

            for (int i = 0; i < 30; i++)
            {
                simulation.Simulate(1f / 60f);
            }

            Assert.IsTrue(simulation.IsGrounded);
            Vector3 direction = way == "up" ? Vector3.right : way == "down" ? Vector3.left : Vector3.forward;
            Vector3 start = simulation.Position;

            // Not a whole number of ticks at any rate: the last one is partial.
            int id = simulation.BeginPhase(new VelocityPhase(direction, 2f / 0.235f, 0.235f, 0f, gravity, endOnContact: true));

            RunToEnd(simulation, 1f / rate);

            AssertEnd(id, PhaseEndReason.Elapsed, simulation);
            Quaternion lean = Quaternion.Euler(0f, 0f, degrees);
            TestAssert.AreEqual(way == "across" ? Vector3.forward * 2f : lean * direction * 2f, simulation.Position - start, "way", 1e-3f);
            Assert.IsTrue(simulation.IsGrounded);
        }

        /// <summary>
        /// The tick in which it reaches the slope goes on as on the flat, as walking does: the part of it on the slope is longer.
        /// From the next tick on the speed counts along the slope.
        /// </summary>
        [Test]
        public void Distance_OntoASlope_IsLongerByOneTickAtMost([Values(30f, 45f)] float degrees, [Values(30, 50, 60)] int rate, [Values] GravityMode gravity)
        {
            CreateRamp(degrees);
            float deltaTime = 1f / rate;
            MovementSimulation simulation = Create(Vector3.zero);
            simulation.Simulate(deltaTime);
            Vector3 start = simulation.Position;
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 2.35f / 18f, 0f, gravity, endOnContact: true));

            RunToEnd(simulation, deltaTime);

            AssertEnd(id, PhaseEndReason.Elapsed, simulation);
            Assert.IsTrue(simulation.IsGrounded);

            // The centre goes along the flat up to where the capsule meets the slope, then along the slope.
            float angle = degrees * Mathf.Deg2Rad;
            float meets = 1f - Radius * Mathf.Tan(angle * 0.5f);
            float way = meets - start.x + (simulation.Position.x - meets) / Mathf.Cos(angle);
            Assert.GreaterOrEqual(way, 2.35f - 1e-3f);
            Assert.LessOrEqual(way, 2.35f + 18f * deltaTime * (1f / Mathf.Cos(angle) - 1f) + 1e-3f);
        }

        /// <summary>An impulse lifts it off the slope in the same tick: in the air the phase has its full speed.</summary>
        [Test]
        public void Speed_IsFull_WhenAnImpulseLiftsItOffASlope()
        {
            CreateRamp(45f);
            MovementSimulation simulation = Create(new(3f, 2.3f, 0f));

            for (int i = 0; i < 30; i++)
            {
                simulation.Simulate(1f / 60f);
            }

            Assert.IsTrue(simulation.IsGrounded);
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 10f, Forever, 0f));
            simulation.AddImpulse(Vector3.up * 20f);

            simulation.Simulate(1f / 30f);

            Assert.IsFalse(simulation.IsGrounded);
            Assert.AreEqual(10f, simulation.SelfVelocity.x, 1e-3f);
        }

        /// <summary>
        /// It leaves the slope only where it would at either speed, along the slope or full. Up: a push down keeps it on the ground at
        /// the speed along the slope, though at the full one it would leave. Down: a lift that only the speed along the slope would
        /// leave by is taken up by the ground, as at the full speed.
        /// </summary>
        [Test]
        public void Phase_LeavesASlope_OnlyWhereItWouldAtEitherSpeed([Values(2f, -2f)] float tilt, [Values(1f, 0.5f)] float ticks)
        {
            CreateRamp(45f);
            MovementSimulation simulation = Create(new(6f, 5.3f, 0f));

            for (int i = 0; i < 30; i++)
            {
                simulation.Simulate(1f / 60f);
            }

            Assert.IsTrue(simulation.IsGrounded);
            Vector3 drive = new(-10f, tilt, 0f);
            // Half a tick: the phase ends in it, and the push is half as strong, so the speeds are as in a whole tick, halved.
            simulation.BeginPhase(new VelocityPhase(drive, drive.magnitude, ticks < 1f ? ticks / 30f : Forever, float.PositiveInfinity));
            simulation.AddImpulse(Vector3.down * (Mathf.Sign(tilt) * 1.7f * ticks));
            Vector3 start = simulation.Position;

            simulation.Simulate(1f / 30f);

            Assert.IsTrue(simulation.IsGrounded);
            Vector3 downhill = Quaternion.Euler(0f, 0f, 45f) * Vector3.left;
            TestAssert.AreEqual(downhill * (10f / 30f * ticks), simulation.Position - start, "way", 1e-3f);

            // It leaves the phase as fast along the slope as it went.
            if (ticks < 1f)
            {
                Assert.AreEqual(-10f * Mathf.Cos(45f * Mathf.Deg2Rad), simulation.SelfVelocity.x, 1e-2f, $"of {simulation.SelfVelocity:F3}");
            }
        }

        /// <summary>A drive that tilts up a little, but that gravity keeps on the ground, counts along the slope like any other.</summary>
        [Test]
        public void Distance_CountsAlongASlope_WhenGravityKeepsATiltedDriveDown([Values(30, 50, 60)] int rate)
        {
            CreateRamp(30f);
            MovementSimulation simulation = Create(new(6f, 5f * Mathf.Tan(30f * Mathf.Deg2Rad) + 0.3f, 0f));

            for (int i = 0; i < 30; i++)
            {
                simulation.Simulate(1f / 60f);
            }

            Vector3 direction = new Vector3(-1f, 0.02f, 0f).normalized;
            Vector3 start = simulation.Position;
            int id = simulation.BeginPhase(new VelocityPhase(direction, 2f / 0.235f, 0.235f, 0f, GravityMode.Apply, endOnContact: true));

            for (int i = 0; simulation.ActivePhaseId != 0; i++)
            {
                Assert.Less(i, 100, "ticks");
                simulation.Simulate(1f / rate);
                Assert.IsTrue(simulation.IsGrounded);
            }

            AssertEnd(id, PhaseEndReason.Elapsed, simulation);
            Vector3 downhill = Quaternion.Euler(0f, 0f, 30f) * Vector3.left;
            TestAssert.AreEqual(downhill * (2f * -direction.x), simulation.Position - start, "way", 1e-3f);
        }

        [Test]
        public void Distance_IsExactOnADeck([Values(30, 50, 60)] int rate, [Values(0, 1, 2)] int axis, [Values(-1f, 1f)] float sign)
        {
            float deltaTime = 1f / rate;
            BoxCollider deck = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = Create(Vector3.zero);
            simulation.Simulate(deltaTime);
            Vector3 step = Vector3.zero;
            step[axis] = sign * 2f * deltaTime;
            Vector3 start = simulation.Position - deck.transform.position;
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 2.35f / 18f, 0f, endOnContact: true));

            for (int i = 0; i < Mathf.CeilToInt(2.35f / 18f * rate); i++)
            {
                deck.transform.position += step;
                Physics.SyncTransforms();
                simulation.Simulate(deltaTime, default, new[] { step });
            }

            TestAssert.AreEqual(start + Vector3.right * 2.35f, simulation.Position - deck.transform.position, "on the deck", 1e-3f);
            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
        }

        [TestCase(EntryVelocity.Keep, 18f, -10.4f, 2f)]
        [TestCase(EntryVelocity.DropVertical, 18f, 0f, 2f)]
        [TestCase(EntryVelocity.Drop, 18f, 0f, 0f)]
        public void EntryVelocity_DecidesWhatIsKeptAcross(EntryVelocity entry, float x, float y, float z)
        {
            MovementSimulation simulation = CreateFalling();

            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f, entryVelocity: entry));
            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(new(x, y, z), simulation.SelfVelocity, "velocity", 1e-3f);
        }

        /// <summary>Falls at 10.4 m/s and drifts at (4, 0, 2).</summary>
        private MovementSimulation CreateFalling()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f, Vector3.zero);
            simulation.BeginPhase(new VelocityPhase(Vector3.down, 10.4f, DeltaTime, Forever));
            simulation.AddImpulse(new(4f, 0f, 2f));
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(new(4f, -10.4f, 2f), simulation.SelfVelocity, "setup");
            return simulation;
        }

        [Test]
        public void DropVertical_OfATiltedPhase_LeavesOnlyTheWayToTheSide()
        {
            MovementSimulation simulation = CreateFalling();

            simulation.BeginPhase(new VelocityPhase(new(1f, 1f, 0f), 18f, 0.2f, 0f, entryVelocity: EntryVelocity.DropVertical));
            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(new Vector3(1f, 1f, 0f).normalized * 18f + Vector3.forward * 2f, simulation.SelfVelocity, "velocity", 1e-3f);
        }

        /// <summary>0.25 s end with half a tick.</summary>
        [Test]
        public void ExitSpeed_CapsThePhaseOnly([Values(0.2f, 0.25f)] float duration, [Values(0f, 4f, Forever)] float exitSpeed)
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, duration, exitSpeed));
            simulation.AddImpulse(Vector3.forward * 4f);

            RunToEnd(simulation, DeltaTime);

            TestAssert.AreEqual(new(Mathf.Min(18f, exitSpeed), 0f, 4f), simulation.SelfVelocity, "velocity", 1e-3f);
        }

        /// <summary>A push against the phase in its last tick counts the same, however short that tick is.</summary>
        [TestCase(0.26f, 12f, 4f)]
        [TestCase(0.25f, 12f, 4f)]
        [TestCase(0.26f, 16f, 2f)]
        [TestCase(0.25f, 16f, 2f)]
        [TestCase(0.26f, 25f, -7f)]
        [TestCase(0.25f, 25f, -7f)]
        [TestCase(0.25f, 25f, -7f, 0f)]
        public void ExitSpeed_WithAPushInTheLastTick(float duration, float push, float expected, float exitSpeed = 4f)
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, duration, exitSpeed));

            for (int i = 0; i < 12; i++)
            {
                simulation.Simulate(DeltaTime);
            }

            simulation.AddImpulse(Vector3.left * push);
            simulation.Simulate(DeltaTime);

            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
            Assert.AreEqual(expected, simulation.SelfVelocity.x, 1e-3f);
        }

        /// <summary>The last tick is slower, but a wall that has taken the speed away does not give it back.</summary>
        [Test]
        public void ExitSpeed_IsNotGivenBackByAWall()
        {
            CreateBox(new(0.9f, 50f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = Create(Vector3.up * 50f);
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.25f, Forever));

            RunToEnd(simulation, DeltaTime);

            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity");
        }

        /// <summary>What a surface has turned aside belongs to the phase as well.</summary>
        [Test]
        public void ExitSpeed_CountsAlongTheWallOrTheFloorThatItSlidAlong([Values] bool isFloor, [Values(0f, 4f, Forever)] float exitSpeed,
            [Values(0.2f, 0.25f, 0.201f)] float duration)
        {
            CreateBox(isFloor ? new(0f, -0.5f, 0f) : new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), isFloor ? new(40f, 1f, 10f) : new(1f, 10f, 40f));
            MovementSimulation simulation = Create(Vector3.zero, Vector3.zero);
            Vector3 along = isFloor ? Vector3.right : Vector3.forward;
            simulation.BeginPhase(new VelocityPhase(along + (isFloor ? Vector3.down : Vector3.right), 12f, duration, exitSpeed));
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(along * 12f * Mathf.Sqrt(0.5f), simulation.SelfVelocity, "setup", 1e-2f);

            RunToEnd(simulation, DeltaTime);

            TestAssert.AreEqual(along * Mathf.Min(exitSpeed, 12f * Mathf.Sqrt(0.5f)), simulation.SelfVelocity, "velocity", 1e-2f);
        }

        /// <summary>A contact in a short last tick leaves as much as one in a whole tick.</summary>
        [Test]
        public void ExitSpeed_AfterAContact_DoesNotDependOnTheLengthOfTheTick([Values(0.01f, 0.02f, 1f)] float duration)
        {
            CreateBox(new(Radius + KinematicMotor.Skin + 0.5f, 1f, 0f), new(1f, 10f, 40f));
            MovementSimulation simulation = Create(Vector3.zero, Vector3.zero);
            simulation.BeginPhase(new VelocityPhase(new(1f, 0f, 1f), 12f, duration, Forever, endOnContact: true));

            simulation.Simulate(DeltaTime);

            Assert.AreEqual(PhaseEndReason.Contact, simulation.LastPhaseEnd.Reason);
            TestAssert.AreEqual(Vector3.forward * 12f * Mathf.Sqrt(0.5f), simulation.SelfVelocity, "velocity", 1e-2f);
        }

        /// <summary>Only the carry gets to the wall, but the phase would go there without the push.</summary>
        [Test]
        public void ExitSpeed_DoesNotPointIntoAWall_ThatTheCarryHasReached()
        {
            CreateBox(new(0.95f, 50f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = Create(Vector3.up * 50f, Vector3.zero);
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.01f, Forever));
            simulation.AddImpulse(Vector3.left * 12f);

            simulation.Simulate(DeltaTime, carryDisplacements: new[] { Vector3.right * 0.3f });

            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity");
        }

        /// <summary>The ramp turns it aside, or even back. Neither is a push.</summary>
        [Test]
        public void ExitSpeed_CountsOnARampThatItDivesOnto([Values(0f, 0.2f)] float ahead)
        {
            CreateRamp(30f);
            MovementSimulation simulation = Create(new(3f, 3f, 0f), Vector3.zero);
            simulation.BeginPhase(new VelocityPhase(new(ahead, -1f, 0f), 18f, Forever, 0f, endOnContact: true));

            RunToEnd(simulation, DeltaTime);

            Assert.AreEqual(PhaseEndReason.Contact, simulation.LastPhaseEnd.Reason);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity");
        }

        [Test]
        public void EndedBetweenTwoTurns_StaysEnded()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f));
            simulation.Simulate(DeltaTime);

            simulation.Turn(new(0.1f, 1f, 0f));
            simulation.EndPhase(id);
            simulation.Turn(new(0.2f, 1f, 0f));

            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity");
        }

        /// <summary>The floor has turned the push aside as well. That must not come out as a hop.</summary>
        [Test]
        public void ExitSpeed_LeavesAPushAsTheFloorHasTurnedIt()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 10f));
            MovementSimulation simulation = Create(Vector3.zero, Vector3.zero);
            simulation.BeginPhase(new VelocityPhase(new(1f, -1f, 0f), 10f * Mathf.Sqrt(2f), DeltaTime, 0f));
            simulation.AddImpulse(new(6f, 6f, 0f));

            simulation.Simulate(DeltaTime);

            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
            TestAssert.AreEqual(Vector3.right * 6f, simulation.SelfVelocity, "velocity", 1e-2f);
        }

        /// <summary>The last tick is half as fast. What is made up for it has to stay on the ramp.</summary>
        [Test]
        public void ExitSpeed_StaysOnTheRamp([Values(Forever, 4f)] float exitSpeed)
        {
            CreateRamp(45f);
            MovementSimulation simulation = Create(new(3f, 2.2f, 0f));
            simulation.BeginPhase(TestPhase.Endless(Vector3.down, 5f, GravityMode.Apply, true));
            RunToEnd(simulation, DeltaTime);
            simulation.BeginPhase(new VelocityPhase(new(0.8f, 0.6f, 0f), 18f, 0.03f, exitSpeed));

            Assert.AreEqual(2, RunToEnd(simulation, DeltaTime));

            // On the ground the horizontal part of the phase, 14.4 m/s, counts along the slope, as does the exit speed.
            float cos = Mathf.Cos(45f * Mathf.Deg2Rad);
            TestAssert.AreEqual(Vector3.right * Mathf.Min(14.4f, exitSpeed) * cos, simulation.SelfVelocity, "velocity", 1e-2f);
            Assert.IsTrue(simulation.IsGrounded);
        }

        [Test]
        public void PendingPhase_DoesNotChangeATurn()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 10f));
            Vector3[] velocities = new Vector3[2];

            for (int i = 0; i < 2; i++)
            {
                MovementSimulation simulation = Create(Vector3.zero);

                for (int k = 0; k < 10; k++)
                {
                    simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 4f });
                }

                int id = i == 0 ? 0 : simulation.BeginPhase(new VelocityPhase(Vector3.forward, 18f, 0.2f, 0f));
                Assert.AreEqual(TurnResult.Turned, simulation.Turn(Quaternion.Euler(0f, 0f, -30f) * Vector3.up));
                Assert.AreEqual(i == 1, simulation.EndPhase(id));
                velocities[i] = simulation.SelfVelocity;
            }

            Assert.Less(velocities[0].y, -1f, "setup: turned along");
            TestAssert.AreEqual(velocities[0], velocities[1], "velocity");
        }

        [Test]
        public void EndedBeforeItsFirstTick_ChangesNothing([Values] bool isReplaced)
        {
            MovementSimulation simulation = CreateFalling();
            Vector3 velocity = simulation.SelfVelocity;
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f, entryVelocity: EntryVelocity.Drop, canceledBy: Hit));

            if (isReplaced)
            {
                Assert.IsTrue(simulation.TryBeginPhase(new VelocityPhase(Vector3.forward, 7f, 0.2f, 0f), Hit, out _));
            }
            else
            {
                Assert.IsTrue(simulation.TryCancelPhase(Hit));
            }

            AssertEnd(id, isReplaced ? PhaseEndReason.Replaced : PhaseEndReason.Canceled, simulation);
            TestAssert.AreEqual(velocity, simulation.SelfVelocity, "now");

            if (isReplaced)
            {
                simulation.Simulate(DeltaTime);
                TestAssert.AreEqual(new(4f, -10.4f, 7f), simulation.SelfVelocity, "next tick", 1e-3f);
            }
        }

        [Test]
        public void Leap_RisesWhileThePhaseDrivesIt()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            float start = simulation.Position.y;
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 10f, 0.2f, 4f, GravityMode.Apply, EntryVelocity.Drop));
            simulation.AddImpulse(Vector3.up * 6f);

            RunToEnd(simulation, DeltaTime);

            Assert.AreEqual(0.76f, simulation.Position.y - start, 2e-3f);
            TestAssert.AreEqual(new(4f, 2f, 0f), simulation.SelfVelocity, "velocity", 1e-3f);
        }

        [Test]
        public void Requests_NeedThePermissionOfTheActivePhase()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            Assert.IsTrue(simulation.TryCancelPhase(0), "nothing to cancel");
            Assert.IsFalse(simulation.EndPhase(0));
            Assert.AreEqual(PhaseEndReason.None, simulation.LastPhaseEnd.Reason);
            Assert.IsTrue(simulation.TryBeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f, canceledBy: Hit), Dash, out int dash));
            simulation.Simulate(DeltaTime);

            Assert.IsFalse(simulation.TryBeginPhase(new VelocityPhase(Vector3.back, 18f, 0.2f, 0f), Dash, out int refused));
            Assert.IsFalse(simulation.TryCancelPhase(Dash));
            Assert.AreEqual(0, refused);
            Assert.AreEqual(dash, simulation.ActivePhaseId);
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Vector3.right * 18f, simulation.SelfVelocity, "unchanged");

            Assert.IsTrue(simulation.TryBeginPhase(new VelocityPhase(Vector3.back, 7f, 0.2f, 0f), Hit | 4, out int hit));
            AssertEnd(dash, PhaseEndReason.Replaced, simulation);
            Assert.AreNotEqual(dash, hit);
            Assert.IsFalse(simulation.EndPhase(dash), "that one is over");
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Vector3.back * 7f, simulation.SelfVelocity, "the hit only");
            Assert.IsTrue(simulation.EndPhase(hit), "by its owner, though nothing may cancel it");
            AssertEnd(hit, PhaseEndReason.Canceled, simulation);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "at once");
        }

        /// <summary>A hit that comes in the same tick as a dash wins, whichever script runs first.</summary>
        [Test]
        public void TwoRequestsInATick_CountInTheirOrder([Values] bool isHitFirst)
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            VelocityPhase dash = new(Vector3.right, 18f, 0.2f, 0f, canceledBy: Hit);
            VelocityPhase hit = new(Vector3.back, 7f, 0.1f, 0f);

            if (isHitFirst)
            {
                Assert.IsTrue(simulation.TryBeginPhase(hit, Hit, out _));
                Assert.IsFalse(simulation.TryBeginPhase(dash, Dash, out _));
            }
            else
            {
                Assert.IsTrue(simulation.TryBeginPhase(dash, Dash, out _));
                Assert.IsTrue(simulation.TryBeginPhase(hit, Hit, out _));
            }

            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Vector3.back * 7f, simulation.SelfVelocity, "velocity");
        }

        [TestCase(10f)]
        [TestCase(0.4f)]
        public void Contact_EndsItInTheTickInWhichItArrives(float height)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(3f, height * 0.5f, 0f), new(2f, height, 10f));
            MovementSimulation simulation = Create(new(0.6f, 0f, 0f));
            simulation.Simulate(DeltaTime);

            // 1 m away: it arrives in the third tick, which is also the last one.
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.06f, 4f, endOnContact: true));
            Assert.AreEqual(3, RunToEnd(simulation, DeltaTime));

            AssertEnd(id, PhaseEndReason.Contact, simulation);
            Assert.That(2f - Radius - simulation.Position.x, Is.InRange(-1e-3f, 6e-3f));
            Assert.AreEqual(Height * 0.5f + KinematicMotor.Skin, simulation.Position.y, 1e-3f, "still on the floor");
            Assert.AreEqual(0f, simulation.SelfVelocity.x, 1e-3f);
        }

        [Test]
        public void Contact_ByTheCarryAlone_DoesNotEndIt([Values(-2f, 0f)] float speed)
        {
            CreateBox(new(0.95f, 50f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = Create(Vector3.up * 50f);
            int id = simulation.BeginPhase(new VelocityPhase(speed < 0f ? Vector3.left : Vector3.right, -speed, Forever, 0f, endOnContact: true));

            MovementResult result = simulation.Simulate(DeltaTime, carryDisplacements: new[] { Vector3.right * 0.3f });

            Assert.AreEqual(0.45f - Radius - KinematicMotor.Skin, simulation.Position.x, 2e-3f, "setup: the wall has stopped the carry");
            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(id, simulation.ActivePhaseId);
        }

        /// <summary>The push is stronger than the phase, so without the carry it would go away from the wall.</summary>
        [TestCase(-7f, false)]
        [TestCase(-6f, false)]
        [TestCase(-5f, true)]
        public void Contact_ByTheCarry_CountsOnlyWhenItGoesThereItselfToo(float push, bool ends)
        {
            CreateBox(new(0.92f, 50f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = Create(Vector3.up * 50f, Vector3.zero);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 6f, 0.2f, 0f, endOnContact: true));
            simulation.AddImpulse(Vector3.right * push);

            MovementResult result = simulation.Simulate(DeltaTime, carryDisplacements: new[] { Vector3.right * 0.04f });

            Assert.Less(result.ActualDisplacement.x, 0.04f + (6f + push) * DeltaTime - 1e-3f, "setup: reached");
            Assert.AreEqual(ends, result.IntentBlocked);
            Assert.AreEqual(ends ? 0 : id, simulation.ActivePhaseId);
        }

        /// <summary>It starts away from the second wall. The first one, along which the phase goes, leads it there.</summary>
        [Test]
        public void Contact_WithAWallThatAnotherOneLeadsTo_EndsIt()
        {
            Vector3 along = new(0.6f, 0f, 0.8f);
            Vector3 normal = new(0.8f, 0f, -0.6f);
            CreateBox(Vector3.up * 50f - normal * (0.4f + KinematicMotor.Skin + 0.025f + 0.5f), new(1f, 10f, 10f), Quaternion.LookRotation(along));
            CreateBox(new(0.4f + KinematicMotor.Skin + 0.02f + 0.5f, 50f, 0f), new(1f, 10f, 10f));
            MovementSimulation simulation = Create(Vector3.up * 50f, Vector3.zero);
            simulation.AddImpulse(new(-4f, 0f, 3f));
            simulation.BeginPhase(new VelocityPhase(along, 5f, 0.2f, 0f, endOnContact: true));

            simulation.Simulate(DeltaTime);

            Assert.AreEqual(0.02f, simulation.Position.x, 2e-3f, "setup: at the second wall");
            Assert.AreEqual(PhaseEndReason.Contact, simulation.LastPhaseEnd.Reason);
        }

        /// <summary>What it has kept across takes it away from the wall, though the phase points there.</summary>
        [TestCase(-4f, false)]
        [TestCase(-2f, true)]
        public void Contact_ByTheCarry_CountsForTheWholeVelocity(float across, bool ends)
        {
            CreateBox(new(0.915f, 50f, 0f), new(1f, 10f, 30f));
            MovementSimulation simulation = Create(Vector3.up * 50f, Vector3.zero);
            simulation.AddImpulse(new Vector3(across, 0f, -0.75f * across));
            int id = simulation.BeginPhase(new VelocityPhase(new(0.6f, 0f, 0.8f), 5f, 0.2f, 0f, endOnContact: true));
            float speed = 3f + across;

            MovementResult result = simulation.Simulate(DeltaTime, carryDisplacements: new[] { Vector3.right * 0.04f });

            Assert.Less(result.ActualDisplacement.x, 0.04f + speed * DeltaTime - 1e-3f, "setup: reached");
            Assert.AreEqual(ends ? 0 : id, simulation.ActivePhaseId);
        }

        [Test]
        public void Update_ChangesTheSpeed_ButNotTheTime([Values] bool isSlow)
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            float start = simulation.Position.x;
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 8f, 0.2f, 4f));

            for (int i = 0; i < 5; i++)
            {
                simulation.Simulate(DeltaTime);
            }

            Assert.IsTrue(simulation.UpdatePhase(id, Vector3.right, isSlow ? 2f : 12f));
            Assert.AreEqual(8f, simulation.SelfVelocity.x, 1e-3f, "not before the next tick");

            Assert.AreEqual(5, RunToEnd(simulation, DeltaTime));
            Assert.AreEqual(isSlow ? 1f : 2f, simulation.Position.x - start, 1e-3f);
            AssertEnd(id, PhaseEndReason.Elapsed, simulation);
            Assert.AreEqual(isSlow ? 2f : 4f, simulation.SelfVelocity.x, 1e-3f, "left");
        }

        /// <summary>What the phase has done so far is its own and goes. What comes from before or from a push stays.</summary>
        [Test]
        public void Update_ChangesTheDirection_AndKeepsTheRest([Values] bool isDriving)
        {
            MovementSimulation simulation = CreateFalling();
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f));

            if (isDriving)
            {
                simulation.Simulate(DeltaTime);
                TestAssert.AreEqual(new(18f, -10.4f, 2f), simulation.SelfVelocity, "setup", 1e-3f);
            }

            Assert.IsTrue(simulation.UpdatePhase(id, Vector3.back * 3f, 6f));
            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(new(isDriving ? 0f : 4f, -10.4f, -6f), simulation.SelfVelocity, "velocity", 1e-3f);
        }

        [Test]
        public void Update_ReachesATargetThatMoves()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            Vector3 target = simulation.Position + new Vector3(2f, 0f, 0f);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.4f, 0f, entryVelocity: EntryVelocity.Drop));

            for (int i = 0; i < 19; i++)
            {
                target += new Vector3(0.02f, 0.01f, 0.06f);
                Vector3 way = target - simulation.Position;
                Assert.IsTrue(simulation.UpdatePhase(id, way, Mathf.Min(18f, way.magnitude / DeltaTime)));
                simulation.Simulate(DeltaTime);
                Assert.LessOrEqual(simulation.SelfVelocity.magnitude, 18.001f);
            }

            TestAssert.AreEqual(target, simulation.Position, "place", 1e-3f);
            Assert.AreEqual(id, simulation.ActivePhaseId);
        }

        [Test]
        public void Update_OnlyByTheIdOfTheActivePhase()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            Assert.IsFalse(simulation.UpdatePhase(0, Vector3.right, 1f));
            int old = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 0f, canceledBy: Hit));
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.forward, 7f, 0.2f, 0f, GravityMode.Ignore, EntryVelocity.Drop, true, Dash, true));

            Assert.IsFalse(simulation.UpdatePhase(old, Vector3.right, 1f));
            Assert.Throws<ArgumentException>(() => simulation.UpdatePhase(id, Vector3.zero, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => simulation.UpdatePhase(id, Vector3.right, -1f));
            Assert.AreEqual(Vector3.forward, simulation.ActivePhase.Direction);
            Assert.AreEqual(7f, simulation.ActivePhase.Speed);

            Assert.IsTrue(simulation.UpdatePhase(id, Vector3.left * 2f, 3f));
            VelocityPhase phase = simulation.ActivePhase;
            Assert.AreEqual((Vector3.left, 3f, 0.2f, 0f, GravityMode.Ignore, EntryVelocity.Drop, true, Dash, true),
                (phase.Direction, phase.Speed, phase.Duration, phase.ExitSpeed, phase.GravityMode, phase.EntryVelocity, phase.EndOnContact, phase.CanceledBy, phase.TurnsWithUp));
        }

        [Test]
        public void Teleport_EndsIt()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f, Vector3.zero);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, Forever));
            simulation.AddImpulse(Vector3.forward * 3f);
            simulation.Simulate(DeltaTime);

            simulation.Teleport(Vector3.up * 60f);

            AssertEnd(id, PhaseEndReason.Teleported, simulation);
            TestAssert.AreEqual(Vector3.zero, simulation.SelfVelocity, "velocity");
            simulation.Teleport(Vector3.up * 70f);
            AssertEnd(id, PhaseEndReason.Teleported, simulation);
            simulation.Simulate(DeltaTime);
            TestAssert.AreEqual(Vector3.up * 70f, simulation.Position, "at rest");
        }

        [Test]
        public void InvalidPhases_AreRejected()
        {
            MovementSimulation simulation = Create(Vector3.up * 50f);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 1f, Forever, 0f, canceledBy: Hit));
            Assert.Throws<ArgumentException>(() => simulation.TryBeginPhase(default, Hit, out _));
            Assert.AreEqual(id, simulation.ActivePhaseId);

            foreach (Vector3 direction in new[] { Vector3.zero, new(float.NaN, 0f, 0f), new(Forever, 0f, 0f) })
            {
                Assert.Throws<ArgumentException>(() => new VelocityPhase(direction, 1f, 1f, 0f));
            }

            foreach ((float speed, float duration, float exit) in new[] { (float.NaN, 1f, 0f), (Forever, 1f, 0f), (1f, 0f, 0f), (1f, float.NaN, 0f), (1f, 1f, -1f), (1f, 1f, float.NaN) })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => new VelocityPhase(Vector3.right, speed, duration, exit));
            }
        }

        [Test]
        public void Phases_DoNotAllocate()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
            MovementSimulation simulation = Create(Vector3.zero);

            void Use()
            {
                simulation.TryBeginPhase(new VelocityPhase(Vector3.right, 5f, 0.06f, 4f, endOnContact: true, canceledBy: Hit), Dash, out _);
                simulation.Simulate(DeltaTime);
                simulation.TryBeginPhase(new VelocityPhase(Vector3.left, 5f, 0.5f, 4f, canceledBy: Hit, turnsWithUp: true), Hit, out int id);
                simulation.Simulate(DeltaTime);
                simulation.UpdatePhase(id, Vector3.back, 4f);
                simulation.Turn(new(simulation.Up.x > 0f ? -0.01f : 0.01f, 1f, 0f));
                simulation.Simulate(DeltaTime, new() { Frozen = true });
                simulation.TryCancelPhase(Hit);
                simulation.TryBeginPhase(new VelocityPhase(Vector3.left, 5f, 0.03f, 4f), Hit, out _);
                simulation.Simulate(DeltaTime);
                simulation.Simulate(DeltaTime);
            }

            Use();
            AssertEnd(3, PhaseEndReason.Elapsed, simulation);
            Assert.That(Use, new NUnit.Framework.Constraints.NotConstraint(new UnityEngine.TestTools.Constraints.AllocatingGCMemoryConstraint()));
        }
    }
}
