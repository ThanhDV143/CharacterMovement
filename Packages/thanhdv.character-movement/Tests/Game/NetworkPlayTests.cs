using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests.Game
{
    /// <summary>
    /// The two ways to play over a network, both ends in one process and without any network: a server that decides where a player is,
    /// and players that decide for themselves.
    /// </summary>
    public class NetworkPlayTests
    {
        private const float DeltaTime = 0.02f;
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private static int count;
        private readonly List<Scene> scenes = new();

        [SetUp]
        public void SetUp() => MovementRunner.AutoSimulate = false;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            MovementRunner.AutoSimulate = true;

            foreach (Scene scene in scenes)
            {
                yield return SceneManager.UnloadSceneAsync(scene);
            }

            scenes.Clear();
        }

        private Scene CreateScene()
        {
            Scene scene = SceneManager.CreateScene($"Network_{count++}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            scenes.Add(scene);
            return scene;
        }

        private static GameObject Create(Scene scene, string name, Vector3 at, Quaternion? rotation = null)
        {
            GameObject go = new(name);
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(at, rotation ?? Quaternion.identity);
            return go;
        }

        private static Collider CreateBox(Scene scene, Vector3 center, Vector3 size, Quaternion? rotation = null)
        {
            GameObject go = Create(scene, "Box", center, rotation);
            go.AddComponent<BoxCollider>().size = size;
            go.SetActive(true);
            return go.GetComponent<Collider>();
        }

        private static T CreateCharacter<T>(Scene scene, Vector3 at) where T : Component
        {
            GameObject go = Create(scene, typeof(T).Name, at);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = Height;
            capsule.radius = Radius;
            capsule.center = new(0f, 0.5f * Height, 0f);
            T character = go.AddComponent<T>();
            go.SetActive(true);
            return character;
        }

        // ---------------------------------------------------------------- the server decides

        /// <summary>The same level on both ends, with a lift that turns.</summary>
        private sealed class World
        {
            public Scene Scene;
            public CharacterMover Player;
            public MovingPlatform Lift;

            /// <summary>What a collider is called in a message: its place in this list.</summary>
            public readonly List<Collider> Colliders = new();

            public void Step(int tick, in Command command, bool isLast)
            {
                Lift.MoveTo(new(6f, 1f + Mathf.Sin(tick * 0.03f), 0f), Quaternion.Euler(0f, tick * 1.2f, 0f));
                Player.MoveInput = command.Move;

                if (command.Jumps)
                {
                    Player.Jump();
                }

                if (command.Dashes)
                {
                    Player.TryBeginPhase(new VelocityPhase(command.Move, 10f, 0.2f, 4f, canceledBy: 1), 1, out _);
                }

                MovementRunner.Step(Scene.GetPhysicsScene(), DeltaTime, isLast);
            }
        }

        private struct Command
        {
            public Vector3 Move;
            public bool Jumps;
            public bool Dashes;
        }

        private struct Message
        {
            public int Tick;
            public int Arrival;
            public CharacterState Player;
            public PlatformState Lift;

            /// <summary>Or -1.</summary>
            public int Support;

            public readonly bool IsSame(in Message other) => Player.Equals(other.Player) && Lift.Equals(other.Lift) && Support == other.Support;
        }

        private World CreateWorld()
        {
            World world = new() { Scene = CreateScene() };
            world.Colliders.Add(CreateBox(world.Scene, new(0f, -0.5f, 0f), new(60f, 1f, 60f)));

            for (int i = 0; i < 6; i++)
            {
                world.Colliders.Add(CreateBox(world.Scene, new(-4f - 0.3f * i, 0.1f * (i + 1), 0f), new(0.3f, 0.2f * (i + 1), 4f)));
            }

            world.Colliders.Add(CreateBox(world.Scene, new(0f, 0f, 6f), new(8f, 0.5f, 6f), Quaternion.Euler(-25f, 0f, 0f)));
            world.Colliders.Add(CreateBox(world.Scene, new(0f, 1f, -6f), new(8f, 2f, 1f)));
            GameObject lift = Create(world.Scene, "Lift", new(6f, 1f, 0f));
            BoxCollider box = lift.AddComponent<BoxCollider>();
            box.size = new(5f, 1f, 5f);
            box.center = new(0f, -0.5f, 0f);
            world.Lift = lift.AddComponent<MovingPlatform>();
            lift.SetActive(true);
            world.Colliders.Add(box);
            world.Player = CreateCharacter<CharacterMover>(world.Scene, Vector3.zero);
            Physics.SyncTransforms();
            return world;
        }

        private static Message Send(World world, int tick, int arrival) => new()
        {
            Tick = tick,
            Arrival = arrival,
            Player = world.Player.CaptureState(),
            Lift = world.Lift.CaptureState(),
            Support = world.Colliders.IndexOf(world.Player.Support),
        };

        private static void Receive(World world, in Message message)
        {
            world.Lift.RestoreState(message.Lift);
            world.Player.RestoreState(message.Player, message.Support < 0 ? null : world.Colliders[message.Support]);
        }

        /// <summary>To and fro between the stairs, the slope, the wall and the lift.</summary>
        private static Command GetCommand(int tick)
        {
            float angle = tick / 60 * 2.4f;
            return new Command
            {
                Move = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle)),
                Jumps = tick % 47 == 0,
                Dashes = tick % 110 == 100,
            };
        }

        /// <summary>
        /// The client plays ahead of what it hears, and when the server tells something else about a tick, it goes on from there and plays
        /// all ticks since then again. Then it is bit for bit where the server will be.
        /// </summary>
        /// <param name="delay">In ticks, until a message is there.</param>
        [UnityTest]
        public IEnumerator TheServerDecides([Values(8, 16)] int delay)
        {
            const int Ticks = 1500;
            const int Pushed = 400;
            const int Forgotten = 800;
            const int LiftMoved = 605;
            World server = CreateWorld();
            World client = CreateWorld();
            yield return null;
            List<Message> network = new();
            Dictionary<int, Command> commands = new();
            Dictionary<int, Message> predicted = new();

            // What each end has come to in the end, only to compare.
            Dictionary<int, Message> shown = new();
            Dictionary<int, Message> decided = new();
            HashSet<int> heard = new();
            List<int> sounds = new();
            List<int> jumps = new();
            List<int> told = new();
            int corrections = 0, replayed = 0, latest = 0, lost = 0, stale = 0, unknown = 0, silent = 0, liftOnly = 0;
            float greatest = 0f;

            void Play(int tick, bool isLast)
            {
                client.Step(tick, commands[tick], isLast);
                predicted[tick] = shown[tick] = Send(client, tick, 0);

                if (!client.Player.LastResult.Jumped)
                {
                    return;
                }

                // A sound, dust or the like. The tick tells whether it has been there before.
                if (heard.Add(tick))
                {
                    sounds.Add(tick);
                }
                else
                {
                    silent++;
                }
            }

            for (int tick = 1; tick <= Ticks; tick++)
            {
                commands[tick] = GetCommand(tick);
                Play(tick, true);

                // The server plays it when the command has arrived, and answers.
                int past = tick - delay / 2;

                if (past >= 1)
                {
                    server.Step(past, GetCommand(past), true);

                    if (server.Player.LastResult.Jumped)
                    {
                        jumps.Add(past);
                    }

                    // Something that the client cannot know.
                    if (past == Pushed)
                    {
                        CharacterState state = server.Player.CaptureState();
                        state.Simulation.Motor.Position += new Vector3(0.3f, 0f, 0.4f);
                        server.Player.RestoreState(state, server.Player.Support);
                    }

                    // The player is where it was all the same.
                    if (past == LiftMoved)
                    {
                        PlatformState state = server.Lift.CaptureState();
                        state.Position += Vector3.up * 0.01f;
                        server.Lift.RestoreState(state);
                    }

                    decided[past] = Send(server, past, 0);

                    if (past % 10 == 3)
                    {
                        lost++;
                    }
                    else
                    {
                        // Every 25th is late and comes after those that were sent later.
                        network.Add(Send(server, past, tick + delay - delay / 2 + (past % 25 == 0 ? 3 : 0)));
                    }
                }

                if (tick == Forgotten)
                {
                    // It was away for a while and has nothing from before any more.
                    commands.Clear();
                    predicted.Clear();
                    commands[tick] = GetCommand(tick);
                }

                foreach (Message message in network.Where(m => m.Arrival <= tick).OrderBy(m => m.Arrival).ThenBy(m => m.Tick).ToList())
                {
                    network.Remove(message);

                    if (message.Tick <= latest)
                    {
                        stale++;
                        continue;
                    }

                    bool isKnown = predicted.TryGetValue(message.Tick, out Message mine);

                    // What comes after it can only be played again with its commands.
                    if (!isKnown && !commands.ContainsKey(message.Tick + 1))
                    {
                        unknown++;
                        continue;
                    }

                    latest = message.Tick;

                    if (isKnown && mine.IsSame(message))
                    {
                        continue;
                    }

                    told.Add(message.Tick);
                    liftOnly += isKnown && mine.Player.Equals(message.Player) ? 1 : 0;
                    Vector3 before = client.Player.Position;
                    Receive(client, message);
                    corrections++;

                    for (int again = message.Tick + 1; again <= tick; again++)
                    {
                        Play(again, again == tick);
                        replayed++;
                    }

                    greatest = Mathf.Max(greatest, Vector3.Distance(before, client.Player.Position));
                }
            }

            int[] wrong = decided.Keys.Where(tick => !decided[tick].IsSame(shown[tick])).ToArray();
            TestContext.WriteLine($"{corrections} corrections, {replayed} ticks played again, by up to {greatest * 1000f:F1} mm; {lost} lost, {stale} stale, {unknown} without history; {jumps.Count} jumps, {sounds.Count} sounds, {silent} not again, wrong in ticks {string.Join(" ", wrong)}, told of {string.Join(" ", told)}");
            Assert.AreEqual(3, corrections, "the push, the lift, and once when it had no history to compare with");
            Assert.AreEqual(1, liftOnly);
            Assert.Greater(silent, 0, "setup: no jump was played again");
            Assert.Greater(greatest, 0.1f);
            Assert.Greater(stale, 0);
            Assert.Greater(unknown, 0);
            Assert.AreEqual(Enumerable.Range(Pushed, told[0] - Pushed + 1).Append(LiftMoved), wrong, "only from the push to the first message that tells of it");
            Assert.LessOrEqual(told[0], Pushed + 2);
            Assert.AreEqual(LiftMoved, told[1]);
            Assert.AreEqual(jumps, sounds.Where(tick => tick <= Ticks - delay / 2), "each jump is heard once, and nothing else");
        }

        // ---------------------------------------------------------------- each player decides

        private sealed class Outcome
        {
            public CharacterMover Local;
            public Vector3 Way;
            public int Crushed;
            public int OnIt;
            public int Grounded;

            /// <summary>In ticks in which it is not crushed.</summary>
            public float Overlap;

            /// <summary>With the level only, in ticks in which it is crushed.</summary>
            public float PressedIn;
            public float LargestStep;
            public Vector3 PlatformVelocity;
            public float Highest;
        }

        public enum Remote
        {
            Carries,
            Solid,
            OnlySeen,
        }

        /// <param name="way">Where the other player is after so many ticks.</param>
        private Outcome Play(Remote remote, Vector3 local, Func<int, Vector3> way, int ticks, Action<CharacterMover, int> command = null, Action<Scene> build = null, int teleportedAt = -1)
        {
            Scene scene = CreateScene();
            List<Collider> level = new() { CreateBox(scene, new(0f, -0.5f, 0f), new(100f, 1f, 100f)) };
            build?.Invoke(scene);
            level.AddRange(scene.GetRootGameObjects().Select(go => go.GetComponent<Collider>()).Except(level).ToList());
            MovingPlatform other = CreateCharacter<MovingPlatform>(scene, way(0));
            other.CarriesRiders = remote == Remote.Carries;
            Collider solid = other.GetComponent<Collider>();
            solid.enabled = remote != Remote.OnlySeen;
            CharacterMover mover = CreateCharacter<CharacterMover>(scene, local);
            Collider own = mover.GetComponent<Collider>();
            Physics.SyncTransforms();
            Outcome outcome = new() { Local = mover };

            for (int tick = -5; tick <= ticks; tick++)
            {
                Vector3 at = way(Mathf.Max(tick, 0));

                if (tick == teleportedAt)
                {
                    other.Teleport(at, Quaternion.identity);
                }
                else
                {
                    other.MoveTo(at, Quaternion.identity);
                }

                command?.Invoke(mover, tick);
                Vector3 before = mover.Position;
                MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);

                if (tick <= 0)
                {
                    // Only comes to rest until then.
                    local = mover.Position;
                    continue;
                }

                bool isCrushed = mover.LastResult.Crushed;
                outcome.Crushed += isCrushed ? 1 : 0;
                outcome.OnIt += mover.Support == solid ? 1 : 0;
                outcome.Grounded += mover.IsGrounded ? 1 : 0;
                outcome.LargestStep = Mathf.Max(outcome.LargestStep, (mover.Position - before).magnitude);
                outcome.Highest = Mathf.Max(outcome.Highest, mover.Position.y);
                outcome.PlatformVelocity = mover.PlatformVelocity;

                if (!isCrushed && remote != Remote.OnlySeen && Physics.ComputePenetration(own, mover.Position, mover.Rotation, solid, at, Quaternion.identity, out _, out float depth))
                {
                    outcome.Overlap = Mathf.Max(outcome.Overlap, depth);
                }

                foreach (Collider part in level)
                {
                    if (!Physics.ComputePenetration(own, mover.Position, mover.Rotation, part, part.transform.position, part.transform.rotation, out _, out depth))
                    {
                        continue;
                    }

                    if (isCrushed)
                    {
                        outcome.PressedIn = Mathf.Max(outcome.PressedIn, depth);
                    }
                    else
                    {
                        outcome.Overlap = Mathf.Max(outcome.Overlap, depth);
                    }
                }
            }

            outcome.Way = mover.Position - local;
            TestContext.WriteLine($"{remote}: went {outcome.Way:F3}, {outcome.OnIt} ticks on it, {outcome.Grounded} grounded, {outcome.Crushed} crushed, overlap {outcome.Overlap * 1000f:F2} mm, pressed into the level {outcome.PressedIn * 1000f:F2} mm, largest step {outcome.LargestStep * 1000f:F1} mm");
            return outcome;
        }

        private static Vector3 OnHead(float beside = 0f) => new(0f, Height + 0.002f, beside);

        private static Func<int, Vector3> Along(Vector3 velocity, Vector3 from = default) => tick => from + velocity * (tick * DeltaTime);

        private static void AssertIsClear(Outcome outcome)
        {
            Assert.LessOrEqual(outcome.Overlap, 1e-3f, "overlap with something while not crushed");
            Assert.LessOrEqual(outcome.PressedIn, 1e-3f, "pressed into the level");
        }

        [Test]
        public void ARemotePlayer_WhoWalks_IsInTheWayWhenSolid([Values] Remote remote, [Values(0f, 0.3f)] float beside)
        {
            Outcome outcome = Play(remote, new(0f, 0.002f, beside), Along(Vector3.right * 4f, Vector3.left * 2f), 60);
            AssertIsClear(outcome);
            Assert.Zero(outcome.Crushed);

            if (remote == Remote.OnlySeen)
            {
                Assert.AreEqual(Vector3.zero, outcome.Way);
            }
            else
            {
                Assert.Greater(outcome.Way.magnitude, 0.4f, "is pushed out of the way");
            }
        }

        [Test]
        public void WhoWalksIntoARemotePlayer_IsStoppedWhenSolid([Values] Remote remote)
        {
            Outcome outcome = Play(remote, new(-2f, 0.002f, 0f), _ => Vector3.zero, 50, (mover, tick) => mover.MoveInput = tick > 0 ? Vector3.right : Vector3.zero);
            AssertIsClear(outcome);
            Assert.AreEqual(remote == Remote.OnlySeen ? 3.9f : 2f - 2f * Radius, outcome.Way.x, 0.1f);
        }

        [Test]
        public void BetweenARemotePlayerAndAWall_ItTellsThatItIsCrushed([Values(Remote.Carries, Remote.Solid)] Remote remote)
        {
            Outcome outcome = Play(remote, new(0f, 0.002f, 0f), Along(Vector3.right * 4f, Vector3.left * 2f), 22, null, scene => CreateBox(scene, new(1f, 2f, 0f), new(1f, 4f, 20f)));
            AssertIsClear(outcome);
            Assert.Greater(outcome.Crushed, 0);
        }

        [Test]
        public void OnTheHeadOfARemotePlayer_ItStands([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values(0f, 0.05f, 0.1f, 0.2f)] float beside)
        {
            Outcome outcome = Play(remote, OnHead(beside), _ => Vector3.zero, 100);
            AssertIsClear(outcome);
            Assert.AreEqual(100, outcome.OnIt);
            Assert.Less(outcome.Way.magnitude, 1e-4f);
        }

        [Test]
        public void OnTheHeadOfARemotePlayer_WhoWalks_ItGoesAlongWhenCarried([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values(0f, 0.05f, 0.1f)] float beside, [Values(1f, 4f, 8f)] float speed)
        {
            Outcome outcome = Play(remote, OnHead(beside), Along(Vector3.right * speed), 100);
            AssertIsClear(outcome);
            Assert.Zero(outcome.Crushed);
            Assert.AreEqual(remote == Remote.Carries ? speed * 2f : 0f, outcome.Way.x, 0.05f);
            Assert.AreEqual(0f, outcome.Way.z, 0.01f, "to the side");

            if (remote == Remote.Carries)
            {
                Assert.AreEqual(100, outcome.OnIt);
                Assert.AreEqual(speed, outcome.PlatformVelocity.x, 0.01f);
            }
            else
            {
                Assert.AreEqual(-Height, outcome.Way.y, 0.01f, "comes down where it stood");
                Assert.AreEqual(Vector3.zero, outcome.PlatformVelocity);
            }
        }

        [Test]
        public void OnTheHeadOfARemotePlayer_WhoRises_ItIsLifted([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values(0f, 0.05f, 0.1f, 0.2f)] float beside)
        {
            Outcome outcome = Play(remote, OnHead(beside), Along(Vector3.up * 2f), 50);
            AssertIsClear(outcome);
            Assert.AreEqual(0f, Vector3.Distance(Vector3.up * 2f, outcome.Way), 5e-3f);
            Assert.AreEqual(50, outcome.OnIt);
            Assert.AreEqual(Vector3.zero, outcome.Local.Velocity);
        }

        [Test]
        public void ARemotePlayer_WhoRisesBelowIt_LiftsIt([Values(Remote.Carries, Remote.Solid)] Remote remote)
        {
            Outcome outcome = Play(remote, OnHead() + Vector3.up * 0.5f, tick => new(0f, Mathf.Min(0.04f * tick, 1f), 0f), 60);
            AssertIsClear(outcome);
            Assert.AreEqual(Height + 1f, outcome.Local.Position.y, 5e-3f);
            Assert.AreEqual(0f, Vector3.ProjectOnPlane(outcome.Way, Vector3.up).magnitude, 1e-3f);
        }

        /// <summary>Slower than it would fall, and faster.</summary>
        [Test]
        public void OnTheHeadOfARemotePlayer_WhoSinks_ItComesDown([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values(2f, 12f)] float speed)
        {
            Outcome outcome = Play(remote, OnHead(), tick => Vector3.down * Mathf.Min(speed * tick * DeltaTime, Height), 60);
            AssertIsClear(outcome);
            Assert.AreEqual(-Height, outcome.Way.y, 5e-3f);
            Assert.AreEqual(0f, Vector3.ProjectOnPlane(outcome.Way, Vector3.up).magnitude, 1e-3f);
            Assert.AreEqual(Vector3.zero, outcome.Local.Velocity);
        }

        /// <summary>It may be pressed out to the side then, but never through the ceiling or the floor.</summary>
        [Test]
        public void BetweenTheHeadOfARemotePlayerAndACeiling_ItTellsThatItIsCrushed([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values(0f, 0.2f)] float beside)
        {
            Outcome outcome = Play(remote, OnHead(beside), Along(Vector3.up * 2f), 50, null, scene => CreateBox(scene, new(0f, 4.5f, 0f), new(5f, 1f, 5f)));
            AssertIsClear(outcome);
            Assert.Greater(outcome.Crushed, 0);
            Assert.Less(outcome.Highest, 4f - Height + 1e-3f, "through the ceiling");
            Assert.Greater(outcome.Local.Position.y, -1e-3f, "through the floor");
        }

        [Test]
        public void OnTheHeadOfARemotePlayer_AWallHoldsItBack([Values(Remote.Carries, Remote.Solid)] Remote remote)
        {
            Outcome outcome = Play(remote, OnHead(), Along(Vector3.right * 4f), 100, null, scene => CreateBox(scene, new(2f, 3.5f, 0f), new(1f, 3f, 20f)));
            AssertIsClear(outcome);
            Assert.Zero(outcome.Crushed);
            Assert.AreEqual(remote == Remote.Carries ? 1.5f - Radius : 0f, outcome.Way.x, 0.02f);
            Assert.AreEqual(-Height, outcome.Way.y, 0.01f);
        }

        /// <summary>What it gets from that for its jump is what the game adds.</summary>
        [Test]
        public void AJumpOffTheHeadOfARemotePlayer([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values] bool isKept)
        {
            int jumps = 0;
            Outcome outcome = Play(remote, OnHead(), Along(Vector3.right), 14, (mover, tick) =>
            {
                if (mover.LastResult.Jumped)
                {
                    jumps++;
                    mover.AddImpulse(isKept ? mover.PlatformVelocity : Vector3.zero);
                }

                if (tick == 3)
                {
                    mover.Jump();
                }
            });
            AssertIsClear(outcome);
            Assert.AreEqual(1, jumps);

            // It rode for three ticks before it jumped. In the air it slows down like after any push.
            float expected = remote == Remote.Solid ? 0f : isKept ? 0.19f : 0.06f;
            Assert.AreEqual(expected, outcome.Way.x, 0.03f);
        }

        /// <summary>Also when it does not go along, and may not jump late.</summary>
        [Test]
        public void AJump_FromWhatMoves_Works([Values(Remote.Carries, Remote.Solid)] Remote remote, [Values("up", "down", "aside")] string way, [Values(0f, 0.2f)] float beside)
        {
            Vector3 velocity = way == "up" ? Vector3.up * 2f : way == "down" ? Vector3.down * 0.3f : Vector3.right;
            int jumpedAt = 0;
            Outcome outcome = Play(remote, OnHead(beside), tick => velocity * (Mathf.Max(0, tick - 4) * DeltaTime), 12, (mover, tick) =>
            {
                mover.JumpTolerance = 0f;

                if (tick == 5)
                {
                    mover.Jump();
                }

                jumpedAt = mover.LastResult.Jumped ? tick - 1 : jumpedAt;
            });
            AssertIsClear(outcome);
            Assert.AreEqual(5, jumpedAt);
            Assert.Greater(outcome.Way.y, 0.3f);
        }

        [Test]
        public void ARemotePlayer_WhoIsTeleported_LeavesWhoStandsOnIt([Values(Remote.Carries, Remote.Solid)] Remote remote)
        {
            Outcome outcome = Play(remote, OnHead(), tick => tick < 10 ? Vector3.zero : new(8f, 0f, 3f), 60, null, null, 10);
            AssertIsClear(outcome);
            Assert.AreEqual(0f, Vector3.Distance(Vector3.down * Height, outcome.Way), 5e-3f);
        }

        /// <summary>On a lift that is put somewhere and goes on in the same tick, nobody goes along. It is in the way then.</summary>
        [Test]
        public void ALift_ThatWasPutThere_AndRisesInTheSameTick_PushesFromBelow([Values(0f, 0.2f)] float beside)
        {
            Scene scene = CreateScene();
            MovingPlatform dome = CreateCharacter<MovingPlatform>(scene, Vector3.zero);
            CharacterMover mover = CreateCharacter<CharacterMover>(scene, OnHead(beside));
            Physics.SyncTransforms();

            for (int i = 0; i < 5; i++)
            {
                MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            }

            Vector3 start = mover.Position;
            dome.Teleport(Vector3.zero, Quaternion.identity);
            dome.MoveTo(Vector3.up * 0.1f, Quaternion.identity);
            MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            Assert.AreEqual(0f, Vector3.Distance(Vector3.up * 0.1f, mover.Position - start), 1e-3f);
            Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
        }

        /// <summary>It stood on the deck when that began to move, however that leans in the end and whatever is above it there.</summary>
        [Test]
        public void AJump_FromADeckThatTurnsOver_Works([Values(0f, 30f, 90f)] float lean, [Values] bool isCovered, [Values(0f, 10f)] float aside)
        {
            Scene scene = CreateScene();
            GameObject go = Create(scene, "Deck", Vector3.zero);
            go.AddComponent<BoxCollider>().size = new(4f, 1f, 4f);
            MovingPlatform deck = go.AddComponent<MovingPlatform>();
            deck.CarriesRiders = false;
            go.SetActive(true);
            CharacterMover mover = CreateCharacter<CharacterMover>(scene, Vector3.up * 0.502f);
            mover.JumpTolerance = 0f;

            if (isCovered)
            {
                // Nearer than the deck, where the character would be if it had gone along.
                aside += 20f;
                Quaternion turn = Quaternion.Euler(0f, 0f, lean);
                CreateBox(scene, Vector3.right * aside + turn * new Vector3(0f, 0.503f, 0f), new(4f, 0.001f, 4f), turn);
            }

            Physics.SyncTransforms();

            for (int i = 0; i < 5; i++)
            {
                MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            }

            Assert.AreSame(go.GetComponent<Collider>(), mover.Support, "setup");
            deck.MoveTo(Vector3.right * aside, Quaternion.Euler(0f, 0f, lean));
            mover.Jump();
            MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            Assert.IsTrue(mover.LastResult.Jumped);
        }

        public enum Floor
        {
            None,

            /// <summary>Where nobody stands, but as far away as the lift goes on after that.</summary>
            WhereTheLiftIsPut,
            WhereItTurnsTo,
            BelowTheCharacter,
        }

        /// <summary>Who is left behind stands on what is below it, and on nothing else.</summary>
        [Test]
        public void ALift_ThatWasPutElsewhere_AndGoesOnInTheSameTick_IsNoGroundAnyMore([Values] Floor floor, [Values] bool carries)
        {
            Scene scene = CreateScene();
            GameObject go = Create(scene, "Lift", Vector3.zero);
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = new(2f, 1f, 2f);
            box.center = new(0f, -0.5f, 0f);
            MovingPlatform lift = go.AddComponent<MovingPlatform>();
            lift.CarriesRiders = carries;
            go.SetActive(true);
            CharacterMover mover = CreateCharacter<CharacterMover>(scene, Vector3.up * 0.002f);
            mover.JumpTolerance = 0f;
            Physics.SyncTransforms();

            for (int i = 0; i < 5; i++)
            {
                MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            }

            Assert.AreSame(box, mover.Support, "setup");

            if (floor != Floor.None)
            {
                Vector3 at = floor == Floor.BelowTheCharacter ? Vector3.zero : floor == Floor.WhereItTurnsTo ? new(10f, 0f, 10f) : new(10f, 0f, 0f);
                CreateBox(scene, at + Vector3.down * 0.5f, new(2f, 1f, 2f));
            }

            bool turns = floor == Floor.WhereItTurnsTo;
            lift.Teleport(Vector3.right * 10f, Quaternion.identity);
            lift.MoveTo(Vector3.right * (turns ? 10f : 20f), Quaternion.Euler(0f, turns ? 90f : 0f, 0f));
            mover.Jump();
            MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            Assert.AreEqual(floor == Floor.BelowTheCharacter, mover.LastResult.Jumped);
        }

        /// <summary>Who stood on it where it was put may jump, at once, and is not carried. Where it only comes to at the end it is no ground for that.</summary>
        [Test]
        public void AJump_FromALift_ThatWasPutThere_AndGoesOnInTheSameTick_Works([Values("down", "aside", "turned", "back from afar", "back from afar onto a floor", "overhead")] string way, [Values] bool carries)
        {
            Scene scene = CreateScene();
            GameObject go = Create(scene, "Lift", Vector3.zero);
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = new(2f, 1f, 2f);
            box.center = new(0f, -0.5f, 0f);
            MovingPlatform lift = go.AddComponent<MovingPlatform>();
            lift.CarriesRiders = carries;
            go.SetActive(true);
            CharacterMover mover = CreateCharacter<CharacterMover>(scene, Vector3.up * 0.002f);
            mover.JumpTolerance = 0f;
            Physics.SyncTransforms();

            for (int i = 0; i < 5; i++)
            {
                MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            }

            Assert.AreSame(box, mover.Support, "setup");
            Vector3 start = mover.Position;
            (Vector3 put, Quaternion putTurn, Vector3 to, Quaternion toTurn) = way switch
            {
                "down" => (Vector3.zero, Quaternion.identity, Vector3.down * 0.5f, Quaternion.identity),
                "aside" => (Vector3.zero, Quaternion.identity, Vector3.right * 3f, Quaternion.identity),
                "turned" => (Vector3.right * 0.5f, Quaternion.Euler(0f, 45f, 0f), new Vector3(0.5f, -0.5f, 0f), Quaternion.Euler(0f, 90f, 0f)),
                "back from afar" or "back from afar onto a floor" => (Vector3.right * 10f, Quaternion.identity, Vector3.zero, Quaternion.identity),
                _ => (Vector3.up * 3f, Quaternion.identity, Vector3.up * 3.5f, Quaternion.identity),
            };
            bool mayJump = way is not ("back from afar" or "overhead");

            if (way == "back from afar onto a floor")
            {
                CreateBox(scene, Vector3.down * 0.5f, new(2f, 1f, 2f));
            }

            lift.Teleport(put, putTurn);
            lift.MoveTo(to, toTurn);
            mover.Jump();
            MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
            Assert.AreEqual(mayJump, mover.LastResult.Jumped);
            Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
            int jumps = mover.LastResult.Jumped ? 1 : 0;

            for (int i = 0; i < 10; i++)
            {
                MovementRunner.Step(scene.GetPhysicsScene(), DeltaTime);
                jumps += mover.LastResult.Jumped ? 1 : 0;
            }

            Assert.AreEqual(mayJump ? 1 : 0, jumps);
            Assert.AreEqual(0f, Vector3.ProjectOnPlane(mover.Position - start, Vector3.up).magnitude, 1e-4f);
        }
    }
}
