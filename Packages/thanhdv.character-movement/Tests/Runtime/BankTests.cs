using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Ground that leads down beside a bank too steep to stand on. The way leads to +x, the bank rises to +z from z = 1.</summary>
    public class BankTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float DeltaTime = 0.02f;
        private const float Tread = 0.31f;
        private const float Rise = 0.17f;
        private const float StairGrade = -Rise / Tread;

        /// <summary>No player sees less than this in one tick.</summary>
        private const float MaxPush = 0.01f;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);

        private readonly List<Object> resources = new();

        [TearDown]
        public void DestroyResources()
        {
            resources.ForEach(Object.DestroyImmediate);
            resources.Clear();
        }

        private void CreateStairs(float rise = Rise, float tread = Tread, int count = 60)
        {
            CreateBox(new(-10f, -2f, 0f), new(20f, 4f, 10f));

            for (int i = 0; i < count; i++)
            {
                CreateBox(new((i + 0.5f) * tread, -rise * (i + 1) - 2f, 0f), new(tread, 4f, 10f));
            }
        }

        private void CreateRamp(float grade)
        {
            Quaternion rotation = Quaternion.FromToRotation(Vector3.right, new(1f, grade, 0f));
            CreateBox(rotation * Vector3.down * 0.5f, new(80f, 1f, 10f), rotation);
        }

        private static Vector3 GetBankNormal(float angle, float grade, out Vector3 along)
        {
            along = new Vector3(1f, grade, 0f).normalized;
            return Quaternion.AngleAxis(-angle, along) * Vector3.Cross(Vector3.forward, along);
        }

        private static float GetGapToBank(Vector3 position, float angle, float grade)
        {
            Vector3 lowerCenter = position + Vector3.down * (Height * 0.5f - Radius);
            return Vector3.Dot(lowerCenter - Vector3.forward, GetBankNormal(angle, grade, out _)) - Radius;
        }

        private void CreateBank(float angle, float grade, float width = 80f)
        {
            Vector3 normal = GetBankNormal(angle, grade, out Vector3 along);
            CreateBox(Vector3.forward - normal * 0.25f, new(width, 0.5f, 40f), Quaternion.LookRotation(Vector3.Cross(along, normal), normal));
        }

        /// <summary>A flat face through the point. Its two triangles meet there.</summary>
        private static void AddFace(List<Vector3> vertices, List<int> triangles, Vector3 point, Quaternion rotation)
        {
            int first = vertices.Count;
            vertices.Add(point + rotation * new Vector3(-4f, 0f, -4f));
            vertices.Add(point + rotation * new Vector3(-4f, 0f, 4f));
            vertices.Add(point + rotation * new Vector3(4f, 0f, 4f));
            vertices.Add(point + rotation * new Vector3(4f, 0f, -4f));
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }

        private void CreateMesh(Vector3[] vertices, int[] triangles)
        {
            Mesh mesh = new() { vertices = vertices, triangles = triangles };
            resources.Add(mesh);
            GameObject go = new("Mesh");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            Physics.SyncTransforms();
        }

        /// <summary>
        /// A floor at height zero, and banks that hold the capsule where its skin is <paramref name="gap"/> above that floor. Returns that
        /// position. Each bank is an angle and the direction that it faces.
        /// </summary>
        private Vector3 CreateFloorBetweenBanks(float gap, bool oneCollider, params (float Angle, float Yaw)[] banks)
        {
            return CreateFloorBetweenBanks(gap, Quaternion.identity, oneCollider, banks);
        }

        private Vector3 CreateFloorBetweenBanks(float gap, Quaternion floor, bool oneCollider, params (float Angle, float Yaw)[] banks)
        {
            List<Vector3> vertices = new();
            List<int> triangles = new();
            Vector3 lowerCenter = Vector3.up * (Radius + KinematicMotor.Skin + gap);

            void Add(Vector3 point, Quaternion rotation)
            {
                if (oneCollider)
                {
                    AddFace(vertices, triangles, point, rotation);
                }
                else
                {
                    CreateBox(point - rotation * Vector3.up * 0.5f, new(8f, 1f, 8f), rotation);
                }
            }

            Add(lowerCenter - Vector3.up * gap - floor * Vector3.up * (Radius + KinematicMotor.Skin), floor);

            foreach ((float angle, float yaw) in banks)
            {
                Quaternion rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(angle, 0f, 0f);
                Add(lowerCenter - rotation * Vector3.up * (Radius + KinematicMotor.Skin), rotation);
            }

            if (oneCollider)
            {
                CreateMesh(vertices.ToArray(), triangles.ToArray());
            }

            return lowerCenter + Vector3.up * (Height * 0.5f - Radius);
        }

        /// <summary>Stairs beside a bank that bends at one place, from there on by <paramref name="turn"/> away from the way or towards it.</summary>
        private void CreateStairsBesideBentBank(float bend, float turn)
        {
            CreateStairs();
            List<Vector3> vertices = new();

            foreach (float x in new[] { -6f, bend, 10f })
            {
                foreach (float z in new[] { -0.6f, 2f })
                {
                    vertices.Add(new(x, z * Mathf.Tan(55f * Mathf.Deg2Rad), 1f + z + Mathf.Max(0f, x - bend) * turn));
                }
            }

            CreateMesh(vertices.ToArray(), new[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 });
        }

        /// <summary>One collider for the hills and the bank, so a cast reports only one of them.</summary>
        private void CreateHills(float cell, float phase, float angle)
        {
            CreateTerrain(cell, angle, x => -0.3f * x + (cell < 1f ? 0.25f * Mathf.Sin(x * 2f + phase) : 0.5f * Mathf.Sin(x * 0.7f + phase)));
        }

        private void CreateTerrain(float cell, float angle, System.Func<float, float> getHeight)
        {
            const int Size = 129;
            TerrainData data = new() { heightmapResolution = Size, size = new((Size - 1) * cell, 60f, (Size - 1) * cell) };
            resources.Add(data);
            float[,] heights = new float[Size, Size];

            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float bank = Mathf.Max(0f, (z - 64) * cell - 1f) * Mathf.Tan(angle * Mathf.Deg2Rad);
                    heights[z, x] = (30f + getHeight((x - 32) * cell) + bank) / 60f;
                }
            }

            data.SetHeights(0, 0, heights);
            GameObject go = new("Hills");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = new(-32f * cell, -30f, -64f * cell);
            go.AddComponent<TerrainCollider>().terrainData = data;
            Physics.SyncTransforms();
        }

        private MovementSimulation CreateStanding(float x, float z)
        {
            Vector3 above = new(x, 6f, z);
            Assert.IsTrue(PhysicsScene.SphereCast(above, Radius, Vector3.down, out RaycastHit hit, 20f), "setup: ground below");
            Vector3 position = above + Vector3.down * (hit.distance - KinematicMotor.Skin - Height * 0.5f + Radius);
            return new(new(PhysicsScene, Radius, Height, position), Gravity);
        }

        /// <summary>Degrees from the way ahead towards the bank.</summary>
        private static Vector3 Heading(float angle)
        {
            return Quaternion.Euler(0f, -angle, 0f) * Vector3.right;
        }

        /// <summary>Walks towards the bank and checks every tick for support and against a push away from the bank.</summary>
        private void AssertFollowsGround(float heading, bool sprint, int ticks = 80, Vector3 carry = default)
        {
            Vector3[] carries = carry == Vector3.zero ? null : new[] { carry };

            for (int start = 0; start < 6; start++)
            {
                MovementSimulation simulation = CreateStanding(-1.2f - start * 0.057f, -0.1f);
                MovementInput input = new() { Move = Heading(heading), Speed = sprint ? 7f : 4f };
                float first = simulation.Position.x;

                for (int tick = 0; tick < ticks; tick++)
                {
                    float z = simulation.Position.z;

                    simulation.Simulate(DeltaTime, input, carries);

                    string where = $"start {start}, tick {tick}, at {simulation.Position:F3}";
                    Assert.IsTrue(simulation.IsGrounded, where);
                    Assert.Greater(simulation.Position.z - z, -MaxPush, where);
                }

                Assert.Greater(simulation.Position.x, first + 1.5f, $"start {start}: does not get ahead");
            }
        }

        [Test]
        public void Stairs_AreDescended_WithoutAPush([Values(52f, 60f, 75f)] float angle, [Values(5f, 25f, 45f)] float heading, [Values] bool sprint)
        {
            CreateStairs();
            CreateBank(angle, StairGrade);

            AssertFollowsGround(heading, sprint);
        }

        /// <summary>On steep stairs a wide capsule rests on an edge several treads above the one below its middle.</summary>
        [Test, Pairwise]
        public void SteepStairs_AreDescended_WithoutAPush(
            [Values("0.2 0.222 0.4 0.3 30", "0.2 0.222 0.4 0.3 50", "0.2 0.222 0.4 0.3 120", "0.22 0.245 0.4 0.3 30", "0.18 0.2 0.4 0.3 60", "0.25 0.245 0.5 0.35 50", "0.31 0.245 0.3 0.3 30", "0.17 0.2 0.3 0.3 50", "0.19 0.175 0.43 0.4 103",
                "0.2 0.23 0.4 0.3 50", "0.2 0.247 0.4 0.3 50", "0.2 0.286 0.4 0.3 50", "0.2 0.286 0.5 0.3 50")] string stairs,
            [Values(52f, 60f, 75f)] float angle,
            [Values(0f, 25f, 45f)] float heading,
            [Values] bool sprint)
        {
            float[] values = System.Array.ConvertAll(stairs.Split(' '), value => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
            (float tread, float rise, float radius, float stepHeight, float rate) = (values[0], values[1], values[2], values[3], values[4]);
            CreateStairs(rise, tread);
            CreateBank(angle, -rise / tread);

            AssertDescends(heading, rate, sprint, radius, stepHeight);
        }

        /// <summary>Six walks that start a little apart. They keep the ground and get ahead as far as on an open floor, and nothing pushes them.</summary>
        private void AssertDescends(float heading, float rate, bool sprint, float radius = Radius, float stepHeight = 0.3f, float maxPush = MaxPush, float progress = 0.95f)
        {
            Collider[] hits = new Collider[1];
            Vector3 inside = Vector3.up * (Height * 0.5f - radius);

            for (int start = 0; start < 6; start++)
            {
                Vector3 position = new(-1.2f - start * 0.057f, Height * 0.5f + KinematicMotor.Skin, -0.4f);
                MovementSimulation simulation = new(new(PhysicsScene, radius, Height, position, new() { StepHeight = stepHeight }), Gravity);
                float speed = 0f;
                float free = 0f;

                for (int tick = 0; tick < rate * 1.2f; tick++)
                {
                    float z = simulation.Position.z;
                    speed = Mathf.Min(speed + 50f / rate, sprint ? 7f : 4f);
                    free += speed / rate;

                    simulation.Simulate(1f / rate, new() { Move = Heading(heading), Speed = sprint ? 7f : 4f });

                    string where = $"start {start}, tick {tick}, at {simulation.Position:F3}";
                    Assert.IsTrue(simulation.IsGrounded, where);
                    Assert.Greater(simulation.Position.z - z, -maxPush, where);
                    Assert.AreEqual(0, PhysicsScene.OverlapCapsule(simulation.Position - inside, simulation.Position + inside, radius - 1e-3f, hits, ~0, QueryTriggerInteraction.Ignore), where);
                }

                Assert.Greater(simulation.Position.x, position.x + progress * free * Mathf.Cos(heading * Mathf.Deg2Rad), $"start {start}: does not get ahead");
            }
        }

        /// <summary>The treads end in the air before they reach the bank. The capsule rests on their ends.</summary>
        [Test, Pairwise]
        public void Stairs_ThatEndBesideTheBank_AreDescended_WithoutAPush(
            [Values("0.6", "0.7", "0.8 0.6", "0.6 1.5", "1.5 1.5 0.7")] string ends, [Values(60f, 75f)] float angle, [Values(15f, 45f)] float heading, [Values(30f, 50f, 120f)] float rate)
        {
            float[] z = System.Array.ConvertAll(ends.Split(' '), value => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
            CreateBox(new(-10f, -2f, 0f), new(20f, 4f, 10f));

            for (int i = 0; i < 60; i++)
            {
                CreateBox(new((i + 0.5f) * Tread, -Rise * (i + 1) - 2f, z[i % z.Length] - 5f), new(Tread, 4f, 10f));
            }

            CreateBank(angle, StairGrade);

            // Where the treads end is only seen when the rays reach them, so the guide comes late where that differs.
            AssertDescends(heading, rate, true, maxPush: z.Length > 1 ? 0.015f : MaxPush);
        }

        /// <summary>As high as a sloped kerb: rays level with the capsule pass over it, since it leads down with the stairs.</summary>
        [Test, Pairwise]
        public void Stairs_BesideALowBank_AreDescended_WithoutAPush([Values(0.25f, 0.4f)] float height, [Values(52f, 60f, 75f)] float angle, [Values(0f, 15f)] float heading, [Values(30f, 50f, 120f)] float rate)
        {
            CreateStairs();
            Vector3 normal = GetBankNormal(angle, StairGrade, out Vector3 along);
            Vector3 foot = Vector3.forward;
            Vector3 top = foot + new Vector3(0f, height, height * normal.y / -normal.z);
            Vector3 back = top + Vector3.forward * 5f;
            CreateMesh(
                new[] { foot - along * 5f, foot + along * 40f, top + along * 40f, top - along * 5f, back + along * 40f, back - along * 5f },
                new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2, 3, 2, 4, 3, 4, 5, 3, 4, 2, 3, 5, 4 });

            // The steep low one is walked over, which takes a little of the speed.
            AssertDescends(heading, rate, true, progress: height < 0.3f && angle > 70f ? 0.94f : 0.95f);
        }

        /// <summary>A gap in the floor beside a bank, so narrow that the round bottom hardly sinks into it.</summary>
        [Test, Pairwise]
        public void Notch_BesideABank_IsNotSteeredAround([Values(0f, 10f, 25f, 40f, -10f, -25f, -40f)] float slope, [Values(0.06f, 0.1f)] float width, [Values(30f, 50f, 120f)] float rate, [Values] bool hasSides)
        {
            Quaternion rotation = Quaternion.AngleAxis(slope, Vector3.forward);
            Vector3 normal = rotation * Quaternion.AngleAxis(-60f, Vector3.right) * Vector3.up;

            void Create(float from, float to, float end)
            {
                CreateBox(rotation * new Vector3((from + to) * 0.5f, -0.5f, end - 2f), new(to - from, 1f, 4f), rotation);
            }

            void CreateTop(float from, float to, float end)
            {
                CreateMesh(new[] { rotation * new Vector3(from, 0f, end - 4f), rotation * new Vector3(from, 0f, end), rotation * new Vector3(to, 0f, end), rotation * new Vector3(to, 0f, end - 4f) }, new[] { 0, 1, 2, 0, 2, 3 });
            }

            System.Action<float, float, float> createWide = hasSides ? Create : CreateTop;
            createWide(-10f, 0f, 2f);
            Create(0f, width, 0f);
            createWide(width, 10f, 2f);
            CreateBox(Vector3.forward * 0.6f - normal * 0.25f, new(20f, 0.5f, 8f), Quaternion.LookRotation(Vector3.Cross(rotation * Vector3.right, normal), normal));

            for (int start = 0; start < 6; start++)
            {
                float x = -1.2f - start * 0.057f;
                float y = x * Mathf.Tan(slope * Mathf.Deg2Rad) + (Radius + KinematicMotor.Skin) / Mathf.Cos(slope * Mathf.Deg2Rad) + Height * 0.5f - Radius;
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, new(x, y, 0.3f)), Gravity);

                for (int tick = 0; tick < 0.5f * rate; tick++)
                {
                    simulation.Simulate(1f / rate, new() { Move = Vector3.right, Speed = 7f });
                    Assert.AreEqual(0.3f, simulation.Position.z, 1e-3f, $"start {start}, tick {tick}, at {simulation.Position:F3}");
                    Assert.IsTrue(simulation.IsGrounded, $"start {start}, tick {tick}, at {simulation.Position:F3}");
                }
            }
        }

        /// <summary>Up a step the capsule gets away from the bank by itself.</summary>
        [Test]
        public void StepUp_BesideABank_IsNotSteered([Values(0.1f, 0.15f, 0.29f)] float rise)
        {
            CreateBox(new(-10f, -0.5f, 0f), new(20.4f, 1f, 20f));
            CreateBox(new(10.2f, rise - 0.5f, 0f), new(20f, 1f, 20f));
            CreateBank(60f, 0f);
            MovementSimulation simulation = CreateStanding(-0.4f, 0.4f);

            for (int tick = 0; GetGapToBank(simulation.Position, 60f, 0f) > 0.09f; tick++)
            {
                Vector3 before = simulation.Position;
                simulation.Simulate(DeltaTime, new() { Move = Heading(30f), Speed = 4f });
                Vector3 way = Vector3.ProjectOnPlane(simulation.Position - before, Vector3.up);
                Assert.Less(Vector3.Angle(Heading(30f), way), 0.5f, $"tick {tick}, at {simulation.Position:F3}");
            }
        }

        /// <summary>The bank goes on, the stairs do not: past their last edge there is nothing to keep to.</summary>
        [Test, Pairwise]
        public void SteepStairs_ThatEnd_AreLeft([Values(1, 2, 3, 5, 8)] int count, [Values(30f, 60f)] float rate, [Values(0f, 25f)] float heading, [Values] bool withBank,
            [Values] bool isWide)
        {
            // Wide on stairs of 55 degrees, it rests on edges several treads above the one below its middle.
            float steepTread = isWide ? 0.2f : 0.17f;
            float steepRise = isWide ? 0.286f : 0.2f;
            float radius = isWide ? 0.5f : Radius;
            CreateStairs(steepRise, steepTread, count);

            if (withBank)
            {
                CreateBank(60f, -steepRise / steepTread);
            }

            MovementSimulation simulation = new(new(PhysicsScene, radius, Height, new(-1.2f, Height * 0.5f + KinematicMotor.Skin, -0.4f)), Gravity);
            float end = count * steepTread + radius + KinematicMotor.Skin;

            for (int tick = 0; tick < rate; tick++)
            {
                simulation.Simulate(1f / rate, new() { Move = Heading(heading), Speed = 7f });
                Assert.IsFalse(simulation.IsGrounded && simulation.Position.x > end, $"tick {tick}, at {simulation.Position:F3}");
            }

            Assert.Greater(simulation.Position.x, end, "setup: passes the edge");
        }

        [Test]
        public void Brow_IsPassed_WithoutAPush([Values(52f, 60f, 75f)] float angle, [Values(5f, 25f, 45f)] float heading, [Values] bool sprint)
        {
            CreateBox(new(-10f, -2f, 0f), new(20f, 4f, 10f));
            Quaternion rotation = Quaternion.FromToRotation(Vector3.right, new(1f, StairGrade, 0f));
            CreateBox(rotation * new Vector3(20f, -0.25f, 0f), new(40f, 0.5f, 10f), rotation);
            CreateBank(angle, StairGrade);

            AssertFollowsGround(heading, sprint);
        }

        /// <summary>A ramp as steep as stairs of 55 degrees, but without any treads, holds no wide capsule past its brow.</summary>
        [Test]
        public void SteepRamp_AsSteepAsStairs_IsNoGround([Values(0.4f, 0.5f)] float radius, [Values(30f, 60f)] float rate, [Values] bool sprint)
        {
            CreateBox(new(-10f, -2f, 0f), new(20f, 4f, 10f));
            Quaternion rotation = Quaternion.FromToRotation(Vector3.right, new(1f, -0.286f / 0.2f, 0f));
            CreateBox(rotation * new Vector3(10f, -0.5f, 0f), new(20f, 1f, 10f), rotation);
            MovementSimulation simulation = new(new(PhysicsScene, radius, Height, new(-1.2f, Height * 0.5f + KinematicMotor.Skin, -0.4f)), Gravity);
            float brow = radius + KinematicMotor.Skin;

            for (int tick = 0; tick < rate; tick++)
            {
                simulation.Simulate(1f / rate, new() { Move = Vector3.right, Speed = sprint ? 7f : 4f });
                Assert.IsFalse(simulation.IsGrounded && simulation.Position.x > brow, $"tick {tick}, at {simulation.Position:F3}");
            }

            Assert.Greater(simulation.Position.x, brow, "setup: passes the brow");
        }

        /// <summary>On stairs of 55 degrees one riser is higher than a step. The wide capsule that has kept to the treads up to there leaves the ground at it.</summary>
        [Test]
        public void SteepStairs_WithARiserTooHigh_AreLeftThere([Values(0.05f, 0.1f)] float more)
        {
            const float Tread = 0.2f;
            const float Rise = 0.286f;
            const int High = 6;
            CreateBox(new(-10f, -2f, 0f), new(20f, 4f, 10f));

            for (int i = 0; i < 30; i++)
            {
                CreateBox(new((i + 0.5f) * Tread, -Rise * (i + 1) - (i >= High ? more : 0f) - 2f, 0f), new(Tread, 4f, 10f));
            }

            MovementSimulation simulation = new(new(PhysicsScene, 0.5f, Height, new(-1.2f, Height * 0.5f + KinematicMotor.Skin, -0.4f)), Gravity);
            float riser = High * Tread;
            bool hasLeft = false;

            for (int tick = 0; tick < 60; tick++)
            {
                simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 4f });
                float x = simulation.Position.x;
                Assert.IsTrue(simulation.IsGrounded || x > riser - 0.5f, $"setup: keeps to the treads, tick {tick}, at {simulation.Position:F3}");
                hasLeft |= !simulation.IsGrounded && x > riser - 0.5f && x < riser + 0.5f;
            }

            Assert.IsTrue(hasLeft);
        }

        [Test]
        public void Hills_OfOneTerrain_AreFollowed_WithoutAPush([Values(0.25f, 1f)] float cell, [Values(0f, 2f, 4f)] float phase, [Values(15f, 35f)] float heading, [Values] bool sprint)
        {
            CreateHills(cell, phase, 60f);

            AssertFollowsGround(heading, sprint);
        }

        [Test]
        public void Brow_OfOneTerrain_IsPassed_WithoutAPush([Values(52f, 60f, 75f)] float angle, [Values(15f, 25f, 45f)] float heading, [Values] bool sprint)
        {
            CreateTerrain(0.25f, angle, x => -Mathf.Max(0f, x) * 0.667f);

            AssertFollowsGround(heading, sprint);
        }

        [Test]
        public void CarryAlongStairs_DoesNotPush([Values(15f, 35f)] float heading, [Values] bool sprint)
        {
            CreateStairs();
            CreateBank(60f, StairGrade);

            // As wind would, along the way and away from the bank.
            AssertFollowsGround(heading, sprint, 60, new(0.02f, 0f, -0.002f));
        }

        /// <summary>Where nothing leads down, or the whole way does evenly, the bank is an ordinary wall and only counts once reached.</summary>
        [Test]
        public void EvenGround_IsLeftToTheHeading_UntilTheBank([Values(0f, 0.3f, -0.3f, StairGrade)] float grade, [Values(15f, 45f)] float heading, [Values] bool sprint)
        {
            CreateRamp(grade);
            CreateBank(60f, grade);
            MovementSimulation simulation = CreateStanding(-1f, -0.3f);
            MovementInput input = new() { Move = Heading(heading), Speed = sprint ? 7f : 4f };
            Vector3 start = simulation.Position;
            bool reached = false;

            for (int tick = 0; tick < 100; tick++)
            {
                Vector3 before = simulation.Position;

                simulation.Simulate(DeltaTime, input);

                Vector3 way = simulation.Position - start;
                string where = $"tick {tick}, at {simulation.Position:F4}";
                Assert.IsTrue(simulation.IsGrounded, where);
                Assert.GreaterOrEqual(simulation.Position.z - before.z, -1e-3f, where);
                reached |= GetGapToBank(simulation.Position, 60f, grade) < 2f * KinematicMotor.Skin;

                if (!reached)
                {
                    Assert.AreEqual(Mathf.Tan(heading * Mathf.Deg2Rad) * way.x, way.z, 1e-3f, where);
                }
            }

            Assert.IsTrue(reached, "reaches the bank");
        }

        [Test]
        public void FloorOutOfReach_BesideBank_IsNoSupport([Values(0.6f, 0.8f, 3f)] float drop, [Values(0f, 20f, 40f)] float heading, [Values] bool oneCollider)
        {
            if (oneCollider)
            {
                float slope = Mathf.Tan(60f * Mathf.Deg2Rad);
                CreateMesh(
                    new Vector3[]
                    {
                        new(-20f, 0f, -5f), new(-20f, 0f, 1f), new(0f, 0f, 1f), new(0f, 0f, -5f),
                        new(0f, -drop, -5f), new(0f, -drop, 1f), new(40f, -drop, 1f), new(40f, -drop, -5f),
                        new(-20f, -4f, 1f - 4f / slope), new(-20f, 5f * slope, 6f), new(40f, 5f * slope, 6f), new(40f, -4f, 1f - 4f / slope),
                    },
                    new[] { 0, 1, 2, 0, 2, 3, 3, 2, 5, 3, 5, 4, 4, 5, 6, 4, 6, 7, 8, 9, 10, 8, 10, 11 });
            }
            else
            {
                CreateBox(new(-10f, -2f, 0f), new(20f, 4f, 10f));
                CreateBox(new(20f, -drop - 2f, 0f), new(40f, 4f, 10f));
                CreateBank(60f, 0f);
            }

            MovementSimulation simulation = CreateStanding(-1f, 0.3f);
            int falling = 0;

            for (int tick = 0; tick < 60; tick++)
            {
                simulation.Simulate(DeltaTime, new() { Move = Heading(heading), Speed = 4f });
                float foot = simulation.Position.y - Height * 0.5f;

                // Past the edge for good and still above the floor.
                if (simulation.Position.x > Radius + 0.05f && foot > -drop + 0.05f)
                {
                    Assert.IsFalse(simulation.IsGrounded, $"tick {tick}, foot at {foot}");
                    falling++;
                }
            }

            Assert.Greater(falling, 0, "setup: passes the edge");
        }

        /// <summary>The bank holds the capsule a little above the floor. It settles there at once and can jump all the time.</summary>
        [Test]
        public void StandingAtFootOfBank_SettlesOnTheFloor([Values(52f, 60f, 80f)] float angle, [Values] bool oneCollider)
        {
            if (oneCollider)
            {
                float top = 5f * Mathf.Tan(angle * Mathf.Deg2Rad);
                CreateMesh(
                    new Vector3[] { new(-9f, 0f, -9f), new(-9f, 0f, 1f), new(9f, 0f, 1f), new(9f, 0f, -9f), new(-9f, top, 6f), new(9f, top, 6f) },
                    new[] { 0, 1, 2, 0, 2, 3, 1, 4, 5, 1, 5, 2 });
            }
            else
            {
                CreateRamp(0f);
                CreateBank(angle, 0f);
            }

            for (int i = 0; i < 14; i++)
            {
                Vector3 position = new(0f, Height * 0.5f + KinematicMotor.Skin + 0.0005f + i * 0.0007f, 0f);
                position.z -= (GetGapToBank(position, angle, 0f) - KinematicMotor.Skin) / GetBankNormal(angle, 0f, out _).z;
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

                for (int tick = 0; tick < 10; tick++)
                {
                    simulation.Simulate(DeltaTime);
                    Assert.IsTrue(simulation.IsGrounded, $"run {i}, tick {tick}");
                }

                Assert.AreEqual(Height * 0.5f + KinematicMotor.Skin, simulation.Position.y, 1e-3f, $"run {i}");
                Assert.AreEqual(position.z, simulation.Position.z, MaxPush, $"run {i}");

                simulation.Simulate(DeltaTime, new() { Jump = true });
                Assert.Greater(simulation.SelfVelocity.y, 6f, $"run {i}");
            }
        }

        /// <summary>The way down leads along one bank, or along the crease of two.</summary>
        [TestCase(0.35f, 60f, 90f)]
        [TestCase(0f, 60f, 90f)]
        [TestCase(0f, 55f, 0f)]
        [TestCase(0f, 75f, 0f)]
        public void StandingInCornerOfBanks_OrWithoutSteps_SettlesOnTheFloor(float stepHeight, float angle, float turn)
        {
            Vector3 position = CreateFloorBetweenBanks(0.007f, false, (angle, 0f), (angle, turn));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position, new() { StepHeight = stepHeight }), Gravity);

            for (int tick = 0; tick < 10; tick++)
            {
                simulation.Simulate(DeltaTime);
                Assert.IsTrue(simulation.IsGrounded, $"tick {tick}");
            }

            Assert.AreEqual(Height * 0.5f + KinematicMotor.Skin, simulation.Position.y, 1e-3f);
            Assert.Less(Vector3.ProjectOnPlane(simulation.Position - position, Vector3.up).magnitude, MaxPush);
        }

        [Test, Pairwise]
        public void StandingAtFootOfBank_JumpsFromTheFirstTick(
            [Values(0.004f, 0.009f, 0.0098f)] float drop, [Values(52f, 60f, 80f)] float angle, [Values(0f, 20f, 47f)] float slope, [Values(0f, 0.35f)] float stepHeight,
            [Values(30f, 120f)] float rate, [Values] bool oneCollider)
        {
            // The floor leads down the same way as the bank, so on the way to it the gap gets smaller by less than the drop.
            float gap = drop * (1f - Mathf.Tan(slope * Mathf.Deg2Rad) / Mathf.Tan(angle * Mathf.Deg2Rad));
            Vector3 position = CreateFloorBetweenBanks(gap, Quaternion.Euler(slope, 0f, 0f), oneCollider, (angle, 0f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position, new() { StepHeight = stepHeight }), Gravity);

            simulation.Simulate(1f / rate, new() { Jump = true });

            Assert.Greater(simulation.SelfVelocity.y, 6f);
        }

        /// <summary>The wall only touches the skin, and the way down to the floor leads along it.</summary>
        [Test]
        public void StandingAtFootOfBank_BesideWall_JumpsFromTheFirstTick([Values(20f, 49f)] float slope, [Values] bool oneCollider)
        {
            const float Drop = 0.0098f;
            float gap = Drop * (1f - Mathf.Tan(slope * Mathf.Deg2Rad) / Mathf.Tan(52f * Mathf.Deg2Rad));
            Vector3 position = CreateFloorBetweenBanks(gap, Quaternion.Euler(slope, 0f, 0f), oneCollider, (52f, 0f));
            float wall = Radius + 0.003f;
            CreateMesh(new Vector3[] { new(wall, 0f, -4f), new(wall, 0f, 4f), new(wall, 3f, 4f), new(wall, 3f, -4f) }, new[] { 0, 1, 2, 0, 2, 3 });
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

            simulation.Simulate(DeltaTime, new() { Jump = true });

            Assert.Greater(simulation.SelfVelocity.y, 6f);
        }

        /// <summary>Whoever stands gets down to the floor at once, wherever the input points, and by the short way.</summary>
        [Test, Pairwise]
        public void StartingToWalkAtFootOfBank_SettlesOnTheFloor(
            [Values(0f, 20f)] float slope, [Values(0f, 15f, 90f, 165f)] float heading, [Values(0.002f, 0.1f)] float input, [Values(0f, 0.35f)] float stepHeight)
        {
            const float Gap = 0.0075f;
            Vector3 position = CreateFloorBetweenBanks(Gap, Quaternion.Euler(0f, 0f, -slope), false, (52f, 0f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position, new() { StepHeight = stepHeight }), Gravity);

            simulation.Simulate(DeltaTime, new() { Move = Quaternion.Euler(0f, heading, 0f) * Vector3.forward * input, Speed = 4f });

            Vector3 moved = simulation.Position - position;
            Assert.IsTrue(simulation.IsGrounded);
            Assert.AreEqual(-Gap - moved.x * Mathf.Tan(slope * Mathf.Deg2Rad), moved.y, 1e-3f, "down to the floor");
            Assert.Less(Vector3.ProjectOnPlane(moved, Vector3.up).magnitude, MaxPush + simulation.SelfVelocity.magnitude * DeltaTime);
        }

        /// <summary>The flatter the crease of two banks, the farther aside the floor below is reached. The character slides there instead of jumping aside.</summary>
        [Test, Pairwise]
        public void SettlingInCreaseOfBanks_DoesNotPush(
            [Values(120f, 146f, 163f, 169f, 173f)] float turn, [Values(0.004f, 0.007f, 0.009f)] float gap, [Values] bool oneCollider, [Values(0f, 0.35f)] float stepHeight)
        {
            Vector3 position = CreateFloorBetweenBanks(gap, oneCollider, (60f, 0f), (60f, turn));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position, new() { StepHeight = stepHeight }), Gravity);

            for (int tick = 0; tick < 40; tick++)
            {
                Vector3 before = simulation.Position;
                simulation.Simulate(DeltaTime);
                Assert.Less(Vector3.ProjectOnPlane(simulation.Position - before, Vector3.up).magnitude, MaxPush, $"tick {tick}");
            }
        }

        /// <summary>A collider of several faces tells of one at a time, so creeping along them must not lose the floor.</summary>
        [Test, Pairwise]
        public void CreepingIntoCornerOfOneMesh_StaysOnTheFloor(
            [Values(22f, 41f)] float slope, [Values(0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f)] float downhill, [Values(0f, 90f, 180f, 270f)] float heading,
            [Values(30f, 120f)] float rate)
        {
            Vector3 position = CreateFloorBetweenBanks(0.001f, Quaternion.Euler(0f, downhill, 0f) * Quaternion.Euler(slope, 0f, 0f), true, (54f, 0f), (74f, 120f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position, new() { StepHeight = 0f }), Gravity);
            int switches = 0;

            for (int tick = 0; tick < 40; tick++)
            {
                Vector3 before = simulation.Position;
                bool wasGrounded = simulation.IsGrounded;
                simulation.Simulate(1f / rate, new() { Move = Quaternion.Euler(0f, heading, 0f) * Vector3.forward * 0.05f, Speed = 4f });
                switches += tick > 0 && simulation.IsGrounded != wasGrounded ? 1 : 0;
                Assert.Less(Vector3.ProjectOnPlane(simulation.Position - before, Vector3.up).magnitude, MaxPush + 0.2f / rate, $"tick {tick}");
            }

            Assert.LessOrEqual(switches, 1, "changes between ground and air");
        }

        [Test]
        public void FloorBetweenBanks_CarriesTheCharacter([Values(55f, 70f, 85f)] float left, [Values(60f, 90f)] float right, [Values] bool oneCollider)
        {
            Vector3 position = CreateFloorBetweenBanks(0f, oneCollider, (left, 90f), (right, 270f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position + Vector3.up * 0.2f), Gravity);

            for (int tick = 0; tick < 30; tick++)
            {
                Assert.IsFalse(simulation.Simulate(DeltaTime).Wedged, $"tick {tick}");
            }

            Assert.IsTrue(simulation.IsGrounded);
            TestAssert.AreEqual(position, simulation.Position, "position", 1e-3f);

            simulation.Simulate(DeltaTime, new() { Jump = true });
            Assert.Greater(simulation.SelfVelocity.y, 6f);
        }

        /// <summary>The thinner capsule of the search touches a slope farther down than the capsule itself.</summary>
        [Test]
        public void SlopeBetweenBanks_OfOneMesh_CarriesTheCharacter([Values(0.25f, 0.4f)] float radius, [Values(44f, 49f)] float slope, [Values(55f, 65f)] float bank)
        {
            Quaternion rotation = Quaternion.Euler(slope, 0f, 0f);
            List<Vector3> vertices = new();
            List<int> triangles = new();

            foreach (Quaternion face in new[] { Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(bank, 0f, 0f), Quaternion.Euler(0f, 270f, 0f) * Quaternion.Euler(bank, 0f, 0f), rotation })
            {
                AddFace(vertices, triangles, face * Vector3.down * (radius + KinematicMotor.Skin), face);
            }

            CreateMesh(vertices.ToArray(), triangles.ToArray());
            MovementSimulation simulation = new(new(PhysicsScene, radius, Height, Vector3.up * (Height * 0.5f - radius)), Gravity);

            for (int tick = 0; tick < 10; tick++)
            {
                Assert.IsFalse(simulation.Simulate(DeltaTime).Wedged, $"tick {tick}");
                Assert.IsTrue(simulation.IsGrounded, $"tick {tick}");
            }
        }

        /// <summary>Only the skin rests on the banks. The capsule gets down to the floor between them.</summary>
        [Test]
        public void FloorWithinReachOfTrough_CarriesTheCharacter([Values(0.003f, 0.005f)] float gap, [Values(55f, 75f)] float left, [Values(65f, 90f)] float right, [Values] bool oneCollider)
        {
            Vector3 position = CreateFloorBetweenBanks(gap, oneCollider, (left, 90f), (right, 270f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

            simulation.Simulate(DeltaTime, new() { Jump = true });
            Assert.Greater(simulation.SelfVelocity.y, 6f);

            simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

            for (int tick = 0; tick < 20; tick++)
            {
                Assert.IsFalse(simulation.Simulate(DeltaTime).Wedged, $"tick {tick}");
                Assert.IsTrue(simulation.IsGrounded, $"tick {tick}");
            }

            TestAssert.AreEqual(position + Vector3.down * gap, simulation.Position, "position", 1e-3f);
        }

        /// <summary>The banks hold the capsule, and no way leads down to the floor, however near it is.</summary>
        [Test]
        public void FloorBelowTrough_IsNoSupport([Values(55f, 90f)] float right, [Values] bool oneCollider)
        {
            Vector3 position = CreateFloorBetweenBanks(0.009f, oneCollider, (55f, 90f), (right, 270f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

            for (int tick = 0; tick < 20; tick++)
            {
                Assert.IsTrue(simulation.Simulate(DeltaTime).Wedged, $"tick {tick}");
                Assert.IsFalse(simulation.IsGrounded, $"tick {tick}");
            }
        }

        /// <summary>Two banks hold the character 7 mm above the floor. A third one is nearly a wall, so going down hardly gets closer to it.</summary>
        [TestCase(0.00105f, false, true)]
        [TestCase(0.00105f, true, true)]
        [TestCase(0.00025f, false, false)]
        [TestCase(0.00025f, true, false)]
        public void FloorBesideTightBank_CarriesTheCharacter_IfItFits(float clearance, bool oneCollider, bool fits)
        {
            const float Drop = 0.007f;
            List<Vector3> vertices = new();
            List<int> triangles = new();
            Vector3 lowerCenter = Vector3.up * (Radius + KinematicMotor.Skin + Drop);
            Quaternion tight = Quaternion.Euler(85f, 0f, 0f);
            Vector3 point = lowerCenter + Vector3.down * Drop - tight * Vector3.up * (Radius + clearance);
            AddFace(vertices, triangles, Vector3.zero, Quaternion.identity);

            if (oneCollider)
            {
                AddFace(vertices, triangles, point, tight);
            }
            else
            {
                CreateBox(point - tight * Vector3.up * 0.5f, new(8f, 1f, 8f), tight);
            }

            foreach (float yaw in new[] { 120f, 240f })
            {
                Quaternion rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(65f, 0f, 0f);
                CreateBox(lowerCenter - rotation * Vector3.up * (Radius + KinematicMotor.Skin + 0.5f), new(8f, 1f, 8f), rotation);
            }

            CreateMesh(vertices.ToArray(), triangles.ToArray());
            Vector3 position = lowerCenter + Vector3.up * (Height * 0.5f - Radius);
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

            for (int tick = 0; tick < 10; tick++)
            {
                Assert.AreEqual(!fits, simulation.Simulate(DeltaTime).Wedged, $"tick {tick}");
                Assert.AreEqual(fits, simulation.IsGrounded, $"tick {tick}");
            }

            TestAssert.AreEqual(fits ? position + Vector3.down * Drop : position, simulation.Position, "position", 1e-3f);
        }

        /// <summary>PhysX may report a flatter normal where the capsule touches the line between the two triangles of one steep face.</summary>
        [TestCase(50.5f, 7f)]
        [TestCase(50.5f, 333f)]
        [TestCase(51.2f, 211f)]
        public void BankHardlyTooSteep_OfOneMesh_IsNotWalkedUp(float angle, float yaw)
        {
            Vector3 position = CreateFloorBetweenBanks(0f, true, (angle, yaw));

            for (int heading = -80; heading <= 80; heading += 20)
            {
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

                for (int tick = 0; tick < 12; tick++)
                {
                    simulation.Simulate(DeltaTime, new() { Move = Quaternion.Euler(0f, yaw + heading, 0f) * Vector3.back, Speed = 4f });
                    Assert.Less(simulation.Position.y, position.y + 1e-3f, $"heading {heading}, tick {tick}");
                    Assert.IsTrue(simulation.IsGrounded, $"heading {heading}, tick {tick}");
                }
            }
        }

        /// <summary>The same wrong normal straight below. The floor beside it, of the same mesh, must be found all the same.</summary>
        [TestCase(50.5f, 23f)]
        [TestCase(50.5f, 7f)]
        [TestCase(51.2f, 211f)]
        public void FloorBetweenBanksHardlyTooSteep_OfOneMesh_CarriesTheCharacter(float angle, float yaw)
        {
            Vector3 position = CreateFloorBetweenBanks(0.002f, true, (angle, yaw), (angle, yaw + 180f));

            for (int i = -20; i <= 20; i++)
            {
                Vector3 start = position + Quaternion.Euler(0f, yaw, 0f) * Vector3.right * (i * 0.005f);
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, start), Gravity);

                for (int tick = 0; tick < 5; tick++)
                {
                    Assert.IsFalse(simulation.Simulate(DeltaTime).Wedged, $"start {i}, tick {tick}");
                    Assert.IsTrue(simulation.IsGrounded, $"start {i}, tick {tick}");
                }

                simulation.Simulate(DeltaTime, new() { Jump = true });
                Assert.Greater(simulation.SelfVelocity.y, 6f, $"start {i}");
            }
        }

        /// <summary>The floor ends inside the cliff. The character slides down outside of it.</summary>
        [Test]
        public void FloorInsideCliff_IsNoSupport([Values(55f, 65f, 75f)] float angle, [Values(0.001f, 0.003f)] float cover, [Values(0.012f, 0.02f, 80f)] float width)
        {
            CreateBox(new(0f, -0.5f, 6f + cover), new(width * 0.45f, 1f, 10f));
            CreateBank(angle, 0f, width);

            for (int i = 0; i < 40; i++)
            {
                Vector3 position = new(0f, Height * 0.5f + 0.02f + i * 0.013f, 0f);
                position.z -= (GetGapToBank(position, angle, 0f) - KinematicMotor.Skin) / GetBankNormal(angle, 0f, out _).z;
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

                for (int tick = 0; tick < 40; tick++)
                {
                    simulation.Simulate(DeltaTime);
                    Assert.IsFalse(simulation.IsGrounded, $"run {i}, tick {tick}, height {simulation.Position.y}");
                }

                Assert.Less(simulation.Position.y, -1f, $"run {i}: falls on");
            }
        }

        /// <summary>The floor ends inside the cliff, higher above the foot than one step, with treads below it as on steep stairs.</summary>
        [TestCase(0.4f, 0.25f)]
        [TestCase(0.5f, 0.35f)]
        public void FloorInsideCliff_AboveStairs_IsNoSupport(float radius, float stepHeight)
        {
            const float Cover = 0.002f;
            float reach = radius + KinematicMotor.Skin;
            Vector3 normal = GetBankNormal(75f, 0f, out _);
            float centerAtEdge = reach * normal.y;
            float floor = centerAtEdge - radius - stepHeight * 0.5f;
            CreateBank(75f, 0f);
            CreateBox(new(0f, -0.5f, 6f + Cover), new(20f, 1f, 10f));
            CreateBox(new(0f, -stepHeight * 0.85f - 0.01f, 0.905f), new(20f, 0.02f, 0.02f));
            CreateBox(new(0f, floor - 0.5f, -4f), new(20f, 1f, 10f));

            for (int i = 0; i < 40; i++)
            {
                Vector3 lowerCenter = Vector3.forward + normal * reach;
                lowerCenter += new Vector3(0f, 1f, -normal.y / normal.z) * (0.02f + i * 0.013f);
                MovementSimulation simulation = new(new(PhysicsScene, radius, Height, lowerCenter + Vector3.up * (Height * 0.5f - radius), new() { StepHeight = stepHeight }), Gravity);

                for (int tick = 0; tick < 40; tick++)
                {
                    simulation.Simulate(DeltaTime);
                    float center = simulation.Position.y - Height * 0.5f + radius;
                    Assert.IsFalse(simulation.IsGrounded && center > centerAtEdge - 0.01f, $"run {i}, tick {tick}, {center - centerAtEdge} above the edge");
                }
            }
        }

        /// <summary>Something small lies right where the capsule touches the edge, but the edge goes on beside it.</summary>
        [Test]
        public void EdgeBehindSmallTrim_CarriesTheCharacter()
        {
            const float Beside = 0.32f;
            CreateBox(new(0.5f, -0.1f, 0f), new(1f, 0.2f, 4f));
            CreateBox(new(-0.00125f, 0.00068f, 0f), new(0.001f, 0.002f, 0.012f));
            float reach = Radius + KinematicMotor.Skin;
            Vector3 position = new(-Beside, Mathf.Sqrt(reach * reach - Beside * Beside) + Height * 0.5f - Radius, 0f);
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, position), Gravity);

            simulation.Simulate(DeltaTime, new() { Jump = true });

            Assert.Greater(simulation.SelfVelocity.y, 6f);
        }

        [TestCase(0f)]
        [TestCase(3f)]
        public void DashAlongStairs_ThatDoesNotReachTheBank_GoesOn(float heading)
        {
            CreateStairs();
            CreateBank(55f, StairGrade);

            for (int i = 0; i < 10; i++)
            {
                MovementSimulation simulation = CreateStanding(-0.8f - i * 0.031f, 0.3f);
                simulation.BeginPhase(TestPhase.Endless(Heading(heading), 9f, GravityMode.Apply, true));

                for (int tick = 0; tick < 15; tick++)
                {
                    simulation.Simulate(DeltaTime);
                    Assert.AreNotEqual(0, simulation.ActivePhaseId, $"run {i}, tick {tick}");
                    Assert.IsTrue(simulation.IsGrounded, $"run {i}, tick {tick}");
                }
            }
        }

        /// <summary>The corner comes close to the way but the dash ends before it touches. Found by a cast that searches farther than the move.</summary>
        [Test]
        public void DashPastCorner_GoesOn([Values(0f, 0.35f)] float stepHeight)
        {
            CreateBox(Vector3.down * 0.5f, new(20f, 1f, 20f));
            CreateBox(new(0.401f, 1f, Radius + 0.249f), new(0.5f, 3f, 0.5f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, Vector3.up * (Height * 0.5f + KinematicMotor.Skin), new() { StepHeight = stepHeight }), Gravity);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 9f, GravityMode.Ignore, true));

            MovementResult result = simulation.Simulate(1f / 120f);

            TestAssert.AreEqual(Vector3.right * 0.075f, result.ActualDisplacement, "displacement", 1e-4f);
            Assert.AreNotEqual(0, simulation.ActivePhaseId);
        }

        /// <summary>The wall beside the way touches the skin. That says nothing about the corner ahead, though both are one mesh.</summary>
        [Test]
        public void DashPastCorner_AlongWallOfTheSameMesh_GoesOn([Values(0f, 0.35f)] float stepHeight, [Values] bool sameSide)
        {
            CreateBox(Vector3.down * 0.5f, new(20f, 1f, 20f));
            float wall = (Radius + 0.003f) * (sameSide ? 1f : -1f);
            float front = Radius - 0.001f;
            CreateMesh(
                new Vector3[]
                {
                    new(-5f, -0.5f, wall), new(5f, -0.5f, wall), new(5f, 3f, wall), new(-5f, 3f, wall),
                    new(0.151f, -0.5f, front), new(0.151f, 3f, front), new(0.651f, 3f, front), new(0.651f, -0.5f, front),
                    new(0.151f, -0.5f, 1f), new(0.151f, 3f, 1f),
                },
                new[] { 0, 1, 2, 0, 2, 3, 2, 1, 0, 3, 2, 0, 4, 5, 6, 4, 6, 7, 8, 9, 5, 8, 5, 4 });
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, Vector3.up * (Height * 0.5f + KinematicMotor.Skin), new() { StepHeight = stepHeight }), Gravity);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 9f, GravityMode.Ignore, true));

            MovementResult result = simulation.Simulate(1f / 120f);

            TestAssert.AreEqual(Vector3.right * 0.075f, result.ActualDisplacement, "displacement", 1e-4f);
            Assert.AreNotEqual(0, simulation.ActivePhaseId);
        }

        [Test]
        public void DashIntoBank_EndsThere([Values(40f, 70f)] float heading, [Values(9f, 14f)] float speed)
        {
            CreateStairs();
            CreateBank(55f, StairGrade);

            for (int i = 0; i < 10; i++)
            {
                MovementSimulation simulation = CreateStanding(-0.8f - i * 0.031f, 0.3f);
                simulation.BeginPhase(TestPhase.Endless(Heading(heading), speed, GravityMode.Apply, true));
                float pushed = 0f;

                for (int tick = 0; tick < 15 && simulation.ActivePhaseId != 0; tick++)
                {
                    float z = simulation.Position.z;
                    simulation.Simulate(DeltaTime);
                    pushed = Mathf.Max(pushed, z - simulation.Position.z);
                }

                Assert.AreEqual(0, simulation.ActivePhaseId, $"run {i}");
                Assert.Less(GetGapToBank(simulation.Position, 55f, StairGrade), 0.1f, $"run {i}: ends at the bank");
                Assert.Less(pushed, MaxPush, $"run {i}");
            }
        }

        /// <summary>The bank bends away from the way. What lies ahead behind the bend must not hide the part the dash runs into.</summary>
        [Test]
        public void DashIntoBentBank_EndsWhereItTouches()
        {
            CreateStairsBesideBentBank(0.15f, 0.45f);
            Vector3 start = new(-0.4f, Height * 0.5f + KinematicMotor.Skin, 0.74f);
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, start), Gravity);
            simulation.BeginPhase(TestPhase.Endless(Heading(20f), 12f, GravityMode.Ignore, true));

            simulation.Simulate(DeltaTime);

            Assert.AreEqual(0, simulation.ActivePhaseId);
            Assert.Greater(simulation.Position.z - start.z, 0.045f, "moves up to the bank");
        }

        /// <summary>The bank holds the capsule up here, but it would take a long way aside to get down. So nothing has been touched.</summary>
        [Test]
        public void DashOverBank_ThatItDoesNotTouch_GoesOn()
        {
            CreateStairsBesideBentBank(0.15f, -0.45f);
            Vector3 start = new(-0.14f, Height * 0.5f + KinematicMotor.Skin, 0.61f);
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, start), Gravity);
            simulation.BeginPhase(TestPhase.Endless(Heading(20f), 18f, GravityMode.Ignore, true));

            simulation.Simulate(DeltaTime);

            TestAssert.AreEqual(start + Heading(20f) * (18f * DeltaTime), simulation.Position, "setup: nothing in the way", 1e-3f);
            Assert.AreNotEqual(0, simulation.ActivePhaseId);
        }

        /// <summary>Two banks meet in a corner that points at the way. The far one faces along, the near one against the dash.</summary>
        [Test]
        public void DashIntoCornerOfBanks_EndsThere_InsteadOfEvadingIt()
        {
            const float Drop = 0.28f;
            const float Corner = 0.2f;
            CreateBox(new(-5.2f, -2f, 0f), new(10f, 4f, 12f));
            CreateBox(new(4.8f, -2f - Drop, 0f), new(10f, 4f, 12f));
            Vector3 near = Quaternion.Euler(0f, 25f, 0f) * Vector3.forward * 4f + Vector3.up * (4f * Mathf.Tan(55f * Mathf.Deg2Rad));
            Vector3 far = new(-near.x, near.y, near.z);
            Vector3 corner = new(Corner, -Drop, 0.85f);
            Vector3 left = corner + new Vector3(-3.2f, 0f, 3.2f * Mathf.Tan(25f * Mathf.Deg2Rad));
            Vector3 right = corner + new Vector3(4.8f, 0f, 4.8f * Mathf.Tan(25f * Mathf.Deg2Rad));
            CreateMesh(new[] { left, corner, corner + near, left + near, corner, right, right + far, corner + far }, new[] { 0, 2, 1, 0, 3, 2, 4, 6, 5, 4, 7, 6 });
            MovementSimulation simulation = CreateStanding(-0.35f, 0.78f);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 9f, GravityMode.Apply, true));
            float start = simulation.Position.z;

            for (int tick = 0; tick < 4 && simulation.ActivePhaseId != 0; tick++)
            {
                simulation.Simulate(DeltaTime);
            }

            Assert.AreEqual(0, simulation.ActivePhaseId);
            Assert.Greater(simulation.Position.z - start, -MaxPush);
        }

        /// <summary>A push to the side that a phase leaves alone ends at the bank as well.</summary>
        [Test]
        public void SidewaysPush_OfPhase_EndsAtTheBank()
        {
            CreateStairs();
            CreateBank(55f, StairGrade);
            MovementSimulation simulation = CreateStanding(-0.8f, 0.4f);
            simulation.BeginPhase(TestPhase.Endless(Vector3.right, 6f, GravityMode.Apply, true));
            simulation.AddImpulse(new(0f, 0f, 4f));
            MovementResult result = default;

            for (int tick = 0; tick < 25; tick++)
            {
                result = simulation.Simulate(DeltaTime);
                Assert.IsTrue(simulation.IsGrounded, $"tick {tick}");
                Assert.AreNotEqual(0, simulation.ActivePhaseId, $"tick {tick}: the dash itself does not aim at the bank");
            }

            Assert.Less(result.ResolvedSideVelocity.z, 1f, "the bank has taken up the push");
        }

        [Test]
        public void SidewaysPush_OnEvenGround_ReachesTheBank([Values(0f, 0.3f, StairGrade)] float grade, [Values(1f, 4f, 12f)] float push, [Values] bool dashes)
        {
            CreateRamp(grade);
            CreateBank(55f, grade);
            MovementSimulation simulation = CreateStanding(-0.8f, 0.4f);

            if (dashes)
            {
                simulation.BeginPhase(TestPhase.Endless(Vector3.right, 6f, GravityMode.Apply, true));
            }

            simulation.AddImpulse(new(0f, 0f, dashes ? push : push + 6f));

            for (int tick = 0; tick < 30; tick++)
            {
                simulation.Simulate(DeltaTime, new() { Move = Vector3.right, Speed = 4f });
                Assert.IsTrue(simulation.IsGrounded, $"tick {tick}");
            }

            Assert.AreEqual(dashes, simulation.ActivePhaseId != 0);
            Assert.AreEqual(KinematicMotor.Skin, GetGapToBank(simulation.Position, 55f, grade), 1e-3f, "gap to the bank");
        }

        /// <summary>The tick that lands can leave a rest of the fall, which must not be missing from the jump after it.</summary>
        [Test]
        public void JumpRightAfterFall_HasItsFullSpeed()
        {
            CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f));
            float expected = float.NaN;

            for (int i = 0; i < 200; i++)
            {
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, new(0f, 1f + i * 0.0137f, 0f)), Gravity);

                for (int tick = 0; tick < 60 && !simulation.IsGrounded; tick++)
                {
                    simulation.Simulate(DeltaTime);
                }

                simulation.Simulate(DeltaTime, new() { Jump = true });

                expected = float.IsNaN(expected) ? simulation.SelfVelocity.y : expected;
                Assert.AreEqual(expected, simulation.SelfVelocity.y, 1e-3f, $"from height {i}");
            }

            Assert.Greater(expected, 6f);
        }

        /// <summary>The floor comes up to a falling character, so no move has ended the fall.</summary>
        [Test]
        public void JumpFromFloor_ThatRoseToTheCharacter_HasItsFullSpeed()
        {
            BoxCollider floor = CreateBox(new(0f, -3f, 0f), new(40f, 1f, 40f));
            MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, new(0f, 2f, 0f)), Gravity);

            for (int tick = 0; tick < 10; tick++)
            {
                simulation.Simulate(DeltaTime);
            }

            Assert.Less(simulation.SelfVelocity.y, -3f, "setup: falls");
            floor.transform.position = new(0f, simulation.Position.y - Height * 0.5f - KinematicMotor.Skin - 0.5f, 0f);
            Physics.SyncTransforms();

            simulation.Simulate(DeltaTime, new() { Jump = true });

            Assert.Greater(simulation.SelfVelocity.y, 6f);
        }
    }
}
