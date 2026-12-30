using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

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

        /// <summary>
        /// A character that cannot step still keeps to the ground over a crest, onto a slope that goes down from there, as fast as
        /// it runs, also over one of two faces, and no higher than it would rest there. But the ground does not lead it down a drop or
        /// across a gap, also not onto a slope that goes on from below a drop: it leaves the ground at the edge.
        /// </summary>
        [Test, Pairwise]
        public void Crest_IsFollowed_WithoutStepping(
            [Values("20", "30", "45", "50", "20 then 45", "up 45 then down 45", "20 shelf 45 back to 20", "drop 200 mm", "drop 80 mm", "gap 180 mm onto 45", "drop 150 mm onto 45")]
            string course, [Values(30, 50, 60)] int rate, [Values] bool isMesh, [Values(7f, 18f)] float speed)
        {
            (Vector3 start, float degrees, float length)[] faces = CreateCourse(course, isMesh, null, out Mesh mesh, out float edge);
            bool isCrest = !course.Contains("mm");
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, Radius, Height, new(-3f, Foot, 0f), new KinematicMotorSettings { StepHeight = 0f }),
                Gravity);
            MovementInput input = new() { Move = Vector3.right, Speed = speed };
            float deltaTime = 1f / rate;
            int airborne = 0;
            simulation.Simulate(deltaTime, input);
            float flat = simulation.Position.y;
            float lowest = float.PositiveInfinity;
            float highest = float.NegativeInfinity;

            for (int i = 0; i < 2 * rate && simulation.Position.x < 4f; i++)
            {
                simulation.Simulate(deltaTime, input);
                Vector3 at = simulation.Position;
                highest = Mathf.Max(highest, at.y - flat - GetRestingHeight(faces, at.x));

                // Before it leaves, it may roll over the edge on its round bottom, no lower.
                if (simulation.IsGrounded && airborne == 0 && at.x > edge)
                {
                    float reach = Radius + KinematicMotor.Skin;
                    float beyond = at.x - edge;
                    lowest = Mathf.Min(lowest, at.y - flat - (Mathf.Sqrt(Mathf.Max(0f, reach * reach - beyond * beyond)) - reach));
                }

                airborne += simulation.IsGrounded ? 0 : 1;
            }

            Object.Destroy(mesh);

            if (isCrest)
            {
                Assert.AreEqual(0, airborne);
                Assert.Greater(simulation.Position.x, 3f);
                Assert.Less(highest, 0.01f, "m over where it would rest");
            }
            else
            {
                Assert.Greater(airborne, 0, "no slope from here");
                Assert.Greater(lowest, -1e-3f, "m below the edge before it left the ground");
            }
        }

        /// <summary>The same on a platform that moves, also one that goes down.</summary>
        [Test]
        public void Crest_IsFollowed_OnAMovingPlatform([Values("ahead", "back", "down")] string motion, [Values(30, 60)] int rate)
        {
            GameObject platform = new("Platform");
            SceneManager.MoveGameObjectToScene(platform, Scene);
            CreateCourse("30", false, platform.transform, out _, out _);
            MovementSimulation simulation = new(new KinematicMotor(PhysicsScene, Radius, Height, new(-3f, Foot, 0f), new KinematicMotorSettings { StepHeight = 0f }),
                Gravity);
            MovementInput input = new() { Move = Vector3.right, Speed = 18f };
            Vector3 velocity = motion == "ahead" ? Vector3.right * 3f : motion == "back" ? Vector3.left * 3f : Vector3.down * 6f;
            float deltaTime = 1f / rate;
            Vector3[] carry = new Vector3[1];
            int airborne = 0;
            simulation.Simulate(deltaTime, input);

            for (int i = 0; i < 2 * rate && simulation.Position.x - platform.transform.position.x < 4f; i++)
            {
                carry[0] = velocity * deltaTime;
                platform.transform.position += carry[0];
                Physics.SyncTransforms();
                simulation.Simulate(deltaTime, input, carry);
                airborne += simulation.IsGrounded ? 0 : 1;
            }

            Assert.AreEqual(0, airborne);
            Assert.Greater(simulation.Position.x - platform.transform.position.x, 3f);
        }

        /// <summary>
        /// Also where it gets past all of it in one tick, the ground does not lead it across a gap on the way or down a drop. Past a
        /// peak only as a mesh: the end of the box going up would fill the gap.
        /// </summary>
        [TestCase("gap 300 mm before 45", false)]
        [TestCase("gap 300 mm before 45", true)]
        [TestCase("gap 220 mm past a crest", false)]
        [TestCase("gap 220 mm past a crest", true)]
        [TestCase("gap 220 mm past a peak", true)]
        [TestCase("gap 166 mm past a crest", false)]
        [TestCase("gap 166 mm past a crest", true)]
        [TestCase("gap 116 mm on 45", false)]
        [TestCase("gap 116 mm on 45", true)]
        [TestCase("drop 20 mm", false)]
        [TestCase("drop 20 mm", true)]
        [TestCase("drop 20 mm within 45", false)]
        [TestCase("drop 20 mm within 45", true)]
        public void Crest_DoesNotLeadAcrossAGap_InOneTick(string course, bool isMesh)
        {
            MovementResult result = MoveOnce(course, isMesh, out float across, out float way);

            Assert.IsNull(result.Support, "on the ground");
            Assert.Greater(across, 0.9f * way, "m across");
        }

        /// <summary>
        /// A crest of several faces is followed in one tick too: with a level shelf among them, with a hollow just before, or at the
        /// top of a slope that goes up. In the hollow it is known from the face it stood on that the ground goes on.
        /// </summary>
        [Test]
        public void Crest_IsFollowed_InOneTick([Values("20 shelf 45 back to 20", "hollow after 39", "v 45 then down 45", "up 20 then down 45")] string course,
            [Values] bool isMesh)
        {
            MovementResult result = MoveOnce(course, isMesh, out float across, out float way);

            Assert.IsNotNull(result.Support, "on the ground");
            Assert.Greater(across, 0.9f * way, "m across");
        }

        /// <summary>One tick across the course from where it stands, as far as it would go across with nothing in the way.</summary>
        private MovementResult MoveOnce(string course, bool isMesh, out float across, out float way)
        {
            CreateCourse(course, isMesh, null, out Mesh mesh, out _);
            float reach = Radius + KinematicMotor.Skin;
            float lift = Height * 0.5f - Radius;
            Vector3 start = new(0f, Foot, 0f);
            float speed = 18f;
            int rate = 30;

            switch (course)
            {
                case "gap 220 mm past a crest" or "gap 220 mm past a peak" or "gap 166 mm past a crest":
                    // On the corner. Then where a gap 235 mm along the slope would fit between rays 179 mm apart across.
                    start = new(0.15f, (course.Contains("peak") ? 0.5f : 0f) + Mathf.Sqrt(reach * reach - 0.15f * 0.15f) + lift, 0f);
                    speed = course.Contains("166") ? 14.7f : 18f;
                    break;
                case "drop 20 mm":
                    speed = 7f;
                    rate = 60;
                    break;
                case "gap 116 mm on 45":
                    // 8 mm above where it would rest, as near as it still stands.
                    start = new(0.286378f, -0.286378f + reach * Mathf.Sqrt(2f) + lift + 0.008f, 0f);
                    speed = 11.34f;
                    break;
                case "drop 20 mm within 45":
                    start.x = -0.005f;
                    speed = 15f;
                    break;
                case "20 shelf 45 back to 20" or "v 45 then down 45":
                    start.x = -0.005f;
                    speed = 16.5f;
                    break;
                case "hollow after 39":
                    // 8 mm above where it would rest on the first face, touching it at x = 0.
                    start = new(0.253001f, 0.824252f, 0f);
                    speed = 7.2f;
                    break;
                case "up 20 then down 45":
                    float tilt = 20f * Mathf.Deg2Rad;
                    start = new(-0.25f, 0.5f - 0.25f * Mathf.Tan(tilt) + reach / Mathf.Cos(tilt) + lift + 0.001f, 0f);
                    break;
            }

            KinematicMotor motor = new(PhysicsScene, Radius, Height, start, new KinematicMotorSettings { StepHeight = 0f });

            // Not where it hovers: a tick would take it down.
            if (course is not ("gap 116 mm on 45" or "hollow after 39"))
            {
                Assert.IsNotNull(motor.Move(new MovementRequest(), DeltaTime).Support, "on the ground at the start");
                start = motor.Position;
            }

            way = speed / rate;
            MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed }, 1f / rate);
            across = motor.Position.x - start.x;
            Object.Destroy(mesh);
            return result;
        }

        /// <summary>
        /// The faces of a course across x: where each begins, how steeply it goes down and how long it is. The upper floor ends at
        /// <paramref name="edge"/>.
        /// </summary>
        private (Vector3 start, float degrees, float length)[] CreateCourse(string course, bool isMesh, Transform parent, out Mesh mesh, out float edge)
        {
            edge = course is "up 45 then down 45" or "gap 220 mm past a peak" ? -0.5f : course == "up 20 then down 45" ? -0.5f / Mathf.Tan(20f * Mathf.Deg2Rad) : 0f;
            (Vector3, float, float) floor = (new Vector3(-10f, 0f, 0f), 0f, 10f + edge);
            float angle = 20f * Mathf.Deg2Rad;
            (Vector3 start, float degrees, float length)[] faces = course switch
            {
                "20 then 45" => new[] { floor, (Vector3.zero, 20f, 0.25f / Mathf.Cos(angle)), (new Vector3(0.25f, -0.25f * Mathf.Tan(angle), 0f), 45f, 20f) },
                "drop 200 mm" => new[] { floor, (Vector3.down * 0.2f, 0f, 20f) },
                "drop 80 mm" => new[] { floor, (Vector3.down * 0.08f, 0f, 20f) },
                "gap 180 mm onto 45" => new[] { floor, (new Vector3(0.18f, -0.18f, 0f), 45f, 20f) },
                "drop 150 mm onto 45" => new[] { floor, (Vector3.down * 0.15f, 45f, 20f) },
                "up 45 then down 45" => new[] { floor, (Vector3.left * 0.5f, -45f, 0.5f / Mathf.Cos(45f * Mathf.Deg2Rad)), (Vector3.up * 0.5f, 45f, 20f) },
                "gap 220 mm past a crest" => new[] { floor, (Vector3.zero, 45f, 0.24f / Mathf.Cos(45f * Mathf.Deg2Rad)), (new Vector3(0.46f, -0.46f, 0f), 45f, 20f) },
                "gap 166 mm past a crest" => new[] { floor, (Vector3.zero, 45f, 0.18f / Mathf.Cos(45f * Mathf.Deg2Rad)), (new Vector3(0.346f, -0.346f, 0f), 45f, 20f) },
                "gap 220 mm past a peak" => new[]
                {
                    floor, (Vector3.left * 0.5f, -45f, 0.5f / Mathf.Cos(45f * Mathf.Deg2Rad)), (Vector3.up * 0.5f, 45f, 0.24f / Mathf.Cos(45f * Mathf.Deg2Rad)),
                    (new Vector3(0.46f, 0.04f, 0f), 45f, 20f),
                },
                "gap 300 mm before 45" => new[] { floor, (Vector3.right * 0.3f, 45f, 20f) },
                "gap 116 mm on 45" => new[] { (new Vector3(-2f, 2f, 0f), 45f, 2.131f * Mathf.Sqrt(2f)), (new Vector3(0.247f, -0.255f, 0f), 45f, 20f) },
                "drop 20 mm within 45" => new[]
                {
                    floor, (Vector3.zero, 45f, 0.08f * Mathf.Sqrt(2f)), (new Vector3(0.08f, -0.1f, 0f), 45f, 0.08f * Mathf.Sqrt(2f)),
                    (new Vector3(0.16f, -0.18f, 0f), Mathf.Atan(0.5f) * Mathf.Rad2Deg, 0.04f * Mathf.Sqrt(1.25f)), (new Vector3(0.2f, -0.2f, 0f), 45f, 20f),
                },
                "20 shelf 45 back to 20" => CreateShelf(floor),
                "hollow after 39" => new[]
                {
                    (new Vector3(-2f, 1.6f, 0f), Mathf.Atan(0.8f) * Mathf.Rad2Deg, 2.05f * Mathf.Sqrt(1.64f)),
                    (new Vector3(0.05f, -0.04f, 0f), Mathf.Atan(0.5f) * Mathf.Rad2Deg, 0.02f * Mathf.Sqrt(1.25f)),
                    (new Vector3(0.07f, -0.05f, 0f), Mathf.Atan(1.1f) * Mathf.Rad2Deg, 20f),
                },
                "v 45 then down 45" => new[]
                {
                    floor, (Vector3.zero, 45f, 0.095f * Mathf.Sqrt(2f)), (new Vector3(0.095f, -0.095f, 0f), -45f, 0.075f * Mathf.Sqrt(2f)),
                    (new Vector3(0.17f, -0.02f, 0f), 45f, 20f),
                },
                "up 20 then down 45" => new[]
                {
                    floor, (Vector3.left * (0.5f / Mathf.Tan(20f * Mathf.Deg2Rad)), -20f, 0.5f / Mathf.Sin(20f * Mathf.Deg2Rad)), (Vector3.up * 0.5f, 45f, 20f),
                },
                "drop 20 mm" => new[] { floor, (Vector3.down * 0.02f, 0f, 20f) },
                _ => new[] { floor, (Vector3.zero, float.Parse(course), 20f) },
            };
            mesh = null;

            if (isMesh)
            {
                Vector3[] vertices = new Vector3[faces.Length * 4];
                int[] triangles = new int[faces.Length * 6];

                for (int i = 0; i < faces.Length; i++)
                {
                    Vector3 end = faces[i].start + Quaternion.Euler(0f, 0f, -faces[i].degrees) * Vector3.right * faces[i].length;
                    vertices[i * 4] = faces[i].start + Vector3.back * 4f;
                    vertices[i * 4 + 1] = faces[i].start + Vector3.forward * 4f;
                    vertices[i * 4 + 2] = end + Vector3.forward * 4f;
                    vertices[i * 4 + 3] = end + Vector3.back * 4f;
                    int[] quad = { 0, 1, 2, 0, 2, 3 };

                    for (int k = 0; k < 6; k++)
                    {
                        triangles[i * 6 + k] = i * 4 + quad[k];
                    }
                }

                mesh = new() { vertices = vertices, triangles = triangles };
                GameObject ground = new("Ground");
                SceneManager.MoveGameObjectToScene(ground, Scene);
                ground.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            else
            {
                foreach ((Vector3 start, float degrees, float length) in faces)
                {
                    Quaternion down = Quaternion.Euler(0f, 0f, -degrees);
                    CreateBox(start + down * new Vector3(length * 0.5f, -0.5f, 0f), new(length, 1f, 8f), down).transform.SetParent(parent, true);
                }
            }

            Physics.SyncTransforms();
            return faces;
        }

        /// <summary>Down 20 degrees for 20 mm across, level, down 45 degrees back to the first slope and on along it.</summary>
        private static (Vector3 start, float degrees, float length)[] CreateShelf((Vector3 start, float degrees, float length) floor)
        {
            float slope = Mathf.Tan(20f * Mathf.Deg2Rad);
            float shelf = -0.02f * slope;
            float meet = (0.2f + shelf) / (1f - slope);
            return new[]
            {
                floor, (Vector3.zero, 20f, 0.02f / Mathf.Cos(20f * Mathf.Deg2Rad)), (new Vector3(0.02f, shelf, 0f), 0f, 0.18f),
                (new Vector3(0.2f, shelf, 0f), 45f, (meet - 0.2f) * Mathf.Sqrt(2f)), (new Vector3(meet, -meet * slope, 0f), 20f, 20f),
            };
        }

        /// <summary>How much higher than on the flat the centre rests at x, on a face or on the end of one.</summary>
        private static float GetRestingHeight((Vector3 start, float degrees, float length)[] faces, float x)
        {
            float reach = Radius + KinematicMotor.Skin;
            float highest = float.NegativeInfinity;

            foreach ((Vector3 start, float degrees, float length) in faces)
            {
                float angle = degrees * Mathf.Deg2Rad;
                Vector3 end = start + new Vector3(Mathf.Cos(angle), -Mathf.Sin(angle), 0f) * length;

                // On the face the round bottom touches it that far behind the centre.
                float touch = x - reach * Mathf.Sin(angle);

                if (touch >= start.x && touch <= end.x)
                {
                    highest = Mathf.Max(highest, start.y - (touch - start.x) * Mathf.Tan(angle) + reach * Mathf.Cos(angle));
                }

                foreach (Vector3 corner in new[] { start, end })
                {
                    if (Mathf.Abs(x - corner.x) <= reach)
                    {
                        highest = Mathf.Max(highest, corner.y + Mathf.Sqrt(reach * reach - (x - corner.x) * (x - corner.x)));
                    }
                }
            }

            return highest - reach;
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
