using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Group 2: slopes, steps and walls.</summary>
    public class TraversalTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.5f;
        private const float Height = 2f;
        private const float DeltaTime = 0.02f;
        private const float Tolerance = 0.01f;
        private static readonly Vector3 Standing = new(0f, 1f + KinematicMotor.Skin, 0f);

        private KinematicMotor CreateMotor(Vector3 position, KinematicMotorSettings settings = null)
        {
            return new KinematicMotor(PhysicsScene, Radius, Height, position, settings);
        }

        private void CreateFloor()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
        }

        // Top surface passes through (startX, 0) and rises towards +x.
        private void CreateSlope(float startX, float angle)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, angle);
            CreateBox(new Vector3(startX, 0f, 0f) + rotation * new Vector3(5f, -0.5f, 0f), new(10f, 1f, 10f), rotation);
        }

        private static bool Walk(KinematicMotor motor, Vector3 velocity, int ticks, out MovementResult last)
        {
            MovementRequest request = new() { SelfVelocity = velocity, TrackedIntent = velocity };
            bool blocked = false;
            last = default;

            for (int i = 0; i < ticks; i++)
            {
                last = motor.Move(request, DeltaTime);
                blocked |= last.IntentBlocked;
            }

            return blocked;
        }

        [Test]
        public void Wall_StopsMotor_AndBlocksIntent()
        {
            CreateFloor();
            CreateBox(new(2.5f, 2f, 0f), new(1f, 4f, 10f));
            KinematicMotor motor = CreateMotor(Standing);

            bool blocked = Walk(motor, new(3f, 0f, 0f), 50, out MovementResult last);

            Assert.IsTrue(blocked);
            TestAssert.AreEqual(new(1.5f, Standing.y, 0f), motor.Position, "position", Tolerance);
            TestAssert.AreEqual(Vector3.zero, last.ResolvedVelocity, "velocity");
        }

        [Test]
        public void FastMove_DoesNotTunnelThroughThinWall()
        {
            CreateBox(new(5f, 0f, 0f), new(0.01f, 10f, 10f));
            KinematicMotor motor = CreateMotor(Vector3.zero);

            motor.Move(new MovementRequest { SelfVelocity = new(1000f, 0f, 0f) }, DeltaTime);

            TestAssert.AreEqual(new(4.495f, 0f, 0f), motor.Position, "position", Tolerance);
        }

        [Test]
        public void DiagonalMove_SlidesAlongWall()
        {
            CreateFloor();
            CreateBox(new(2.5f, 2f, 0f), new(1f, 4f, 30f));
            KinematicMotor motor = CreateMotor(Standing);

            Walk(motor, new(3f, 0f, 3f), 50, out MovementResult last);

            TestAssert.AreEqual(new(1.5f, Standing.y, 3f), motor.Position, "position", Tolerance);
            TestAssert.AreEqual(new(0f, 0f, 3f), last.ResolvedVelocity, "velocity");
        }

        [Test]
        public void AcuteCorner_StopsMotor_WithoutPenetration()
        {
            CreateFloor();
            CreateBox(new(3f, 2f, 1.5f), new(12f, 4f, 1f), Quaternion.Euler(0f, 30f, 0f));
            CreateBox(new(3f, 2f, -1.5f), new(12f, 4f, 1f), Quaternion.Euler(0f, -30f, 0f));
            KinematicMotor motor = CreateMotor(new(-1f, Standing.y, 0f));

            Walk(motor, new(5f, 0f, 1f), 100, out _);
            Vector3 settled = motor.Position;
            Walk(motor, new(5f, 0f, 1f), 20, out _);

            Assert.Greater(settled.x, -0.5f, "must advance into the corner");

            TestAssert.AreEqual(settled, motor.Position, "no jitter", Tolerance);
            AssertNoOverlap(motor.Position);
        }

        [TestCase(20f)]
        [TestCase(45f)]
        public void WalkableSlope_IsClimbed_WithoutBlockingIntent(float angle)
        {
            CreateFloor();
            CreateSlope(1f, angle);
            KinematicMotor motor = CreateMotor(Standing);

            bool blocked = Walk(motor, new(3f, 0f, 0f), 60, out MovementResult last);

            Assert.IsFalse(blocked);
            Assert.AreEqual(3.6f, motor.Position.x, Tolerance, "horizontal distance");
            Assert.Greater(motor.Position.y, Standing.y + 1.5f * Mathf.Tan(angle * Mathf.Deg2Rad));
            TestAssert.AreEqual(new(3f, 0f, 0f), last.ResolvedVelocity, "velocity");
            Assert.IsNotNull(last.Support);
        }

        [Test]
        public void WalkableSlope_KeepsSupport_WhenDescending()
        {
            CreateSlope(0f, 30f);
            KinematicMotor motor = CreateMotor(new(5f, 4.5f, 0f));
            Walk(motor, new(0f, -5f, 0f), 20, out MovementResult landed);
            Assert.IsNotNull(landed.Support, "setup: must land");

            for (int i = 0; i < 40; i++)
            {
                Walk(motor, new(-3f, -0.2f, 0f), 1, out MovementResult result);
                Assert.IsNotNull(result.Support, $"tick {i}");
                TestAssert.AreEqual(new(-3f, 0f, 0f), result.ResolvedVelocity, "velocity");
            }
        }

        [Test]
        public void StandingOnWalkableSlope_DoesNotSlide()
        {
            CreateSlope(0f, 40f);
            KinematicMotor motor = CreateMotor(new(4f, 5.5f, 0f));
            Walk(motor, new(0f, -5f, 0f), 30, out _);
            Vector3 landed = motor.Position;

            Walk(motor, new(0f, -0.2f, 0f), 100, out _);

            TestAssert.AreEqual(landed, motor.Position, "position", 1e-3f);
        }

        [Test]
        public void SteepSlope_IsNotClimbed_AndBlocksIntent()
        {
            CreateFloor();
            CreateSlope(1f, 65f);
            KinematicMotor motor = CreateMotor(Standing);

            bool blocked = Walk(motor, new(3f, 0f, 0f), 60, out _);

            Assert.IsTrue(blocked);
            Assert.AreEqual(Standing.y, motor.Position.y, Tolerance, "height");
        }

        [TestCase(0.1f, 3f)]
        [TestCase(0.25f, 0.5f)]
        [TestCase(0.25f, 3f)]
        [TestCase(0.25f, 30f)]
        public void LowStep_IsClimbed_WithoutBlockingIntent(float stepHeight, float speed)
        {
            CreateFloor();
            CreateBox(new(11f, stepHeight * 0.5f, 0f), new(20f, stepHeight, 10f));
            KinematicMotor motor = CreateMotor(Standing);

            bool blocked = Walk(motor, new(speed, 0f, 0f), Mathf.RoundToInt(3f / (speed * DeltaTime)), out MovementResult last);

            Assert.IsFalse(blocked);
            TestAssert.AreEqual(new(3f, Standing.y + stepHeight, 0f), motor.Position, "position", Tolerance);
            TestAssert.AreEqual(new(speed, 0f, 0f), last.ResolvedVelocity, "velocity");
        }

        [TestCase(0.35f, 3f)]
        [TestCase(0.45f, 30f)]
        public void HighStep_IsNotClimbed_AndBlocksIntent(float stepHeight, float speed)
        {
            CreateFloor();
            CreateBox(new(11f, stepHeight * 0.5f, 0f), new(20f, stepHeight, 10f));
            KinematicMotor motor = CreateMotor(Standing);

            bool blocked = Walk(motor, new(speed, 0f, 0f), 60, out _);

            Assert.IsTrue(blocked);
            Assert.AreEqual(Standing.y, motor.Position.y, Tolerance, "height");
        }

        [Test]
        public void LowStep_IsDescended_WithoutLosingSupport()
        {
            CreateFloor();
            CreateBox(new(-10f, 0.125f, 0f), new(20f, 0.25f, 10f));
            KinematicMotor motor = CreateMotor(new(-1f, Standing.y + 0.25f, 0f));

            for (int i = 0; i < 40; i++)
            {
                Walk(motor, new(3f, -0.2f, 0f), 1, out MovementResult result);
                Assert.IsNotNull(result.Support, $"tick {i}");
            }

            TestAssert.AreEqual(new(1.4f, Standing.y, 0f), motor.Position, "position", Tolerance);
        }

        /// <summary>The steeper the contact with the edge, the longer the way straight down across the skin.</summary>
        [Test]
        public void StandingOnEdge_WithSideOfRoundBottom_IsSupported([Values(0.25f, 0.3f, 0.5f)] float upward)
        {
            const float SmallRadius = 0.4f;
            BoxCollider box = CreateBox(new(-5f, -0.5f, 0f), new(10f, 1f, 10f));
            float reach = SmallRadius + KinematicMotor.Skin;
            Vector3 position = new(reach * Mathf.Sqrt(1f - upward * upward), 0.5f + reach * upward, 0f);

            Assert.AreSame(box, CreateSmall(position).Move(default, DeltaTime).Support);
            Assert.AreSame(box, CreateSmall(position).FindSupportAfterCarry(null, DeltaTime, out _));
            Assert.IsNull(CreateSmall(position + Vector3.up * 0.015f).FindSupportAfterCarry(null, DeltaTime, out _), "too high");

            KinematicMotor CreateSmall(Vector3 start) => new(PhysicsScene, SmallRadius, 1.8f, start);
        }

        /// <summary>Straight below the side of the round bottom, an edge is far away although a plane there would be close.</summary>
        [Test]
        public void EdgeBesideRoundBottom_IsNotSupport_FromAbove([Values(0.1f, 0.22f)] float above)
        {
            const float SmallRadius = 0.4f;
            CreateBox(new(-5f, -0.5f, 0f), new(10f, 1f, 10f));
            KinematicMotor motor = new(PhysicsScene, SmallRadius, 1.8f, new(SmallRadius - 1e-4f, above + 0.5f, 0f));

            Assert.IsNull(motor.FindSupportAfterCarry(null, DeltaTime, out _));
        }

        /// <summary>The gap may be smaller than the skin, and the edge farther to the side than the radius.</summary>
        [Test]
        public void StandingOnEdge_CloserThanSkin_IsSupported([Values(0.05f, 0.045f, 0.043f, 0.04f, 0.035f)] float above, [Values] bool convexMesh, [Values] bool lowCeiling)
        {
            const float SmallRadius = 0.3f;
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(block, Scene);
            block.transform.position = new(-5f, -0.5f, 0f);
            block.transform.localScale = new(10f, 1f, 10f);

            if (convexMesh)
            {
                Object.DestroyImmediate(block.GetComponent<Collider>());
                block.AddComponent<MeshCollider>().convex = true;
            }

            if (lowCeiling)
            {
                CreateBox(new(0f, above + 1.5f + 0.007f + 0.5f, 0f), new(4f, 1f, 4f));
            }

            Physics.SyncTransforms();
            KinematicMotor motor = new(PhysicsScene, SmallRadius, 1.8f, new(SmallRadius + 1e-3f, above + 0.6f, 0f));

            Assert.IsNotNull(motor.FindSupportAfterCarry(null, DeltaTime, out _));
        }

        /// <summary>The transform of a body that moved in this tick is still behind, the queries see the body.</summary>
        [Test]
        public void StandingOnEdge_OfMovedBody_IsSupported()
        {
            const float SmallRadius = 0.3f;
            BoxCollider box = CreateBox(new(-5f, -2.5f, 0f), new(10f, 1f, 10f));
            Rigidbody body = box.gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.position += Vector3.up * 2f;
            KinematicMotor motor = new(PhysicsScene, SmallRadius, 1.8f, new(SmallRadius + 1e-3f, 0.64f, 0f));

            Assert.AreSame(box, motor.FindSupportAfterCarry(null, DeltaTime, out _));
        }

        /// <summary>Almost past the edge. Where the snap ends, the support check has to find the edge again.</summary>
        [Test]
        public void GrazingEdge_IsSnappedTo_AndSupports([Values(0.3041f, 0.3044f, 0.3047f)] float past)
        {
            const float SmallRadius = 0.3f;
            const float Step = 0.08f;
            CreateBox(new(-5f, -0.5f, 0f), new(10f, 1f, 10f));
            KinematicMotor motor = new(PhysicsScene, SmallRadius, 1.8f, RestingAt(past - Step));

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(Step / DeltaTime, 0f, 0f) }, DeltaTime);

            TestAssert.AreEqual(RestingAt(past), motor.Position, "position", 1e-3f);
            Assert.IsNotNull(result.Support);

            static Vector3 RestingAt(float x)
            {
                float reach = SmallRadius + KinematicMotor.Skin;
                return new(x, Mathf.Sqrt(reach * reach - x * x) + 0.6f, 0f);
            }
        }

        [Test]
        public void SunkIntoFloor_IsSupported()
        {
            CreateFloor();
            KinematicMotor motor = CreateMotor(Standing + Vector3.down * (Radius + 0.1f));

            Assert.IsNotNull(motor.FindSupportAfterCarry(null, DeltaTime, out Vector3 normal));
            TestAssert.AreEqual(Vector3.up, normal, "normal");
        }

        /// <summary>Down there the edge would be higher above the foot than a step, so nothing would hold the character.</summary>
        [Test]
        public void EdgeHigherThanAStepAfterSnap_IsNotSnappedTo([Values(0.4f, 0.42f, 0.45f)] float past, [Values("nothing", "floor", "strip", "molding")] string below)
        {
            CreateBox(new(-5f, -0.5f, 0f), new(10f, 1f, 10f));

            if (below is "floor" or "molding")
            {
                // In reach below the foot, but the edge is no step above it.
                CreateBox(new(0f, -1.1f, 0f), new(20f, 1f, 10f));
            }

            if (below is "strip" or "molding")
            {
                // A step below the edge, but too narrow for a tread.
                CreateBox(new(0.02f, -0.35f, 0f), new(0.04f, 0.1f, 10f));
            }

            float reach = Radius + KinematicMotor.Skin;
            float above = Mathf.Sqrt(reach * reach - past * past);
            Vector3 start = new(past, above + Height * 0.5f - Radius, 0f);
            KinematicMotor motor = CreateMotor(start);

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(4f, 0f, 0f) }, DeltaTime);

            TestAssert.AreEqual(start + Vector3.right * 0.08f, motor.Position, "position");
            Assert.IsNull(result.Support);
        }

        /// <summary>The fall ends on the edge that then carries the character, it does not slide off that edge first.</summary>
        [Test]
        public void FallOntoSteepStairs_DoesNotSlideSideways([Values(0.2f, 0.3f)] float rise)
        {
            for (int i = -10; i < 20; i++)
            {
                CreateBox(new(i * 0.3f + 0.15f, -i * rise - 5f, 0f), new(0.3f, 10f, 10f));
            }

            for (int i = 0; i < 150; i++)
            {
                float x = i * 0.002f;
                MovementSimulation simulation = new(CreateMotor(new(x, 3f, 0f)), Vector3.down * 20f);

                for (int tick = 0; tick < 60; tick++)
                {
                    simulation.Simulate(DeltaTime);
                }

                Assert.IsTrue(simulation.IsGrounded, $"from {x}");
                Assert.AreEqual(x, simulation.Position.x, 1e-3f);
            }
        }

        [Test, Pairwise]
        public void SteepStairs_AreDescended_WithoutLosingSupport([Values(0.2f, 0.25f, 0.28f, 0.3f)] float rise, [Values(0.3f, 0.4f, 0.5f)] float radius, [Values] bool sprint)
        {
            for (int i = -10; i < 40; i++)
            {
                CreateBox(new(i * 0.3f + 0.15f, -Mathf.Max(0, i) * rise - 5f, 0f), new(0.3f, 10f, 10f));
            }

            for (int i = 0; i < 40; i++)
            {
                float start = -1f - i * 0.0131f;
                MovementSimulation simulation = new(new(PhysicsScene, radius, 1.8f, new(start, 0.905f, 0f)), Vector3.down * 20f);

                for (int tick = 0; tick < 200; tick++)
                {
                    simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = sprint ? 7f : 4f });

                    if (simulation.Position.x > 10f)
                    {
                        break;
                    }

                    Assert.IsTrue(simulation.IsGrounded, $"from {start} at {simulation.Position.x}");
                }

                Assert.Greater(simulation.Position.x, 10f, $"from {start}");
            }
        }

        [Test]
        public void UpwardVelocity_LeavesGround_WithoutSnappingBack()
        {
            CreateFloor();
            KinematicMotor motor = CreateMotor(Standing);

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(0f, 5f, 0f) }, DeltaTime);

            TestAssert.AreEqual(Standing + new Vector3(0f, 0.1f, 0f), motor.Position, "position");
            TestAssert.AreEqual(new(0f, 5f, 0f), result.ResolvedVelocity, "velocity");
            Assert.IsNull(result.Support);
        }

        [Test]
        public void DownwardIntent_IsBlockedByFloor()
        {
            CreateFloor();
            KinematicMotor motor = CreateMotor(new(0f, 2f, 0f));

            Assert.IsTrue(Walk(motor, new(0f, -20f, 0f), 10, out _));
        }

        [Test]
        public void OverlappingWall_IsStillSolid_AndPushesMotorOut()
        {
            // The wall was moved 0.1 into the resting character.
            CreateBox(new(0.9f, 0f, 0f), new(1f, 10f, 10f));
            KinematicMotor motor = CreateMotor(Vector3.zero);

            bool blocked = Walk(motor, new(20f, 0f, 0f), 1, out MovementResult result);

            Assert.IsTrue(blocked);
            TestAssert.AreEqual(new(-0.1f, 0f, 0f), motor.Position, "position", Tolerance);
            TestAssert.AreEqual(Vector3.zero, result.ResolvedVelocity, "velocity");
            AssertNoOverlap(motor.Position);
        }

        [Test]
        public void OverlappingFloor_IsLeftBeforeMovingPastItsEdge()
        {
            CreateBox(new(-5f, -0.5f, 0f), new(10f, 1f, 10f));
            KinematicMotor motor = CreateMotor(new(-1f, 0.9f, 0f));

            motor.Move(new MovementRequest { CarryDisplacements = new Vector3[] { new(2f, 0f, 0f) } }, DeltaTime);

            TestAssert.AreEqual(new(1f, Standing.y, 0f), motor.Position, "position", 1e-3f);
        }

        [Test]
        public void OverlappingWall_IsNotLost_AmongManyOverlaps()
        {
            for (int i = 0; i < 16; i++)
            {
                CreateBox(new(0f, 0f, -0.55f), new(10f, 10f, 0.2f));
            }

            CreateBox(new(0.45f, 0f, 0f), new(0.1f, 10f, 10f));
            KinematicMotor motor = CreateMotor(Vector3.zero);

            motor.Move(new MovementRequest { SelfVelocity = new(2f, 0f, 0f) }, 1f);

            Assert.LessOrEqual(motor.Position.x, -0.1f);
        }

        [Test]
        public void LandingUnderSlantedCeiling_LeavesNoVelocityIntoIt()
        {
            CreateFloor();
            CreateBox(new(1.166f, 2.2f, 0f), new(10f, 1f, 10f), Quaternion.Euler(0f, 0f, -60f));
            KinematicMotor motor = CreateMotor(new(0f, 1.3f, 0f));

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(3f, -1f, 0f) }, 1f);

            Assert.IsNotNull(result.Support);
            TestAssert.AreEqual(Vector3.zero, result.ResolvedVelocity, "velocity", 1e-3f);
        }

        [Test]
        public void SteepSlope_IsNotSupport_WhenAnotherColliderIsFlatBehindIt()
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, 65f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(-normal * 0.5f, new(10f, 1f, 10f), rotation);
            CreateBox(new(0.01f, 0.017f, 0f), new(0.001f, 0.004f, 0.02f));
            KinematicMotor motor = CreateMotor(normal * Radius + Vector3.up * (0.5f + KinematicMotor.Skin / normal.y + 0.002f));

            Assert.IsNull(motor.Move(new MovementRequest(), DeltaTime).Support);
        }

        [Test]
        public void FastDescent_KeepsSupport_WhateverTheSubstepCount()
        {
            const float Angle = 30f * Mathf.Deg2Rad;
            CreateSlope(0f, 30f);
            Vector3 start = new(5f, 5f * Mathf.Tan(Angle) + 0.5f + (Radius + KinematicMotor.Skin) / Mathf.Cos(Angle), 0f);
            KinematicMotor single = CreateMotor(start);
            KinematicMotor split = CreateMotor(start);
            MovementRequest request = new() { SelfVelocity = new(-30f, 0f, 0f) };

            MovementResult singleResult = single.Move(request, DeltaTime);
            request.CarryDisplacements = new Vector3[2];
            MovementResult splitResult = split.Move(request, DeltaTime);

            Assert.IsNotNull(singleResult.Support, "one substep");
            Assert.IsNotNull(splitResult.Support, "two substeps");
            TestAssert.AreEqual(split.Position, single.Position, "position", 1e-3f);
        }

        [Test]
        public void FastAscent_KeepsSupport_AcrossFlushCrest()
        {
            Quaternion slope = Quaternion.Euler(0f, 0f, 45f);
            CreateBox(slope * new Vector3(-5f, -0.5f, 0f), new(10f, 1f, 10f), slope);
            BoxCollider plateau = CreateBox(new(5f, -0.5f, 0f), new(10f, 1f, 10f));
            float startY = 0.5f + (Radius + KinematicMotor.Skin) * Mathf.Sqrt(2f) - 0.4f;
            KinematicMotor motor = CreateMotor(new(-0.4f, startY, 0f));

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(30f, 0f, 0f) }, DeltaTime);

            Assert.AreSame(plateau, result.Support);
            TestAssert.AreEqual(new(0.2f, Standing.y, 0f), motor.Position, "position", 1e-3f);
        }

        [Test]
        public void SteepSlope_IsNotSupport_WhenItsOwnMeshIsFlatBehindIt()
        {
            float rise = Mathf.Tan(65f * Mathf.Deg2Rad);
            Mesh mesh = new()
            {
                vertices = new Vector3[]
                {
                    new(-1f, -rise, -1f), new(-1f, -rise, 1f), new(1f, rise, 1f), new(1f, rise, -1f),
                    new(0.0095f, 0.019f, -0.01f), new(0.0095f, 0.019f, 0.01f), new(0.012f, 0.019f, 0.01f), new(0.012f, 0.019f, -0.01f),
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
            };
            GameObject go = new("Slope");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            Physics.SyncTransforms();
            Vector3 normal = Quaternion.Euler(0f, 0f, 65f) * Vector3.up;
            KinematicMotor motor = CreateMotor(normal * Radius + Vector3.up * (0.5f + KinematicMotor.Skin / normal.y + 0.002f));

            Collider support = motor.Move(new MovementRequest(), DeltaTime).Support;
            Object.Destroy(mesh);

            Assert.IsNull(support);
        }

        [Test]
        public void NearParallelWallHit_DoesNotStopForwardMove()
        {
            CreateBox(new(1f, 0f, 0f), new(1f, 10f, 100f));
            KinematicMotor motor = CreateMotor(new(-0.0001f, 0f, 0f));

            motor.Move(new MovementRequest { SelfVelocity = new(0.00008f, 0f, 10f) }, 2f);

            Assert.AreEqual(20f, motor.Position.z, 0.01f);
        }

        [Test]
        public void Wall_IsSolid_AtTheExactPointOfContact()
        {
            CreateBox(new(0.55f, 0f, 0f), new(0.1f, 10f, 10f));

            for (int i = -2000; i <= 2000; i++)
            {
                KinematicMotor motor = CreateMotor(new(i * 1e-8f, 0f, 0f));
                motor.Move(new MovementRequest { SelfVelocity = new(100f, 0f, 0f) }, DeltaTime);
                Assert.LessOrEqual(motor.Position.x, 1e-3f, $"start x = {i}e-8");
            }
        }

        [Test]
        public void OwnCollider_IsIgnored()
        {
            CreateFloor();
            KinematicMotor motor = CreateMotor(Standing);
            motor.OwnCollider = CreateBox(Standing, new(1f, 1.9f, 1f));

            bool blocked = Walk(motor, new(60f, 0f, 0f), 5, out MovementResult last);
            blocked |= Walk(motor, new(-60f, 0f, 0f), 10, out last);

            Assert.IsFalse(blocked);
            TestAssert.AreEqual(new(-6f, Standing.y, 0f), motor.Position, "position", Tolerance);
            Assert.IsNotNull(last.Support);
        }

        [TestCase(0.001f)]
        [TestCase(0.2f)]
        public void LongGrazingWalk_NeverEntersWall(float approachSpeed)
        {
            CreateBox(new(1f, 0f, 0f), new(1f, 10f, 400f));
            KinematicMotor motor = CreateMotor(new(-0.006f, 0f, -90f));

            for (int i = 0; i < 1500; i++)
            {
                motor.Move(new MovementRequest { SelfVelocity = new(approachSpeed, 0f, 5f) }, DeltaTime);
                Assert.LessOrEqual(motor.Position.x, 0f, $"tick {i}");
            }

            Assert.AreEqual(60f, motor.Position.z, 0.1f, "must not get stuck");
        }

        [Test]
        public void SidewaysUp_ClimbsStep()
        {
            // The floor is the plane x = 0 and the character stands along +x.
            CreateBox(new(-0.5f, 0f, 0f), new(1f, 40f, 40f));
            CreateBox(new(0.125f, 11f, 0f), new(0.25f, 20f, 10f));
            KinematicMotor motor = CreateMotor(new(Standing.y, 0f, 0f), new KinematicMotorSettings { Up = Vector3.right });

            bool blocked = Walk(motor, new(0f, 3f, 0f), 50, out MovementResult last);

            Assert.IsFalse(blocked);
            TestAssert.AreEqual(new(Standing.y + 0.25f, 3f, 0f), motor.Position, "position", Tolerance);
            Assert.IsNotNull(last.Support);
        }

        private void AssertNoOverlap(Vector3 position)
        {
            Vector3 offset = Vector3.up * (Height * 0.5f - Radius);
            int count = PhysicsScene.OverlapCapsule(position - offset, position + offset, Radius, new Collider[4], Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Assert.AreEqual(0, count, "overlap");
        }

        [Test]
        public void FourthDepenetrationPass_KeepsTheFreePose()
        {
            CreateBox(new(-0.03f, 0f, 0f), new(0.10f, 10f, 10f));
            CreateBox(new(0.5175f, 0f, 0f), new(0.025f, 10f, 10f));
            CreateBox(new(1.0335f, 0f, 0f), new(0.013f, 10f, 10f));
            CreateBox(new(1.544f, 0f, 0f), new(0.012f, 10f, 10f));
            KinematicMotor motor = CreateMotor(Vector3.zero);

            motor.Move(default, DeltaTime);

            AssertNoOverlap(motor.Position);
            Assert.AreEqual(2.055f, motor.Position.x, 1e-3f);
        }

        [Test]
        public void IgnoredColliderPair_DoesNotBlockMotor()
        {
            BoxCollider own = CreateBox(Vector3.zero, new(1f, 2f, 1f));
            BoxCollider wall = CreateBox(new(1.5f, 0f, 0f), new(1f, 10f, 10f));
            own.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            Physics.IgnoreCollision(own, wall);
            Assert.IsTrue(Physics.GetIgnoreCollision(own, wall), "setup: ignored pair");
            KinematicMotor motor = CreateMotor(Vector3.zero);
            motor.OwnCollider = own;

            motor.Move(new MovementRequest { SelfVelocity = Vector3.right * 2f }, 1f);

            Assert.AreEqual(2f, motor.Position.x, 1e-3f);
        }

        [Test]
        public void ColliderPair_IgnoredBetweenTwoTicks_NoLongerCarries()
        {
            BoxCollider own = CreateBox(Vector3.up * 50f, Vector3.one);
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(10f, 1f, 10f));
            KinematicMotor motor = CreateMotor(Standing);
            motor.OwnCollider = own;
            MovementSimulation simulation = new(motor, Vector3.down * 20f);
            simulation.Simulate(DeltaTime);
            Assert.IsTrue(simulation.IsGrounded);

            Physics.IgnoreCollision(own, floor);
            simulation.Simulate(DeltaTime);

            Assert.IsFalse(simulation.IsGrounded);
            Assert.Less(simulation.Position.y, Standing.y - 1e-3f);
        }

        [Test]
        public void ChildOfRotatedBody_IsPushedOutOf_WhereThePhysicsSceneHasIt()
        {
            BoxCollider box = CreateBox(new(2f, 0f, 0f), Vector3.one);
            GameObject root = new("Body");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, Scene);
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            box.transform.SetParent(root.transform);
            Physics.SyncTransforms();
            body.rotation = Quaternion.Euler(0f, 90f, 0f);
            Assert.AreEqual(2f, box.transform.position.x, 1e-3f, "setup: the transform is still behind");
            KinematicMotor motor = CreateMotor(new(0f, 0f, -2f));

            motor.Move(default, DeltaTime);

            Assert.Greater(Vector3.Distance(motor.Position, new(0f, 0f, -2f)), 0.1f);
        }

        /// <summary>
        /// Both surfaces leave no room downward. Which one a query returns first must not matter: here the slope is always
        /// the nearer one. The smaller gap counts as touching, and then the first query does not cast at all.
        /// </summary>
        [Test]
        public void FootOfSteepSlope_IsSupportedByTheFloor(
            [Values(0.0008f, 0.00025f)] float slopeGap, [Values(0f, 0.004f, 0.02f)] float floorDrop, [Values] bool sidewaysUp)
        {
            Quaternion world = sidewaysUp ? Quaternion.Euler(0f, 0f, -90f) : Quaternion.identity;
            Vector3 position = world * new Vector3(0f, Standing.y + 0.00025f, 0f);
            Quaternion slope = world * Quaternion.Euler(0f, 0f, 57f);
            Vector3 lowerCenter = position - world * Vector3.up * (Height * 0.5f - Radius);
            CreateBox(lowerCenter - slope * Vector3.up * (Radius + slopeGap + 0.5f), new(4f, 1f, 10f), slope);
            BoxCollider floor = CreateBox(world * new Vector3(0f, -0.5f - floorDrop, 0f), new(40f, 1f, 40f), world);
            KinematicMotor motor = CreateMotor(position, new() { Up = world * Vector3.up });

            Collider support = motor.FindSupportAfterCarry(null, DeltaTime, out Vector3 normal);

            // As near as a floor has to be without the slope. Further down the slope stops the character before it gets there.
            Assert.AreSame(floorDrop > 0.01f ? null : floor, support);
            TestAssert.AreEqual(position, motor.Position, "position");

            if (support != null)
            {
                TestAssert.AreEqual(world * Vector3.up, normal, "normal");
            }
        }

        [Test]
        public void RunningIntoSteepBank_OnSlope_SlidesAlongTheirCrease(
            [Values(-45f, -10f, 0f, 10f, 45f)] float slope, [Values(55f, 80f, 90f, 125f)] float bank)
        {
            Vector3 ground = Quaternion.Euler(0f, 0f, slope) * Vector3.up;
            Vector3 face = Quaternion.Euler(-bank, 0f, 0f) * Vector3.up;
            CreateBox(-ground * 0.5f, new(60f, 1f, 60f), Quaternion.FromToRotation(Vector3.up, ground));
            CreateBox(Vector3.forward * 2.5f - face * 0.5f, new(60f, 1f, 60f), Quaternion.FromToRotation(Vector3.up, face));
            KinematicMotor motor = CreateMotor(new(0f, 0.5f + (Radius + KinematicMotor.Skin) / ground.y, 0f));
            Vector3 velocity = new(3f, 0f, 3f);
            Walk(motor, velocity, 250, out _);
            Vector3 start = motor.Position;

            Walk(motor, velocity, 25, out MovementResult last);

            Vector3 crease = Vector3.ProjectOnPlane(Vector3.Cross(ground, face), Vector3.up);
            Vector3 moved = Vector3.ProjectOnPlane(motor.Position - start, Vector3.up);
            TestAssert.AreEqual(Vector3.Project(velocity, crease) * 0.5f, moved, "moved", Tolerance);
            Assert.IsNotNull(last.Support);
        }

        [Test]
        public void RunningUnderCeiling_ThatComesDown_SlidesAlongIt(
            [Values(-35f, 0f, 35f)] float slope, [Values(0.1f, 0.3f, 2f)] float closing)
        {
            KinematicMotor motor = CreateUnderClosingCeiling(slope, closing, out Vector3 ground, out Vector3 ceiling);
            Vector3 velocity = new(2f, 0f, 2f);
            Walk(motor, velocity, 200, out _);
            Vector3 before = motor.Position;

            Walk(motor, velocity, 25, out _);

            Vector3 crease = Vector3.ProjectOnPlane(Vector3.Cross(ground, ceiling), Vector3.up);
            Vector3 moved = Vector3.ProjectOnPlane(motor.Position - before, Vector3.up);
            TestAssert.AreEqual(Vector3.Project(velocity, crease) * 0.5f, moved, "moved", Tolerance);

            Vector3 foot = motor.Position + Vector3.down * (Height * 0.5f - Radius);
            Assert.Greater(Vector3.Dot(foot, ground), Radius, "pressed into the ground");
        }

        [Test]
        public void JumpingUnderCeiling_ThatComesDown_IsNotPressedIntoTheGround()
        {
            KinematicMotor motor = CreateUnderClosingCeiling(-35f, 3f, out Vector3 ground, out _);
            MovementSimulation simulation = new(motor, new Vector3(0f, -20f, 0f));
            Vector3 direction = Quaternion.Euler(0f, -15f, 0f) * Vector3.right;

            for (int i = 0; i < 200; i++)
            {
                simulation.Simulate(DeltaTime, new MovementInput { Move = direction, Jump = i % 25 == 5, Speed = 4f });

                Vector3 foot = motor.Position + Vector3.down * (Height * 0.5f - Radius);
                Assert.Greater(Vector3.Dot(foot, ground), Radius, $"tick {i}");
            }
        }

        /// <summary>The ceiling meets the head after half a meter, and comes down towards +z.</summary>
        private KinematicMotor CreateUnderClosingCeiling(float slope, float closing, out Vector3 ground, out Vector3 ceiling)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, slope);
            ground = rotation * Vector3.up;
            CreateBox(-ground * 0.5f, new(60f, 1f, 60f), rotation);
            Vector3 start = new(0f, 0.5f + (Radius + KinematicMotor.Skin) / ground.y, 0f);

            ceiling = Quaternion.AngleAxis(closing, rotation * Vector3.right) * -ground;
            float gap = KinematicMotor.Skin + 0.5f * Mathf.Sin(closing * Mathf.Deg2Rad);
            Vector3 head = start + Vector3.up * (Height * 0.5f - Radius);
            CreateBox(head - ceiling * (Radius + gap + 0.5f), new(60f, 1f, 60f), Quaternion.FromToRotation(Vector3.up, ceiling));
            return CreateMotor(start);
        }

        [TestCase(0f)]
        [TestCase(10f)]
        public void Carry_UpAlongWall_OffTheSideOfASlope_KeepsItsRise(float uphillSpeed)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, 30f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(Vector3.back * 4.75f - normal * 0.5f, new(20f, 1f, 10f), rotation);
            CreateBox(new(1f + KinematicMotor.Skin * 0.5f, 0f, 0f), new(1f, 10f, 20f));
            float standingHeight = Height * 0.5f - Radius + (Radius + KinematicMotor.Skin) / normal.y;
            KinematicMotor motor = CreateMotor(Vector3.up * standingHeight);

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = Vector3.right * uphillSpeed,
                CarryDisplacements = new[] { new Vector3(0.2f, 0.2f, 2f) },
            }, DeltaTime);

            Assert.IsNull(result.Support, "the carry has left the slope");
            TestAssert.AreEqual(new(0f, 0.2f, 2f), result.ActualDisplacement, "displacement", 1e-3f);
        }

        [TestCase(0f)]
        [TestCase(0.02f)]
        public void Jump_AwayFromOverlappingSlope_DoesNotGetAnExtraPush(float carryDistance)
        {
            const float overlap = 0.04f;
            Quaternion rotation = Quaternion.Euler(0f, 0f, 30f);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(-normal * 0.5f, new(20f, 1f, 20f), rotation);
            float startHeight = Height * 0.5f - Radius + (Radius - overlap) / normal.y;
            KinematicMotor motor = CreateMotor(Vector3.up * startHeight);
            Vector3 velocity = new(-5f, 3f, 0f);
            Vector3 carry = normal * carryDistance;

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = velocity,
                CarryDisplacements = carryDistance > 0f ? new[] { carry } : null,
            }, DeltaTime);

            Assert.IsNull(result.Support);
            TestAssert.AreEqual(velocity * DeltaTime + carry, result.ActualDisplacement, "displacement", 1e-3f);
        }

        [TestCase(0f, true)]
        [TestCase(0.1f, false)]
        [TestCase(0.4f, false)]
        [TestCase(1f, false)]
        public void Trough_ReportsWedged_OnlyWhenItsCreaseHasNoDescent(float grade, bool wedged)
        {
            const float angle = 60f;
            Quaternion tilt = Quaternion.Euler(grade, 0f, 0f);

            foreach (float side in new[] { -angle, angle })
            {
                Quaternion face = tilt * Quaternion.Euler(0f, 0f, side);
                CreateBox(face * new Vector3(Mathf.Sign(side) * 10f, -0.5f, 0f), new(20f, 1f, 60f), face);
            }

            float gap = KinematicMotor.Skin + 0.001f;
            float bottomCenterHeight = (Radius + gap) / Mathf.Cos(angle * Mathf.Deg2Rad);
            Vector3 start = tilt * Vector3.up * bottomCenterHeight + Vector3.up * (Height * 0.5f - Radius);
            KinematicMotor motor = CreateMotor(start);

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = tilt * Vector3.forward * 2f }, DeltaTime);

            Assert.IsNull(result.Support);
            Assert.Greater(result.ActualDisplacement.z, 0.03f, "the capsule traveled along the crease");
            Assert.AreEqual(wedged, result.Wedged);
        }

        [TestCase(0f, 0.2f, 0f, 0f, 0.015f)]
        [TestCase(10f, -0.1f, 0.1f, 0f, 0.127f)]
        [TestCase(0f, 0.2f, -0.12f, 0.02f, -0.005f)]
        public void Carry_SlidingAlongWall_LeavesSlopeWithoutUnusedClimb(
            float uphillSpeed, float carryX, float carryRise, float airGap, float maxRise)
        {
            const float wallTravel = 0.02f;
            Quaternion ramp = Quaternion.Euler(0f, 0f, 30f);
            Vector3 normal = ramp * Vector3.up;
            CreateBox(Vector3.back * 4f - normal * 0.5f, new(20f, 1f, 10f), ramp);
            CreateBox(new(Radius + KinematicMotor.Skin + wallTravel + 0.5f, 0f, 0f), new(1f, 10f, 20f));
            float standingHeight = Height * 0.5f - Radius + (Radius + KinematicMotor.Skin) / normal.y;
            KinematicMotor motor = CreateMotor(Vector3.up * (standingHeight + airGap));

            MovementResult result = motor.Move(new MovementRequest
            {
                SelfVelocity = Vector3.right * uphillSpeed,
                CarryDisplacements = new[] { new Vector3(carryX, carryRise, 2f) },
            }, DeltaTime);

            Assert.IsNull(result.Support, "the capsule left the ramp");
            Assert.That(result.ActualDisplacement.x, Is.EqualTo(wallTravel).Within(0.002f));
            Assert.That(result.ActualDisplacement.z, Is.EqualTo(2f).Within(0.002f));
            Assert.That(result.ActualDisplacement.y, Is.LessThan(maxRise), "unused climb");
        }

        [TestCase(89f)]
        [TestCase(89.5f)]
        [TestCase(89.9f)]
        public void NearlyVerticalTrough_AtSkinGap_IsWedged(float angle)
        {
            Vector3 start = Vector3.up * 2f;
            Vector3 bottomSphere = start - Vector3.up * (Height * 0.5f - Radius);

            foreach (float side in new[] { -angle, angle })
            {
                Quaternion face = Quaternion.Euler(0f, 0f, side);
                CreateBox(bottomSphere - face * Vector3.up * (Radius + KinematicMotor.Skin + 0.5f), new(20f, 1f, 20f), face);
            }

            MovementResult result = CreateMotor(start).Move(default, DeltaTime);

            Assert.IsNull(result.Support);
            Assert.IsTrue(result.Wedged);
        }

        /// <summary>Close to the diagonal of a large box, PhysX often reports an overlap that is not there.</summary>
        [Test]
        public void LargeFloor_SupportsAndStopsTheCharacter_NearItsDiagonal(
            [Values(50f, 100f, 200f, 1000f)] float size, [Values(0f, 20f)] float slope)
        {
            Quaternion rotation = Quaternion.Euler(slope, 2f * slope, slope);
            Vector3 ground = rotation * Vector3.up;
            CreateBox(-ground * 0.5f, new(size, 1f, size), rotation);
            float standing = Height * 0.5f - Radius + (Radius + KinematicMotor.Skin) / ground.y;

            for (int i = 0; i < 100; i++)
            {
                float x = i * 0.2f - 10f;
                Vector3 place = rotation * new Vector3(x, 0f, x + 1e-4f * (i % 3 - 1)) + Vector3.up * standing;

                Assert.IsNotNull(CreateMotor(place).Move(default, DeltaTime).Support, $"standing at {x}");

                KinematicMotor falling = CreateMotor(place + Vector3.up * 0.02f);
                MovementResult result = falling.Move(new MovementRequest { SelfVelocity = new(2f, -20f, 2f) }, DeltaTime);
                Vector3 foot = falling.Position + Vector3.down * (Height * 0.5f - Radius);
                Assert.IsNotNull(result.Support, $"falling at {x}");
                Assert.Greater(Vector3.Dot(foot, ground), Radius, $"falling at {x}");
            }
        }

        /// <summary>Floor and wall are one collider, so the distance to it is not the distance to the floor.</summary>
        [Test]
        public void WalkAwayFromWall_OfSameMeshAsFloor_StaysOnFloor()
        {
            Mesh mesh = new()
            {
                vertices = new Vector3[]
                {
                    new(0f, 0f, -5f), new(0f, 4f, -5f), new(0f, 4f, 5f), new(0f, 0f, 5f),
                    new(0f, 0f, -5f), new(0f, 0f, 5f), new(10f, 0f, 5f), new(10f, 0f, -5f),
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 },
            };
            GameObject go = new("Corner");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            Physics.SyncTransforms();

            KinematicMotor motor = CreateMotor(new(0.49f, Standing.y, 0f));

            // The cast starts in the wall, so it finds no ground here. It must not report the corner as a slope either.
            motor.FindSupportAfterCarry(null, DeltaTime, out Vector3 normal);
            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(55f, 0f, 0f) }, DeltaTime);
            Object.Destroy(mesh);

            TestAssert.AreEqual(Vector3.up, normal, "normal");
            Assert.IsNotNull(result.Support);
            TestAssert.AreEqual(new(1.59f, Standing.y, 0f), motor.Position, "position", Tolerance);
        }

        /// <summary>
        /// The gap to a huge box that PhysX takes for an overlap can be larger than a small character. Says nothing about
        /// the support: PhysX may also report such a box too near, and that delays the landing.
        /// </summary>
        [Test]
        public void HugeFloor_IsNotPassedBySmallFallingCharacter_NearItsDiagonal()
        {
            CreateBox(new(0f, -0.05f, 0f), new(2000f, 0.1f, 2000f));

            for (int i = 0; i < 320; i++)
            {
                float x = i % 40 * 0.5f - 9.975f;
                float gap = 0.16f + 0.01f * (i / 40);
                KinematicMotor motor = new(PhysicsScene, 0.15f, 0.3f, new(x, 0.15f + gap, x));
                MovementRequest fall = new() { SelfVelocity = new(0f, -25f, 0f) };

                motor.Move(fall, DeltaTime);
                Assert.Greater(motor.Position.y, 0.15f, $"gap {gap} at {x}");
            }
        }

        [Test]
        public void HugeBox_SupportsCharacterOnItsEdge()
        {
            const float Outside = 0.4f;
            CreateBox(new(500f, -0.5f, 0f), new(1000f, 1f, 1000f));
            float reach = Radius + KinematicMotor.Skin;
            float standing = Height * 0.5f - Radius + Mathf.Sqrt(reach * reach - Outside * Outside);

            for (int i = 0; i < 400; i++)
            {
                float z = i * 0.02f - 4f;
                KinematicMotor motor = CreateMotor(new(-Outside, standing, z));
                Assert.IsNotNull(motor.FindSupportAfterCarry(null, DeltaTime, out Vector3 normal), $"at {z}");
                TestAssert.AreEqual(Vector3.up, normal, $"normal at {z}", 1e-3f);
            }
        }

        [Test]
        public void HugeOverhang_WithHeadroomAboveSkin_DoesNotBlockWalkingUnderIt()
        {
            const float Size = 1000f;
            CreateFloor();
            // Bottom at y = 2.011: 6 mm above the standing head (y = 2.005), strictly more than Skin.
            CreateBox(new(Size * 0.5f, 2.511f, 0f), new(Size, 1f, Size));

            for (int i = 0; i < 400; i++)
            {
                float z = i * 0.02f - 4f;
                KinematicMotor motor = CreateMotor(new(-0.03f, Standing.y, z));
                MovementResult result = motor.Move(new MovementRequest
                {
                    SelfVelocity = new(5f, 0f, 0f),
                    TrackedIntent = Vector3.right,
                }, DeltaTime);

                Assert.IsFalse(result.IntentBlocked, $"blocked at z={z}");
                Assert.AreEqual(0.07f, motor.Position.x, 1e-3f, $"position at z={z}");
                TestAssert.AreEqual(new(5f, 0f, 0f), result.ResolvedVelocity, $"velocity at z={z}", 1e-3f);
            }
        }

        [Test]
        public void FallingOutsideHugeBoxEdge_IsNotDeflectedSideways()
        {
            const float Size = 1000f;
            CreateBox(new(Size * 0.5f, -0.5f, 0f), new(Size, 1f, Size));
            float y = Height * 0.5f - Radius + 0.05f;

            for (int i = 0; i < 400; i++)
            {
                float z = i * 0.02f - 4f;
                KinematicMotor motor = CreateMotor(new(-0.502f, y, z));
                MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(0f, -20f, 0f) }, DeltaTime);

                Assert.AreEqual(-0.502f, motor.Position.x, 1e-3f, $"deflected x at z={z}");
                TestAssert.AreEqual(new(0f, -20f, 0f), result.ResolvedVelocity, $"velocity at z={z}", 1e-3f);
            }
        }

        [Test]
        public void SmallCharacter_FallingOutsideHugeBoxEdge_DoesNotStopInMidAir()
        {
            const float Size = 2000f;
            CreateBox(new(Size * 0.5f, -0.5f, 0f), new(Size, 1f, Size));

            for (int i = 0; i < 400; i++)
            {
                float z = i * 0.02f - 4f;
                KinematicMotor motor = new(PhysicsScene, 0.15f, 0.3f, new(-0.155f, 0.16f, z));
                MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(0f, -25f, 0f) }, DeltaTime);

                Assert.AreEqual(-0.155f, motor.Position.x, 1e-3f, $"x at z={z}");
                Assert.AreEqual(-0.34f, motor.Position.y, 1e-3f, $"y at z={z}");
                TestAssert.AreEqual(new(0f, -25f, 0f), result.ResolvedVelocity, $"velocity at z={z}", 1e-3f);
            }
        }

        [Test]
        public void FallingOntoHugeBoxEdge_LandsInsteadOfSlidingOff()
        {
            const float Size = 1000f;
            const float Outside = 0.44f;
            const float Gap = 0.015f;
            CreateBox(new(Size * 0.5f, -0.5f, 0f), new(Size, 1f, Size));
            float reach = Radius + Gap;
            float startY = Height * 0.5f - Radius + Mathf.Sqrt(reach * reach - Outside * Outside);

            for (int i = 0; i < 400; i++)
            {
                float z = i * 0.02f - 4f;
                KinematicMotor motor = CreateMotor(new(-Outside, startY, z));
                MovementResult result = motor.Move(new MovementRequest { SelfVelocity = new(0f, -5f, 0f) }, DeltaTime);

                Assert.IsNotNull(result.Support, $"lost support at z={z}");
                Assert.AreEqual(-Outside, motor.Position.x, 1e-3f, $"slid off at z={z}");
            }
        }

        [Test]
        public void HugeHighStep_AboveStepHeight_IsNotClimbed()
        {
            const float Size = 2000f;
            CreateFloor();
            CreateBox(new(Size * 0.5f, 0.16f, 0f), new(Size, 0.32f, Size));

            for (int i = 0; i < 400; i++)
            {
                float z = i * 0.02f - 4f;
                KinematicMotor motor = CreateMotor(new(-0.505f, Standing.y, z));
                motor.Move(new MovementRequest { SelfVelocity = new(8f, 0f, 0f) }, DeltaTime);

                Assert.AreEqual(Standing.y, motor.Position.y, Tolerance, $"climbed at z={z}");
            }
        }

        [Test]
        public void OverlappingWall_StillPushesOut_OnLargeConvexMeshFloor()
        {
            const float Size = 1000f;
            float h = Size * 0.5f;
            Mesh mesh = new()
            {
                vertices = new Vector3[]
                {
                    new(-h, -1f, -h), new(h, -1f, -h), new(h, -1f, h), new(-h, -1f, h),
                    new(-h, 0f, -h), new(h, 0f, -h), new(h, 0f, h), new(-h, 0f, h),
                },
                triangles = new[]
                {
                    4, 7, 6, 4, 6, 5,
                    0, 1, 2, 0, 2, 3,
                    0, 4, 5, 0, 5, 1,
                    2, 6, 7, 2, 7, 3,
                    0, 3, 7, 0, 7, 4,
                    1, 5, 6, 1, 6, 2,
                },
            };
            GameObject floor = new("ConvexFloor");
            SceneManager.MoveGameObjectToScene(floor, Scene);
            MeshCollider mc = floor.AddComponent<MeshCollider>();
            mc.convex = true;
            mc.sharedMesh = mesh;

            // Wall running along the diagonal x = z, overlapping every capsule on the diagonal by 0.05 m.
            Quaternion wallRot = Quaternion.Euler(0f, 45f, 0f);
            Vector3 pushDir = wallRot * Vector3.left;
            CreateBox(wallRot * new Vector3(0.95f, 2f, 0f), new(1f, 10f, 40f), wallRot);

            try
            {
                for (int i = 0; i < 200; i++)
                {
                    float x = i * 0.1f - 10f;
                    Vector3 place = new(x, Standing.y, x + 1e-4f * (i % 3 - 1));
                    KinematicMotor motor = CreateMotor(place);
                    motor.Move(default, DeltaTime);

                    float pushed = Vector3.Dot(motor.Position - place, pushDir);
                    Assert.Greater(pushed, 0.05f, $"reverted depenetration at x={x}");
                }
            }
            finally
            {
                Object.Destroy(mesh);
            }
        }

        /// <summary>PhysX finds no way out of a mesh for a capsule right on a ridge of it.</summary>
        [Test]
        public void PinchedUnderRidgeOfMesh_DoesNotEnterIt()
        {
            const float Gap = 0.0004f;
            Mesh mesh = new()
            {
                vertices = new Vector3[] { new(-2f, 0.02f, -2f), new(0f, 0f, -2f), new(2f, 0.02f, -2f), new(-2f, 0.02f, 2f), new(0f, 0f, 2f), new(2f, 0.02f, 2f) },
                triangles = new[] { 0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4 },
            };
            GameObject go = new("Ceiling");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = Vector3.up * (Height + 2f * Gap);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            CreateBox(Vector3.down * 0.5f, new(10f, 1f, 10f));
            KinematicMotor motor = CreateMotor(Vector3.up * (Height * 0.5f + Gap));

            motor.Move(default, DeltaTime);
            motor.Move(new MovementRequest { SelfVelocity = Vector3.up * 5f }, DeltaTime);
            float top = motor.Position.y + Height * 0.5f;
            Object.Destroy(mesh);

            Assert.LessOrEqual(top, Height + 2f * Gap);
        }

        [TestCase(60f)]
        [TestCase(75f)]
        [TestCase(85f)]
        public void TroughAtSkinGap_IsWedged_AlsoWithoutMoving(float angle)
        {
            foreach (float side in new[] { -angle, angle })
            {
                Quaternion face = Quaternion.Euler(0f, 0f, side);
                CreateBox(face * new Vector3(Mathf.Sign(side) * 10f, -0.5f, 0f), new(20f, 1f, 60f), face);
            }

            float normalUp = Mathf.Cos(angle * Mathf.Deg2Rad);
            KinematicMotor motor = CreateMotor(Vector3.up * (0.5f + (Radius + KinematicMotor.Skin) / normalUp));

            MovementResult result = motor.Move(default, DeltaTime);

            Assert.IsNull(result.Support);
            Assert.IsTrue(result.Wedged);
        }

        [TestCase(-30f, 0f)]
        [TestCase(-30f, 0.04f)]
        [TestCase(30f, 0f)]
        public void Carry_AlongWall_OffTheSideOfASlope_IsNotLifted(float slope, float rise)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, slope);
            Vector3 normal = rotation * Vector3.up;
            CreateBox(Vector3.back * 4.75f - normal * 0.5f, new(20f, 1f, 10f), rotation);
            CreateBox(new(1f + KinematicMotor.Skin, 0f, 0f), new(1f, 10f, 20f));
            KinematicMotor motor = CreateMotor(Vector3.up * (0.5f + (Radius + KinematicMotor.Skin) / normal.y));

            MovementResult result = motor.Move(new() { CarryDisplacements = new[] { new Vector3(0.2f, rise, 2f) } }, DeltaTime);

            TestAssert.AreEqual(new(0f, rise, 2f), result.ActualDisplacement, "displacement", 1e-3f);
        }

        [TestCase(2f)]
        [TestCase(4f)]
        public void Carry_IntoTiltedCeiling_BlocksUpwardIntent(float tilt)
        {
            CreateFloor();
            Quaternion rotation = Quaternion.Euler(0f, 0f, tilt);
            CreateBox(Vector3.up * 2.05f + rotation * Vector3.up * 0.5f, new(20f, 1f, 20f), rotation);
            KinematicMotor motor = CreateMotor(Standing);

            MovementResult result = motor.Move(new() { TrackedIntent = Vector3.up, CarryDisplacements = new[] { Vector3.up * 0.1f } }, DeltaTime);

            Assert.IsTrue(result.IntentBlocked);
        }

        [TestCase(0f)]
        [TestCase(0.004f)]
        public void SnapBesideSteepSlope_ReachesTheFloor_PastTheSlope(float extraDrop)
        {
            const float Drop = 0.1f;
            Vector3 start = Standing + new Vector3(0f, Drop + 0.00025f, -1f);
            CreateBox(new(0f, Drop - 0.5f, -1.3f), new(6f, 1f, 1.4f));
            BoxCollider floor = CreateBox(new(0f, -0.5f - extraDrop, 0f), new(40f, 1f, 40f));
            Quaternion slope = Quaternion.Euler(0f, 0f, 57f);
            Vector3 normal = slope * Vector3.up;
            Vector3 lowerCenter = start - Vector3.up * (Height * 0.5f - Radius);
            float gap = KinematicMotor.Skin + Drop * normal.y;
            CreateBox(lowerCenter - normal * (Radius + gap + 0.5f), new(4f, 1f, 10f), slope);
            KinematicMotor motor = CreateMotor(start);

            MovementResult result = motor.Move(new() { SelfVelocity = Vector3.forward / DeltaTime }, DeltaTime);

            // The slope leaves room for exactly this drop. A floor further down takes a move that leads a little away from it.
            Vector3 moved = motor.Position - start;
            float aside = extraDrop / Mathf.Tan(57f * Mathf.Deg2Rad);
            Assert.AreSame(floor, result.Support);
            Assert.AreEqual(-Drop - extraDrop, moved.y, 5e-4f);
            Assert.That(-moved.x, Is.InRange(aside - 5e-4f, aside + KinematicMotor.Skin + 5e-4f));
        }

        [Test]
        public void SnapBesideSteepSlope_ReportsTheNearerFloor([Values] bool nearerFirst)
        {
            const float Snap = 0.0009f;
            Vector3 start = Standing + Vector3.up * 0.001f;
            Quaternion slope = Quaternion.Euler(0f, 0f, 57f);
            Vector3 normal = slope * Vector3.up;
            Vector3 lowerCenter = start - Vector3.up * (Height * 0.5f - Radius);
            float gap = KinematicMotor.Skin + Snap * normal.y;
            CreateBox(lowerCenter - normal * (Radius + gap + 0.5f), new(4f, 1f, 10f), slope);
            BoxCollider first = CreateBox(new(0f, nearerFirst ? -0.5f : -0.5003f, 0f), new(40f, 1f, 40f));
            BoxCollider second = CreateBox(new(0f, nearerFirst ? -0.5003f : -0.5f, 0f), new(40f, 1f, 40f));
            KinematicMotor motor = CreateMotor(start);

            MovementResult result = motor.Move(default, DeltaTime);

            Assert.AreSame(nearerFirst ? first : second, result.Support);
            Assert.AreEqual(start.y - Snap, motor.Position.y, 5e-5f);
        }

        [Test]
        public void FootOfSteepSlope_LetsCharacterJump()
        {
            CreateSlope(1f, 57f);
            CreateFloor();
            MovementInput input = new() { Move = new(1f, 0f, 0.3f), Speed = 7f };

            for (int i = 0; i < 30; i++)
            {
                MovementSimulation simulation = new(CreateMotor(new(i * 0.013f - 1f, Standing.y, 0f)), Vector3.down * 20f);

                for (int tick = 0; tick < 20 + i; tick++)
                {
                    simulation.Simulate(DeltaTime, input);
                    Assert.IsTrue(simulation.IsGrounded, $"run {i}, tick {tick}");
                }

                input.Jump = true;
                simulation.Simulate(DeltaTime, input);
                input.Jump = false;
                Assert.Greater(simulation.SelfVelocity.y, 5f, $"run {i}");
            }
        }

        [TestCase(0f)]
        [TestCase(-0.5f)]
        [TestCase(-5f)]
        public void Fall_OntoStepEdge_WhileMovingForward_StepsUp(float tilt)
        {
            // The top may slope down in the direction of movement.
            Quaternion rotation = Quaternion.Euler(0f, 0f, tilt);
            CreateBox(rotation * new Vector3(5f, -5f, 0f), new(10f, 10f, 10f), rotation);
            KinematicMotor motor = new(PhysicsScene, 0.5f, 2f, new Vector3(-0.49f, 0.8f, 0f));
            MovementSimulation simulation = new(motor, new Vector3(0f, -20f, 0f));

            for (int i = 0; i < 15; i++)
            {
                simulation.Simulate(0.02f, new MovementInput { Move = Vector3.right, Speed = 4f });
            }

            Assert.IsTrue(simulation.IsGrounded);
            Assert.Greater(simulation.Position.x, 0f);
        }

        [Test]
        public void Fall_AlongSlightlyTiltedWall_DoesNotHangInTheAir([Values(0.01f, 0.1f, 0.3f)] float tilt)
        {
            CreateBox(new(0f, -0.5f, 0f), new(50f, 1f, 50f));
            CreateBox(new(2f, 2f, 0f), new(1f, 4f, 20f), Quaternion.Euler(0f, 0f, -tilt));
            KinematicMotorSettings settings = new() { StepHeight = 0.4f };
            KinematicMotor motor = new(PhysicsScene, 0.3f, 1.8f, new(0.2f, 2.5f, 0f), settings);
            MovementSimulation simulation = new(motor, Vector3.down * 20f);

            for (int i = 0; i < 100; i++)
            {
                simulation.Simulate(0.02f, new MovementInput { Move = Vector3.right, Speed = 4f });
            }

            Assert.AreEqual(0.9f + KinematicMotor.Skin, simulation.Position.y, 1e-3f);
        }

        /// <summary>The wall beside a staircase takes its part of the walk. What is left leads up, however hard the character leans on it.</summary>
        [Test, Pairwise]
        public void Stairs_AreClimbed_AlongTheWallBesideThem(
            [Values(-75f, -20f, 5f, 45f)] float lean, [Values(30f, 120f)] float rate, [Values(1f, 4f, 7f)] float speed, [Values(0f, 25f)] float turn, [Values] bool isMesh)
        {
            const float Rise = 0.2f;
            const int Count = 8;
            float side = Mathf.Sign(lean);
            List<BoxCollider> boxes = new() { CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f)), CreateBox(new(0f, 4f, -side * 0.92f), new(40f, 8f, 1f)) };

            for (int i = 0; i < Count; i++)
            {
                boxes.Add(CreateBox(new Vector3(1f + 0.3f * i, Rise * (i + 0.5f), 0f) + Quaternion.Euler(0f, turn, 0f) * Vector3.right * 10f, new(20f, Rise, 40f), Quaternion.Euler(0f, turn, 0f)));
            }

            if (isMesh)
            {
                MergeIntoOneMesh(boxes);
            }

            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, new(0f, 0.9f + KinematicMotor.Skin, 0f));
            Vector3 velocity = Quaternion.AngleAxis(lean, Vector3.up) * Vector3.right * speed;
            int ticks = Mathf.CeilToInt(5f / velocity.x * rate);

            for (int i = 0; i < ticks; i++)
            {
                MovementResult result = motor.Move(new MovementRequest { SelfVelocity = velocity, TrackedIntent = Vector3.right }, 1f / rate);
                Assert.IsFalse(result.IntentBlocked, $"tick {i}");
                Assert.IsNotNull(result.Support, $"tick {i}");
                Assert.AreEqual(velocity.x / rate, result.ActualDisplacement.x, Mathf.Max(velocity.x / rate * 0.05f, 3e-4f), $"tick {i}");
            }

            Assert.AreEqual(Rise * Count + 0.9f + KinematicMotor.Skin, motor.Position.y, KinematicMotor.Skin);
        }

        /// <summary>What stands beside the step is not in the way of climbing it along that wall.</summary>
        [Test]
        public void AngledRiser_ReachedWithTheEndOfAMove_BesideAWall_DoesNotBlock()
        {
            CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            Quaternion rotation = Quaternion.Euler(0f, 60f, 0f);
            CreateBox(rotation * Vector3.forward * 1.45f + Vector3.up * 0.09f, new(8f, 0.18f, 2f), rotation);
            CreateBox(new(0f, 2f, 0.909f), new(8f, 4f, 1f));
            Vector3 start = new(0f, 0.9f + KinematicMotor.Skin, 0f);

            for (int i = 0; i <= 400; i++)
            {
                KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, start);
                float distance = 0.03f + i * 0.0001f;
                MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * distance * 30f, TrackedIntent = Vector3.right }, 1f / 30f);

                Assert.IsFalse(result.IntentBlocked, $"{distance:F4}");
                Assert.AreEqual(distance, motor.Position.x, 0.0002f);
            }
        }

        /// <summary>The character fits below it, but not when it is lifted by the whole step height.</summary>
        [Test, Pairwise]
        public void Step_BelowALowLintel_IsClimbed([Values(0.1f, 0.18f, 0.25f, 0.28f)] float rise, [Values(0.01f, 0.08f, 0.15f)] float room, [Values(-0.1f, 0f, 0.1f)] float behind, [Values(0.5f, 4f, 8f)] float speed)
        {
            CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            CreateBox(new(3f, rise * 0.5f, 0f), new(4f, rise, 12f));
            CreateBox(new(1.25f + behind, rise + 1.8f + KinematicMotor.Skin + room + 0.5f, 0f), new(0.5f, 1f, 12f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, new(0.4f, 0.9f + KinematicMotor.Skin, 0f));
            int blocked = 0;

            for (float x = 0.4f; x < 2.5f; x += speed * 0.02f)
            {
                MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed, TrackedIntent = Vector3.right }, 0.02f);
                blocked += result.IntentBlocked ? 1 : 0;
            }

            Assert.AreEqual(0, blocked);

            Assert.Greater(motor.Position.x, 2.3f);
            Assert.AreEqual(rise + 0.9f + KinematicMotor.Skin, motor.Position.y, KinematicMotor.Skin);
        }

        /// <summary>What lifts the character is no climb: below a ceiling the lift stops, and the rest of the way is gone.</summary>
        [Test]
        public void Carry_UpAndAhead_BelowACeiling_GoesAllTheWayAhead([Values(0f, 2f)] float speed)
        {
            CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            CreateBox(new(0f, 1.83f + 0.5f, 0f), new(12f, 1f, 12f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, new(0f, 0.902f, 0f));

            motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed, TrackedIntent = Vector3.right, CarryDisplacements = new[] { new Vector3(0.2f, 0.2f, 0f) } }, 0.02f);

            Assert.AreEqual(0.2f + speed * 0.02f, motor.Position.x, 1e-3f, $"y {motor.Position.y:F4}");
        }

        /// <summary>Where the character does not fit below it on the step, it is in the way.</summary>
        [Test]
        public void Step_BelowALintelThatIsTooLow_Blocks([Values(0.1f, 0.25f)] float rise, [Values(-0.1f, 0f, 0.1f)] float behind, [Values(0.5f, 4f, 8f)] float speed)
        {
            CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            CreateBox(new(3f, rise * 0.5f, 0f), new(4f, rise, 12f));
            CreateBox(new(1.25f + behind, rise + 1.8f - 0.01f + 0.5f, 0f), new(0.5f, 1f, 12f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, new(0.4f, 0.9f + KinematicMotor.Skin, 0f));
            bool isBlocked = false;

            for (float x = 0.4f; x < 2.5f; x += speed * 0.02f)
            {
                isBlocked |= motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed, TrackedIntent = Vector3.right }, 0.02f).IntentBlocked;
            }

            Assert.IsTrue(isBlocked);
            Assert.Less(motor.Position.x, 1f);
        }

        /// <summary>Only a step that can be climbed may be left to the next move.</summary>
        [Test]
        public void Riser_ReachedWithTheEndOfAMove_BlocksOnlyWhenItIsTooHigh([Values(0.1f, 0.2f, 0.29f, 0.31f, 0.4f)] float rise, [Values(0.00005f, 0.0004f, 0.002f)] float left)
        {
            CreateFloor();
            CreateBox(new(1.52f, rise * 0.5f, 0f), new(2f, rise, 4f));
            Vector3 start = new(0f, 0.9f + KinematicMotor.Skin, 0f);
            KinematicMotor probe = new(PhysicsScene, 0.4f, 1.8f, start, new() { StepHeight = 0f });
            probe.Move(new MovementRequest { SelfVelocity = Vector3.right * 20f }, DeltaTime);
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, start);

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * ((probe.Position.x + left) / DeltaTime), TrackedIntent = Vector3.right }, DeltaTime);

            Assert.AreEqual(rise > 0.3f, result.IntentBlocked);
        }

        [Test, Pairwise]
        public void Riser_BelowALowLintel_ReachedWithTheEndOfAMove_DoesNotBlock([Values(0.1f, 0.18f, 0.28f)] float rise, [Values(0.01f, 0.05f, 0.15f)] float room, [Values(-0.1f, 0f, 0.1f)] float behind, [Values(0.00005f, 0.0004f, 0.002f)] float left)
        {
            CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            CreateBox(new(3f, rise * 0.5f, 0f), new(4f, rise, 12f));
            CreateBox(new(1.25f + behind, rise + 1.8f + KinematicMotor.Skin + room + 0.5f, 0f), new(0.5f, 1f, 12f));
            Vector3 start = new(0.4f, 0.9f + KinematicMotor.Skin, 0f);
            KinematicMotor probe = new(PhysicsScene, 0.4f, 1.8f, start, new() { StepHeight = 0f });
            probe.Move(new MovementRequest { SelfVelocity = Vector3.right * 20f }, 0.02f);
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, start);

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * ((probe.Position.x - start.x + left) / 0.02f), TrackedIntent = Vector3.right }, 0.02f);

            Assert.IsFalse(result.IntentBlocked);
            Assert.Greater(result.ResolvedVelocity.x, 1f);
        }

        private void MergeIntoOneMesh(List<BoxCollider> boxes)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh shape = cube.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(cube);
            CombineInstance[] parts = new CombineInstance[boxes.Count];

            for (int i = 0; i < parts.Length; i++)
            {
                parts[i].mesh = shape;
                parts[i].transform = Matrix4x4.TRS(boxes[i].transform.position, boxes[i].transform.rotation, boxes[i].size);
                Object.DestroyImmediate(boxes[i].gameObject);
            }

            Mesh mesh = new();
            mesh.CombineMeshes(parts);
            GameObject go = new("Mesh");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            Physics.SyncTransforms();
        }

        /// <summary>Less deep than the move is long: the first place to set foot on lies past it.</summary>
        [Test]
        public void NarrowStep_IsClimbed_ByAFastMove()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 20f));
            CreateBox(new(0.075f, 0.1f, 0f), new(0.15f, 0.2f, 10f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, new(-0.42f, 0.9f + KinematicMotor.Skin, 0f));

            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * 60f, TrackedIntent = Vector3.right }, 0.02f);

            Assert.IsFalse(result.IntentBlocked);
            Assert.Greater(motor.Position.x, 0.5f);
        }

        /// <summary>
        /// Along a wall that leans over the walker, or away from it, up a step. The climb leads on as beside an upright wall, and to
        /// the side only as far as the wall takes it for the height that is gained.
        /// </summary>
        [Test, Pairwise]
        public void StepBesideALeaningWall_IsClimbed(
            [Values(-29f, -10f, -5f, -1f, -0.1f, 0f, 0.1f, 0.5f, 1f, 2f, 5f, 10f, 20f, 29f)] float lean, [Values(5f, 30f, 60f, 75f)] float into, [Values(1f, 5f)] float speed, [Values(1f, -1f)] float side)
        {
            const float Wide = 0.4f;
            const float High = 1.8f;
            CreateFloor();
            CreateBox(new(6f, 0.1f, 0f), new(10f, 0.2f, 40f));
            float slant = Mathf.Tan(lean * Mathf.Deg2Rad);
            Quaternion rotation = Quaternion.Euler(-lean * side, 0f, 0f);
            CreateBox(new Vector3(0f, 0f, side * (0.45f + High * Mathf.Max(0f, slant))) + rotation * new Vector3(0f, 0f, side * 0.5f), new(40f, 8f, 1f), rotation);
            KinematicMotor motor = new(PhysicsScene, Wide, High, new(0f, High * 0.5f + KinematicMotor.Skin, 0f));
            Vector3 walk = Quaternion.Euler(0f, -into * side, 0f) * Vector3.right * speed;
            int ticks = Mathf.CeilToInt(3f / (walk.x * DeltaTime));

            for (int i = 0; i < ticks; i++)
            {
                Vector3 before = motor.Position;
                motor.Move(new MovementRequest { SelfVelocity = walk, TrackedIntent = walk.normalized }, DeltaTime);
                Vector3 moved = motor.Position - before;
                Assert.LessOrEqual(-moved.z * side, Mathf.Max(0f, moved.y * slant) + KinematicMotor.Skin, $"tick {i} at {before:F4}");
            }

            Assert.AreEqual(High * 0.5f + 0.2f + KinematicMotor.Skin, motor.Position.y, Tolerance);

            // A wall that leans over the walker holds it up on the way up the step, for some ticks.
            Assert.Greater(motor.Position.x, lean > 0f ? 2.5f : 2.9f);
        }
    }
}
