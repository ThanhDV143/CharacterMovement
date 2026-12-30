using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What a character stands on stays its ground for as long as it bears it, whatever else there is at the same height.</summary>
    public sealed partial class LeavingAndLandingTests
    {
        private BoxCollider CreateStillBox(Vector3 top, Vector3 size)
        {
            BoxCollider box = CreateBox(top + Vector3.down * (0.5f * size.y), size);
            created.Add(box.gameObject);
            return box;
        }

        private static Collider ColliderOf(MovingPlatform platform) => platform.GetComponent<Collider>();

        /// <summary>A ferry comes past a quay with the same top.</summary>
        [Test, Pairwise]
        public void RidesPastGroundOfTheSameHeight_StaysOnItsPlatform([Values("still platform", "still box", "platform that crosses", "platform 1 mm lower")] string other,
            [Values(1f, 6f, 12f)] float speed, [Values] bool isOtherFirst, [Values(0f, 1000f)] float far)
        {
            Vector3 origin = new(far, 0f, far);
            MovingPlatform ferry = null;
            MovingPlatform quay = null;
            Vector3 at = origin + new Vector3(6f, other.EndsWith("lower") ? -0.001f : 0f, 0f);

            void CreateOther()
            {
                if (other == "still box")
                {
                    CreateStillBox(at, new(3f, 0.3f, 12f));
                }
                else
                {
                    quay = CreatePlatform(at, new(3f, 0.3f, 12f));
                }
            }

            if (isOtherFirst)
            {
                CreateOther();
            }

            ferry = CreatePlatform(origin, new(6f, 0.3f, 6f));

            if (!isOtherFirst)
            {
                CreateOther();
            }

            CharacterMover mover = CreateMover(origin + Vector3.up * 0.01f);
            Physics.SyncTransforms();
            Step(3);
            int first = tick;
            move = () =>
            {
                float time = (tick - first) * deltaTime;
                ferry.MoveTo(origin + Vector3.right * (speed * time), Quaternion.identity);

                if (other == "platform that crosses")
                {
                    quay.MoveTo(at + Vector3.forward * (2f * time), Quaternion.identity);
                }
            };

            for (int i = 0; i < Mathf.RoundToInt(12f / speed / deltaTime); i++)
            {
                Step();
                Assert.AreSame(ColliderOf(ferry), mover.Support, $"tick {i}");
            }

            TestAssert.AreEqual(ferry.GetComponent<Rigidbody>().position, mover.Position, "place", 0.02f);
        }

        /// <summary>What is really higher takes it over, however little.</summary>
        [Test]
        public void RidesOntoHigherGround_StandsOnThat([Values(0.0005f, 0.001f, 0.005f)] float higher, [Values] bool isBox)
        {
            MovingPlatform ferry = CreatePlatform(Vector3.zero, new(6f, 0.3f, 6f));
            Vector3 at = new(5f, higher, 0f);
            Collider quay = isBox ? CreateStillBox(at, new(3f, 0.3f, 12f)) : ColliderOf(CreatePlatform(at, new(3f, 0.3f, 12f)));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            Physics.SyncTransforms();
            Step(3);
            move = () => ferry.MoveTo(Vector3.right * (1f * (Time - 0.06f)), Quaternion.identity);
            StepUntil(() => mover.Support == quay, 5f);
            Assert.AreEqual(3.5f, mover.Position.x, 0.45f);
        }

        /// <summary>
        /// It comes down on both at once, and goes with one of them. When place or shape tell them apart, it is the same one however they were
        /// created.
        /// </summary>
        [Test, Pairwise]
        public void ComesDownOnTwoAtTheSameHeight_ThatPart_GoesWithOne([Values("same", "wider", "beside", "three")] string kind, [Values(1f, -1f)] float sign, [Values(0, 1, 5)] int together,
            [Values] bool isReplayed)
        {
            var ends = new List<Vector3>();

            foreach (bool isReversed in new[] { false, true })
            {
                DestroyScene();
                Vector3 size = new(30f, 0.3f, 12f);
                var makers = new List<Func<MovingPlatform>>
                {
                    () => CreatePlatform(Vector3.zero, size),
                    () => CreatePlatform(kind == "beside" ? Vector3.right : Vector3.zero, kind == "wider" ? new(34f, 0.3f, 12f) : size),
                };

                if (kind == "three")
                {
                    makers.Add(() => CreatePlatform(Vector3.zero, size));
                }

                var decks = new MovingPlatform[makers.Count];

                for (int i = 0; i < decks.Length; i++)
                {
                    int at = isReversed ? decks.Length - 1 - i : i;
                    decks[at] = makers[at]();
                }

                CharacterMover mover = CreateMover(Vector3.up * 0.01f);
                Physics.SyncTransforms();
                Step(3 + together);
                Vector3[] ways = { Vector3.right * (6f * sign), Vector3.left * (6f * sign), Vector3.forward * 6f };
                Vector3[] starts = decks.Select(deck => deck.transform.position).ToArray();
                int first = tick;

                if (isReplayed)
                {
                    // Told what it stands on.
                    CharacterState state = mover.CaptureState();
                    Step(2);
                    mover.RestoreState(state, mover.Support);
                    tick = first;
                }

                move = () =>
                {
                    for (int i = 0; i < decks.Length; i++)
                    {
                        decks[i].MoveTo(starts[i] + ways[i] * ((tick - first) * deltaTime), Quaternion.identity);
                    }
                };

                Step();
                Collider support = mover.Support;

                for (int i = 0; i < 10; i++)
                {
                    Step();
                    Assert.AreSame(support, mover.Support);
                }

                Assert.AreEqual(1.32f, Flatten(mover.Position).magnitude, 0.01f);
                ends.Add(mover.Position);
            }

            Assert.IsTrue(kind is "same" or "three" || ends[0].Equals(ends[1]), $"{ends[0]} {ends[1]}");
        }

        /// <summary>It has stood on one of them before the other one was there.</summary>
        [Test]
        public void StandsOnAPlatform_AnotherOneComesIntoTheSamePlace_StaysOnItsOwn([Values(1f, -1f)] float sign, [Values(1, 5)] int together, [Values] bool isOtherFirst)
        {
            Vector3 size = new(30f, 0.3f, 12f);
            Vector3 aside = Vector3.back * 20f;
            MovingPlatform other = isOtherFirst ? CreatePlatform(aside, size) : null;
            MovingPlatform own = CreatePlatform(Vector3.zero, size);
            other = isOtherFirst ? other : CreatePlatform(aside, size);
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            Physics.SyncTransforms();
            Step(5);
            other.Teleport(Vector3.zero, Quaternion.identity);
            Step(together);
            int first = tick;
            move = () =>
            {
                own.MoveTo(Vector3.right * (sign * 6f * (tick - first) * deltaTime), Quaternion.identity);
                other.MoveTo(Vector3.left * (sign * 6f * (tick - first) * deltaTime), Quaternion.identity);
            };
            Step(10);
            Assert.AreSame(ColliderOf(own), mover.Support);
            Assert.AreEqual(sign * 1.2f, mover.Position.x, 0.01f);
        }

        /// <summary>Who arrives on a platform that lies in a floor stands on the platform, on both sides of a seam likewise.</summary>
        [Test]
        public void ComesDownWhereAPlatformLiesInTheFloor_StandsOnThePlatform([Values] bool isFloorFirst, [Values(0f, 0.7f, 1000f)] float at)
        {
            Vector3 origin = Vector3.right * at;
            MovingPlatform lift = null;

            if (!isFloorFirst)
            {
                lift = CreatePlatform(origin, new(4f, 0.3f, 4f));
            }

            CreateStillBox(origin, new(20f, 1f, 20f));
            lift = lift != null ? lift : CreatePlatform(origin, new(4f, 0.3f, 4f));
            CharacterMover mover = CreateMover(origin + new Vector3(0.3f, 0.5f, 0.2f));
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            Step(3);
            Assert.AreSame(ColliderOf(lift), mover.Support);
            int first = tick;
            move = () => lift.MoveTo(origin + Vector3.up * (2f * (tick - first) * deltaTime), Quaternion.identity);
            Step(10);
            Assert.AreEqual(0.4f, mover.Position.y, 0.02f);
        }

        /// <summary>The floor is still, the table in it turns below the character, and slopes that go past each other do the same.</summary>
        [Test]
        public void StandsWhereOtherGroundTurnsOrSlidesInTheSamePlane_IsNotMoved([Values("table", "slope")] string kind, [Values] bool isOtherFirst)
        {
            Quaternion lean = kind == "slope" ? Quaternion.Euler(0f, 0f, 20f) : Quaternion.identity;
            BoxCollider floor = null;
            MovingPlatform other = null;

            void CreateFloor()
            {
                floor = CreateStillBox(Vector3.zero, new(20f, 1f, 20f));
                floor.transform.SetPositionAndRotation(lean * (Vector3.down * 0.5f), lean);
            }

            void CreateOther()
            {
                other = CreatePlatform(Vector3.forward * 30f, new(8f, 0.3f, 8f));
                other.Teleport(Vector3.forward * 30f, lean);
            }

            if (isOtherFirst)
            {
                CreateOther();
                CreateFloor();
            }
            else
            {
                CreateFloor();
                CreateOther();
            }

            CharacterMover mover = CreateMover(lean * (Vector3.up * 0.05f) + Vector3.up * 0.05f);
            Physics.SyncTransforms();
            Step(30);
            Assert.AreSame(floor, mover.Support, "setup");
            other.Teleport(Vector3.zero, lean);
            int first = tick;
            move = () => other.MoveTo(kind == "slope" ? lean * (Vector3.right * (Mathf.Sin((tick - first) * deltaTime) * 2f)) : Vector3.zero,
                kind == "table" ? Quaternion.Euler(0f, 90f * (tick - first) * deltaTime, 0f) : lean);
            Vector3 stood = mover.Position;

            for (int i = 0; i < 100; i++)
            {
                Step();
                Assert.AreSame(floor, mover.Support, $"tick {i}");
            }

            TestAssert.AreEqual(stood, mover.Position, "place", 0.002f);
        }

        /// <summary>
        /// Decks with the same top go to and fro below characters that stand or walk. Nobody changes over while the deck below still
        /// bears it, and nothing depends on the order in which they were created, nor on being played again.
        /// </summary>
        [Test]
        public void AmongDecksOfTheSameHeight_ChangesOnlyAtTheEdge([NUnit.Framework.Range(1, 24)] int seed)
        {
            const int Decks = 7;
            const int Characters = 4;
            const int Ticks = 160;
            var runs = new List<List<Vector3>>();

            foreach (bool isReversed in new[] { false, true })
            {
                DestroyScene();
                var random = new System.Random(seed);
                float Next(float from, float to) => from + (float)random.NextDouble() * (to - from);
                var places = new Vector3[Decks];
                var sizes = new Vector3[Decks];
                var ways = new Vector3[Decks, 4];

                for (int i = 0; i < Decks; i++)
                {
                    // Some of them are twins.
                    places[i] = i % 3 == 2 ? places[i - 1] : new Vector3(Next(-4f, 4f), 0f, Next(-4f, 4f));
                    sizes[i] = i % 3 == 2 ? sizes[i - 1] : new Vector3(Next(3f, 9f), 0.3f, Next(3f, 9f));

                    for (int k = 0; k < 4; k++)
                    {
                        ways[i, k] = i == 0 || (k == 0 && i % 2 == 0) ? Vector3.zero : new Vector3(Next(-4f, 4f), 0f, Next(-4f, 4f));
                    }
                }

                var decks = new MovingPlatform[Decks];
                var movers = new CharacterMover[Characters];
                CreateStillBox(Vector3.down * 0.0002f, new(60f, 0.2f, 60f));

                for (int i = 0; i < Decks; i++)
                {
                    int at = isReversed ? Decks - 1 - i : i;
                    decks[at] = CreatePlatform(places[at], sizes[at]);
                }

                for (int i = 0; i < Characters; i++)
                {
                    int at = isReversed ? Characters - 1 - i : i;
                    movers[at] = CreateMover(new((at % 2) * 3f - 1.5f, 0.2f, (at / 2) * 3f - 1.5f));
                    movers[at].ContactRule = _ => CharacterContact.Pass;
                    movers[at].MoveSpeed = 2f;
                }

                Physics.SyncTransforms();
                var trace = new List<Vector3>();
                var supports = new Collider[Characters];
                Vector3[] now = places.ToArray();
                move = () =>
                {
                    for (int i = 0; i < Decks; i++)
                    {
                        now[i] += ways[i, (tick - 1) / 40 % 4] * deltaTime;
                        decks[i].MoveTo(now[i], Quaternion.identity);
                    }
                };

                for (int t = 0; t < Ticks; t++)
                {
                    for (int i = 0; i < Characters; i++)
                    {
                        movers[i].MoveInput = i % 2 == 0 ? Vector3.zero : Quaternion.Euler(0f, t * 3f + i * 90f, 0f) * Vector3.forward;
                        supports[i] = movers[i].IsGrounded ? movers[i].Support : null;
                    }

                    Step();

                    for (int i = 0; i < Characters; i++)
                    {
                        trace.Add(movers[i].Position);
                        trace.Add(movers[i].Velocity);
                        int stood = Array.FindIndex(decks, deck => ColliderOf(deck) == supports[i]);

                        if (stood >= 0 && t > 20 && movers[i].Support != supports[i])
                        {
                            Vector3 from = movers[i].Position - now[stood];
                            bool isBorne = Mathf.Abs(from.x) < 0.5f * sizes[stood].x - 0.01f && Mathf.Abs(from.z) < 0.5f * sizes[stood].z - 0.01f;

                            // Two that have been the same until now are told apart as they part.
                            bool isTwin = Enumerable.Range(0, Decks).Any(k => k != stood && sizes[k] == sizes[stood] && places[k] == places[stood]);
                            Assert.IsTrue(!isBorne || isTwin, $"seed {seed} tick {t} character {i}: left deck {stood} at {from}");
                        }
                    }
                }

                runs.Add(trace);
            }

            for (int i = 0; i < runs[0].Count; i++)
            {
                Assert.IsTrue(runs[0][i].Equals(runs[1][i]), $"seed {seed} tick {i / (2 * Characters)} {runs[0][i]:F6} {runs[1][i]:F6}");
            }
        }

        /// <summary>However the ground goes, a blow down tells of the landing on what is below, also when that lies only a little lower.</summary>
        [Test, Pairwise]
        public void BlowDown_AsTheGroundGoes_TellsTheLanding([Values("disabled", "destroyed", "trigger", "ignored", "teleported", "teleported down", "moved by transform", "sinks", "is lowered")] string way,
            [Values(0.0005f, 0.004f, 0.009f, 0.012f, 0.04f)] float gap, [Values(0f, 13f)] float blow, [Values] bool isJump)
        {
            bool isMoved = way == "moved by transform";
            MovingPlatform deck = isMoved ? null : CreatePlatform(Vector3.zero, new(12f, 0.08f, 12f));
            Collider old = isMoved ? CreateStillBox(Vector3.zero, new(12f, 0.08f, 12f)) : ColliderOf(deck);
            Collider floor = way == "is lowered" ? old : CreateStillBox(Vector3.down * gap, new(10f, 0.5f, 10f));

            if (way != "is lowered")
            {
                // Inside the deck otherwise.
                floor.transform.position += Vector3.down * 5f;
            }

            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Physics.SyncTransforms();
            Step(3);
            Assert.AreSame(old, mover.Support, "setup");

            switch (way)
            {
                case "teleported": deck.Teleport(Vector3.right * 30f, Quaternion.identity); break;
                case "teleported down": deck.Teleport(Vector3.down * 5f, Quaternion.identity); break;
                case "is lowered": deck.Teleport(Vector3.down * gap, Quaternion.identity); break;
                case "sinks": deck.MoveTo(Vector3.down * (3f * deltaTime), Quaternion.identity); break;
                case "moved by transform": old.transform.position += Vector3.right * 30f; break;
                default: LetThrough(old, mover, way); break;
            }

            if (way != "is lowered")
            {
                floor.transform.position += Vector3.up * 5f;
            }

            Physics.SyncTransforms();
            mover.AddImpulse(Vector3.down * blow);

            if (isJump)
            {
                mover.Jump();
            }

            Step();

            // Without a blow it is told from the height on from which it falls at all.
            if (blow > 0f)
            {
                Assert.IsTrue(mover.LastResult.Landed);

                // Where it has nothing below when it jumps, the jump takes from the blow first.
                float jump = isJump && gap > 0.01f && way != "sinks" ? 6.73f : 0f;
                Assert.AreEqual((way == "sinks" ? 16f : 13f) - jump, mover.LastResult.LandingSpeed, 0.6f);
            }
            else if (gap < 0.01f || way == "sinks")
            {
                Assert.IsFalse(mover.LastResult.Landed);
            }

            if (!isJump)
            {
                Assert.AreSame(floor, blow > 0f ? mover.Support : floor);
            }
        }

        /// <summary>Ground that stays where it is stops a blow down as ever, also one that goes along or turns.</summary>
        [Test]
        public void BlowDown_OnGroundThatStays_IsNoLanding([Values("still", "train", "up", "down", "table", "ramp", "pitches")] string way, [Values(0f, 1000f)] float far)
        {
            Vector3 origin = new(far, 0f, far);
            Quaternion lean = way == "ramp" ? Quaternion.Euler(0f, 0f, 25f) : Quaternion.identity;
            MovingPlatform deck = CreatePlatform(origin, new(12f, 0.3f, 12f));
            deck.Teleport(origin, lean);
            CharacterMover mover = CreateMover(origin + new Vector3(1.5f, way == "ramp" ? 0.9f : 0.05f, 1f));
            Physics.SyncTransforms();
            StepUntil(() => mover.IsGrounded);
            Step(20);
            int first = tick;
            move = () =>
            {
                float time = (tick - first) * deltaTime;
                Vector3 place = way switch { "train" => Vector3.right * (8f * time), "up" => Vector3.up * (3f * time), "down" => Vector3.down * (3f * time), _ => Vector3.zero };
                Quaternion turn = way switch { "table" => Quaternion.Euler(0f, 90f * time, 0f), "pitches" => Quaternion.Euler(12f * Mathf.Sin(3f * time), 0f, 9f * Mathf.Sin(2f * time)), _ => lean };
                deck.MoveTo(origin + place, turn);
            };

            for (int i = 0; i < 100; i++)
            {
                if (i % 5 == 3)
                {
                    mover.AddImpulse(Vector3.down * 13f);
                }

                mover.MoveInput = i % 40 < 20 ? Vector3.zero : Vector3.right * (i % 80 < 40 ? 1f : -1f);
                Step();
                Assert.IsTrue(mover.IsGrounded, $"tick {i}");
                Assert.IsFalse(mover.LastResult.Landed, $"tick {i} speed {mover.LastResult.LandingSpeed}");
            }
        }

        /// <summary>A platform that is teleported but still bears it neither gives it anything in that tick nor takes it away.</summary>
        [Test]
        public void TeleportedInPlace_GoesOnAsBefore([Values(2, 5, 40)] int ticksOnIt, [Values(0f, 0.3f)] float aside, [Values] bool goesOn)
        {
            MovingPlatform belt = CreatePlatform(Vector3.zero, new(60f, 0.3f, 20f));
            Vector3 place = Vector3.zero;
            bool isMoving = true;
            move = () =>
            {
                if (isMoving)
                {
                    belt.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
                }
            };
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt);
            Vector3 given = GetGiven(mover);
            belt.Teleport(place += Vector3.back * aside, Quaternion.identity);
            isMoving = false;
            float x = mover.Position.x;
            Step();
            TestAssert.AreEqual(given, GetGiven(mover), "given in the tick", 0.001f);
            Assert.AreEqual(given.x * deltaTime, mover.Position.x - x, 0.001f);
            Assert.AreEqual(0f, mover.Position.z, 0.001f);
            isMoving = goesOn;
            Step();
            TestAssert.AreEqual(Vector3.MoveTowards(given, goesOn ? Vector3.right * 6f : Vector3.zero, Grip), GetGiven(mover), "given after it", 0.001f);
        }

        /// <summary>Teleported away, it is gone like one that was switched off.</summary>
        [Test]
        public void TeleportedAway_GoesOnWithTheSpeed([Values(2, 40)] int ticksOnIt)
        {
            var speeds = new List<Vector3>();

            foreach (bool isTeleport in new[] { false, true })
            {
                DestroyScene();
                MovingPlatform belt = CreatePlatform(Vector3.zero, new(60f, 0.3f, 20f));
                move = () => belt.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
                CharacterMover mover = CreateMover(Vector3.up * 0.4f);
                Physics.SyncTransforms();
                StepUntil(() => mover.LastResult.Landed);
                Step(ticksOnIt);
                move = null;

                if (isTeleport)
                {
                    belt.Teleport(Vector3.forward * 200f, Quaternion.identity);
                }
                else
                {
                    belt.gameObject.SetActive(false);
                }

                Step(3);
                speeds.Add(mover.Velocity);
            }

            TestAssert.AreEqual(speeds[0], speeds[1], "velocity", 0.001f);
        }

        /// <summary>Who has the speed of the belt goes on with it at once. Who has just come down there is still taken along bit by bit.</summary>
        [Test]
        public void LetGoOfByAWall_GoesOnWithTheBelt_IfItHadItsSpeed([Values(3, 60)] int ticksBefore, [Values(1, 20)] int held)
        {
            MovingPlatform belt = CreatePlatform(Vector3.zero, new(60f, 0.3f, 20f));
            move = () => belt.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksBefore);
            BoxCollider wall = CreateStillBox(mover.Position + new Vector3(0.91f, 3f, 0f), new(1f, 3f, 8f));
            Physics.SyncTransforms();
            Step(held);
            Assert.AreEqual(0f, GetGiven(mover).x, 0.001f, "setup");
            UnityEngine.Object.DestroyImmediate(wall.gameObject);
            Physics.SyncTransforms();

            for (int i = 1; i <= 10; i++)
            {
                Step();
                Assert.AreEqual(ticksBefore > 10 ? 6f : Mathf.Min(6f, i * Grip), GetGiven(mover).x, 0.001f, $"tick {i}");
            }
        }

        /// <summary>Another one comes down right ahead of a passenger. That holds the passenger back for no longer than it is in the way.</summary>
        [Test]
        public void ComesDownAheadOfAPassenger_HoldsItBackOnlyWhileItTouches([Values(0f, 0.2f)] float gap, [Values(0f, 0.1f)] float aside)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(60f, 0.5f, 4f));
            CharacterMover passenger = CreateMover(Vector3.up * 0.005f);
            move = () => train.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            Physics.SyncTransforms();
            Step(20);
            float place = passenger.Position.x - 6f * Time;
            CreateMover(new(passenger.Position.x + 0.81f + 6f * deltaTime + gap, 0.03f, aside));
            Physics.SyncTransforms();
            Step(30);
            Assert.AreEqual(gap > 0f ? 0f : -6f * deltaTime, passenger.Position.x - 6f * Time - place, 0.03f);
        }

        /// <summary>A part of a deck is switched off while another part bears the character just as well: a blow then is no landing.</summary>
        [Test]
        public void PartThatIsSwitchedOff_WhereAnotherOneLies_IsNoLanding([Values(0f, 6f)] float speed, [Values(0f, 13f)] float blow)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 1f, 10f));
            var first = deck.GetComponent<BoxCollider>();
            BoxCollider second = deck.gameObject.AddComponent<BoxCollider>();
            (second.size, second.center) = (first.size, first.center);
            move = () => deck.MoveTo(Vector3.right * (speed * Time), Quaternion.identity);
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Physics.SyncTransforms();
            Step(15);
            float place = mover.Position.x - speed * Time;
            Collider under = mover.Support;
            under.enabled = false;
            mover.AddImpulse(Vector3.down * blow);
            Step();
            Assert.AreSame(under == first ? second : first, mover.Support);
            Assert.IsFalse(mover.LastResult.Landed);
            Assert.AreEqual(place, mover.Position.x - speed * Time, 0.001f);
        }

        /// <summary>Decks that roll, pitch and go up and down below who is pushed down again and again: whoever stood has not landed.</summary>
        [Test]
        public void BlowsDown_OnDecksThatRoll_AreNoLandings([Values(1f / 30f, 0.02f)] float tickLength, [Values(1f, 6f)] float haste)
        {
            const int Count = 40;
            deltaTime = tickLength;
            Func<float, float, float> random = GetRandom(7);
            var decks = new MovingPlatform[Count];
            var movers = new CharacterMover[Count];
            var pace = new Vector3[Count];
            var stood = new bool[Count];

            for (int i = 0; i < Count; i++)
            {
                decks[i] = CreatePlatform(Vector3.right * (40f * i), new(20f, 0.5f, 20f));
                movers[i] = CreateMover(new(40f * i + random(-3f, 3f), 0.01f, random(-3f, 3f)));
                pace[i] = haste * new Vector3(random(0.3f, 1f), random(0f, 1f), random(0.3f, 1f));
            }

            move = () =>
            {
                for (int i = 0; i < Count; i++)
                {
                    Quaternion lean = Quaternion.Euler(15f * Mathf.Sin(pace[i].x * Time), 0f, 15f * Mathf.Sin(pace[i].z * Time));
                    decks[i].MoveTo(new(40f * i, pace[i].y * Mathf.Sin(2f * Time) / haste, 0f), lean);
                }
            };
            Physics.SyncTransforms();
            Step(10);
            int ticks = 0;

            for (int j = 0; j < 150; j++)
            {
                for (int i = 0; i < Count; i++)
                {
                    stood[i] = movers[i].IsGrounded;
                    movers[i].AddImpulse(Vector3.down * (j % 3 == 0 ? 13f : 0f));
                }

                Step();

                for (int i = 0; i < Count; i++)
                {
                    ticks += stood[i] ? 1 : 0;
                    Assert.IsFalse(stood[i] && movers[i].LastResult.Landed, $"{i} in tick {j}: {movers[i].LastResult.LandingSpeed}");
                }
            }

            Assert.Greater(ticks, 145 * Count, "setup");
        }

        /// <summary>The list of worlds has room for all of them before they tick.</summary>
        [Test]
        public void WorldsThatJoin_MakeNoGarbageInTheTick()
        {
            var scenes = new List<Scene>();

            try
            {
                using ProfilerRecorder recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC.Alloc", 8192,
                    ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
                int counted = 0;

                for (int i = 0; i < 20; i++)
                {
                    Scene scene = SceneManager.CreateScene($"World {i} {Guid.NewGuid()}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
                    scenes.Add(scene);
                    GameObject go = Create("Mover", Vector3.zero);
                    SceneManager.MoveGameObjectToScene(go, scene);
                    go.AddComponent<CharacterMover>();
                    go.SetActive(true);

                    int before = recorder.Count;
                    MovementRunner.Step(scenes[0].GetPhysicsScene(), deltaTime);
                    counted += i == 0 ? 0 : recorder.Count - before;
                }

                int control = recorder.Count;
                GC.KeepAlive(new byte[128]);
                Assert.Greater(recorder.Count, control, "setup: nothing is counted");
                Assert.AreEqual(0, counted);
            }
            finally
            {
                created.ForEach(UnityEngine.Object.DestroyImmediate);
                created.Clear();
                scenes.ForEach(scene => SceneManager.UnloadSceneAsync(scene));
            }
        }

        /// <summary>It is put somewhere and moved from there before the next tick. What it does after that is not what threw anybody.</summary>
        [Test, Pairwise]
        public void TeleportedAndMovedAtOnce_GivesNoSpeed([Values(-0.008f, 0f, 0.008f)] float rise, [Values(0f, 0.05f)] float aside, [Values(0f, 13f)] float blow,
            [Values("stands", "jumps")] string who)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Step(5);

            Vector3 at = Vector3.right * 0.3f;
            deck.Teleport(at, Quaternion.identity);
            deck.MoveTo(at + new Vector3(aside, rise, 0f), Quaternion.identity);
            mover.AddImpulse(Vector3.down * blow);

            if (who == "jumps")
            {
                mover.Jump();
            }

            Step();
            Assert.AreEqual(0f, GetGiven(mover).magnitude, 0.001f, "in that tick");
            deck.MoveTo(at + new Vector3(aside, rise, 0f) * 2f, Quaternion.identity);
            Step();

            if (mover.IsGrounded && who == "stands")
            {
                Assert.AreEqual(aside / 0.02f, GetGiven(mover).x, 0.001f, "in the next one");
            }
        }

        private static void TakeAway(MovingPlatform deck, CharacterMover mover, string way)
        {
            switch (way)
            {
                case "destroyed": UnityEngine.Object.DestroyImmediate(deck.gameObject); break;
                case "disabled": deck.gameObject.SetActive(false); break;
                case "ignored": Physics.IgnoreCollision(mover.GetComponent<Collider>(), ColliderOf(deck)); break;
                case "teleported": deck.Teleport(Vector3.forward * 50f, Quaternion.identity); break;
            }
        }

        /// <summary>
        /// It stands on one of them, whether another one lies in the same place or not. When that other one goes, nothing happens. When its own
        /// goes, the other one is ground like any that differs.
        /// </summary>
        [Test, Pairwise]
        public void OneOfTwinsGoes([Values("destroyed", "disabled", "ignored", "teleported")] string way, [Values] bool isOwn, [Values(0f, 13f)] float blow, [Values(0f, 6f)] float speed,
            [Values(-6f, 0f, 6f)] float next, [Values(0f, 15f)] float turn)
        {
            Vector3? first = null;

            foreach (float width in new[] { 10f, 11f })
            {
                MovingPlatform[] decks = { CreatePlatform(Vector3.zero, new(200f, 0.3f, 10f)), CreatePlatform(Vector3.zero, new(200f, 0.3f, width)) };
                CharacterMover mover = CreateMover(new(0f, 0.005f, 1f));
                Vector3 at = Vector3.zero;

                for (int i = 0; i < 40; i++)
                {
                    at += Vector3.right * (speed * 0.02f);
                    decks[0].MoveTo(at, Quaternion.identity);
                    decks[1].MoveTo(at, Quaternion.identity);
                    Step();
                }

                int own = Array.FindIndex(decks, deck => ColliderOf(deck) == mover.Support);
                MovingPlatform left = decks[isOwn ? 1 - own : own];
                TakeAway(decks[isOwn ? own : 1 - own], mover, way);
                Vector3 place = mover.Position - at;
                at += Vector3.right * (next * 0.02f);
                left.MoveTo(at, Quaternion.Euler(0f, turn, 0f));
                mover.AddImpulse(Vector3.down * blow);
                Step();
                Assert.AreSame(ColliderOf(left), mover.Support);
                Assert.AreEqual(isOwn && blow > 0f, mover.LastResult.Landed, "landed");

                if (!isOwn)
                {
                    TestAssert.AreEqual(at + (Quaternion.Euler(0f, turn, 0f) * place), mover.Position, "place", 0.001f);
                }

                first ??= mover.Position;
                TestAssert.AreEqual(first.Value, mover.Position, $"width {width}", 1e-4f);
                DestroyScene();
            }
        }

        /// <summary>What comes to the height of both as they go has not borne it.</summary>
        [Test]
        public void BothTwinsGo_ALiftComesUp_IsALanding([Values("destroyed", "disabled", "ignored", "teleported")] string way, [Values("destroyed", "disabled", "ignored", "teleported")] string other)
        {
            Vector3 size = new(30f, 0.3f, 10f);
            MovingPlatform a = CreatePlatform(Vector3.zero, size);
            MovingPlatform b = CreatePlatform(Vector3.zero, size);
            MovingPlatform lift = CreatePlatform(Vector3.down * 0.04f, new(4f, 0.4f, 4f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Step(5);
            TakeAway(a, mover, way);
            TakeAway(b, mover, other);
            lift.MoveTo(Vector3.zero, Quaternion.identity);
            mover.AddImpulse(Vector3.down * 13f);
            Step();
            Assert.AreSame(ColliderOf(lift), mover.Support, "setup");
            Assert.IsTrue(mover.LastResult.Landed);
            Assert.AreEqual(15f, mover.LastResult.LandingSpeed, 0.6f);
        }

        /// <summary>
        /// Several platforms have their place where these two have theirs, as those of a level that were all made in one spot. Only what is below
        /// the character counts.
        /// </summary>
        [Test]
        public void OthersWithTheSamePlace_ButNothingBelow_TakeNobodyAlong([Values(0f, 0.004f)] float lower, [Values] bool isFirst)
        {
            Vector3 size = new(30f, 0.3f, 10f);
            MovingPlatform far = isFirst ? CreatePlatform(Vector3.zero, size) : null;
            MovingPlatform[] decks = { CreatePlatform(Vector3.zero, size), CreatePlatform(Vector3.zero, size) };
            far = isFirst ? far : CreatePlatform(Vector3.zero, size);
            far.GetComponent<BoxCollider>().center += lower > 0f ? Vector3.down * lower : Vector3.right * 40f;
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Physics.SyncTransforms();
            Step(5);
            Array.ForEach(decks, deck => deck.MoveTo(Vector3.right * 0.12f, Quaternion.identity));
            far.MoveTo(Vector3.left * 0.12f, Quaternion.identity);
            Step();
            Assert.AreEqual(0.12f, mover.Position.x, 0.001f);
            Assert.Contains(mover.Support, decks.Select(ColliderOf).ToArray());
        }

        /// <summary>The state is put back after both have gone, and nobody can say any more what it stood on.</summary>
        [Test]
        public void BothTwinsGo_TheStateIsPutBack_IsTheSame()
        {
            string first = null;

            foreach (bool isPutBack in new[] { false, true })
            {
                Vector3 size = new(30f, 0.3f, 10f);
                MovingPlatform a = CreatePlatform(Vector3.zero, size);
                MovingPlatform b = CreatePlatform(Vector3.zero, size);
                MovingPlatform lift = CreatePlatform(Vector3.down * 0.004f, new(12f, 0.5f, 8f));
                CharacterMover mover = CreateMover(Vector3.up * 0.005f);
                Step(10);
                UnityEngine.Object.DestroyImmediate(a.gameObject);
                UnityEngine.Object.DestroyImmediate(b.gameObject);
                mover.AddImpulse(Vector3.down * 13f);
                lift.MoveTo(Vector3.right * 0.12f, Quaternion.identity);

                if (isPutBack)
                {
                    mover.RestoreState(mover.CaptureState());
                }

                Step();
                string result = $"{mover.Position:R} {GetGiven(mover):R} {mover.LastResult.Landed} {mover.LastResult.LandingSpeed:R}";
                first ??= result;
                Assert.AreEqual(first, result);
                Assert.IsTrue(mover.LastResult.Landed);
                DestroyScene();
            }
        }

        /// <summary>What was only put where its own is has not borne it, also when it lay there before.</summary>
        [Test]
        public void PutWhereItStands_AndMovedAway_LeavesItWithItsOwn([Values(1, 2)] int count, [Values] bool isOneOfThem)
        {
            Vector3 size = new(30f, 0.3f, 10f);
            MovingPlatform[] decks = Enumerable.Range(0, count).Select(_ => CreatePlatform(Vector3.zero, size)).ToArray();
            MovingPlatform other = CreatePlatform(Vector3.back * 50f, size);
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Step(5);
            MovingPlatform own = decks.First(deck => ColliderOf(deck) == mover.Support);
            other = isOneOfThem && count > 1 ? decks.First(deck => deck != own) : other;
            other.Teleport(Vector3.zero, Quaternion.identity);
            other.MoveTo(Vector3.left * 0.12f, Quaternion.identity);
            own.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            Step();
            Assert.AreSame(ColliderOf(own), mover.Support);
            Assert.AreEqual(0.12f, mover.Position.x, 0.001f);
        }

        /// <summary>The part that it stood on does not hold it any more, but the platform is still the one that was put elsewhere.</summary>
        [Test]
        public void TeleportedWithoutThePartBelow_GivesNoSpeed([Values("disabled", "inactive", "trigger", "ignored")] string way)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 10f));
            Collider part = AddPart(deck);
            deck.GetComponent<BoxCollider>().enabled = false;
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Physics.SyncTransforms();
            Step(5);
            Assert.AreSame(part, mover.Support, "setup");
            deck.GetComponent<BoxCollider>().enabled = true;
            SwitchOff(part, way, mover);
            deck.Teleport(Vector3.right * 0.3f, Quaternion.identity);
            deck.MoveTo(Vector3.right * 0.42f, Quaternion.identity);
            Step();
            Assert.AreSame(ColliderOf(deck), mover.Support);
            Assert.AreEqual(0f, GetGiven(mover).magnitude, 0.001f);
        }

        private static Collider AddPart(MovingPlatform deck)
        {
            GameObject part = new("Part");
            part.transform.SetParent(deck.transform, false);
            BoxCollider box = part.AddComponent<BoxCollider>();
            BoxCollider own = deck.GetComponent<BoxCollider>();
            (box.size, box.center) = (own.size, own.center);
            return box;
        }

        private static void SwitchOff(Collider part, string way, CharacterMover mover)
        {
            switch (way)
            {
                case "disabled": part.enabled = false; break;
                case "inactive": part.gameObject.SetActive(false); break;
                case "trigger": part.isTrigger = true; break;
                case "ignored": Physics.IgnoreCollision(mover.GetComponent<Collider>(), part); break;
            }
        }

        /// <summary>Another part of the same platform lies there as well. That takes it along at once, wherever the platform goes from now on.</summary>
        [Test]
        public void PartBelowIsGone_AnotherOneOfThePlatformBearsIt([Values("disabled", "inactive", "trigger", "ignored")] string way, [Values(0f, 13f)] float blow, [Values] bool isReplayed)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 10f));
            Collider part = AddPart(deck);
            deck.GetComponent<BoxCollider>().enabled = false;
            CharacterMover mover = CreateMover(new(0f, 0.005f, 1f));
            Physics.SyncTransforms();
            Step(5);
            Assert.AreSame(part, mover.Support, "setup");
            deck.GetComponent<BoxCollider>().enabled = true;
            SwitchOff(part, way, mover);
            Vector3 place = mover.Position;
            (Vector3 to, Quaternion turn) = (new Vector3(-0.12f, 0.02f, 0f), Quaternion.Euler(0f, 15f, 0f));
            deck.MoveTo(to, turn);
            mover.AddImpulse(Vector3.down * blow);

            if (isReplayed)
            {
                deck.RestoreState(deck.CaptureState());
                mover.RestoreState(mover.CaptureState(), mover.Support);
            }

            Step();
            Assert.AreSame(ColliderOf(deck), mover.Support);
            Assert.IsFalse(mover.LastResult.Landed);
            TestAssert.AreEqual(to + (turn * place), mover.Position, "place", 0.001f);
        }

        /// <summary>Whoever puts the state back does not say what it stood on, as that is gone. What lies a little lower has not borne it.</summary>
        [Test]
        public void ItsPlatformGoes_TheStateIsPutBack_IsTheSame([Values] bool isHandedIn)
        {
            Vector3? first = null;

            foreach (bool isPutBack in new[] { false, true })
            {
                MovingPlatform deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 10f));
                MovingPlatform lift = CreatePlatform(Vector3.down * 0.004f, new(12f, 0.3f, 8f));
                CharacterMover mover = CreateMover(Vector3.up * 0.005f);
                Step(10);
                Assert.AreSame(ColliderOf(deck), mover.Support, "setup");
                UnityEngine.Object.DestroyImmediate(deck.gameObject);
                lift.MoveTo(new(0.12f, -0.004f, 0f), Quaternion.identity);

                if (isPutBack)
                {
                    mover.RestoreState(mover.CaptureState(), isHandedIn ? mover.Support : null);
                }

                Step();
                first ??= mover.Position;
                Assert.IsTrue(first.Value.Equals(mover.Position), $"{first.Value:R} and {mover.Position:R}");
                Assert.AreEqual(0.016f, mover.Position.x, 0.002f);
                DestroyScene();
            }
        }

        /// <summary>The same rotation told with the other sign is the same way round.</summary>
        [Test]
        public void HalfATurn_GoesTheSameWay_HoweverItIsTold([Values(0f, 30f)] float lean)
        {
            float? first = null;

            foreach (float sign in new[] { 1f, -1f })
            {
                MovingPlatform deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 30f));
                deck.transform.rotation = Quaternion.Euler(0f, lean, 0f);
                CharacterMover mover = CreateMover(new(1f, 0.005f, 0f));
                Step(5);
                Quaternion to = new Quaternion(0f, 1f, 0f, 0f) * Quaternion.Euler(0f, lean, 0f);
                deck.MoveTo(Vector3.zero, new Quaternion(sign * to.x, sign * to.y, sign * to.z, sign * to.w));
                Step();
                first ??= mover.PlatformTurnSpeed;
                Assert.AreEqual(9000f, Mathf.Abs(mover.PlatformTurnSpeed), 1f, "setup");
                Assert.AreEqual(first.Value, mover.PlatformTurnSpeed, 1f);
                DestroyScene();
            }
        }

        /// <summary>Two that are built differently are never told apart by which was there first.</summary>
        [Test]
        public void DecksInOnePlace_WithOtherCenters_AreToldApart()
        {
            (float offset, float moved) Sample(bool reverse)
            {
                var deck = new MovingPlatform[2];
                foreach (int i in reverse ? new[] { 1, 0 } : new[] { 0, 1 })
                {
                    deck[i] = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
                    deck[i].GetComponent<BoxCollider>().center += Vector3.forward * (i == 0 ? -2f : 2f);
                }

                CharacterMover mover = CreateMover(Vector3.up * 0.03f);
                Physics.SyncTransforms();
                Step(8);
                var support = (BoxCollider)mover.Support;
                Assert.IsTrue(support == ColliderOf(deck[0]) || support == ColliderOf(deck[1]));
                float offset = support.center.z;
                deck[0].MoveTo(Vector3.left * 0.12f, Quaternion.identity);
                deck[1].MoveTo(Vector3.right * 0.12f, Quaternion.identity);
                float before = mover.Position.x;
                Step();
                float moved = mover.Position.x - before;
                DestroyScene();
                return (offset, moved);
            }

            Assert.AreEqual(Sample(false), Sample(true));
        }

        /// <summary>It goes the same way, but it is not what bore the character.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DeckOnTheSameMount_IsNewGround(bool bind)
        {
            var mount = CreatePlatform(Vector3.down * 2f, new(30f, 0.3f, 12f));
            var original = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            var replacement = CreatePlatform(Vector3.zero, new(32f, 0.3f, 12f));
            original.transform.SetParent(mount.transform, true);
            replacement.transform.SetParent(mount.transform, true);
            Collider oldPart = ColliderOf(original);
            Collider newPart = ColliderOf(replacement);
            newPart.enabled = false;
            CharacterMover mover = CreateMover(Vector3.up * 0.03f);
            Physics.SyncTransforms();
            Step(8);
            Assert.AreSame(oldPart, mover.Support);

            oldPart.enabled = false;
            newPart.enabled = true;
            Physics.SyncTransforms();
            mount.MoveTo(new Vector3(0.12f, -2f, 0f), Quaternion.identity);
            mover.AddImpulse(Vector3.down * 13f);
            if (bind)
            {
                mover.RestoreState(mover.CaptureState(), oldPart);
            }

            float before = mover.Position.x;
            Step();
            float dx = mover.Position.x - before;
            Assert.AreSame(newPart, mover.Support);
            // As fast as the ground takes it along within one tick.
            Assert.That(dx, Is.EqualTo(0.016f).Within(0.001f));
            Assert.IsTrue(mover.LastResult.Landed);
        }

        /// <summary>It is as solid as before, only not here any more.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void PartThatIsMovedAway_TakesNobodyAlong(bool replacePart)
        {
            var deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            var original = deck.GetComponent<BoxCollider>();
            var alternative = AddPart(deck);
            alternative.enabled = false;
            CharacterMover mover = CreateMover(Vector3.up * 0.03f);
            Step(8);
            Assert.AreSame(original, mover.Support);
            original.center += Vector3.forward * 40f;
            alternative.enabled = replacePart;
            Physics.SyncTransforms();
            deck.MoveTo(Vector3.right * 0.12f, Quaternion.identity);

            float before = mover.Position.x;
            Step();
            float dx = mover.Position.x - before;
            Assert.That(dx, Is.EqualTo(replacePart ? 0.12f : 0f).Within(0.001f));
            Assert.AreEqual(replacePart, mover.IsGrounded);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MountThatIsTeleported_LeavesWhoStandsOnADeckOfIt(bool moveAfterTeleport)
        {
            var mount = CreatePlatform(Vector3.down * 2f, new(30f, 0.3f, 12f));
            var deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            deck.transform.SetParent(mount.transform, true);
            Physics.SyncTransforms();
            CharacterMover mover = CreateMover(Vector3.up * 0.03f);
            Step(8);
            Assert.AreSame(ColliderOf(deck), mover.Support);
            Vector3 at = new(0.3f, -2f, 0f);
            mount.Teleport(at, Quaternion.identity);
            if (moveAfterTeleport)
            {
                mount.MoveTo(at + Vector3.right * 0.12f, Quaternion.identity);
            }

            float before = mover.Position.x;
            Step();
            float dx = mover.Position.x - before;
            Assert.That(dx, Is.EqualTo(0f).Within(0.001f));
            Assert.That(GetGiven(mover).x, Is.EqualTo(0f).Within(0.001f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PartThatIsDestroyed_OnAPlatformThatIsTeleported_GivesNoSpeed(bool destroy)
        {
            var deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            var original = AddPart(deck);
            var alternative = ColliderOf(deck);
            alternative.enabled = false;
            CharacterMover mover = CreateMover(Vector3.up * 0.03f);
            Physics.SyncTransforms();
            Step(8);
            Assert.AreSame(original, mover.Support);
            alternative.enabled = true;
            if (destroy)
            {
                UnityEngine.Object.DestroyImmediate(original.gameObject);
            }
            else
            {
                original.enabled = false;
            }

            deck.Teleport(Vector3.right * 0.3f, Quaternion.identity);
            deck.MoveTo(Vector3.right * 0.42f, Quaternion.identity);
            mover.AddImpulse(Vector3.down * 13f);
            Step();
            Assert.AreSame(alternative, mover.Support);
            Assert.That(GetGiven(mover).x, Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void LandsOnTheSameDeck_WhenPlayedAgain_WhateverMovedSince()
        {
            MovingPlatform a = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            MovingPlatform b = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            CharacterMover mover = CreateMover(Vector3.up * 0.3f);
            mover.Gravity = Vector3.zero;
            Step(2);
            mover.AddImpulse(Vector3.down * 15f);
            Assert.IsNull(mover.Support);
            var sa = a.CaptureState();
            var sb = b.CaptureState();
            var sm = mover.CaptureState();

            Step();
            Collider first = mover.Support;
            Assert.IsTrue(first == ColliderOf(a) || first == ColliderOf(b));
            var firstResult = (mover.Position, mover.LastResult.Landed, mover.LastResult.LandingSpeed);
            var firstOwner = first == ColliderOf(a) ? a : b;
            firstOwner.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            float x = mover.Position.x;
            Step();
            float firstDx = mover.Position.x - x;

            a.RestoreState(sa);
            b.RestoreState(sb);
            mover.RestoreState(sm, null);
            Step();
            var restoredResult = (mover.Position, mover.LastResult.Landed, mover.LastResult.LandingSpeed);
            bool sameOwner = first == mover.Support;
            firstOwner.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            x = mover.Position.x;
            Step();
            float restoredDx = mover.Position.x - x;
            Assert.AreEqual(firstResult, restoredResult, "same tick result");
            Assert.IsTrue(sameOwner, "same support after replay in the same physics scene");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PartThatIsExchanged_IsTheSameGround(bool destroy)
        {
            var deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 10f));
            var original = AddPart(deck);
            var replacement = ColliderOf(deck);
            replacement.enabled = false;
            var mover = CreateMover(Vector3.up * 0.03f);
            Step(10);
            Assert.AreSame(original, mover.Support);
            replacement.enabled = true;
            LetThrough(original, mover, destroy ? "destroyed" : "disabled");
            mover.AddImpulse(Vector3.down * 13f);
            deck.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            Step();
            Assert.AreSame(replacement, mover.Support);
            Assert.IsFalse(mover.LastResult.Landed);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PartThatGoesToAnotherPlatform_DoesNotTakeTheCharacterAlong(bool siblingRemains)
        {
            var a = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            var oldPart = AddPart(a);
            var sibling = ColliderOf(a);
            sibling.enabled = false;
            var b = CreatePlatform(Vector3.zero, new(32f, 0.3f, 12f));
            ColliderOf(b).enabled = false;
            var mover = CreateMover(Vector3.up * 0.03f);
            Physics.SyncTransforms();
            Step(8);
            Assert.AreSame(oldPart, mover.Support);

            sibling.enabled = siblingRemains;
            oldPart.transform.SetParent(b.transform, true);
            Physics.SyncTransforms();
            a.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            b.MoveTo(Vector3.left * 0.12f, Quaternion.identity);
            mover.AddImpulse(Vector3.down * 13f);
            Step();

            Assert.That(mover.Position.x, Is.EqualTo(siblingRemains ? 0.12f : -0.016f).Within(0.001f));
            Assert.AreEqual(!siblingRemains, mover.LastResult.Landed);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DeckOnTheSameMount_IsLikeOneByItself(bool mounted)
        {
            var mount = CreatePlatform(Vector3.down * 2f, new(30f, 0.3f, 12f));
            var a = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            var b = CreatePlatform(Vector3.zero, new(32f, 0.3f, 12f));
            if (mounted)
            {
                a.transform.SetParent(mount.transform, true);
                b.transform.SetParent(mount.transform, true);
            }

            ColliderOf(b).enabled = false;
            var mover = CreateMover(Vector3.up * 0.03f);
            Physics.SyncTransforms();
            Step(8);
            Assert.AreSame(ColliderOf(a), mover.Support);
            ColliderOf(a).enabled = false;
            ColliderOf(b).enabled = true;
            Physics.SyncTransforms();

            if (mounted)
            {
                mount.MoveTo(new(0.12f, -2f, 0f), Quaternion.identity);
            }
            else
            {
                b.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            }

            mover.AddImpulse(Vector3.down * 13f);
            Step();
            Assert.AreSame(ColliderOf(b), mover.Support);
            Assert.That(mover.Position.x, Is.EqualTo(0.016f).Within(0.001f));
            Assert.IsTrue(mover.LastResult.Landed);
            Assert.That(mover.LastResult.LandingSpeed, Is.EqualTo(13.2f).Within(0.01f));
        }

        [TestCase(0f)]
        [TestCase(0.003f)]
        [TestCase(-0.004f)]
        public void PartAtAnotherHeight_IsNewGround(float offset)
        {
            var deck = CreatePlatform(Vector3.zero, new(30f, 0.3f, 12f));
            var oldPart = ColliderOf(deck);
            var sibling = (BoxCollider)AddPart(deck);
            sibling.center += Vector3.up * offset;
            sibling.enabled = false;
            var mover = CreateMover(Vector3.up * 0.03f);
            Physics.SyncTransforms();
            Step(8);
            Assert.AreSame(oldPart, mover.Support);
            oldPart.enabled = false;
            sibling.enabled = true;
            Physics.SyncTransforms();
            deck.MoveTo(Vector3.right * 0.12f, Quaternion.identity);
            mover.AddImpulse(Vector3.down * 13f);
            Step();

            Assert.AreSame(sibling, mover.Support);
            Assert.That(mover.Position.x, Is.EqualTo(offset == 0f ? 0.12f : 0.016f).Within(0.001f));
            Assert.AreEqual(offset != 0f, mover.LastResult.Landed);
        }

        /// <summary>Two ticks that are taken back afterwards, with everything on its way and the ground gone for one of them.</summary>
        private void GoAstray(MovingPlatform[] decks, CharacterMover mover, int t)
        {
            Collider ground = mover.Support;
            bool isLeft = t % 2 == 1 && ground != null && ground.enabled;

            foreach (bool isFirst in new[] { true, false })
            {
                foreach (MovingPlatform deck in decks)
                {
                    if (deck != null && deck.gameObject.activeInHierarchy)
                    {
                        deck.MoveTo(deck.transform.localPosition + new Vector3(0.05f * (t % 3), 0.02f * (t % 2), 0.03f), Quaternion.Euler(0f, t % 5, 0f) * deck.transform.localRotation);
                    }
                }

                if (isLeft)
                {
                    ground.enabled = !isFirst;
                }

                mover.AddImpulse(Vector3.down * (t % 4));
                Step();
            }
        }

        private static bool IsAt(Transform transform, Pose place)
        {
            return transform.localPosition.Equals(place.position) && transform.localRotation.Equals(place.rotation);
        }

        /// <summary>Another one in its place that has seen nothing yet.</summary>
        private CharacterMover MakeAnew(CharacterMover mover, MovingPlatform[] decks)
        {
            Collider[] ignored = decks.Where(deck => deck != null).SelectMany(deck => deck.GetComponentsInChildren<Collider>(true))
                .Where(part => Physics.GetIgnoreCollision(mover.GetComponent<Collider>(), part)).ToArray();
            created.Remove(mover.gameObject);
            UnityEngine.Object.DestroyImmediate(mover.gameObject);
            CharacterMover another = CreateMover(Vector3.up * 50f);

            foreach (Collider part in ignored)
            {
                Physics.IgnoreCollision(another.GetComponent<Collider>(), part);
            }

            return another;
        }

        /// <summary>
        /// Up to four that lie in one place, with one or two parts, a fifth beside and a lift below. In every tick each does anything: stays,
        /// goes off, comes back, is put somewhere, goes for good. It must not matter whether the state was saved and put back.
        /// </summary>
        [Test]
        public void PlatformsInOnePlace_AtRandom_AreTheSameWhenPlayedAgain([Values(4, 55, 60, 63)] int seed, [Values] bool turns)
        {
            const int Count = 6;
            const int Ticks = 30;
            int changed = 0;
            int gone = 0;

            for (int scene = 0; scene < 60; scene++)
            {
                List<(string What, Vector3[] Where)> first = null;

                foreach (int run in new[] { 0, 1, 2, 3 })
                {
                    Func<float, float, float> random = GetRandom(seed * 1000 + scene);
                    int start = (int)random(1f, 4.999f);
                    float leaving = random(0f, 0.08f);
                    var decks = new MovingPlatform[Count];
                    var parts = new Collider[Count];
                    bool[] isDouble = Enumerable.Range(0, Count).Select(_ => random(0f, 1f) < 0.3f).ToArray();
                    MovingPlatform mount = CreatePlatform(Vector3.zero, Vector3.one);
                    mount.GetComponent<BoxCollider>().enabled = false;

                    for (int i = 0; i < Count; i++)
                    {
                        decks[i] = CreatePlatform(i < start ? Vector3.zero : new(100f * i, 0f, 0f), new(30f, 0.3f, 30f));

                        // Some are built otherwise, and some go along with one below them.
                        if (scene % 3 == 1)
                        {
                            decks[i].GetComponent<BoxCollider>().center += Vector3.forward * (i % 3);
                        }

                        if (scene % 4 == 3 && i % 2 == 1)
                        {
                            decks[i].transform.SetParent(mount.transform, true);
                        }

                        if (isDouble[i])
                        {
                            parts[i] = AddPart(decks[i]);
                        }
                    }

                    CharacterMover mover = CreateMover(Vector3.up * 0.005f);
                    Physics.SyncTransforms();
                    var log = new List<(string What, Vector3[] Where)>();
                    Vector3[] at = decks.Select(deck => deck.transform.position).ToArray();
                    Quaternion[] turned = decks.Select(_ => Quaternion.identity).ToArray();

                    for (int t = 0; t < Ticks; t++)
                    {
                        // Most go together, so that they are in one place for long.
                        Vector3 way = random(0f, 1f) < 0.5f ? Vector3.zero : new(random(-0.12f, 0.12f), random(-1f, 1f) < 0f ? 0f : random(-0.05f, 0.05f), 0f);
                        Quaternion turn = random(0f, 1f) < 0.7f || !turns ? Quaternion.identity : Quaternion.Euler(random(-1f, 1f), random(-6f, 6f), random(-1f, 1f));
                        int met = (int)random(0f, Count - 0.001f);
                        (Vector3 meeting, Quaternion turnedThere) = (at[met], turned[met]);

                        if (scene % 4 == 3 && random(0f, 1f) < 0.3f)
                        {
                            mount.MoveTo(new(random(-0.12f, 0.12f), 0f, random(-0.12f, 0.12f)), Quaternion.identity);
                        }

                        for (int i = 0; i < Count; i++)
                        {
                            float what = random(0f, 1f);
                            float how = random(0f, 1f);
                            Vector3 aside = new(random(-0.12f, 0.12f), 0f, random(-0.12f, 0.12f));
                            bool isNear = random(0f, 1f) < 0.5f;

                            if (decks[i] == null)
                            {
                                continue;
                            }

                            bool isMoved = what < 0.7f || (what > 0.82f && how < 0.5f);

                            if (what > 0.78f && what < 0.82f)
                            {
                                // Comes to where another one goes.
                                (at[i], turned[i]) = (meeting + way, turn * turnedThere);
                                decks[i].MoveTo(at[i], turned[i]);
                                continue;
                            }

                            if (what > 0.82f && what < 0.87f)
                            {
                                (at[i], turned[i]) = isNear ? (meeting, turnedThere) : (at[i], turned[i]);
                                decks[i].Teleport(at[i], turned[i]);
                            }
                            else if (what > 1f - leaving)
                            {
                                gone++;

                                if (how < 0.25f)
                                {
                                    created.Remove(decks[i].gameObject);
                                    UnityEngine.Object.DestroyImmediate(decks[i].gameObject);
                                    decks[i] = null;
                                    continue;
                                }

                                if (how < 0.35f && parts[i] != null)
                                {
                                    UnityEngine.Object.DestroyImmediate(parts[i].gameObject);
                                }
                                else if (how < 0.4f && parts[i] != null)
                                {
                                    parts[i].enabled = !parts[i].enabled;
                                }
                                else if (how < 0.5f)
                                {
                                    decks[i].gameObject.SetActive(!decks[i].gameObject.activeSelf);
                                }
                                else if (how < 0.75f)
                                {
                                    Collider own = ColliderOf(decks[i]);
                                    Physics.IgnoreCollision(mover.GetComponent<Collider>(), own, !Physics.GetIgnoreCollision(mover.GetComponent<Collider>(), own));
                                }
                                else
                                {
                                    Collider own = ColliderOf(decks[i]);
                                    own.enabled = !own.enabled;
                                }
                            }

                            if (isMoved)
                            {
                                at[i] += how < 0.95f ? way : aside;
                                turned[i] = how < 0.95f ? turn * turned[i] : turned[i];
                                decks[i].MoveTo(at[i], turned[i]);
                            }
                        }

                        // All of them are built a little differently from now on.
                        if (random(0f, 1f) < 0.03f)
                        {
                            foreach (MovingPlatform deck in decks)
                            {
                                if (deck != null)
                                {
                                    deck.GetComponent<BoxCollider>().center += Vector3.forward * 0.01f;
                                }
                            }
                        }

                        float act = random(0f, 1f);

                        if (act < 0.15f)
                        {
                            mover.AddImpulse(Vector3.down * 13f);
                        }
                        else if (act < 0.2f)
                        {
                            mover.Jump();
                        }
                        else if (act < 0.3f)
                        {
                            mover.MoveInput = Vector3.right * random(-1f, 1f);
                        }

                        if (run > 0)
                        {
                            MovingPlatform[] all = decks.Prepend(mount).ToArray();
                            CharacterState state = mover.CaptureState();
                            (Collider support, MovingPlatform platform) = (mover.Support, mover.SupportPlatform);
                            PlatformState[] states = all.Select(deck => deck == null ? default : deck.CaptureState()).ToArray();
                            Pose[] places = all.Select(deck => deck == null ? default : new Pose(deck.transform.localPosition, deck.transform.localRotation)).ToArray();

                            if (run == 2)
                            {
                                // What comes of it is dropped again, and must leave nothing behind.
                                GoAstray(all, mover, t);
                            }
                            else if (run == 3)
                            {
                                mover = MakeAnew(mover, all);
                            }

                            for (int i = 0; i < all.Length; i++)
                            {
                                if (all[i] != null && all[i].gameObject.activeInHierarchy)
                                {
                                    all[i].RestoreState(states[i]);
                                }
                                else if (all[i] != null && !IsAt(all[i].transform, places[i]))
                                {
                                    // Who is switched off is wherever the game leaves it. Unity rounds a turn again whenever it is written.
                                    all[i].transform.SetLocalPositionAndRotation(places[i].position, places[i].rotation);
                                }
                            }

                            mover.RestoreState(state, support, platform);
                        }

                        Step();
                        SimulationState now = mover.CaptureState().Simulation;
                        int on = Array.FindIndex(decks, deck => deck != null && mover.Support != null && mover.Support.transform.IsChildOf(deck.transform));
                        changed += t > 0 && !log[^1].What.EndsWith($"on {on}") ? 1 : 0;
                        log.Add(($"{mover.IsGrounded} {mover.LastResult.Landed} " + $"on {on}",
                            new[] { mover.Position, mover.Velocity, now.GivenVelocity, now.GroundVelocity, Vector3.up * mover.LastResult.LandingSpeed }));
                    }

                    first ??= log;

                    for (int t = 0; t < Ticks; t++)
                    {
                        string when = $"scene {scene} with {start}, run {run}, tick {t}";
                        Assert.AreEqual(first[t].What, log[t].What, when);

                        for (int i = 0; i < log[t].Where.Length; i++)
                        {
                            Assert.IsTrue(first[t].Where[i].Equals(log[t].Where[i]), $"{when}, {i}: {first[t].Where[i]:R} and {log[t].Where[i]:R}");
                        }
                    }

                    DestroyScene();
                }
            }

            Assert.Greater(changed, 50, "setup");
            Assert.Greater(gone, 50, "setup");
        }

        [Test]
        public void BothTwinsGo_AnotherOneIsPutThere_IsALanding([Values] bool isIgnored)
        {
            Vector3 size = new(30f, 0.3f, 10f);
            MovingPlatform a = CreatePlatform(Vector3.zero, size);
            MovingPlatform b = CreatePlatform(Vector3.zero, size);
            MovingPlatform other = CreatePlatform(Vector3.back * 100f, new(4f, 0.4f, 4f));
            CharacterMover mover = CreateMover(Vector3.up * 0.03f);
            Step(8);
            Physics.IgnoreCollision(mover.GetComponent<Collider>(), mover.Support, isIgnored);
            a.Teleport(Vector3.right * 40f, Quaternion.identity);
            b.Teleport(Vector3.right * 40f, Quaternion.identity);
            other.Teleport(Vector3.zero, Quaternion.identity);
            mover.AddImpulse(Vector3.down * 13f);
            Step();
            Assert.AreSame(ColliderOf(other), mover.Support, "setup");
            Assert.IsTrue(mover.LastResult.Landed);
        }

        /// <summary>The wall has taken the speed. When both go, there is nothing left to go on with.</summary>
        [Test]
        public void HeldByAWall_WhenBeltAndWallGoAtOnce_GoesOnWithWhatIsLeft([Values("destroyed", "disabled", "teleported")] string way, [Values(3, 60)] int ticksBefore)
        {
            MovingPlatform belt = CreatePlatform(Vector3.zero, new(400f, 0.3f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Vector3 at = Vector3.zero;

            void Go(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    at += Vector3.right * 0.12f;
                    belt.MoveTo(at, Quaternion.identity);
                    Step();
                }
            }

            Go(ticksBefore);
            GameObject wall = CreateBox(mover.Position + new Vector3(0.9f, 1f, 0f), new Vector3(0.6f, 2f, 8f)).gameObject;
            Go(20);
            Assert.AreEqual(0f, GetGiven(mover).x, 0.01f, "setup: held");
            UnityEngine.Object.DestroyImmediate(wall);

            switch (way)
            {
                case "destroyed": UnityEngine.Object.DestroyImmediate(belt.gameObject); break;
                case "disabled": belt.gameObject.SetActive(false); break;
                case "teleported": belt.Teleport(Vector3.forward * 50f, Quaternion.identity); break;
            }

            Step();
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.AreEqual(0f, GetGiven(mover).x, 0.01f);
        }

        /// <summary>A shove takes it off the deck in the same tick. The deck has borne it until then, so there was no landing.</summary>
        [Test]
        public void ShovedOffADeckThatRolls_IsNoLanding([Values(1f, 6f)] float haste, [Values(4f, 13f)] float blow)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(4f, 0.3f, 4f));
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Step(5);
            CharacterState home = mover.CaptureState();
            int landings = 0;

            for (int i = 0; i < 400; i++)
            {
                deck.MoveTo(Vector3.zero, Quaternion.Euler(8f * Mathf.Sin(i * 0.02f * haste), 0f, 8f * Mathf.Cos(i * 0.02f * haste) - 8f));
                bool isOnIt = ReferenceEquals(mover.Support, ColliderOf(deck));

                if (i % 40 == 39)
                {
                    mover.AddImpulse(new Vector3(40f, -blow, 0f));
                    Step();
                    landings += isOnIt && mover.LastResult.Landed ? 1 : 0;
                    mover.RestoreState(home);
                    continue;
                }

                Step();
            }

            Assert.AreEqual(0, landings);
        }

        /// <summary>
        /// Two that press against each other on a deck that rolls are moved once more after their own move. A blow then is no landing either,
        /// and any tick played again from what was saved before it ends in the same way.
        /// </summary>
        [Test]
        public void PressedTogether_OnADeckThatRolls_BlowsAreNoLandings([Values(1f, 6f)] float haste)
        {
            const int Count = 12;
            Func<float, float, float> random = GetRandom(11);
            var decks = new MovingPlatform[Count];
            var movers = new CharacterMover[2 * Count];

            for (int i = 0; i < Count; i++)
            {
                decks[i] = CreatePlatform(Vector3.right * (40f * i), new(20f, 0.5f, 20f));
                movers[2 * i] = CreateMover(new(40f * i - 0.5f, 0.01f, random(-0.3f, 0.3f)));
                movers[2 * i + 1] = CreateMover(new(40f * i + 0.5f, 0.01f, 0f));
                movers[2 * i].MoveInput = Vector3.right;
                movers[2 * i + 1].MoveInput = i % 2 == 0 ? Vector3.left : Vector3.zero;
            }

            move = () =>
            {
                for (int i = 0; i < Count; i++)
                {
                    float turn = haste * (Time + i);
                    decks[i].MoveTo(new(40f * i, 0.2f * Mathf.Sin(turn), 0f), Quaternion.Euler(12f * Mathf.Sin(0.7f * turn), 0f, 12f * Mathf.Sin(turn)));
                }
            };
            Physics.SyncTransforms();
            Step(10);
            int ticks = 0;

            for (int j = 0; j < 100; j++)
            {
                bool[] stood = movers.Select(mover => mover.IsGrounded).ToArray();
                PlatformState[] places = decks.Select(deck => deck.CaptureState()).ToArray();
                (CharacterState State, Collider Support)[] states = movers.Select(mover => (mover.CaptureState(), mover.Support)).ToArray();

                void Play()
                {
                    foreach (CharacterMover mover in movers)
                    {
                        mover.AddImpulse(Vector3.down * (j % 3 == 0 ? 13f : 0f));
                    }

                    Step();
                }

                Play();
                string[] ends = movers.Select(Describe).ToArray();

                for (int i = 0; i < movers.Length; i++)
                {
                    ticks += stood[i] ? 1 : 0;
                    Assert.IsFalse(stood[i] && movers[i].LastResult.Landed, $"{i} in tick {j}: {movers[i].LastResult.LandingSpeed}");
                }

                for (int i = 0; i < Count; i++)
                {
                    decks[i].RestoreState(places[i]);
                }

                for (int i = 0; i < movers.Length; i++)
                {
                    movers[i].RestoreState(states[i].State, states[i].Support);
                }

                tick--;
                Play();
                CollectionAssert.AreEqual(ends, movers.Select(Describe), $"tick {j} again");
            }

            Assert.Greater(ticks, 90 * movers.Length, "setup");

            static string Describe(CharacterMover mover)
            {
                Vector3 at = mover.Position;
                Vector3 given = GetGiven(mover);
                return $"{at.x:R} {at.y:R} {at.z:R} {given.x:R} {given.y:R} {given.z:R} {mover.CaptureState().Simulation.WayToSupport:R} {mover.LastResult.Landed} {mover.LastResult.LandingSpeed:R}";
            }
        }

        /// <summary>Whatever is told of it: a part that is destroyed while another one lies there changes nothing in how the character moves.</summary>
        [Test]
        public void PartThatIsDestroyed_WhereAnotherOneLies_ChangesNoMove([Values(0f, 6f)] float speed, [Values(0f, 13f)] float blow, [Values] bool goesUp)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 1f, 10f));
            var parts = new Collider[2];

            for (int i = 0; i < 2; i++)
            {
                GameObject part = new("Part");
                part.transform.SetParent(deck.transform, false);
                BoxCollider box = part.AddComponent<BoxCollider>();
                (box.size, box.center) = (new(60f, 1f, 10f), Vector3.down * 0.5f);
                parts[i] = box;
            }

            deck.GetComponent<BoxCollider>().enabled = false;
            Vector3 way = new(speed, goesUp ? 1f : 0f, 0f);
            move = () => deck.MoveTo(way * Time, Quaternion.identity);
            CharacterMover mover = CreateMover(Vector3.up * 0.005f);
            Physics.SyncTransforms();
            Step(40);
            Vector3 place = mover.Position - way * Time;
            Collider under = mover.Support;
            Assert.Contains(under, parts, "setup");
            UnityEngine.Object.DestroyImmediate(under.gameObject);
            mover.AddImpulse(Vector3.down * blow);

            for (int i = 0; i < 5; i++)
            {
                Step();
                Assert.IsTrue(mover.IsGrounded, $"tick {i}");
                TestAssert.AreEqual(place, mover.Position - way * Time, $"place in tick {i}", 0.001f);
                TestAssert.AreEqual(way, GetGiven(mover), $"speed in tick {i}", 0.001f);
            }
        }
    }
}
