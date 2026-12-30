using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What the ground gives and what the character does itself, side by side: at walls, in phases, among others, and at random.</summary>
    public sealed partial class LeavingAndLandingTests
    {
        private static Vector3 Flatten(Vector3 value) => Vector3.ProjectOnPlane(value, Vector3.up);

        /// <summary>Puts it in the air with a speed that a platform has given it, and none of its own.</summary>
        private CharacterMover CreateFlying(Vector3 given)
        {
            CharacterMover mover = CreateMover(Vector3.up * 50f);
            Physics.SyncTransforms();
            Step();
            CharacterState state = mover.CaptureState();
            state.Simulation.GivenVelocity = given;
            state.Simulation.OwnVelocity = Vector3.zero;
            mover.RestoreState(state);
            return mover;
        }

        private void DestroyScene()
        {
            created.ForEach(UnityEngine.Object.DestroyImmediate);
            created.Clear();
            move = null;
            tick = 0;
        }

        /// <summary>A wall ends the slide for good, however shortly it is there.</summary>
        [Test]
        public void SlideOntoAFloor_AWallThatIsThereForATick_EndsIt([Values(1, 2, 3)] int after)
        {
            MovingPlatform belt = CreatePlatform(Vector3.zero, new(60f, 0.5f, 6f));
            BoxCollider floor = CreateBox(new(0f, -0.25f, 0f), new(60f, 0.5f, 6f));
            floor.enabled = false;
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            move = () => belt.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            Physics.SyncTransforms();
            Step(30);
            move = null;
            belt.gameObject.SetActive(false);
            floor.enabled = true;
            Physics.SyncTransforms();
            Step(after);
            Assert.Greater(mover.Velocity.x, 3f, "setup");
            BoxCollider wall = CreateBox(mover.Position + new Vector3(0.912f, 0.9f, 0f), new(1f, 3f, 3f));
            Physics.SyncTransforms();
            Step();
            UnityEngine.Object.DestroyImmediate(wall.gameObject);
            Physics.SyncTransforms();
            float x = mover.Position.x;
            Step(3);
            Assert.AreEqual(x, mover.Position.x, 0.001f);
        }

        /// <summary>
        /// A wall holds who has just landed on a platform, and is gone. From there on the ground gives it speed as from a stand, towards how
        /// fast that goes by then.
        /// </summary>
        [TestCase("goes on", 0.8f, 1.6f, 2.4f, 3.2f)]
        [TestCase("slower", 0.8f, 1.6f, 2f, 2f)]
        [TestCase("stops", 0f, 0f, 0f, 0f)]
        [TestCase("stopped before", 0f, 0f, 0f, 0f)]
        [TestCase("turns back", -0.8f, -1.6f, -2.4f, -3.2f)]
        [TestCase("still floor", 0f, 0f, 0f, 0f)]
        public void HeldAtAWall_ThenLetGo_IsTakenAlongAsFromAStand(string ground, float first, float second, float third, float fourth)
        {
            MovingPlatform belt = CreatePlatform(Vector3.zero, new(200f, 0.05f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            float place = 0f;
            float speed = 6f;
            move = () => belt.MoveTo(Vector3.right * (place += speed * deltaTime), Quaternion.identity);
            StepUntil(() => mover.LastResult.Landed);
            BoxCollider wall = CreateBox(new(mover.Position.x + 0.92f, 1.5f, 0f), new(1f, 3f, 6f));
            Physics.SyncTransforms();
            Step(4);

            if (ground == "still floor")
            {
                CreateBox(Vector3.down * 0.505f, new(200f, 1f, 20f));
                UnityEngine.Object.DestroyImmediate(belt.gameObject);
                move = null;
                Physics.SyncTransforms();
                Step(2);
            }
            else if (ground == "stopped before")
            {
                speed = 0f;
                Step(2);
            }

            speed = ground switch { "goes on" => 6f, "slower" => 2f, "turns back" => -6f, _ => 0f };
            wall.enabled = false;
            Physics.SyncTransforms();

            foreach (float expected in new[] { first, second, third, fourth })
            {
                float x = mover.Position.x;
                Step();
                Assert.AreEqual(expected, (mover.Position.x - x) / deltaTime, 0.02f);
            }
        }

        [Test]
        public void HeldByAWall_WhenTrainAndWallGoAtOnce_DoesNotFlyOff([Values("inactive", "disabled", "slides out")] string how)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(20f, 0.5f, 6f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            BoxCollider wall = CreateBox(new(0.95f, 1.5f, 0f), new(1f, 3f, 6f));
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Physics.SyncTransforms();
            Step(20);

            if (how == "slides out")
            {
                StepUntil(() => !mover.IsGrounded);
            }
            else
            {
                move = null;
                LetThrough(train.GetComponent<Collider>(), mover, how);
            }

            UnityEngine.Object.DestroyImmediate(wall.gameObject);
            Physics.SyncTransforms();
            float x = mover.Position.x;
            Step(5);
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.AreEqual(x, mover.Position.x, 0.002f);
        }

        /// <summary>A dash that drops all speed is as fast as it says, also where it is turned along the way of the train that it comes from.</summary>
        [Test]
        public void DashInTheAir_TurnedOntoTheWayOfTheTrain_IsAsFastAsItSays([Values(0f, 45f, 90f, 180f)] float to)
        {
            CharacterMover mover = CreateFlying(Vector3.right * 10f);
            VelocityPhase phase = new(Vector3.forward, 20f, 1f, 0f, GravityMode.Ignore);
            Assert.IsTrue(mover.TryBeginPhase(phase, 1, out int id), "setup");
            Step(2);
            Vector3 aim = Quaternion.Euler(0f, to, 0f) * Vector3.right;
            Assert.IsTrue(mover.UpdatePhase(id, aim, 20f), "setup");

            for (int i = 0; i < 3; i++)
            {
                Vector3 last = mover.Position;
                Step();
                Assert.AreEqual(20f, Vector3.Dot(mover.Position - last, aim) / deltaTime, 0.02f, $"{i}");
            }
        }

        [Test]
        public void DashInTheAir_ThatDropsTheFall_KeepsNoneOfIt([Values(-60f, -45f, 0f, 45f, 80f)] float pitch, [Values(0f, 60f)] float yaw)
        {
            CharacterMover mover = CreateFlying(new(10f, -3f, 0f));
            Vector3 aim = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, pitch) * Vector3.right;
            VelocityPhase phase = new(aim, 5f, 1f, 0f, GravityMode.Ignore, entryVelocity: EntryVelocity.DropVertical);
            Assert.IsTrue(mover.TryBeginPhase(phase, 1, out _), "setup");
            Vector3 last = mover.Position;
            Step();
            Vector3 rest = (mover.Position - last) / deltaTime - aim * 5f;
            Assert.AreEqual(0f, rest.y, 0.01f, "rise");
            Assert.AreEqual(0f, Vector3.Dot(rest, aim), 0.01f, "along the dash");
        }

        /// <summary>One of the two holds it, the other one gives way. Later it is no faster than that one lets it be.</summary>
        [Test]
        public void DashInTheAir_BetweenOneThatStopsAndOneThatIsPushed_KeepsNoSpeedIntoThat()
        {
            CharacterMover mover = CreateFlying(Vector3.right * 10f);
            Vector3 at = mover.Position;
            CharacterMover pushed = CreateMover(at + Vector3.forward * 0.83f);
            CreateMover(at + Vector3.right * 0.83f);
            mover.ContactRule = other => other == pushed ? CharacterContact.Push : CharacterContact.Block;
            Physics.SyncTransforms();
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 10f, 1f, 0f, GravityMode.Ignore), 1, out _), "setup");

            for (int i = 0; i < 6; i++)
            {
                Vector3 last = mover.Position;
                Vector3 lastOfPushed = pushed.Position;
                Step();
                float faster = (mover.Position.z - last.z - pushed.Position.z + lastOfPushed.z) / deltaTime;
                Assert.Less(i == 0 ? 0f : faster, 0.6f, $"{i}");
            }
        }

        /// <summary>A platform comes up below who still rises, but not as fast. That is a landing like any other.</summary>
        [Test]
        public void PlatformThatRises_CatchesUpWithWhoStillRises_LandingIsTold([Values] bool isKept, [Values(0f, 5f)] float aside)
        {
            MovingPlatform lift = CreatePlatform(Vector3.down * 0.5f, new(60f, 0.5f, 6f));
            CharacterMover mover = CreateMover(Vector3.up * 0.1f, isKept);
            move = () => lift.MoveTo(new Vector3(aside * Time, -0.5f + 6f * Time, 0f), Quaternion.identity);
            mover.AddImpulse(Vector3.up * 5f);
            int landings = 0;

            for (int i = 0; i < 40 && landings == 0; i++)
            {
                bool rose = i == 0 || mover.Velocity.y > 0.5f;
                Step();
                landings += mover.LastResult.Landed ? 1 : 0;
                Assert.AreEqual(mover.IsGrounded, mover.LastResult.Landed, $"{i}");
                Assert.IsTrue(rose, "setup");
            }

            Assert.AreEqual(1, landings);
        }

        /// <summary>A dash into the corner between two others: what it does itself leads into neither of them after that, nor is it more than before.</summary>
        [Test]
        public void DashIntoACornerOfOthers_LeavesNoSpeedIntoThem([Values(1, 2, 3)] int seed, [Values("still", "belt", "landing")] string ground)
        {
            Func<float, float, float> random = GetRandom(seed);
            int corners = 0;

            for (int scene = 0; scene < 120; scene++)
            {
                float speed = ground == "still" ? 0f : random(3f, 8f);
                float dash = random(4f, 14f);
                Vector3 aim = Quaternion.Euler(0f, random(-60f, 60f), 0f) * Vector3.forward;
                Vector3 aside = Vector3.Cross(Vector3.up, aim);
                MovingPlatform belt = CreatePlatform(Vector3.zero, new(200f, 0.5f, 40f));
                CharacterMover mover = CreateMover(Vector3.up * (ground == "landing" ? 0.3f : 0.02f));

                // Where the slide will have taken it by then.
                Vector3 middle = aim * random(0.9f, 1.6f) + Vector3.right * ((ground == "landing" ? random(-1.6f, -0.4f) : random(-0.5f, 0.2f)) * speed / 6f);
                float gap = random(0.42f, 0.6f);
                CharacterMover[] others = { CreateMover(middle - aside * gap + Vector3.up * 0.01f), CreateMover(middle + aside * gap + Vector3.up * 0.01f) };
                move = () => belt.MoveTo(Vector3.right * (speed * Time), Quaternion.identity);
                Physics.SyncTransforms();
                bool dashes = false;
                int ticksInCorner = 0;
                float before = 0f;

                for (int i = 0; i < 25; i++)
                {
                    if (mover.IsGrounded && !dashes)
                    {
                        VelocityPhase phase = new(aim, dash, 0.3f, 0f, GravityMode.Ignore, keepsGround: true);
                        dashes = mover.TryBeginPhase(phase, 1, out _);
                    }

                    Vector3[] places = others.Select(other => other.Position).ToArray();
                    float[] ways = others.Select(other => Mathf.Max(0f, Flatten(other.Position - mover.Position).magnitude - 0.801f)).ToArray();
                    Step();
                    Vector3 own = Flatten(mover.OwnVelocity);
                    float into = 0f;
                    int touched = 0;

                    for (int j = 0; j < 2; j++)
                    {
                        if (!TryGetNormal(mover, others[j].GetComponent<Collider>(), out Vector3 normal))
                        {
                            continue;
                        }

                        // As fast as that one goes away it may go on, and what was still between them it may have gone.
                        normal = Flatten(normal).normalized;
                        Vector3 speedOfOther = (others[j].Position - places[j]) / deltaTime;
                        float most = Mathf.Max(0f, Vector3.Dot(normal, GetGiven(mover) - speedOfOther)) + ways[j] / deltaTime;
                        into = Mathf.Max(into, -Vector3.Dot(normal, own) - most);
                        touched++;
                    }

                    ticksInCorner = touched == 2 ? ticksInCorner + 1 : 0;

                    if (ticksInCorner > 1)
                    {
                        corners++;
                        Assert.Less(into, 0.2f, $"{scene}, {i}: {own}");
                        Assert.Less(own.magnitude, Mathf.Max(dash, before) + 0.1f, $"{scene}, {i}");
                    }

                    before = own.magnitude;
                }

                DestroyScene();
            }

            Assert.Greater(corners, 20, "setup");
        }

        /// <summary>Lands on a belt between others that ride it, and dashes at once. Where they hold it, nothing leads it aside.</summary>
        [Test]
        public void DashRightAfterTheLanding_IntoACornerOfOthers_LeadsNobodyAside()
        {
            const float Speed = 6f;
            Func<float, float, float> random = GetRandom(5);
            int corners = 0;

            for (int scene = 0; scene < 150; scene++)
            {
                MovingPlatform belt = CreatePlatform(Vector3.zero, new(200f, 0.5f, 40f));
                CharacterMover mover = CreateMover(Vector3.up * random(0.02f, 0.3f));
                float start = random(-3f, -0.9f);
                CreateMover(new(start, 0.01f, random(-0.3f, 0.1f)));
                CreateMover(new(start + random(0.6f, 1f), 0.01f, random(0.8f, 0.95f)));
                CreateMover(new(start + random(-1f, 0f), 0.01f, random(0.8f, 0.95f)));
                move = () => belt.MoveTo(Vector3.right * (Speed * Time), Quaternion.identity);
                Physics.SyncTransforms();
                bool dashes = false;
                int ticksInCorner = 0;

                for (int i = 0; i < 40; i++)
                {
                    if (mover.IsGrounded && !dashes)
                    {
                        VelocityPhase phase = new(Vector3.forward, 10f, 0.2f, 0f, GravityMode.Ignore, keepsGround: true);
                        dashes = mover.TryBeginPhase(phase, 1, out _);
                    }

                    Vector3 last = mover.Position;
                    Step();
                    Vector3 way = (mover.Position - last) / deltaTime;
                    bool isHeldLeft = false;
                    bool isHeldRight = false;

                    foreach (MovementContact contact in mover.Contacts)
                    {
                        isHeldLeft |= contact.Normal.x > 0.3f && contact.Normal.z < -0.3f;
                        isHeldRight |= contact.Normal.x < -0.3f && contact.Normal.z < -0.3f;
                    }

                    ticksInCorner = isHeldLeft && isHeldRight ? ticksInCorner + 1 : 0;

                    if (dashes && ticksInCorner > 2)
                    {
                        corners++;
                        Assert.Less(Mathf.Max(way.x - Speed, Mathf.Abs(way.z)), 0.3f, $"{scene}, {i}: {way}");
                    }
                }

                DestroyScene();
            }

            Assert.Greater(corners, 5, "setup");
        }

        /// <summary>
        /// Walls that stand still, walls on the platform and blocks that come by, and whatever it may do or the platform may do. The same is
        /// done twice at once, where all angles and speeds differ by next to nothing. So must what comes of it.
        /// </summary>
        [Test]
        public void SpeedOfTheGround_AtRandom_NeverGrowsNorLeaps([Values(1, 2, 3, 4)] int seed)
        {
            const float Tolerance = 0.05f;
            const float Apart = 60f;
            int touched = 0;
            int gone = 0;

            for (int scene = 0; scene < 150; scene++)
            {
                Func<float, float, float> random = GetRandom(seed * 1000 + scene);
                bool Happens(float share) => random(0f, 1f) < share;
                Vector3 GetDirection() => Quaternion.Euler(0f, random(0f, 360f), 0f) * Vector3.right;

                float[] differences = { 0f, 0.0003f };
                string obstacle = (int)random(0f, 3.999f) switch { 0 => "wall", 1 => "wall on it", 2 => "block", _ => "nothing" };
                float speed = (Happens(0.5f) ? 1f : -1f) * random(1.5f, 7f);
                float blockSpeed = random(-6f, 6f);
                float yaw = Happens(0.4f) ? 0f : random(-80f, 80f);
                float gap = random(0f, 1.2f);
                float side = Mathf.Sign(speed) * (Happens(0.7f) ? 1f : -1f);
                Vector3 stick = Happens(0.4f) ? Vector3.zero : GetDirection();
                Vector3 push = Happens(0.6f) ? Vector3.zero : new(random(-5f, 5f), 0f, random(-3f, 3f));
                float height = Happens(0.3f) ? 0f : random(0.05f, 0.4f);
                MovingPlatform[] decks = new MovingPlatform[2];
                MovingPlatform[] blocks = new MovingPlatform[2];
                CharacterMover[] movers = new CharacterMover[2];
                Vector3[] faces = new Vector3[2];
                Quaternion[] turns = new Quaternion[2];

                for (int i = 0; i < 2; i++)
                {
                    Vector3 at = Vector3.forward * (Apart * i);
                    decks[i] = CreatePlatform(at, new(300f, 0.5f, 20f));
                    movers[i] = CreateMover(at + Vector3.up * height);
                    movers[i].MoveInput = stick;
                    movers[i].MoveSpeed = 4f;
                    movers[i].AddImpulse(push * (1f + differences[i]));
                    Vector3 way = Vector3.right * side;
                    turns[i] = Quaternion.Euler(0f, yaw + differences[i] * 30f, 0f);
                    faces[i] = at + way * 0.4f + turns[i] * way * (gap + 0.3f);
                    Vector3 size = new(0.6f, 3f, 40f);

                    if (obstacle == "block")
                    {
                        faces[i] += Vector3.up * 3.05f;
                        blocks[i] = CreatePlatform(faces[i], size);
                        blocks[i].Teleport(faces[i], turns[i]);
                    }
                    else if (obstacle != "nothing")
                    {
                        BoxCollider wall = CreateBox(faces[i] + Vector3.up * 1.55f, size, turns[i]);
                        wall.transform.SetParent(obstacle == "wall" ? null : decks[i].transform, true);
                        created.Add(wall.gameObject);
                    }
                }

                if (Happens(0.4f))
                {
                    created.Add(CreateBox(new(0f, -1.03f, Apart / 2f), new(400f, 1f, 160f)).gameObject);
                }

                float place = 0f;
                bool isThere = true;
                move = () =>
                {
                    place += speed * deltaTime;

                    for (int i = 0; i < 2; i++)
                    {
                        if (isThere)
                        {
                            decks[i].MoveTo(new(place * (1f + differences[i]), 0f, Apart * i), Quaternion.identity);
                        }

                        if (blocks[i] != null)
                        {
                            blocks[i].MoveTo(faces[i] + Vector3.right * (blockSpeed * Time * (1f + differences[i])), turns[i]);
                        }
                    }
                };
                Physics.SyncTransforms();
                float top = Mathf.Abs(speed);
                Vector3 wayBefore = Vector3.zero;
                bool hasTouched = false;
                bool wasTouching = false;
                bool wasInPhase = false;
                int ticksApart = 0;
                string log = $"{scene}: {obstacle} at {yaw:F0}, {speed:F1}";

                for (int i = 0; i < 45; i++)
                {
                    bool isChanged = isThere && Happens(0.05f);
                    bool isInPhase = movers[0].ActivePhaseId != 0;

                    if (isChanged)
                    {
                        string how = (int)random(0f, 3.999f) switch { 0 => "stops", 1 => "slower", 2 => "disabled", _ => "destroyed" };
                        speed = how == "slower" ? speed * random(0f, 1f) : 0f;
                        log += $" | {i} {how}";

                        if (how is "disabled" or "destroyed")
                        {
                            isThere = false;
                            gone++;
                            LetThrough(decks[0].GetComponent<Collider>(), movers[0], how);
                            LetThrough(decks[1].GetComponent<Collider>(), movers[1], how);
                            Physics.SyncTransforms();
                        }
                    }

                    if (Happens(0.08f))
                    {
                        stick = Happens(0.4f) ? Vector3.zero : GetDirection();
                        movers[0].MoveInput = movers[1].MoveInput = stick;
                        log += $" | {i} {stick:F1}";
                    }

                    if (Happens(0.04f))
                    {
                        movers[0].Jump();
                        movers[1].Jump();
                        log += $" | {i} jump";
                    }

                    if (!isInPhase && Happens(0.04f))
                    {
                        isInPhase = true;
                        VelocityPhase phase = new(GetDirection(), Happens(0.4f) ? 0f : random(2f, 9f), (int)random(2f, 8.999f) * deltaTime, 0f, GravityMode.Ignore, entryVelocity: (EntryVelocity)(int)random(0f, 2.999f));
                        movers[0].TryBeginPhase(phase, (uint)(i + 1), out _);
                        movers[1].TryBeginPhase(phase, (uint)(i + 1), out _);
                        log += $" | {i} dash {phase.Direction:F1} {phase.EntryVelocity}";
                    }

                    Vector3[] places = { movers[0].Position, movers[1].Position };
                    Step();
                    Vector3 way = (movers[0].Position - places[0]) / deltaTime;
                    Vector3 wayOfOther = (movers[1].Position - places[1]) / deltaTime;
                    bool isTouching = movers[0].Contacts.Length > 0;
                    string label = $"{log} | {i} {way:F2}";
                    Assert.LessOrEqual(Flatten(GetGiven(movers[0])).magnitude, top + Tolerance, $"{label}: more than the ground ever had");

                    // Both brakes together. Who has come to rest on the platform goes along with it at once, whatever that does.
                    float most = Grip + 50f * deltaTime + Tolerance;
                    isInPhase |= movers[0].ActivePhaseId != 0;

                    if (i > 1 && !isInPhase && !wasInPhase && !isChanged)
                    {
                        if (!isTouching && !wasTouching && push == Vector3.zero)
                        {
                            Assert.LessOrEqual(Flatten(way - wayBefore).magnitude, most, $"{label}: leaps");
                        }
                        else if (isTouching)
                        {
                            most += obstacle == "block" ? Mathf.Abs(blockSpeed) : obstacle == "wall on it" ? top : 0f;
                            Assert.LessOrEqual(Flatten(way).magnitude, Flatten(wayBefore).magnitude + most, $"{label}: faster at a wall");
                        }
                    }

                    bool isSame = (movers[0].Support == null) == (movers[1].Support == null) && (way - wayOfOther).magnitude < 0.25f;
                    ticksApart = isSame ? 0 : ticksApart + 1;
                    Assert.Less(ticksApart, 3, $"{label}: the other one goes {wayOfOther:F2}");
                    wayBefore = way;
                    wasTouching = isTouching;
                    wasInPhase = isInPhase;
                    hasTouched |= isTouching;
                }

                touched += hasTouched ? 1 : 0;
                DestroyScene();
            }

            Assert.Greater(touched, 30, "setup");
            Assert.Greater(gone, 20, "setup");
        }

        /// <summary>A platform that goes down faster and faster, or tilts, brings who stands on it against a wall. That is no landing, and it never leaves the ground.</summary>
        [Test]
        public void PlatformThatSinks_BringsItToAWall_IsNoLanding([Values] bool tilts, [Values(1f, 2f)] float speed)
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(14f, 1f, 9f));
            CharacterMover mover = CreateMover(Vector3.right * 2f);
            BoxCollider wall = CreateBox(new(2.52f + (tilts ? 0f : 0.1f), 0f, 0f), new(0.2f, 12f, 9f));
            created.Add(wall.gameObject);
            Physics.IgnoreCollision(wall, platform.GetComponent<Collider>());
            move = () =>
            {
                float angle = tilts ? 25f * (1f - Mathf.Cos(speed * Time)) : 0f;
                Vector3 way = tilts ? Vector3.zero : new(speed * Time, -2f * Time * Time, 0f);
                platform.MoveTo(way, Quaternion.Euler(0f, 0f, -angle));
            };
            Physics.SyncTransforms();
            Step();
            int touched = 0;

            for (int i = 0; i < 40; i++)
            {
                Step();
                touched += TryGetNormal(mover, wall, out _) ? 1 : 0;
                Assert.IsTrue(mover.IsGrounded, $"{i}");
                Assert.IsFalse(mover.LastResult.Landed, $"{i}");
            }

            Assert.Greater(touched, 3, "setup");
        }

        /// <summary>
        /// Several on what slides, turns, lifts or sways, with walls on it and beside it. Bit by bit the same when they are created the other
        /// way round, and when a part of it is played again. Who does nothing stays where it is on the platform.
        /// </summary>
        [Test]
        public void SeveralOnAPlatform_AtRandom_GoTheSameInAnyOrderAndAgain([Values(1, 2, 3, 4)] int seed, [Values("belts", "turntable", "lift", "sways")] string kind)
        {
            const int Ticks = 70;

            for (int scene = 0; scene < 15; scene++)
            {
                int own = (seed * 1000) + scene;
                List<(Vector3, Vector3)> expected = RunSeveral(own, kind, Ticks, false, false);
                List<(Vector3, Vector3)> reversed = RunSeveral(own, kind, Ticks, true, false);
                List<(Vector3, Vector3)> again = RunSeveral(own, kind, Ticks, false, true);

                for (int i = 0; i < expected.Count; i++)
                {
                    Assert.IsTrue(expected[i].Equals(reversed[i]), $"{scene}: created the other way round, {i * Ticks / expected.Count}");
                    Assert.IsTrue(expected[i].Equals(again[i]), $"{scene}: played again, {i * Ticks / expected.Count}");
                }
            }
        }

        private List<(Vector3, Vector3)> RunSeveral(int seed, string kind, int ticks, bool isReversed, bool isPlayedAgain)
        {
            Func<float, float, float> random = GetRandom(seed);
            bool Happens(float share) => random(0f, 1f) < share;
            Vector3 GetDirection() => Quaternion.Euler(0f, random(0f, 360f), 0f) * Vector3.right;

            Vector3 speed = kind switch { "belts" => new(random(-7f, 7f), 0f, 0f), "lift" => new(random(-3f, 3f), random(-2f, 2f), 0f), _ => Vector3.zero };
            float speedOfOther = random(-7f, 7f);
            float turn = random(-120f, 120f);
            Vector3 axis = Quaternion.Euler(0f, random(0f, 360f), 0f) * Vector3.right;
            float changeAt = (int)random(15f, 59f) * deltaTime;
            float change = Happens(0.4f) ? 0f : random(-1f, 1.5f);

            // How long it would have taken at the first speed.
            float GetTime(float time) => Mathf.Min(time, changeAt) + change * Mathf.Max(0f, time - changeAt);

            MovingPlatform platform = CreatePlatform(Vector3.zero, new(kind == "belts" ? 200f : 14f, 1f, 9f));
            MovingPlatform other = kind == "belts" ? CreatePlatform(Vector3.forward * 9f, new(200f, 1f, 9f)) : null;

            if (Happens(0.5f))
            {
                BoxCollider wall = CreateBox(new(random(-2f, 2f), 1.52f, random(-2f, 2f)), new(random(0.3f, 2f), 3f, random(0.3f, 3f)), Quaternion.Euler(0f, random(0f, 90f), 0f));
                wall.transform.SetParent(platform.transform, true);
            }

            if (Happens(0.5f))
            {
                float height = kind is "lift" or "sways" ? 3.3f : 3f;
                created.Add(CreateBox(new(random(2f, 5f), height, random(-4f, 4f)), new(0.5f, 5f, random(1f, 6f)), Quaternion.Euler(0f, random(-60f, 60f), 0f)).gameObject);
            }

            move = () =>
            {
                float time = GetTime(Time);
                Quaternion rotation = kind switch
                {
                    "turntable" => Quaternion.Euler(0f, turn * time, 0f),
                    "sways" => Quaternion.AngleAxis(12f * Mathf.Sin(Time * Mathf.Abs(turn) / 30f), axis),
                    _ => Quaternion.identity,
                };
                platform.MoveTo(speed * time, rotation);

                if (other != null)
                {
                    other.MoveTo(new(speedOfOther * time, 0f, 9f), Quaternion.identity);
                }
            };

            int count = (int)random(2f, 5.999f);
            CharacterMover[] movers = new CharacterMover[count];
            bool[] isIdle = new bool[count];
            var starts = new (Vector3 At, Vector3 Stick, float Pace, CharacterContact Rule)[count];

            for (int i = 0; i < count; i++)
            {
                isIdle[i] = Happens(0.45f);
                Vector3 at = new(random(-3f, 3f), random(0f, 0.6f), random(-3.5f, kind == "belts" ? 6f : 3.5f));
                starts[i] = (at, isIdle[i] ? Vector3.zero : GetDirection(), random(1f, 5f), Happens(0.25f) ? CharacterContact.Push : CharacterContact.Block);
            }

            for (int j = 0; j < count; j++)
            {
                int i = isReversed ? count - 1 - j : j;
                movers[i] = CreateMover(starts[i].At);
                movers[i].TieBreaker = i;
                movers[i].ContactRule = _ => starts[i].Rule;
                movers[i].MoveInput = starts[i].Stick;
                movers[i].MoveSpeed = starts[i].Pace;
            }

            // Known before, so that the same is done when a part is played again.
            List<Action>[] plan = new List<Action>[ticks];

            for (int k = 0; k < ticks; k++)
            {
                plan[k] = new List<Action>();

                foreach (CharacterMover mover in movers.Where((_, i) => !isIdle[i]))
                {
                    Vector3 stick = Happens(0.2f) ? Vector3.zero : GetDirection();
                    VelocityPhase phase = new(GetDirection(), random(0f, 10f), (int)random(2f, 8.999f) * deltaTime, 0f);
                    Vector3 push = new(random(-5f, 5f), random(0f, 3f), random(-5f, 5f));

                    if (Happens(0.04f))
                    {
                        plan[k].Add(() => mover.MoveInput = stick);
                    }

                    if (Happens(0.02f))
                    {
                        plan[k].Add(mover.Jump);
                    }

                    if (Happens(0.02f))
                    {
                        plan[k].Add(() => mover.TryBeginPhase(phase, 1, out _));
                    }

                    if (Happens(0.01f))
                    {
                        plan[k].Add(() => mover.AddImpulse(push));
                    }
                }
            }

            Physics.SyncTransforms();
            int from = (int)random(5f, ticks - 13f);
            var states = new (CharacterState State, Collider Support, Vector3 Stick)[count];
            PlatformState platformState = default;
            PlatformState otherState = default;
            List<(Vector3, Vector3)> places = new();

            for (int k = 0; k < ticks; k++)
            {
                if (isPlayedAgain && k == from)
                {
                    states = movers.Select(mover => (mover.CaptureState(), mover.Support, mover.MoveInput)).ToArray();
                    platformState = platform.CaptureState();
                    otherState = other != null ? other.CaptureState() : default;
                }
                else if (isPlayedAgain && k == from + 12)
                {
                    isPlayedAgain = false;
                    k = tick = from;
                    places.RemoveRange(k * count, places.Count - k * count);
                    platform.RestoreState(platformState);

                    if (other != null)
                    {
                        other.RestoreState(otherState);
                    }

                    for (int i = 0; i < count; i++)
                    {
                        movers[i].RestoreState(states[i].State, states[i].Support);
                        movers[i].MoveInput = states[i].Stick;
                    }

                    Physics.SyncTransforms();
                }

                plan[k].ForEach(what => what());
                // The middle of its round bottom: that stays there also while the platform tilts below it.
                Vector3 GetPlaceOnIt(CharacterMover mover)
                {
                    PlatformState state = platform.CaptureState();
                    return Quaternion.Inverse(state.Rotation) * (mover.Position + mover.Up * mover.GetComponent<CapsuleCollider>().radius - state.Position);
                }

                Vector3[] own = movers.Select(GetPlaceOnIt).ToArray();
                bool[] isAtRest = movers.Select((mover, i) => isIdle[i] && mover.CaptureState().Simulation.IsSettled && mover.Contacts.Length == 0).ToArray();
                Step();

                for (int i = 0; i < count; i++)
                {
                    places.Add((movers[i].Position, movers[i].Velocity));

                    if (isAtRest[i] && movers[i].Contacts.Length == 0 && movers[i].Support == platform.GetComponent<Collider>())
                    {
                        Vector3 slip = Flatten(GetPlaceOnIt(movers[i]) - own[i]);
                        Assert.Less(slip.magnitude, kind == "sways" ? 0.002f : 0.0005f, $"{seed}, {k}: slips");
                    }
                }
            }

            DestroyScene();
            return places;
        }

        private static Vector3 GetSpeedInWorld(CharacterMover mover)
        {
            SimulationState state = mover.CaptureState().Simulation;
            return state.OwnVelocity + state.GivenVelocity;
        }

        /// <summary>
        /// A platform goes from under it, sinking, still or rising, and something else is right below. Whatever has come up to it or it
        /// has come down on stops both what it did itself and what the platform has given it: nothing is left to throw it up later.
        /// </summary>
        [Test]
        public void ComesDownOnOtherGround_WhenItsPlatformIsGone_StaysThere([NUnit.Framework.Range(1, 40)] int seed, [Values("floor", "platform", "rises")] string below)
        {
            Func<float, float, float> random = GetRandom(seed);
            deltaTime = GetRandomTick(random);
            float climb = random(-8f, 1f);
            float speed = random(-6f, 6f);
            float gap = random(0.05f, 0.4f);
            float rise = below == "rises" ? random(0.5f, 4f) : 0f;
            bool isBlownUpBefore = random(0f, 1f) < 0.3f;
            string how = random(0f, 1f) < 0.5f ? "ignored" : "destroyed";
            MovingPlatform belt = CreatePlatform(Vector3.up * 5f, new(60f, 0.002f, 8f));
            MovingPlatform other = null;
            CharacterMover rider = CreateMover(Vector3.up * 5f);
            float height = 5f;
            Vector3 place = default;
            move = () =>
            {
                height += tick > 4 ? climb * deltaTime : 0f;
                place += rise * deltaTime * Vector3.up;

                if (belt != null)
                {
                    belt.MoveTo(new(speed * Time, height, 0f), Quaternion.identity);
                }

                if (other != null)
                {
                    other.MoveTo(place, Quaternion.identity);
                }
            };
            Step(12);
            Assert.IsTrue(rider.IsGrounded, "setup");
            place = new(0f, rider.Position.y - gap, 0f);

            if (below == "floor")
            {
                CreateBox(place + Vector3.down * 0.25f, new(60f, 0.5f, 60f));
            }
            else
            {
                other = CreatePlatform(place, new(60f, 0.5f, 60f));
            }

            Physics.SyncTransforms();
            LetThrough(belt.GetComponent<Collider>(), rider, how);
            float up = isBlownUpBefore ? random(0f, -climb) : 0f;
            rider.AddImpulse(Vector3.up * (up > 0f ? up : -random(0f, 10f)));
            int landings = 0;
            float fastest = Mathf.Max(rise, climb) + up;

            for (int i = 0; i < 0.6f / deltaTime; i++)
            {
                Step();
                landings += rider.LastResult.Landed ? 1 : 0;
                Assert.Less(GetSpeedInWorld(rider).y, fastest + MaxError, $"{i}: thrown up");
                fastest = Mathf.Max(rise, GetSpeedInWorld(rider).y);
                Assert.Greater(rider.Position.y, place.y - 0.03f, $"{i}: went through");
            }

            Assert.That(landings, up > 0f ? Is.InRange(1, 2) : Is.EqualTo(1));
            Assert.IsTrue(rider.IsGrounded);
            Assert.AreEqual(rise, GetSpeedInWorld(rider).y, MaxError);
        }

        /// <summary>What a platform has given it never takes it farther up at the edge of another one than the same speed of its own would.</summary>
        [Test]
        public void HitsAnEdge_WithWhatAPlatformGaveIt_GoesUpNoFasterThanByItself([NUnit.Framework.Range(1, 60)] int seed)
        {
            float[] rises = new float[2];

            for (int i = 0; i < 2; i++)
            {
                Func<float, float, float> random = GetRandom(seed);
                deltaTime = GetRandomTick(random);
                Vector3 speed = new(random(3f, 9f), random(-3f, 4f), random(-1f, 1f));
                CharacterMover flyer = CreateFlying(i == 0 ? speed : Vector3.zero);
                CharacterState state = flyer.CaptureState();
                state.Simulation.OwnVelocity = speed - state.Simulation.GivenVelocity;
                flyer.RestoreState(state);
                Vector3 place = flyer.Position + new Vector3(random(0.42f, 0.5f) + 3f, random(0.02f, 0.38f), 0f);
                Vector3 way = new(random(-6f, 0f), random(-2f, 5f), 0f);
                float from = Time;
                MovingPlatform platform = CreatePlatform(place, new(6f, 0.3f, 6f));
                move = () => platform.MoveTo(place + way * (Time - from), Quaternion.identity);
                Physics.SyncTransforms();
                Step(2);
                rises[i] = GetSpeedInWorld(flyer).y;
                DestroyScene();
            }

            Assert.Less(rises[0], rises[1] + MaxError);
        }

        /// <summary>A phase that does not heed the ground comes down on it all the same, with what a platform has given it.</summary>
        [Test]
        public void PhaseThatDoesNotKeepTheGround_OnAFloor_IsNotThrownUpWhenItEnds([Values(-2f, -6f)] float climb, [Values] bool isRamp)
        {
            CharacterMover flyer = CreateFlying(new(3f, climb, 0f));
            CreateBox(flyer.Position + Vector3.down * 0.45f, new(40f, 0.5f, 40f), Quaternion.Euler(0f, 0f, isRamp ? 20f : 0f));
            VelocityPhase phase = new(Vector3.forward, 4f, 8f * deltaTime, 0f, keepsGround: false);
            Assert.IsTrue(flyer.TryBeginPhase(phase, 1, out _));
            Physics.SyncTransforms();
            bool hasTouched = false;

            for (int i = 0; i < 20; i++)
            {
                Step();
                hasTouched |= flyer.Contacts.Length > 0;
                Vector3 own = flyer.CaptureState().Simulation.OwnVelocity;
                Assert.Less(own.y, isRamp ? 3f * Mathf.Tan(20f * Mathf.Deg2Rad) + MaxError : MaxError, $"{i}");
            }

            Assert.IsTrue(hasTouched, "setup");
            Assert.IsTrue(flyer.IsGrounded);
        }

        /// <summary>
        /// A lift takes it up to a ceiling, and one of them is gone, or both, or one after the other. It only keeps as much of what the lift
        /// gave it as it could still go, and that takes it along again as soon as it can.
        /// </summary>
        [Test, Pairwise]
        public void LiftToACeiling_WhenThatIsGone_GivesNoMoreThanItCouldGo(
            [Values("lift", "ceiling", "both", "lift first")] string gone, [Values(0f, 25f, -40f)] float lean, [Values(2f, 5f)] float speed, [Values(0f, 0.6f)] float retreats)
        {
            CharacterMover mover = RideToACeiling(lean, speed, retreats, out MovingPlatform lift, out MovingPlatform ceiling);
            if (gone != "ceiling")
            {
                LetThrough(lift.GetComponent<Collider>(), mover, "ignored");
            }

            if (gone is "ceiling" or "both")
            {
                ceiling.GetComponent<Collider>().enabled = false;
            }

            Step();

            if (gone == "ceiling")
            {
                Assert.AreEqual(speed, GetSpeedInWorld(mover).y, MaxError);
                return;
            }

            Assert.Less(GetSpeedInWorld(mover).y, retreats);
            ceiling.GetComponent<Collider>().enabled = false;
            Step();
            Assert.Less(GetSpeedInWorld(mover).y, retreats);
        }

        [Test]
        public void LiftToACeiling_WhenItWalksOffRightThen_GivesNoMoreThanItCouldGo([Values(2f, 5f)] float speed, [Values(0f, 0.6f)] float retreats)
        {
            CharacterMover mover = RideToACeiling(0f, speed, retreats, out _, out _);
            mover.AddImpulse(Vector3.forward * 200f);
            Step();
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.Less(GetSpeedInWorld(mover).y, retreats + MaxError);
        }

        private CharacterMover RideToACeiling(float lean, float speed, float retreats, out MovingPlatform lift, out MovingPlatform ceiling)
        {
            MovingPlatform below = lift = CreatePlatform(Vector3.zero, new(4f, 0.2f, 4f));
            MovingPlatform above = ceiling = CreatePlatform(Vector3.up * 2.6f, new(12f, 0.2f, 12f));
            CharacterMover mover = CreateMover(Vector3.up * 0.1f);
            move = () =>
            {
                below.MoveTo(Vector3.up * (speed * Time), Quaternion.identity);
                above.MoveTo(Vector3.up * (2.6f + retreats * Time), Quaternion.Euler(0f, 0f, lean));
            };
            StepUntil(() => mover.Contacts.ToArray().Any(contact => contact.Collider == above.GetComponent<Collider>()));
            Assert.AreEqual(retreats, GetSpeedInWorld(mover).y, MaxError);
            return mover;
        }

        /// <summary>
        /// In the air with the speed of a train, among others and beside a wall. Whether the others stand in the way, come up, are pushed
        /// or push: nothing of what it does itself, or was given, leads into the wall that they have turned it to, also when all of that is
        /// gone in the next tick, or when a phase ends right then.
        /// </summary>
        [Test]
        public void TurnedToAWallByOthers_KeepsNothingThatLeadsIntoIt([NUnit.Framework.Range(1, 60)] int seed, [Values] bool isInPhase)
        {
            Func<float, float, float> random = GetRandom(seed);
            deltaTime = GetRandomTick(random);
            float yaw = random(-60f, 60f);
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            Vector3 given = Vector3.right * random(3f, 9f);
            CharacterMover flyer = CreateFlying(given);
            Vector3 normal = turn * Vector3.back;
            float gap = random(0.002f, 0.1f);
            BoxCollider wall = CreateBox(flyer.Position - normal * (0.4f + gap + 0.5f), new(30f, 60f, 1f), turn);
            List<CharacterMover> others = new();

            for (int i = 0; i < 2; i++)
            {
                float angle = random(-70f, 70f) * Mathf.Deg2Rad;
                Vector3 place = flyer.Position + random(0.82f, 1f) * new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

                if (Vector3.Dot(place - wall.transform.position, normal) < 0.92f || others.Any(one => (one.Position - place).magnitude < 0.82f))
                {
                    continue;
                }

                CharacterMover other = CreateMover(place);
                other.IsDriven = random(0f, 1f) < 0.3f;
                bool isPushed = random(0f, 1f) < 0.4f;
                other.ContactRule = _ => isPushed ? CharacterContact.Push : CharacterContact.Block;
                other.MoveInput = -Vector3.right;
                others.Add(other);
            }

            if (isInPhase)
            {
                Vector3 direction = Quaternion.Euler(0f, random(-40f, 40f), 0f) * Vector3.right;
                Assert.IsTrue(flyer.TryBeginPhase(new VelocityPhase(direction, random(2f, 12f), 3f * deltaTime, random(0f, 12f)), 1, out _));
            }

            Physics.SyncTransforms();

            for (int i = 0; i < 6; i++)
            {
                Step();

                if (flyer.Contacts.ToArray().Any(contact => contact.Collider == wall))
                {
                    Assert.Greater(Vector3.Dot(GetSpeedInWorld(flyer), normal), -MaxError, $"{i}");
                    Assert.Greater(Vector3.Dot(flyer.Velocity, normal), -MaxError, $"{i}");
                }
            }

            bool wasThere = flyer.Contacts.ToArray().Any(contact => contact.Collider == wall);
            wall.enabled = false;
            others.ForEach(one => one.gameObject.SetActive(false));
            Physics.SyncTransforms();
            Vector3 before = flyer.Position;
            Step();
            Assert.IsTrue(!wasThere || Vector3.Dot(flyer.Position - before, normal) / deltaTime > -MaxError);
        }

        /// <summary>
        /// Platforms that go every way and are gone at any time, a wall that stands in all of that, blows and others. Nobody goes up faster
        /// than what it has touched, or into the wall that it is at. And it is all the same, bit by bit, in whatever order it was made.
        /// </summary>
        [Test]
        public void AmongPlatformsThatComeAndGo_NobodyIsThrownUp_OrGoesIntoTheWall([NUnit.Framework.Range(1, 24)] int seed)
        {
            for (int scene = 0; scene < 12; scene++)
            {
                CollectionAssert.AreEqual(PlayAmongPlatforms(100 * seed + scene, false), PlayAmongPlatforms(100 * seed + scene, true), $"scene {scene}");
            }
        }

        private List<Vector3> PlayAmongPlatforms(int seed, bool isReversed)
        {
            const int Count = 5;
            const int Movers = 3;
            Func<float, float, float> random = GetRandom(seed);
            var ways = new (Vector3 At, Vector3 Size, Vector3 Velocity, float Period)[Count];
            MovingPlatform[] platforms = new MovingPlatform[Count];
            CharacterMover[] movers = new CharacterMover[Movers];
            float[] mayRise = new float[Movers];
            List<Vector3> places = new();

            for (int i = 0; i < Count; i++)
            {
                Vector3 at = i == 0 ? new(random(-3f, 3f), 0f, 0f) : new(random(-3f, 3f), random(-1.5f, 1f), random(-3f, 3f));
                Vector3 velocity = new(random(-6f, 6f), random(0f, 1f) < 0.33f ? 0f : random(-6f, 6f), random(-2f, 2f));
                ways[i] = (at, new(random(3f, 8f), random(0.05f, 0.4f), random(3f, 8f)), velocity, random(0.3f, 1.5f));
            }

            Vector3[] starts = Enumerable.Range(0, Movers).Select(i => new Vector3(0.9f * i - 0.9f, 1.2f, random(-0.5f, 0.5f))).ToArray();
            BoxCollider floor = CreateBox(Vector3.down * 2f, new(60f, 0.5f, 60f));
            BoxCollider wall = CreateBox(new(random(-4f, 4f), 0f, 0f), new(0.4f, 8f, 8f), Quaternion.Euler(0f, random(0f, 180f), 0f));

            for (int j = 0; j < Count; j++)
            {
                int i = isReversed ? Count - 1 - j : j;
                platforms[i] = CreatePlatform(ways[i].At, ways[i].Size);
            }

            for (int j = 0; j < Movers; j++)
            {
                int i = isReversed ? Movers - 1 - j : j;
                movers[i] = CreateMover(starts[i]);
                movers[i].TieBreaker = i;
            }

            Vector3 GetPlace(int i, float time) => ways[i].At + ways[i].Velocity * (0.5f * ways[i].Period - Mathf.Abs(Mathf.Repeat(time, ways[i].Period) - 0.5f * ways[i].Period));
            float GetRise(int i) => (GetPlace(i, Time) - GetPlace(i, Time - deltaTime)).y / deltaTime;
            move = () =>
            {
                for (int i = 0; i < Count; i++)
                {
                    if (platforms[i] != null)
                    {
                        platforms[i].MoveTo(GetPlace(i, Time), Quaternion.identity);
                    }
                }
            };
            Physics.SyncTransforms();

            for (int k = 0; k < 70; k++)
            {
                foreach (CharacterMover mover in movers)
                {
                    if (random(0f, 1f) < 0.16f)
                    {
                        mover.MoveInput = random(0f, 1f) < 0.5f ? Vector3.zero : new Vector3(random(-1f, 1f), 0f, random(-1f, 1f)).normalized;
                    }

                    if (random(0f, 1f) < 0.08f)
                    {
                        mover.AddImpulse(new(random(-6f, 6f), -random(0f, 10f), random(-6f, 6f)));
                    }
                }

                int gone = (int)random(0f, 13.999f);
                bool isDestroyed = random(0f, 1f) < 0.5f;
                int whom = (int)random(0f, Movers - 0.001f);

                if (gone < Count && platforms[gone] != null)
                {
                    LetThrough(platforms[gone].GetComponent<Collider>(), movers[whom], isDestroyed ? "destroyed" : "ignored");
                }

                Step();

                for (int i = 0; i < Movers; i++)
                {
                    CharacterMover mover = movers[i];
                    MovementContact[] contacts = mover.Contacts.ToArray();
                    Vector3 speed = GetSpeedInWorld(mover);
                    places.Add(mover.Position);
                    places.Add(speed);

                    for (int p = 0; p < Count; p++)
                    {
                        bool isNear = platforms[p] != null && (platforms[p].transform.position - mover.Position).magnitude < 7f;
                        mayRise[i] = isNear ? Mathf.Max(mayRise[i], GetRise(p)) : mayRise[i];
                    }

                    // A face that leans may turn it up as well.
                    Assert.IsTrue(speed.y < mayRise[i] + MaxError || contacts.Any(contact => contact.Normal.y > MaxError), $"{seed}, {k}, {i}: thrown up, {speed.y} instead of {mayRise[i]}");
                    mayRise[i] = Mathf.Max(0f, speed.y);

                    foreach (MovementContact contact in contacts)
                    {
                        Assert.IsTrue(contact.Collider != wall || mover.Support != null || Vector3.Dot(speed, contact.Normal) > -MaxError, $"{seed}, {k}, {i}: goes into the wall");
                    }
                }
            }

            UnityEngine.Object.DestroyImmediate(floor.gameObject);
            UnityEngine.Object.DestroyImmediate(wall.gameObject);
            DestroyScene();
            return places;
        }

        /// <summary>The game moves the transform of a platform that rests, and another one joins in the same tick.</summary>
        [Test]
        public void PlatformMovedByItsTransform_StaysThere_WhenAnotherOneJoins([Values] bool isSynced, [Values(1, 4)] int ticksBefore, [Values] bool isTurned)
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(4f, 0.5f, 4f));
            Step(ticksBefore);
            platform.transform.SetPositionAndRotation(Vector3.right * 5f, Quaternion.Euler(0f, isTurned ? 30f : 0f, 0f));

            if (isSynced)
            {
                Physics.SyncTransforms();
            }

            CreatePlatform(Vector3.forward * 30f, new(4f, 0.5f, 4f));

            for (int i = 0; i < 4; i++)
            {
                Step();
                Assert.AreEqual(5f, platform.CaptureState().Position.x, 0.001f, $"{i}");
                Assert.AreEqual(5f, platform.GetComponent<Rigidbody>().position.x, 0.001f, $"{i}");
            }

            Assert.AreEqual(5f, platform.transform.position.x, 0.001f);
        }

        /// <summary>A platform on another one follows an object on that. Where a third one joins, it goes on as before.</summary>
        [Test]
        public void PlatformWithASourceOnAnotherOne_GoesOnAsBefore_WhenAThirdOneJoins([Values] bool isDrawn, [Values] bool joins)
        {
            MovingPlatform mount = CreatePlatform(Vector3.zero, new(8f, 0.5f, 8f));
            MovingPlatform rider = CreatePlatform(new(1f, 1f, 0f), new(2f, 0.5f, 2f));
            rider.transform.SetParent(mount.transform, true);
            Transform source = new GameObject("Source").transform;
            source.SetParent(mount.transform, false);
            source.localPosition = new(1f, 1f, 0f);
            rider.Source = source;
            Physics.SyncTransforms();

            for (int i = 1; i <= 12; i++)
            {
                if (joins && i == 7)
                {
                    CreatePlatform(Vector3.forward * 40f, new(4f, 0.5f, 4f));
                }

                mount.MoveTo(Vector3.right * (0.2f * i), Quaternion.identity);
                MovementRunner.Step(PhysicsScene, deltaTime, isDrawn);
                Assert.AreEqual(0.2f * i + 1f, rider.CaptureState().Position.x, 0.001f, $"{i}");
            }
        }

        /// <summary>From a pool: what the game has set for the masses of the body is there again when it is let go of.</summary>
        [Test]
        public void SwitchedOff_GivesTheMassesBack([Values] bool isCharacter)
        {
            Vector3 center = new(0.1f, 0.2f, 0.3f);
            Quaternion turn = Quaternion.Euler(0f, 20f, 0f);
            Behaviour it = isCharacter ? CreateMover(Vector3.zero) : CreatePlatform(Vector3.zero, new(4f, 0.5f, 4f));
            Rigidbody body = it.GetComponent<Rigidbody>();
            Step(2);
            it.enabled = false;
            body.isKinematic = false;
            body.centerOfMass = center;
            body.inertiaTensorRotation = turn;
            body.isKinematic = true;
            it.enabled = true;
            Step(2);
            Assert.AreEqual(0f, body.centerOfMass.magnitude, 0.0001f, "setup");
            it.enabled = false;
            body.isKinematic = false;
            TestAssert.AreEqual(center, body.centerOfMass, "center", 0.0001f);
            Assert.Less(Quaternion.Angle(turn, body.inertiaTensorRotation), 0.1f);
            Assert.IsFalse(body.automaticCenterOfMass);
        }
    }
}
