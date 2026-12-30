using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What characters that stand close together know of the world together must be what the physics has.</summary>
    public sealed class SharedSurroundingsTests : PhysicsSceneTestBase
    {
        private const float DeltaTime = 0.02f;
        private const int Few = 6;
        private readonly List<GameObject> created = new();
        private bool syncs;

        [SetUp]
        public void SetUp()
        {
            MovementRunner.AutoSimulate = false;
            syncs = Physics.autoSyncTransforms;
            Physics.autoSyncTransforms = false;
        }

        [TearDown]
        public void TearDown()
        {
            Surroundings.Forget();
            Physics.autoSyncTransforms = syncs;
            MovementRunner.AutoSimulate = true;
            DestroyAll();
        }

        private void DestroyAll()
        {
            created.ForEach(UnityEngine.Object.DestroyImmediate);
            created.Clear();
        }

        private GameObject Create(string name, Vector3 at, Quaternion turn)
        {
            GameObject go = new(name);
            go.SetActive(false);
            created.Add(go);
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.SetPositionAndRotation(at, turn);
            return go;
        }

        private BoxCollider CreateBox(Vector3 at, Vector3 size, Quaternion turn)
        {
            GameObject go = Create("Box", at, turn);
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            go.SetActive(true);
            return box;
        }

        private CharacterMover CreateMover(Vector3 at, float radius = 0.4f)
        {
            GameObject go = Create("Mover", at, Quaternion.identity);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.radius = radius;
            capsule.height = 1.8f;
            capsule.center = 0.9f * Vector3.up;
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            return mover;
        }

        /// <summary>Its transform is turned already, but the physics has it as it was until the next step. That is what the characters meet.</summary>
        /// <param name="later">With the last two its bounds would be the same as before.</param>
        [Test]
        public void Bank_ThatIsTurnedLater_LeadsAsBefore([Values("turned", "turned and grown", "mirrored")] string later)
        {
            Vector3[] expected = WalkBesideBank(null);
            DestroyAll();
            CollectionAssert.AreEqual(expected, WalkBesideBank(later));
        }

        /// <summary>Down stairs with a steep bank beside them.</summary>
        private Vector3[] WalkBesideBank(string later)
        {
            const float Tread = 0.29f;
            const float Rise = 0.15f;
            Vector3 along = new Vector3(1f, -Rise / Tread, 0f).normalized;
            CreateBox(new(-5f, -2f, 0f), new(10f, 4f, 12f), Quaternion.identity);

            for (int i = 0; i < 45; i++)
            {
                CreateBox(new((i + 0.5f) * Tread, -(i + 1f) * Rise - 2f, 0f), new(Tread, 4f, 12f), Quaternion.identity);
            }

            Vector3 normal = Quaternion.AngleAxis(-60f, along) * Vector3.Cross(Vector3.forward, along);
            BoxCollider bank = CreateBox(new Vector3(0f, 0f, 0.91f) - normal * 0.22f, new(28f, 0.44f, 9f), Quaternion.LookRotation(Vector3.Cross(along, normal), normal));
            CharacterMover[] movers = new CharacterMover[6];

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(-1.1f - 0.86f * i, 0.006f, -0.12f));
                movers[i].ContactRule = _ => CharacterContact.Pass;
            }

            Physics.SyncTransforms();

            for (int i = 0; i < 7; i++)
            {
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
            }

            Assert.IsTrue(movers[0].IsGrounded, "setup");
            Vector3 size = bank.bounds.size;
            Quaternion turn = bank.transform.rotation;
            bank.transform.rotation = later == null ? turn : later == "mirrored" ? new Quaternion(-turn.x, -turn.y, turn.z, turn.w) : Quaternion.identity;
            bank.transform.localScale = later == "turned and grown" ? new Vector3(size.x / bank.size.x, size.y / bank.size.y, size.z / bank.size.z) : Vector3.one;
            movers[0].MoveInput = new Vector3(1f, 0f, 0.5f).normalized;
            Vector3[] places = new Vector3[115];

            for (int i = 0; i < places.Length; i++)
            {
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
                places[i] = movers[0].Position;
            }

            return places;
        }

        /// <summary>
        /// Boxes turned at random, also below a parent that is scaled and turned, which the physics takes for boxes of another shape, and
        /// also turned, moved or grown a little without telling the physics. Whatever steep face a ray meets must not have been ruled out.
        /// </summary>
        [Test, Pairwise]
        public void SteepFace_ThatARayMeets_IsNotRuledOut([Values(false, true)] bool isScaled, [Values(null, "turned", "turned a little", "mirrored", "moved", "grown")] string later, [Values(1f, 0.05f, 0.001f)] float size)
        {
            const float MostUpward = 0.64f;
            System.Random random = new(337);
            float Draw(float from, float to) => from + (to - from) * (float)random.NextDouble();
            Quaternion DrawTurn() => Quaternion.Euler(Draw(-180f, 180f), Draw(-180f, 180f), Draw(-180f, 180f));
            GameObject parent = Create("Parent", new(0f, 12f, 0f), isScaled ? Quaternion.Euler(8f, 13f, 35f) : Quaternion.identity);
            parent.transform.localScale = isScaled ? new Vector3(2.75f, 0.61f, -1.7f) : Vector3.one;
            parent.SetActive(true);
            BoxCollider box = CreateBox(parent.transform.position, new(2f, 1f, 0.5f), Quaternion.identity);
            box.transform.SetParent(parent.transform, false);
            box.transform.localPosition = Vector3.zero;
            List<CharacterMover> movers = new();

            for (int i = 0; i < 4; i++)
            {
                movers.Add(CreateMover(parent.transform.position + 0.9f * i * Vector3.right));
            }

            Vector3 place = parent.transform.position + 4f * Vector3.up;
            int met = 0;
            int ruledOut = 0;

            for (int i = 0; i < 600; i++)
            {
                // Also large ones: a little of their size is a lot for a character.
                float large = size * (i % 3 == 0 ? 100f : i % 3 == 1 ? 10f : 1f);
                Vector3 axis = Vector3.zero;
                axis[random.Next(3)] = random.Next(2) * 2f - 1f;
                box.size = large * new Vector3(2f, 1f, i % 3 == 1 ? 0.5f : 1f);
                box.center = 0.4f * box.size;
                box.transform.localPosition = Vector3.zero;
                box.transform.localScale = Vector3.one;
                box.transform.localRotation = i % 4 == 0 ? Quaternion.Euler(0f, Draw(-180f, 180f), 0f) : DrawTurn();
                Physics.SyncTransforms();

                // Some place on it comes near the characters.
                Vector3 toward = DrawTurn() * Vector3.forward;
                Assert.IsTrue(box.Raycast(new Ray(box.bounds.center - 8f * large * toward, toward), out RaycastHit near, 10f * large), "setup");
                box.transform.position += place - near.point;
                Physics.SyncTransforms();

                switch (later)
                {
                    case "turned":
                        box.transform.localRotation = i % 2 == 0 ? Quaternion.identity : DrawTurn();
                        break;
                    case "turned a little":
                        box.transform.rotation = Quaternion.AngleAxis(Draw(0.2f, 3f), DrawTurn() * Vector3.up) * box.transform.rotation;
                        break;
                    case "mirrored":
                        Vector3 middle = box.transform.TransformPoint(box.center);
                        Quaternion turn = box.transform.rotation;
                        box.transform.rotation = new Quaternion(turn.x, -turn.y, -turn.z, turn.w);
                        box.transform.position += middle - box.transform.TransformPoint(box.center);
                        break;
                    case "moved":
                        box.transform.localPosition += large * Draw(0.001f, 0.01f) * (box.transform.localRotation * axis);
                        break;
                    case "grown":
                        box.transform.localScale += Draw(0.001f, 0.01f) * axis;
                        break;
                }

                Surroundings.Begin(movers);
                Surroundings.Area area = Surroundings.Find(PhysicsScene, ~0, new Bounds(parent.transform.position, 2f * Vector3.one), 5f);
                Assert.IsNotNull(area, "setup");

                for (int k = 0; k < 6; k++)
                {
                    Vector3 way = Quaternion.Slerp(Quaternion.identity, DrawTurn(), 0.15f) * -near.normal;

                    if (!box.Raycast(new Ray(place - 0.8f * way, way), out RaycastHit hit, 1.6f))
                    {
                        continue;
                    }

                    Vector3 from = hit.point + 0.013f * hit.normal;
                    bool mayLean = area.MayLean(new Bounds(from, 0.1f * Vector3.one), from, Vector3.up, MostUpward);

                    if (hit.normal.y > 0.01f && hit.normal.y < MostUpward)
                    {
                        met++;
                        Assert.IsTrue(mayLean, $"box {i}, normal {hit.normal:F4}");
                    }
                    else
                    {
                        ruledOut += mayLean ? 0 : 1;
                    }
                }

                Surroundings.Forget();
            }

            Assert.Greater(met, 200, "steep faces");
            Assert.IsTrue(isScaled || later != null || ruledOut > 200, "it is of no use otherwise");
        }

        /// <summary>Its face is too steep to walk on, and hardly turned it no longer looks so by the transform.</summary>
        [Test]
        public void SteepFace_OfASmallBox_IsNotRuledOut([Values(0.02f, 0.1f, 0.5f)] float size)
        {
            const float MostUpward = 0.64f;
            BoxCollider box = CreateBox(Vector3.zero, size * Vector3.one, Quaternion.Euler(50.5f, 0f, 0f));
            List<CharacterMover> movers = new();

            for (int i = 0; i < 4; i++)
            {
                movers.Add(CreateMover(new(0.9f * i, 0.5f, 0f)));
            }

            Physics.SyncTransforms();
            Vector3 normal = box.transform.up;
            box.transform.rotation = Quaternion.Euler(49.4f, 0f, 0f);
            Assert.IsTrue(box.Raycast(new Ray(normal, -normal), out RaycastHit hit, 2f) && hit.normal.y < MostUpward, "setup");
            Assert.Greater(box.transform.up.y, MostUpward, "setup");
            Vector3 from = hit.point + 0.005f * hit.normal;
            Surroundings.Begin(movers);
            Surroundings.Area area = Surroundings.Find(PhysicsScene, ~0, new Bounds(from, 2f * Vector3.one), 5f);
            Assert.IsNotNull(area, "setup");
            Assert.IsTrue(area.MayLean(new Bounds(from, 0.2f * Vector3.one), from, Vector3.up, MostUpward));
            Surroundings.Forget();
        }

        /// <summary>From far along a face, a little that its direction is off is a lot. Whoever stands just in front of it may seem to be behind.</summary>
        [Test]
        public void SteepFace_SeenFromFarAlongIt_IsNotRuledOut([Values(0.2f, 0.4f, 1f, 3f)] float size)
        {
            const float MostUpward = 0.64f;
            System.Random random = new(338);
            float Draw(float from, float to) => from + (to - from) * (float)random.NextDouble();
            BoxCollider box = CreateBox(Vector3.zero, size * Vector3.one, Quaternion.identity);
            List<CharacterMover> movers = new();

            for (int i = 0; i < 4; i++)
            {
                movers.Add(CreateMover(new(0.9f * i, 0.5f, 0f)));
            }

            // From then on they are known, and not taken for something that leans.
            MovementRunner.Step(PhysicsScene, DeltaTime, false);
            int seen = 0;
            int ruledOut = 0;

            for (int i = 0; i < 1000; i++)
            {
                Quaternion turn = Quaternion.Euler(Draw(-80f, -5f), Draw(-180f, 180f), 0f);
                box.transform.rotation = turn;
                Physics.SyncTransforms();
                Vector3 normal = turn * Vector3.forward;
                Vector3 along = turn * Vector3.right * (i % 2 * 2f - 1f);
                Vector3 from = Draw(0.5f * size + 0.1f, 20f) * along + (0.5f * size + Draw(0.0005f, 0.005f)) * normal;

                // Without telling the physics, and so little that it still seems to be the same.
                box.transform.rotation = Quaternion.AngleAxis(Draw(0f, 0.2f), new Vector3(Draw(-1f, 1f), Draw(-1f, 1f), Draw(-1f, 1f)).normalized) * turn;

                if (normal.y >= MostUpward || !box.Raycast(new Ray(from, 0.5f * size * normal - from), out RaycastHit hit, 30f) || Vector3.Dot(hit.normal, normal) < 0.999f)
                {
                    continue;
                }

                seen++;
                Surroundings.Begin(movers);
                Surroundings.Area area = Surroundings.Find(PhysicsScene, ~0, new Bounds(Vector3.zero, Vector3.one), 5f);
                Assert.IsNotNull(area, "setup");
                Assert.IsTrue(area.MayLean(new Bounds(from, 50f * Vector3.one), from, Vector3.up, MostUpward), $"{i}: {turn.eulerAngles}, from {from}");
                ruledOut += area.MayLean(new Bounds(from, 50f * Vector3.one), from - 0.3f * normal, Vector3.up, MostUpward) ? 0 : 1;
                Surroundings.Forget();
            }

            Assert.Greater(seen, 300);
            Assert.Greater(ruledOut, 0, "It is never used.");
        }

        /// <summary>Also not when there is suddenly more around them, or when they press together. Only a level without precedent may need more room once.</summary>
        [Test]
        public void Throng_MakesNoGarbage()
        {
            CreateBox(new(0f, -0.5f, 0f), new(60f, 1f, 60f), Quaternion.identity);
            CreateBox(new(4f, 2f, 0f), new(1f, 4f, 40f), Quaternion.identity);
            CharacterMover[] movers = new CharacterMover[50];
            BoxCollider[] boxes = new BoxCollider[60];
            Func<CharacterMover, CharacterContact> rule = _ => CharacterContact.Push;

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(-0.9f * (i % 7), 0.005f, 0.9f * (i / 7 - 3)));
                movers[i].ContactRule = i % 2 == 0 ? rule : null;
            }

            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i] = CreateBox(new(-5f + 0.9f * (i % 10), 0.05f, 0.9f * (i / 10 - 3)), new(0.4f, 0.3f, 0.4f), Quaternion.Euler(i % 3 * 20f, 25f * i, 0f));
                boxes[i].enabled = false;
            }

            Physics.SyncTransforms();

            RunAllConstructors();

            Walk(60);
            SetBoxes(4);
            Walk(60);
            SetBoxes(0);
            Walk(20);
            using ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 8192,
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);
            int before = recorder.Count;
            byte[] control = new byte[64];
            GC.KeepAlive(control);
            int counted = recorder.Count - before;
            Assert.Greater(counted, 0, "setup: it counts");
            before = recorder.Count;
            Walk(60);
            SetBoxes(boxes.Length);
            Walk(120);
            int made = recorder.Count - before;
            Assert.Zero(made, "allocations");

            void SetBoxes(int count)
            {
                for (int i = 0; i < boxes.Length; i++)
                {
                    boxes[i].enabled = i < count;
                }

                Physics.SyncTransforms();
            }

            void Walk(int ticks)
            {
                for (int tick = 0; tick < ticks; tick++)
                {
                    foreach (CharacterMover mover in movers)
                    {
                        mover.MoveInput = Vector3.ClampMagnitude(new Vector3(3.5f, 0f, 0f) - mover.Position, 1f);
                    }

                    MovementRunner.Step(PhysicsScene, DeltaTime, false);
                }
            }
        }

        /// <summary>All of them come to nearly the same place at once, so that each is close to all others.</summary>
        [Test]
        public void Throng_ThatIsThereAtOnce_MakesNoGarbage()
        {
            CharacterMover[] movers = new CharacterMover[50];

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(2f * i, 4f, 0f));
                movers[i].ContactRule = _ => CharacterContact.Push;
            }

            Step();
            // What happens once, when two meet for the first time, does not count.
            movers[1].Teleport(movers[0].Position + 0.5f * Vector3.right);
            Step();

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i].Teleport(new(0.035f * (i % 10), 4f, 0.035f * (i / 10)));
                movers[i].AddImpulse((i % 2 == 0 ? 2f : -2f) * Vector3.right);
            }

            using ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 8192,
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);
            Step();
            int made = recorder.Count;
            Assert.Zero(made, "allocations");

            void Step()
            {
                Physics.SyncTransforms();
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
            }
        }

        /// <summary>The room for it is made when it is enabled, wherever the lists have to grow.</summary>
        [Test]
        public void CharacterThatJoins_MakesNoGarbageInItsFirstTick([Values(4, 16, 50, 64, 128)] int before)
        {
            RunAllConstructors();
            ForgetRoom();
            CreateBox(new(75f, -0.5f, 0f), new(400f, 1f, 12f), Quaternion.identity);

            for (int i = 0; i < before; i++)
            {
                CreateMover(new(1f * i, 0.006f, 0f));
            }

            Step();
            Step();

            for (int i = 0; i < 3; i++)
            {
                CreateMover(new(-1f - i, 0.006f, 0f));
                using ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 8192,
                    ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);
                Step();
                int made = recorder.Count;
                Assert.Zero(made, $"allocations, {i}");
            }

            void Step()
            {
                Physics.SyncTransforms();
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
            }
        }

        /// <summary>When all of a pool were enabled together once before, there is room for all of them, also for one that a rule enables.</summary>
        [Test]
        public void CharacterOfAPool_ThatARuleEnables_MakesNoGarbage([Values(16, 17, 50, 64)] int others)
        {
            RunAllConstructors();
            ForgetRoom();
            CreateBox(new(75f, -0.5f, 0f), new(400f, 1f, 12f), Quaternion.identity);
            CharacterMover joining = CreateMover(new(100f, 0.006f, 3f));
            CharacterMover pusher = CreateMover(new(0f, 0.006f, 0f));
            CreateMover(new(0.81f, 0.006f, 0f));

            for (int i = 2; i < others; i++)
            {
                CreateMover(new(3f * i, 0.006f, 0f));
            }

            joining.enabled = false;
            bool joins = false;
            bool hasJoined = false;
            pusher.MoveInput = Vector3.right;
            pusher.ContactRule = _ =>
            {
                if (joins && !hasJoined)
                {
                    hasJoined = joining.enabled = true;
                }

                return CharacterContact.Push;
            };

            // What only the first contact of all makes is not from the one that joins.
            Step();
            Step();
            Step();
            joins = true;

            using ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 8192,
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);

            for (int i = 0; i < 20 && !hasJoined; i++)
            {
                Step();
            }

            // Asserts make garbage too.
            int inThatTick = recorder.Count;
            Step();
            int made = recorder.Count;
            Assert.IsTrue(hasJoined, "setup");
            Assert.Zero(inThatTick, "allocations in the tick of the rule");
            Assert.Zero(made, "allocations in the next one");

            void Step()
            {
                Physics.SyncTransforms();
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
            }
        }

        /// <summary>As if there had never been more characters than now, that is none. Tests before this one may have had many.</summary>
        private static void ForgetRoom()
        {
            Type contacts = typeof(MovementRunner).Assembly.GetType("ThanhDV.CharacterMovement.CharacterContacts", true);
            Type turns = typeof(MovementRunner).Assembly.GetType("ThanhDV.CharacterMovement.CharacterTurns", true);
            ((List<CharacterMover>)Find(typeof(MovementRunner), "Movers").GetValue(null)).TrimExcess();
            ((List<CharacterMover>)Find(typeof(MovementRunner), "Moving").GetValue(null)).TrimExcess();
            Find(typeof(MovementRunner), "room").SetValue(null, 0);
            Shrink(turns, "passes", 0);
            Shrink(contacts, "met", 0);
            Shrink(contacts, "places", 16);
            Shrink(contacts, "pairs", 64);

            static FieldInfo Find(Type type, string name)
            {
                FieldInfo field = type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
                Assert.IsNotNull(field, name);
                return field;
            }

            static void Shrink(Type type, string name, int count)
            {
                FieldInfo field = Find(type, name);
                field.SetValue(null, Array.CreateInstance(field.FieldType.GetElementType(), count));
            }
        }

        /// <summary>A rule may create others in the middle of a tick. The lists that are in use then must not be replaced.</summary>
        [Test]
        public void CharactersCreatedWithinARule_DoNotChangeTheTick()
        {
            Vector3[] expected = Run(0);
            Vector3[] actual = Run(600);

            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i], actual[i], $"character {i}");
            }

            Vector3[] Run(int others)
            {
                ForgetRoom();
                CharacterMover[] movers = new CharacterMover[16];
                CreateBox(new(0f, -0.5f, 0f), new(40f, 1f, 40f), Quaternion.identity);
                bool isDone = false;

                for (int i = 0; i < movers.Length; i++)
                {
                    movers[i] = CreateMover(new(0.85f * (i % 4), 0.006f, 0.85f * (i / 4)));
                    movers[i].MoveInput = new Vector3(1.3f, 0f, 1.3f) - movers[i].Position;
                    movers[i].ContactRule = _ =>
                    {
                        for (int k = 0; k < others && !isDone; k++)
                        {
                            CreateMover(new(100f + 2f * (k % 30), 50f, 2f * (k / 30)));
                        }

                        isDone = true;
                        return CharacterContact.Push;
                    };
                }

                for (int i = 0; i < 10; i++)
                {
                    Physics.SyncTransforms();
                    MovementRunner.Step(PhysicsScene, DeltaTime, false);
                }

                Assert.IsTrue(isDone, "setup");
                Vector3[] places = Array.ConvertAll(movers, mover => mover.Position);
                DestroyAll();
                return places;
            }
        }

        /// <summary>More than there is room for: then each one looks around by itself.</summary>
        [Test]
        public void ManyTiles_MakeNoGarbage()
        {
            CharacterMover[] movers = new CharacterMover[50];
            CreateBox(new(30f, -0.5f, 3f), new(15f, 1f, 12f), Quaternion.identity);

            for (int i = 0; i < 53 * 53; i++)
            {
                CreateBox(new(0.15f * (i % 53), -0.5f, 0.15f * (i / 53)), new(0.15f, 1f, 0.15f), Quaternion.identity);
            }

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(27f + 0.9f * (i % 8), 0.006f, 0.9f * (i / 8)));
                movers[i].MoveInput = Vector3.right;
            }

            AssertNoGarbage(movers, mover => mover.Teleport(mover.Position + new Vector3(-26.6f, 0f, 0.4f)));

            foreach (CharacterMover mover in movers)
            {
                Assert.IsTrue(mover.IsGrounded);
            }
        }

        /// <summary>Thousands of them around a single character.</summary>
        [Test]
        public void SmallTiles_MakeNoGarbage()
        {
            const int side = 45;
            const float size = 0.015f;
            CharacterMover[] movers = new CharacterMover[50];
            CreateBox(new(30f, -0.5f, 3f), new(15f, 1f, 12f), Quaternion.identity);

            for (int i = 0; i < side * side; i++)
            {
                CreateBox(new(size * (i % side), -0.5f, size * (i / side)), new(size, 1f, size), Quaternion.identity);
            }

            // For the first few.
            for (int i = 0; i < 90; i++)
            {
                CreateBox(new(0.5f * (i % 15), -0.5f, 0.5f * (i / 15) - 20f), new(0.5f, 1f, 0.5f), Quaternion.identity);
            }

            // Below all that is not on them.
            CreateBox(new(0f, -1.5f, 0f), new(60f, 1f, 60f), Quaternion.identity);

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(27f + 0.9f * (i % 8), 0.006f, 0.9f * (i / 8)));
                movers[i].MoveInput = Vector3.right;
            }

            AssertNoGarbage(movers, mover => mover.Teleport(mover.Position + new Vector3(-26.68f, 0f, Array.IndexOf(movers, mover) < Few ? -19f : -0.58f)));

            // The others may be beside them.
            Assert.IsTrue(movers[8].IsGrounded);
            Assert.AreEqual(0f, movers[8].Position.y, 0.02f);
        }

        [Test]
        public void ManyPlatforms_MakeNoGarbage()
        {
            const int Platforms = 40;
            CharacterMover[] movers = new CharacterMover[Few + 1];
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 20f), Quaternion.identity);

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(10f * (i + 1), 0.006f, 0f));
            }

            // One for each of the first few, all others around the last one.
            MovingPlatform[] platforms = new MovingPlatform[Few + Platforms];

            for (int i = 0; i < platforms.Length; i++)
            {
                bool isAlone = i < Few;
                Quaternion turn = Quaternion.AngleAxis(isAlone ? 0f : 360f * (i - Few) / Platforms, Vector3.up);
                BoxCollider box = CreateBox(movers[Mathf.Min(i, Few)].Position + turn * new Vector3(0.8f, 1f, 0f), new(0.4f, 1.8f, 0.05f), turn);
                box.gameObject.SetActive(false);
                platforms[i] = box.gameObject.AddComponent<MovingPlatform>();
                box.gameObject.SetActive(true);
            }

            AssertNoGarbage(movers, mover =>
            {
                int k = Array.IndexOf(movers, mover);

                for (int i = k; i < (k < Few ? k + 1 : platforms.Length); i++)
                {
                    Transform place = platforms[i].transform;
                    platforms[i].MoveTo(place.position - place.right * 0.3f, place.rotation);
                }
            });
        }

        /// <summary>Switched on only after the platform is there.</summary>
        [Test]
        public void ManyPartsOfAPlatform_MakeNoGarbage()
        {
            BoxCollider deck = CreateBox(new(0f, -0.5f, 0f), new(100f, 1f, 20f), Quaternion.identity);
            deck.gameObject.SetActive(false);
            MovingPlatform platform = deck.gameObject.AddComponent<MovingPlatform>();
            deck.gameObject.SetActive(true);
            GameObject parts = new();
            parts.transform.SetParent(platform.transform, false);
            parts.SetActive(false);

            for (int i = 0; i < 300; i++)
            {
                CreateBox(new(40f + 0.1f * (i % 20), 1f, 0.1f * (i / 20)), 0.1f * Vector3.one, Quaternion.identity).transform.SetParent(parts.transform, true);
            }

            CharacterMover[] movers = new CharacterMover[Few + 1];

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i] = CreateMover(new(2f * i, 0.006f, 0f));
            }

            Vector3 start = platform.transform.position;
            float way = 0f;
            float last = 0f;

            AssertNoGarbage(movers, mover =>
            {
                if (mover == movers[Few])
                {
                    parts.SetActive(true);
                    last = mover.Position.x;
                }

                platform.MoveTo(start + Vector3.right * (way += 0.01f), Quaternion.identity);
            });

            Assert.Greater(movers[Few].Position.x, last + 5e-3f, "setup: it moves in the tick that counts");
        }

        [Test]
        public void ManyThatTurnOrGrow_MakeNoGarbage([Values("turn", "turn and pass", "grow")] string how)
        {
            CharacterMover[] movers = new CharacterMover[56];

            for (int i = 0; i < movers.Length; i++)
            {
                // The first few are far from the others.
                movers[i] = CreateMover(new(0.9f * (i % 8), 4f, 0.9f * (i / 8) - (i < Few ? 100f : 0f)));

                if (how == "turn and pass")
                {
                    movers[i].ContactRule = _ => CharacterContact.Pass;
                }

                if (how == "grow")
                {
                    movers[i].TrySetHeight(1f);
                }
            }

            AssertNoGarbage(movers, mover =>
            {
                if (how == "grow")
                {
                    mover.TrySetHeight(1.8f);
                }
                else
                {
                    mover.DesiredUp = new(0.6f, 0.8f, 0f);
                }
            });

            Assert.AreEqual(1.8f, movers[0].Motor.Height, 1e-3f);

            if (how != "turn")
            {
                Assert.AreEqual(how == "grow" ? 0f : 0.6f, movers[0].Up.x, 1e-3f);
            }
        }

        /// <summary>What happens once, when something is used for the first time, does not count.</summary>
        private static void RunAllConstructors()
        {
            foreach (Type type in typeof(CharacterMover).Assembly.GetTypes())
            {
                if (!type.ContainsGenericParameters)
                {
                    RuntimeHelpers.RunClassConstructor(type.TypeHandle);
                }
            }
        }

        /// <param name="act">Within what is measured. The first few do it before that.</param>
        private void AssertNoGarbage(CharacterMover[] movers, Action<CharacterMover> act)
        {
            RunAllConstructors();
            Step();
            Act(0, Few);
            Act(Few, movers.Length);

            void Act(int from, int to)
            {
                using ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 32768,
                    ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);

                for (int i = from; i < to; i++)
                {
                    act(movers[i]);
                }

                Step();
                int made = recorder.Count;

                if (from > 0)
                {
                    Assert.Zero(made, "allocations");
                }
            }

            void Step()
            {
                Physics.SyncTransforms();
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
            }
        }

        /// <summary>So far from the origin their places along any slanted direction are the same number.</summary>
        [Test]
        public void Order_DoesNotMatter_FarFromTheOrigin([Values(8192f, 200000f)] float distance)
        {
            CheckOrder(distance, distance > 10000f ? 0.0016f : 0.00012f);
        }

        /// <summary>They are told apart by how they move.</summary>
        [Test]
        public void Order_DoesNotMatter_AtTheSamePlace([Values] bool isWalking)
        {
            CheckOrder(0f, 0f, isWalking);
        }

        /// <summary>Who turns first asks its rule first, and that may send the other one away.</summary>
        [Test]
        public void Order_DoesNotMatter_ForThoseThatDiffer([Values("up", "radius", "input", "up now", "facing", "speed", "gravity", "number")] string what)
        {
            Vector3[] expected = Turn(false);
            DestroyAll();
            CollectionAssert.AreEqual(expected, Turn(true));

            Vector3[] Turn(bool isReversed)
            {
                CharacterMover[] movers = new CharacterMover[2];

                for (int i = 0; i < movers.Length; i++)
                {
                    int k = isReversed ? 1 - i : i;
                    movers[k] = CreateMover(Vector3.up * 4f, what == "radius" ? 0.35f + 0.05f * k : 0.4f);
                    movers[k].DesiredUp = new(what == "up" && k == 0 ? -0.6f : 0.6f, 0.8f, 0f);
                    movers[k].MoveInput = what == "input" ? new(0f, 0f, k) : Vector3.zero;
                    movers[k].MoveSpeed = what == "speed" ? 3f + k : 4f;
                    movers[k].TieBreaker = what == "number" ? k : 0;
                    movers[k].Gravity = (what == "gravity" ? 10f + k : 20f) * Vector3.down;

                    if (what == "up now")
                    {
                        Vector3 up = new(k == 0 ? -0.6f : 0.6f, 0.8f, 0f);
                        movers[k].Teleport(Vector3.up * 4f - 0.9f * up, up);
                        movers[k].DesiredUp = Vector3.up;
                    }
                    else if (what == "facing")
                    {
                        movers[k].enabled = false;
                        movers[k].transform.rotation = Quaternion.AngleAxis(90f * k, Vector3.up);
                        movers[k].enabled = true;
                        movers[k].DesiredUp = new(0.6f, 0.8f, 0f);
                    }
                    movers[k].ContactRule = other =>
                    {
                        other.Teleport(new(4f + k, 4f, 0f));
                        return CharacterContact.Pass;
                    };
                }

                Physics.SyncTransforms();
                MovementRunner.Step(PhysicsScene, DeltaTime, false);
                return Array.ConvertAll(movers, mover => mover.Position);
            }
        }

        /// <summary>As when a saved game creates its characters in another order. Without the number they would change sides.</summary>
        [Test]
        public void TieBreaker_KeepsTheSides_OfTwoThatAreAlike([Values] bool isWalking)
        {
            Vector3[] expected = Part(false);
            DestroyAll();
            CollectionAssert.AreEqual(expected, Part(true));
            Assert.Greater(Vector3.Distance(expected[0], expected[1]), 0.1f, "apart");

            Vector3[] Part(bool isReversed)
            {
                CharacterMover[] movers = new CharacterMover[2];

                for (int i = 0; i < movers.Length; i++)
                {
                    int k = isReversed ? 1 - i : i;
                    movers[k] = CreateMover(Vector3.up * 4f);
                    movers[k].MoveInput = isWalking ? Vector3.forward : Vector3.zero;
                    movers[k].TieBreaker = k;
                }

                Physics.SyncTransforms();

                for (int tick = 0; tick < 20; tick++)
                {
                    MovementRunner.Step(PhysicsScene, DeltaTime, false);
                }

                return Array.ConvertAll(movers, mover => mover.Position);
            }
        }

        /// <summary>The rule of the one that grows sends away whoever it is not asked for first.</summary>
        [Test]
        public void Order_DoesNotMatter_WhenOneGrows()
        {
            Vector3[] expected = Grow(false);
            DestroyAll();
            CollectionAssert.AreEqual(expected, Grow(true));

            Vector3[] Grow(bool isReversed)
            {
                CharacterMover grower = CreateMover(Vector3.up * 4f);
                Assert.IsTrue(grower.TrySetHeight(1f));
                CharacterMover[] others = new CharacterMover[2];

                for (int i = 0; i < others.Length; i++)
                {
                    int k = isReversed ? 1 - i : i;
                    others[k] = CreateMover(new(k - 0.5f, 5.25f, 0f));
                }

                grower.ContactRule = asked =>
                {
                    others[asked == others[0] ? 1 : 0].Teleport(Vector3.up * 20f);
                    return CharacterContact.Block;
                };
                Physics.SyncTransforms();
                Assert.IsFalse(grower.TrySetHeight(1.8f));
                Vector3[] places = Array.ConvertAll(others, other => other.Position);
                Assert.AreEqual(20f, Mathf.Max(places[0].y, places[1].y), "setup");
                return places;
            }
        }

        /// <summary>Whom a rule puts in the way of the one that grows has not been asked, so it is in the way.</summary>
        [Test]
        public void Rule_ThatPutsOneInTheWay_KeepsItFromGrowing([Values] bool isReversed)
        {
            CharacterMover[] others = new CharacterMover[2];
            CharacterMover grower = CreateMover(Vector3.up * 4f);
            Assert.IsTrue(grower.TrySetHeight(1f));

            for (int i = 0; i < others.Length; i++)
            {
                int k = isReversed ? 1 - i : i;
                others[k] = CreateMover(k == 0 ? new(0.5f, 5.25f, 0f) : new(0f, 20f, 0f));
            }

            grower.ContactRule = asked =>
            {
                Assert.AreSame(others[0], asked);
                others[1].Teleport(new(0f, 5.25f, 0f));
                return CharacterContact.Pass;
            };
            Physics.SyncTransforms();
            Assert.IsFalse(grower.TrySetHeight(1.8f));
        }

        private void CheckOrder(float distance, float apart, bool isWalking = false)
        {
            Vector3[] expected = Push(false);
            DestroyAll();
            CollectionAssert.AreEqual(expected, Push(true));

            Vector3[] Push(bool isReversed)
            {
                CharacterMover[] movers = new CharacterMover[3];

                for (int i = 0; i < movers.Length; i++)
                {
                    int k = isReversed ? movers.Length - 1 - i : i;
                    movers[k] = CreateMover(new(distance, 0f, (k - 1) * apart));
                    movers[k].ContactRule = _ => CharacterContact.Push;
                    Vector3 way = Vector3.forward * (3f - 2.5f * k);

                    if (isWalking)
                    {
                        movers[k].MoveInput = 0.3f * way;
                    }
                    else
                    {
                        movers[k].AddImpulse(way);
                    }
                }

                Physics.SyncTransforms();

                for (int tick = 0; tick < (isWalking ? 10 : 1); tick++)
                {
                    MovementRunner.Step(PhysicsScene, DeltaTime, false);
                }

                return Array.ConvertAll(movers, mover => mover.Position);
            }
        }
    }
}
