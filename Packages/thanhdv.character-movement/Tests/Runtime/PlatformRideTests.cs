using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>A rider on a platform that is one rigidbody: what is mounted on it moves along, everything else may be in the way.</summary>
    public class PlatformRideTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float DeltaTime = 0.02f;
        private const float Arm = 3f;
        private const float Foot = Height * 0.5f + KinematicMotor.Skin;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);
        private static readonly Vector3 Start = new(Arm, Foot, 0f);

        private Rigidbody CreatePlatform(params (Vector3 Center, Vector3 Size)[] mounted)
        {
            GameObject go = new("Platform");
            SceneManager.MoveGameObjectToScene(go, Scene);
            Rigidbody body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            AddBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));

            foreach ((Vector3 center, Vector3 size) in mounted)
            {
                AddBox(center, size);
            }

            Physics.SyncTransforms();
            return body;

            void AddBox(Vector3 center, Vector3 size)
            {
                GameObject child = new("Part");
                child.transform.SetParent(go.transform, false);
                child.transform.localPosition = center;
                child.AddComponent<BoxCollider>().size = size;
            }
        }

        private static (Vector3, Vector3) Pillar(float degrees)
        {
            return (Quaternion.AngleAxis(degrees, Vector3.up) * new Vector3(Arm, 1f, 0f), new Vector3(0.25f, 2f, 0.25f));
        }

        private MovementSimulation CreateRider(Vector3 position)
        {
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);
            simulation.Simulate(DeltaTime);
            Assert.IsTrue(simulation.IsGrounded, "setup");
            return simulation;
        }

        private static MovementResult Turn(Rigidbody platform, MovementSimulation rider, float degrees, int segmentCount, MovementInput input = default)
        {
            Vector3[] segments = new Vector3[segmentCount];
            PlatformCarry.SampleRotation(rider.Position, Vector3.zero, Vector3.up, degrees, segments);
            platform.transform.rotation = Quaternion.AngleAxis(degrees, Vector3.up) * platform.transform.rotation;
            Physics.SyncTransforms();
            return rider.Simulate(DeltaTime, input, segments, Vector3.up * degrees);
        }

        private float GetDeepestOverlap(Vector3 position)
        {
            GameObject go = new("Probe");
            SceneManager.MoveGameObjectToScene(go, Scene);
            CapsuleCollider probe = go.AddComponent<CapsuleCollider>();
            probe.radius = Radius;
            probe.height = Height;
            float deepest = 0f;

            foreach (Collider other in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (other != probe && other.gameObject.scene == Scene
                    && Physics.ComputePenetration(probe, position, Quaternion.identity, other, other.transform.position, other.transform.rotation, out _, out float depth))
                {
                    deepest = Mathf.Max(deepest, depth);
                }
            }

            Object.DestroyImmediate(go);
            return deepest;
        }

        // 2 mm is as far as the straight segments lie inside the arc.
        [TestCase(180f, 44)]
        [TestCase(-180f, 44)]
        [TestCase(360f, 87)]
        [TestCase(-360f, 87)]
        [TestCase(5f, 2)]
        public void Arc_IsFollowed(float degrees, int segmentCount)
        {
            Rigidbody platform = CreatePlatform();
            MovementSimulation rider = CreateRider(Start);

            MovementResult result = Turn(platform, rider, degrees, segmentCount);

            TestAssert.AreEqual(Quaternion.AngleAxis(degrees, Vector3.up) * Start, rider.Position, "position", 1e-3f);
            Assert.AreSame(platform, result.Support.attachedRigidbody);
            Assert.Less(rider.SelfVelocity.magnitude, 1e-3f);
            Assert.IsFalse(result.Crushed);
        }

        /// <summary>The far pillar ends where the rider starts, the near ones stay beside it all the time.</summary>
        [Test]
        public void MountedPillar_IsNotInTheWay_OfTheRiderItTurnsWith([Values(180f, -180f, 360f, 90f)] float degrees, [Values(180f, 20f, -20f, 90f)] float pillar)
        {
            Rigidbody platform = CreatePlatform(Pillar(pillar));
            MovementSimulation rider = CreateRider(Start);

            MovementResult result = Turn(platform, rider, degrees, 87);

            TestAssert.AreEqual(Quaternion.AngleAxis(degrees, Vector3.up) * Start, rider.Position, "position", 1e-3f);
            Assert.IsFalse(result.Crushed);
            Assert.AreEqual(Vector3.zero, result.Recovery);
        }

        [Test]
        public void MountedPillar_StopsTheRider_ThatWalksIntoIt([Values(0f, 5f, 180f)] float degrees)
        {
            // 0.6 m from the rider: 0.4 + 0.125 leaves 0.075 m.
            Rigidbody platform = CreatePlatform((new Vector3(Arm, 1f, 0.6f), new Vector3(0.25f, 2f, 0.25f)));
            MovementSimulation rider = CreateRider(Start);
            Quaternion turned = Quaternion.identity;

            for (int tick = 0; tick < 20; tick++)
            {
                turned = Quaternion.AngleAxis(degrees, Vector3.up) * turned;
                Turn(platform, rider, degrees, 44, new() { Move = turned * Vector3.forward, Speed = 4f });
                Assert.Less(GetDeepestOverlap(rider.Position), 1e-3f, $"tick {tick}");
            }

            // It may come to stand beside the middle of the pillar, so the gap counts and not the place.
            Vector3 place = Quaternion.Inverse(turned) * rider.Position;
            Vector2 nearest = new(Mathf.Clamp(place.x, Arm - 0.125f, Arm + 0.125f), 0.475f);
            Assert.That(Vector2.Distance(nearest, new(place.x, place.z)) - Radius, Is.InRange(5e-4f, KinematicMotor.Skin + 2e-3f), $"gap at {place:F4}");
        }

        /// <summary>The wall keeps turning against the walk, which slides along it and must not wear down the gap.</summary>
        [Test]
        public void MountedWall_KeepsTheGap_OfTheRiderThatSlidesAlongIt([Values(5f, -5f, 1f)] float degrees)
        {
            Rigidbody platform = CreatePlatform((new Vector3(0f, 1f, 0.6f), new Vector3(12f, 2f, 0.25f)));
            MovementSimulation rider = CreateRider(new(0f, Start.y, 0f));
            Quaternion turned = Quaternion.identity;

            for (int tick = 0; tick < 150; tick++)
            {
                turned = Quaternion.AngleAxis(degrees, Vector3.up) * turned;
                Turn(platform, rider, degrees, 4, new() { Move = turned * new Vector3(tick % 50 < 25 ? 0.4f : -0.4f, 0f, 1f), Speed = 4f });
                float gap = 0.475f - Radius - (Quaternion.Inverse(turned) * rider.Position).z;
                // Grazing along a face uses up a part of the skin, never all of it.
                Assert.Greater(gap, 5e-4f, $"tick {tick}");
            }
        }

        /// <summary>Up to the wall and then along it the rider passes the post. The straight way between start and end would not.</summary>
        [Test]
        public void TurningMountedWall_DoesNotLeadTheRiderIntoWhatItPasses()
        {
            Rigidbody platform = CreatePlatform((new Vector3(0.48f, 1f, 0f), new Vector3(0.04f, 2f, 10f)));
            CreateBox(new(-0.4045f, 1f, 0.255f), new(0.1f, 2f, 0.1f));
            Collider floor = platform.GetComponentInChildren<Collider>();

            // The platform stands at the end of its turn already.
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));
            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = floor,
                CarrierTurn = Vector3.up * -1f,
                CarryDisplacements = new[] { Vector3.zero },
                SelfVelocity = new Vector3(0.11f, 0f, 0.205f) / DeltaTime,
                TrackedIntent = Vector3.forward,
            }, DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(0.205f, motor.Position.z, 2e-3f);
        }

        /// <summary>
        /// The head starts a little inside a wall on the platform that is only as high as the head. The platform tilts it away from
        /// there faster than the rider walks towards it, so the walk goes on.
        /// </summary>
        [Test]
        public void MountedWallAtTheHead_ThatTheTiltTakesAway_DoesNotStopTheWalk()
        {
            const float Walk = 0.008f;
            Vector3 turn = new(0f, 1f, -2f);
            Vector3 head = Quaternion.AngleAxis(turn.magnitude, turn) * Vector3.up * (Height - 2f * Radius);
            float face = Arm + head.x + Radius - 2e-4f;
            Rigidbody platform = CreatePlatform((new Vector3(face + 0.5f, Foot + Height * 0.5f, 0f), new Vector3(1f, 1f, 4f)));
            Collider floor = platform.GetComponentInChildren<Collider>();

            KinematicMotor motor = new(PhysicsScene, Radius, Height, Start);
            motor.Move(new MovementRequest
            {
                Carrier = floor,
                CarrierTurn = turn,
                CarryDisplacements = new[] { Vector3.zero },
                SelfVelocity = Vector3.right * Walk / DeltaTime,
                TrackedIntent = Vector3.right,
            }, DeltaTime);

            Assert.AreEqual(Arm + Walk, motor.Position.x, 5e-4f);
        }

        /// <summary>The walk is headed for the pillar, but a wall of the world leads the rider past it.</summary>
        [Test]
        public void TurningMountedPillar_IsNotMet_WhereTheWorldLeadsPastIt()
        {
            Rigidbody platform = CreatePlatform((new Vector3(0.56f, 1f, 0.26f), new Vector3(0.2f, 2f, 0.2f)));
            CreateBox(new(0f, 1f, 0.475f), new(4f, 2f, 0.1f));
            Collider floor = platform.GetComponentInChildren<Collider>();

            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));
            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = floor,
                CarrierTurn = Vector3.up * -1f,
                CarryDisplacements = new[] { Vector3.zero },
                SelfVelocity = new Vector3(0.07f, 0f, 0.215f) / DeltaTime,
                TrackedIntent = Vector3.right,
            }, DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(0.07f, motor.Position.x, 1e-3f);
            Assert.AreEqual(0.02f, motor.Position.z, 1e-3f);
        }

        /// <summary>The platform moves away from a wall of the world slower than the rider walks into it.</summary>
        [Test]
        public void MountedWall_AndAWallOfTheWorld_HoldTheRiderBetweenThem()
        {
            Vector3 carry = new(-0.08f, 0f, 0f);
            Rigidbody platform = CreatePlatform((new Vector3(0f, 1f, 0.535f), new Vector3(4f, 2f, 0.1f)));
            platform.transform.position = carry;
            CreateBox(new(0.475f, 1f, 0f), new(0.1f, 2f, 4f));

            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));
            motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarryDisplacements = new[] { carry },
                SelfVelocity = new Vector3(0.14f, 0f, 0.14f) / DeltaTime,
            }, DeltaTime);

            Assert.AreEqual(0.02f, motor.Position.x, 1e-3f);
            Assert.AreEqual(0.08f, motor.Position.z, 1e-3f);
        }

        /// <summary>A step of the world lifts the rider over a low thing on the platform, before it gets there.</summary>
        [Test]
        public void StepOfTheWorld_LeadsOverALowThingOnTheTurningPlatform()
        {
            Rigidbody platform = CreatePlatform((new Vector3(0.36f, 0.04f, 0f), new Vector3(0.04f, 0.08f, 4f)));
            CreateBox(new(1.385f, 0.09f, 0f), new(2f, 0.18f, 4f));

            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));
            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarrierTurn = Vector3.up * -1f,
                CarryDisplacements = new[] { Vector3.zero },
                SelfVelocity = Vector3.right * 0.23f / DeltaTime,
                TrackedIntent = Vector3.right,
            }, DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(0.23f, motor.Position.x, 1e-3f);
        }

        /// <summary>The platform presses the rider against a wall of the world all the time. Its steps are climbed all the same.</summary>
        [Test]
        public void StepsOnThePlatform_AreClimbed_AlongAWallOfTheWorld([Values(0.5f, 2f)] float press, [Values(1f, 4f, 7f)] float speed, [Values(0f, 3f)] float back)
        {
            Rigidbody platform = CreatePlatform((new Vector3(-3f, 0.1f, 0f), new Vector3(4f, 0.2f, 12f)), (new Vector3(-3.5f, 0.3f, 0f), new Vector3(3f, 0.2f, 12f)));
            CreateBox(new(0f, 2f, 0.91f), new(40f, 4f, 1f));
            MovementSimulation rider = CreateRider(new(0f, Start.y, 0f));
            Vector3 velocity = new(-speed, 0f, -Mathf.Min(back, press * 0.5f));
            rider.BeginPhase(TestPhase.Endless(velocity, velocity.magnitude, GravityMode.Apply, false));
            int ticks = Mathf.CeilToInt(3f / (speed * DeltaTime));
            Vector3 carry = Vector3.forward * press * DeltaTime;

            for (int i = 1; i <= ticks; i++)
            {
                platform.transform.position = carry * i;
                Physics.SyncTransforms();
                MovementResult result = rider.Simulate(DeltaTime, default, new[] { carry });
                Assert.IsFalse(result.IntentBlocked, $"tick {i}");
                Assert.IsTrue(rider.IsGrounded, $"tick {i}");
                Assert.Less(GetDeepestOverlap(rider.Position), 1e-3f, $"tick {i}");
            }

            Assert.AreEqual(0.4f + Start.y, rider.Position.y, 3e-3f);
            Assert.AreEqual(-speed * DeltaTime * ticks, rider.Position.x, 0.01f);
        }

        [Test, Pairwise]
        public void StepsAndRamps_OnATurningPlatform_AreClimbed([Values("steps", "steps below a lintel", "ramp")] string kind, [Values(0.4f, -1.8f, 5f)] float degrees, [Values(0.1f, 0.5f, 1f)] float input, [Values(1, 4)] int segments)
        {
            Rigidbody platform = CreatePlatform((new Vector3(-3f, 0.1f, 0f), new Vector3(4f, 0.2f, 12f)), (new Vector3(-3.5f, 0.3f, 0f), new Vector3(3f, 0.2f, 12f)));

            if (kind == "steps below a lintel")
            {
                CreateBox(new(-1.025f, 0.2f + Height + KinematicMotor.Skin + 0.52f, 0f), new(0.05f, 1f, 12f)).transform.SetParent(platform.transform, true);
            }
            else if (kind == "ramp")
            {
                BoxCollider[] parts = platform.GetComponentsInChildren<BoxCollider>();
                Object.DestroyImmediate(parts[2].gameObject);
                Quaternion lean = Quaternion.Euler(0f, 0f, -30f);
                parts[1].size = new(6f, 1f, 12f);
                parts[1].transform.SetPositionAndRotation(new Vector3(-1f, 0f, 0f) + lean * new Vector3(-3f, -0.5f, 0f), lean);
                Physics.SyncTransforms();
            }

            MovementSimulation rider = CreateRider(new(-0.3f, Start.y, 0.5f));
            int ticks = Mathf.CeilToInt(1.8f / (input * 4f * DeltaTime));

            for (int i = 1; i <= ticks; i++)
            {
                Vector3 move = Quaternion.AngleAxis(degrees * i, Vector3.up) * Vector3.left * input;
                MovementResult result = Turn(platform, rider, degrees, segments, new MovementInput { Move = move, Speed = 4f });
                Assert.IsFalse(result.IntentBlocked, $"tick {i}");
                Assert.IsTrue(rider.IsGrounded, $"tick {i}");
                Assert.Less(GetDeepestOverlap(rider.Position), 1e-3f, $"tick {i}");
            }

            Vector3 place = Quaternion.Inverse(platform.transform.rotation) * rider.Position;
            Assert.Greater(place.y, Start.y + 0.35f);
            Assert.AreEqual(0.5f, place.z, 0.02f);
        }

        /// <summary>A step ahead does not hold the walk along it back: that leads into the wall while the platform is still out there.</summary>
        [Test]
        public void StepOnThePlatform_DoesNotHideAWall_ThatTheCarryLeadsTo([Values(0f, 1f)] float degrees)
        {
            Rigidbody platform = CreatePlatform((new Vector3(1.36f, 0.09f, 0f), new Vector3(2f, 0.18f, 4f)));
            CreateBox(new(0f, 2f, 0.595f), new(8f, 4f, 0.1f));
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarrierTurn = Vector3.up * degrees,
                CarryDisplacements = new[] { Vector3.forward * 0.1f, Vector3.back * 0.1f },
                SelfVelocity = new Vector3(0.16f, 0f, 0.12f) / DeltaTime,
                TrackedIntent = Vector3.forward,
            }, DeltaTime);

            Assert.IsTrue(result.IntentBlocked);
            Assert.AreEqual(0f, result.ResolvedVelocity.z, 1e-3f);
            Assert.AreEqual(0.04f, motor.Position.z, 2e-3f);
        }

        /// <summary>The walk back outweighs a carry that leads into the wall. Climbing a step at the same time must not set one against the other.</summary>
        [Test]
        public void StepOnThePlatform_IsClimbed_WhileWalkingAwayFromAWall([Values(0f, 45f)] float turn, [Values(1, 3)] int segments)
        {
            Rigidbody platform = CreatePlatform((new Vector3(2.37f, 0.1f, 0f), new Vector3(4f, 0.2f, 12f)));
            Vector3 carry = new(0f, 0f, 0.08f);
            platform.transform.position = carry;
            Quaternion wall = Quaternion.Euler(0f, turn, 0f);
            CreateBox(wall * Vector3.forward * 0.925f + Vector3.up, new(40f, 2f, 1f), wall);
            Vector3[] carries = new Vector3[segments];
            System.Array.Fill(carries, carry / segments);
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarryDisplacements = carries,
                SelfVelocity = new Vector3(0.04f, 0f, -0.14f) / DeltaTime,
                TrackedIntent = Vector3.right,
            }, DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(0.04f, motor.Position.x, 1e-3f);
            Assert.Greater(motor.Position.y, Start.y + 0.01f);
            Assert.AreEqual(-0.06f, motor.Position.z, 1e-3f);
        }

        /// <summary>
        /// Climbing costs no way: whatever the carry, the walk and walls of the world make of it, the character ends up where it
        /// would on a level platform.
        /// </summary>
        [Test]
        public void StepOnThePlatform_LeadsWhereALevelFloorLeads([Values(0f, 3f, -3f)] float turn, [Values(1, 3)] int segments, [Values(1, 2)] int walls, [ValueSource(nameof(Tilts))] (float roll, bool withMountedWall) tilt)
        {
            (float roll, bool withMountedWall) = tilt;
            Vector3 carrierTurn = new(0f, turn, roll);
            System.Random random = new(7);
            float worst = 0f;
            string worstCase = "";
            int blockedOtherwise = 0;

            for (int i = 0; i < 150; i++)
            {
                Vector3 carry = Quaternion.Euler(0f, Next(0f, 360f), 0f) * Vector3.forward * Next(0.01f, 0.1f);
                Vector3 walk = Quaternion.Euler(0f, Next(10f, 170f), 0f) * Vector3.forward * Next(0.02f, 0.2f);
                float edge = Next(0.352f, 0.45f);
                float[] angles = { Next(0f, 360f), Next(0f, 360f) };
                float[] gaps = { Next(0.001f, 0.1f), Next(0.001f, 0.1f) };
                Quaternion mountedTurn = Quaternion.Euler(0f, Next(0f, 360f), 0f);
                Vector3 mountedAt = mountedTurn * Vector3.forward * (Radius + KinematicMotor.Skin + Next(0.001f, 0.1f) + 0.5f) + Vector3.up * 2f;
                (Vector3 level, bool levelBlocked, bool levelCrushed) = Ride(false);
                (Vector3 climbed, bool climbBlocked, bool crushed) = Ride(true);
                float apart = Vector3.ProjectOnPlane(climbed - level, Vector3.up).magnitude;
                string text = $"#{i} carry {carry:F3} walk {walk:F3} edge {edge:F3} walls {angles[0]:F0}/{gaps[0]:F3} {angles[1]:F0}/{gaps[1]:F3}: mounted {mountedTurn.eulerAngles.y:F0}/{mountedAt.magnitude:F3}: {level:F4} {climbed:F4} {levelBlocked} {climbBlocked} {levelCrushed} {crushed}";
                Assert.IsTrue(tilt.roll != 0f ? levelCrushed || !crushed : levelCrushed == crushed, text);
                blockedOtherwise += climbBlocked == levelBlocked ? 0 : 1;

                if (apart > worst && (tilt.roll == 0f || !levelCrushed))
                {
                    worst = apart;
                    worstCase = text;
                }

                (Vector3, bool, bool) Ride(bool withStep)
                {
                    Rigidbody platform = withStep ? CreatePlatform((new Vector3(edge + 2f, 0.1f, 0f), new Vector3(4f, 0.2f, 12f))) : CreatePlatform();

                    if (withMountedWall)
                    {
                        CreateBox(mountedAt, new(40f, 4f, 1f), mountedTurn).transform.SetParent(platform.transform, true);
                    }

                    platform.transform.SetPositionAndRotation(carry, Quaternion.AngleAxis(carrierTurn.magnitude, carrierTurn));
                    BoxCollider[] boxes = new BoxCollider[walls];

                    for (int w = 0; w < walls; w++)
                    {
                        Quaternion rotation = Quaternion.Euler(0f, angles[w], 0f);
                        boxes[w] = CreateBox(rotation * Vector3.forward * (Radius + KinematicMotor.Skin + gaps[w] + 0.5f) + Vector3.up, new(40f, 4f, 1f), rotation);
                    }

                    Physics.SyncTransforms();
                    Vector3[] carries = new Vector3[segments];
                    System.Array.Fill(carries, carry / segments);
                    KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));

                    MovementResult result = motor.Move(new MovementRequest
                    {
                        Carrier = platform.GetComponentInChildren<Collider>(),
                        CarryDisplacements = carries,
                        CarrierTurn = carrierTurn,
                        SelfVelocity = walk / DeltaTime,
                        TrackedIntent = walk.normalized,
                    }, DeltaTime);

                    Object.DestroyImmediate(platform.gameObject);

                    foreach (BoxCollider box in boxes)
                    {
                        Object.DestroyImmediate(box.gameObject);
                    }

                    return (motor.Position, result.IntentBlocked, result.Crushed);
                }
            }

            // Climbing a step that stands between walls may lead a few millimeters off, also without a platform.
            Assert.Less(worst, withMountedWall ? 0.008f : 0.0005f, worstCase);

            // A walk that just touches a wall with its end.
            Assert.LessOrEqual(blockedOtherwise, 1);

            float Next(float from, float to)
            {
                return Mathf.Lerp(from, to, (float)random.NextDouble());
            }
        }

        /// <summary>A platform that also tilts a little, with a wall mounted on it or without.</summary>
        private static readonly (float, bool)[] Tilts = { (0f, false), (0f, true), (0.01f, false), (0.01f, true), (-0.01f, true), (1f, false), (1f, true) };

        /// <summary>The ceiling leaves no room to climb. Then the step holds the character, and what lies beyond it is never met.</summary>
        [Test]
        public void StepOnThePlatform_UnderALowCeiling_HidesTheWallBeyondIt()
        {
            Rigidbody platform = CreatePlatform((new Vector3(2.351f, 0.1f, 0f), new Vector3(4f, 0.2f, 12f)));
            Vector3 carry = new(0f, 0f, 0.02f);
            platform.transform.position = carry;
            CreateBox(new(0f, 2.03f, 0f), new(4f, 0.4f, 4f));
            Quaternion wall = Quaternion.Euler(0f, 45f, 0f);
            CreateBox(wall * Vector3.forward * (Radius + KinematicMotor.Skin + 0.14f / Mathf.Sqrt(2f) + 0.5f) + Vector3.up, new(8f, 4f, 1f), wall);
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarryDisplacements = new[] { carry },
                SelfVelocity = new Vector3(0.14f, 0f, 0.08f) / DeltaTime,
                TrackedIntent = Vector3.forward,
            }, DeltaTime);

            Assert.AreEqual(0.1f, motor.Position.z, 1e-3f);
            Assert.IsFalse(result.IntentBlocked);
        }

        /// <summary>Half of the carry leads onto the step. Then a wall of the world leads the character back again.</summary>
        [Test]
        public void StepOnThePlatform_IsLeftAgain_WithoutMeetingTheWallBehind()
        {
            Rigidbody platform = CreatePlatform(
                (new Vector3(2.3543f, 0.1f, 0f), new Vector3(4f, 0.2f, 12f)),
                (new Vector3(-2.435f, 1f, 0f), new Vector3(4f, 2f, 12f)));
            Vector3 half = new(0f, 0f, 0.05f);
            platform.transform.position = half * 2f;
            Vector3 normal = new(-0.6f, 0f, -0.8f);
            CreateBox(-normal * (Radius + KinematicMotor.Skin + 0.206f + 0.5f) + Vector3.up, new(20f, 4f, 1f), Quaternion.LookRotation(-normal));
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarryDisplacements = new[] { half, half },
                SelfVelocity = new Vector3(0.15f, 0f, 0.3f) / DeltaTime,
                TrackedIntent = new Vector3(-0.8f, 0f, 0.6f),
            }, DeltaTime);

            Assert.AreEqual(0.0276f, motor.Position.x, 1e-3f);
            Assert.AreEqual(0.2368f, motor.Position.z, 1e-3f);
            Assert.IsFalse(result.Crushed);
            Assert.IsFalse(result.IntentBlocked);
            Assert.Greater(result.ResolvedVelocity.magnitude, 1f);
        }

        /// <summary>The character passes below it, also on the step. Nearer by, it still does on the edge of the step.</summary>
        [Test]
        public void StepOnThePlatform_BesideACanopy_IsClimbedBelowIt([Values(0.42f, 0.35f)] float front)
        {
            Rigidbody platform = CreatePlatform(
                (new Vector3(2.351f, 0.09f, 0f), new Vector3(4f, 0.18f, 12f)),
                (new Vector3(0f, 2.45f, front + 0.5f), new Vector3(6f, 1.1f, 1f)));
            Vector3 carry = new(0f, 0f, -0.06f);
            platform.transform.position = carry;
            CreateBox(new(0f, 1.5f, -0.925f), new(4f, 3f, 1f));
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f));

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarryDisplacements = new[] { carry },
                SelfVelocity = new Vector3(0.14f, 0f, 0.14f) / DeltaTime,
                TrackedIntent = Vector3.forward,
            }, DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(0.08f, motor.Position.z, 1e-3f);
            Assert.Greater(motor.Position.y, Start.y + 0.05f);
        }

        /// <summary>On the edge of the step the head stays below a canopy that it would not fit under on the step.</summary>
        [Test]
        public void StepOnThePlatform_GrazedOnTheWayUnderACanopy_DoesNotBlock([Values(0f, 0.001f, 0.005f, 0.008f)] float aside, [Values(0f, 1f)] float carried)
        {
            Rigidbody platform = CreatePlatform(
                (new Vector3(2.351f, 0.09f, 0f), new Vector3(4f, 0.18f, 12f)),
                (new Vector3(0f, 2.45f, 0.85f), new Vector3(6f, 1.1f, 1f)));
            Vector3 carry = Vector3.back * 0.06f * carried;
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0.01f, Start.y, 0f));

            for (int i = 0; i < 10; i++)
            {
                platform.transform.position += carry;
                Physics.SyncTransforms();

                MovementResult result = motor.Move(new MovementRequest
                {
                    Carrier = platform.GetComponentInChildren<Collider>(),
                    CarryDisplacements = new[] { carry },
                    SelfVelocity = new Vector3(aside, 0f, 0.14f) / DeltaTime,
                    TrackedIntent = Vector3.forward,
                }, DeltaTime);

                Assert.IsFalse(result.IntentBlocked, $"tick {i}");
            }

            Assert.AreEqual(1.4f, motor.Position.z - platform.transform.position.z, 0.01f);
            Assert.AreEqual(0.01f + aside * 10f, motor.Position.x, 0.01f);
        }

        /// <summary>The ramp must not hide the wall, also when there is no step height to look over it.</summary>
        [Test]
        public void RampOnThePlatform_DoesNotHideTheWallBesideIt([Values(0f, 0.3f)] float stepHeight)
        {
            Rigidbody platform = CreatePlatform((new Vector3(0f, 1.5f, 0.96f), new Vector3(12f, 3f, 1f)));
            BoxCollider ramp = CreateBox(Quaternion.Euler(0f, 0f, 20f) * new Vector3(2f, -0.5f, 0f) + Vector3.right * 0.15f, new(4f, 1f, 12f), Quaternion.Euler(0f, 0f, 20f));
            ramp.transform.SetParent(platform.transform, true);
            Vector3 carry = new(0f, 0f, -0.06f);
            platform.transform.position = carry;
            CreateBox(new(0f, 1.5f, -0.925f), new(4f, 3f, 1f));
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, Start.y, 0f), new() { StepHeight = stepHeight });

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarryDisplacements = new[] { carry },
                SelfVelocity = new Vector3(0.2f, 0f, 0.14f) / DeltaTime,
                TrackedIntent = Vector3.forward,
            }, DeltaTime);

            Assert.Greater(motor.Position.y, Start.y + 0.01f);
            Assert.IsTrue(result.IntentBlocked);
            Assert.AreEqual(0f, result.ResolvedVelocity.z, 1e-3f);
            Assert.AreEqual(-0.005f, motor.Position.z, 2e-3f);
        }

        [Test]
        public void RampOnATurningPlatform_IsClimbed_WithoutAnyStepHeight()
        {
            Quaternion lean = Quaternion.Euler(0f, 0f, -30f);
            Rigidbody platform = CreatePlatform((Vector3.zero, new Vector3(6f, 1f, 12f)));
            platform.GetComponentsInChildren<BoxCollider>()[1].transform.SetPositionAndRotation(Vector3.left + lean * new Vector3(-3f, -0.5f, 0f), lean);
            Physics.SyncTransforms();
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(-0.8f, Start.y, 0f), new() { StepHeight = 0f });

            MovementResult result = motor.Move(new MovementRequest
            {
                Carrier = platform.GetComponentInChildren<Collider>(),
                CarrierTurn = Vector3.up * 1f,
                CarryDisplacements = new[] { Vector3.zero },
                SelfVelocity = Vector3.left * 0.2f / DeltaTime,
                TrackedIntent = Vector3.left,
            }, DeltaTime);

            Assert.IsFalse(result.IntentBlocked);
            Assert.AreEqual(-1f, motor.Position.x, 1e-3f);
        }

        /// <summary>What is too high for a step stays a wall there.</summary>
        [Test]
        public void HighStepOnThePlatform_StopsTheRider_AlongAWallOfTheWorld([Values(0.32f, 0.4f, 2f)] float height)
        {
            Rigidbody platform = CreatePlatform((new Vector3(-3f, height * 0.5f, 0f), new Vector3(4f, height, 12f)));
            CreateBox(new(0f, 2f, 0.91f), new(40f, 4f, 1f));
            MovementSimulation rider = CreateRider(new(0f, Start.y, 0f));
            rider.BeginPhase(TestPhase.Endless(Vector3.left * 4f, 4f, GravityMode.Apply, false));
            Vector3 carry = Vector3.forward * 0.5f * DeltaTime;
            MovementResult result = default;

            for (int i = 1; i <= 50; i++)
            {
                platform.transform.position = carry * i;
                Physics.SyncTransforms();
                result = rider.Simulate(DeltaTime, default, new[] { carry });
            }

            Assert.IsTrue(result.IntentBlocked);
            Assert.AreEqual(Start.y, rider.Position.y, 1e-3f);

            // The round bottom reaches a little under the edge of a low one.
            Assert.AreEqual(-1f + Radius + KinematicMotor.Skin, rider.Position.x, 0.01f);
        }

        /// <summary>The rider gets past the corner of the pillar within one tick. It still has met it.</summary>
        [Test]
        public void TurningMountedPillar_IsMet_AlsoWhenTheRiderSlidesPastIt([Values(1f, -1f)] float degrees)
        {
            Rigidbody platform = CreatePlatform((new Vector3(0.55f, 1f, -0.01f), new Vector3(0.2f, 2f, 0.2f)));
            MovementSimulation rider = CreateRider(new(0f, Start.y, 0f));
            Vector3 velocity = new(7f, 0f, 9f);
            rider.BeginPhase(TestPhase.Endless(velocity, velocity.magnitude, GravityMode.Apply, false));

            MovementResult result = Turn(platform, rider, degrees, 1);

            Assert.Less(rider.Position.x, 0.06f);
            Assert.IsTrue(result.IntentBlocked);
            Assert.Less(result.ResolvedVelocity.x, 0.5f);
        }

        /// <summary>The same while the platform turns: the walk is worked out step by step there.</summary>
        [Test]
        public void TurningMountedWall_HidesWhatStandsBehindIt([Values(1f, -1f, 5f)] float degrees, [Values(1, 4)] int segments)
        {
            Rigidbody platform = CreatePlatform((new Vector3(0.44f, 1f, 0f), new Vector3(0.04f, 2f, 10f)));
            CreateBox(new(0.6f, 1f, 0f), new(0.2f, 2f, 0.2f));
            MovementSimulation rider = CreateRider(new(0f, Start.y, -0.48f));
            Vector3 velocity = new(6f, 0f, 3.6f);
            rider.BeginPhase(TestPhase.Endless(velocity, velocity.magnitude, GravityMode.Apply, false));

            MovementResult result = Turn(platform, rider, degrees, segments);

            // Only the wall takes speed away, across itself.
            Vector3 along = Quaternion.AngleAxis(degrees, Vector3.up) * Vector3.forward;
            Assert.Greater(Vector3.Dot(result.ResolvedVelocity, along), 3.6f - 6f * Mathf.Sin(Mathf.Abs(degrees) * Mathf.Deg2Rad) - 0.05f);
            Assert.Less(GetDeepestOverlap(rider.Position), 1e-3f);
        }

        /// <summary>A cabin with walls passes a post that stands right behind one of them.</summary>
        [Test]
        public void MountedWall_HidesWhatStandsBehindIt()
        {
            Rigidbody platform = CreatePlatform((new Vector3(0.55f, 1f, 0f), new Vector3(0.2f, 2f, 10f)));
            CreateBox(new(0.7f, 1f, 0.15f), new(0.2f, 2f, 0.2f));
            MovementSimulation rider = CreateRider(new(0f, Start.y, -1f));
            float last = 0f;

            for (int tick = 0; tick < 25; tick++)
            {
                Vector3 carry = Vector3.up * 0.002f;
                platform.transform.position += carry;
                Physics.SyncTransforms();
                float before = rider.Position.z;

                rider.Simulate(DeltaTime, new() { Move = new Vector3(1f, 0f, 1f).normalized, Speed = 7f }, new[] { carry });

                // It is still getting faster, and nothing but the wall is there to slow it down.
                float advance = rider.Position.z - before;
                Assert.GreaterOrEqual(advance, last - 1e-4f, $"tick {tick}, at {rider.Position:F3}");
                last = advance;
            }

            Assert.Greater(rider.Position.z, 0.6f, "setup: passes it");
        }

        /// <summary>The rider walks on while the platform turns under it. So it meets a pillar that is beside both ends of its way.</summary>
        [Test]
        public void MountedPillar_BesideTheRider_IsMetWhileTurning([Values(180f, -180f)] float degrees)
        {
            // At the end of the turn: 50 mm aside of the rider, where half a turn earlier its walk leads.
            float aside = degrees > 0f ? -0.5f : 0.5f;
            Rigidbody platform = CreatePlatform((new Vector3(Arm, 1f, -aside), new Vector3(0.1f, 2f, 0.1f)));
            MovementSimulation rider = CreateRider(Start);
            rider.BeginPhase(TestPhase.Endless(Vector3.right, 7f, GravityMode.Apply, false));

            MovementResult result = Turn(platform, rider, degrees, 44);

            Assert.IsTrue(result.IntentBlocked);
            Assert.Less(GetDeepestOverlap(rider.Position), 1e-3f);
        }

        [Test]
        public void StaticBlocker_OnTheArc_StopsTheRider([Values(180f, -180f)] float degrees)
        {
            Rigidbody platform = CreatePlatform();
            MovementSimulation rider = CreateRider(Start);
            float side = -Mathf.Sign(degrees);
            CreateBox(new(0f, 1f, side * Arm), new(0.25f, 2f, 6f));

            MovementResult result = Turn(platform, rider, degrees, 44);

            Assert.Greater(rider.Position.x, 0.125f + Radius - 1e-3f);
            Assert.Less(GetDeepestOverlap(rider.Position), 1e-3f);
            Assert.AreSame(platform, result.Support.attachedRigidbody);
            Assert.IsFalse(result.Crushed);
            Assert.Less(rider.SelfVelocity.magnitude, 1e-3f);
        }

        [Test]
        public void StaticBlocker_OnTheChordOnly_IsPassed()
        {
            Rigidbody platform = CreatePlatform();
            MovementSimulation rider = CreateRider(Start);
            CreateBox(new(0f, 1f, 0f), new(0.4f, 2f, 0.4f));

            Turn(platform, rider, 180f, 44);

            TestAssert.AreEqual(new(-Arm, Foot, 0f), rider.Position, "position", 1e-3f);
        }

        /// <summary>
        /// The wall holds the rider while the platform goes on, so the pillar close behind runs into it. One that comes later finds
        /// that the rider has slid along the wall, out of its way.
        /// </summary>
        [TestCase(20f, true)]
        [TestCase(30f, true)]
        [TestCase(60f, false)]
        [TestCase(150f, false)]
        public void MountedPillar_ReachesTheRider_ThatAWallHolds(float behind, bool crushes)
        {
            Rigidbody platform = CreatePlatform(Pillar(-behind));
            MovementSimulation rider = CreateRider(Start);
            CreateBox(new(0f, 1f, -Arm), new(0.25f, 2f, 6f));

            MovementResult result = Turn(platform, rider, 180f, 44);

            Assert.AreEqual(crushes, result.Crushed);
            Assert.Greater(rider.Position.x, 0.125f + Radius - 1e-3f, "not pushed through the wall");
        }

        [Test]
        public void Lift_TakesTheRiderAlong([Values(0.06f, -0.06f, 0.4f, -0.4f)] float rise, [Values(0f, 0.1f)] float sideways)
        {
            Rigidbody platform = CreatePlatform(Pillar(40f));
            MovementSimulation rider = CreateRider(Start);
            Vector3 carry = new(sideways, rise, 0f);

            for (int tick = 1; tick <= 10; tick++)
            {
                platform.transform.position += carry;
                Physics.SyncTransforms();

                MovementResult result = rider.Simulate(DeltaTime, default, new[] { carry });

                TestAssert.AreEqual(Start + carry * tick, rider.Position, $"tick {tick}", 1e-3f);
                Assert.AreSame(platform, result.Support.attachedRigidbody);
                Assert.Less(rider.SelfVelocity.magnitude, 1e-3f);
            }
        }

        [Test]
        public void Lift_UnderACeiling_Crushes()
        {
            Rigidbody platform = CreatePlatform();
            MovementSimulation rider = CreateRider(Start);
            CreateBox(new(0f, Height + 0.55f, 0f), new(12f, 1f, 12f));
            platform.transform.position += Vector3.up * 0.2f;
            Physics.SyncTransforms();

            MovementResult result = rider.Simulate(DeltaTime, default, new[] { Vector3.up * 0.2f });

            Assert.IsTrue(result.Crushed);
        }

        [Test]
        public void Lift_WithRoomAbove_DoesNotCrush()
        {
            Rigidbody platform = CreatePlatform();
            MovementSimulation rider = CreateRider(Start);
            CreateBox(new(0f, Height + 0.75f, 0f), new(12f, 1f, 12f));
            platform.transform.position += Vector3.up * 0.2f;
            Physics.SyncTransforms();

            Assert.IsFalse(rider.Simulate(DeltaTime, default, new[] { Vector3.up * 0.2f }).Crushed);
            TestAssert.AreEqual(Start + Vector3.up * 0.2f, rider.Position, "position", 1e-3f);
        }

        /// <summary>The carry alone and the walk after it are both clear, but the way both take together is not.</summary>
        [Test]
        public void IntentBlocked_IsSet_WhenTheWayIsBlockedOnlyInTheMiddleOfTheTick()
        {
            Rigidbody platform = CreatePlatform();
            MovementSimulation rider = CreateRider(Start);
            CreateBox(new(Arm + 0.9f, 1f, 0f), new(0.2f, 2f, 12f));
            rider.BeginPhase(TestPhase.Endless(Vector3.right, 0.3f / DeltaTime, GravityMode.Apply, false));

            MovementResult result = rider.Simulate(DeltaTime, default, new[] { Vector3.right * 0.35f, Vector3.left * 0.35f });

            Assert.IsTrue(result.IntentBlocked);
            Assert.AreSame(platform, result.Support.attachedRigidbody);
        }

        [Test]
        public void IntentBlocked_IsNotSet_WhenOnlyTheCarryRunsIntoAWall()
        {
            CreatePlatform();
            MovementSimulation rider = CreateRider(Start);
            CreateBox(new(Arm + 0.6f, 1f, 0f), new(0.2f, 2f, 12f));
            rider.BeginPhase(TestPhase.Endless(Vector3.left, 1f, GravityMode.Apply, false));

            MovementResult result = rider.Simulate(DeltaTime, default, new[] { Vector3.right * 0.35f });

            Assert.IsFalse(result.IntentBlocked);
            Assert.Less(rider.Position.x, Arm + 0.1f);
        }

        /// <summary>
        /// A beam on the platform, above a step there that is lower than the head at the end of the climb. The capsule rolls up over the
        /// edge as it goes, so it passes below the beam before it is that high. The wall behind stops the carry alone.
        /// </summary>
        [Test]
        public void MountedStep_DashClearsABeamBeforeReachingItsClimbHeight([Values(false, true)] bool hasBeam)
        {
            const float deltaTime = 1f / 30f;
            Vector3 carry = Vector3.back * 0.06f;
            Vector3 walk = new(0.105f, 0f, 0.208f);
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            floor.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            CreateBox(new(2.351f, 0.09f, 0f), new(4f, 0.18f, 12f)).transform.SetParent(floor.transform, true);

            if (hasBeam)
            {
                CreateBox(new(0f, 2.15f, 0.093f), new(6f, 0.5f, 0.03f)).transform.SetParent(floor.transform, true);
            }

            CreateBox(new(0f, 1.5f, -0.964f), new(4f, 3f, 1f));
            Physics.SyncTransforms();
            Vector3 start = Vector3.up * (Height * 0.5f + KinematicMotor.Skin);
            MovementSimulation rider = new(new KinematicMotor(PhysicsScene, 0.4f, Height, start), Vector3.down * 20f);
            Assert.AreSame(floor, rider.Simulate(deltaTime).Support, "setup");

            floor.transform.position += carry;
            Physics.SyncTransforms();
            VelocityPhase dash = TestPhase.Endless(Vector3.forward, walk.z / deltaTime, GravityMode.Ignore, true);
            Vector3 across = Vector3.right * (walk.x / deltaTime);
            rider.BeginPhase(dash);
            rider.AddImpulse(across);
            MovementResult approach = rider.Simulate(deltaTime, carryDisplacements: new[] { carry });

            Assert.IsFalse(approach.IntentBlocked, "passes below before it rises to the end height");
            Assert.AreEqual(walk.z + carry.z, rider.Position.z, 0.002f);
            Assert.AreEqual(walk.x, rider.Position.x, 0.002f);
        }

        /// <summary>
        /// A long beam that the head passes below at first, but gets into further up the climb. The climb stops there, though the
        /// head would be past the beam again at the end of the tick.
        /// </summary>
        [Test]
        public void MountedStep_BelowALongBeam_ClimbsOnlyAsFarAsItFits()
        {
            const float deltaTime = 1f / 30f;
            const float edge = 0.351f;
            const float tread = 0.18f;
            const float under = 1.85f;
            const float reach = 0.4f + KinematicMotor.Skin;
            Vector3 carry = Vector3.back * 0.06f;
            Vector3 walk = new(0.105f, 0f, 1.5f);
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            floor.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            CreateBox(new(edge + 2f, 0.5f * tread, 0f), new(4f, tread, 12f)).transform.SetParent(floor.transform, true);
            CreateBox(new(0f, under + 0.25f, 0.625f), new(6f, 0.5f, 0.65f)).transform.SetParent(floor.transform, true);
            CreateBox(new(0f, 1.5f, -0.964f), new(4f, 3f, 1f));
            Physics.SyncTransforms();
            MovementSimulation rider = new(new KinematicMotor(PhysicsScene, 0.4f, Height, Vector3.up * Foot), Vector3.down * 20f);
            Assert.AreSame(floor, rider.Simulate(deltaTime).Support, "setup");

            floor.transform.position += carry;
            Physics.SyncTransforms();
            rider.BeginPhase(TestPhase.Endless(Vector3.forward, walk.z / deltaTime, GravityMode.Ignore, true));
            rider.AddImpulse(Vector3.right * (walk.x / deltaTime));
            rider.Simulate(deltaTime, carryDisplacements: new[] { carry });
            Vector3 end = rider.Position - carry;

            // It went up the edge as far as it got sideways, and below the beam all the way.
            float apart = edge - end.x;
            float center = apart > reach ? reach : Mathf.Max(reach, tread + Mathf.Sqrt(reach * reach - apart * apart));
            TestContext.WriteLine($"at {end:F4}");
            Assert.LessOrEqual(center + Height - 0.4f, under + 5e-4f, "head below the beam");
            Assert.AreEqual(walk.z, end.z, 0.01f, "on along the beam");
        }

        /// <summary>
        /// The same for beams at many heights and places, and three walks. Where the head passes below the beam on its real way up the
        /// edge by more than the skin, nothing stops it; where it would go more than half a millimetre into the beam, it is stopped
        /// before, or slides along below it without the climb.
        /// </summary>
        [Test]
        public void MountedStep_BelowBeams_IsStoppedOnlyByThoseInItsWay()
        {
            const float deltaTime = 1f / 30f;
            const float radius = 0.4f;
            const float edge = 0.351f;
            const float tread = 0.18f;
            const float thickness = 0.03f;
            const float reach = radius + KinematicMotor.Skin;
            Vector3 carry = Vector3.back * 0.06f;
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(12f, 1f, 12f));
            floor.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            CreateBox(new(edge + 2f, 0.5f * tread, 0f), new(4f, tread, 12f)).transform.SetParent(floor.transform, true);
            Transform beam = CreateBox(Vector3.zero, new(6f, 0.5f, thickness)).transform;
            beam.SetParent(floor.transform, true);
            CreateBox(new(0f, 1.5f, -0.964f), new(4f, 3f, 1f));
            List<string> wrong = new();
            int passed = 0, stopped = 0, rows = 0;

            foreach (Vector3 walk in new[] { new Vector3(0.105f, 0f, 0.208f), new Vector3(0.06f, 0f, 0.14f), new Vector3(0.14f, 0f, 0.14f) })
            {
                for (int k = 0; k < 40; k++)
                {
                    float under = 1.86f + 0.002f * k;

                    for (int j = 0; j < 30; j++)
                    {
                        float front = 0.02f * j;
                        rows++;
                        floor.transform.position = Vector3.down * 0.5f;
                        beam.localPosition = new(0f, under + 0.25f + 0.5f, front + 0.5f * thickness);
                        Physics.SyncTransforms();
                        MovementSimulation rider = new(new KinematicMotor(PhysicsScene, radius, Height, Vector3.up * Foot), Vector3.down * 20f);
                        rider.Simulate(deltaTime);
                        floor.transform.position += carry;
                        Physics.SyncTransforms();
                        rider.BeginPhase(TestPhase.Endless(Vector3.forward, walk.z / deltaTime, GravityMode.Ignore, true));
                        rider.AddImpulse(Vector3.right * (walk.x / deltaTime));
                        MovementResult result = rider.Simulate(deltaTime, carryDisplacements: new[] { carry });
                        Vector3 end = rider.Position - carry;

                        // The head on its way: the round bottom rolls up over the edge from where it first touches.
                        float least = float.PositiveInfinity;

                        for (int i = 0; i <= 2000; i++)
                        {
                            Vector3 at = walk * (i / 2000f);
                            least = Mathf.Min(least, GetGap(at.x, GetCenter(at.x), at.z));
                        }

                        float endGap = GetGap(end.x, end.y - 0.5f * Height + radius, end.z);
                        bool isThrough = Mathf.Abs(end.x - walk.x) < 1e-3f && Mathf.Abs(end.z - walk.z) < 1e-3f && !result.IntentBlocked;

                        if (least > KinematicMotor.Skin + 5e-4f)
                        {
                            passed++;

                            if (!isThrough)
                            {
                                wrong.Add($"walk {walk.x} {walk.z}, beam at {under:F3} from {front:F2}: clear by {least * 1000f:F2} mm but stopped at {end.x:F4} {end.z:F4}");
                            }
                        }
                        else if (least < -5e-4f)
                        {
                            stopped++;

                            if (isThrough || endGap < -5e-4f)
                            {
                                wrong.Add($"walk {walk.x} {walk.z}, beam at {under:F3} from {front:F2}: {-least * 1000f:F2} mm into it, but at {end.x:F4} {end.z:F4}, gap at the end {endGap * 1000f:F2} mm");
                            }
                        }

                        // From the middle of the head to the beam, less the radius.
                        float GetGap(float x, float bottom, float z)
                        {
                            float dz = Mathf.Max(front - z, 0f, z - front - thickness);
                            float dy = under - (bottom + Height - 2f * radius);
                            return dy > 0f || dz > 0f ? new Vector2(dz, Mathf.Max(dy, 0f)).magnitude - radius : dy - radius;
                        }
                    }
                }
            }

            TestContext.WriteLine($"{passed} pass, {stopped} stopped, {rows - passed - stopped} within the skin, {wrong.Count} wrong");
            Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(30)));

            // The middle of the round bottom: on the floor in its skin, then rolling up over the edge.
            float GetCenter(float x)
            {
                float apart = edge - x;
                return apart > reach ? reach : Mathf.Max(reach, tread + Mathf.Sqrt(Mathf.Max(0f, reach * reach - apart * apart)));
            }
        }
    }
}
