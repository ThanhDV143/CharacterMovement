using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Ticks that are played again from a state end where they ended the first time, bit for bit.</summary>
    public class ReplayTests : PhysicsSceneTestBase
    {
        private const int Length = 16;
        private const float DeltaTime = 0.02f;
        private readonly List<MovingPlatform> platforms = new();
        private readonly List<CharacterMover> movers = new();

        [SetUp]
        public void SetUp()
        {
            MovementRunner.AutoSimulate = false;
            platforms.Clear();
            movers.Clear();
        }

        [TearDown]
        public void TearDown() => MovementRunner.AutoSimulate = true;

        // ---------------------------------------------------------------- tools

        private sealed class Moment
        {
            public PlatformState[] Platforms;
            public CharacterState[] Movers;
            public Collider[] Supports;
            public MovementContact[][] Contacts;
            public bool[] Enabled;
        }

        private Moment Capture() => new()
        {
            Platforms = platforms.Select(p => p.CaptureState()).ToArray(),
            Movers = movers.Select(m => m.CaptureState()).ToArray(),
            Supports = movers.Select(m => m.Support).ToArray(),
            Contacts = movers.Select(m => m.Contacts.ToArray()).ToArray(),
            Enabled = movers.Select(m => m.enabled).ToArray(),
        };

        private void Restore(Moment moment, bool isSupportKnown = true)
        {
            // Before anything else, as that drops all motion.
            for (int i = 0; i < movers.Count; i++)
            {
                movers[i].enabled = moment.Enabled[i];
            }

            for (int i = 0; i < platforms.Count; i++)
            {
                platforms[i].RestoreState(moment.Platforms[i]);
            }

            for (int i = 0; i < movers.Count; i++)
            {
                movers[i].RestoreState(moment.Movers[i], isSupportKnown ? moment.Supports[i] : null);
                movers[i].RestoreContacts(moment.Contacts[i]);
            }
        }

        /// <summary>By how much each number was off at most, where that is allowed.</summary>
        private static readonly Dictionary<string, float> Largest = new();

        /// <summary>Names every number that differs, however little.</summary>
        /// <param name="tolerance">
        /// For each coordinate of a place, in meters. What is per second may be off by that much in every tick, a normal by twice the
        /// number. Times and everything else may not differ at all.
        /// </param>
        internal static void Compare(object expected, object actual, string name, List<string> differences, float tolerance = 0f)
        {
            if (expected is float a && actual is float b)
            {
                if (BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b))
                {
                    return;
                }

                float error = Mathf.Abs(a - b);
                string field = name[(name.IndexOf('.') + 1)..];
                Largest[field] = Mathf.Max(Largest.GetValueOrDefault(field), error);

                // Also when it is not a number, or zero with another sign.
                if (tolerance == 0f || name.EndsWith("Time") || name.EndsWith("TimeLeft") || !(error <= (name.Contains("Velocity") || name.Contains("Speed") ? tolerance / DeltaTime : name.Contains("Normal") ? 2f * tolerance : tolerance)))
                {
                    differences.Add($"{name} {a:R} {b:R}");
                }

                return;
            }

            if (expected is double c && actual is double d)
            {
                if (BitConverter.DoubleToInt64Bits(c) != BitConverter.DoubleToInt64Bits(d))
                {
                    differences.Add($"{name} {c:R} {d:R}");
                }

                return;
            }

            Type type = expected.GetType();

            if (type.IsPrimitive || type.IsEnum)
            {
                if (!expected.Equals(actual))
                {
                    differences.Add($"{name} {expected} {actual}");
                }

                return;
            }

            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                Compare(field.GetValue(expected), field.GetValue(actual), $"{name}.{field.Name}", differences, tolerance);
            }
        }

        private static List<string> Compare(Moment expected, Moment actual, float tolerance = 0f)
        {
            List<string> differences = new();

            for (int i = 0; i < expected.Platforms.Length; i++)
            {
                Compare(expected.Platforms[i], actual.Platforms[i], $"platform {i}", differences, tolerance);
            }

            for (int i = 0; i < expected.Movers.Length; i++)
            {
                Compare(expected.Movers[i], actual.Movers[i], $"mover {i}", differences, tolerance);

                if (!ReferenceEquals(expected.Supports[i], actual.Supports[i]))
                {
                    differences.Add($"mover {i} stands on {expected.Supports[i]} {actual.Supports[i]}");
                }

                Compare(expected.Contacts[i], actual.Contacts[i], $"mover {i}", differences, tolerance);
            }

            return differences;
        }

        internal static void Compare(MovementContact[] expected, MovementContact[] actual, string name, List<string> differences, float tolerance = 0f)
        {
            if (!expected.Select(c => (c.Collider, c.HasPoint)).SequenceEqual(actual.Select(c => (c.Collider, c.HasPoint))))
            {
                differences.Add($"{name} has other contacts: {expected.Length} {actual.Length}");
                return;
            }

            for (int i = 0; i < expected.Length; i++)
            {
                Compare(expected[i].Normal, actual[i].Normal, $"{name}, contact {i}.Normal", differences, tolerance);
                Compare(expected[i].Point, actual[i].Point, $"{name}, contact {i}.Point", differences, tolerance);
            }
        }

        private void Step(float deltaTime, bool isLast) => MovementRunner.Step(PhysicsScene, deltaTime, isLast);

        /// <summary>Plays all ticks, and then, from every tenth one on, so many again in one go.</summary>
        /// <param name="drawnTolerance">
        /// When ticks are drawn outside of FixedUpdate, Unity works out the shape of what is drawn anew. What stands on a platform that
        /// leans is then off by a rounding error. Without this nothing is drawn, as if several ticks were played between two pictures.
        /// </param>
        private void PlayAgain(int ticks, Action<int> command, bool isSupportKnown = true, float deltaTime = DeltaTime, float? drawnTolerance = null)
        {
            Largest.Clear();
            bool isDrawn = platforms.Count == 0 || drawnTolerance.HasValue;
            Moment[] before = new Moment[ticks + 1];
            Moment[] after = new Moment[ticks + 1];

            for (int tick = 1; tick <= ticks; tick++)
            {
                command(tick);
                before[tick] = Capture();
                Step(deltaTime, isDrawn);
                after[tick] = Capture();
            }

            foreach (bool isWaiting in new[] { false, true })
            {
                for (int from = 10; from + Length <= ticks; from += 10)
                {
                    Moment start = isWaiting ? before[from + 1] : after[from];
                    Restore(start, isSupportKnown);
                    string name = $"{(isWaiting ? "with waiting commands, " : "")}from tick {from}";
                    Assert.IsEmpty(Compare(start, Capture()), $"{name}: not the state that was restored");

                    for (int tick = from + 1; tick <= from + Length; tick++)
                    {
                        if (!isWaiting || tick > from + 1)
                        {
                            command(tick);
                        }

                        Step(deltaTime, isDrawn && tick == from + Length);

                        Assert.IsEmpty(Compare(after[tick], Capture(), drawnTolerance ?? 0f), $"{name}: first at tick {tick}");

                        // Queries see every platform there, also one that is mounted on another.
                        for (int i = 0; i < platforms.Count; i++)
                        {
                            Vector3 place = after[tick].Platforms[i].Position;
                            TestAssert.AreEqual(place, platforms[i].GetComponent<Rigidbody>().position, $"{name}, tick {tick}: body of platform {i}", 1e-6f * (1f + place.magnitude));
                        }
                    }
                }
            }

            foreach ((string field, float error) in Largest.OrderByDescending(pair => pair.Value))
            {
                TestContext.WriteLine($"{field} {error:E2}");
            }
        }

        private CharacterMover CreateMover(Vector3 at, Scene? scene = null)
        {
            GameObject go = new($"Mover {movers.Count}");
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, scene ?? Scene);
            go.transform.position = at;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.center = new(0f, 0.9f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);

            if (!scene.HasValue)
            {
                movers.Add(mover);
            }

            return mover;
        }

        private MovingPlatform CreatePlatform(Vector3 at, Vector3 size, MovingPlatform mount = null)
        {
            GameObject go = new($"Platform {platforms.Count}");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.SetParent(mount == null ? null : mount.transform, false);
            go.transform.position = at;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.center = Vector3.down * size.y * 0.5f;
            MovingPlatform platform = go.AddComponent<MovingPlatform>();
            platforms.Add(platform);
            return platform;
        }

        private static float Next(Random random, float from, float to) => from + (to - from) * (float)random.NextDouble();

        private void CreateCourse()
        {
            Random random = new(7);
            CreateBox(Vector3.down, new(60f, 2f, 60f));

            for (int i = 0; i < 12; i++)
            {
                CreateBox(new(-12f + 0.3f * i, 0.1f * i, 8f), new(0.3f, 0.2f * i + 0.2f, 6f));
            }

            // Low enough to refuse to stand up and to turn.
            CreateBox(new(0f, 1.6f, 0f), new(7f, 0.4f, 7f));

            for (int i = 0; i < 250; i++)
            {
                CreateBox(new(Next(random, -20f, 20f), Next(random, -0.5f, 1f), Next(random, -20f, 20f)),
                    new(Next(random, 0.3f, 4f), Next(random, 0.2f, 2f), Next(random, 0.3f, 4f)),
                    Quaternion.Euler(i % 3 == 0 ? Next(random, -50f, 50f) : 0f, Next(random, 0f, 360f), i % 3 == 1 ? Next(random, -50f, 50f) : 0f));
            }
        }

        // ---------------------------------------------------------------- by itself

        private readonly Dictionary<string, int> seen = new();

        private void See(string what, bool isSeen) => seen[what] = seen.GetValueOrDefault(what) + (isSeen ? 1 : 0);

        /// <summary>Everything that a character can be told. Depends on the tick and on the state only.</summary>
        private void Command(CharacterMover mover, int who, int tick)
        {
            Random random = new(who * 1000 + tick / 20);
            float angle = Next(random, 0f, 2f * Mathf.PI);
            Vector3 way = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            int own = tick + who * 17;
            mover.MoveInput = way - 0.02f * Vector3.ProjectOnPlane(mover.Position, Vector3.up);
            mover.MoveSpeed = own % 40 < 20 ? 6f : 3f;
            mover.Frozen = own % 200 > 190;
            mover.CanJump = own % 130 > 5;
            mover.Gravity = own % 300 > 250 ? new Vector3(2f, -15f, 0f) : Vector3.down * 20f;
            mover.DesiredUp = own % 160 > 140 ? (Vector3.up + way * 0.5f).normalized : Vector3.up;

            float airTime = mover.CaptureState().AirTime;

            // The second one comes just after it has walked off an edge.
            if (own % 37 < 2 || (own % 3 == 0 && airTime > 0f && airTime < 0.07f))
            {
                mover.Jump();
            }

            if (own % 90 == 0)
            {
                mover.AddImpulse(way * 6f + Vector3.up * 4f);
            }

            if (own % 70 < 10)
            {
                mover.AddAcceleration(way * 15f);
            }

            if (own % 45 == 0)
            {
                See("refused to grow", !mover.TrySetHeight(mover.CaptureState().Simulation.Motor.Height < 1.5f ? 1.8f : 1f));
            }

            switch (own % 150)
            {
                case 10:
                    mover.TryBeginPhase(new VelocityPhase(way, 12f, 0.25f, 4f, entryVelocity: EntryVelocity.DropVertical, canceledBy: 1), 1, out _);
                    break;
                case 18:
                    mover.TryBeginPhase(new VelocityPhase(-way, 9f, 0.31f, float.PositiveInfinity, GravityMode.Apply, endOnContact: true, canceledBy: 1, turnsWithUp: true), 1, out _);
                    break;
                case 60:
                    mover.TryBeginPhase(new VelocityPhase(way, 5f, float.PositiveInfinity, 2f, GravityMode.Apply, EntryVelocity.Drop, canceledBy: 2, keepsGround: false), 1, out _);
                    break;
                case 75:
                    mover.AddImpulse(-way * 9f);
                    break;
                case 80:
                    mover.TryCancelPhase(2);
                    break;
                case 100:
                    mover.TryBeginPhase(VelocityPhase.ByDisplacement(GravityMode.Apply, 0.6f, canceledBy: 1), 1, out _);
                    break;
            }

            if (mover.ActivePhaseId != 0 && mover.ActivePhase.Speed == 0f)
            {
                mover.MovePhase(mover.ActivePhaseId, way * 0.05f);
            }
        }

        private void See(CharacterMover mover)
        {
            See("jumped", mover.LastResult.Jumped);
            See("turned", mover.LastTurn == TurnResult.Turned);
            See("turn refused", mover.LastTurn == TurnResult.Blocked);
            See("in the air", !mover.IsGrounded);
            See("in contact", mover.Contacts.Length > 0);
            See("phase ended by itself", mover.LastPhaseEnd.Reason == PhaseEndReason.Elapsed);
            See("phase ended by contact", mover.LastPhaseEnd.Reason == PhaseEndReason.Contact);
            See("phase canceled", mover.LastPhaseEnd.Reason == PhaseEndReason.Canceled);
            See("phase replaced", mover.LastPhaseEnd.Reason == PhaseEndReason.Replaced);
            See("endless phase", float.IsInfinity(mover.ActivePhase.Duration));
            See("infinite time in the air", float.IsInfinity(mover.CaptureState().AirTime));
            See("crouched", mover.CaptureState().Simulation.Motor.Height < 1.5f);
        }

        [Test]
        public void Alone([Values(true, false)] bool isSupportKnown, [Values(0.02f, 1f / 60f)] float deltaTime)
        {
            CreateCourse();
            Random random = new(11);

            for (int i = 0; i < 6; i++)
            {
                CreateMover(new(Next(random, -8f, 8f), 5f, Next(random, -8f, 8f))).ContactRule = _ => CharacterContact.Pass;
            }

            // So narrow that it cannot turn.
            CreateBox(new(40f, 1f, 0.95f), new(4f, 4f, 1f));
            CreateBox(new(40f, 1f, -0.95f), new(4f, 4f, 1f));
            CreateBox(new(40f, -1f, 0f), new(4f, 2f, 4f));
            CreateMover(new(40f, 0.01f, 0f));

            // Below a ceiling where it cannot stand up at first.
            CreateBox(new(85f, -1f, 0f), new(40f, 2f, 40f));
            CreateBox(new(85f, 1.6f, 0f), new(7f, 0.4f, 7f));
            CreateBox(new(75f, 2f, 0f), new(1f, 8f, 40f));
            CreateMover(new(85f, 2.01f, 0f));
            movers[^1].Teleport(new(85f, 2.01f, 10f));
            Assert.IsTrue(movers[^1].TrySetHeight(1f));
            movers[^1].Teleport(new(85f, 0.01f, 0f));
            seen.Clear();
            int latest = 0;
            CharacterState[] last = new CharacterState[movers.Count];
            CharacterState[] beforeLast = new CharacterState[movers.Count];
            bool[] wasTold = new bool[movers.Count];

            PlayAgain(600, tick =>
            {
                bool isNew = tick > latest;
                latest = Mathf.Max(latest, tick);

                for (int i = 0; i < movers.Count; i++)
                {
                    See(movers[i]);

                    if (isNew)
                    {
                        // What the last tick began with, and the one before that.
                        bool hasJumped = tick > 2 && movers[i].LastResult.Jumped;
                        CharacterState state = movers[i].CaptureState();
                        See("told to jump in the air, jumped on the ground", hasJumped && last[i].JumpTimeLeft > 0f && !wasTold[i] && last[i].Simulation.HasSupport && !beforeLast[i].Simulation.HasSupport);
                        See("jumped late", hasJumped && !last[i].Simulation.HasSupport && last[i].AirTime > 0f);
                        See("other speed in the air", tick > 2 && !state.Simulation.HasSupport && !last[i].Simulation.HasSupport && state.MoveSpeed != last[i].MoveSpeed);
                        beforeLast[i] = last[i];
                        last[i] = state;
                    }

                    Command(movers[i], i, tick);

                    if (isNew)
                    {
                        // A jump that it is told now lasts for the whole tolerance again.
                        wasTold[i] = movers[i].CaptureState().JumpTimeLeft > last[i].JumpTimeLeft;
                    }
                }
            }, isSupportKnown, deltaTime);

            Assert.IsEmpty(seen.Where(s => s.Value == 0).Select(s => s.Key), "setup: never happened");
        }

        /// <summary>Without a <see cref="CharacterMover"/> a turn stands between two ticks, and is part of the state.</summary>
        [Test]
        public void Simulation_AfterATurn()
        {
            CreateBox(Vector3.down, new(60f, 2f, 60f), Quaternion.Euler(0f, 0f, 20f));
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, Vector3.up * 2f);
            MovementSimulation simulation = new(motor, Vector3.down * 20f);
            MovementInput input = new() { Move = Vector3.right, Speed = 4f };

            for (int i = 0; i < 60; i++)
            {
                simulation.Simulate(DeltaTime, input);
            }

            Assert.IsTrue(simulation.IsGrounded, "setup");
            Assert.AreEqual(TurnResult.Turned, simulation.Turn(Quaternion.Euler(0f, 0f, 5f) * Vector3.up));
            SimulationState state = simulation.CaptureState();
            Collider support = simulation.Support;
            Assert.IsTrue(state.HasTurned);
            List<SimulationState> first = Play();
            simulation.RestoreState(state, support);
            List<SimulationState> second = Play();
            List<string> differences = new();

            for (int i = 0; i < first.Count; i++)
            {
                Compare(first[i], second[i], $"tick {i}", differences);
            }

            Assert.IsEmpty(differences);

            List<SimulationState> Play()
            {
                List<SimulationState> states = new();

                // A second turn before the tick starts from where the first one did.
                simulation.Turn(Quaternion.Euler(0f, 0f, 10f) * Vector3.up);
                states.Add(simulation.CaptureState());

                for (int i = 0; i < 20; i++)
                {
                    simulation.Simulate(DeltaTime, input);
                    states.Add(simulation.CaptureState());
                }

                return states;
            }
        }

        // ---------------------------------------------------------------- platforms

        private static void WalkAbout(CharacterMover mover, int who, int tick)
        {
            float angle = (tick / 25 + who) * 2.4f;
            mover.MoveInput = (tick / 50 + who) % 3 == 0 ? Vector3.zero : new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            mover.MoveSpeed = 2f;

            if ((tick + who * 13) % 80 == 0)
            {
                mover.Jump();
            }
        }

        [Test]
        public void OnPlatforms([Values(0f, 1000f)] float far, [Values] bool isDrawn)
        {
            Vector3 origin = new(far, 0f, far);
            CreateBox(origin + Vector3.down * 4f, new(90f, 2f, 90f));
            MovingPlatform lift = CreatePlatform(origin, new(6f, 1f, 6f));
            MovingPlatform table = CreatePlatform(origin + new Vector3(12f, 0f, 0f), new(8f, 1f, 8f));
            MovingPlatform ship = CreatePlatform(origin + new Vector3(0f, 0f, 16f), new(12f, 1f, 12f));
            MovingPlatform deck = CreatePlatform(origin + new Vector3(2f, 1f, 16f), new(5f, 1f, 5f), ship);
            MovingPlatform jumper = CreatePlatform(origin + new Vector3(-12f, 0f, 0f), new(6f, 1f, 6f));
            MovingPlatform left = CreatePlatform(origin + new Vector3(-2f, 0f, -14f), new(4f, 1f, 8f));
            MovingPlatform right = CreatePlatform(origin + new Vector3(2f, 0f, -14f), new(4f, 1f, 8f));

            foreach (Vector3 at in new[] { new Vector3(1f, 0.01f, 0f), new(14f, 0.01f, 1f), new(-4f, 0.01f, 16f), new(2f, 1.01f, 16f), new(-12f, 0.01f, 0f), new(0f, 0.01f, -14f) })
            {
                CreateMover(origin + at);
            }

            int carried = 0;
            int turned = 0;

            PlayAgain(400, tick =>
            {
                float time = tick * DeltaTime;
                lift.MoveTo(origin + new Vector3(Mathf.Sin(time) * 3f, Mathf.Sin(time * 1.7f), 0f), Quaternion.identity);
                table.MoveTo(origin + new Vector3(12f, 0f, 0f), Quaternion.Euler(0f, time * 60f, 0f));
                ship.MoveTo(origin + new Vector3(Mathf.Sin(time) * 2f, 0f, 16f), Quaternion.Euler(8f * Mathf.Sin(time * 1.1f), time * 10f, 6f * Mathf.Sin(time * 1.4f)));
                deck.MoveTo(new Vector3(2f + Mathf.Sin(time), 1f, 0f), Quaternion.Euler(0f, -time * 30f, 0f));

                if (tick % 90 == 0)
                {
                    jumper.Teleport(origin + new Vector3(-12f, tick % 180 == 0 ? 0f : -0.3f, 0f), Quaternion.Euler(0f, tick, 0f));
                }

                // Also in the tick in which it leaves everyone behind.
                jumper.MoveTo(origin + new Vector3(-12f + Mathf.Sin(time), tick % 180 < 90 ? 0f : -0.3f, 0f), Quaternion.Euler(0f, tick / 90 * 90f, 0f));
                left.MoveTo(origin + new Vector3(-2f, 0f, -14f + Mathf.Sin(time)), Quaternion.identity);
                right.MoveTo(origin + new Vector3(2f, 0f, -14f - Mathf.Sin(time)), Quaternion.identity);

                for (int i = 0; i < movers.Count; i++)
                {
                    carried += movers[i].PlatformVelocity == Vector3.zero ? 0 : 1;
                    turned += movers[i].PlatformTurnSpeed == 0f ? 0 : 1;

                    if (i < 5)
                    {
                        WalkAbout(movers[i], i, tick);
                    }
                }
            }, drawnTolerance: isDrawn ? far == 0f ? 1e-4f : 5e-4f : null);

            Assert.Greater(carried, 1000, "setup");
            Assert.Greater(turned, 300, "setup");
        }

        // ---------------------------------------------------------------- characters among themselves

        private static readonly CharacterContact[] Rules = { CharacterContact.Block, CharacterContact.Push, CharacterContact.Pass };

        private void CreateThrong()
        {
            CreateBox(Vector3.down, new(60f, 2f, 60f));
            CreateBox(new(3f, 2f, 0f), new(1f, 4f, 20f));

            for (int i = 0; i < 10; i++)
            {
                // Two of them at exactly the same place.
                int place = i == 9 ? 8 : i;
                CharacterContact rule = Rules[i == 4 ? 2 : i % 2];
                CreateMover(new(place % 3 * 0.9f, 0.01f, place / 3 * 0.9f)).ContactRule = _ => rule;
            }
        }

        private void Press(int tick)
        {
            for (int i = 0; i < movers.Count; i++)
            {
                Vector3 goal = new(tick % 160 < 80 ? 2f : -2f, 0f, i % 2);
                movers[i].MoveInput = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(goal - movers[i].Position, Vector3.up), 1f);

                if ((tick + 7 * i) % 60 == 0)
                {
                    movers[i].TryBeginPhase(new VelocityPhase(Vector3.right, 8f, 0.2f, 2f, canceledBy: 1), 1, out _);
                }
            }
        }

        [Test]
        public void InAThrong()
        {
            CreateThrong();
            int met = 0;

            PlayAgain(300, tick =>
            {
                Press(tick);
                met += movers.Sum(m => m.Contacts.Length);

                if (tick is 100 or 130)
                {
                    // Comes back as the last one in the list.
                    movers[2].enabled = tick == 130;
                    movers[2].Teleport(new(0.5f, 0.01f, 3.5f));
                }

                if (tick == 205)
                {
                    movers[9].Teleport(movers[8].Position);
                }
            });

            Assert.Greater(met, 1000, "setup");
        }

        /// <summary>One whose way comes from elsewhere walks through the throng and leans; where it is told to go next is part of the state.</summary>
        [Test]
        public void InAThrong_WithADrivenOne()
        {
            CreateThrong();
            CharacterMover driven = CreateMover(new(-2f, 0.01f, 1f));
            driven.IsDriven = true;
            int met = 0;

            PlayAgain(300, tick =>
            {
                Press(tick);
                met += driven.Contacts.Length;
                Vector3 up = Quaternion.Euler(0f, 0f, 20f * Mathf.Sin(0.05f * tick)) * Vector3.up;

                if (tick == 150)
                {
                    driven.Teleport(new(-2f, 0.01f, 1f), up);
                }
                else
                {
                    driven.MoveTo(new(-2f + 4f * Mathf.PingPong(0.01f * tick, 1f), 0.01f, 1f), up);
                }
            });

            Assert.Greater(met, 50, "setup");
        }

        [UnityTest]
        public IEnumerator TwoScenes_DoNotTouchEachOther()
        {
            CreateThrong();
            Scene other = SceneManager.CreateScene("ReplayOther", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            GameObject floor = new("Floor");
            SceneManager.MoveGameObjectToScene(floor, other);
            floor.AddComponent<BoxCollider>().size = new(60f, 0.02f, 60f);
            List<CharacterMover> others = Enumerable.Range(0, 5).Select(i => CreateMover(new(i * 0.5f, 0.02f, 0f), other)).ToList();
            Physics.SyncTransforms();
            Moment start = Capture();
            List<Moment> alone = new();
            List<(CharacterState State, Collider Support, MovementContact[] Contacts)[]> othersAlone = new();
            CharacterState[] othersAtStart = others.Select(m => m.CaptureState()).ToArray();

            for (int tick = 1; tick <= 120; tick++)
            {
                Resize(tick);
                Press(tick);
                Step(DeltaTime, true);
                alone.Add(Capture());
            }

            Vector3[] before = others.Select(m => m.Position).ToArray();

            for (int tick = 1; tick <= 120; tick++)
            {
                StepOther(tick);
            }

            Restore(start);

            for (int i = 0; i < others.Count; i++)
            {
                others[i].RestoreState(othersAtStart[i]);
            }

            for (int tick = 1; tick <= 120; tick++)
            {
                StepOther(tick);
                Resize(tick);
                Press(tick);
                Step(DeltaTime, true);
                Assert.IsEmpty(Compare(alone[tick - 1], Capture()), $"tick {tick}");
            }

            void StepOther(int tick)
            {
                others.ForEach(m => m.MoveInput = tick % 40 < 20 ? Vector3.right : Vector3.left);
                MovementRunner.Step(other.GetPhysicsScene(), 1f / 60f, tick % 2 == 0);
                (CharacterState State, Collider Support, MovementContact[] Contacts)[] states = others.Select(m => (m.CaptureState(), m.Support, m.Contacts.ToArray())).ToArray();

                if (othersAlone.Count < 120)
                {
                    othersAlone.Add(states);
                    return;
                }

                List<string> differences = new();

                for (int i = 0; i < states.Length; i++)
                {
                    Compare(othersAlone[tick - 1][i].State, states[i].State, $"other {i}", differences);
                    Compare(othersAlone[tick - 1][i].Contacts, states[i].Contacts, $"other {i}", differences);

                    if (!ReferenceEquals(othersAlone[tick - 1][i].Support, states[i].Support))
                    {
                        differences.Add($"other {i} stands on something else");
                    }
                }

                Assert.IsEmpty(differences, $"other scene, tick {tick}");
            }

            Assert.IsFalse(others.Select(m => m.Position).SequenceEqual(before), "setup: the other scene moved");
            CollectionAssert.AreEqual(others.Select(m => m.Position), others.Select(m => m.GetComponent<Rigidbody>().position));
            yield return SceneManager.UnloadSceneAsync(other);

            // Right after the other scene has had its turn.
            void Resize(int tick)
            {
                if (tick % 30 == 0)
                {
                    movers[tick / 30].TrySetHeight(tick % 60 == 0 ? 1.8f : 1f);
                }
            }
        }

        // ---------------------------------------------------------------- what is not possible

        private static IEnumerable<TestCaseData> GetMistakes()
        {
            static TestCaseData Of(string name, Func<CharacterState, CharacterState> change) => new TestCaseData(change).SetName($"Refuses({name})");
            yield return Of("default", _ => default);
            yield return Of("place", s => { s.Simulation.Motor.Position.x = float.NaN; return s; });
            yield return Of("no up", s => { s.Simulation.Motor.Up = Vector3.zero; return s; });
            yield return Of("too low", s => { s.Simulation.Motor.Height = 0.7f; return s; });
            yield return Of("velocity", s => { s.Simulation.Velocity.y = float.PositiveInfinity; return s; });
            yield return Of("phase without direction", s => { s.Simulation.Phase.Direction = Vector3.zero; return s; });
            yield return Of("phase without duration", s => { s.Simulation.Phase.Duration = float.NaN; return s; });
            yield return Of("phase that is over", s => { s.Simulation.Phase.TimeLeft = double.NegativeInfinity; return s; });
            yield return Of("phase that never ends", s => { s.Simulation.Phase.TimeLeft = double.PositiveInfinity; return s; });
            yield return Of("phase with a later id", s => { s.Simulation.Phase.Id = 100; return s; });
            yield return Of("no rotation", s => { s.Rotation = default; return s; });
            yield return Of("air time", s => { s.AirTime = float.NegativeInfinity; return s; });
            yield return Of("desired up", s => { s.DesiredUp.x = float.NaN; return s; });
            yield return Of("endless desired up", s => { s.DesiredUp.x = float.PositiveInfinity; return s; });
            yield return Of("the last one", s => { s.PlatformTurnSpeed = float.NaN; return s; });
        }

        [TestCaseSource(nameof(GetMistakes))]
        public void Refuses(Func<CharacterState, CharacterState> change)
        {
            CreateBox(Vector3.down, new(60f, 2f, 60f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            mover.MoveInput = Vector3.right;
            mover.TryBeginPhase(new VelocityPhase(Vector3.right, 8f, 10f, 2f), 1, out _);

            for (int i = 0; i < 10; i++)
            {
                Step(DeltaTime, true);
            }

            Moment before = Capture();
            Vector3 place = mover.GetComponent<Rigidbody>().position;
            CharacterState wrong = change(mover.CaptureState());
            Assert.Throws<ArgumentException>(() => mover.RestoreState(wrong));
            Assert.IsEmpty(Compare(before, Capture()));
            Assert.AreEqual(place, mover.GetComponent<Rigidbody>().position);
        }

        [Test]
        public void Platform_Refuses()
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, Vector3.one);
            platform.MoveTo(Vector3.up, Quaternion.identity);
            PlatformState good = platform.CaptureState();

            foreach (Func<PlatformState, PlatformState> change in new Func<PlatformState, PlatformState>[]
                     {
                         _ => default,
                         s => { s.Position.z = float.NaN; return s; },
                         s => { s.TargetRotation = default; return s; },
                         s => { s.HasMount = true; s.RotationOnMount = default; return s; },
                     })
            {
                PlatformState wrong = change(good);
                Assert.Throws<ArgumentException>(() => platform.RestoreState(wrong));
                List<string> differences = new();
                Compare(good, platform.CaptureState(), "platform", differences);
                Assert.IsEmpty(differences);
            }
        }

        [Test]
        public void Contacts_MoreThanThereCanBe_AreRefused()
        {
            CharacterMover mover = CreateMover(Vector3.zero);
            Assert.Throws<ArgumentException>(() => mover.RestoreContacts(new MovementContact[9]));
        }

        [Test]
        public void WhatIsNearlyADirection_BecomesOne()
        {
            CreateBox(Vector3.down, new(60f, 2f, 60f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            CharacterState state = mover.CaptureState();
            state.Simulation.Motor.Up = new Vector3(0f, 1.01f, 0f);
            state.Rotation = new Quaternion(0f, 0.99f, 0f, 0f);
            mover.RestoreState(state);
            Assert.AreEqual(Vector3.up, mover.Up);
            Assert.AreEqual(1f, mover.Rotation.y, 1e-6f);
        }

        /// <summary>Also where it is told to go.</summary>
        [Test]
        public void Platform_WhatIsNearlyARotation_BecomesOne()
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(6f, 1f, 6f));
            CreateMover(new(2f, 0.01f, 0f));

            for (int i = 0; i < 5; i++)
            {
                Step(DeltaTime, true);
            }

            platform.MoveTo(Vector3.up * 0.1f, Quaternion.Euler(0f, 5f, 0f));
            Moment start = Capture();
            Step(DeltaTime, true);
            Moment expected = Capture();
            Quaternion turn = start.Platforms[0].TargetRotation;
            start.Platforms[0].TargetRotation = new Quaternion(turn.x * 0.7f, turn.y * 0.7f, turn.z * 0.7f, turn.w * 0.7f);
            Restore(start);
            Assert.AreEqual(1f, Quaternion.Dot(platform.CaptureState().TargetRotation, platform.CaptureState().TargetRotation), 1e-5f);
            Step(DeltaTime, true);
            TestAssert.AreEqual(expected.Movers[0].Simulation.Motor.Position, movers[0].CaptureState().Simulation.Motor.Position, "rider", 1e-5f);
            Assert.AreEqual(1f, Quaternion.Dot(platform.CaptureState().Rotation, platform.CaptureState().Rotation), 1e-5f);
        }

        /// <summary>Far from the origin, by less than what a body may be off there.</summary>
        [Test]
        public void ATeleportByVeryLittle_IsNotLost([Values(0f, 1000f)] float far, [Values] bool isFromAPool)
        {
            Vector3 origin = new(far, 0f, far);
            Vector3 step = Vector3.right * (far == 0f ? 3e-7f : 5e-4f);
            MovingPlatform platform = CreatePlatform(origin, Vector3.one);
            MovingPlatform mounted = CreatePlatform(origin + Vector3.up * 3f, Vector3.one, platform);
            Step(DeltaTime, true);
            Vector3 before = platform.CaptureState().Position;
            Vector3 mountedBefore = mounted.CaptureState().Position;

            if (isFromAPool)
            {
                platform.gameObject.SetActive(false);
                platform.transform.position = before + step;
                platform.gameObject.SetActive(true);
                Physics.SyncTransforms();
            }
            else
            {
                platform.Teleport(before + step, Quaternion.identity);
            }

            Vector3 there = before + step;
            Vector3 mountedThere = mountedBefore + step;
            float tolerance = far == 0f ? 1e-7f : 7e-5f;
            Check("at once");
            Moment moment = Capture();
            Step(DeltaTime, true);
            Check("after a tick");
            platform.Teleport(origin + Vector3.forward, Quaternion.identity);
            Step(DeltaTime, true);
            Restore(moment);
            Check("after going back");
            Step(DeltaTime, true);
            Check("a tick after going back");

            void Check(string when)
            {
                TestAssert.AreEqual(there, platform.CaptureState().Position, $"state, {when}", tolerance);
                TestAssert.AreEqual(there, platform.GetComponent<Rigidbody>().position, $"body, {when}", tolerance);
                TestAssert.AreEqual(mountedThere, mounted.CaptureState().Position, $"state of mounted, {when}", 2f * tolerance);
                TestAssert.AreEqual(mountedThere, mounted.GetComponent<Rigidbody>().position, $"body of mounted, {when}", 2f * tolerance);
            }
        }

        // ---------------------------------------------------------------- when it may be called

        [Test]
        public void WithinARule_NothingIsPlayedOrRestored([Values] bool isResizing)
        {
            CreateBox(Vector3.down, new(60f, 2f, 60f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            CharacterMover other = CreateMover(new(0.9f, 0.01f, 0f));
            Assert.IsTrue(mover.TrySetHeight(1f));
            CharacterState state = mover.CaptureState();
            mover.MoveInput = Vector3.right;
            KinematicMotor motor = new(PhysicsScene, 0.4f, 1.8f, Vector3.up * 30f);
            MovementSimulation simulation = new(motor, Vector3.down * 20f);
            SimulationState own = simulation.CaptureState();
            SimulationState another = own;
            another.Motor.Position += Vector3.right;
            List<Exception> caught = new();
            mover.ContactRule = _ =>
            {
                caught.Add(Assert.Catch(() => Step(DeltaTime, true)));
                caught.Add(Assert.Catch(() => mover.RestoreState(state)));
                caught.Add(Assert.Catch(() => other.CaptureState()));
                caught.Add(Assert.Catch(() => motor.RestoreState(another.Motor)));
                caught.Add(Assert.Catch(() => simulation.RestoreState(another)));
                caught.Add(Assert.Catch(() => simulation.RestoreContacts(new MovementContact[1])));
                return CharacterContact.Block;
            };

            if (isResizing)
            {
                mover.TrySetHeight(1.8f);
            }
            else
            {
                for (int i = 0; i < 10; i++)
                {
                    Step(DeltaTime, true);
                }
            }

            Assert.IsNotEmpty(caught, "setup");
            CollectionAssert.AllItemsAreInstancesOfType(caught, typeof(InvalidOperationException));
            List<string> differences = new();
            Compare(own, simulation.CaptureState(), "simulation", differences);
            Assert.IsEmpty(differences);
            Assert.Zero(simulation.Contacts.Length);
        }

        [Test]
        public void AfterARuleHasThrown_ItGoesOn([Values] bool isResizing)
        {
            CreateBox(Vector3.down, new(60f, 2f, 60f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            CreateMover(new(0.9f, 0.01f, 0f));
            MovingPlatform platform = CreatePlatform(new(10f, 5f, 0f), Vector3.one);
            mover.MoveInput = Vector3.right;
            Assert.IsTrue(mover.TrySetHeight(1f));
            mover.ContactRule = _ => throw new NotSupportedException();
            Assert.Throws<NotSupportedException>(() =>
            {
                if (isResizing)
                {
                    mover.TrySetHeight(1.8f);
                }

                for (int i = 0; i < 10; i++)
                {
                    platform.MoveTo(new(10f, 5f + i, 0f), Quaternion.identity);
                    Step(DeltaTime, true);
                }
            });
            mover.ContactRule = _ => CharacterContact.Pass;
            Assert.AreEqual(0, MovingPlatform.OnTheirWay.Count);
            float from = mover.Position.x;
            Step(DeltaTime, true);
            Assert.Greater(mover.Position.x, from);
            Assert.IsTrue(mover.TrySetHeight(1.8f));
        }

        [Test]
        public void Step_NeedsATimeAndAScene([Values(0f, -1f, float.NaN, float.PositiveInfinity)] float deltaTime)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => MovementRunner.Step(deltaTime));
            Assert.Throws<ArgumentOutOfRangeException>(() => MovementRunner.Step(PhysicsScene, deltaTime));
        }

        // ---------------------------------------------------------------- others

        /// <summary>A transform that a script has written before would otherwise go over the body in the next physics step.</summary>
        [Test]
        public void Restore_GoesOverWhatWasWrittenToTheTransform()
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, Vector3.one);
            CharacterMover mover = CreateMover(new(5f, 0f, 0f));
            Step(DeltaTime, true);
            Moment moment = Capture();
            platform.transform.position = Vector3.up * 9f;
            mover.transform.position = Vector3.up * 19f;
            Restore(moment);
            Physics.SyncTransforms();
            Assert.AreEqual(Vector3.zero, platform.GetComponent<Rigidbody>().position);
            Assert.AreEqual(mover.Position, mover.GetComponent<Rigidbody>().position);
            Assert.IsEmpty(Compare(moment, Capture()));
        }

        /// <summary>Then all transforms are looked at, while what is played has not been drawn yet.</summary>
        [Test]
        public void APlatformEnabledMeanwhile_LeavesTheOthersWhereTheyAre()
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, Vector3.one);
            MovingPlatform mounted = CreatePlatform(Vector3.up * 3f, Vector3.one, platform);
            MovingPlatform late = CreatePlatform(Vector3.right * 9f, Vector3.one);
            late.enabled = false;

            for (int tick = 1; tick <= 5; tick++)
            {
                platform.MoveTo(Vector3.forward * tick, Quaternion.Euler(0f, 10f * tick, 0f));
                late.enabled = tick > 3;
                Step(DeltaTime, false);
            }

            Assert.AreEqual(Vector3.forward * 5f, platform.CaptureState().Position);
            TestAssert.AreEqual(Vector3.forward * 5f + Vector3.up * 3f, mounted.CaptureState().Position, "mounted");
        }

        [Test]
        public void WithoutASupport_ItIsLookedForAgain()
        {
            BoxCollider floor = CreateBox(Vector3.down, new(60f, 2f, 60f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);

            for (int i = 0; i < 5; i++)
            {
                Step(DeltaTime, true);
            }

            CharacterState state = mover.CaptureState();
            mover.RestoreState(state);
            Assert.AreSame(floor, mover.Support);
            Assert.AreSame(floor, mover.LastResult.Support);
            state.Simulation.HasSupport = false;
            mover.RestoreState(state, floor);
            Assert.IsNull(mover.Support);
            Assert.IsFalse(mover.IsGrounded);
            state.Simulation.HasSupport = true;
            Object.DestroyImmediate(floor);
            mover.RestoreState(state);
            Assert.IsNull(mover.Support, "nothing there any more");
        }

        [Test]
        public void DoesNotAllocate()
        {
            CreateThrong();
            MovingPlatform platform = CreatePlatform(new(0f, 5f, 0f), Vector3.one);
            CharacterMover driven = CreateMover(new(-2f, 0.01f, 1f));
            driven.IsDriven = true;

            for (int tick = 1; tick <= 100; tick++)
            {
                Press(tick);
                Step(DeltaTime, tick % 2 == 0);
            }

            PlatformState place = platform.CaptureState();
            CharacterState[] states = movers.Select(m => m.CaptureState()).ToArray();
            MovementContact[] contacts = new MovementContact[8];

            void Run()
            {
                for (int round = 0; round < 3; round++)
                {
                    platform.RestoreState(place);

                    for (int i = 0; i < states.Length; i++)
                    {
                        ReadOnlySpan<MovementContact> met = movers[i].Contacts;
                        int count = met.Length;
                        met.CopyTo(contacts);
                        Collider support = movers[i].Support;
                        movers[i].RestoreState(states[i], round == 0 ? support : null);
                        states[i] = movers[i].CaptureState();
                        movers[i].RestoreContacts(new ReadOnlySpan<MovementContact>(contacts, 0, count));
                    }

                    for (int tick = 0; tick < Length; tick++)
                    {
                        platform.MoveTo(new(0f, 5f + 0.01f * tick, 0f), Quaternion.identity);
                        driven.MoveTo(new(-2f + 0.1f * tick, 0.01f, 1f));
                        Step(DeltaTime, tick == Length - 1);
                    }
                }
            }

            Run();
            Assert.That(Run, new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
        }
    }
}
