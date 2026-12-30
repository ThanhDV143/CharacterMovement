using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>
    /// Colliders below a platform that leans. Unity works out where they are within its body from the transform, with other rounding
    /// errors wherever that stands. Ticks that are played again give the same all the same, bit by bit.
    /// </summary>
    public class ShapeReplayTests
    {
        private const int Ticks = 60;
        private static readonly Vector3 Origin = new(500f, 0f, -200f);
        private readonly List<GameObject> created = new();
        private MovingPlatform deck;
        private MovingPlatform mounted;
        private Rigidbody loose;
        private CharacterMover[] movers;

        [DefaultExecutionOrder(-1000)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        private GameObject Create(string name, Vector3 at, Transform parent = null)
        {
            GameObject go = new(name);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            created.Add(go);
            return go;
        }

        private static void AddBox(GameObject go, Vector3 center, Vector3 size)
        {
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
        }

        /// <summary>A body of the game below the platform. It goes along with the transform, so such a platform does not play again bit by bit.</summary>
        private void AddLoose()
        {
            GameObject box = Create("Loose", new(-5f, 1f, 3f), deck.transform);
            AddBox(box, Vector3.zero, Vector3.one);
            loose = box.AddComponent<Rigidbody>();
            loose.isKinematic = true;
            box.SetActive(true);
            Physics.SyncTransforms();
        }

        [SetUp]
        public void SetUp()
        {
            MovementRunner.AutoSimulate = false;
            GameObject go = Create("Deck", Origin);
            AddBox(go, Vector3.down * 0.5f, new(14f, 1f, 9f));
            deck = go.AddComponent<MovingPlatform>();

            foreach ((Vector3 at, float turn) in new[] { (new Vector3(1.5f, 1.5f, 0.3f), 23f), (new Vector3(-2f, 1.5f, -0.4f), 67f) })
            {
                GameObject wall = Create("Wall", at, go.transform);
                wall.transform.localRotation = Quaternion.Euler(0f, turn, 0f);
                AddBox(wall, Vector3.zero, new(1f, 3f, 2f));
                wall.SetActive(true);
            }

            GameObject table = Create("Mounted", new(4.5f, 0.2f, 0f), go.transform);
            AddBox(table, Vector3.down * 0.1f, new(3f, 0.2f, 3f));
            mounted = table.AddComponent<MovingPlatform>();
            GameObject post = Create("Post", new(0.4f, 1f, 0.2f), table.transform);
            post.transform.localRotation = Quaternion.Euler(0f, 31f, 0f);
            AddBox(post, Vector3.zero, new(0.4f, 2f, 0.4f));
            post.SetActive(true);
            table.SetActive(true);
            go.SetActive(true);
            movers = new Vector3[] { new(0.4f, 0.05f, 0.2f), new(-0.9f, 0.05f, -0.4f), new(4.2f, 0.3f, -0.6f), new(2.8f, 0.05f, 0.5f) }.Select((at, i) =>
            {
                GameObject character = Create("Mover", Origin + at);
                CapsuleCollider capsule = character.AddComponent<CapsuleCollider>();
                capsule.height = 1.8f;
                capsule.radius = 0.4f;
                capsule.center = new(0f, 0.9f, 0f);
                CharacterMover mover = character.AddComponent<CharacterMover>();
                character.SetActive(true);
                mover.MoveSpeed = 2f;
                mover.MoveInput = new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.left }[i];
                return mover;
            }).ToArray();
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            MovementRunner.AutoSimulate = true;
            Enumerable.Reverse(created).Where(go => go != null).ToList().ForEach(Object.DestroyImmediate);
            created.Clear();
        }

        private static Vector3 GetPlace(int tick) => Origin + new Vector3(Mathf.Sin(tick * 0.05f), Mathf.Sin(tick * 0.031f) * 0.5f, 0f);

        private static Quaternion GetTurn(int tick) => Quaternion.Euler(7f * Mathf.Sin(tick * 0.06f), 0.7f * tick, 9f * Mathf.Sin(tick * 0.045f));

        private void Step(int tick, bool isLast)
        {
            deck.MoveTo(GetPlace(tick), GetTurn(tick));
            mounted.MoveTo(new(4.5f, 0.2f, 0f), Quaternion.Euler(0f, 2f * tick, 0f));
            MovementRunner.Step(Time.fixedDeltaTime, isLast);
        }

        private (PlatformState deck, PlatformState mounted, CharacterState[] movers) Capture() => (deck.CaptureState(), mounted.CaptureState(), movers.Select(m => m.CaptureState()).ToArray());

        private void Restore((PlatformState deck, PlatformState mounted, CharacterState[] movers) state)
        {
            deck.RestoreState(state.deck);
            mounted.RestoreState(state.mounted);

            for (int i = 0; i < movers.Length; i++)
            {
                movers[i].RestoreState(state.movers[i]);
            }
        }

        /// <param name="first">How the ticks are played at first, each of them drawn.</param>
        /// <param name="between">What happens before they are played again.</param>
        [UnityTest]
        public IEnumerator PlayedAgain_EndsInTheSamePlace([Values("in FixedUpdate", "in Update", "in one go")] string first, [Values] bool isAgainInFixedUpdate, [Values] bool isEachDrawn,
            [Values("nothing", "teleport", "switched off and on", "characters switched off and on")] string between)
        {
            List<string> different = new();
            (PlatformState, PlatformState, CharacterState[])[] states = new (PlatformState, PlatformState, CharacterState[])[Ticks + 1];
            int now = 0;
            int touched = 0;
            bool isDone = false;
            Action work = null;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () => work?.Invoke();
            created[^1].SetActive(true);

            void Play()
            {
                if (now == 0)
                {
                    states[0] = Capture();
                }

                if (now < Ticks)
                {
                    Step(++now, true);
                    states[now] = Capture();
                    touched += movers.Count(m => m.Contacts.ToArray().Any(c => c.Collider != null && c.Collider.name is "Wall" or "Post"));
                }
            }

            if (first == "in FixedUpdate")
            {
                work = Play;
            }

            while (now < Ticks)
            {
                if (first == "in Update")
                {
                    Play();
                }

                while (first == "in one go" && now < Ticks)
                {
                    Play();
                }

                yield return null;
            }

            work = null;
            Assert.Greater(touched, Ticks, "setup");

            void Again()
            {
                for (int from = 0; from < Ticks; from += 7)
                {
                    if (between == "teleport")
                    {
                        deck.Teleport(Origin + new Vector3(3f, 2f, 5f), Quaternion.Euler(13f, 40f, -5f));
                    }
                    else if (between == "characters switched off and on")
                    {
                        foreach (CharacterMover mover in movers)
                        {
                            mover.gameObject.SetActive(false);
                            mover.gameObject.SetActive(true);
                        }
                    }
                    else if (between == "switched off and on")
                    {
                        deck.gameObject.SetActive(false);
                        deck.gameObject.SetActive(true);
                    }

                    Restore(states[from]);

                    for (int tick = from + 1; tick <= Mathf.Min(from + 16, Ticks); tick++)
                    {
                        Step(tick, isEachDrawn || tick == Mathf.Min(from + 16, Ticks));
                        (PlatformState, PlatformState, CharacterState[]) state = Capture();
                        ReplayTests.Compare(states[tick].Item1, state.Item1, $"from {from}, tick {tick}, deck", different);
                        ReplayTests.Compare(states[tick].Item2, state.Item2, $"from {from}, tick {tick}, mounted", different);

                        for (int i = 0; i < movers.Length; i++)
                        {
                            ReplayTests.Compare(states[tick].Item3[i], state.Item3[i], $"from {from}, tick {tick}, mover {i}", different);
                        }
                    }
                }

                isDone = true;
                work = null;
            }

            if (isAgainInFixedUpdate)
            {
                work = Again;

                while (!isDone)
                {
                    yield return null;
                }
            }
            else
            {
                Again();
            }

            Assert.IsEmpty(different.GroupBy(d => d[..d.IndexOf(", tick")]).Select(g => $"\n{g.Key}: {g.Count()} first {g.First()[(g.Key.Length + 2)..]}"), $"{different.Count} differ");
        }

        private sealed class Listener : MonoBehaviour
        {
            public int Entered;
            public int Left;
            public string Log = "";
            private void OnTriggerEnter(Collider other) { Entered++; Log += $" +{other.name}{Time.fixedTime:F2}"; }
            private void OnTriggerExit(Collider other) { Left++; Log += $" -{other.name}{Time.fixedTime:F2}"; }
        }

        /// <summary>Its transform stands elsewhere for a moment while the shapes are worked out. Nothing in the game may notice.</summary>
        [UnityTest]
        public IEnumerator PartInATrigger_EntersItOnce([Values] bool isInFixedUpdate, [Values] bool isEachDrawn)
        {
            GameObject zone = Create("Zone", Origin + Vector3.up * 1.5f);
            AddBox(zone, Vector3.zero, new(20f, 0.4f, 20f));
            zone.GetComponent<BoxCollider>().isTrigger = true;
            zone.AddComponent<Rigidbody>().isKinematic = true;
            Listener listener = zone.AddComponent<Listener>();
            zone.SetActive(true);
            int tick = 0;
            Action work = null;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () => work?.Invoke();
            created[^1].SetActive(true);

            foreach (CharacterMover mover in movers)
            {
                mover.MoveInput = Vector3.zero;
            }

            void Play()
            {
                tick++;
                deck.MoveTo(Origin + Vector3.right * (0.05f * Mathf.Sin(tick * 0.3f)), Quaternion.Euler(0f, 2f * Mathf.Sin(tick * 0.2f), 0f));
                mounted.MoveTo(new(4.5f, 0.2f, 0f), Quaternion.Euler(0f, 3f * Mathf.Sin(tick * 0.4f), 0f));
                MovementRunner.Step(Time.fixedDeltaTime, isEachDrawn || tick % 3 == 0);
            }

            work = isInFixedUpdate ? Play : null;
            float until = Time.fixedTime + 0.6f;

            while (Time.fixedTime < until || tick < 12)
            {
                if (!isInFixedUpdate)
                {
                    Play();
                }

                yield return null;
            }

            // Two walls, the post on the table, and the characters.
            Assert.AreEqual(3 + movers.Length, listener.Entered, listener.Log);
            Assert.AreEqual(0, listener.Left, listener.Log);
        }

        /// <summary>It is drawn at once in an Update, then rests while physics steps are made.</summary>
        [UnityTest]
        public IEnumerator AtRest_IsDrawnWhereItIs([Values] bool isDrawnOutside, [Values] bool hasBodyBelow)
        {
            if (hasBodyBelow)
            {
                AddLoose();
            }

            Action work = null;
            int steps = 0;
            Create("Driver", Vector3.zero).AddComponent<Driver>().Tick = () => work?.Invoke();
            created[^1].SetActive(true);

            for (int tick = 1; tick <= 20; tick++)
            {
                Step(tick, isDrawnOutside);
            }

            Pose at = new(GetPlace(20), GetTurn(20));
            Vector3 below = hasBodyBelow ? loose.transform.localPosition : Vector3.zero;
            work = () =>
            {
                steps++;
                MovementRunner.Step(Time.fixedDeltaTime);
                // In the first one Unity has not told the body yet where its transform went.
                if (hasBodyBelow && steps > 1)
                {
                    TestAssert.AreEqual(at.position + at.rotation * below, loose.position, $"body below it, step {steps}", isDrawnOutside ? 1e-3f : 20f);
                }
            };

            while (steps < 6)
            {
                yield return null;
            }

            for (int frame = 0; frame < 5; frame++)
            {
                TestAssert.AreEqual(at.position, deck.transform.position, $"frame {frame}", 1e-3f);
                Assert.Less(Quaternion.Angle(at.rotation, deck.transform.rotation), 0.05f, $"frame {frame}");
                TestAssert.AreEqual(at.position + at.rotation * new Vector3(4.5f, 0.2f, 0f), mounted.transform.position, $"mounted, frame {frame}", 1e-3f);
                if (hasBodyBelow)
                {
                    TestAssert.AreEqual(below, loose.transform.localPosition, $"what is below it, frame {frame}", 1e-3f);
                }
                yield return null;
            }
        }
    }
}
