using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>
    /// What the game does to platforms between two ticks, and to what is below them in the hierarchy. A Transform may be drawn elsewhere than its
    /// platform is: between two ticks, or after a state was put back.
    /// </summary>
    public partial class MountTests
    {
        private const float DeltaTime = 0.02f;
        private const float Way = 0.12f;
        private const int FramesPerSecond = 170;
        private readonly List<GameObject> created = new();
        private MovingPlatform ferry;
        private float gone;

        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        [SetUp]
        public void SetUp()
        {
            MovementRunner.AutoSimulate = false;
            gone = 0f;
        }

        [TearDown]
        public void TearDown()
        {
            MovementRunner.AutoSimulate = true;
            Application.targetFrameRate = -1;
            Time.timeScale = 1f;

            foreach (GameObject go in created)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            created.Clear();
        }

        private GameObject Create(string name, Transform parent, Vector3 at)
        {
            GameObject go = new(name);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            created.Add(go);
            return go;
        }

        private MovingPlatform CreatePlatform(Vector3 at, Transform parent = null, bool isOn = true)
        {
            GameObject go = Create("Platform", parent, at);
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = new(6f, 0.3f, 6f);
            box.center = new(0f, -0.15f, 0f);
            MovingPlatform platform = go.AddComponent<MovingPlatform>();
            go.SetActive(isOn);
            return platform;
        }

        private CharacterMover CreateMover(Vector3 at, Transform parent = null, bool isOn = true)
        {
            GameObject go = Create("Mover", parent, at);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.center = new(0f, 0.9f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(isOn);
            return mover;
        }

        private static void Step(bool isLast = true) => MovementRunner.Step(Physics.defaultPhysicsScene, DeltaTime, isLast);

        private void Sail(int ticks, bool turns = false, bool isLast = true)
        {
            for (int i = 0; i < ticks; i++)
            {
                gone += Way;
                ferry.MoveTo(new(gone, 0f, 0f), turns ? Quaternion.Euler(0f, 25f * gone, 0f) : Quaternion.identity);
                Step(isLast);
            }
        }

        /// <summary>Five ticks that are dropped again. The Transforms have been drawn there.</summary>
        private void GoAstray(bool turns = false, params MovingPlatform[] others)
        {
            PlatformState state = ferry.CaptureState();
            PlatformState[] states = Array.ConvertAll(others, other => other.CaptureState());
            float before = gone;
            Sail(5, turns);
            gone = before;

            // What is on it first: the order must not matter.
            for (int i = 0; i < others.Length; i++)
            {
                others[i].RestoreState(states[i]);
            }

            ferry.RestoreState(state);
        }

        private static void AssertSame(Vector3 expected, Vector3 actual, string what)
        {
            Assert.Less((expected - actual).magnitude, 1e-4f, $"{what}: {expected:F5} and {actual:F5}");
        }

        /// <summary>Whatever the ferry was drawn like when a deck of it was switched on, the deck is where it was built.</summary>
        [Test]
        public void DeckThatIsSwitchedOn_IsWhereItWasBuilt([Values] bool isPlayedAgain, [Values] bool turns, [Values] bool isScaled, [Values] bool isDeep)
        {
            ferry = CreatePlatform(Vector3.zero);
            ferry.transform.localScale = isScaled ? 2f * Vector3.one : Vector3.one;
            Transform on = ferry.transform;

            if (isDeep)
            {
                // An object without a platform between the two.
                on = Create("Mast", on, new(1f, 0f, 2f)).transform;
                on.localRotation = Quaternion.Euler(0f, 90f, 0f);
                on.gameObject.SetActive(true);
            }

            MovingPlatform deck = CreatePlatform(new(20f, 0f, 0f), on, false);
            MovingPlatform upper = CreatePlatform(new(0f, 3f, 5f), deck.transform);
            Sail(10, turns);

            if (isPlayedAgain)
            {
                GoAstray(turns);
            }

            Vector3 place = (isScaled ? 2f : 1f) * (isDeep ? new Vector3(1f, 0f, 2f) + Quaternion.Euler(0f, 90f, 0f) * new Vector3(20f, 0f, 0f) : new Vector3(20f, 0f, 0f));
            deck.gameObject.SetActive(true);
            AssertSame(place, deck.CaptureState().PositionOnMount, "before the first tick");
            Sail(3, turns);
            AssertSame(place, deck.CaptureState().PositionOnMount, "after it");
            AssertSame(ferry.Position + ferry.Rotation * place, deck.Position, "in the world");
            AssertSame((isScaled ? 2f : 1f) * new Vector3(0f, 3f, 5f), upper.CaptureState().PositionOnMount, "the one on it");
            AssertSame(deck.Position, deck.transform.position, "drawn");
        }

        [UnityTest]
        public IEnumerator DeckThatIsSwitchedOn_BetweenTwoTicks_IsWhereItWasBuilt([Values(0, 1, 2)] int frames, [Values] bool isCharacter)
        {
            MovementRunner.AutoSimulate = true;
            Application.targetFrameRate = FramesPerSecond;
            ferry = CreatePlatform(Vector3.zero);
            GameObject deck = isCharacter ? CreateMover(new(20f, 5f, 0f), ferry.transform, false).gameObject : CreatePlatform(new(20f, 0f, 0f), ferry.transform, false).gameObject;
            GameObject driver = Create("Driver", null, Vector3.zero);
            driver.AddComponent<Driver>().Tick = () => ferry.MoveTo(new(gone += Way, 0f, 0f), Quaternion.identity);
            driver.SetActive(true);

            for (int i = 0; i < 20 + frames || Mathf.Abs(ferry.transform.position.x - ferry.Position.x) < 1e-3f; i++)
            {
                yield return null;
            }

            deck.SetActive(true);

            if (isCharacter)
            {
                Assert.AreEqual(ferry.Position.x + 20f, deck.GetComponent<CharacterMover>().Position.x, 1e-4f);
                yield break;
            }

            for (int i = 0; i < 15; i++)
            {
                yield return null;
            }

            Assert.AreEqual(20f, deck.GetComponent<MovingPlatform>().CaptureState().PositionOnMount.x, 1e-4f);
        }

        /// <summary>Goes by the Transforms alone, wherever they are drawn: Unity does not tell which of the two the game has asked for.</summary>
        [Test]
        public void DeckThatGetsAMount_IsWhereItsTransformIsOnIt([Values("drawn", "played again", "not drawn", "both")] string how, [Values] bool staysInTheWorld)
        {
            MovingPlatform deck = SailWithADeckBeside(how);
            float place = staysInTheWorld ? 20f - ferry.transform.position.x : 20f;
            deck.transform.SetParent(ferry.transform, staysInTheWorld);
            Sail(1);
            Assert.AreEqual(place, deck.CaptureState().PositionOnMount.x, 1e-4f);
            Assert.AreEqual(gone + place, deck.Position.x, 1e-4f);
        }

        /// <summary>Stays where it really is, wherever all is drawn, and so does who stands on it.</summary>
        [Test]
        public void SetParent_KeepsTheRealPlace_WithItsRiders([Values("drawn", "played again", "not drawn", "both")] string how, [Values] bool isTold, [Values] bool isLast)
        {
            MovingPlatform deck = SailWithADeckBeside(how);
            CharacterMover rider = CreateMover(new(20f, 0.005f, 0f));
            Step(false);
            float before = gone;
            float rode = rider.Position.x;

            if (isTold)
            {
                deck.MoveTo(new(20.1f, 0f, 0f), Quaternion.identity);
            }

            deck.SetParent(ferry.transform);
            Assert.AreEqual(20f, deck.Position.x, 1e-4f, "at once");
            Physics.SyncTransforms();
            Assert.AreEqual(20f, deck.GetComponent<Rigidbody>().position.x, 1e-4f, "its body");
            Assert.AreEqual(before, ferry.Position.x, 1e-4f, "the ferry");
            Sail(3, false, isLast);
            float went = gone - before + (isTold ? 0.1f : 0f);
            Assert.AreEqual(20f + went, deck.Position.x, 1e-4f, "after three ticks");
            Assert.AreEqual(20f - before + (isTold ? 0.1f : 0f), deck.CaptureState().PositionOnMount.x, 1e-4f, "on the ferry");
            Assert.AreEqual(went, rider.Position.x - rode, 1e-3f, "the rider");
            before = gone;
            deck.SetParent(null);
            Sail(3, false, isLast);
            Assert.AreEqual(20f + went, deck.Position.x, 1e-4f, "without the ferry");
            Assert.Greater(gone, before);
        }

        /// <summary>Whoever syncs the Transforms after ticks that are not drawn: nothing goes back to where it was drawn last.</summary>
        [Test]
        public void SyncAfterTicksThatAreNotDrawn_ThrowsNothingBack([Values("sync", "simulate", "new deck", "child", "teleport")] string what, [Values] bool isPlayedAgain)
        {
            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(new(20f, 0f, 0f), ferry.transform);
            CharacterMover rider = CreateMover(new(0f, 0.005f, 0f));
            CharacterMover other = CreateMover(new(20f, 0.005f, 0f));
            Sail(10);

            if (isPlayedAgain)
            {
                GoAstray(false, deck);
            }

            if (what == "teleport")
            {
                other.Teleport(new(gone + 20.5f, 0.005f, 0f));
            }

            Sail(3, false, false);
            Vector3 stood = rider.Position;
            Rigidbody[] bodies = { ferry.GetComponent<Rigidbody>(), deck.GetComponent<Rigidbody>(), rider.GetComponent<Rigidbody>(), other.GetComponent<Rigidbody>() };
            Vector3[] real = { ferry.Position, deck.Position, rider.Position, other.Position };

            if (what == "new deck")
            {
                CreatePlatform(new(-20f, 0f, 0f), ferry.transform);
            }
            else if (what == "child")
            {
                new GameObject("child").transform.SetParent(ferry.transform);
            }

            if (what == "simulate")
            {
                SimulationMode mode = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
                Physics.Simulate(0.02f);
                Physics.simulationMode = mode;
            }
            else
            {
                Physics.SyncTransforms();
            }

            for (int i = 0; i < bodies.Length; i++)
            {
                AssertSame(real[i], bodies[i].position, "body " + i);
            }

            Assert.AreEqual(gone, ferry.Position.x, 1e-4f, "the ferry");
            Sail(1, false, false);
            Assert.AreEqual(Way, rider.Position.x - stood.x, 1e-3f, "the rider");
        }

        /// <summary>
        /// Bit by bit. Who is told what it stood on may be put back first. Who is not looks for it where the platforms are, so they come before.
        /// </summary>
        [TestCase(0, true, true)]
        [TestCase(0, true, false)]
        [TestCase(1, true, true)]
        [TestCase(1, true, false)]
        [TestCase(2, true, true)]
        [TestCase(2, true, false)]
        [TestCase(3, true, true)]
        [TestCase(3, true, false)]
        [TestCase(4, true, true)]
        [TestCase(4, true, false)]
        [TestCase(5, true, true)]
        [TestCase(5, true, false)]
        [TestCase(0, false, true)]
        [TestCase(0, false, false)]
        [TestCase(1, false, true)]
        [TestCase(1, false, false)]
        public void States_ArePutBack_PlatformsInAnyOrder(int order, bool withSupport, bool isDrawn)
        {
            int[][] orders = { new[] { 0, 1, 2 }, new[] { 1, 0, 2 }, new[] { 0, 2, 1 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };

            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(new(20f, 0f, 0f), ferry.transform);
            CharacterMover rider = CreateMover(new(20f, 0.005f, 0f));
            Sail(10, true);
            rider.MoveInput = new(0.3f, 0f, 0.2f);
            Sail(2, true);
            PlatformState below = ferry.CaptureState();
            PlatformState on = deck.CaptureState();
            CharacterState who = rider.CaptureState();
            Collider support = withSupport ? rider.Support : null;
            MovingPlatform platform = withSupport ? rider.SupportPlatform : null;
            float before = gone;
            Sail(6, true);
            Vector3 stood = rider.Position;
            Vector3 lay = deck.Position;
            Sail(5, true);
            gone = before;

            foreach (int one in orders[order])
            {
                if (one == 0)
                {
                    ferry.RestoreState(below);
                }
                else if (one == 1)
                {
                    deck.RestoreState(on);
                }
                else
                {
                    rider.RestoreState(who, support, platform);
                }
            }

            Sail(6, true, isDrawn);
            Assert.IsTrue(stood.Equals(rider.Position), $"rider {stood:F7} and {rider.Position:F7}");
            Assert.IsTrue(lay.Equals(deck.Position), $"deck {lay:F7} and {deck.Position:F7}");
        }

        /// <summary>
        /// In play by FixedUpdate the physics step moves the platforms. What is captured and put back at once must not change what comes after it,
        /// not in the last digit either.
        /// </summary>
        [UnityTest]
        public IEnumerator StatesThatArePutBackAtOnce_BetweenPhysicsSteps_ChangeNothing([Values] bool isPartBelow, [Values] bool isMounted, [Values] bool turnsWalkers)
        {
            const int Ticks = 60;
            const int Count = 36;
            MovementRunner.AutoSimulate = false;
            Time.timeScale = 5f;
            Vector3[] axes = { Vector3.forward, new Vector3(0.3f, 0.3f, 0.9f).normalized, new Vector3(0.9f, 0f, 0.4f).normalized, Vector3.up };
            float[] rates = { -240f, -90f, -30f, 10f, 30f, 60f, 90f, 120f, 240f };
            List<Vector3> path = new();
            List<Vector3> first = null;

            for (int run = 0; run < 2; run++)
            {
                List<MovingPlatform> decks = new();
                List<CharacterMover> walkers = new();
                MovingPlatform mount = isMounted ? CreatePlatform(new(200f, 0f, 0f)) : null;

                for (int i = 0; i < Count; i++)
                {
                    MovingPlatform deck = CreatePlatform(new(0f, 0f, 20f * i), isMounted ? mount.transform : null);
                    BoxCollider box = deck.GetComponent<BoxCollider>();
                    box.size = new(12f, 0.3f, 12f);

                    if (isPartBelow)
                    {
                        box.enabled = false;
                        GameObject part = Create("Part", deck.transform, new(0.8f, 0f, -0.9f));
                        BoxCollider below = part.AddComponent<BoxCollider>();
                        below.center = box.center;
                        below.size = box.size;
                        part.transform.localRotation = Quaternion.Euler(0f, 17.7f, 0f);
                        part.SetActive(true);
                    }

                    decks.Add(deck);
                    CharacterMover walker = CreateMover(deck.transform.position + 0.005f * Vector3.up);
                    walker.MoveInput = new(0f, 0f, 0.4f);
                    walkers.Add(walker);
                }

                yield return new WaitForFixedUpdate();
                int tick = 0;
                path = new();
                GameObject driver = Create("Driver", null, Vector3.zero);
                driver.AddComponent<Driver>().Tick = () =>
                {
                    if (tick == Ticks)
                    {
                        return;
                    }

                    if (run == 1 && tick % 7 == 6)
                    {
                        foreach (MovingPlatform deck in decks)
                        {
                            deck.RestoreState(deck.CaptureState());
                        }

                        foreach (CharacterMover walker in walkers)
                        {
                            walker.RestoreState(walker.CaptureState(), walker.Support, walker.SupportPlatform);
                        }
                    }

                    tick++;

                    for (int i = 0; i < Count; i++)
                    {
                        // They stop at another angle each: there the last digit stays.
                        float most = 3f + 1.03f * i;
                        decks[i].MoveTo(new(0f, 0f, 20f * i), Quaternion.AngleAxis(Mathf.Clamp(rates[i % rates.Length] * DeltaTime * tick, -most, most), axes[i / rates.Length]));

                        if (turnsWalkers)
                        {
                            walkers[i].DesiredUp = Quaternion.AngleAxis(Mathf.Min(0.5f * tick, 20f), axes[i % 3]) * Vector3.up;
                        }
                    }

                    if (isMounted)
                    {
                        mount.MoveTo(new(200f + 0.01f * tick, 0f, 0f), Quaternion.Euler(0f, 0.3f * tick, 0f));
                    }

                    Step();
                    walkers.ForEach(walker => path.Add(walker.Position));
                };
                driver.SetActive(true);

                while (tick < Ticks)
                {
                    yield return new WaitForFixedUpdate();
                }

                first ??= path;
                created.ForEach(Object.DestroyImmediate);
                created.Clear();
                yield return null;
            }

            int differ = 0;

            for (int i = 0; i < path.Count; i++)
            {
                differ += first[i].Equals(path[i]) ? 0 : 1;
            }

            Assert.AreEqual(Count * Ticks, path.Count);
            Assert.AreEqual(0, differ, $"places of {path.Count}");
        }

        private MovingPlatform SailWithADeckBeside(string how)
        {
            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(new(20f, 0f, 0f));
            Sail(10);

            if (how is "played again" or "both")
            {
                GoAstray(false, deck);
            }

            if (how is "not drawn" or "both")
            {
                Sail(3, false, false);
            }

            return deck;
        }

        [Test]
        public void Teleport_TakesWhatIsMountedAlong_AsItStands([Values] bool isPlayedAgain, [Values] bool turns)
        {
            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(new(20f, 0f, 0f), ferry.transform);
            MovingPlatform off = CreatePlatform(new(-20f, 0f, 0f), ferry.transform, false);
            Sail(5, turns);
            deck.MoveTo(new(21f, 0f, 0f), Quaternion.identity);
            Sail(1, turns);

            if (isPlayedAgain)
            {
                PlatformState state = deck.CaptureState();
                PlatformState under = ferry.CaptureState();
                deck.MoveTo(new(70f, 0f, 0f), Quaternion.identity);
                Sail(3, turns);
                deck.RestoreState(state);
                ferry.RestoreState(under);
            }

            // It has not been in a tick yet.
            off.gameObject.SetActive(true);
            Quaternion turn = Quaternion.Euler(0f, 90f, 0f);
            ferry.Teleport(new(100f, 1f, 0f), turn);
            AssertSame(new Vector3(100f, 1f, 0f) + turn * new Vector3(21f, 0f, 0f), deck.Position, "at once");
            AssertSame(deck.Position, deck.transform.position, "drawn");
            Step();
            AssertSame(new(21f, 0f, 0f), deck.CaptureState().PositionOnMount, "after a tick");
            AssertSame(new(-20f, 0f, 0f), off.CaptureState().PositionOnMount, "the new one");
        }

        /// <summary>What the game reads or places after that finds all in its place, and the bodies go on from there in ticks that are not drawn.</summary>
        [Test]
        public void AfterAState_AllIsDrawnWhereItIs([Values] bool turns)
        {
            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(new(20f, 0f, 0f), ferry.transform);
            CharacterMover passenger = CreateMover(new(0f, 0.005f, 0f), ferry.transform);
            CharacterMover other = CreateMover(new(20f, 0.005f, 0f));
            Sail(10, turns);
            CharacterState[] states = { passenger.CaptureState(), other.CaptureState() };
            Collider[] supports = { passenger.Support, other.Support };
            PlatformState onIt = deck.CaptureState();
            PlatformState under = ferry.CaptureState();
            float before = gone;
            Sail(5, turns);
            Vector3 there = passenger.Position;
            gone = before;

            // The wrong way round.
            passenger.RestoreState(states[0], supports[0]);
            other.RestoreState(states[1], supports[1]);
            deck.RestoreState(onIt);
            ferry.RestoreState(under);

            foreach (Component each in new Component[] { ferry, deck, passenger, other })
            {
                Vector3 at = each is MovingPlatform platform ? platform.Position : ((CharacterMover)each).Position;
                AssertSame(at, each.transform.position, each.name);
                AssertSame(at, each.GetComponent<Rigidbody>().position, "body of " + each.name);
            }

            for (int i = 0; i < 5; i++)
            {
                Sail(1, turns, false);
                Physics.SyncTransforms();
                AssertSame(passenger.Position, passenger.GetComponent<Rigidbody>().position, "body in a tick that is not drawn");
                AssertSame(ferry.Position, ferry.GetComponent<Rigidbody>().position, "body of the ferry");
            }

            Assert.IsTrue(there.Equals(passenger.Position), $"{there:R} and {passenger.Position:R}");
        }

        [Test]
        public void SourceThatIsAPlatform_IsFollowedWhereThatIs()
        {
            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform follower = CreatePlatform(new(0f, 10f, 0f));
            follower.Source = ferry.transform;
            Sail(5);
            GoAstray(false, follower);

            for (int i = 0; i < 3; i++)
            {
                Sail(1, false, false);
                Assert.IsTrue(ferry.Position.Equals(follower.Position), $"{ferry.Position:R} and {follower.Position:R}");
            }
        }

        /// <summary>It turns before the platforms go. A wall that has just been switched on has to be in its place by then.</summary>
        [UnityTest]
        public IEnumerator WallThatIsSwitchedOn_IsInItsPlace_ForWhoTurns([Values] bool isInTheWay)
        {
            const float Fast = 2f;
            MovementRunner.AutoSimulate = true;
            Application.targetFrameRate = FramesPerSecond;
            ferry = CreatePlatform(Vector3.zero);
            MovingPlatform wall = CreatePlatform(new(20f, 1f, 0f), ferry.transform, false);
            wall.GetComponent<BoxCollider>().size = new(0.2f, 2f, 4f);
            wall.GetComponent<BoxCollider>().center = Vector3.zero;
            CharacterMover mover = CreateMover(new(0f, 0f, 50f));
            GameObject driver = Create("Driver", null, Vector3.zero);
            driver.AddComponent<Driver>().Tick = () => ferry.MoveTo(new(gone += Fast, 0f, 0f), Quaternion.identity);
            driver.SetActive(true);
            float behind = 0f;

            for (int i = 0; i < 20 || behind is < 1.2f or > 1.8f; i++)
            {
                yield return null;
                behind = ferry.Position.x - ferry.transform.position.x;
                Assert.Less(i, 2000, "setup");
            }

            // Head over towards the wall: into where that is, or into where it is only drawn.
            wall.gameObject.SetActive(true);
            mover.Teleport(new(ferry.Position.x + 20f - 0.6f - (isInTheWay ? 0f : behind), 0f, 0f));
            mover.DesiredUp = Vector3.right;

            while (mover.LastTurn == TurnResult.Unchanged)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.AreEqual(isInTheWay ? TurnResult.Blocked : TurnResult.Turned, mover.LastTurn);
        }

        /// <summary>
        /// Unity works out anew where a collider is within its body, from where the Transform stands just then. One that the game has changed is
        /// where it would be if all of it were worked out once more: a tick that is played again does that.
        /// </summary>
        [Test]
        public void ColliderThatTheGameChanges_IsWhereItIsWhenWorkedOutAgain(
            [Values("center", "size", "off and on", "inactive and active", "moved", "turned", "scaled", "platform scaled", "added", "mesh", "refreshed", "sphere", "capsule",
                "own center", "own size", "own off and on", "own platform scaled", "own added", "own mesh", "own refreshed", "own sphere", "own capsule")] string which)
        {
            bool isOwn = which.StartsWith("own ");
            string what = isOwn ? which[4..] : which;
            int differ = 0;
            Mesh mesh = new() { vertices = new Vector3[] { new(-3f, 0f, -3f), new(3f, 0f, -3f), new(0f, 0f, 3f), new(0f, 2f, 0f) }, triangles = new[] { 0, 1, 2, 0, 3, 1, 1, 3, 2, 2, 3, 0 } };
            var random = new System.Random(7);
            float Random(float range) => ((float)random.NextDouble() * 2f - 1f) * range;

            for (int i = 0; i < 25; i++)
            {
                MovingPlatform deck = CreatePlatform(new(Random(300f), Random(10f), Random(300f)));
                GameObject at = deck.gameObject;

                if (!isOwn)
                {
                    at = Create("Part", deck.transform, new(1.3f, 1f, 0.7f));
                    at.transform.localRotation = Quaternion.Euler(3f, 17f, 5f);
                    at.AddComponent<BoxCollider>().size = new(20f, 0.3f, 20f);
                    at.SetActive(true);
                }

                Collider part = at.GetComponent<Collider>();

                if (what is "mesh" or "sphere" or "capsule")
                {
                    Object.DestroyImmediate(part);
                    part = what == "mesh" ? at.AddComponent<MeshCollider>() : what == "sphere" ? at.AddComponent<SphereCollider>() : at.AddComponent<CapsuleCollider>();
                }

                Step();
                deck.MoveTo(new(Random(300f), Random(10f), Random(300f)), Quaternion.Euler(Random(20f), Random(180f), Random(20f)));
                Step();
                Step();
                Step();

                switch (what)
                {
                    case "center": ((BoxCollider)part).center += new Vector3(0.1f, 0f, 0.3f); break;
                    case "size": ((BoxCollider)part).size += new Vector3(0.1f, 0f, 0.3f); break;
                    case "off and on":
                        part.enabled = false;
                        Step();
                        part.enabled = true;
                        break;
                    case "inactive and active":
                        at.SetActive(false);
                        Step();
                        at.SetActive(true);
                        break;
                    case "moved": at.transform.localPosition += Vector3.right; break;
                    case "turned": at.transform.localRotation *= Quaternion.Euler(10f, 20f, 0f); break;
                    case "scaled": at.transform.localScale = new(1.1f, 1f, 1.3f); break;
                    case "platform scaled": deck.transform.localScale = 1.3f * Vector3.one; break;
                    case "added": part = at.AddComponent<BoxCollider>(); break;
                    case "mesh": ((MeshCollider)part).sharedMesh = mesh; break;
                    case "sphere": ((SphereCollider)part).radius = 2.3f; break;
                    case "capsule": ((CapsuleCollider)part).height = 5.3f; break;
                    case "refreshed":
                        // Nobody sees that.
                        part.enabled = false;
                        part.enabled = true;
                        deck.RefreshColliders();
                        break;
                }

                Step();
                Bounds before = part.bounds;
                deck.RefreshColliders();
                Step();
                differ += before.min.Equals(part.bounds.min) && before.max.Equals(part.bounds.max) ? 0 : 1;
            }

            Object.DestroyImmediate(mesh);
            Assert.AreEqual(0, differ);
        }
    }
}
