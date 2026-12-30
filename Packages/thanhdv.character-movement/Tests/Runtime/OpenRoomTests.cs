using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Where there is nothing but the floor around, most queries are left out. Nobody may notice.</summary>
    public class OpenRoomTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float DeltaTime = 0.02f;
        private const int Ticks = 150;
        private readonly List<GameObject> characters = new();

        [SetUp]
        public void SetUp()
        {
            MovementRunner.AutoSimulate = false;
            characters.Clear();
        }

        [TearDown]
        public void TearDown() => MovementRunner.AutoSimulate = true;

        public enum Way
        {
            Flat,
            Seam,
            Ledge,
            StepUp,
            StepDown,
            SlopeUp,
            SlopeDown,
            Steep,
            SlopeEnd,
            SteepSlopeEnd,
            Roof,
            Flush,
            Wall,
            Crossbar,
            Curb,
            Ball,
            Pole,
        }

        [Test, Pairwise]
        public void Room_ChangesNothing([Values] Way way, [Values(2f, 7f)] float speed, [Values] bool jumps, [Values] bool isTogether)
        {
            Build(way);
            List<Step> expected = null;

            // Beside the whole way there is a thin wall that it never touches, so it has to look for everything.
            BoxCollider plate = CreateBox(new(0f, 0f, Radius + 0.1f), new(60f, 40f, 0.01f));

            if (way != Way.Ball && way != Way.Pole)
            {
                expected = Walk(speed, jumps, false);
            }

            Object.DestroyImmediate(plate.gameObject);
            Physics.SyncTransforms();

            // Beside something round it is led aside, and would get to that wall. Then only whether they look around together.
            expected ??= Walk(speed, jumps, false);
            List<Step> actual = Walk(speed, jumps, isTogether);

            for (int i = 0; i < Ticks; i++)
            {
                string at = $"tick {i}: {actual[i].Place:F5} instead of {expected[i].Place:F5}";
                Assert.Less((actual[i].Place - expected[i].Place).magnitude, 1e-4f, at);
                Assert.AreEqual(expected[i].Support, actual[i].Support, at);
            }
        }

        /// <summary>As when others push it straight over the end of a slope: it is put down where the slope is, not where it was.</summary>
        [Test, Pairwise]
        public void EndOfSlope_IsWhereTheCharacterComesDown([Values(-44f, -30f, -10f, 10f, 30f, 44f)] float angle, [Values(0f, 5f, 12f)] float speed, [Values(0f, 0.1f, 0.2f)] float push,
            [Values(0f, 0.12f)] float curb)
        {
            Quaternion turn = Quaternion.Euler(0f, 0f, angle);
            CreateBox(turn * new Vector3(-5f, -0.5f, 0f), new(10f, 1f, 20f), turn);

            if (curb > 0f)
            {
                // Not yet near where it starts.
                CreateBox(new(0.75f, -1f + curb, 0f), new(0.2f, 1f, 20f));
            }

            BoxCollider plate = CreateBox(new(0f, 0f, Radius + 0.1f), new(60f, 40f, 0.01f));
            Vector3 normal = turn * Vector3.up;

            for (float back = -0.5f; back < 0.6f; back += 0.05f)
            {
                for (float height = KinematicMotor.Skin; height < 0.35f; height += 0.03f)
                {
                    Vector3 start = normal * (Radius + height) + turn * Vector3.right * back + Vector3.up * (0.5f * Height - Radius);
                    plate.enabled = true;
                    Collider expected = Move(out Vector3 expectedPlace);
                    plate.enabled = false;
                    Collider actual = Move(out Vector3 place);
                    string at = $"{back:F2} past the end, {height:F3} above: {place:F5} instead of {expectedPlace:F5}";
                    Assert.Less((place - expectedPlace).magnitude, 1e-4f, at);
                    Assert.AreEqual(expected, actual, at);

                    Collider Move(out Vector3 end)
                    {
                        KinematicMotor motor = new(PhysicsScene, Radius, Height, start);
                        MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed }, DeltaTime);
                        Collider support = push > 0f ? motor.Shift(Vector3.right * push, Vector3.zero, out _) : result.Support;
                        end = motor.Position;
                        return support;
                    }
                }
            }
        }

        /// <summary>Two floors at almost the same height. The higher one carries the character, however little that is.</summary>
        [Test]
        public void FloorsAlongside_ShareNothing([Values(0f, 3e-5f, 7.5e-5f, 3e-4f)] float raise, [Values(0f, 5f)] float speed)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(5.05f, -0.25f + raise, 0f), new(10f, 0.5f, 20f));
            BoxCollider plate = CreateBox(new(0f, 0f, Radius + 0.1f), new(60f, 40f, 0.01f));

            for (float x = -0.2f; x < 0.3f; x += 0.0125f)
            {
                plate.enabled = true;
                Collider expected = Move(out Vector3 expectedPlace);
                plate.enabled = false;
                Collider actual = Move(out Vector3 place);
                Assert.AreEqual(expected, actual, $"from {x:F4}");
                Assert.Less((place - expectedPlace).magnitude, 1e-5f, $"from {x:F4}");

                Collider Move(out Vector3 end)
                {
                    KinematicMotor motor = new(PhysicsScene, Radius, Height, new(x, 0.5f * Height + KinematicMotor.Skin, 0f));
                    MovementResult result = motor.Move(new MovementRequest { SelfVelocity = Vector3.right * speed }, DeltaTime);
                    end = motor.Position;
                    return result.Support;
                }
            }
        }

        private struct Step
        {
            public Vector3 Place;
            public Collider Support;
        }

        private void Build(Way way)
        {
            CreateBox(new(-10f, -0.5f, 0f), new(20f, 1f, 20f));

            if (way == Way.Ledge)
            {
                CreateBox(new(10f, -3.5f, 0f), new(20f, 1f, 20f));
                return;
            }

            float angle = way switch
            {
                Way.SlopeUp => 30f,
                Way.SlopeDown or Way.SlopeEnd or Way.Roof => -30f,
                Way.SteepSlopeEnd => -44f,
                Way.Steep => 60f,
                _ => 0f,
            };
            bool ends = way is Way.SlopeEnd or Way.SteepSlopeEnd or Way.Roof;
            float length = ends ? 2.03f : 20f;
            float rise = way switch { Way.StepUp => 0.2f, Way.StepDown => -0.2f, _ => 0f };
            Quaternion turn = Quaternion.Euler(0f, 0f, angle);
            CreateBox(Vector3.up * rise + turn * new Vector3(0.5f * length, -0.5f, 0f), new(length, 1f, 20f), turn);

            if (ends)
            {
                // Deep below, or not much below where the slope ends.
                CreateBox(new(10f, way == Way.Roof ? -2f : -6.5f, 0f), new(20f, 1f, 20f));
            }

            switch (way)
            {
                case Way.Flush:
                    CreateBox(new(2.5f, -0.25f, 0f), new(1f, 0.5f, 20f));
                    break;
                case Way.Wall:
                    CreateBox(new(2.5f, 2f, 0f), new(1f, 4f, 20f));
                    break;
                case Way.Crossbar:
                    CreateBox(new(2.5f, 1.5f, 0f), new(0.2f, 0.2f, 20f));
                    break;
                case Way.Curb:
                    CreateBox(new(2.5f, 0.05f, 0f), new(0.3f, 0.1f, 20f));
                    break;
                case Way.Ball:
                case Way.Pole:
                    GameObject round = GameObject.CreatePrimitive(way == Way.Ball ? PrimitiveType.Sphere : PrimitiveType.Capsule);
                    SceneManager.MoveGameObjectToScene(round, Scene);
                    round.transform.position = new(2.5f, 0.3f, 0.1f);
                    Physics.SyncTransforms();
                    break;
            }
        }

        private List<Step> Walk(float speed, bool jumps, bool isTogether)
        {
            CharacterMover mover = Create(new(-1f, 0f, 0f), speed);

            for (int i = 0; isTogether && i < 5; i++)
            {
                Create(new(-1.5f + 0.2f * i, 0f, 0.3f * (i - 2)), speed);
            }

            List<Step> steps = new();

            for (int i = 0; i < Ticks; i++)
            {
                if (jumps && i % 40 == 15)
                {
                    mover.Jump();
                }

                MovementRunner.Step(PhysicsScene, DeltaTime);
                steps.Add(new Step { Place = mover.Position, Support = mover.Support });
            }

            foreach (GameObject character in characters)
            {
                Object.DestroyImmediate(character);
            }

            characters.Clear();
            Physics.SyncTransforms();
            return steps;
        }

        private CharacterMover Create(Vector3 feet, float speed)
        {
            GameObject go = new("Character");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = feet + Vector3.up * KinematicMotor.Skin;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.radius = Radius;
            capsule.height = Height;
            capsule.center = Vector3.up * (0.5f * Height);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            mover.MoveInput = Vector3.right;
            mover.MoveSpeed = speed;
            mover.ContactRule = _ => CharacterContact.Pass;
            characters.Add(go);
            return mover;
        }
    }
}
