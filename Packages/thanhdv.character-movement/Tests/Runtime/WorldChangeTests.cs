using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Several physics scenes at once, as on a server with several rooms, and characters that go from one to another.</summary>
    public sealed class WorldChangeTests
    {
        private const float DeltaTime = 0.02f;
        private const float Radius = 0.4f;

        private static int count;
        private readonly List<Scene> scenes = new();
        private readonly List<GameObject> created = new();

        [SetUp]
        public void SetUp() => MovementRunner.AutoSimulate = false;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            MovementRunner.AutoSimulate = true;

            foreach (GameObject go in created.Where(go => go != null))
            {
                Object.DestroyImmediate(go);
            }

            created.Clear();

            foreach (Scene scene in scenes)
            {
                yield return SceneManager.UnloadSceneAsync(scene);
            }

            scenes.Clear();
        }

        private Scene CreateScene(LocalPhysicsMode mode = LocalPhysicsMode.Physics3D)
        {
            Scene scene = SceneManager.CreateScene($"Room_{count++}", new CreateSceneParameters(mode));
            scenes.Add(scene);
            return scene;
        }

        private GameObject Create(string name, Scene scene, Vector3 at)
        {
            GameObject go = new(name);
            created.Add(go);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = at;
            return go;
        }

        private BoxCollider CreateBox(Scene scene, Vector3 center, Vector3 size)
        {
            BoxCollider box = Create("Box", scene, center).AddComponent<BoxCollider>();
            box.size = size;
            Physics.SyncTransforms();
            return box;
        }

        /// <summary>As Instantiate makes it: awake at once, in the active scene.</summary>
        private CharacterMover CreateMover(Vector3 at)
        {
            GameObject go = Create("Mover", SceneManager.GetActiveScene(), at);
            go.SetActive(false);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = Radius;
            capsule.center = new(0f, 0.9f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            return mover;
        }

        private static void Put(Component what, Scene scene) => SceneManager.MoveGameObjectToScene(what.gameObject, scene);

        private static void Step(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                MovementRunner.Step(DeltaTime);
            }
        }

        private static int CountProbes() => Resources.FindObjectsOfTypeAll<CapsuleCollider>().Where(capsule => capsule.name.EndsWith("PenetrationProbe")).Select(capsule => capsule.gameObject).Distinct().Count();

        [Test]
        public void Character_FollowsItsObject_IntoAnotherPhysicsScene()
        {
            Scene[] rooms = { CreateScene(), CreateScene() };
            float[] floors = { 0f, 0.1f };
            float[] walls = { 1f, 1.5f };
            CharacterMover mover = CreateMover(Vector3.up * 0.3f);

            for (int i = 0; i < 2; i++)
            {
                CreateBox(rooms[i], new(0f, floors[i] - 0.5f, 0f), new(20f, 1f, 20f));
                CreateBox(rooms[i], new(walls[i] + 0.5f, 2f, 0f), new(1f, 4f, 20f));
            }

            mover.MoveInput = Vector3.right;

            for (int trip = 0; trip < 100; trip++)
            {
                int room = trip % 2;
                mover.Teleport(new(walls[room] - Radius - 0.05f, floors[room] + 0.005f, 0f));
                Put(mover, rooms[room]);

                for (int tick = 0; tick < 5; tick++)
                {
                    Step();
                    Assert.LessOrEqual(mover.Position.x, walls[room] - Radius, $"trip {trip}, tick {tick}: into the wall");
                    Assert.AreEqual(floors[room], mover.Position.y, 0.02f, $"trip {trip}, tick {tick}: off the floor");
                    Assert.IsTrue(mover.IsGrounded);
                    Assert.AreEqual(rooms[room], mover.Support.gameObject.scene);
                }

                Assert.Greater(mover.Position.x, walls[room] - Radius - 0.02f, $"trip {trip}: does not get to the wall");
                Assert.AreEqual(1, mover.Contacts.Length);
                Assert.AreEqual(rooms[room], mover.Contacts[0].Collider.gameObject.scene);
            }
        }

        [Test]
        public void Overlaps_AreLeft_InEveryPhysicsScene()
        {
            Scene[] rooms = { SceneManager.GetActiveScene(), CreateScene(), CreateScene() };
            CharacterMover[] movers = new CharacterMover[3];

            for (int i = 0; i < 3; i++)
            {
                CreateBox(rooms[i], new(500f, -0.5f, 0f), new(20f, 1f, 20f));
                CreateBox(rooms[i], new(501f, 2f, 0f), new(1f, 4f, 20f));
                movers[i] = CreateMover(Vector3.zero);
                Put(movers[i], rooms[i]);
            }

            for (int round = 0; round < 10; round++)
            {
                foreach (CharacterMover mover in movers)
                {
                    mover.Teleport(new(500.5f - Radius + 0.1f, 0.005f, 0f));
                }

                Step();

                foreach (CharacterMover mover in movers)
                {
                    Assert.LessOrEqual(mover.Position.x, 500.5f - Radius + 1e-4f, mover.gameObject.scene.name);
                    Assert.IsFalse(mover.LastResult.Crushed);
                }
            }

            Assert.LessOrEqual(CountProbes(), 1 + rooms.Length + CountLeftOver());
        }

        /// <summary>Probes of scenes that tests before have not unloaded yet.</summary>
        private static int CountLeftOver() => SceneManager.sceneCount;

        [UnityTest]
        public IEnumerator Probes_GoWithTheirScene()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            Scene home = SceneManager.GetActiveScene();
            int before = CountProbes();

            for (int i = 0; i < 100; i++)
            {
                Scene room = CreateScene();
                CreateBox(room, new(1f, 1f, 0f), new(1f, 4f, 4f));
                Put(mover, room);
                mover.Teleport(new(0.2f, 0f, 0f));
                Step();
                Assert.LessOrEqual(mover.Position.x, 0.5f - Radius + 1e-4f, $"room {i}");
                Assert.AreEqual(before + 1, CountProbes(), $"room {i}");
                Put(mover, home);
                scenes.Remove(room);
                yield return SceneManager.UnloadSceneAsync(room);
                Assert.AreEqual(before, CountProbes(), $"after room {i}");
            }
        }

        [Test]
        public void Platform_ThatIsPutIntoAnotherPhysicsScene_LeavesItsRidersBehind()
        {
            Scene here = CreateScene();
            Scene there = CreateScene();
            BoxCollider box = CreateBox(here, new(0f, -0.5f, 0f), new(4f, 1f, 4f));
            MovingPlatform platform = box.gameObject.AddComponent<MovingPlatform>();
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Put(mover, here);
            Step(5);
            Assert.AreEqual(box, mover.Support);

            Put(platform, there);
            platform.MoveTo(new(1f, -0.5f, 0f), Quaternion.identity);
            Step();
            Assert.AreEqual(0f, mover.Position.x, 1e-5f);
            Assert.IsFalse(mover.IsGrounded);

            // And the other way round: it stood there, and goes there without the character.
            Put(platform, here);
            platform.Teleport(new(0f, -0.5f, 0f), Quaternion.identity);
            mover.Teleport(Vector3.up * 0.005f);
            Step(5);
            Put(mover, there);
            platform.MoveTo(new(1f, -0.5f, 0f), Quaternion.identity);
            Step();
            Assert.AreEqual(0f, mover.Position.x, 1e-5f);
            Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
        }

        /// <summary>
        /// Unity disables and enables what is put into another scene, and that drops all motion. Whoever wants to keep it restores it.
        /// </summary>
        [Test]
        public void MotionAndPhase_GoOn_WhenTheyAreRestoredInTheOtherPhysicsScene()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(Vector3.right, 10f, 0.2f, 4f), 1u, out int id));
            Step(5);
            CharacterState state = mover.CaptureState();
            Put(mover, CreateScene());
            Assert.AreEqual(0, mover.ActivePhaseId);
            Assert.AreEqual(Vector3.zero, mover.Velocity);
            mover.RestoreState(state);
            Step(4);
            Assert.AreEqual(id, mover.ActivePhaseId);
            Step();
            Assert.AreEqual(0, mover.ActivePhaseId);
            Assert.AreEqual(2f, mover.Position.x, 1e-4f);
        }

        /// <summary>From a room into the scene of what outlives all others.</summary>
        [Test]
        public void DontDestroyOnLoad_LeavesTheRoom()
        {
            Scene room = CreateScene();
            CreateBox(room, new(900f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(room, new(901f, 2f, 0f), new(1f, 4f, 20f));
            CreateBox(SceneManager.GetActiveScene(), new(900f, -0.5f, 0f), new(20f, 1f, 20f));
            CharacterMover mover = CreateMover(new(900f, 0.005f, 0f));
            Put(mover, room);
            mover.MoveInput = Vector3.right;
            Step(20);
            Assert.LessOrEqual(mover.Position.x, 900.5f - Radius);
            Object.DontDestroyOnLoad(mover.gameObject);
            Step(20);
            Assert.Greater(mover.Position.x, 900.5f, "stopped by a wall of the room");
        }

        /// <summary>Scenes without physics of their own share those of the others.</summary>
        [Test]
        public void SceneWithTheSamePhysics_HasTheSameFloor()
        {
            BoxCollider floor = CreateBox(SceneManager.GetActiveScene(), new(700f, -0.5f, 0f), new(20f, 1f, 20f));
            CharacterMover mover = CreateMover(new(700f, 0.005f, 0f));
            Step(3);
            Put(mover, CreateScene(LocalPhysicsMode.None));
            Step();
            Assert.AreEqual(floor, mover.Support);
        }

        [Test]
        public void Room_ToStandUp_IsLookedForInTheNewPhysicsScene()
        {
            Scene low = CreateScene();
            CreateBox(low, new(0f, 2f, 0f), new(4f, 1f, 4f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Assert.IsTrue(mover.TrySetHeight(1f));
            Put(mover, low);
            Assert.IsFalse(mover.TrySetHeight(1.8f));
            Put(mover, SceneManager.GetActiveScene());
            Assert.IsTrue(mover.TrySetHeight(1.8f));
        }

        [Test]
        public void Characters_MeetOnlyInTheSamePhysicsScene()
        {
            Scene room = CreateScene();
            CharacterMover walker = CreateMover(new(-1f, 0f, 0f));
            CharacterMover other = CreateMover(Vector3.zero);
            walker.Gravity = other.Gravity = Vector3.zero;
            walker.MoveInput = Vector3.right;
            Put(other, room);
            Step(50);
            Assert.Greater(walker.Position.x, 0.5f, "stopped by one in another room");

            walker.Teleport(new(-1f, 0f, 0f));
            Put(walker, room);
            Step(50);
            Assert.LessOrEqual(walker.Position.x, -2f * Radius + 1e-3f, "goes through one in the same room");
        }
    }
}
