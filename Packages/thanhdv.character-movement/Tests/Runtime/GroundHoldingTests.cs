using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What keeps the character on the ground, what it costs in memory, and that no query loses anything.</summary>
    public class GroundHoldingTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float DeltaTime = 0.02f;
        private const float Foot = Height * 0.5f + KinematicMotor.Skin;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);

        private static Vector3 Aside(Vector3 vector) => Vector3.ProjectOnPlane(vector, Vector3.up);

        private MovementSimulation Create(Vector3 position)
        {
            return new(new(PhysicsScene, Radius, Height, position), Gravity);
        }

        private BoxCollider CreateBank(Vector3 point, float angle)
        {
            Quaternion rotation = Quaternion.AngleAxis(angle, Vector3.forward);
            return CreateBox(point + rotation * Vector3.down * 0.5f, new(8f, 1f, 8f), rotation);
        }

        /// <summary>
        /// The floor is within reach, but a bank holds the character up: standing on that floor, the bare capsule would be that far
        /// inside the bank. It slides down along the bank like along any other, and that is no snap.
        /// </summary>
        [TestCase(0.003f)]
        [TestCase(0.03f)]
        public void FloorHiddenByABank_IsReached_BySlidingAlongIt(float inside)
        {
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
            BoxCollider bank = CreateBank(Vector3.zero, 60f);
            Vector3 normal = bank.transform.up;
            float x = (Radius - inside - (Radius + KinematicMotor.Skin) * normal.y) / normal.x;
            float drop = inside / normal.y + 0.02f;
            float required = inside / -normal.x;
            MovementSimulation simulation = Create(new(x, Foot + drop, 0f));
            Vector3 start = simulation.Position;
            float farthest = 0f;
            int landed = -1;

            for (int tick = 0; tick < 100; tick++)
            {
                MovementResult result = simulation.Simulate(DeltaTime);
                float gap = Vector3.Dot(simulation.Position + Vector3.down * (Height * 0.5f - Radius), normal) - Radius;
                farthest = Mathf.Max(farthest, Aside(simulation.Position - start).magnitude);
                Assert.Greater(gap, 0f, $"tick {tick}: inside the bank");
                Assert.Less(Aside(result.Snap).magnitude, 1e-4f, $"tick {tick}: the snap leads aside");
                Assert.Less(Aside(result.Settling).magnitude, KinematicMotor.Skin * 2f + 1e-4f, $"tick {tick}");
                Assert.AreNotSame(bank, result.Support);

                if (result.Support == floor && landed < 0)
                {
                    landed = tick;
                }
                else if (landed >= 0)
                {
                    Assert.AreSame(floor, result.Support, $"tick {tick}: lost again");
                }
            }

            Assert.That(landed, Is.InRange(0, 25), "reaches the floor");
            Assert.AreEqual(Foot, simulation.Position.y, 1e-3f);

            // It keeps its skin to the bank, and the slide ends only after it has landed.
            Assert.LessOrEqual(farthest, required + 2f * KinematicMotor.Skin / -normal.x + 1e-3f);
        }

        [Test]
        public void Snap_NeverLeadsAside([Values(0f, 20f, 45f)] float slope, [Values(0f, 55f, 70f)] float bank)
        {
            Quaternion rotation = Quaternion.AngleAxis(-slope, Vector3.forward);
            CreateBox(rotation * Vector3.down * 0.5f, new(200f, 1f, 40f), rotation);

            if (bank > 0f)
            {
                Quaternion turned = rotation * Quaternion.AngleAxis(-bank, Vector3.right);
                CreateBox(new Vector3(0f, 0f, 0.6f) + turned * Vector3.down * 0.5f, new(200f, 1f, 8f), turned);
            }

            MovementSimulation simulation = Create(new(-40f, 0f, -0.3f));
            PhysicsScene.CapsuleCast(new(-40f, 100f, -0.3f), new(-40f, 101f, -0.3f), Radius, Vector3.down, out RaycastHit hit, 200f);
            simulation.Teleport(new(-40f, 100f - hit.distance + Height * 0.5f - Radius + KinematicMotor.Skin, -0.3f));
            float sum = 0f;

            for (int tick = 0; tick < 500; tick++)
            {
                MovementResult result = simulation.Simulate(DeltaTime, new() { Move = Quaternion.Euler(0f, -20f, 0f) * Vector3.right, Speed = 4f });
                // Neither the snap nor the settling on a floor right below.
                float aside = Aside(result.Snap + result.Settling).magnitude;
                sum += aside;
                Assert.LessOrEqual(aside, 1e-4f, $"tick {tick}");
            }

            Assert.LessOrEqual(sum, 1e-3f);
            Assert.Greater(simulation.Position.x, -20f, "setup: gets ahead");
        }

        [Test]
        public void Standing_DoesNotDrift([Values(0f, 20f, 45f, 49f)] float slope, [Values(0f, 55f, 70f)] float bank)
        {
            Quaternion rotation = Quaternion.AngleAxis(-slope, Vector3.forward);
            CreateBox(rotation * Vector3.down * 0.5f, new(40f, 1f, 40f), rotation);

            if (bank > 0f)
            {
                Quaternion turned = rotation * Quaternion.AngleAxis(-bank, Vector3.right);
                CreateBox(new Vector3(0f, 0f, 0.3f) + turned * Vector3.down * 0.5f, new(40f, 1f, 8f), turned);
            }

            MovementSimulation simulation = Create(Vector3.up * 3f);

            for (int tick = 0; tick < 200 && !simulation.IsGrounded; tick++)
            {
                simulation.Simulate(DeltaTime);
            }

            for (int tick = 0; tick < 50; tick++)
            {
                simulation.Simulate(DeltaTime);
            }

            Vector3 start = simulation.Position;

            for (int tick = 0; tick < 500; tick++)
            {
                simulation.Simulate(DeltaTime);
                Assert.IsTrue(simulation.IsGrounded, $"tick {tick}");
            }

            Assert.LessOrEqual(Vector3.Distance(start, simulation.Position), 1e-3f);
        }

        /// <summary>More than one query can hold at first. The nearest may be the one that did not fit.</summary>
        [Test]
        public void Sweep_FindsTheNearest_AmongManyHits([Values(15, 16, 17, 63, 64, 65)] int count, [Values] bool nearestFirst)
        {
            const float Nearest = 1f;
            KinematicMotor motor = new(PhysicsScene, Radius, Height, Vector3.zero);

            for (int i = 0; i < count; i++)
            {
                int at = nearestFirst ? i : count - 1 - i;
                CreateBox(new(Nearest + 0.01f + at * 0.02f, 0f, 0f), new(0.02f, 4f, 4f));
            }

            motor.Move(new() { SelfVelocity = Vector3.right * 5f }, 1f);

            Assert.AreEqual(Nearest - Radius - KinematicMotor.Skin, motor.Position.x, 1e-3f);
        }

        [Test]
        public void Overlap_FindsTheDeepest_AmongMany([Values(15, 16, 17, 63, 64, 65)] int count, [Values] bool deepestFirst)
        {
            KinematicMotor motor = new(PhysicsScene, Radius, Height, Vector3.zero);

            for (int i = 0; i < count; i++)
            {
                // All reach to the capsule, the deepest 0.1 m into it.
                int at = deepestFirst ? i : count - 1 - i;
                float face = Radius - 0.1f + 0.1f * at / count;
                CreateBox(new(face + 0.5f, 0f, 0f), new(1f, 4f, 4f));
            }

            motor.Move(default, DeltaTime);

            Assert.LessOrEqual(motor.Position.x, -0.1f);
        }

        [Test]
        public void Ticks_DoNotAllocate([Values("flat", "many", "bank", "carry", "blocked carry")] string course)
        {
            bool isCarried = course.EndsWith("carry");
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 40f));

            if (course == "many")
            {
                for (int i = 0; i < 70; i++)
                {
                    CreateBox(new(0f, -0.5f - i * 0.0001f, 0f), new(200f, 1f, 40f));
                }
            }

            if (course == "bank")
            {
                for (int i = 0; i < 30; i++)
                {
                    CreateBox(new(2f + (i + 0.5f) * 0.3f, -0.17f * (i + 1) - 0.5f, 0f), new(0.3f, 1f, 4f));
                }

                Quaternion rotation = Quaternion.AngleAxis(-60f, Vector3.right);
                CreateBox(new Vector3(0f, 0f, 0.8f) + rotation * Vector3.down * 0.5f, new(200f, 1f, 8f), rotation);
            }

            if (course == "blocked carry")
            {
                CreateBox(new(1f, 1f, 0f), new(0.2f, 4f, 40f));
            }

            Vector3[] carry = isCarried ? new[] { Vector3.right * 0.01f, Vector3.right * 0.01f } : null;
            MovementInput input = new() { Move = Quaternion.Euler(0f, -20f, 0f) * Vector3.right, Speed = 7f };
            MovementSimulation simulation = Create(new(0f, Foot, -3f));

            void Run()
            {
                simulation.Teleport(new(0f, Foot, -3f));

                for (int tick = 0; tick < 60; tick++)
                {
                    simulation.Simulate(DeltaTime, input, carry);
                }
            }

            Run();

            object[] kept = null;
            Assert.AreEqual(1, CountAllocations(() => kept = new object[100]), "control");
            Assert.IsNotNull(kept);
            Assert.AreEqual(0, CountAllocations(Run));
        }

        // GC.GetAllocatedBytesForCurrentThread always tells 0 in the editor.
        private static int CountAllocations(Action action)
        {
            Recorder recorder = Recorder.Get("GC.Alloc");
            recorder.FilterToCurrentThread();
            recorder.enabled = false;
            recorder.enabled = true;

            try
            {
                action();
            }
            finally
            {
                recorder.enabled = false;
                recorder.CollectFromAllThreads();
            }

            return recorder.sampleBlockCount;
        }
    }
}
