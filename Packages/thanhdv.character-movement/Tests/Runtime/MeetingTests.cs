using System;
using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>A character and a platform that are both on their way in the same tick.</summary>
    public class MeetingTests : PhysicsSceneTestBase
    {
        private const float Height = 1.8f;
        private static int ticks = 1000000;

        private MovingPlatform CreateMoving(Vector3 center, Vector3 size)
        {
            return CreateBox(center, size).gameObject.AddComponent<MovingPlatform>();
        }

        /// <summary>The platform gets to the place in this tick, and the character moves meanwhile.</summary>
        private static void Tick(MovingPlatform platform, Vector3 to, Action move)
        {
            platform.MoveTo(to, Quaternion.identity);
            MovingPlatform.BeginTick(new System.Collections.Generic.List<MovingPlatform>(), default);
            platform.Tick(++ticks);

            try
            {
                move();
            }
            finally
            {
                MovingPlatform.EndTick();
            }
        }

        private MovementSimulation CreateDash(float radius, Vector3 position, Vector3 direction, float speed)
        {
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, radius, Height, position), Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(direction, speed, GravityMode.Ignore, true));
            return simulation;
        }

        /// <summary>Clear of each other before and after the tick, but not in between.</summary>
        [Test]
        public void Dash_AcrossTheEndOfAWall_IsStopped([Values(30, 50, 60)] int rate, [Values(0.25f, 0.4f)] float radius, [Values(true, false)] bool hasFloor)
        {
            Vector3 start = new(-radius - 0.06f, 0f, 0f);
            Vector3 wallEnd = new(1f, 0.1f, radius + 0.1f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.back * (30f / rate), new(2f, 1.9f, 0.1f));

            if (hasFloor)
            {
                CreateBox(new(0f, -0.5f * Height - 0.505f, 0f), new(20f, 1f, 20f));
            }

            MovementSimulation simulation = CreateDash(radius, start, Vector3.right, 20f);
            MovementResult result = default;
            Tick(wall, wallEnd, () => result = simulation.Simulate(1f / rate));

            Assert.IsTrue(result.IntentBlocked, "blocked");
            Assert.AreEqual(0, simulation.ActivePhaseId, "dash");
            Assert.IsFalse(result.Crushed, "crushed");
            Assert.AreEqual(hasFloor, simulation.IsGrounded, "grounded");
            wall.transform.position = wallEnd;
            Physics.SyncTransforms();
            Vector3 nearest = wall.GetComponent<Collider>().ClosestPoint(simulation.Position);
            Assert.Greater(Vector3.Distance(nearest, simulation.Position), radius, "overlap");
        }

        /// <summary>The wall ends up beside the middle of the way, where the character has long been by then.</summary>
        [Test]
        public void Dash_PastAWallThatComesTooLate_IsNotStopped([Values(30, 50, 60)] int rate)
        {
            float way = 20f / rate;
            Vector3 wallEnd = new(0f, 0f, 1.5f + 0.39f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.forward * (30f / rate), new(0.1f, 4f, 3f));
            MovementSimulation simulation = CreateDash(0.4f, Vector3.left * (0.5f * way), Vector3.right, 20f);
            MovementResult result = default;
            Tick(wall, wallEnd, () => result = simulation.Simulate(1f / rate));

            Assert.IsFalse(result.IntentBlocked, "blocked");
            Assert.AreNotEqual(0, simulation.ActivePhaseId, "dash");
            TestAssert.AreEqual(Vector3.right * way, result.ActualDisplacement, "way", 1e-3f);
        }

        /// <summary>A wall closes the gap to another one, and both end at z = 0. It only crushes who is still in there.</summary>
        [TestCase(-0.005f, false)]
        [TestCase(-1f, true)]
        public void Dash_OutOfAGapThatCloses(float z, bool isCrushed)
        {
            const float DeltaTime = 1f / 30f;
            CreateBox(new(0.5f, 0f, -2f), new(1f, 4f, 4f));
            Vector3 wallEnd = new(-0.87f, 0f, -2f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.left * (10f * DeltaTime), new(0.5f, 4f, 4f));
            MovementSimulation simulation = CreateDash(0.4f, new(-0.44f, 0f, z), Vector3.forward, 20f);
            MovementResult result = default;
            Tick(wall, wallEnd, () => result = simulation.Simulate(DeltaTime));
            Assert.AreEqual(isCrushed, result.Crushed);

            if (!isCrushed)
            {
                TestAssert.AreEqual(Vector3.forward * (20f * DeltaTime), result.ActualDisplacement, "way", 1e-3f);
            }
        }

        /// <summary>What goes by behind a wall of the world is never met.</summary>
        [Test]
        public void Dash_AgainstAWallInFrontOfAPlatform_StopsAtTheWall()
        {
            CreateBox(new(0.75f, 0f, 0f), new(0.1f, 4f, 4f));
            Vector3 wallEnd = new(0.9f, 0f, 0.2f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.back * 0.6f, new(0.1f, 4f, 0.5f));
            MovementSimulation simulation = CreateDash(0.4f, Vector3.zero, Vector3.right, 40f);
            MovementResult result = default;
            Tick(wall, wallEnd, () => result = simulation.Simulate(0.02f));
            Assert.IsTrue(result.IntentBlocked, "blocked");
            Assert.IsFalse(result.Crushed, "crushed");
            TestAssert.AreEqual(Vector3.right * (0.3f - KinematicMotor.Skin), result.ActualDisplacement, "way", 1e-3f);
        }

        /// <summary>A wall of the world bends the way, so the pillar is only met where the character really goes.</summary>
        [TestCase(-0.05f, false)]
        [TestCase(0.9f, true)]
        public void SlideAlongAWall_MeetsAPillar_OnlyOnItsRealWay(float x, bool isMet)
        {
            CreateBox(new(1.05f, 0f, 0f), new(0.1f, 4f, 10f));
            Vector3 pillarEnd = new(x, 0f, 1.15f);
            MovingPlatform pillar = CreateMoving(pillarEnd + Vector3.back * 0.1f, new(0.1f, 4f, 0.1f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, Vector3.zero);
            Tick(pillar, pillarEnd, () => motor.Move(new MovementRequest { SelfVelocity = new(20f, 0f, 40f) }, 0.05f));
            Vector3 free = new(0.6f - KinematicMotor.Skin, 0f, 2f);
            Assert.AreEqual(isMet, Vector3.Distance(motor.Position, free) > 0.05f, $"{motor.Position:F3}");
        }

        /// <summary>It waits at the wall of the world for most of the tick.</summary>
        [TestCase(1.205f, 0.3f, 40f, 0.05f, false)]
        [TestCase(1.005f, 0.9f, 30f, 1f / 30f, true)]
        public void Dash_StoppedByAWall_MeetsAPillar_OnlyWhereItIsThen(float wall, float x, float speed, float deltaTime, bool isMet)
        {
            CreateBox(new(wall + 0.5f, 0f, 0f), new(1f, 4f, 0.2f));
            Vector3 pillarEnd = new(x, 0f, 0.5f * speed * deltaTime);
            MovingPlatform pillar = CreateMoving(pillarEnd + Vector3.back * (speed * deltaTime), new(0.1f, 4f, 0.1f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, Vector3.zero);
            Tick(pillar, pillarEnd, () => motor.Move(new MovementRequest { SelfVelocity = Vector3.right * 40f }, deltaTime));
            Vector3 free = new(wall - 0.4f - KinematicMotor.Skin, 0f, 0f);
            Assert.AreEqual(isMet, Vector3.Distance(motor.Position, free) > 0.02f, $"{motor.Position:F3}");
        }

        /// <summary>The ground ends during the tick. That makes nothing of a wall that comes too late.</summary>
        [Test]
        public void Dash_OffALedge_PastAWallThatComesTooLate_IsNotStopped([Values(false, true)] bool hasBank)
        {
            const float DeltaTime = 1f / 30f;
            CreateBox(new(-5.2f, -0.5f * Height - 0.505f, 0f), new(10f, 1f, 10f));

            if (hasBank)
            {
                CreateBox(new(0.42f, -1.45f, 0f), new(2f, 0.2f, 2f), Quaternion.Euler(0f, 0f, 60f));
            }

            Vector3 wallEnd = new(0f, 0f, 1.89f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.forward, new(0.1f, 4f, 3f));
            MovementSimulation simulation = CreateDash(0.4f, Vector3.left * (10f * DeltaTime), Vector3.right, 20f);
            MovementResult result = default;
            Tick(wall, wallEnd, () => result = simulation.Simulate(DeltaTime));
            Assert.IsFalse(result.IntentBlocked, "blocked");
            TestAssert.AreEqual(Vector3.right * (20f * DeltaTime), result.ActualDisplacement, "way", 1e-3f);
        }

        /// <summary>In the air there are no steps, so something low is in the way like anything else.</summary>
        [Test]
        public void Dash_InTheAir_AcrossTheEndOfSomethingLow_IsStopped([Values(30, 60)] int rate)
        {
            Vector3 barrierEnd = new(1f, -0.5f * Height + 0.125f, 0.5f);
            MovingPlatform barrier = CreateMoving(barrierEnd + Vector3.back * (30f / rate), new(2f, 0.25f, 0.1f));
            MovementSimulation simulation = CreateDash(0.4f, new(-0.46f, 0f, 0f), Vector3.right, 20f);
            MovementResult result = default;
            Tick(barrier, barrierEnd, () => result = simulation.Simulate(1f / rate));
            Assert.IsTrue(result.IntentBlocked, "blocked");
        }

        /// <summary>It stays right behind the wall, however fast it wants to go.</summary>
        [Test]
        public void Walk_BehindASlowerWall_KeepsPace([Values(30, 60)] int rate, [Values(6f, 10f)] float speed, [Values(0f, 0.05f)] float gap)
        {
            const float WallSpeed = 4f;
            CreateBox(new(0f, -0.5f * Height - 0.505f, 0f), new(40f, 1f, 20f));
            Vector3 place = new(0.4f + KinematicMotor.Skin + gap + 0.5f, 0f, 0f);
            MovingPlatform wall = CreateMoving(place, new(1f, 4f, 2f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, Vector3.zero);
            MovementResult result = default;

            for (int i = 1; i <= 20; i++)
            {
                Vector3 to = place + Vector3.right * (WallSpeed * i / rate);
                Tick(wall, to, () => result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed }, 1f / rate));
                wall.transform.position = to;
                Physics.SyncTransforms();

                if (i > 2)
                {
                    Assert.AreEqual(to.x - 0.5f - 0.4f - KinematicMotor.Skin, motor.Position.x, 2e-3f, $"tick {i}");
                    Assert.AreEqual(WallSpeed, result.ResolvedVelocity.x, 0.1f, $"velocity in tick {i}");
                }
            }
        }

        /// <summary>The last tick of a phase may be a short one. What is left behind the wall is the same.</summary>
        [Test]
        public void Phase_ThatEndsBehindASlowerWall_KeepsPace([Values(0.01f, 0.02f)] float duration)
        {
            const float DeltaTime = 0.02f;
            Vector3 place = new(0.4f + KinematicMotor.Skin + 0.05f + 0.5f, 0f, 0f);
            MovingPlatform wall = CreateMoving(place, new(1f, 4f, 2f));
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, 0.4f, Height, Vector3.zero), Vector3.zero);
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, duration, float.PositiveInfinity));

            Tick(wall, place + Vector3.right * (4f * DeltaTime), () => simulation.Simulate(DeltaTime));

            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
            Assert.AreEqual(4f, simulation.SelfVelocity.x, 0.1f);
        }

        /// <summary>What moves behind a rider does not change how it gets around a corner of the world.</summary>
        [Test]
        public void Rider_WalksPastACorner_WithSomethingMovingBehindIt([Values(false, true)] bool isMoving)
        {
            BoxCollider deck = CreateBox(new(0.4f, -0.25f, 0f), new(4f, 0.5f, 6f));
            CreateBox(new(0.7f, 1.5f, -0.375f), new(0.1f, 3f, 1.25f));
            Vector3 pillarEnd = new(0.4f, 1.5f, -1.2f);
            MovingPlatform pillar = CreateMoving(pillarEnd + (isMoving ? Vector3.left * 0.01f : Vector3.zero), new(0.1f, 3f, 0.1f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, new(0f, 0.905f, 0f));
            MovementRequest request = new() { Carrier = deck, CarryDisplacements = new[] { Vector3.right * 0.4f }, SelfVelocity = Vector3.forward * 20f };
            Tick(pillar, pillarEnd, () => motor.Move(request, 0.05f));
            Assert.AreEqual(0.4f, motor.Position.x, 5e-3f);
        }

        /// <summary>The character goes over the edge first and down only at the end, so its head is still up when the beam comes.</summary>
        [Test]
        public void Dash_DownAStep_BelowABeamThatComesBy_IsStopped()
        {
            CreateBox(new(-4.9f, -1.405f, 0f), new(10f, 1f, 10f));
            CreateBox(new(5.1f, -1.655f, 0f), new(10f, 1f, 10f));
            Vector3 beamEnd = new(0.5f, 0.95f, 0.8f);
            MovingPlatform beam = CreateMoving(beamEnd + Vector3.back * 1.6f, new(0.1f, 0.2f, 0.1f));
            MovementSimulation simulation = CreateDash(0.4f, Vector3.zero, Vector3.right, 20f);
            MovementResult result = default;
            Tick(beam, beamEnd, () => result = simulation.Simulate(0.05f));
            Assert.IsTrue(result.IntentBlocked, "blocked");
        }

        /// <summary>The wall comes too late, but the same platform has a deck to come down on.</summary>
        [TestCase(0.145f)]
        [TestCase(0.005f)]
        public void Dash_OffALedge_OntoTheDeckOfAWallThatComesTooLate_IsNotStopped(float drop)
        {
            CreateBox(new(-5.35f, -1.405f, 0f), new(10f, 1f, 10f));
            Vector3 wallEnd = new(0f, 0f, 1.75f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.forward, new(0.1f, 4f, 3f));
            BoxCollider deck = CreateBox(new(0.5f, -1.005f - drop, 1f), new(0.4f, 0.2f, 0.32f));
            deck.transform.SetParent(wall.transform);
            MovementSimulation simulation = CreateDash(0.4f, Vector3.left * 0.5f, Vector3.right, 20f);
            MovementResult result = default;
            Tick(wall, wallEnd, () => result = simulation.Simulate(0.05f));
            Assert.IsFalse(result.IntentBlocked, "blocked");
            Assert.AreSame(deck, result.Support);
            TestAssert.AreEqual(new Vector3(0.5f, -drop, 0f), simulation.Position, "place", 1e-3f);
        }

        /// <summary>What has not touched the character must not keep it from stepping back for another one.</summary>
        [TestCase(-0.1f, 0.99f, false)]
        [TestCase(-0.1f, 0.4f, true)]
        public void HasLostPlace_WhenAPlatformHasComeThroughIt(float x, float z, bool isLost)
        {
            Vector3 pillarEnd = new(x, 0f, z);
            MovingPlatform pillar = CreateMoving(pillarEnd + Vector3.forward * 0.3f, new(0.1f, 3f, 0.1f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, Vector3.zero);
            Tick(pillar, pillarEnd, () => motor.Move(new MovementRequest { SelfVelocity = Vector3.right * 40f }, 0.02f));
            Assert.AreEqual(isLost, motor.HasLostPlace);
        }

        /// <summary>The floor is below the character only for a part of the tick.</summary>
        [TestCase(12f, -4f, 0.945f, 0.17f, -0.09f, 0.24f, 0.02f)]
        [TestCase(30f, -8f, 1.1f, 1.4f, 0.1f, 0.3f, 0.05f)]
        public void Fall_OntoAFloorThatComesBy_IsStopped(float speed, float fall, float height, float from, float to, float width, float deltaTime)
        {
            MovingPlatform floor = CreateMoving(new(from, -0.1f, 0f), new(width, 0.2f, 1f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, new(0f, height, 0f));
            MovementResult result = default;
            Tick(floor, new(to, -0.1f, 0f), () => result = motor.Move(new MovementRequest { SelfVelocity = new(speed, fall, 0f) }, deltaTime));
            Assert.AreEqual(0.5f * Height + KinematicMotor.Skin, motor.Position.y, 1e-3f);
            Assert.AreEqual(speed * deltaTime, motor.Position.x, 1e-3f);
            Assert.AreEqual(0f, result.ResolvedVelocity.y, 1e-3f);
        }

        [Test]
        public void DashDown_OntoASlidingFloor_Ends([Values(30, 60)] int rate)
        {
            MovingPlatform floor = CreateMoving(new(0f, -0.1f, 0f), new(2f, 0.2f, 2f));
            MovementSimulation simulation = CreateDash(0.4f, Vector3.up * 0.965f, Vector3.down, 5f);
            MovementResult result = default;
            Tick(floor, new(2f / rate, -0.1f, 0f), () => result = simulation.Simulate(1f / rate));
            Assert.IsTrue(result.IntentBlocked, "blocked");
            Assert.AreEqual(0, simulation.ActivePhaseId, "dash");
            Assert.IsTrue(simulation.IsGrounded, "grounded");
        }

        /// <summary>The dash does not write the fall, so that must not come back in the next tick.</summary>
        [Test]
        public void Fall_DuringADash_OntoAFloorThatComesBy_StaysStopped([Values(50, 60)] int rate)
        {
            MovingPlatform floor = CreateMoving(new(0.325f, -0.1f, 0f), new(0.24f, 0.2f, 1f));
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, 0.4f, Height, Vector3.up * 0.945f), Vector3.zero);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 12f, GravityMode.Ignore, false));
            simulation.AddImpulse(Vector3.down * 4f);
            Tick(floor, new(0.325f - 26f / rate, -0.1f, 0f), () => simulation.Simulate(1f / rate));
            simulation.Simulate(1f / rate);
            Assert.AreEqual(0.5f * Height + KinematicMotor.Skin, simulation.Position.y, 1e-3f);
        }

        /// <summary>The surface goes down below the character, though the ramp does not.</summary>
        [Test]
        public void Fall_OntoARampThatGoesAway_LandsOnIt([Values(50, 60)] int rate)
        {
            BoxCollider box = CreateBox(Vector3.zero, new(4f, 0.2f, 2f), Quaternion.Euler(0f, 0f, -35f));
            MovingPlatform ramp = box.gameObject.AddComponent<MovingPlatform>();
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, Vector3.up * (1.1165f + 1f / rate));
            MovementResult result = default;
            ramp.MoveTo(Vector3.left * (5f / rate), box.transform.rotation);
            MovingPlatform.BeginTick(new System.Collections.Generic.List<MovingPlatform>(), default);
            ramp.Tick(++ticks);
            result = motor.Move(new MovementRequest { SelfVelocity = Vector3.down * 6f }, 1f / rate);
            MovingPlatform.EndTick();
            Assert.AreSame(box, result.Support);
        }

        [Test]
        public void Rise_RightAboveASlidingFloor_IsNotHeldBack()
        {
            MovingPlatform floor = CreateMoving(new(0f, -0.1f, 0f), new(2f, 0.2f, 2f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, Vector3.up * 0.907f);
            Tick(floor, new(0.04f, -0.1f, 0f), () => motor.Move(new MovementRequest { SelfVelocity = Vector3.up * 0.3f }, 0.02f));
            Assert.AreEqual(0.913f, motor.Position.y, 1e-4f);
        }

        /// <summary>
        /// Something small rises so fast through the way of a dash in the air that the two are apart at the start and at the end of the
        /// tick. Between, its top meets the round bottom. One millimetre aside it is missed.
        /// </summary>
        [Test]
        public void Dash_InTheAir_OverSomethingThatRisesThroughIt_IsMet([Values(30, 60)] int rate, [Values] bool isAside)
        {
            float deltaTime = 1f / rate;
            float z = isAside ? 0.5f + 0.4f + 1e-3f : 0f;
            MovingPlatform post = CreateMoving(new(0f, -1.2f, z), new(0.1f, 0.2f, 1f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, new(-0.5f, 0f, 0f));
            MovementResult result = default;
            Tick(post, new(0f, -0.4f, z), () => result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right / deltaTime }, deltaTime));
            Vector3 spine = Vector3.up * (0.5f * Height - 0.4f);
            bool isIn = PhysicsScene.OverlapCapsule(motor.Position - spine, motor.Position + spine, 0.4f - 1e-4f, new Collider[1]) > 0;
            TestContext.WriteLine($"at {motor.Position:F4}, crushed {result.Crushed}");
            Assert.IsFalse(isIn, "inside it at the end");
            Assert.IsFalse(result.Crushed);

            if (isAside)
            {
                TestAssert.AreEqual(new(0.5f, 0f, 0f), motor.Position, "missed", 1e-5f);
            }
            else
            {
                Assert.Greater(motor.Position.y, 0.01f, "lifted");
            }
        }

        /// <summary>
        /// The same while the character rises, but a ceiling has taken that from it before: as seen from the lift, it falls then.
        /// </summary>
        [Test]
        public void Dash_InTheAir_UpBelowACeiling_OverSomethingThatRisesThroughIt_IsMet([Values(30, 60)] int rate)
        {
            float deltaTime = 1f / rate;
            CreateBox(new(-1.25f, 1.45f, 0f), new(2f, 1f, 4f));
            MovingPlatform lift = CreateMoving(new(0.2f, -1.09f, 0f), new(0.3f, 0.2f, 2f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, new(-0.5f, 0f, 0f));
            MovementResult result = default;
            Tick(lift, new(0.2f, -0.89f, 0f), () => result = motor.Move(new MovementRequest { SelfVelocity = new Vector3(1f, 0.4f, 0f) / deltaTime }, deltaTime));
            Vector3 spine = Vector3.up * (0.5f * Height - 0.4f);
            bool isIn = PhysicsScene.OverlapCapsule(motor.Position - spine, motor.Position + spine, 0.4f - 1e-4f, new Collider[1]) > 0;
            TestContext.WriteLine($"at {motor.Position:F4}, crushed {result.Crushed}");
            Assert.IsFalse(isIn, "inside it at the end");
            Assert.IsFalse(result.Crushed);
            Assert.Greater(motor.Position.y, 0.06f, "lifted");
        }

        /// <summary>A wall closes the gap to another one behind a rider, that only gets away because it walks meanwhile.</summary>
        [Test]
        public void Rider_WalksOutOfAGapThatCloses([Values(0f, 0.05f, 0.1f, 0.2f)] float walk, [Values] bool isRider)
        {
            BoxCollider deck = CreateBox(new(0f, -0.5f, 0f), new(60f, 1f, 60f));
            CreateBox(new(0.905f, 1.5f, 0f), new(1f, 3f, 20f));
            Vector3 wallEnd = new(-0.88f, 1.5f, -5f);
            MovingPlatform wall = CreateMoving(wallEnd + Vector3.left * 0.05f, new(1f, 3f, 10f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, new(0f, 0.5f * Height + KinematicMotor.Skin, 0.02f));
            MovementRequest request = new() { SelfVelocity = Vector3.forward * (walk / 0.02f), TrackedIntent = Vector3.forward };

            if (isRider)
            {
                request.Carrier = deck;
                request.CarryDisplacements = new[] { Vector3.zero };
            }

            MovementResult result = default;
            Tick(wall, wallEnd, () => result = motor.Move(request, 0.02f));
            Assert.AreEqual(walk == 0f, result.Crushed);
            Assert.GreaterOrEqual(motor.Position.z, 0.02f + walk - 1e-3f);
        }

        /// <summary>Walls that come from several sides: center, width, yaw and velocity of each.</summary>
        private static readonly (Vector3 Walk, (Vector3 Center, float Width, float Yaw, Vector3 Velocity)[] Walls)[] Closing =
        {
            (new(1.08f, 0f, 1.47f), new[]
            {
                (new Vector3(-0.148f, 1.5f, 0.841f), 1.513f, 21.6f, new Vector3(-1.37f, 0f, -8.41f)),
                (new Vector3(-0.215f, 1.5f, -0.58f), 2.423f, 231.3f, new Vector3(7.63f, 0f, 5.25f)),
            }),
            (new(0.184f, 0f, -0.141f), new[]
            {
                (new Vector3(0.644f, 1.5f, 0.072f), 1.684f, 84.5f, new Vector3(-8.62f, 0f, -0.47f)),
                (new Vector3(-0.687f, 1.5f, -0.268f), 0.688f, 246f, new Vector3(3.56f, 0f, 1.69f)),
            }),
            (new(4.703f, 0f, 3.616f), new[]
            {
                (new Vector3(0.647f, 1.5f, -0.272f), 1.263f, 144.6f, new Vector3(-2.11f, 0f, 7.64f)),
                (new Vector3(-0.12f, 1.5f, -0.685f), 2.52f, 166.8f, new Vector3(-2f, 0f, 4.96f)),
                (new Vector3(0.406f, 1.5f, 0.558f), 1.235f, 10.2f, new Vector3(1.06f, 0f, -8.4f)),
            }),

            // Nearly parallel. They squeeze it along as far as the shorter one goes.
            (new(2.572f, 0f, -3.494f), new[]
            {
                (new Vector3(-0.713f, 1.5f, 0.22f), 1.435f, 287.6f, new Vector3(7.73f, 0f, -1.27f)),
                (new Vector3(0.558f, 1.5f, -0.345f), 0.785f, 101.5f, new Vector3(-9.14f, 0f, 0.24f)),
            }),
            (new(0.148f, 0f, 0.014f), new[]
            {
                (new Vector3(0.604f, 1.5f, 0.007f), 0.765f, 110.8f, new Vector3(-5.43f, 0f, 1.78f)),
                (new Vector3(-0.445f, 1.5f, 0.443f), 2.714f, 317.7f, new Vector3(2.67f, 0f, -6.21f)),
                (new Vector3(-0.35f, 1.5f, 0.868f), 2.511f, 299.4f, new Vector3(8.18f, 0f, -3.94f)),
            }),
        };

        /// <summary>One long tick leads to where many short ones do, although the walls push one after the other, and past each other.</summary>
        [Test]
        public void Walls_FromSeveralSides_LeadWhereShortTicksDo([Values(0, 1, 2, 3, 4)] int index)
        {
            Vector3 fine = Close(32, out bool isCrushedInSteps);
            Vector3 coarse = Close(1, out bool isCrushed);
            TestContext.WriteLine($"at {coarse:F4}, in short ticks {fine:F4}");
            Assert.IsFalse(isCrushedInSteps || isCrushed);
            Assert.Less((coarse - fine).magnitude, 0.04f);

            Vector3 Close(int steps, out bool isCaught)
            {
                const float Duration = 1f / 30f;
                (Vector3 walk, var closing) = Closing[index];
                Vector3 origin = Vector3.right * (steps == 1 ? 0f : 100f);
                KinematicMotor motor = new(PhysicsScene, 0.4f, Height, origin + Vector3.up * (0.5f * Height + KinematicMotor.Skin));
                CreateBox(origin + Vector3.down * 0.5f, new(60f, 1f, 60f));
                MovingPlatform[] walls = new MovingPlatform[closing.Length];
                isCaught = false;

                for (int i = 0; i < walls.Length; i++)
                {
                    walls[i] = CreateMoving(origin + closing[i].Center, new(closing[i].Width, 3f, 0.2f));
                    walls[i].transform.rotation = Quaternion.Euler(0f, closing[i].Yaw, 0f);
                }

                Physics.SyncTransforms();

                for (int step = 1; step <= steps; step++)
                {
                    for (int i = 0; i < walls.Length; i++)
                    {
                        walls[i].MoveTo(origin + closing[i].Center + closing[i].Velocity * (Duration * step / steps), walls[i].transform.rotation);
                    }

                    MovingPlatform.BeginTick(new System.Collections.Generic.List<MovingPlatform>(), default);
                    ticks++;

                    foreach (MovingPlatform wall in walls)
                    {
                        wall.Tick(ticks);
                    }

                    try
                    {
                        isCaught |= motor.Move(new MovementRequest { SelfVelocity = walk, TrackedIntent = walk.normalized }, Duration / steps).Crushed;
                    }
                    finally
                    {
                        MovingPlatform.EndTick();
                    }

                    for (int i = 0; i < walls.Length; i++)
                    {
                        walls[i].transform.position = origin + closing[i].Center + closing[i].Velocity * (Duration * step / steps);
                    }

                    Physics.SyncTransforms();
                }

                return motor.Position - origin;
            }
        }

        /// <summary>Two walls close on the character from both sides, narrower at one end. It is squeezed out as far as they need.</summary>
        [Test, Pairwise]
        public void TwoWalls_SqueezeTheCharacterOut([Values(8f, 15f, 30f, 60f, 90f)] float between, [Values(-1f, 1f)] float side,
            [Values(0.05f, 0.1f, 0.2f)] float push)
        {
            const float Slower = 0.05f;
            const float Gap = 0.01f;
            Vector3 start = new(0f, 0.5f * Height + KinematicMotor.Skin, 0f);
            KinematicMotor motor = new(PhysicsScene, 0.4f, Height, start);
            CreateBox(new(0f, -0.5f, 0f), new(60f, 1f, 60f));
            MovingPlatform[] walls = new MovingPlatform[2];

            for (int i = 0; i < 2; i++)
            {
                float turn = side * (i == 0 ? 1f : -1f);
                Quaternion rotation = Quaternion.Euler(0f, 0.5f * turn * between, 0f);
                Vector3 outward = rotation * (Vector3.right * turn);
                walls[i] = CreateMoving(start + outward * (0.9f + KinematicMotor.Skin + Gap), new(1f, 3f, 20f));
                walls[i].transform.rotation = rotation;
                walls[i].MoveTo(walls[i].transform.position - outward * (i == 0 ? push : Slower), rotation);
            }

            Physics.SyncTransforms();
            MovementResult result = default;
            MovingPlatform.BeginTick(new System.Collections.Generic.List<MovingPlatform>(), default);
            ticks++;
            walls[0].Tick(ticks);
            walls[1].Tick(ticks);

            try
            {
                result = motor.Move(new MovementRequest(), 0.02f);
            }
            finally
            {
                MovingPlatform.EndTick();
            }

            // Clear of both of them, right where they meet.
            float half = 0.5f * between * Mathf.Deg2Rad;
            Vector3 end = new(-side * 0.5f * (push - Slower) / Mathf.Cos(half), 0f, 0.5f * (push + Slower - 2f * Gap) / Mathf.Sin(half));
            Vector3 moved = motor.Position - start;
            TestContext.WriteLine($"at {moved:F4}, needed {end:F4}");
            Assert.IsFalse(result.Crushed);
            Assert.Less((moved - end).magnitude, KinematicMotor.Skin + 0.02f * end.magnitude);
        }
    }
}
