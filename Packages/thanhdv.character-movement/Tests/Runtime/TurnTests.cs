using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools.Constraints;
using Random = System.Random;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Another up at run time. The capsule is 1.8 m high and 0.4 m wide to each side.</summary>
    public class TurnTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float Half = Height * 0.5f - Radius;
        private const float AtOnce = 1e6f;
        private static readonly Vector3 Standing = new(0f, Height * 0.5f + KinematicMotor.Skin, 0f);
        private readonly Collider[] hits = new Collider[16];

        private delegate Vector3 Wish(MovementSimulation simulation, Vector3 normal, int tick);

        private MovementSimulation Create(Vector3 center, Vector3? up = null, Vector3? gravity = null)
        {
            return new MovementSimulation(new KinematicMotor(PhysicsScene, Radius, Height, center, new() { Up = up ?? Vector3.up }), gravity ?? Vector3.down * 20f);
        }

        /// <summary>A direction that leans from up towards -x.</summary>
        private static Vector3 Lean(float degrees) => Quaternion.Euler(0f, 0f, degrees) * Vector3.up;

        private float GetDepth(Vector3 center, Vector3 up)
        {
            float low = 0f;

            for (float depth = 0.1f; depth > 1e-4f; depth *= 0.5f)
            {
                low += PhysicsScene.OverlapCapsule(center - up * Half, center + up * Half, Radius - low - depth, hits, ~0, QueryTriggerInteraction.Ignore) > 0 ? depth : 0f;
            }

            return low;
        }

        /// <summary>A surface along z, through points from left to right.</summary>
        private void CreateStrip(List<Vector2> line)
        {
            List<Vector3> vertices = new();
            List<int> triangles = new();

            foreach (Vector2 point in line)
            {
                vertices.Add(new(point.x, point.y, -5f));
                vertices.Add(new(point.x, point.y, 5f));
                int k = vertices.Count - 4;

                if (k >= 0)
                {
                    triangles.AddRange(new[] { k, k + 1, k + 2, k + 2, k + 1, k + 3 });
                }
            }

            GameObject go = new("Strip");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.AddComponent<MeshCollider>().sharedMesh = new Mesh { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
            Physics.SyncTransforms();
        }

        private void CreateBall(float radius)
        {
            GameObject go = new("Ball");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = Vector3.down * radius;
            go.AddComponent<SphereCollider>().radius = radius;
            Physics.SyncTransforms();
        }

        /// <summary>Walks to the right as seen with the head up, and turns as fast as that towards what the game wants.</summary>
        private void Walk(MovementSimulation simulation, float speed, float degreesPerSecond, Wish wish, bool pullsAlongWish, Func<bool> isThere, int ticks)
        {
            Vector3 normal = simulation.Up;

            for (int i = 0; i < ticks; i++)
            {
                Vector3 want = wish(simulation, normal, i);
                float angle = Vector3.Angle(simulation.Up, want);
                Vector3 axis = angle > 179.9f ? Vector3.forward : Vector3.Cross(simulation.Up, want).normalized;
                float step = degreesPerSecond * 0.02f;
                TurnResult turn = simulation.Turn(angle <= step ? want : Quaternion.AngleAxis(step, axis) * simulation.Up);
                Assert.AreNotEqual(TurnResult.Blocked, turn, $"tick {i}, at {simulation.Position} with {simulation.Up}");
                Assert.Less(GetDepth(simulation.Position, simulation.Up), 5e-4f, "depth after the turn");

                simulation.Gravity = (pullsAlongWish ? -want : -simulation.Up) * 20f;
                MovementResult result = simulation.Simulate(0.02f, new() { Move = Vector3.Cross(simulation.Up, Vector3.forward), Speed = speed });
                normal = result.Support != null ? result.SupportNormal : simulation.Up;
                Assert.Less(GetDepth(simulation.Position, simulation.Up), 5e-4f, "depth");

                if (isThere())
                {
                    return;
                }
            }

            Assert.Fail($"Not there: at {simulation.Position} with {simulation.Up}");
        }

        [Test]
        public void FromTheFloor_AlongACurve_OntoTheWall([Values(1.5f, 3f, 6f)] float radius, [Values(90f, 180f, 360f, AtOnce)] float turnSpeed)
        {
            List<Vector2> line = new() { new(-6f, 0f) };

            for (int angle = 0; angle <= 90; angle += 3)
            {
                line.Add(new(Mathf.Sin(angle * Mathf.Deg2Rad) * radius, radius - Mathf.Cos(angle * Mathf.Deg2Rad) * radius));
            }

            line.Add(new(radius, radius + 8f));
            CreateStrip(line);
            MovementSimulation simulation = Create(Standing + Vector3.left * 2f);
            Walk(simulation, 4f, turnSpeed, (_, normal, _) => normal, false, () => simulation.Position.y > radius + 1.5f && Vector3.Angle(simulation.Up, Vector3.left) < 1f, 400);
        }

        [Test]
        public void FromTheFloor_OntoARamp([Values(20f, 30f, 45f)] float slope, [Values(90f, 180f, 360f, AtOnce)] float turnSpeed)
        {
            CreateBox(new(-10f, -1f, 0f), new(20f, 2f, 10f));
            Quaternion ramp = Quaternion.Euler(0f, 0f, slope);
            CreateBox(ramp * new Vector3(6f, -1f, 0f), new(12f, 2f, 10f), ramp);
            MovementSimulation simulation = Create(Standing + Vector3.left * 2f);
            Walk(simulation, 4f, turnSpeed, (_, normal, _) => normal, false, () => simulation.Position.x > 3f && Vector3.Angle(simulation.Up, Lean(slope)) < 1f, 150);
            Assert.IsTrue(simulation.IsGrounded);
            Assert.Greater(simulation.SelfVelocity.magnitude, 3.9f, "keeps its speed");
        }

        /// <summary>The feet stay where they are.</summary>
        [Test]
        public void StandingOnARamp_TurnsAboutTheFeet([Values(20f, 30f, 45f)] float slope, [Values(90f, 180f, 360f, AtOnce)] float turnSpeed)
        {
            Quaternion ramp = Quaternion.Euler(0f, 0f, slope);
            CreateBox(ramp * Vector3.down, new(12f, 2f, 10f), ramp);
            Vector3 feet = Lean(slope) * (Radius + KinematicMotor.Skin);
            MovementSimulation simulation = Create(feet + Vector3.up * Half);
            Walk(simulation, 0f, turnSpeed, (_, _, tick) => tick < 5 ? Vector3.up : Lean(slope), false, () => Vector3.Angle(simulation.Up, Lean(slope)) < 0.1f, 150);
            TestAssert.AreEqual(feet, simulation.Position - simulation.Up * Half, "feet", 1e-3f);
        }

        [Test]
        public void AgainstAWall_OntoThat([Values(90f, 180f, 360f, AtOnce)] float turnSpeed)
        {
            CreateBox(new(-10f, -1f, 0f), new(22f, 2f, 10f));
            CreateBox(new(2f, 5f, 0f), new(2f, 14f, 10f));
            MovementSimulation simulation = Create(Standing + Vector3.left * 2f);
            Walk(simulation, 4f, turnSpeed, (_, _, tick) => tick < 60 ? Vector3.up : Vector3.left, true,
                () => simulation.Position.y > 2f && simulation.IsGrounded && Vector3.Angle(simulation.Up, Vector3.left) < 1f, 250);
        }

        [Test]
        public void FromTheFloor_ToTheCeiling([Values(2.2f, 4f)] float room, [Values(90f, 180f, 360f, AtOnce)] float turnSpeed)
        {
            CreateBox(Vector3.down, new(20f, 2f, 10f));
            CreateBox(new(0f, room + 1f, 0f), new(20f, 2f, 10f));
            MovementSimulation simulation = Create(Standing);
            Walk(simulation, 0f, turnSpeed, (_, _, tick) => tick < 5 ? Vector3.up : Vector3.down, true,
                () => simulation.IsGrounded && Vector3.Angle(simulation.Up, Vector3.down) < 1f, 250);
        }

        [Test]
        public void RoundABall([Values(2f, 6f)] float radius, [Values(30, 50, 120)] int rate)
        {
            CreateBall(radius);
            Vector3 middle = Vector3.down * radius;
            MovementSimulation simulation = Create(Standing);
            float deltaTime = 1f / rate;
            float walked = 0f;

            for (int i = 0; i < rate * 30 && walked < 360f; i++)
            {
                Vector3 feet = simulation.Position - simulation.Up * (Height * 0.5f);
                Vector3 before = simulation.Position - middle;
                Assert.AreNotEqual(TurnResult.Blocked, simulation.Turn(feet - middle), $"tick {i}");
                simulation.Gravity = simulation.Up * -20f;
                simulation.Simulate(deltaTime, new() { Move = Vector3.Cross(simulation.Up, Vector3.forward), Speed = 4f });
                walked += Vector3.Angle(before, simulation.Position - middle);
                Assert.IsTrue(i < 2 || simulation.IsGrounded, $"grounded in tick {i}");
                Assert.Less(GetDepth(simulation.Position, simulation.Up), 5e-4f, "depth");
                Assert.AreEqual(0f, simulation.Position.z, 1e-3f, "aside");

                if (i * deltaTime > 1f)
                {
                    Assert.AreEqual(4f, simulation.SelfVelocity.magnitude, 0.05f, $"speed in tick {i}");
                }
            }

            Assert.GreaterOrEqual(walked, 360f);
        }

        /// <summary>The direction turns along, by itself or by the game. A push to the side goes round the ball as well.</summary>
        [Test, Pairwise]
        public void DashRoundABall_StaysOnIt([Values(2f, 6f)] float radius, [Values(30, 50, 120)] int rate, [Values] GravityMode mode,
            [Values("by itself", "with a push", "by the game")] string how)
        {
            CreateBall(radius);
            MovementSimulation simulation = Create(Standing);
            float deltaTime = 1f / rate;
            simulation.Simulate(deltaTime);
            int id = simulation.BeginPhase(new VelocityPhase(Vector3.right, 18f, 0.2f, 4f, mode, turnsWithUp: how != "by the game"));
            simulation.AddImpulse(how == "with a push" ? Vector3.forward * 4f : Vector3.zero);
            float highest = 0f;
            float walked = 0f;
            int ticks = 0;
            Vector3 heading = Vector3.right;

            for (; simulation.ActivePhaseId != 0 && ticks < 100; ticks++)
            {
                Vector3 before = simulation.Position + Vector3.up * radius;
                simulation.Turn(before);
                simulation.Gravity = simulation.Up * -20f;

                if (how == "by the game")
                {
                    simulation.UpdatePhase(id, Vector3.Cross(simulation.Up, Vector3.forward), 18f);
                }

                heading = Vector3.ProjectOnPlane(simulation.ActivePhase.Direction, simulation.Up).normalized;

                simulation.Simulate(deltaTime);
                Vector3 after = simulation.Position + Vector3.up * radius;
                walked += Vector3.Angle(before, after) * Mathf.Deg2Rad * (radius + Radius);
                highest = Mathf.Max(highest, (after - simulation.Up * Half).magnitude - Radius - KinematicMotor.Skin - radius);
                Assert.IsTrue(simulation.IsGrounded, $"grounded in tick {ticks}");
            }

            Assert.AreEqual(PhaseEndReason.Elapsed, simulation.LastPhaseEnd.Reason);
            Assert.AreEqual(Mathf.RoundToInt(0.2f * rate), ticks);
            Assert.Less(highest * 1000f, radius > 5f ? rate == 30 ? 3f : rate == 50 ? 1f : 0.5f : rate == 30 ? 25f : rate == 50 ? 10f : 2f, "mm above the ball");
            Assert.Greater(walked, how == "with a push" ? 3.6f : 3.5f, "how far the lower end has got");

            // The exit speed counts along the ground, as for walking. Its up is a tick behind the ball, so that ground is tilted a little.
            // The push to the side is no part of the phase, and is left as it is.
            Vector3 own = Vector3.Project(simulation.SelfVelocity, heading);
            Vector3 side = simulation.SelfVelocity - own;
            Vector3 normal = simulation.SupportNormal;
            Vector3 alongGround = own - simulation.Up * (Vector3.Dot(own, normal) / Vector3.Dot(simulation.Up, normal));
            Assert.AreEqual(how == "with a push" ? 4f : 0f, side.magnitude, 0.05f, "left to the side");
            Assert.GreaterOrEqual(Vector3.Dot(side, Vector3.forward), how == "with a push" ? 3.8f : -0.05f, "the way it was pushed");
            Assert.AreEqual(4f, Mathf.Sign(Vector3.Dot(own, heading)) * alongGround.magnitude, 0.05f, "left of the phase");
        }

        /// <summary>It goes where it was sent, unless it is told to follow the ground.</summary>
        [Test]
        public void Dash_TurnsWithUp_OnlyOnTheGroundAndWhenAskedTo([Values] bool turnsWithUp, [Values] bool isGrounded, [Values] bool isDriving, [Values] bool isBlocked)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));

            if (isBlocked)
            {
                CreateBox(new(-0.95f, 10f, 0f), new(1f, 40f, 20f));
                CreateBox(new(0.95f, 10f, 0f), new(1f, 40f, 20f));
            }

            MovementSimulation simulation = Create(Standing + (isGrounded ? Vector3.zero : Vector3.up * 10.02f), gravity: Vector3.zero);
            simulation.Simulate(0.02f);
            Assert.AreEqual(isGrounded, simulation.IsGrounded, "setup");
            simulation.BeginPhase(new VelocityPhase(Vector3.right, 1f, 1f, 0f, turnsWithUp: turnsWithUp));

            if (isDriving)
            {
                simulation.Simulate(0.02f);
            }

            Assert.AreEqual(isBlocked ? TurnResult.Blocked : TurnResult.Turned, simulation.Turn(Lean(-30f)));

            Vector3 expected = turnsWithUp && isGrounded && !isBlocked ? Quaternion.Euler(0f, 0f, -30f) * Vector3.right : Vector3.right;
            TestAssert.AreEqual(expected, simulation.ActivePhase.Direction, "direction");
            Assert.AreEqual(1f, simulation.ActivePhase.Speed);
        }

        /// <summary>Up changes in every tick there, and that must not cost the late jump.</summary>
        [Test]
        public void JumpsLate_OffTheEdgeOfTheOldGround_OnlyIfItCouldStillStandThere([Values(1f, 40f, 90f)] float turn)
        {
            CreateBox(new(-5f, -1f, 0f), new(10f, 2f, 10f));
            MovementSimulation simulation = Create(Standing + Vector3.left);
            MovementInput input = new() { Move = Vector3.right, Speed = 4f };

            for (int i = 0; i < 100 && (i < 5 || simulation.IsGrounded); i++)
            {
                simulation.Simulate(0.02f, input);
            }

            Assert.IsFalse(simulation.IsGrounded, "setup");
            Assert.AreEqual(TurnResult.Turned, simulation.Turn(Lean(turn)));
            simulation.Gravity = simulation.Up * -20f;
            MovementResult result = simulation.Simulate(0.02f, new() { Move = Vector3.right, Speed = 4f, Jump = true, JumpsLate = true });
            Assert.AreEqual(turn < 50f, result.Jumped);
        }

        /// <summary>The same way on a floor, a ramp, stairs and along a wall, with the world turned and up turned along.</summary>
        [Test]
        public void EveryUp_IsAsGood([Values(90f, 180f, 113f)] float lean)
        {
            List<Vector3> Run(Quaternion world)
            {
                List<GameObject> made = new();
                void Put(Vector3 center, Vector3 size, Quaternion rotation) => made.Add(CreateBox(world * center, size, world * rotation).gameObject);
                Put(new(0f, -0.5f, 0f), new(60f, 1f, 60f), Quaternion.identity);
                Put(Quaternion.Euler(0f, 0f, 30f) * new Vector3(4f, -0.5f, 0f) + new Vector3(4f, 0f, 0f), new(8f, 1f, 4f), Quaternion.Euler(0f, 0f, 30f));
                Put(new(0f, 2f, 5f), new(20f, 4f, 1f), Quaternion.Euler(0f, 20f, 0f));

                for (int i = 0; i < 8; i++)
                {
                    Put(new(-9f - 0.3f * i, 0.125f * (i + 1), 0f), new(10f, 0.25f * (i + 1), 4f), Quaternion.identity);
                }

                List<Vector3> path = new();

                foreach (Vector3 move in new[] { Vector3.right, Vector3.left, new Vector3(0.6f, 0f, 0.8f) })
                {
                    // Far from everything, with another up at first.
                    MovementSimulation simulation = Create(world * Vector3.up * 20f);
                    Assert.AreNotEqual(TurnResult.Blocked, simulation.Turn(world * Vector3.up));
                    simulation.Teleport(world * Standing);
                    simulation.Gravity = world * Vector3.down * 20f;

                    for (int i = 0; i < 100; i++)
                    {
                        simulation.Simulate(0.02f, new() { Move = world * move, Speed = 4f, Jump = i % 40 == 20 });
                        path.Add(Quaternion.Inverse(world) * simulation.Position);
                    }
                }

                made.ForEach(UnityEngine.Object.DestroyImmediate);
                Physics.SyncTransforms();
                return path;
            }

            List<Vector3> upright = Run(Quaternion.identity);
            List<Vector3> turned = Run(Quaternion.Euler(0f, 0f, lean) * Quaternion.Euler(0f, lean == 113f ? 61f : 0f, 0f));

            for (int i = 0; i < upright.Count; i++)
            {
                TestAssert.AreEqual(upright[i], turned[i], $"tick {i}", 1e-3f);
            }
        }

        [Test]
        public void InTheAir_TurnsAboutItsCenter_AndKeepsItsVelocity([Values(1f, 5f, 90f, 180f)] float angle)
        {
            MovementSimulation simulation = Create(Vector3.zero, null, Vector3.zero);
            simulation.AddImpulse(new(3f, 4f, 5f));
            simulation.Simulate(0.02f);
            Vector3 position = simulation.Position;
            Vector3 velocity = simulation.SelfVelocity;

            Assert.AreEqual(TurnResult.Turned, simulation.Turn(Lean(angle)));

            TestAssert.AreEqual(position, simulation.Position, "position", 1e-4f);
            TestAssert.AreEqual(velocity, simulation.SelfVelocity, "velocity", 1e-4f);
            TestAssert.AreEqual(Lean(angle), simulation.Up, "up", 1e-4f);
            Assert.AreEqual(TurnResult.Unchanged, simulation.Turn(Lean(angle) * 3f));
        }

        [Test]
        public void WhatIsNoDirection_IsIgnored()
        {
            MovementSimulation simulation = Create(Vector3.zero);

            foreach (Vector3 up in new[] { Vector3.zero, Vector3.one * float.NaN, Vector3.right * float.PositiveInfinity, new(float.NaN, 1f, 0f) })
            {
                Assert.AreEqual(TurnResult.Unchanged, simulation.Turn(up));
                Assert.AreEqual(Vector3.up, simulation.Up);
            }
        }

        /// <summary>Both ends of the turn are free.</summary>
        [TestCase(90f, 0.46f, 0.46f, 0.01f)]
        [TestCase(20f, 0.1556f, 0.8824f, 0.004f)]
        [TestCase(180f, 0.896f, 0f, 0.004f)]
        public void SomethingSmallOnTheWay_BlocksTheTurn(float angle, float x, float y, float size)
        {
            // Towards -x, where it leans to.
            CreateBox(new(-x, y, 0f), Vector3.one * size, Quaternion.Euler(0f, 0f, angle * 0.5f));
            CreateBox(new(x, -y, 0f), Vector3.one * size, Quaternion.Euler(0f, 0f, angle * 0.5f));
            CreateBox(new(x, y, 0f), Vector3.one * size, Quaternion.Euler(0f, 0f, -angle * 0.5f));
            CreateBox(new(0f, 0f, -Mathf.Max(x, 0.46f)), Vector3.one * size);
            CreateBox(new(0f, 0f, Mathf.Max(x, 0.46f)), Vector3.one * size);
            MovementSimulation simulation = Create(Vector3.zero, null, Vector3.zero);
            Assert.Zero(GetDepth(Vector3.zero, Vector3.up), "setup");
            Assert.Zero(GetDepth(Vector3.zero, Lean(angle)), "setup");

            Assert.AreEqual(TurnResult.Blocked, simulation.Turn(Lean(angle)));

            Assert.AreEqual(Vector3.up, simulation.Up);
            Assert.AreEqual(Vector3.zero, simulation.Position);
        }

        /// <summary>Not quite the opposite direction, so there is only one shortest way.</summary>
        [Test]
        public void AlmostUpsideDown_TurnsTheRightWay([Values(1e-12f, 5e-8f, 1e-6f, 5e-6f, 1e-4f, 1e-2f)] float aside, [Values] bool isInTheWay)
        {
            CreateBox(isInTheWay ? new(0f, 0f, 0.7f) : new(0.7f, 0f, 0f), Vector3.one * 0.01f);
            CreateBox(isInTheWay ? new(0f, 0f, -0.7f) : new(-0.7f, 0f, 0f), Vector3.one * 0.01f);
            MovementSimulation simulation = Create(Vector3.zero, null, Vector3.zero);
            Assert.AreEqual(isInTheWay ? TurnResult.Blocked : TurnResult.Turned, simulation.Turn(new(0f, -1f, aside)));
        }

        /// <summary>The turn itself takes it off the ground, in the first tick after it has landed.</summary>
        [Test]
        public void JumpsLate_WhenTheTurnTookItOffTheGround([Values(0f, 30f)] float slope)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = Create(Standing);
            simulation.Simulate(0.02f);
            simulation.Simulate(0.02f);

            if (slope > 0f)
            {
                // What it stood on before that does not count.
                Quaternion ramp = Quaternion.Euler(0f, 0f, -slope);
                CreateBox(new Vector3(0f, 10f, 0f) + ramp * Vector3.down * 0.5f, new(20f, 1f, 20f), ramp);
                simulation.Teleport(new Vector3(0f, 10f + Half, 0f) + Lean(-slope) * (Radius + KinematicMotor.Skin));
                simulation.Simulate(0.02f);
            }

            Assert.IsTrue(simulation.IsGrounded, "setup");
            Vector3 low = simulation.Position - Vector3.up * Half;
            CreateBox(low + new Vector3(-0.9f, 1f, 0f), new(0.1f, 0.1f, 4f));
            Assert.AreEqual(TurnResult.Turned, simulation.Turn(Lean(15f)));
            Assert.AreEqual(TurnResult.Turned, simulation.Turn(Lean(slope > 0f ? 18f : 30f)));
            simulation.Gravity = simulation.Up * -20f;

            MovementResult result = simulation.Simulate(0.02f, new() { Jump = true, JumpsLate = true });

            Assert.IsTrue(result.Jumped);
            Assert.AreEqual(6.9f, simulation.SelfVelocity.magnitude, 1f);
        }

        [Test]
        public void JumpsLate_NotFromWhereItWasBeforeATeleport()
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            MovementSimulation simulation = Create(Standing);
            simulation.Simulate(0.02f);
            simulation.Simulate(0.02f);
            simulation.Teleport(Vector3.up * 50f);
            Assert.IsFalse(simulation.Simulate(0.02f, new() { Jump = true, JumpsLate = true }).Jumped);
        }

        /// <summary>However many turns there are before the tick, only the last one counts.</summary>
        [Test]
        public void ThereAndBackInOneTick_ChangesNothing([Values(0f, 30f)] float slope, [Values(10f, 60f, 90f)] float away, [Values] bool isFalling)
        {
            Quaternion ramp = Quaternion.Euler(0f, 0f, slope);
            BoxCollider ground = CreateBox(ramp * Vector3.down * 0.5f, new(40f, 1f, 40f), ramp);
            MovementSimulation[] both = new MovementSimulation[2];

            for (int i = 0; i < 2; i++)
            {
                ground.enabled = !isFalling;
                both[i] = Create(Lean(slope) * (Radius + KinematicMotor.Skin) + Vector3.up * (isFalling ? Half + 3f : Half));
                MovementInput input = new() { Move = isFalling ? Vector3.zero : Vector3.right, Speed = 4f };

                for (int tick = 0; tick < 24; tick++)
                {
                    both[i].Simulate(0.02f, input);
                }

                if (isFalling)
                {
                    ground.enabled = true;
                }

                if (i == 1)
                {
                    Vector3 feet = both[i].Position - Vector3.up * Half;
                    Assert.AreEqual(TurnResult.Turned, both[i].Turn(Lean(away)));
                    Assert.AreEqual(TurnResult.Turned, both[i].Turn(Lean(away * 0.5f)));
                    Assert.AreEqual(TurnResult.Turned, both[i].Turn(Vector3.up));
                    Assert.Less(Vector3.Distance(feet, both[i].Position - Vector3.up * Half), 1f);
                }

                both[i].Simulate(0.02f, input);
            }

            TestAssert.AreEqual(both[0].SelfVelocity, both[1].SelfVelocity, "velocity", 1e-3f);
        }

        /// <summary>The way back down from the top does not depend on up, as it leaves the same ground.</summary>
        [Test]
        public void Turn_WhileRising_DoesNotForgetTheGround()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
            MovementSimulation simulation = Create(Standing);
            simulation.Simulate(0.02f);
            MovementInput input = new() { Move = Vector3.right, Speed = 4f };
            simulation.Simulate(0.02f, new() { Move = Vector3.right, Speed = 4f, Jump = true });
            simulation.Turn(Lean(-40f));

            for (int i = 0; i < 12; i++)
            {
                simulation.Simulate(0.02f, input);
                Assert.LessOrEqual(Vector3.ProjectOnPlane(simulation.SelfVelocity, simulation.Up).magnitude, 6f);
            }
        }

        [Test]
        public void Turn_LeavesPhasesAndPushesAlone([Values] bool isGrounded, [Values(GravityMode.Apply, GravityMode.Ignore)] GravityMode mode)
        {
            if (isGrounded)
            {
                CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
            }

            MovementSimulation simulation = Create(Standing);
            simulation.Simulate(0.02f);
            simulation.Teleport(Standing);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 10f, mode, false));
            simulation.AddImpulse(Vector3.forward * 2f);
            simulation.AddAcceleration(Vector3.forward * 50f);
            Assert.AreEqual(TurnResult.Turned, simulation.Turn(Lean(30f)));
            simulation.Gravity = Vector3.right * 100f;
            simulation.Simulate(0.02f);
            Assert.AreNotEqual(0, simulation.ActivePhaseId);
            TestAssert.AreEqual(new(mode == GravityMode.Apply ? 12f : 10f, 0f, 3f), simulation.SelfVelocity, "velocity", 1e-3f);
        }

        [Test]
        public void JumpsLate_OffABall()
        {
            CreateBall(2f);
            Vector3 middle = Vector3.down * 2f;
            MovementSimulation simulation = Create(Standing);

            for (int i = 0; i < 60; i++)
            {
                if (i == 50)
                {
                    PhysicsScene.OverlapSphere(middle, 0.1f, hits, ~0, QueryTriggerInteraction.Ignore);
                    hits[0].enabled = false;
                }

                simulation.Turn(simulation.Position - middle);
                simulation.Gravity = simulation.Up * -20f;
                MovementResult result = simulation.Simulate(0.02f, new() { Move = Vector3.Cross(simulation.Up, Vector3.forward), Speed = 4f, Jump = i == 52, JumpsLate = i > 50 });
                Assert.AreEqual(i == 52, result.Jumped);
            }
        }

        /// <summary>Lying or upside down there is no room, at the end of the pipe there is.</summary>
        [Test]
        public void InANarrowPipe_TurnsOnlyBehindIt([Values(90f, 180f)] float angle)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(0f, 1.5f, 0.95f), new(6f, 3f, 1f));
            CreateBox(new(0f, 1.5f, -0.95f), new(6f, 3f, 1f));
            CreateBox(new(0f, 2.35f, 0f), new(6f, 1f, 1f));
            MovementSimulation simulation = Create(Standing);
            Vector3 up = Quaternion.Euler(angle, 0f, 0f) * Vector3.up;

            for (int i = 0; i < 80; i++)
            {
                TurnResult turn = simulation.Turn(up);

                if (turn == TurnResult.Turned)
                {
                    Assert.Greater(simulation.Position.x, 3f);
                    return;
                }

                simulation.Simulate(0.02f, new() { Move = Vector3.right, Speed = 4f });
            }

            Assert.Fail("It never turned.");
        }

        [Test]
        public void NoRoom_WalksOn_AndTurnsOnceThereIsSome()
        {
            CreateBox(new(0f, -1f, 0f), new(40f, 2f, 40f));
            CreateBox(new(0f, 2f, 1.2f), new(6f, 4f, 1f));
            CreateBox(new(0f, 2f, -1.2f), new(6f, 4f, 1f));
            CreateBox(new(0f, 2.4f, 0f), new(6f, 1f, 4f));
            MovementSimulation simulation = Create(Standing);
            int blocked = 0;
            TurnResult turn = default;

            for (int i = 0; i < 100 && turn != TurnResult.Turned; i++)
            {
                turn = simulation.Turn(Vector3.forward);
                blocked += turn == TurnResult.Blocked ? 1 : 0;
                MovementResult result = simulation.Simulate(0.02f, new() { Move = Vector3.right, Speed = 4f });
                Assert.IsFalse(result.Crushed || result.IntentBlocked);
            }

            Assert.AreEqual(TurnResult.Turned, turn);
            Assert.Greater(blocked, 30);
            Assert.Greater(simulation.Position.x, 2.5f);
        }

        /// <summary>Against small steps of the same turn.</summary>
        [Test]
        public void NeverTurnsThroughAnything([Values(1f, 5f, 20f, 45f, 90f, 180f)] float angle, [Values] bool hasFloor)
        {
            Random random = new(7);
            float Next(float min, float max) => min + (float)random.NextDouble() * (max - min);
            List<GameObject> made = new();
            int clear = 0;
            int refused = 0;

            for (int run = 0; run < 200; run++)
            {
                made.ForEach(UnityEngine.Object.DestroyImmediate);
                made.Clear();

                if (hasFloor)
                {
                    made.Add(CreateBox(Vector3.down, new(40f, 2f, 40f)).gameObject);
                }

                while (made.Count < (hasFloor ? 5 : 4))
                {
                    Vector3 direction = new Vector3(Next(-1f, 1f), Next(-1f, 1f), Next(-1f, 1f)).normalized;
                    GameObject box = CreateBox(Standing + direction * Next(0.4f, 1.3f), new(Next(0.02f, 0.5f), Next(0.02f, 0.5f), Next(0.02f, 0.5f)),
                        Quaternion.Euler(Next(0f, 360f), Next(0f, 360f), Next(0f, 360f))).gameObject;

                    if (PhysicsScene.OverlapCapsule(Standing - Vector3.up * Half, Standing + Vector3.up * Half, Radius + 1e-3f, hits) == 0)
                    {
                        made.Add(box);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(box);
                    }
                }

                Vector3 up = Quaternion.AngleAxis(Next(0f, 360f), Vector3.up) * Lean(angle);
                Physics.SyncTransforms();

                foreach (bool isGrounded in new[] { false, true })
                {
                    KinematicMotor motor = new(PhysicsScene, Radius, Height, Standing);
                    bool turned = motor.Turn(up, isGrounded) == TurnResult.Turned;
                    bool hasMoved = (motor.Position - Standing).magnitude > 1e-4f;
                    bool isClear = turned ? IsClear(Standing, up, angle, hasMoved ? -Half : 0f) : IsClear(Standing, up, angle, 0f) || IsClear(Standing, up, angle, -Half);
                    clear += isClear ? 1 : 0;
                    refused += isClear && !turned ? 1 : 0;
                    Assert.IsTrue(isClear || !turned, $"run {run}: turned through something");
                }
            }

            TestContext.WriteLine($"refused {refused} of {clear} that were clear");
            Assert.LessOrEqual(refused, 2 + clear / 20);
        }

        private bool IsClear(Vector3 center, Vector3 up, float angle, float offset)
        {
            Vector3 axis = angle > 179.9f ? Spines.GetTurnAxis(Vector3.up, up, out _) : Vector3.Cross(Vector3.up, up).normalized;
            int steps = Mathf.CeilToInt(angle * 5f);

            for (int i = 1; i <= steps; i++)
            {
                Vector3 now = Quaternion.AngleAxis(angle * i / steps, axis) * Vector3.up;
                Vector3 middle = center + (Vector3.up - now) * offset;

                if (PhysicsScene.OverlapCapsule(middle - now * Half, middle + now * Half, Radius - 5e-4f, hits) > 0)
                {
                    return false;
                }
            }

            return true;
        }

        [Test]
        public void Turn_LeavesNoGarbage()
        {
            CreateBox(Vector3.down, new(40f, 2f, 40f));
            MovementSimulation simulation = Create(Standing);
            float angle = 0f;

            void Tick()
            {
                angle = angle > 0f ? 0f : 3f;
                simulation.Turn(Lean(angle));
                simulation.Turn(Vector3.down);
                simulation.Simulate(0.02f);
            }

            Tick();
            Tick();
            Assert.That(Tick, new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
        }
    }
}
