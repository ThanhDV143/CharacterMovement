using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>
    /// The same routes as boxes, as one mesh with either diagonal, and as a terrain. A route is a line of points seen from the side,
    /// and the character walks along +x.
    /// </summary>
    public class TerrainRouteTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float HalfWidth = 4f;
        private const float WalkSpeed = 4f;
        private const float SprintSpeed = 7f;
        private const float Acceleration = 50f;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);
        private static readonly float[] Rates = { 30f, 50f, 120f };

        private readonly List<Object> resources = new();

        [TearDown]
        public void DestroyResources()
        {
            resources.ForEach(Object.DestroyImmediate);
            resources.Clear();
        }

        private static List<Vector2> Slope(float angle, float length = 10f)
        {
            float rise = Mathf.Tan(angle * Mathf.Deg2Rad) * length;
            return new() { new(-12f, 0f), new(0f, 0f), new(length, rise), new(length + 25f, rise) };
        }

        private static List<Vector2> Stairs(float rise, float tread, int count)
        {
            List<Vector2> points = new() { new(-12f, 0f), new(0f, 0f) };

            for (int i = 0; i < count; i++)
            {
                points.Add(new(i * tread, (i + 1) * rise));
                points.Add(new((i + 1) * tread, (i + 1) * rise));
            }

            points.Add(new(count * tread + 25f, count * rise));
            return points;
        }

        private void Create(List<Vector2> points, string shape)
        {
            switch (shape)
            {
                case "boxes":
                case "boxes, last first":
                    for (int i = 0; i + 1 < points.Count; i++)
                    {
                        int at = shape == "boxes" ? i : points.Count - 2 - i;
                        Vector3 from = points[at];
                        Vector3 way = (Vector3)points[at + 1] - from;

                        if (way.x > 0f)
                        {
                            Quaternion rotation = Quaternion.FromToRotation(Vector3.right, way);
                            CreateBox(from + way * 0.5f + rotation * Vector3.down * 2f, new(way.magnitude, 4f, 2f * HalfWidth), rotation);
                        }
                    }

                    break;
                case "terrain":
                    CreateTerrain(points);
                    break;
                default:
                    CreateMesh(points, shape == "mesh, other diagonal");
                    break;
            }
        }

        private void CreateMesh(List<Vector2> points, bool otherDiagonal)
        {
            const int Strips = 4;
            List<Vector3> vertices = new();
            List<int> triangles = new();

            foreach (Vector2 point in points)
            {
                for (int i = 0; i <= Strips; i++)
                {
                    vertices.Add(new(point.x, point.y, (2f * i / Strips - 1f) * HalfWidth));
                }
            }

            for (int point = 0; point + 1 < points.Count; point++)
            {
                for (int i = 0; i < Strips; i++)
                {
                    int a = point * (Strips + 1) + i;
                    int b = a + 1;
                    int c = a + Strips + 1;
                    int d = c + 1;
                    triangles.AddRange(otherDiagonal ? new[] { a, b, c, b, d, c } : new[] { a, b, d, a, d, c });
                }
            }

            Mesh mesh = new() { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
            resources.Add(mesh);
            GameObject go = new("Mesh");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            Physics.SyncTransforms();
        }

        private void CreateTerrain(List<Vector2> points)
        {
            const int Size = 257;
            const float Cell = 0.25f;
            const float Tallest = 100f;
            TerrainData data = new() { heightmapResolution = Size, size = new((Size - 1) * Cell, Tallest, (Size - 1) * Cell) };
            resources.Add(data);
            float[,] heights = new float[Size, Size];
            int part = 0;

            for (int x = 0; x < Size; x++)
            {
                float at = (x - 48) * Cell;

                while (part + 2 < points.Count && at > points[part + 1].x)
                {
                    part++;
                }

                float height = Mathf.Lerp(points[part].y, points[part + 1].y, Mathf.InverseLerp(points[part].x, points[part + 1].x, at));

                for (int z = 0; z < Size; z++)
                {
                    heights[z, x] = 0.5f + height / Tallest;
                }
            }

            data.SetHeights(0, 0, heights);
            GameObject go = new("Terrain");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = new(-48f * Cell, -0.5f * Tallest, -(Size / 2) * Cell);
            go.AddComponent<TerrainCollider>().terrainData = data;
            Physics.SyncTransforms();
        }

        private MovementSimulation CreateStanding(float x, float ground)
        {
            return new(new(PhysicsScene, Radius, Height, new(x, ground + Height * 0.5f + KinematicMotor.Skin, 0.13f)), Gravity);
        }

        private float GetDeepestOverlap(Vector3 position, CapsuleCollider probe, Collider[] others)
        {
            float deepest = 0f;

            foreach (Collider other in others)
            {
                if (Physics.ComputePenetration(probe, position, Quaternion.identity, other, other.transform.position, other.transform.rotation, out _, out float depth))
                {
                    deepest = Mathf.Max(deepest, depth);
                }
            }

            return deepest;
        }

        /// <summary>
        /// Walks for two seconds. Returns how far it got compared to the same time on flat ground, and how often it had no support.
        /// On a slope the speed counts along it.
        /// </summary>
        private (float Progress, int Unsupported) Walk(float x, float ground, float rate, bool sprint, System.Action<MovementSimulation> check = null, bool alongSlope = false)
        {
            GameObject go = new("Probe");
            go.SetActive(false);
            CapsuleCollider probe = go.AddComponent<CapsuleCollider>();
            probe.radius = Radius;
            probe.height = Height;
            List<Collider> others = new();

            foreach (GameObject root in Scene.GetRootGameObjects())
            {
                others.AddRange(root.GetComponentsInChildren<Collider>());
            }

            Collider[] all = others.ToArray();
            MovementSimulation simulation = CreateStanding(x, ground);
            float speed = 0f;
            float expected = 0f;
            float passed = 0f;
            int unsupported = 0;
            go.SetActive(true);

            // Far from every scene with a route, and only there for ComputePenetration.
            go.transform.position = Vector3.down * 5000f;

            for (int tick = 0; tick < 2f * rate; tick++)
            {
                MovementResult result = simulation.Simulate(1f / rate, new() { Move = Vector3.right, Speed = sprint ? 7f : 4f });
                speed = Mathf.Min(speed + Acceleration / rate, sprint ? SprintSpeed : WalkSpeed);
                expected += speed / rate;
                passed += alongSlope ? result.ActualDisplacement.magnitude : result.ActualDisplacement.x;
                unsupported += simulation.IsGrounded ? 0 : 1;
                Assert.Less(GetDeepestOverlap(simulation.Position, probe, all), 1e-3f, $"{rate} Hz, tick {tick}, at {simulation.Position:F3}");
                check?.Invoke(simulation);
            }

            Object.DestroyImmediate(go);
            return (passed / expected, unsupported);
        }

        private void AssertIsFollowed(float x, float ground, bool alongSlope = false)
        {
            foreach (float rate in Rates)
            {
                foreach (bool sprint in new[] { false, true })
                {
                    for (int start = 0; start < 3; start++)
                    {
                        (float progress, int unsupported) = Walk(x - start * 0.077f, ground, rate, sprint, null, alongSlope);
                        string where = $"{rate} Hz, sprint {sprint}, start {start}";
                        Assert.AreEqual(0, unsupported, where);
                        Assert.Greater(progress, 0.95f, where);
                    }
                }
            }
        }

        [Test]
        public void WalkableSlope_IsFollowed([Values(0f, 20f, 45f, 49f, -20f, -45f, -49f)] float angle, [Values("boxes", "boxes, last first", "mesh", "mesh, other diagonal", "terrain")] string shape)
        {
            Create(Slope(angle), shape);

            AssertIsFollowed(-1f, 0f, true);
        }

        [Test]
        public void Stairs_AreFollowed(
            [Values("0.18 0.3", "0.29 0.3", "0.12 0.15", "-0.18 0.3", "-0.29 0.3", "-0.12 0.15")] string riseAndTread,
            [Values("boxes", "boxes, last first", "mesh", "mesh, other diagonal")] string shape)
        {
            float[] values = System.Array.ConvertAll(riseAndTread.Split(' '), value => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
            Create(Stairs(values[0], values[1], 30), shape);

            AssertIsFollowed(-1f, 0f);
        }

        [Test]
        public void SteepSlope_IsNeitherClimbed_NorStoodOn([Values(51f, 60f)] float angle, [Values("boxes", "boxes, last first", "mesh", "mesh, other diagonal", "terrain")] string shape)
        {
            Create(Slope(angle), shape);
            Vector3 normal = new(-Mathf.Sin(angle * Mathf.Deg2Rad), Mathf.Cos(angle * Mathf.Deg2Rad), 0f);

            foreach (float rate in Rates)
            {
                Walk(-1f, 0f, rate, true, simulation => Assert.Less(simulation.Position.y, Height * 0.5f + 0.02f, $"{rate} Hz climbs"));

                Vector3 onSlope = new Vector3(5f, Mathf.Tan(angle * Mathf.Deg2Rad) * 5f, 0f) + normal * (Radius + KinematicMotor.Skin) + Vector3.up * (Height * 0.5f - Radius);
                MovementSimulation resting = new(new(PhysicsScene, Radius, Height, onSlope), Gravity);

                for (int tick = 0; tick < 0.3f * rate; tick++)
                {
                    resting.Simulate(1f / rate);
                    Assert.IsFalse(resting.IsGrounded, $"{rate} Hz, tick {tick}");
                }

                Assert.Less(resting.Position.y, onSlope.y - 0.2f, $"{rate} Hz: hangs on the slope");
            }
        }

        /// <summary>The step counts from where the slope ends in front of it, no matter how much lower the round bottom is.</summary>
        [Test, Pairwise]
        public void StepAtTheEndOfASlope_IsClimbed_UpToTheLimit([Values(10f, 30f, 49f, -20f, -45f)] float angle, [Values(0.1f, 0.18f, 0.29f, 0.32f)] float step, [Values(0.2f, 2f)] float length, [Values("boxes", "mesh", "mesh, other diagonal")] string shape)
        {
            float rise = Mathf.Tan(angle * Mathf.Deg2Rad) * length;
            Create(new() { new(-12f, 0f), new(0f, 0f), new(length, rise), new(length, rise + step), new(30f, rise + step) }, shape);

            foreach (float rate in Rates)
            {
                foreach (bool sprint in new[] { false, true })
                {
                    float x = 0f;
                    int unsupported = Walk(-1f, 0f, rate, sprint, simulation => x = simulation.Position.x).Unsupported;
                    string where = $"{rate} Hz, sprint {sprint}, x {x}";
                    Assert.AreEqual(0, unsupported, where);

                    // Where the ground leads down to the step, the round bottom hangs above the corner. Then it reaches a little higher.
                    if (step < 0.3f || angle > 0f)
                    {
                        Assert.AreEqual(step < 0.3f, x > length + 0.5f, where);
                    }
                }
            }
        }

        [Test]
        public void StepHigherThanTheLimit_IsNotClimbed([Values("boxes", "boxes, last first", "mesh", "mesh, other diagonal")] string shape, [Values] bool sprint)
        {
            Create(Stairs(0.31f, 5f, 1), shape);

            foreach (float rate in Rates)
            {
                Walk(-1f, 0f, rate, sprint, simulation => Assert.Less(simulation.Position.y, Height * 0.5f + 0.02f, $"{rate} Hz"));
            }
        }

        /// <summary>The ground is gone as soon as the round bottom no longer touches its edge.</summary>
        [Test]
        public void Ledge_DoesNotCarry_PastItsEdge([Values("boxes", "mesh", "mesh, other diagonal")] string shape, [Values] bool sprint)
        {
            Create(Stairs(-8f, 30f, 1), shape);

            foreach (float rate in Rates)
            {
                Walk(-1f, 0f, rate, sprint, simulation =>
                    Assert.IsFalse(simulation.IsGrounded && simulation.Position.x > Radius + KinematicMotor.Skin && simulation.Position.y > 0f, $"{rate} Hz, at {simulation.Position:F3}"));
            }
        }

        /// <summary>A bank leaves the way free a step higher, like a step does. It still only takes the part of a walk that leads into it.</summary>
        [Test, Pairwise]
        public void BankOfATerrain_DoesNotCutAWalkShort([Values(0f, 0.4f, 0.667f)] float grade, [Values(55f, 60f, 75f)] float bank, [Values(5f, 10f, 25f)] float heading)
        {
            const int Size = 129;
            const float Cell = 0.25f;
            TerrainData data = new() { heightmapResolution = Size, size = new((Size - 1) * Cell, 100f, (Size - 1) * Cell) };
            resources.Add(data);
            float[,] heights = new float[Size, Size];

            for (int z = 0; z < Size; z++)
            {
                for (int x = 0; x < Size; x++)
                {
                    heights[z, x] = (30f - Mathf.Max(0f, (x - 32) * Cell) * grade + Mathf.Max(0f, (z - 64) * Cell - 1f) * Mathf.Tan(bank * Mathf.Deg2Rad)) / 100f;
                }
            }

            data.SetHeights(0, 0, heights);
            GameObject go = new("Terrain");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = new(-32f * Cell, -30f, -64f * Cell);
            go.AddComponent<TerrainCollider>().terrainData = data;
            Physics.SyncTransforms();
            MovementInput input = new() { Move = Quaternion.Euler(0f, -heading, 0f) * Vector3.right, Speed = 7f };

            for (int start = 0; start < 5; start++)
            {
                MovementSimulation simulation = new(new(PhysicsScene, Radius, Height, new(-1.2f, Height * 0.5f + KinematicMotor.Skin, -0.1f - 0.037f * start)), Gravity);
                float last = 0f;

                for (int i = 0; i < 100; i++)
                {
                    float from = simulation.Position.x;
                    simulation.Simulate(0.02f, input);
                    float step = simulation.Position.x - from;
                    Assert.Greater(step, last * 0.7f, $"start {start} tick {i}");
                    last = step;
                }
            }
        }

        [Test]
        public void LowCeiling_IsPassed_WhereTheCapsuleFits([Values(1.79f, 1.82f)] float clearance, [Values("boxes", "mesh", "terrain")] string shape)
        {
            Create(Slope(0f), shape);
            CreateBox(new(6f, clearance + 1f, 0f), new(10f, 2f, 8f));

            foreach (float rate in Rates)
            {
                float progress = Walk(-1f, 0f, rate, true).Progress;

                if (clearance > Height)
                {
                    Assert.Greater(progress, 0.95f, $"{rate} Hz");
                }
                else
                {
                    Assert.Less(progress, 0.3f, $"{rate} Hz");
                }
            }
        }
    }
}
