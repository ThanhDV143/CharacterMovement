using System;
using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Who leaves a platform goes on with its speed, who comes down on one takes that over, and what a landing tells.</summary>
    public sealed partial class LeavingAndLandingTests : PhysicsSceneTestBase
    {
        private const float MaxError = 0.05f;

        // A layer that the characters here go through.
        private const int Unseen = 5;
        private static readonly Vector3 Gravity = new(0f, -20f, 0f);

        private readonly List<GameObject> created = new();
        private float deltaTime;
        private int tick;
        private Action move;

        [SetUp]
        public void SetUp()
        {
            MovementRunner.AutoSimulate = false;
            deltaTime = 0.02f;
            tick = 0;
            move = null;
        }

        [TearDown]
        public void TearDown()
        {
            MovementRunner.AutoSimulate = true;
            created.ForEach(UnityEngine.Object.DestroyImmediate);
            created.Clear();
        }

        private float Time => tick * deltaTime;

        private GameObject Create(string name, Vector3 at)
        {
            GameObject go = new(name);
            go.SetActive(false);
            created.Add(go);
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.position = at;
            return go;
        }

        /// <summary>Its top is at that height.</summary>
        private MovingPlatform CreatePlatform(Vector3 at, Vector3 size)
        {
            GameObject go = Create("Platform", at);
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.center = Vector3.down * (0.5f * size.y);
            MovingPlatform platform = go.AddComponent<MovingPlatform>();
            go.SetActive(true);
            return platform;
        }

        private CharacterMover CreateMover(Vector3 at, bool isKept = true)
        {
            GameObject go = Create("Mover", at);
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.center = new(0f, 0.9f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            JsonUtility.FromJsonOverwrite($"{{\"motorSettings\":{{\"CollisionMask\":{{\"m_Bits\":{~(1 << Unseen)}}}}},\"locomotionSettings\":{{\"KeepPlatformVelocity\":{(isKept ? "true" : "false")}}}}}", mover);
            go.SetActive(true);
            return mover;
        }

        private static void LetThrough(Collider ground, CharacterMover mover, string way)
        {
            switch (way)
            {
                case "disabled": ground.enabled = false; break;
                case "inactive": ground.gameObject.SetActive(false); break;
                case "destroyed": UnityEngine.Object.DestroyImmediate(ground.gameObject); break;
                case "trigger": ground.isTrigger = true; break;
                case "layer": ground.gameObject.layer = Unseen; break;
                case "ignored": Physics.IgnoreCollision(mover.GetComponent<Collider>(), ground); break;
                default: throw new ArgumentException(way);
            }
        }

        /// <summary>By how much more the ground takes somebody along in each tick, and by how much less where it stands still again.</summary>
        private float Grip => 40f * deltaTime;

        /// <summary>What a platform has given it so far.</summary>
        private static Vector3 GetGiven(CharacterMover mover) => mover.CaptureState().Simulation.GivenVelocity;

        /// <summary>What it still has of a platform beyond that of the ground below.</summary>
        private static Vector3 GetSlide(in CharacterState state) => state.Simulation.GivenVelocity - state.Simulation.GroundVelocity;

        /// <summary>Nothing leads it on any more: what it had been given is braked like anything that slides on the ground, and never leads back.</summary>
        private void AssertSlidesOut(ref Vector3 given, Vector3 now, string label)
        {
            given = Vector3.MoveTowards(given, Vector3.zero, Grip);
            TestAssert.AreEqual(given, now, label, 0.02f);
        }

        private void Step(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                tick++;
                move?.Invoke();
                MovementRunner.Step(PhysicsScene, deltaTime);
            }
        }

        private void StepUntil(Func<bool> isDone, float seconds = 3f)
        {
            for (float end = Time + seconds; !isDone();)
            {
                Assert.Less(Time, end, "setup: nothing happened");
                Step();
            }
        }

        /// <summary>Where a platform goes, and how fast a point of it is.</summary>
        private static (Func<float, Pose> pose, Func<Vector3, Vector3> velocity) GetWay(string way)
        {
            Vector3 straight = way switch { "train" => Vector3.right * 10f, "up" => Vector3.up * 3f, "down" => Vector3.down * 3f, _ => Vector3.zero };

            return way == "table"
                ? (time => new Pose(Vector3.zero, Quaternion.Euler(0f, 90f * time, 0f)), at => Vector3.Cross(Vector3.up, at) * (0.5f * Mathf.PI))
                : (time => new Pose(straight * time, Quaternion.identity), _ => straight);
        }

        [Test, Pairwise]
        public void Speed_IsKept([Values("train", "table", "up", "down")] string way, [Values] bool jumps, [Values(30, 50, 120)] int rate)
        {
            deltaTime = 1f / rate;
            Vector3 still = Vector3.back * 100f;
            Vector3 size = new(5f, 1f, 5f);
            MovingPlatform platform = CreatePlatform(Vector3.zero, size);
            CreatePlatform(still, size);
            Vector3 at = new(0f, 0f, 2f);
            CharacterMover mover = CreateMover(at);
            CharacterMover other = CreateMover(still + at);
            (Func<float, Pose> pose, Func<Vector3, Vector3> velocity) = GetWay(way);
            move = () => platform.MoveTo(pose(Time).position, pose(Time).rotation);
            Step(rate / 2);
            Assert.IsTrue(mover.IsGrounded && other.IsGrounded, "setup");

            foreach (CharacterMover one in new[] { mover, other })
            {
                one.MoveInput = jumps ? Vector3.zero : way == "table" ? mover.Position.normalized : Vector3.forward;

                if (jumps)
                {
                    one.Jump();
                }
            }

            // How it leaves a platform that stands still.
            Vector3 own = Vector3.zero;
            Vector3 total = Vector3.zero;
            Vector3 next = Vector3.zero;
            Vector3 expected = Vector3.zero;

            for (int i = 0; i < rate && (own == Vector3.zero || next == Vector3.zero); i++)
            {
                Vector3 takeoff = Quaternion.Euler(0f, way == "table" ? 90f * deltaTime : 0f, 0f) * mover.Position;
                Step();
                own = own == Vector3.zero && !other.IsGrounded ? other.Velocity : own;
                next = total != Vector3.zero && next == Vector3.zero ? mover.Velocity : next;

                if (total == Vector3.zero && !mover.IsGrounded)
                {
                    total = mover.Velocity;
                    expected = velocity(takeoff);
                    TestAssert.AreEqual(total, mover.LastResult.ResolvedVelocity, "result", 0f);
                }
            }

            Assert.AreNotEqual(Vector3.zero, own, "setup");
            expected.y = jumps ? Mathf.Max(0f, expected.y) : expected.y;
            TestAssert.AreEqual(own + expected, total, "velocity", MaxError);

            // And then falls like anything else.
            TestAssert.AreEqual(total + Gravity * deltaTime, next, "next tick", 1e-3f);
        }

        /// <summary>What counts is where it took off, not how far it got in that tick.</summary>
        [Test]
        public void Jump_WhileItRunsOutwards_OnATable([Values(30, 50, 120)] int rate)
        {
            deltaTime = 1f / rate;
            MovingPlatform table = CreatePlatform(Vector3.zero, new(8f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.right * 0.5f);
            (Func<float, Pose> pose, Func<Vector3, Vector3> velocity) = GetWay("table");
            move = () =>
            {
                table.MoveTo(Vector3.zero, pose(Time).rotation);
                mover.MoveInput = mover.Position.normalized;
            };
            StepUntil(() => mover.Position.magnitude > 2f);
            Vector3 takeoff = Quaternion.Euler(0f, 90f * deltaTime, 0f) * mover.Position;
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped, "setup");
            TestAssert.AreEqual(mover.MoveInput * 4f + velocity(takeoff), Vector3.ProjectOnPlane(mover.Velocity, Vector3.up), "velocity", MaxError);
        }

        [Test, Pairwise]
        public void Jump_LandsAsOnAPlatformThatStandsStill([Values("train", "up", "down")] string way, [Values(0f, 1f, -1f)] float input, [Values(30, 50, 120)] int rate)
        {
            deltaTime = 1f / rate;
            Vector3 still = Vector3.back * 100f;
            Vector3 size = new(30f, 1f, 6f);
            MovingPlatform platform = CreatePlatform(Vector3.zero, size);
            CreatePlatform(still, size);
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(still);
            Func<float, Pose> pose = GetWay(way).pose;
            move = () => platform.MoveTo(pose(Time).position, Quaternion.identity);
            mover.MoveInput = other.MoveInput = Vector3.right * input;
            Step(rate / 2);
            Assert.IsTrue(mover.IsGrounded, "setup");
            float ahead = other.Position.x - mover.Position.x + pose(Time).position.x;
            mover.Jump();
            other.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped && other.LastResult.Jumped, "setup");
            float before = mover.Position.x;
            float start = Time;

            // On a lift the way through the air is shorter or longer.
            if (way == "train")
            {
                for (int i = 0; i < rate; i++)
                {
                    TestAssert.AreEqual(other.Position - still, mover.Position - pose(Time).position + Vector3.right * ahead, $"place, {i}", 0.01f);
                    TestAssert.AreEqual(other.Velocity + (mover.IsGrounded ? Vector3.zero : Vector3.right * 10f), mover.Velocity, $"velocity, {i}", 0.01f);
                    Step();
                }
            }
            else
            {
                StepUntil(() => mover.IsGrounded);
                Assert.AreEqual(before + input * 4f * (Time - start), mover.Position.x, 0.02f);
                Assert.AreEqual(input * 4f, mover.Velocity.x, 0.01f);
            }

            Assert.IsTrue(mover.IsGrounded);
        }

        /// <summary>Its walls go along, so nobody inside may notice the ride.</summary>
        [Test]
        public void Jump_WithinAWagon([Values(-1f, 1f)] float side, [Values(30, 50, 120)] int rate)
        {
            deltaTime = 1f / rate;
            MovingPlatform wagon = CreatePlatform(Vector3.zero, new(8f, 1f, 4f));

            foreach (float x in new[] { -4f, 4f })
            {
                BoxCollider wall = wagon.gameObject.AddComponent<BoxCollider>();
                wall.center = new(x, 2f, 0f);
                wall.size = new(1f, 4f, 4f);
            }

            CharacterMover mover = CreateMover(new(side * 3.05f, 0f, 0f));
            move = () => wagon.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(10);
            float place = mover.Position.x - 10f * Time;
            mover.Jump();

            for (int i = 0; i < rate; i++)
            {
                Step();
                Assert.AreEqual(place, mover.Position.x - 10f * Time, 0.01f, $"{i}");
            }

            Assert.IsTrue(mover.IsGrounded);
        }

        [Test]
        public void Lift_ThatRisesFasterThanAJump([Values(5f, 10f)] float speed)
        {
            MovingPlatform lift = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => lift.MoveTo(Vector3.up * (speed * Time), Quaternion.identity);
            Step(5);
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped);
            float highest = 0f;
            int landings = 0;

            for (int i = 0; i < 60; i++)
            {
                bool stood = mover.IsGrounded;
                Step();
                landings += mover.IsGrounded && !stood ? 1 : 0;
                highest = Mathf.Max(highest, mover.Position.y - speed * Time);
            }

            Assert.AreEqual(1.2f, highest, 0.05f);
            Assert.AreEqual(1, landings);
            Assert.IsTrue(mover.IsGrounded);
            Assert.AreEqual(0f, mover.Velocity.magnitude, 1e-3f);
        }

        /// <summary>The rise that the lift has left it is not a jump of its own.</summary>
        [Test]
        public void LateJump_OffALiftThatRises_GetsItsSpeedOnce()
        {
            MovingPlatform lift = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(new(2f, 0f, 0f));
            mover.MoveInput = Vector3.right;
            move = () => lift.MoveTo(Vector3.up * (3f * Time), Quaternion.identity);
            Step(5);
            StepUntil(() => !mover.IsGrounded);
            Step(2);
            Assert.Greater(mover.Velocity.y, 1f, "setup");
            float rise = mover.Velocity.y;
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped);
            Assert.AreEqual(rise + Mathf.Sqrt(2f * 20f * 1.2f), mover.Velocity.y, 0.5f * 20f * deltaTime + 0.01f);
        }

        [Test]
        public void Wall_TakesItAway()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CreateBox(new(6f, 0f, 0f), new(1f, 6f, 20f));
            CharacterMover mover = CreateMover(new(1f, 0f, 0f));
            move = () => train.MoveTo(Vector3.right * Mathf.Min(2f, 10f * Time), Quaternion.identity);
            Step(5);
            mover.Jump();
            StepUntil(() => mover.Contacts.Length > 0);
            Assert.AreEqual(0f, mover.Velocity.x, 0.01f);
            Assert.AreEqual(0f, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f);
            mover.MoveInput = Vector3.left;
            Step(5);
            Assert.AreEqual(-15f * 5f * deltaTime, mover.Velocity.x, 0.05f);
        }

        [Test]
        public void Nothing_IsKept([Values("off", "teleported", "frozen")] string why)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero, why != "off");
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(10);
            Assert.AreEqual(10f, mover.PlatformVelocity.x, 0.01f, "setup");

            switch (why)
            {
                case "off":
                    mover.Jump();
                    break;

                case "teleported":
                    mover.Teleport(mover.Position + Vector3.up * 3f);
                    break;

                case "frozen":
                    mover.Frozen = true;
                    move = () => train.gameObject.SetActive(false);
                    break;
            }

            Step();
            Assert.AreEqual(0f, mover.Velocity.x, 0.01f);
            Assert.AreEqual(Vector3.zero, mover.CaptureState().Simulation.GivenVelocity);
        }

        /// <summary>A phase that does not keep the ground is like a jump: it goes on with the speed of the train, unless it is to drop all speed.</summary>
        [Test]
        public void Phase_ThatLeavesTheTrain_KeepsItsSpeed([Values] bool dropsAll)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(10);
            VelocityPhase phase = new(Vector3.up, 5f, 0.2f, 0f, entryVelocity: dropsAll ? EntryVelocity.Drop : EntryVelocity.Keep, keepsGround: false);
            Assert.IsTrue(mover.TryBeginPhase(phase, 1, out _), "setup");

            for (int i = 0; i < 5; i++)
            {
                Step();
                TestAssert.AreEqual(new(dropsAll ? 0f : 10f, 5f, 0f), mover.Velocity, $"{i}", 0.01f);
            }
        }

        [Test]
        public void StillGround_BrakesWhatTheTrainHasGiven()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(10);
            CreateBox(new(mover.Position.x, -0.55f, 5f), new(40f, 1f, 5f));
            Physics.SyncTransforms();
            mover.MoveInput = Vector3.forward;
            StepUntil(() => mover.Support is BoxCollider box && box.attachedRigidbody == null);
            float given = GetGiven(mover).x;
            Assert.Greater(given, 9f, "setup");

            for (int i = 0; i < 14; i++)
            {
                given = Mathf.MoveTowards(given, 0f, Grip);
                Step();
                Assert.AreEqual(given, mover.Velocity.x, 0.01f, $"{i}");
            }

            Assert.AreEqual(Vector3.zero, GetGiven(mover));
        }

        /// <summary>Who is put on a platform goes along at once, who comes from elsewhere has to brake first.</summary>
        [Test]
        public void Landing_OnATrain([Values] bool isPutThere)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 5f));
            CreateMover(new(0f, 50f, 0f)).Frozen = true;
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(5);
            CharacterMover mover = CreateMover(new(1f, isPutThere ? 0f : 1f, 0f));
            StepUntil(() => mover.IsGrounded);
            Assert.AreEqual(isPutThere ? 0f : -10f, mover.Velocity.x, 0.5f);
            float place = mover.Position.x - 10f * Time;
            Step(50);
            Assert.AreEqual(isPutThere ? 0f : -10f * 10f / (2f * 40f), mover.Position.x - 10f * Time - place, 0.2f);
            Assert.AreEqual(0f, mover.Velocity.x, 1e-3f);
            Assert.AreEqual(10f, mover.PlatformVelocity.x, 0.01f);
        }

        /// <summary>The phase itself says how fast it goes along its way, the platform still counts aside of that.</summary>
        [Test]
        public void Dash_OffATrain()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(20f, 1f, 5f));
            CharacterMover mover = CreateMover(new(0f, 0f, 2f));
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(5);
            mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 8f, 0.3f, 2f), 1, out int id);
            StepUntil(() => !mover.IsGrounded);
            Assert.AreEqual(id, mover.ActivePhaseId, "setup");
            TestAssert.AreEqual(new Vector3(10f, 0f, 8f), Vector3.ProjectOnPlane(mover.Velocity, Vector3.up), "during", MaxError);
            StepUntil(() => mover.ActivePhaseId == 0);
            TestAssert.AreEqual(new Vector3(10f, 0f, 2f), Vector3.ProjectOnPlane(mover.Velocity, Vector3.up), "after", MaxError);
        }

        /// <summary>A push forward in the same tick does not hide what the wall takes.</summary>
        [Test]
        public void Wall_TakesItAway_AlsoFromWhoIsPushedIntoIt()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(new(1f, 0f, 0f));
            mover.MoveSpeed = 10f;
            move = () => train.MoveTo(Vector3.right * Mathf.Min(2f, 10f * Time), Quaternion.identity);
            Step(5);
            mover.Jump();
            Step(5);
            mover.Gravity = Vector3.zero;

            // It steers against the speed of the train until it stands still, and goes on with that.
            mover.MoveInput = Vector3.left;
            StepUntil(() => mover.Velocity.x < 1e-3f);
            CreateBox(new(mover.Position.x + 2f, mover.Position.y, 0f), new(1f, 60f, 20f));
            mover.AddImpulse(Vector3.right * 100f);
            Step();
            Assert.Greater(mover.Contacts.Length, 0, "setup");
            Assert.AreEqual(0f, mover.Velocity.x, 0.01f);
            Assert.AreEqual(0f, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f);
        }

        /// <summary>The rise of the lift is gone then, so it is not left out when a late jump is asked for.</summary>
        [Test]
        public void Dash_ThatDropsTheRise_ForgetsThatOfTheLift()
        {
            MovingPlatform lift = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => lift.MoveTo(new Vector3(5f, 3f, 0f) * Time, Quaternion.identity);
            Step(5);
            mover.Jump();
            Step(2);
            TestAssert.AreEqual(new Vector3(5f, 3f, 0f), mover.CaptureState().Simulation.GivenVelocity, "setup", 0.01f);
            mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 10f, 0.1f, 10f, entryVelocity: EntryVelocity.DropVertical), 1, out _);
            Step();
            TestAssert.AreEqual(Vector3.right * 5f, mover.CaptureState().Simulation.GivenVelocity, "kept", 0.01f);
        }

        /// <summary>It takes only what goes into it, also from who steers back.</summary>
        [Test]
        public void Wall_LeavesTheSpeedAlongIt([Values(0f, -1f)] float input)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CreateBox(new(5f, 0f, 0f), new(1f, 6f, 60f));
            CharacterMover mover = CreateMover(new(1f, 0f, 0f));
            move = () => train.MoveTo(new Vector3(1f, 0f, 1f) * Mathf.Min(2f, 10f * Time), Quaternion.identity);
            mover.MoveInput = Vector3.right * input;
            Step(5);
            mover.Jump();
            StepUntil(() => mover.Contacts.Length > 0);
            Vector3 kept = mover.CaptureState().Simulation.GivenVelocity;
            Assert.AreEqual(0f, kept.x, 0.01f);
            Assert.AreEqual(10f, kept.z, 0.01f);
            Step(5);
            Assert.AreEqual(10f, mover.Velocity.z, 0.01f);
            Assert.AreEqual(15f * 5f * deltaTime * input, mover.Velocity.x, 0.05f);
        }

        [Test]
        public void Dash_ThatDropsTheSpeed_DoesNotGiveItBack([Values(EntryVelocity.Drop, EntryVelocity.Keep)] EntryVelocity entry)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(20f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(5);
            mover.Jump();
            Step(2);
            mover.TryBeginPhase(new VelocityPhase(Vector3.right, 20f, 0.1f, 20f, entryVelocity: entry), 1, out _);
            StepUntil(() => mover.ActivePhaseId == 0);
            Assert.AreEqual(Vector3.zero, Vector3.ProjectOnPlane(mover.CaptureState().Simulation.GivenVelocity, Vector3.up));
        }

        // ---------------------------------------------------------------- landing

        /// <summary>The train goes on below it. Then it jumps with the speed that it really had.</summary>
        [Test]
        public void Jump_WhileABarrierHoldsIt()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(60f, 1f, 5f));
            CreateBox(new(1.5f, 0.35f, 0f), new(0.5f, 0.6f, 20f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (5f * Time), Quaternion.identity);
            Step(40);
            Assert.IsTrue(mover.IsGrounded, "setup");
            float place = mover.Position.x;
            Assert.Less(place, 1f, "setup");
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped, "setup");
            Assert.AreEqual(0f, mover.Velocity.x, 0.05f);
            Step(15);
            Assert.AreEqual(place, mover.Position.x, 0.05f);
        }

        /// <summary>The ground in between ends what it had from the train, also when it jumps on in the same tick.</summary>
        [Test]
        public void Jump_FromTheGroundThatALiftBrings_ForgetsTheTrain()
        {
            int both = 0;

            for (int i = 0; i < 20; i++)
            {
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                MovingPlatform train = CreatePlatform(at, new(5f, 1f, 5f));
                MovingPlatform lift = CreatePlatform(at + new Vector3(16f, -1f - 0.02f * i, 0f), new(26f, 0.5f, 5f));
                CharacterMover mover = CreateMover(at);
                move = () =>
                {
                    float time = Time - from;
                    train.MoveTo(at + Vector3.right * (10f * Mathf.Min(time, 0.2f)), Quaternion.identity);
                    lift.MoveTo(at + new Vector3(16f, -1f - 0.02f * i + 3f * Mathf.Max(0f, time - 0.3f), 0f), Quaternion.identity);
                };
                Step(5);
                mover.MoveInput = Vector3.zero;
                mover.Jump();
                Step();
                Assert.IsTrue(mover.LastResult.Jumped, "setup");
                Assert.AreEqual(10f, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f, "setup");

                do
                {
                    mover.Jump();
                    Step();
                }
                while (!mover.LastResult.Jumped && Time - from < 3f);

                Assert.IsTrue(mover.LastResult.Jumped, "setup");
                both += mover.LastResult.Landed ? 1 : 0;
                Assert.AreEqual(10f - Grip, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f, $"{i}");
            }

            Assert.Greater(both, 0, "setup");
        }

        /// <summary>Nothing has taken it along yet, so nothing may pull it along in the air.</summary>
        [Test]
        public void Jump_FromATrainThatArrives_StaysWhereItIs()
        {
            int both = 0;

            for (int i = 0; i < 20; i++)
            {
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                MovingPlatform train = CreatePlatform(at, new(60f, 1f, 5f));
                CharacterMover mover = CreateMover(at + Vector3.up * (1f + 0.01f * i));
                move = () => train.MoveTo(at + new Vector3(10f, 5f, 0f) * (Time - from), Quaternion.identity);

                do
                {
                    mover.Jump();
                    Step();
                }
                while (!mover.LastResult.Jumped && Time - from < 2f);

                Assert.IsTrue(mover.LastResult.Jumped, "setup");

                if (mover.LastResult.Landed)
                {
                    both++;
                    Assert.AreEqual(Grip, mover.Velocity.x, 0.01f, $"{i}");
                    Step(5);
                    Assert.AreEqual(Grip, mover.Velocity.x, 0.01f, $"{i}");
                }
            }

            Assert.Greater(both, 0, "setup");
        }

        [Test]
        public void Teleport_FromAContactRule_LeavesTheSpeedBehind()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(60f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(Vector3.right * 1.5f);
            bool isGone = false;
            mover.ContactRule = _ =>
            {
                if (!isGone)
                {
                    mover.Teleport(new(0f, 30f, 0f));
                    isGone = true;
                }

                return CharacterContact.Block;
            };
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            mover.MoveInput = Vector3.right;
            StepUntil(() => isGone);
            Assert.AreEqual(Vector3.zero, mover.Velocity);
            Assert.AreEqual(Vector3.zero, mover.CaptureState().Simulation.GivenVelocity);
            Assert.IsTrue(other.IsGrounded);
        }

        /// <summary>A dash that does not keep the ground goes straight on, also where it comes down on a train. That takes along one that does, tick by tick.</summary>
        [Test]
        public void Dash_OntoATrain_StaysOnItsWay([Values] bool keepsGround)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(60f, 1f, 60f));
            CharacterMover mover = CreateMover(Vector3.up * 0.3f);
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 8f, 1f, 0f, GravityMode.Apply, keepsGround: keepsGround), 1, out int id);
            StepUntil(() => mover.LastResult.Landed);
            Assert.AreEqual(id, mover.ActivePhaseId, "setup");
            float place = mover.Position.x;
            Assert.AreEqual(keepsGround ? -10f : 0f, mover.Velocity.x, 0.01f);
            Step(5);
            Assert.AreEqual(id, mover.ActivePhaseId, "setup");
            Assert.AreEqual(place + (keepsGround ? 15f * Grip * deltaTime : 0f), mover.Position.x, 0.01f);
        }

        /// <summary>What counts is how it moved in the tick in which it came down, not whether the dash is over after that.</summary>
        [Test]
        public void Dash_OntoATrain_ThatEndsAsItComesDown()
        {
            int together = 0;

            for (int i = 1; i < 16; i++)
            {
                Vector3 at = Vector3.forward * (100f * i);
                float from = Time;
                MovingPlatform train = CreatePlatform(at, new(60f, 1f, 60f));
                CharacterMover mover = CreateMover(at + Vector3.up * 0.3f);
                move = () => train.MoveTo(at + Vector3.right * (10f * (Time - from)), Quaternion.identity);
                mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 8f, i * deltaTime, 0f, GravityMode.Apply, keepsGround: false), 1, out _);
                bool wasDashing = true;

                while (!mover.LastResult.Landed)
                {
                    Assert.Less(Time - from, 2f, "setup");
                    wasDashing = mover.ActivePhaseId != 0;
                    Step();
                }

                together += wasDashing && mover.ActivePhaseId == 0 ? 1 : 0;
                Assert.AreEqual(wasDashing ? 0f : -10f, mover.Velocity.x, 0.01f, $"{i}");
            }

            Assert.AreEqual(1, together, "setup");
        }

        /// <summary>The lintel has held it down, so it has nothing of the rise.</summary>
        [Test]
        public void Lift_BelowALintel_GivesNoRise()
        {
            int held = 0;

            for (int i = 0; i < 60; i++)
            {
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(4f, 1f, 4f));
                CharacterMover mover = CreateMover(at + Vector3.right * (0.8f + 0.02f * i));
                CreateBox(at + new Vector3(0f, 3.3f, 0f), new(4.6f, 1f, 4f));
                move = () => lift.MoveTo(at + Vector3.up * (5f * (Time - from)), Quaternion.identity);
                mover.MoveInput = Vector3.right;

                while (mover.IsGrounded || Time == from)
                {
                    Assert.Less(Time - from, 2f, "setup");
                    float before = mover.Position.y;
                    Step();
                    float rise = (mover.Position.y - before) / deltaTime;

                    if (!mover.IsGrounded && rise < 2f && mover.Support == null)
                    {
                        held++;
                        Assert.Less(mover.Velocity.y, 2f + 0.5f, $"{i}");
                    }
                }
            }

            Assert.Greater(held, 0, "setup");
        }

        /// <summary>The lift presses it against a ceiling until it slips out, over the edge of the lift. How far that takes it in one tick is not the speed of the lift.</summary>
        [Test]
        public void Lift_ThatPressesItOutOfAGap_DoesNotShootIt([Values(2f, 5f, 9f)] float rise, [Values(0f, 3f)] float aside)
        {
            Vector3 speed = new(aside, rise, 0f);
            int pressedOut = 0;

            for (int i = 0; i < 40; i++)
            {
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(4f, 1f, 4f));
                CharacterMover mover = CreateMover(at + 1.7f * Vector3.right);
                CreateBox(at + new Vector3(-0.2f + 0.02f * i, 2.5f, 0f), new(4f, 1f, 4f));
                move = () => lift.MoveTo(at + speed * (Time - from), Quaternion.identity);
                bool isOut = false;

                for (int j = 0; j < 40; j++)
                {
                    Step();
                    isOut |= mover.LastResult.ActualDisplacement.magnitude / deltaTime > 2f * speed.magnitude;
                    Assert.Less(mover.CaptureState().Simulation.GivenVelocity.magnitude, speed.magnitude + MaxError, $"{i}, tick {j}");
                    Assert.Less(Vector3.ProjectOnPlane(mover.Velocity, Vector3.up).magnitude, speed.magnitude + MaxError, $"{i}, tick {j}");
                }

                pressedOut += isOut ? 1 : 0;
            }

            Assert.Greater(pressedOut, 0, "setup");
        }

        /// <summary>The dash drops what it had before. What the train gives it later stays, also after its end.</summary>
        [Test]
        public void Dash_OffATrain_ThatDropsTheSpeedBefore()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(20f, 1f, 5f));
            CharacterMover mover = CreateMover(new(0f, 0f, 2.3f));
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            Step(5);
            mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 8f, 0.3f, 0f, entryVelocity: EntryVelocity.Drop), 1, out _);
            StepUntil(() => !mover.IsGrounded);
            Assert.AreNotEqual(0, mover.ActivePhaseId, "setup");
            StepUntil(() => mover.ActivePhaseId == 0);
            Step(5);
            Assert.AreEqual(10f, mover.Velocity.x, 0.01f);
        }

        /// <summary>A dash that ends at once leaves it at rest in the air for a tick.</summary>
        [Test]
        public void Landing_AfterRestingInTheAir()
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(60f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            move = () => train.MoveTo(Vector3.right * (10f * Time), Quaternion.identity);
            mover.Frozen = true;
            Step(2);
            mover.Frozen = false;
            StepUntil(() => mover.IsGrounded);
            Assert.IsTrue(mover.LastResult.Landed);
            train.Teleport(Vector3.up * 0.002f, Quaternion.identity);
            mover.Teleport(Vector3.up * 0.01f);
            Step();
            Assert.IsTrue(mover.IsGrounded, "setup");
            Assert.IsFalse(mover.LastResult.Landed, "it was put there");
            CharacterState state = mover.CaptureState();
            Assert.IsFalse(state.IsPutThere);
            state.Simulation.HasSupport = false;
            state.Simulation.Motor.Position += Vector3.up * 0.008f;
            mover.RestoreState(state);
            Assert.AreEqual(Vector3.zero, mover.Velocity, "setup");
            Step();
            Assert.IsTrue(mover.LastResult.Landed);
        }

        /// <summary>At rest in the air is in the air, too.</summary>
        [Test]
        public void Landing_AfterAPushDown_FromRest()
        {
            CreateBox(new(0f, -0.5f, 0f), new(10f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.25f);
            mover.Gravity = Vector3.zero;
            Step(3);
            mover.AddImpulse(Vector3.down * 20f);
            Step();
            Assert.IsTrue(mover.IsGrounded, "setup");
            Assert.IsTrue(mover.LastResult.Landed);
            Assert.AreEqual(20f, mover.LastResult.LandingSpeed, MaxError);
        }

        /// <summary>Put into the air and pushed down at once, it hits the ground like anyone who falls. Put on the ground it does not.</summary>
        [Test]
        public void Landing_AfterATeleport_WithAPushDown([Values] bool isImpulse, [Values(0f, 0.25f)] float height)
        {
            deltaTime = 1f / 30f;
            CreateBox(new(0f, -0.5f, 0f), new(10f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 5f);
            Step(3);
            mover.Teleport(Vector3.up * height);

            if (isImpulse)
            {
                mover.AddImpulse(Vector3.down * (250f * deltaTime));
            }
            else
            {
                mover.AddAcceleration(Vector3.down * 250f);
            }

            Step();
            Assert.IsTrue(mover.IsGrounded, "setup");
            Assert.AreEqual(height > 0f, mover.LastResult.Landed);
            Assert.AreEqual(height > 0f ? 9f : 0f, mover.LastResult.LandingSpeed, 0.5f);
        }

        /// <summary>The lift comes up to it, and the jump asked for before works at once.</summary>
        [Test]
        public void Jump_OffALift_InTheTickInWhichThatArrives()
        {
            int both = 0;

            for (int i = 0; i < 20; i++)
            {
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(10f, 1f, 10f));
                CharacterMover mover = CreateMover(at + Vector3.up * (1f + 0.01f * i));
                move = () => lift.MoveTo(at + Vector3.up * (5f * (Time - from)), Quaternion.identity);

                do
                {
                    mover.Jump();
                    Step();
                }
                while (!mover.LastResult.Jumped && Time - from < 2f);

                Assert.IsTrue(mover.LastResult.Jumped, "setup");
                Assert.AreEqual(5f + Mathf.Sqrt(2f * 20f * 1.2f), mover.Velocity.y, 0.5f * 20f * deltaTime + 0.01f, $"{i}");

                if (mover.LastResult.Landed)
                {
                    both++;
                    Assert.AreEqual(Mathf.Sqrt(25f + 2f * 20f * (1f + 0.01f * i)), mover.LastResult.LandingSpeed, 0.4f, $"{i}");
                }
            }

            Assert.Greater(both, 0, "setup");
        }

        private int CountLandings(CharacterMover mover, int ticks, out float speed)
        {
            int landings = 0;
            speed = 0f;

            for (int i = 0; i < ticks; i++)
            {
                bool stood = mover.IsGrounded;
                Step();
                Assert.AreEqual(!stood && mover.IsGrounded, mover.LastResult.Landed, $"{i}");

                if (mover.LastResult.Landed)
                {
                    landings++;
                    speed = mover.LastResult.LandingSpeed;
                }
                else
                {
                    Assert.AreEqual(0f, mover.LastResult.LandingSpeed);
                }
            }

            return landings;
        }

        /// <summary>Fast enough to be past the edge again when the tick ends.</summary>
        [Test]
        public void Landing_AtAnEdge_ThatItLeavesInTheSameTick([Values(-3f, 0f, 3f)] float rise)
        {
            int left = 0;

            for (int i = 0; i < 200; i++)
            {
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(4f, 1f, 4f));
                CharacterMover mover = CreateMover(at + new Vector3(-2f + 0.1f * (i % 40), 2f + 0.05f * (i / 40), 0f));
                mover.MoveSpeed = 30f;
                move = () => lift.MoveTo(at + Vector3.up * (rise * (Time - from)), Quaternion.identity);
                StepUntil(() => mover.Position.y - rise * (Time - from) < 0.4f);
                mover.AddImpulse(Vector3.right * 60f);
                mover.MoveInput = Vector3.right;
                float before = mover.Velocity.y;

                for (int j = 0; j < 5; j++)
                {
                    Step();

                    if (mover.LastResult.Landed)
                    {
                        break;
                    }
                }

                if (mover.LastResult.Landed && !mover.IsGrounded)
                {
                    left++;
                    Assert.AreEqual(rise - before, mover.LastResult.LandingSpeed, 2f, $"{i}");
                    Assert.AreEqual(rise, mover.Velocity.y, 0.5f, $"{i}");
                }
                else if (!mover.LastResult.Landed)
                {
                    Assert.Greater(mover.Position.x, at.x + 2f, $"{i}: it fell through or was not told");
                    Assert.Less(mover.Velocity.y, before, $"{i}: held up, but not told");
                }
            }

            Assert.Greater(left, 0, "setup");
        }

        /// <summary>From different heights, so that it comes down at any time of a tick.</summary>
        [Test, Pairwise]
        public void Landing_TellsTheSpeed([Values(-3f, 0f, 3f)] float rise, [Values(30, 50, 120)] int rate, [Values(0f, 1f)] float input, [Values] bool isKept)
        {
            deltaTime = 1f / rate;

            for (int i = 0; i < 12; i++)
            {
                float height = 1f + 0.13f * i;
                Vector3 at = Vector3.forward * (100f * i);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(30f, 1f, 30f));
                CharacterMover mover = CreateMover(at + Vector3.up * height, isKept);
                mover.MoveInput = Vector3.right * input;
                move = () => lift.MoveTo(at + Vector3.up * (rise * (Time - from)), Quaternion.identity);
                Assert.AreEqual(1, CountLandings(mover, 3 * rate / 2, out float speed));

                // Speeds hold in the middle of a tick, places at its end: when the fall begins, the lift is half a tick ahead.
                float way = height + 0.5f * rise * deltaTime;
                Assert.AreEqual(Mathf.Sqrt(rise * rise + 2f * 20f * way), speed, MaxError, $"{height}");
            }
        }

        [Test]
        public void Landing_IsToldOnce_AfterEachJump([Values(0f, 2f)] float width)
        {
            CreateBox(new(0f, -0.5f, 0f), new(200f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);

            for (int i = 0; i < 10; i++)
            {
                Step();
                Assert.IsTrue(mover.IsGrounded && !mover.LastResult.Landed, "it was put there");
            }

            mover.MoveInput = Vector3.right * width;

            for (int i = 0; i < 5; i++)
            {
                mover.Jump();
                Assert.AreEqual(1, CountLandings(mover, 60, out float speed));
                Assert.AreEqual(Mathf.Sqrt(2f * 20f * 1.2f), speed, 0.1f);
            }
        }

        /// <summary>A jump that is asked for just before the ground comes in the tick after the landing.</summary>
        [Test]
        public void Landing_ComesBeforeTheNextJump()
        {
            CreateBox(new(0f, -0.5f, 0f), new(10f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            int landedAt = 0;

            for (int i = 1; i < 60 && !mover.LastResult.Jumped; i++)
            {
                mover.Jump();
                Step();
                landedAt = mover.LastResult.Landed ? i : landedAt;
                Assert.IsTrue(!mover.LastResult.Jumped || i == landedAt + 1);
            }

            Assert.IsTrue(mover.LastResult.Jumped);
            Assert.Greater(landedAt, 0);
        }

        [Test]
        public void Landing_IsNotTold_OnStairs([Values(1f, -1f)] float direction, [Values(30, 50, 120)] int rate)
        {
            deltaTime = 1f / rate;

            for (int i = 0; i < 40; i++)
            {
                CreateBox(new(0.4f * i, 0.2f * i - 5f, 0f), new(0.4f, 10f, 4f));
            }

            CreateBox(new(-10f, -5f, 0f), new(19.6f, 10f, 4f));
            CreateBox(new(25.8f, 2.8f, 0f), new(19.6f, 10f, 4f));
            CharacterMover mover = CreateMover(direction > 0f ? new(-1f, 0f, 0f) : new(17f, 7.8f, 0f));
            Step(2);
            mover.MoveInput = Vector3.right * direction;
            Assert.AreEqual(0, CountLandings(mover, 5 * rate, out _));
            Assert.AreEqual(direction > 0f ? 7.8f : 0f, mover.Position.y, 0.05f);
        }

        [Test]
        public void Landing_IsPartOfTheState()
        {
            CreateBox(new(0f, -0.5f, 0f), new(10f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            StepUntil(() => mover.LastResult.Landed);
            CharacterState state = mover.CaptureState();
            float speed = mover.LastResult.LandingSpeed;
            Step();
            Assert.IsFalse(mover.LastResult.Landed);
            mover.RestoreState(state);
            Assert.IsTrue(mover.LastResult.Landed);
            Assert.AreEqual(speed, mover.LastResult.LandingSpeed);
        }

        /// <summary>The same numbers for the same seed, on every machine.</summary>
        private static Func<float, float, float> GetRandom(int seed)
        {
            System.Random random = new(seed);
            return (min, max) => min + (max - min) * (float)random.NextDouble();
        }

        private static float GetRandomTick(Func<float, float, float> random) => 1f / new[] { 30, 50, 120 }[(int)random(0f, 2.999f)];

        /// <summary>Told once, as fast as it is seen from the lift, and all the same when the ticks are played again.</summary>
        [Test]
        public void Landing_AtRandom([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);

            for (int i = 0; i < 16; i++)
            {
                deltaTime = GetRandomTick(random);
                Vector3 at = Vector3.forward * (32f * i);
                float height = random(0.6f, 2.5f);
                Vector3 velocity = new(random(-5f, 5f), random(-3f, 3f), 0f);
                MovingPlatform platform = CreatePlatform(at, new(24f, 1f, 20f));
                bool isKept = random(0f, 1f) < 0.5f;
                CharacterMover mover = CreateMover(at + Vector3.up * height, isKept);
                CharacterState first = mover.CaptureState();
                PlatformState firstOfPlatform = platform.CaptureState();
                List<CharacterState> states = new();
                int landings = 0;

                for (int j = 0; j < 2 * Mathf.CeilToInt(1.2f / deltaTime); j++)
                {
                    int now = j % Mathf.CeilToInt(1.2f / deltaTime);

                    if (j > 0 && now == 0)
                    {
                        platform.RestoreState(firstOfPlatform);
                        mover.RestoreState(first);
                    }

                    platform.MoveTo(at + velocity * ((now + 1) * deltaTime), Quaternion.identity);

                    // Not drawn: with transforms written, Unity rounds the places of the colliders anew.
                    MovementRunner.Step(PhysicsScene, deltaTime, false);
                    CharacterState state = mover.CaptureState();
                    string label = $"{i}, {j}";

                    if (now < j)
                    {
                        Assert.IsTrue(states[now].Simulation.Motor.Position.Equals(state.Simulation.Motor.Position), label);
                        Assert.IsTrue(states[now].Simulation.Velocity.Equals(state.Simulation.Velocity), label);
                        Assert.IsTrue(states[now].Simulation.GivenVelocity.Equals(state.Simulation.GivenVelocity), label);
                        Assert.IsTrue(states[now].Landed == state.Landed && states[now].LandingSpeed.Equals(state.LandingSpeed), label);
                        continue;
                    }

                    states.Add(state);

                    // Taken along tick by tick, or at once where nothing of that is kept.
                    float given = state.Simulation.GivenVelocity.x;
                    float expected = landings == 0 && !state.Landed ? 0f : isKept ? Mathf.MoveTowards(states[Mathf.Max(0, now - 1)].Simulation.GivenVelocity.x, velocity.x, 40f * deltaTime) : velocity.x;
                    Assert.That(given, Is.EqualTo(expected).Within(1e-3f).Or.EqualTo(state.Landed ? 0f : expected).Within(1e-3f), label);

                    if (state.Landed)
                    {
                        landings++;
                        Assert.AreEqual(Mathf.Sqrt(velocity.y * velocity.y + 40f * (height + 0.5f * velocity.y * deltaTime)), state.LandingSpeed, 0.06f, label);
                    }
                }

                Assert.AreEqual(1, landings, $"{i}");
            }
        }

        /// <summary>A ceiling stops all of the rise, also what a lift has given.</summary>
        [Test]
        public void Ceiling_TakesTheSpeedOfALift([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);

            for (int i = 0; i < 12; i++)
            {
                deltaTime = GetRandomTick(random);
                Vector3 at = Vector3.forward * (32f * i);
                float rise = random(1.5f, 4f);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(12f, 1f, 8f));
                CharacterMover mover = CreateMover(at);
                move = () => lift.MoveTo(at + Vector3.up * (rise * (Time - from)), Quaternion.identity);
                Step(5);
                Assert.IsTrue(mover.IsGrounded, "setup");
                BoxCollider ceiling = CreateBox(mover.Position + Vector3.up * (2.05f + rise * deltaTime + random(0.065f, 0.25f)), new(8f, 0.5f, 8f));
                mover.Jump();
                StepUntil(() => IsHeld(mover, ceiling), 0.3f);
                Assert.IsFalse(mover.IsGrounded, "setup");
                Assert.LessOrEqual(mover.Velocity.y, 1e-3f, $"{i}");
                Assert.AreEqual(0f, mover.CaptureState().Simulation.GivenVelocity.y, 1e-3f, $"{i}");
            }

            static bool IsHeld(CharacterMover mover, Collider by)
            {
                foreach (MovementContact contact in mover.Contacts)
                {
                    if (contact.Collider == by)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>What it keeps of the lift does not lead into a ceiling that slopes. It goes on along that.</summary>
        [Test]
        public void SlopedCeiling_TakesTheSpeedOfALift([Values(19, 2027, 98113)] int seed, [Values] bool hasBody)
        {
            Func<float, float, float> random = GetRandom(seed);

            for (int i = 0; i < 12; i++)
            {
                deltaTime = GetRandomTick(random);
                Vector3 at = Vector3.forward * (32f * i);
                float rise = random(1.5f, 4f);
                float from = Time;
                MovingPlatform lift = CreatePlatform(at, new(12f, 1f, 8f));
                CharacterMover mover = CreateMover(at);
                move = () => lift.MoveTo(at + Vector3.up * (rise * (Time - from)), Quaternion.identity);
                Step(5);
                Assert.IsTrue(mover.IsGrounded, "setup");
                Quaternion slope = Quaternion.AngleAxis(random(-180f, 180f), Vector3.up) * Quaternion.AngleAxis(random(10f, 60f), Vector3.forward);
                BoxCollider ceiling = CreateBox(mover.Position + Vector3.up * (2.2f + rise * deltaTime) + slope * new Vector3(0f, 0.25f, 0f), new(8f, 0.5f, 8f));
                ceiling.transform.rotation = slope;

                if (hasBody)
                {
                    ceiling.gameObject.AddComponent<Rigidbody>().isKinematic = true;
                }

                Physics.SyncTransforms();
                mover.Jump();
                Vector3 normal = Vector3.zero;
                StepUntil(() => TryGetNormal(mover, ceiling, out normal), 0.3f);
                Assert.Greater(Vector3.Dot(mover.Velocity, normal), -2e-3f, $"{i}");
                Assert.Greater(Vector3.Dot(mover.CaptureState().Simulation.GivenVelocity, normal), -2e-3f, $"{i}");
            }
        }

        /// <summary>That wall goes along with the train, so it takes nothing of its speed.</summary>
        [Test]
        public void WallOnATrain_LeavesTheSpeedOfTheTrain([Values(0f, 30f, -30f)] float slope)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 8f));
            BoxCollider wall = CreateBox(new(0.95f, 1.5f, 0f), new(0.5f, 6f, 8f));
            wall.transform.rotation = Quaternion.AngleAxis(slope, Vector3.forward);
            wall.transform.position = Quaternion.AngleAxis(slope, Vector3.forward) * new Vector3(0.75f, 0f, 0f) + Vector3.up;
            wall.transform.SetParent(train.transform, true);
            CharacterMover mover = CreateMover(new(-0.6f, 0f, 0f));
            Physics.SyncTransforms();
            move = () => train.MoveTo(Vector3.right * (Speed * (Time - from)), Quaternion.identity);
            mover.MoveInput = Vector3.right;
            StepUntil(() => TryGetNormal(mover, wall, out _), 1f);
            mover.Jump();
            Step();
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f);
        }

        /// <summary>A crate that the physics moves goes along as well, but one that stands still or comes along takes that speed.</summary>
        [Test]
        public void Crate_LeavesTheSpeedOfTheTrain_WhenItGoesAlong([Values(6f, 2f, 0f, -2f)] float speedOfCrate)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 8f));
            CharacterMover mover = CreateMover(new(-0.6f, 0f, 0f));
            move = () => train.MoveTo(Vector3.right * (Speed * (Time - from)), Quaternion.identity);
            Step(20);
            Assert.AreEqual(0f, mover.Velocity.x, 1e-3f, "setup");
            BoxCollider crate = CreateBox(mover.Position + new Vector3(0.77f, 2f, 0f), new(0.5f, 3f, 2f));
            Rigidbody body = crate.gameObject.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.mass = 1000f;
            body.AddForce(Vector3.right * speedOfCrate, ForceMode.VelocityChange);
            Physics.SyncTransforms();
            PhysicsScene.Simulate(1e-4f);
            Assert.AreEqual(speedOfCrate, body.GetPointVelocity(body.position).x, 1e-3f, "setup");
            mover.Jump();
            Step();
            Assert.IsTrue(TryGetNormal(mover, crate, out _), "setup");
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.AreEqual(Mathf.Max(0f, speedOfCrate), mover.CaptureState().Simulation.GivenVelocity.x, 0.3f);
        }

        /// <summary>Its face may also lean. It goes nowhere that the train does not go.</summary>
        [Test]
        public void LeaningCrate_ThatGoesAlong_LeavesTheSpeedOfTheTrain([Values(10f, 20f, 30f)] float lean)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 8f));
            CharacterMover mover = CreateMover(new(-0.6f, 0f, 0f));
            move = () => train.MoveTo(Vector3.right * (Speed * (Time - from)), Quaternion.identity);
            Step(20);
            Quaternion turn = Quaternion.AngleAxis(lean, Vector3.forward);

            // The physics moves it after the character, so before the tick it is as far away as the train goes in one. Only the jump leads to it.
            float gap = 0.12f * Mathf.Cos(lean * Mathf.Deg2Rad) + 0.01f;
            BoxCollider crate = CreateBox(mover.Position + Vector3.up * 1.4f + turn * Vector3.right * (0.4f + gap + 0.25f), new(0.5f, 3f, 2f), turn);
            Rigidbody body = crate.gameObject.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.mass = 1000f;
            body.AddForce(Vector3.right * Speed, ForceMode.VelocityChange);
            Physics.SyncTransforms();
            PhysicsScene.Simulate(1e-4f);
            Assert.AreEqual(Speed, body.GetPointVelocity(body.position).x, 0.01f, "setup");
            mover.Jump();
            Step();
            Assert.IsTrue(TryGetNormal(mover, crate, out Vector3 normal), "setup");
            Assert.Less(Vector3.Angle(turn * Vector3.left, normal), 2f, "setup");
            Assert.IsNull(mover.Support, "setup");
            crate.enabled = train.GetComponent<BoxCollider>().enabled = false;
            Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.03f);
            Step(50);
            Assert.AreEqual(Speed, mover.Velocity.x, 0.03f);
        }

        /// <summary>The physics moves the crate after the character, which finds it in its way before the train has carried it that far.</summary>
        [Test, Pairwise]
        public void CrateOnTheTrain_LeavesItsSpeed_HoweverCloseItIs([Values(0.015f, 0.03f, 0.06f, 0.09f, 0.115f)] float gap, [Values(-10f, 0f, 20f, 30f)] float lean,
            [Values(-3f, 0f, 3f)] float run)
        {
            const float Speed = 6f;
            (MovingPlatform train, CharacterMover mover, BoxCollider crate) = CreateTrainWithCrate(gap, lean, Speed, Speed);
            mover.MoveSpeed = 3f;
            mover.MoveInput = Vector3.right * Math.Sign(run);
            mover.Jump();
            Step();

            // Who runs back may just miss it when it is far.
            Assert.IsTrue(gap > 0.06f || TryGetNormal(mover, crate, out _), "setup");
            Assert.IsNull(mover.Support, "setup");
            crate.enabled = train.GetComponent<BoxCollider>().enabled = false;
            mover.MoveInput = Vector3.zero;
            Step(100);
            Assert.AreEqual(Speed, mover.Velocity.x, 0.03f);
            Assert.AreEqual(0f, mover.Velocity.z, 0.03f);
        }

        /// <summary>One that stands, or goes slower than the train, does hold it back.</summary>
        [Test]
        public void SlowerCrate_LeavesNoMoreThanItsOwnSpeed([Values(0f, 1f, 3f)] float speedOfCrate, [Values(0.015f, 0.06f)] float gap)
        {
            (_, CharacterMover mover, BoxCollider crate) = CreateTrainWithCrate(gap, 0f, 6f, speedOfCrate);
            mover.Jump();
            Step();
            Assert.IsTrue(TryGetNormal(mover, crate, out _), "setup");
            float covered = gap / deltaTime;
            Assert.LessOrEqual(mover.CaptureState().Simulation.GivenVelocity.x, Mathf.Max(speedOfCrate, covered) + 0.03f);
            Step();
            Assert.LessOrEqual(mover.CaptureState().Simulation.GivenVelocity.x, speedOfCrate + 0.03f);
        }

        /// <summary>
        /// A crate that is so low that the jump leads past its edge. Whether it stands or hardly moves makes no difference, and one that the
        /// physics moves is the same as one that the game moves.
        /// </summary>
        [Test, Pairwise]
        public void LowCrate_LeavesTheSame_HoweverSlowlyItGoes([Values(0.015f, 0.06f, 0.1f)] float gap, [Values(0.06f, 0.1f, 0.18f, 0.3f)] float height,
            [Values(0f, 4f)] float run)
        {
            float standing = Run(0f, false);
            TestContext.WriteLine($"kept {standing}");
            Assert.AreEqual(standing, Run(0.001f, false), 0.05f, "it creeps");
            Assert.AreEqual(standing, Run(-0.001f, false), 0.05f, "it creeps towards it");

            // Only there does the one that the game moves not take another way round the edge.
            if (gap == 0.1f && height == 0.3f && run == 0f)
            {
                foreach (float speed in new[] { 0.001f, 0.1f, 1f, 3f, 6f })
                {
                    Assert.AreEqual(Run(speed, true), Run(speed, false), 0.05f, $"{speed} m/s");
                }
            }

            float Run(float speedOfCrate, bool isMovedByGame)
            {
                float from = Time;
                MovingPlatform train = CreatePlatform(Vector3.zero, new(30f, 1f, 8f));
                CharacterMover mover = CreateMover(Vector3.zero);
                mover.MoveSpeed = 4f;
                mover.MoveInput = Vector3.right * Math.Sign(run);
                move = () => train.MoveTo(Vector3.right * (6f * (Time - from)), Quaternion.identity);
                Step(25);
                float reach = Mathf.Sqrt(0.4f * 0.4f - (0.4f - height) * (0.4f - height));
                Vector3 place = mover.Position + new Vector3(reach + gap + 0.25f, 0.5f * height, 0f);
                BoxCollider crate = CreateBox(place, new(0.5f, height, 2f), Quaternion.identity);

                if (isMovedByGame)
                {
                    crate.gameObject.AddComponent<MovingPlatform>().MoveTo(place + Vector3.right * (speedOfCrate * deltaTime), Quaternion.identity);
                    Physics.SyncTransforms();
                }
                else
                {
                    Rigidbody body = crate.gameObject.AddComponent<Rigidbody>();
                    body.useGravity = false;
                    body.mass = 1000f;
                    body.AddForce(Vector3.right * speedOfCrate, ForceMode.VelocityChange);
                    Physics.SyncTransforms();
                    PhysicsScene.Simulate(1e-4f);
                }

                mover.Jump();
                Step();

                // It may also have come to stand on the crate.
                float kept = mover.Support == null ? mover.CaptureState().Simulation.GivenVelocity.x : -1f;
                UnityEngine.Object.DestroyImmediate(crate.gameObject);
                UnityEngine.Object.DestroyImmediate(mover.gameObject);
                UnityEngine.Object.DestroyImmediate(train.gameObject);
                move = null;
                return kept;
            }
        }

        /// <param name="gap">Between the character and the side of the crate.</param>
        private (MovingPlatform Train, CharacterMover Mover, BoxCollider Crate) CreateTrainWithCrate(float gap, float lean, float speed, float speedOfCrate)
        {
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 8f));
            CharacterMover mover = CreateMover(new(-0.6f, 0f, 0f));
            move = () => train.MoveTo(Vector3.right * (speed * (Time - from)), Quaternion.identity);
            Step(20);
            Quaternion turn = Quaternion.AngleAxis(lean, Vector3.forward);

            // Where its side leans towards the character, that touches it with its head, otherwise with its foot.
            Vector3 middle = mover.Position + Vector3.up * (lean < 0f ? 0.4f : 1.4f);
            BoxCollider crate = CreateBox(middle + turn * Vector3.right * (0.4f + gap * Mathf.Cos(lean * Mathf.Deg2Rad) + 0.25f), new(0.5f, 3f, 2f), turn);
            Rigidbody body = crate.gameObject.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.mass = 1000f;
            body.AddForce(Vector3.right * speedOfCrate, ForceMode.VelocityChange);
            Physics.SyncTransforms();
            PhysicsScene.Simulate(1e-4f);
            Assert.AreEqual(speedOfCrate, body.GetPointVelocity(body.position).x, 0.01f, "setup");
            return (train, mover, crate);
        }

        /// <summary>
        /// Two faces of a ceiling that meet. They throw who jumps into them aside faster than it ran, and that is not taken from the speed of
        /// the train. A degree more or less changes little.
        /// </summary>
        [Test]
        public void CornerOfACeiling_TakesALittleMore_ForADegreeMore([Values(50f, 73f, 90f)] float between, [Values(-7f, -6f, -5.97f, -5f)] float run)
        {
            const float Speed = 6f;
            float? last = null;
            int compared = 0;

            for (float lean = 10f; lean <= 60f; lean++)
            {
                int from = tick;
                MovingPlatform train = CreatePlatform(Vector3.zero, new(30f, 1f, 10f));
                CharacterMover mover = CreateMover(Vector3.zero);
                move = () => train.MoveTo(Vector3.right * (Speed * (tick - from) * deltaTime), Quaternion.identity);
                mover.MoveSpeed = Mathf.Max(0.1f, Mathf.Abs(run));
                mover.MoveInput = Vector3.right * Math.Sign(run);
                Step(20);
                mover.Jump();
                Step(4);
                Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.015f, "setup");
                Vector3 head = mover.Position + Vector3.up * 1.4f;
                BoxCollider[] faces = { CreateFace(0f), CreateFace(between) };
                Physics.SyncTransforms();
                Step();
                bool isOnBoth = TryGetNormal(mover, faces[0], out _) && TryGetNormal(mover, faces[1], out _);
                float kept = mover.CaptureState().Simulation.GivenVelocity.x;

                if (isOnBoth && last.HasValue)
                {
                    Assert.AreEqual(last.Value, kept, 0.32f, $"{lean} degrees");
                    compared++;
                }

                last = isOnBoth ? kept : null;
                created.ForEach(UnityEngine.Object.DestroyImmediate);
                created.Clear();

                BoxCollider CreateFace(float heading)
                {
                    // Leans that far from a level ceiling.
                    Quaternion turn = Quaternion.AngleAxis(heading, Vector3.up) * Quaternion.AngleAxis(-lean, Vector3.forward);
                    BoxCollider face = CreateBox(head + turn * Vector3.up * (0.4f + 0.006f + 0.25f), new(12f, 0.5f, 12f), turn);
                    created.Add(face.gameObject);
                    return face;
                }
            }

            TestContext.WriteLine($"compared {compared}");
            Assert.GreaterOrEqual(compared, 10, "setup");
        }

        /// <summary>Another character is in the way as well, unless it goes along.</summary>
        [Test]
        public void OtherCharacter_LeavesTheSpeedOfTheTrain_WhenItGoesAlong([Values("stands", "rides", "driven, stands", "driven, along", "driven, against")] string who)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 4f));
            CharacterMover mover = CreateMover(Vector3.zero);
            bool isRider = who == "rides";
            CharacterMover other = isRider ? CreateMover(Vector3.right * 0.81f) : null;
            move = () => train.MoveTo(Vector3.right * (Speed * (Time - from)), Quaternion.identity);
            Step(20);
            Assert.AreEqual(0f, mover.Velocity.x, 1e-3f, "setup");
            bool isDriven = who.StartsWith("driven");
            float speedOfOther = isRider || who == "driven, along" ? Speed : who == "driven, against" ? -2f : 0f;

            if (!isRider)
            {
                // Close to it at the end of the tick.
                other = CreateMover(mover.Position + new Vector3(0.81f + Speed * deltaTime, 0.25f, 0f));
            }

            if (who == "stands")
            {
                CreateBox(other.Position + new Vector3(1f, -0.1f, 0f), new(2.4f, 0.2f, 1f));
            }

            if (isDriven)
            {
                other.IsDriven = true;
                other.Teleport(other.Position - Vector3.right * (speedOfOther * deltaTime));
                other.MoveTo(other.Position + Vector3.right * (speedOfOther * deltaTime));
            }

            Physics.SyncTransforms();
            mover.MoveInput = Vector3.right;
            mover.Jump();
            Step();
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.IsTrue(TryGetNormal(mover, other.GetComponent<CapsuleCollider>(), out _), "setup");
            Assert.AreEqual(Mathf.Max(0f, speedOfOther), mover.CaptureState().Simulation.GivenVelocity.x, 0.05f);
            Assert.AreEqual(Mathf.Max(0f, speedOfOther), mover.Velocity.x, 0.05f, "it is moved back by that, but gets no speed from it");
        }

        /// <summary>However sharp the corner is that they make.</summary>
        [Test]
        public void NarrowingWalls_TakeTheSpeedOfATrain([Values(0.5f, 2f, 5f, 20f, 60f)] float slant)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(8f, 1f, 12f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.forward * (Speed * (Time - from)), Quaternion.identity);
            Step(20);
            Assert.AreEqual(0f, mover.Velocity.z, 1e-3f, "setup");
            Vector3 center = mover.Position + new Vector3(0f, 0.4f, Speed * deltaTime);
            BoxCollider[] walls = new BoxCollider[2];

            for (int i = 0; i < 2; i++)
            {
                Vector3 inward = new(Mathf.Cos(slant * Mathf.Deg2Rad) * (i == 0 ? 1f : -1f), 0f, -Mathf.Sin(slant * Mathf.Deg2Rad));

                // It gets there with what it runs itself.
                walls[i] = CreateBox(center - inward * (0.5f - 0.09f * inward.z), new(0.2f, 4f, 4f));
                walls[i].transform.rotation = Quaternion.FromToRotation(Vector3.right, inward);
            }

            Physics.SyncTransforms();
            mover.AddImpulse(5f * Vector3.forward);
            mover.Jump();
            Step();
            Assert.IsFalse(mover.IsGrounded, "setup");
            int met = 0;

            foreach (BoxCollider wall in walls)
            {
                if (TryGetNormal(mover, wall, out Vector3 normal))
                {
                    met++;
                    Assert.Greater(Vector3.Dot(mover.Velocity, normal), -2e-3f);
                }
            }

            Assert.AreEqual(2, met, "setup");
        }

        /// <summary>It rises so slowly that the platform still carries it, comes down again and is over the edge at the end of the same tick.</summary>
        [Test]
        public void Landed_IsTold_WhenTheEdgeIsPassedInTheSameTick([Values(0f, 3f)] float speed, [Values(0.404f, 0.418f, 0.432f)] float rise)
        {
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(4f, 1f, 10f));
            CharacterMover rider = CreateMover(1.95f * Vector3.right);
            move = () => train.MoveTo(Vector3.forward * (speed * (Time - from)), Quaternion.identity);
            Step(3);
            Assert.IsTrue(rider.IsGrounded, "setup");
            rider.AddImpulse(Vector3.up * rise);
            Step();
            Assert.IsTrue(!rider.IsGrounded && rider.Support != null, "setup: it rises with the platform still in reach");
            Assert.IsFalse(rider.LastResult.Landed);
            rider.AddImpulse(Vector3.right * 31f);
            Step();
            Assert.IsTrue(rider.Support == null && rider.Motor.TouchedGround != null, "setup: it has touched the platform and left it");
            Assert.IsTrue(rider.LastResult.Landed);
            Assert.That(rider.LastResult.LandingSpeed, Is.InRange(0f, 0.5f));
            Step();
            Assert.IsFalse(rider.LastResult.Landed);
        }

        /// <summary>The way out of the gap between them is not a way to go faster.</summary>
        [Test]
        public void ClosingCharacters_DoNotAddToTheSpeedOfATrain([Values(-0.025f, -0.01f, 0f, 0.01f, 0.025f)] float ahead, [Values(0.5f, 2f)] float closing)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.forward * (Speed * (Time - from)), Quaternion.identity);
            Step(20);
            CharacterMover[] others = new CharacterMover[2];

            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                others[i] = CreateMover(mover.Position + new Vector3(side * (0.799f + closing * deltaTime), 0.25f, Speed * deltaTime + ahead));
                others[i].IsDriven = true;
                others[i].MoveTo(others[i].Position - Vector3.right * (side * closing * deltaTime));
            }

            Physics.SyncTransforms();
            mover.Jump();
            Step();
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.IsTrue(TryGetNormal(mover, others[0].GetComponent<CapsuleCollider>(), out _) && TryGetNormal(mover, others[1].GetComponent<CapsuleCollider>(), out _), "setup");
            Assert.LessOrEqual(mover.CaptureState().Simulation.GivenVelocity.magnitude, Speed + closing + 0.01f);
        }

        /// <summary>Two that push against each other, and any number of others that stand.</summary>
        [Test]
        public void Nearest_IsNeverMuchFaster_AndNeverLeadsIntoWhatStands([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            Vector3 GetAny(float size) => new(random(-size, size), random(-size, size), random(-size, size));
            int pushed = 0;

            for (int i = 0; i < 3000; i++)
            {
                Vector3 velocity = GetAny(8f);
                Vector3[] normals = new Vector3[2 + i % 7];
                float[] least = new float[normals.Length];
                float push = 0f;

                for (int k = 0; k < normals.Length; k++)
                {
                    // The second one is nearly the first one turned around.
                    normals[k] = k == 1 ? (-normals[0] + Mathf.Pow(10f, random(-6f, 1f)) * GetAny(1f)).normalized : GetAny(1f).normalized;
                    least[k] = k < 2 ? random(0f, 3f) : -random(0f, 1f) * (k % 2);
                    push = Mathf.Max(push, least[k]);
                }

                Vector3 nearest = MovementSimulation.GetNearest(velocity, normals, least);
                Assert.LessOrEqual(nearest.magnitude, velocity.magnitude + push + 2e-2f, $"{i}");
                pushed += Vector3.Dot(nearest, normals[0]) > least[0] - 2e-3f && Vector3.Dot(nearest, normals[1]) > least[1] - 2e-3f ? 1 : 0;

                for (int k = 0; k < normals.Length; k++)
                {
                    Assert.Greater(Vector3.Dot(nearest, normals[k]), Mathf.Min(0f, least[k]) - 2e-2f, $"{i}");
                }
            }

            Assert.That(pushed, Is.InRange(100, 2900), "setup");
        }

        /// <summary>No other one that heeds all of them is nearer, as far as many small steps tell.</summary>
        [Test]
        public void Nearest_HeedsAll_AndChangesTheLeast([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            Vector3 GetAny(float size) => new(random(-size, size), random(-size, size), random(-size, size));
            int changed = 0;
            int unpushed = 0;

            for (int i = 0; i < 3000; i++)
            {
                // All of them leave room for one that is known, so there is always one.
                Vector3 possible = GetAny(3f);
                Vector3 velocity = GetAny(8f);
                Vector3[] normals = new Vector3[1 + i % 8];
                float[] least = new float[normals.Length];

                for (int k = 0; k < normals.Length; k++)
                {
                    normals[k] = GetAny(1f).normalized;
                    least[k] = Vector3.Dot(possible, normals[k]) - (k % 2 == 0 ? 0f : random(0f, 2f));
                }

                Vector3 nearest = MovementSimulation.GetNearest(velocity, normals, least);
                float length = (nearest - velocity).magnitude;
                changed += length > 0f ? 1 : 0;

                // Only then it does not take what pushes when that would make it much faster.
                if (Enumerable.Range(0, normals.Length).Any(k => Vector3.Dot(nearest, normals[k]) < least[k] - 2e-3f))
                {
                    unpushed++;
                    Assert.Greater(GetNearestByProjections(velocity, normals, least).magnitude, velocity.magnitude + least.Max() - 0.05f, $"{i}");
                    least = least.Select(speed => Mathf.Min(0f, speed)).ToArray();
                    possible = Vector3.zero;
                }

                for (int k = 0; k < normals.Length; k++)
                {
                    Assert.Greater(Vector3.Dot(nearest, normals[k]), least[k] - 2e-3f, $"{i}");
                }

                // What is possible has no corners inwards, so a nearer one would show close by.
                for (int k = 0; k < 40; k++)
                {
                    Vector3 other = k == 0 ? possible : Vector3.Lerp(nearest, possible, 0.02f) + 0.02f * GetAny(1f);
                    bool isPossible = true;

                    for (int m = 0; m < normals.Length; m++)
                    {
                        isPossible &= Vector3.Dot(other, normals[m]) >= least[m];
                    }

                    Assert.IsTrue(!isPossible || (other - velocity).magnitude > length - 2e-2f, $"{i}: {(other - velocity).magnitude} {length}");
                }
            }

            Assert.Greater(changed, 1000, "setup");
            Assert.Less(unpushed, 100);
        }

        /// <summary>The same in another way that is slow: onto one after the other, each time without what that one gave before.</summary>
        private static Vector3 GetNearestByProjections(Vector3 velocity, Vector3[] normals, float[] least)
        {
            double[] given = new double[normals.Length];
            (double x, double y, double z) at = (velocity.x, velocity.y, velocity.z);

            for (int pass = 0; pass < 20000; pass++)
            {
                for (int k = 0; k < normals.Length; k++)
                {
                    Vector3 normal = normals[k];
                    double along = at.x * normal.x + at.y * normal.y + at.z * normal.z - given[k];
                    double needed = Math.Max(0d, least[k] - along);
                    double change = needed - given[k];
                    at = (at.x + change * normal.x, at.y + change * normal.y, at.z + change * normal.z);
                    given[k] = needed;
                }
            }

            return new Vector3((float)at.x, (float)at.y, (float)at.z);
        }

        private static bool TryGetNormal(CharacterMover mover, Collider of, out Vector3 normal)
        {
            foreach (MovementContact contact in mover.Contacts)
            {
                if (contact.Collider == of)
                {
                    normal = contact.Normal;
                    return true;
                }
            }

            normal = Vector3.zero;
            return false;
        }

        /// <summary>It only touches the train. What it runs itself is not the speed of the train then. Who is on it as a tick begins is taken along by one tick.</summary>
        [Test]
        public void Graze_OfATrain_GivesNoMoreThanOneTick([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            int grazes = 0;

            for (int i = 0; i < 80; i++)
            {
                Vector3 at = Vector3.forward * (16f * i);
                float from = Time;
                float speed = random(2f, 5f);
                MovingPlatform train = CreatePlatform(at, new(4f, 1f, 4f));
                CharacterMover mover = CreateMover(at + new Vector3(random(-2f, 2f), random(2f, 2.3f), 0f));
                move = () => train.MoveTo(at + Vector3.right * (speed * (Time - from)), Quaternion.identity);
                StepUntil(() => mover.Position.y < 0.4f);
                mover.AddImpulse(Vector3.right * 60f);

                for (int j = 0; j < 5 && !mover.LastResult.Landed; j++)
                {
                    Step();
                }

                if (mover.LastResult.Landed && !mover.IsGrounded)
                {
                    grazes++;
                    Assert.That(GetGiven(mover).x, Is.EqualTo(0f).Within(1e-3f).Or.EqualTo(Grip).Within(1e-3f), $"{i}");
                }
            }

            Assert.Greater(grazes, 0, "setup");
        }

        /// <summary>
        /// It comes from a train and only touches another platform, that goes elsewhere. That gives and takes no more than in one tick, and what
        /// a wall has stopped in the same tick does not come back when the wall is gone.
        /// </summary>
        [Test]
        public void Graze_OfAnotherPlatform_DoesNotLeadAside([Values(19, 2027, 98113)] int seed, [Values] bool hasWall)
        {
            Func<float, float, float> random = GetRandom(seed);
            int grazes = 0;

            for (int i = 0; i < 80; i++)
            {
                Vector3 at = Vector3.forward * (40f * i);
                float from = Time;
                Vector3 speed = new(random(2f, 12f), 0f, random(2f, 8f));
                MovingPlatform platform = CreatePlatform(at, new(4f, 1f, 10f));
                BoxCollider wall = CreateBox(at + new Vector3(0f, 1f, 0.91f + random(0f, 0.01f)), new(16f, 5f, 1f), Quaternion.identity);
                wall.enabled = hasWall;
                CharacterMover mover = CreateMover(at + new Vector3(random(1.8f, 1.95f), random(0.01f, 0.05f), 0f));
                CharacterState state = mover.CaptureState();
                state.IsPutThere = false;
                state.Simulation.HasSupport = false;
                state.Simulation.GivenVelocity = new(12f, 0f, 0f);
                state.Simulation.Velocity = new(12f, -5f, 0f);
                mover.RestoreState(state);
                move = () => platform.MoveTo(at + speed * (Time - from), Quaternion.identity);
                mover.AddImpulse(new(35f, 0f, hasWall ? 2f : 0f));
                Step();

                if (!mover.LastResult.Landed || mover.IsGrounded || TryGetNormal(mover, wall, out _) != hasWall)
                {
                    continue;
                }

                grazes++;
                Vector3 kept = mover.CaptureState().Simulation.GivenVelocity;

                // Who is on it as the tick begins is taken along by one tick. A wall stops what of that leads into it.
                Vector3 taken = Vector3.MoveTowards(Vector3.right * 12f, speed, Grip);
                taken.z = hasWall ? 0f : taken.z;
                kept = Vector3.ProjectOnPlane(kept, Vector3.up);
                Assert.Less(Mathf.Min((kept - Vector3.right * 12f).magnitude, (kept - taken).magnitude), 1e-3f, $"{i}: {speed} {kept}");
                float aside = mover.Velocity.z;
                wall.enabled = false;
                Step(5);
                Assert.LessOrEqual(mover.Velocity.z, Mathf.Max(0f, aside) + 1e-3f, $"{i}: {speed}");
            }

            Assert.Greater(grazes, 10, "setup");
        }

        /// <summary>Two walls: what is left of the speed of the train leads nowhere else, now and later. A push leaves it as it is.</summary>
        [Test]
        public void Stop_ThatLeadsAsideAsWell_LeavesNothingThatDoes([Values("corner", "slanted corner", "push")] string by, [Values(-5f, -1f, 1f, 5f)] float aside)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(4f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (12f * Time), Quaternion.identity);
            Step(3);
            mover.Jump();
            Step(5);
            Assert.AreEqual(12f, mover.CaptureState().Simulation.GivenVelocity.x, MaxError, "setup");
            float side = Mathf.Sign(aside);
            Vector3 at = mover.Position;
            BoxCollider first = null;
            BoxCollider second = null;

            if (by != "push")
            {
                first = CreateBox(at + new Vector3(0.4f + 0.05f + 0.5f, 0f, 0f), new(1f, 20f, 20f));
                float slant = by == "corner" ? 0f : 20f * side;
                Quaternion turn = Quaternion.Euler(0f, slant, 0f);
                second = CreateBox(at + turn * Vector3.forward * (side * (0.4f + 0.004f + 0.5f)), new(20f, 20f, 1f), turn);
                Physics.SyncTransforms();
            }

            mover.AddImpulse(new(by == "push" ? -12f : 0f, 0f, aside));
            Step();
            Vector3 kept = mover.CaptureState().Simulation.GivenVelocity;

            if (by != "push")
            {
                Assert.IsTrue(TryGetNormal(mover, first, out _) && TryGetNormal(mover, second, out _), "setup");
                first.enabled = second.enabled = false;
            }

            TestAssert.AreEqual(by == "push" ? Vector3.right * 12f : Vector3.zero, Vector3.ProjectOnPlane(kept, Vector3.up), "kept", 0.01f);

            // Later its own speed is braked, as always, and nothing comes instead.
            float size = Vector3.ProjectOnPlane(mover.OwnVelocity, Vector3.up).magnitude;

            for (int i = 0; i < 20; i++)
            {
                Step();
                float now = Vector3.ProjectOnPlane(mover.OwnVelocity, Vector3.up).magnitude;
                Assert.LessOrEqual(now, size + 1e-3f, $"tick {i}");
                size = now;
            }
        }

        /// <summary>The train brings it to a wall that it runs away from. When it jumps there and stops running, it does not go to the wall.</summary>
        [Test]
        public void Wall_ThatItRunsAwayFrom_WhenItJumps_StopsTheSpeedOfTheTrain([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            int touched = 0;

            for (int i = 0; i < 200; i++)
            {
                Vector3 at = Vector3.forward * (60f * i);
                float from = Time;
                Vector3 speed = Quaternion.Euler(0f, random(-180f, 180f), 0f) * Vector3.forward * random(1f, 6f);
                Quaternion facing = Quaternion.LookRotation(speed) * Quaternion.Euler(0f, random(-60f, 60f), 0f);
                MovingPlatform train = CreatePlatform(at, new(20f, 1f, 20f));
                CharacterMover mover = CreateMover(at);
                move = () => train.MoveTo(at + speed * (Time - from), Quaternion.identity);
                Step(3);
                BoxCollider wall = CreateBox(mover.Position + facing * Vector3.forward * (0.4f + random(0.002f, 0.02f) + 0.5f), new(8f, 10f, 1f), facing);
                Physics.SyncTransforms();
                mover.AddImpulse(facing * Vector3.back * random(0f, 6f));
                mover.Jump();
                Step();

                if (mover.Support is null && TryGetNormal(mover, wall, out Vector3 normal))
                {
                    float before = Vector3.Dot(mover.Velocity, normal);
                    Vector3 place = mover.Position;
                    touched++;
                    wall.enabled = false;
                    Step(15);
                    Assert.GreaterOrEqual(Vector3.Dot(mover.Velocity, normal), Mathf.Min(0f, before) - 0.01f, $"{i}: {speed}, {normal}");
                    Assert.GreaterOrEqual(Vector3.Dot(mover.Position - place, normal), -0.01f, $"{i}: {speed}, {normal}");
                }

                UnityEngine.Object.DestroyImmediate(mover.gameObject);
                UnityEngine.Object.DestroyImmediate(train.gameObject);
                UnityEngine.Object.DestroyImmediate(wall.gameObject);
            }

            Assert.Greater(touched, 20, "setup");
        }

        /// <summary>However two walls meet and whichever comes first, also when one leads it into the other.</summary>
        [Test]
        public void Corner_LeavesNothingThatLeadsIntoIt([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            int corners = 0;

            for (int i = 0; i < 300; i++)
            {
                Vector3 at = Vector3.forward * (60f * i);
                CharacterMover mover = CreateMover(at);
                Quaternion turn = Quaternion.Euler(0f, random(-180f, 180f), 0f);
                Vector3 kept = Quaternion.Euler(0f, random(-180f, 180f), 0f) * Vector3.forward * random(1f, 12f);
                CharacterState state = mover.CaptureState();
                state.IsPutThere = false;
                state.Simulation.HasSupport = false;
                state.Simulation.GivenVelocity = kept;
                state.Simulation.Velocity = turn * Vector3.forward * random(4f, 15f);
                mover.RestoreState(state);
                BoxCollider[] walls = new BoxCollider[2];

                for (int j = 0; j < 2; j++)
                {
                    Quaternion facing = turn * Quaternion.Euler(0f, random(-100f, 100f), 0f);
                    walls[j] = CreateBox(at + facing * Vector3.forward * (0.4f + random(0.002f, 0.1f) + 0.5f), new(8f, 10f, 1f), facing);
                }

                Physics.SyncTransforms();
                Step();

                if (TryGetNormal(mover, walls[0], out Vector3 first) && TryGetNormal(mover, walls[1], out Vector3 second))
                {
                    corners++;
                    Vector3 left = mover.CaptureState().Simulation.GivenVelocity;
                    Assert.GreaterOrEqual(Vector3.Dot(left, first), -0.01f, $"{i}: {left} of {kept}, {first}");
                    Assert.GreaterOrEqual(Vector3.Dot(left, second), -0.01f, $"{i}: {left} of {kept}, {second}");
                    Assert.LessOrEqual(left.magnitude, kept.magnitude + 0.01f, $"{i}: {left} of {kept}");
                }

                UnityEngine.Object.DestroyImmediate(mover.gameObject);
                UnityEngine.Object.DestroyImmediate(walls[0].gameObject);
                UnityEngine.Object.DestroyImmediate(walls[1].gameObject);
            }

            Assert.Greater(corners, 20, "setup");
        }

        /// <summary>
        /// A face that leans takes from the speed of the train what it takes from one that has only that, however the character runs by itself.
        /// What is left is what it still goes at when it does not run any more.
        /// </summary>
        /// <param name="up">Where the face looks, in degrees above the horizon. A ceiling looks down.</param>
        [Test]
        public void LeaningFace_TakesItsShareOfTheSpeedOfTheTrain([Values(-89f, -85f, -70f, -45f, -20f, 10f, 20f)] float up, [Values(-3f, 0f, 2f)] float run)
        {
            const float Speed = 6f;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (Speed * Time), Quaternion.identity);
            mover.MoveSpeed = Mathf.Max(0.1f, Mathf.Abs(run));
            mover.MoveInput = Vector3.right * Mathf.Sign(run) * (run == 0f ? 0f : 1f);
            Step(20);
            mover.Jump();
            Step(4);
            Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f, "setup");
            Quaternion turn = Quaternion.AngleAxis(-up, Vector3.forward);
            Vector3 looks = turn * Vector3.left;
            BoxCollider face = CreateBox(mover.Position + Vector3.up * (up < 0f ? 1.4f : 0.4f) - looks * (0.4f + 0.005f + 0.25f), new(0.5f, 4f, 8f), turn);
            Physics.SyncTransforms();
            float rise = mover.Velocity.y;
            Step();
            Assert.IsTrue(TryGetNormal(mover, face, out Vector3 normal), "setup");
            Assert.Less(Vector3.Angle(looks, normal), 1f, "setup");
            face.enabled = train.GetComponent<BoxCollider>().enabled = false;

            // By its own rise it slides up, so that much does not lead into the face.
            float across = Mathf.Cos(up * Mathf.Deg2Rad);
            float into = Mathf.Max(0f, Speed * across - Mathf.Max(0f, rise * Mathf.Sin(up * Mathf.Deg2Rad)));
            float left = Speed - into * across;
            Assert.AreEqual(left, mover.CaptureState().Simulation.GivenVelocity.x, up > 0f ? 0.25f : 0.02f);
            mover.MoveInput = Vector3.zero;
            Step(100);
            Assert.AreEqual(left, mover.Velocity.x, up > 0f ? 0.25f : 0.02f);
        }

        /// <summary>A ceiling that is almost level takes almost nothing, also from who runs back as fast as the train goes ahead, or faster.</summary>
        [Test]
        public void AlmostLevelCeiling_TakesAlmostNothing([Values(0f, 0.004f, 0.01f, 0.1f, 0.3f, 0.5f, 0.6f)] float lean, [Values(-7f, -6f, -5.97f, 0f, 2f)] float run)
        {
            const float Speed = 6f;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (Speed * Time), Quaternion.identity);
            mover.MoveSpeed = Mathf.Max(0.1f, Mathf.Abs(run));
            mover.MoveInput = Vector3.right * Mathf.Sign(run) * (run == 0f ? 0f : 1f);
            Step(20);
            mover.Jump();
            Step(4);
            Quaternion turn = Quaternion.AngleAxis(-lean, Vector3.forward);
            BoxCollider ceiling = CreateBox(mover.Position + Vector3.up * 1.4f + turn * Vector3.up * (0.4f + 0.005f + 0.25f), new(8f, 0.5f, 8f), turn);
            Physics.SyncTransforms();
            int touched = 0;

            for (int i = 0; i < 5; i++)
            {
                Step();
                touched += TryGetNormal(mover, ceiling, out _) ? 1 : 0;
                Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.005f, $"tick {i}");
            }

            Assert.Greater(touched, 0, "setup");
            mover.MoveInput = Vector3.zero;
            ceiling.enabled = train.GetComponent<BoxCollider>().enabled = false;
            Step(150);
            Assert.AreEqual(Speed, mover.Velocity.x, 0.005f);
        }

        /// <summary>Who falls onto a steep face is thrown off by it, also when it has only the speed of the train. So little is left of that.</summary>
        [Test]
        public void LeaningFace_ThatItFallsOnto_TakesMore([Values(10f, 20f, 35f)] float up, [Values(-3f, 0f, 2f)] float run)
        {
            const float Speed = 6f;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (Speed * Time), Quaternion.identity);
            mover.MoveSpeed = Mathf.Max(0.1f, Mathf.Abs(run));
            mover.MoveInput = Vector3.right * Mathf.Sign(run) * (run == 0f ? 0f : 1f);
            Step(20);
            mover.Jump();
            StepUntil(() => mover.Velocity.y < -2f, 2f);
            Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.01f, "setup");
            Quaternion turn = Quaternion.AngleAxis(-up, Vector3.forward);
            Vector3 looks = turn * Vector3.left;
            BoxCollider face = CreateBox(mover.Position + Vector3.up * 0.4f - looks * (0.4f + 0.005f + 0.25f), new(0.5f, 4f, 8f), turn);
            Physics.SyncTransforms();
            Step();
            Assert.IsTrue(TryGetNormal(mover, face, out _), "setup");
            float across = Mathf.Cos(up * Mathf.Deg2Rad);
            float left = Speed - Speed * across * across;
            Assert.AreEqual(left, mover.CaptureState().Simulation.GivenVelocity.x, 0.25f);
        }

        /// <summary>However its wall leans and however long it slides along it, up and down: that goes along, and so takes nothing.</summary>
        [Test]
        public void LeaningWallOfTheTrain_LeavesItsSpeed_WhileItSlidesAlong([Values(-30f, -10f, 0f, 10f, 30f)] float slope, [Values(0f, 1f)] float input)
        {
            const float Speed = 6f;
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(12f, 1f, 8f));
            Quaternion turn = Quaternion.AngleAxis(slope, Vector3.forward);
            BoxCollider wall = CreateBox(turn * new Vector3(0.75f, 0f, 0f) + Vector3.up, new(0.5f, 8f, 8f), turn);
            wall.transform.SetParent(train.transform, true);
            CharacterMover mover = CreateMover(new(-0.6f, 0f, 0f));
            Physics.SyncTransforms();
            move = () => train.MoveTo(Vector3.right * (Speed * (Time - from)), Quaternion.identity);
            mover.MoveInput = Vector3.right;
            StepUntil(() => TryGetNormal(mover, wall, out _), 1f);
            mover.MoveInput = Vector3.right * input;
            mover.Jump();
            int touched = 0;

            for (int i = 0; i < 60 && (i == 0 || mover.Support is null); i++)
            {
                Step();

                if (mover.Support is null)
                {
                    touched += TryGetNormal(mover, wall, out _) ? 1 : 0;
                    Assert.AreEqual(Speed, mover.CaptureState().Simulation.GivenVelocity.x, 0.03f, $"tick {i}");
                }
            }

            Assert.Greater(touched, input > 0f ? 1 : -1, "setup");
        }

        /// <summary>A push is what is done to the character itself. What the train has given it stays, also where the push leads back.</summary>
        [Test]
        public void Push_LeavesWhatTheTrainHasGiven([Values(0f, -0.01f, -1f, -2f, -5f)] float back)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(8f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.right * 2f);
            move = () => train.MoveTo(Vector3.right * (3f * Time), Quaternion.identity);
            mover.MoveInput = Vector3.left;
            Step(15);
            mover.Jump();
            Step(3);
            Assert.AreEqual(-1f, mover.Velocity.x, MaxError, "setup");
            mover.AddImpulse(new(back, 0f, 5f));
            Step();
            TestAssert.AreEqual(Vector3.right * 3f, Vector3.ProjectOnPlane(GetGiven(mover), Vector3.up), "given", 1e-3f);

            // Braked for one tick at most.
            Assert.That(mover.Velocity.x, Is.InRange(-1.02f + back, -0.98f + back + 0.4f));
        }

        /// <summary>
        /// Another one that does not give way is like a wall, also when it is gone again right after that: neither the speed of the platform nor
        /// its own leads on, whichever part of a tick it took until they met.
        /// </summary>
        [Test, Pairwise]
        public void AnotherInTheAir_LeavesNothingTowardsIt([Values("driven", "driven, rule to push", "before a wall", "beside one that is pushed")] string other,
            [Values] bool goesAway, [Values("runs", "train", "train and runs back", "train and runs on")] string way,
            [Values(0f, 0.15f, 0.3f, 0.45f, 0.6f, 0.75f, 0.9f)] float part)
        {
            (float speed, float run) = way switch { "runs" => (0f, 4f), "train" => (6f, 0f), "train and runs back" => (6f, -4f), _ => (6f, 4f) };
            CharacterMover jumper = JumpOffTrain(speed, run);
            float from = jumper.Position.x;
            Step();
            float stride = jumper.Position.x - from;

            // They meet after that part of a tick.
            Vector3 at = new(jumper.Position.x + stride * (2f + part) + 0.8f, jumper.Position.y, 0f);
            CharacterMover inTheWay = CreateMover(at);
            CapsuleCollider capsule = inTheWay.GetComponent<CapsuleCollider>();
            List<GameObject> others = new() { inTheWay.gameObject };
            inTheWay.IsDriven = other != "before a wall";

            if (other == "before a wall")
            {
                others.Add(CreateBox(at + Vector3.right * 0.9f, new(1f, 20f, 4f), Quaternion.identity).gameObject);
            }
            else if (other != "driven")
            {
                jumper.ContactRule = _ => CharacterContact.Push;
            }

            if (other == "beside one that is pushed")
            {
                CharacterMover pushed = CreateMover(at + new Vector3(-0.35f, 0f, 0.72f));
                others.Add(pushed.gameObject);
            }

            Physics.SyncTransforms();

            for (int i = 0; i < 6 && !TryGetNormal(jumper, capsule, out _); i++)
            {
                Step();
            }

            Assert.IsTrue(TryGetNormal(jumper, capsule, out _), "setup");
            Assert.AreEqual(0f, jumper.CaptureState().Simulation.GivenVelocity.x, 0.01f, "kept");
            Assert.AreEqual(0f, jumper.Velocity.x, 0.01f, "velocity");

            if (goesAway)
            {
                others.ForEach(gone => gone.SetActive(false));
            }

            from = jumper.Position.x;
            jumper.MoveInput = Vector3.zero;
            Step(20);
            Assert.IsFalse(jumper.IsGrounded, "setup");
            Assert.AreEqual(from, jumper.Position.x, 0.02f, "drift");
        }

        /// <summary>
        /// The same in the tick in which it leaves a train, and a tick later for one that stays on it: seen from the train the other one stands.
        /// </summary>
        [Test, Pairwise]
        public void AnotherOnTheTrain_LeavesNothingTowardsIt([Values] bool jumps, [Values] bool isDriven, [Values(-4f, 4f)] float run, [Values(0f, 6f)] float speed,
            [Values(0.15f, 0.3f, 0.6f, 0.9f)] float part)
        {
            float start = Time;
            float way = Math.Sign(run);
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 8f));
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(Vector3.right * (way * 2.5f + run * deltaTime * part));
            other.IsDriven = isDriven;
            Vector3 place = other.Position;
            move = () =>
            {
                Vector3 gone = Vector3.right * (speed * (Time - start));
                train.MoveTo(gone, Quaternion.identity);

                if (isDriven)
                {
                    other.MoveTo(place + gone);
                }
            };
            mover.MoveSpeed = 4f;
            Step(5);
            mover.MoveInput = Vector3.right * way;
            StepUntil(() => (other.Position.x - mover.Position.x) * way - 0.8f < 0.99f * Mathf.Abs(run) * deltaTime);

            if (jumps)
            {
                mover.Jump();
            }

            Step();
            Assert.IsTrue(TryGetNormal(mover, other.GetComponent<CapsuleCollider>(), out _), "setup");
            Assert.AreNotEqual(jumps, mover.IsGrounded, "setup");

            if (!jumps)
            {
                Step();
            }

            Assert.AreEqual(jumps ? speed : 0f, mover.Velocity.x, 0.02f);
            other.gameObject.SetActive(false);
            mover.MoveInput = Vector3.zero;
            float from = mover.Position.x;
            Step(10);
            Assert.AreEqual(speed * 10f * deltaTime, mover.Position.x - from, 0.01f, "drift");
        }

        /// <summary>The same a tick later on a slope. Uphill and downhill they touch with a head or a foot, which leans.</summary>
        [Test, Pairwise]
        public void AnotherOnASlope_HardlyLeavesAnythingTowardsIt([Values(-35f, -15f, 15f, 35f)] float slope, [Values(4f, 10f)] float speed, [Values(0f, 0.3f)] float aside,
            [Values(0.15f, 0.3f, 0.6f, 0.9f)] float part)
        {
            Quaternion turn = Quaternion.AngleAxis(slope, Vector3.forward);
            CreateBox(turn * new Vector3(0f, -0.5f, 0f), new(60f, 1f, 8f), turn);
            CharacterMover mover = CreateMover(turn * new Vector3(-6f, 0f, 0f) + Vector3.up * 0.1f);
            mover.MoveSpeed = speed;
            Step(10);
            mover.MoveInput = Vector3.right;
            Step(25);
            Vector3 from = mover.Position;
            Step();
            Vector3 stride = mover.Position - from;
            CharacterMover other = CreateMover(mover.Position + stride * (Mathf.Sqrt(0.64f - aside * aside) / stride.x + 2f + part) + Vector3.forward * aside);
            Physics.SyncTransforms();
            CapsuleCollider capsule = other.GetComponent<CapsuleCollider>();
            Vector3 normal = default;

            for (int i = 0; i < 8 && !TryGetNormal(mover, capsule, out normal); i++)
            {
                Step();
            }

            Assert.AreNotEqual(Vector3.zero, normal, "setup");
            Assert.IsTrue(mover.IsGrounded, "setup");
            Step();
            Assert.IsTrue(TryGetNormal(mover, capsule, out normal), "setup");
            Vector3 towards = -Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            Assert.LessOrEqual(Vector3.Dot(mover.Velocity, towards), 0.15f);
            other.gameObject.SetActive(false);
            mover.MoveInput = Vector3.zero;
            from = mover.Position;
            Step(20);
            Assert.LessOrEqual(Vector3.Dot(mover.Position - from, towards), 0.01f, "drift");
        }

        /// <summary>Who pushes goes on with the one that gives way.</summary>
        [Test]
        public void AnotherInTheAir_ThatIsPushed_DoesNotSlowIt([Values(0f, 6f)] float speed, [Values(0f, 0.3f, 0.6f, 0.9f)] float part)
        {
            CharacterMover jumper = JumpOffTrain(speed, 4f);
            float from = jumper.Position.x;
            Step();
            float stride = jumper.Position.x - from;
            jumper.ContactRule = _ => CharacterContact.Push;
            CharacterMover pushed = CreateMover(new(jumper.Position.x + stride * (2f + part) + 0.8f, jumper.Position.y, 0f));
            Physics.SyncTransforms();
            bool hasTouched = false;

            for (int i = 0; i < 8; i++)
            {
                Step();
                hasTouched |= TryGetNormal(jumper, pushed.GetComponent<CapsuleCollider>(), out _);
                Assert.AreEqual(speed + 4f, jumper.Velocity.x, 0.02f, $"tick {i}");
                Assert.AreEqual(speed, jumper.CaptureState().Simulation.GivenVelocity.x, 0.02f, $"kept, tick {i}");
            }

            Assert.IsTrue(hasTouched, "setup");
        }

        /// <summary>One that would push is in the way all the same, as long as it does not push itself: the rules are asked one by one.</summary>
        [Test, Pairwise]
        public void AnotherInTheAir_ThatWouldPush_IsInTheWayAsWell([Values(-4f, 0f, 4f)] float run, [Values(0f, 0.3f, 0.6f, 0.9f)] float part, [Values] bool isAtWall)
        {
            CharacterMover jumper = JumpOffTrain(6f, run);
            float from = jumper.Position.x;
            Step();
            float stride = jumper.Position.x - from;
            CharacterMover other = CreateMover(new(jumper.Position.x + stride * (2f + part) + 0.8f, jumper.Position.y, 0f));
            other.ContactRule = _ => CharacterContact.Push;

            if (isAtWall)
            {
                CreateBox(other.Position + new Vector3(0.95f, 0f, 0f), new(1f, 20f, 4f), Quaternion.identity);
            }

            Physics.SyncTransforms();
            CapsuleCollider capsule = other.GetComponent<CapsuleCollider>();
            bool hasTouched = false;

            for (int i = 0; i < 8 && !hasTouched; i++)
            {
                Step();
                hasTouched = TryGetNormal(jumper, capsule, out _);
            }

            Assert.IsTrue(hasTouched, "setup");
            Assert.AreEqual(0f, jumper.Velocity.x, 0.02f, "velocity");
            Assert.AreEqual(0f, jumper.CaptureState().Simulation.GivenVelocity.x, 0.02f, "kept");
            other.gameObject.SetActive(false);
            jumper.MoveInput = Vector3.zero;
            from = jumper.Position.x;
            Step(20);
            Assert.AreEqual(from, jumper.Position.x, 0.02f, "drift");
        }

        /// <summary>One that goes the same way, but slower, leaves it that speed.</summary>
        [Test]
        public void AnotherInTheAir_ThatIsSlower_LeavesItsOwnSpeed([Values(1f, 3f)] float speedOfOther, [Values(0f, 0.3f, 0.6f, 0.9f)] float part)
        {
            CharacterMover jumper = JumpOffTrain(6f, 4f);
            float from = jumper.Position.x;
            Step();
            float stride = jumper.Position.x - from;
            CharacterMover other = CreateMover(new(jumper.Position.x + stride * (2f + part) + 0.8f, jumper.Position.y, 0f));
            other.IsDriven = true;
            Physics.SyncTransforms();
            bool hasTouched = false;

            for (int i = 0; i < 8 && !hasTouched; i++)
            {
                other.MoveTo(other.Position + Vector3.right * (speedOfOther * deltaTime));
                Step();
                hasTouched = TryGetNormal(jumper, other.GetComponent<CapsuleCollider>(), out _);
            }

            Assert.IsTrue(hasTouched, "setup");
            Assert.AreEqual(speedOfOther, jumper.Velocity.x, 0.02f);
        }

        /// <summary>It takes what something of the same shape that stands there takes, and that is little from who only brushes past.</summary>
        [Test]
        public void AnotherInTheAir_TakesAsMuch_AsAPillarOfItsShape([Values(0f, 0.2f, 0.4f, 0.6f, 0.7f, 0.76f)] float aside, [Values(-4f, 0f, 4f)] float run)
        {
            const float Speed = 6f;
            Vector3 ofPillar = Run(false);
            Vector3 ofAnother = Run(true);
            Assert.AreEqual(ofPillar.x, ofAnother.x, 0.03f);
            Assert.AreEqual(ofPillar.z, ofAnother.z, 0.03f);

            Vector3 Run(bool isMover)
            {
                CharacterMover jumper = JumpOffTrain(Speed, run);
                Vector3 at = new(jumper.Position.x + Mathf.Sqrt(0.64f - aside * aside) + 0.2f, jumper.Position.y, aside);
                CapsuleCollider capsule;

                if (isMover)
                {
                    CharacterMover other = CreateMover(at);
                    other.IsDriven = true;
                    capsule = other.GetComponent<CapsuleCollider>();
                }
                else
                {
                    GameObject pillar = Create("Pillar", at);
                    capsule = pillar.AddComponent<CapsuleCollider>();
                    capsule.height = 1.8f;
                    capsule.radius = 0.4f;
                    capsule.center = new(0f, 0.9f, 0f);
                    pillar.SetActive(true);
                }

                Physics.SyncTransforms();
                bool hasTouched = false;

                for (int i = 0; i < 12; i++)
                {
                    Step();
                    hasTouched |= TryGetNormal(jumper, capsule, out _);
                }

                Assert.IsTrue(hasTouched, "setup");
                Vector3 kept = jumper.CaptureState().Simulation.GivenVelocity;
                created.ForEach(UnityEngine.Object.DestroyImmediate);
                created.Clear();
                return kept;
            }
        }

        /// <summary>One that goes along with the train is not in the way of it.</summary>
        [Test]
        public void AnotherThatJumpsOffTheSameTrain_TakesNothing([Values(0f, 2f)] float run, [Values] bool isPushed, [Values(0f, 0.3f)] float aside)
        {
            const float Speed = 6f;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 8f));
            CharacterMover jumper = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(new(0.9f, 0f, aside));
            float from = Time;
            move = () => train.MoveTo(Vector3.right * (Speed * (Time - from)), Quaternion.identity);
            jumper.MoveSpeed = 2f;

            if (isPushed)
            {
                jumper.ContactRule = _ => CharacterContact.Push;
            }

            Step(20);
            jumper.Jump();
            other.Jump();
            jumper.MoveInput = Vector3.right * Math.Sign(run);
            bool hasTouched = false;

            for (int i = 0; i < 15; i++)
            {
                Step();
                hasTouched |= TryGetNormal(jumper, other.GetComponent<CapsuleCollider>(), out _);
            }

            Assert.AreEqual(run > 0f, hasTouched, "setup");
            Assert.AreEqual(Speed, jumper.CaptureState().Simulation.GivenVelocity.x, 0.03f);
            Assert.AreEqual(Speed, other.CaptureState().Simulation.GivenVelocity.x, 0.03f);
            Assert.AreEqual(0f, jumper.CaptureState().Simulation.GivenVelocity.z, 0.03f);
        }

        /// <returns>One that rises, four ticks after the jump.</returns>
        private CharacterMover JumpOffTrain(float speed, float run)
        {
            float from = Time;
            MovingPlatform train = CreatePlatform(Vector3.zero, new(40f, 1f, 8f));
            CharacterMover jumper = CreateMover(Vector3.zero);
            move = () => train.MoveTo(Vector3.right * (speed * (Time - from)), Quaternion.identity);
            jumper.MoveSpeed = 4f;
            jumper.MoveInput = Vector3.right * Math.Sign(run);
            Step(20);
            jumper.Jump();
            Step(4);
            Assert.AreEqual(speed, jumper.CaptureState().Simulation.GivenVelocity.x, 0.03f, "setup");
            return jumper;
        }

        /// <summary>A blow down counts, whether the lift is there already when the tick begins or comes in it.</summary>
        [Test]
        public void Landing_WithABlow_OnALiftThatArrives([Values(19, 2027, 98113)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            int landings = 0;

            for (int i = 0; i < 60; i++)
            {
                deltaTime = GetRandomTick(random);
                Vector3 at = Vector3.forward * (50f * i);
                float from = Time;
                float rise = random(1f, 8f);
                MovingPlatform lift = CreatePlatform(at, new(40f, 1f, 40f));
                CharacterMover mover = CreateMover(at + Vector3.up * random(0.05f, 0.6f));
                move = () => lift.MoveTo(at + Vector3.up * (rise * (Time - from)), Quaternion.identity);
                Step((int)random(1f, 3.999f));

                if (mover.IsGrounded)
                {
                    continue;
                }

                float blow = random(4f, 14f);
                float before = mover.Velocity.y;
                mover.AddImpulse(Vector3.down * blow);
                Step();

                if (mover.LastResult.Landed)
                {
                    landings++;
                    // A tick moves at the speed of its middle, and they may meet at any time of it.
                    Assert.AreEqual(rise + blow - before + 20f * deltaTime, mover.LastResult.LandingSpeed, 10f * deltaTime + MaxError, $"{i}");
                }
            }

            Assert.Greater(landings, 5, "setup");
        }

        /// <summary>A blow that breaks the floor: it may come down on what is below in the same tick.</summary>
        [Test, Pairwise]
        public void GroundThatIsGone_LandingIsTold_HoweverSoonItComes([Values("disabled", "destroyed", "teleported")] string way, [Values(0.05f, 0.12f, 0.4f, 1f)] float height, [Values(0f, 4f, 8f, 60f)] float blow, [Values] bool isTrain)
        {
            MovingPlatform floor = CreatePlatform(Vector3.zero, new(4f, 0.04f, 4f));
            MovingPlatform below = CreatePlatform(Vector3.down * height, new(40f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);
            Vector3 way0 = Vector3.right * (isTrain ? 6f : 0f);
            move = () => below.MoveTo(Vector3.down * height + way0 * Time, Quaternion.identity);
            Step(5);
            Assert.IsTrue(mover.IsGrounded && mover.Support.gameObject == floor.gameObject, "setup");

            if (way == "disabled")
            {
                floor.gameObject.SetActive(false);
            }
            else if (way == "destroyed")
            {
                UnityEngine.Object.DestroyImmediate(floor.gameObject);
            }
            else
            {
                floor.Teleport(Vector3.forward * 50f, Quaternion.identity);
            }

            Physics.SyncTransforms();
            mover.AddImpulse(Vector3.down * blow);
            int landings = 0;
            bool isAtOnce = (blow + 20f * deltaTime) * deltaTime > height;
            float speed = 0f;
            Vector3 velocity = Vector3.zero;

            for (int i = 0; i < 40; i++)
            {
                Step();

                if (mover.LastResult.Landed)
                {
                    landings++;
                    Assert.AreEqual(isAtOnce, i == 0, $"tick {i}");
                    speed = mover.LastResult.LandingSpeed;
                    velocity = mover.Velocity;
                }
            }

            Assert.AreEqual(1, landings);
            Assert.AreEqual(Mathf.Sqrt(blow * blow + 40f * height), speed, 0.5f, "speed");

            // After a while in the air it slides back on the train. In the same tick it goes from one ground to the other as if it walked.
            TestAssert.AreEqual(-way0, velocity, "velocity", MaxError);
        }

        /// <summary>
        /// Something else is there by the time it is looked for, so close below that it stands at once. A game may exchange a floor like
        /// that: only a blow makes a landing of it.
        /// </summary>
        [Test, Pairwise]
        public void GroundThatIsExchanged_LandingIsTold_OnlyAfterABlow([Values("disabled", "destroyed", "trigger", "layer", "ignored", "stays")] string way, [Values(0f, 0.0005f, 0.004f)] float gap, [Values(0f, 0.12f)] float rise, [Values(0f, 8f)] float blow, [Values] bool isTrain)
        {
            BoxCollider floor = CreateBox(Vector3.down * 0.001f, new(400f, 0.002f, 4f));
            MovingPlatform lift = CreatePlatform(Vector3.down * 5f, new(40f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);
            Vector3 way0 = Vector3.right * (isTrain ? 6f : 0f);
            Step(5);
            Assert.AreSame(floor, mover.Support, "setup");
            lift.Teleport(Vector3.down * (gap + rise), Quaternion.identity);
            Physics.SyncTransforms();

            if (way != "stays")
            {
                LetThrough(floor, mover, way);
            }

            lift.MoveTo(Vector3.down * gap + way0 * deltaTime, Quaternion.identity);
            mover.AddImpulse(Vector3.down * blow);
            Step();
            bool isTold = way != "stays" && blow > 0f;
            Assert.IsTrue(mover.IsGrounded && mover.Support != null, "setup");
            Assert.AreEqual(isTold, mover.LastResult.Landed);
            Assert.AreEqual(isTold ? blow + rise / deltaTime : 0f, mover.LastResult.LandingSpeed, 0.5f, "speed");
            TestAssert.AreEqual(isTrain && way != "stays" ? Vector3.right * (Grip - 6f) : Vector3.zero, mover.Velocity, "velocity", MaxError);
        }

        /// <summary>The same for who jumps off again at once.</summary>
        [Test]
        public void GroundThatIsExchanged_LandingIsTold_AlsoWhenItJumps([Values(0f, 0.0005f, 0.004f)] float gap, [Values(0f, 2f)] float blow, [Values] bool isGone)
        {
            BoxCollider floor = CreateBox(Vector3.down * 0.001f, new(4f, 0.002f, 4f));
            CharacterMover mover = CreateMover(Vector3.up * 0.01f);
            Step(5);
            bool isOnFloor = mover.Support == floor;
            CreateBox(Vector3.down * (gap + 0.5f), new(30f, 1f, 30f));
            Physics.SyncTransforms();
            floor.enabled = !isGone;
            mover.AddImpulse(Vector3.down * blow);
            mover.Jump();
            Step();
            Assert.IsTrue(isOnFloor && mover.LastResult.Jumped && !mover.IsGrounded, "setup");
            Assert.AreEqual(isGone && blow > 0f, mover.LastResult.Landed);
            Assert.AreEqual(isGone ? blow : 0f, mover.LastResult.LandingSpeed, 0.5f, "speed");
        }

        /// <summary>
        /// A lift takes the place of the ground in the very tick in which it leaves that. It goes up with the lift, as one tick later, but
        /// what leads aside it only takes over as much as in any other tick.
        /// </summary>
        [Test, Pairwise]
        public void GroundThatIsExchanged_LiftsWhoLeavesIt([Values("disabled", "destroyed", "teleported", "trigger", "sinks")] string way, [Values(0f, 2f)] float blow, [Values] bool isJump, [Values(0f, 6f)] float aside)
        {
            const float Rise = 5.8f;
            Vector3[] velocities = new Vector3[2];

            for (int i = 0; i < 2; i++)
            {
                Vector3 at = Vector3.forward * (100f * i);
                MovingPlatform floor = CreatePlatform(at, new(20f, 0.002f, 4f));
                MovingPlatform lift = CreatePlatform(at + Vector3.down * 5f, new(40f, 1f, 10f));
                CharacterMover mover = CreateMover(at, i == 1);
                Step(5);
                Assert.IsTrue(mover.IsGrounded && mover.Support.gameObject == floor.gameObject, "setup");
                lift.Teleport(at + Vector3.down * (0.004f + Rise * deltaTime), Quaternion.identity);

                if (way == "disabled")
                {
                    floor.gameObject.SetActive(false);
                }
                else if (way == "destroyed")
                {
                    UnityEngine.Object.DestroyImmediate(floor.gameObject);
                }
                else if (way == "teleported")
                {
                    floor.Teleport(at + Vector3.forward * 50f, Quaternion.identity);
                }
                else if (way == "trigger")
                {
                    floor.GetComponent<Collider>().isTrigger = true;
                }
                else
                {
                    floor.MoveTo(at + new Vector3(aside, -3f, 0f) * deltaTime, Quaternion.identity);
                }

                Physics.SyncTransforms();
                lift.MoveTo(at + Vector3.down * 0.004f + Vector3.forward * (aside * deltaTime), Quaternion.identity);
                mover.AddImpulse(Vector3.up * (isJump ? -blow : 8f - blow));

                if (isJump)
                {
                    mover.Jump();
                }

                Step();
                Assert.IsTrue(mover.LastResult.Jumped == isJump && !mover.IsGrounded, "setup");
                velocities[i] = mover.Velocity;
            }

            Vector3 kept = new(way == "sinks" ? aside : 0f, Rise, way == "sinks" ? 0f : Mathf.Min(aside, Grip));
            TestAssert.AreEqual(kept, velocities[1] - velocities[0], "kept", MaxError);
        }

        /// <summary>It goes up as fast as the lift does where it took off, not where its run has led it by then.</summary>
        [Test]
        public void GroundThatIsExchanged_LiftsAsWhereItStood([Values(-10f, 0f, 10f)] float run, [Values(-2f, 2f)] float angle)
        {
            const float Arm = 5f;
            Vector3[] velocities = new Vector3[2];

            for (int i = 0; i < 2; i++)
            {
                Vector3 at = Vector3.forward * (100f * i);
                Vector3 foot = at + Vector3.right * (Arm * Mathf.Sign(angle));
                BoxCollider floor = CreateBox(foot + Vector3.down * 0.001f, new(3f, 0.002f, 4f));
                MovingPlatform lift = CreatePlatform(at + Vector3.down * 5f, new(30f, 0.2f, 10f));
                CharacterMover mover = CreateMover(foot, i == 1);
                Step(5);
                Assert.AreSame(floor, mover.Support, "setup");
                floor.enabled = false;
                lift.Teleport(at + Vector3.down * 0.004f, Quaternion.Euler(0f, 0f, -angle));
                Physics.SyncTransforms();
                lift.MoveTo(at + Vector3.down * 0.004f, Quaternion.identity);
                mover.AddImpulse(Vector3.right * run);
                mover.Jump();
                Step();
                Assert.IsTrue(mover.LastResult.Jumped && !mover.IsGrounded, "setup");
                velocities[i] = mover.Velocity;
            }

            // It turns about its middle, so at the height of the foot it also leads aside a little, by less than the ground can give in a tick.
            float turn = angle * Mathf.Deg2Rad / deltaTime;
            float aside = -turn * 0.409f;
            Assert.Less(Mathf.Abs(aside), Grip, "setup");
            TestAssert.AreEqual(new(aside, Mathf.Abs(turn) * Arm, 0f), velocities[1] - velocities[0], "kept", MaxError);
        }

        /// <summary>The faster one takes it up, also when it only runs over the edge. One that stands still does not hold it, as a floor does not.</summary>
        [Test]
        public void PlatformThatSinks_ThroughAnother_LeavesWhoRunsOverTheEdge([Values(0f, 5.8f)] float rise)
        {
            MovingPlatform floor = CreatePlatform(Vector3.zero, new(20f, 0.002f, 4f));
            MovingPlatform lift = CreatePlatform(Vector3.down * 5f, new(20f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.right * 9.9f);
            Step(5);
            Assert.IsTrue(mover.IsGrounded && mover.Support.gameObject == floor.gameObject, "setup");
            lift.Teleport(Vector3.down * (0.004f + rise * deltaTime), Quaternion.identity);
            Physics.SyncTransforms();
            floor.MoveTo(Vector3.down * (3f * deltaTime), Quaternion.identity);
            lift.MoveTo(Vector3.down * 0.004f, Quaternion.identity);
            mover.AddImpulse(Vector3.right * 30f);
            Step();
            Assert.IsNull(mover.Support, "setup");
            TestAssert.AreEqual(new(30f, rise > 0f ? rise : -3f, 0f), mover.Velocity, "velocity", MaxError);
        }

        /// <summary>A wall stops who is carried along: the lift counts where it stands, not where the platform would have brought it.</summary>
        [Test]
        public void PlatformThatSinks_ThroughAnother_LiftsAsWhereAWallHasStoppedIt([Values(3f, 6f)] float aside, [Values(-8f, 4f, 8f)] float angle, [Values] bool hasWall)
        {
            const float Rise = 5.8f;
            MovingPlatform floor = CreatePlatform(Vector3.zero, new(20f, 0.002f, 4f));
            MovingPlatform lift = CreatePlatform(Vector3.down * 5f, new(30f, 0.2f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);

            if (hasWall)
            {
                CreateBox(new(0.47f, 1f, 0f), new(0.1f, 8f, 6f));
            }

            Step(5);
            Assert.IsTrue(mover.IsGrounded && mover.Support.gameObject == floor.gameObject, "setup");
            lift.Teleport(Vector3.down * (0.004f + Rise * deltaTime), Quaternion.Euler(0f, 0f, -angle));
            Physics.SyncTransforms();
            floor.MoveTo(new Vector3(aside, -3f, 0f) * deltaTime, Quaternion.identity);
            lift.MoveTo(Vector3.down * 0.004f, Quaternion.identity);
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped && !mover.IsGrounded, "setup");
            Assert.AreEqual(hasWall ? 0.015f : aside * deltaTime, mover.Position.x, 0.005f, "setup");
            float rise = Rise + mover.Position.x * angle * Mathf.Deg2Rad / deltaTime;
            Assert.AreEqual(rise, mover.CaptureState().Simulation.GivenVelocity.y, MaxError);
        }

        /// <summary>
        /// From the tick in which a platform is gone or lets the character through it takes that nowhere. What the character has got from it
        /// before it keeps in the air. Other ground right below brakes it for as long as it is on that.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatLetsThrough_TakesNobodyAlong([Values("disabled", "inactive", "destroyed", "trigger", "layer", "ignored")] string way,
            [Values("nothing", "floor", "lift")] string below, [Values("stands", "jumps", "is thrown")] string how, [Values] bool wasMoving)
        {
            const float Rise = 5.8f;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.002f, 4f));
            MovingPlatform next = below == "nothing" ? null : CreatePlatform(Vector3.down * 5f, new(60f, 0.2f, 12f));
            CharacterMover mover = CreateMover(Vector3.zero);
            float speed = wasMoving ? 6f : 0f;
            move = () =>
            {
                if (deck != null && deck.isActiveAndEnabled)
                {
                    deck.MoveTo(deck.CaptureState().Position + Vector3.right * (speed * deltaTime), Quaternion.identity);
                }
            };
            Step(8);
            Assert.IsTrue(mover.IsGrounded && mover.Support.gameObject == deck.gameObject, "setup");
            Assert.AreEqual(speed, mover.PlatformVelocity.x, 0.001f, "setup");
            Vector3 start = mover.Position;
            speed = 6f;
            LetThrough(deck.GetComponent<Collider>(), mover, way);

            if (next != null)
            {
                Vector3 end = Vector3.down * 0.004f;
                next.Teleport(below == "lift" ? end + Vector3.down * (Rise * deltaTime) : end, Quaternion.identity);
                Physics.SyncTransforms();
                next.MoveTo(end, Quaternion.identity);
            }

            if (how == "jumps")
            {
                mover.Jump();
            }
            else if (how == "is thrown")
            {
                mover.AddImpulse(Vector3.up * 7f);
            }

            Step();
            bool stays = how == "stands" && next != null;
            float kept = wasMoving ? 6f : 0f;
            float slid = 0f;

            for (int i = 0; i < 5; i++)
            {
                kept = next != null && (stays || i == 0) ? Mathf.MoveTowards(kept, 0f, Grip) : kept;
                slid += kept * deltaTime;
            }

            float own = how == "stands" ? stays ? 0f : -0.4f : how == "jumps" ? 6.73f : 6.6f;
            Assert.AreEqual(stays, mover.IsGrounded);
            Assert.AreEqual(how == "jumps", mover.LastResult.Jumped);
            Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
            Assert.AreEqual(own + (below == "lift" && !stays ? Rise : 0f), mover.Velocity.y, MaxError);
            Step(4);
            Assert.AreEqual(start.x + slid, mover.Position.x, 0.0001f);
            TestAssert.AreEqual(Vector3.right * kept, Vector3.ProjectOnPlane(mover.Velocity, Vector3.up), "aside", 0.0001f);
        }

        /// <summary>A lift that lets the character through: it goes on up or down as fast, and a jump is not weaker for one on its way down.</summary>
        [Test]
        public void LiftThatLetsThrough_LeavesItsSpeed([Values(-5f, -1f, 3f, 5f)] float rise, [Values] bool jumps)
        {
            MovingPlatform lift = CreatePlatform(Vector3.zero, new(4f, 0.2f, 4f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => lift.MoveTo(Vector3.up * (rise * Mathf.Max(0f, Time - 3f * deltaTime)), Quaternion.identity);
            Step(10);
            Assert.AreEqual(rise, mover.PlatformVelocity.y, 0.001f, "setup");
            LetThrough(lift.GetComponent<Collider>(), mover, "ignored");

            if (jumps)
            {
                mover.Jump();
            }

            Step();
            Assert.AreEqual(jumps ? 6.73f + Mathf.Max(0f, rise) : rise - 0.4f, mover.Velocity.y, MaxError);
        }

        [Test]
        public void TurntableThatLetsThrough_LeavesItsSpeed([Values(-120f, 120f)] float turn, [Values(1f, 4f)] float distance)
        {
            MovingPlatform table = CreatePlatform(Vector3.zero, new(12f, 0.2f, 12f));
            CharacterMover mover = CreateMover(Vector3.right * distance);
            move = () => table.MoveTo(Vector3.zero, Quaternion.Euler(0f, turn * Time, 0f));
            Step(8);
            Vector3 arm = Vector3.ProjectOnPlane(mover.Position, Vector3.up);
            LetThrough(table.GetComponent<Collider>(), mover, "trigger");
            Step(5);
            Vector3 speed = Vector3.Cross(Vector3.up * (turn * Mathf.Deg2Rad), arm);
            TestAssert.AreEqual(speed, Vector3.ProjectOnPlane(mover.Velocity, Vector3.up), "velocity", 0.01f);
            TestAssert.AreEqual(arm + speed * (5f * deltaTime), Vector3.ProjectOnPlane(mover.Position, Vector3.up), "position", 0.005f);
        }

        /// <summary>What a wall has held back it does not get later, whether that is still there or not.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoWasHeldByAWall_FallsStraight([Values] bool isWallGone)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.2f, 4f));
            BoxCollider wall = CreateBox(new(0.7f, 1.2f, 0f), new(0.2f, 2f, 6f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            Step(10);
            float x = mover.Position.x;
            Assert.AreEqual(0.2f, x, 0.03f, "setup");
            Assert.AreEqual(6f, mover.PlatformVelocity.x, 0.001f, "setup");
            LetThrough(deck.GetComponent<Collider>(), mover, "ignored");
            wall.enabled = !isWallGone;
            Step(5);
            Assert.AreEqual(x, mover.Position.x, 0.001f);
            Assert.AreEqual(0f, mover.Velocity.x, 0.001f);
        }

        /// <summary>A wall that it runs into then stops it for good.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoMeetsAWall_StopsThere([Values(0.03f, 0.2f)] float gap)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.2f, 4f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            Step(8);
            float x = mover.Position.x;
            BoxCollider wall = CreateBox(new(x + 0.4f + gap + 0.1f, 0f, 0f), new(0.2f, 8f, 6f));
            Physics.SyncTransforms();
            LetThrough(deck.GetComponent<Collider>(), mover, "trigger");
            Step(3);
            Assert.AreEqual(x + gap, mover.Position.x, 0.02f);
            Assert.AreEqual(Vector3.zero, mover.CaptureState().Simulation.GivenVelocity);
            wall.enabled = false;
            Step(5);
            Assert.AreEqual(x + gap, mover.Position.x, 0.02f);
        }

        /// <summary>A blow down brings it to other ground in the same tick. It lands there and goes from one to the other as if it walked.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoReachesOtherGroundAtOnce_DoesNotSlide([Values(0f, 6f)] float speed, [Values(0f, 4f)] float run)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.002f, 4f));
            MovingPlatform next = CreatePlatform(Vector3.down * 0.06f, new(60f, 0.05f, 4f));
            CharacterMover mover = CreateMover(Vector3.zero);
            mover.MoveInput = Vector3.right;
            mover.MoveSpeed = run;
            move = () =>
            {
                deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
                next.MoveTo(new(speed * Time, -0.06f, 0f), Quaternion.identity);
            };
            Step(20);
            Assert.IsTrue(mover.Support.gameObject == deck.gameObject, "setup");
            LetThrough(deck.GetComponent<Collider>(), mover, "ignored");
            mover.AddImpulse(Vector3.down * 8f);
            Step();
            Assert.IsTrue(mover.IsGrounded && mover.Support.gameObject == next.gameObject, "setup");
            Assert.IsTrue(mover.LastResult.Landed);
            Assert.AreEqual(8.2f, mover.LastResult.LandingSpeed, 0.5f);
            TestAssert.AreEqual(Vector3.right * (run + 6f - speed), mover.Velocity, "velocity", MaxError);
            Step(8);
            TestAssert.AreEqual(Vector3.right * run, mover.Velocity, "later", MaxError);
        }

        /// <summary>
        /// Who has come down on it only in the tick before was not carried by it yet. It goes on with the speed that it came with, as its own:
        /// just like one that has never touched it.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatLetsThrough_WhoHasJustLanded_KeepsItsOwnSpeed([Values(0f, 6f)] float speed, [Values(0f, 3f)] float across, [Values(0f, 4f)] float run,
            [Values("disabled", "inactive", "destroyed", "trigger", "layer", "ignored")] string way)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 20f));
            CharacterMover[] movers = { CreateMover(Vector3.up * 0.5f), CreateMover(new(0f, 0.5f, 40f)) };
            move = () =>
            {
                if (deck != null && deck.isActiveAndEnabled)
                {
                    deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
                }
            };

            foreach (CharacterMover mover in movers)
            {
                mover.MoveInput = Vector3.right;
                mover.MoveSpeed = run;
                mover.AddImpulse(new(speed, 0f, across));
            }

            StepUntil(() => movers[0].LastResult.Landed);
            Assert.IsNotNull(movers[0].Support, "setup");
            LetThrough(deck.GetComponent<Collider>(), movers[0], way);
            Vector3 apart = Vector3.ProjectOnPlane(movers[1].Position - movers[0].Position, Vector3.up);
            Step(5);
            TestAssert.AreEqual(Vector3.ProjectOnPlane(movers[1].Velocity, Vector3.up), Vector3.ProjectOnPlane(movers[0].Velocity, Vector3.up), "velocity", 0.001f);
            TestAssert.AreEqual(apart, Vector3.ProjectOnPlane(movers[1].Position - movers[0].Position, Vector3.up), "way", 0.001f);
        }

        /// <summary>
        /// Who falls straight down on a platform slides there against its way at first. When the platform stops then, breaks or gets slower, that is
        /// no reason to go back.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoHasJustLanded_IsNotThrownBack([Values("stands", "slower", "no platform", "put elsewhere", "disabled", "destroyed")] string how,
            [Values(1, 2, 5, 9)] int ticksOnIt, [Values(0f, 3f)] float across)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 20f));
            Collider ground = deck.GetComponent<Collider>();
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            mover.AddImpulse(Vector3.forward * across);
            Vector3 place = Vector3.zero;
            float speed = 6f;
            move = () =>
            {
                if (deck != null && deck.isActiveAndEnabled && speed > 0f)
                {
                    deck.MoveTo(place += Vector3.right * (speed * deltaTime), Quaternion.identity);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 1);
            Assert.AreSame(ground, mover.Support, "setup");
            speed = how == "slower" ? 3f : 0f;

            switch (how)
            {
                case "no platform":
                    deck.enabled = false;
                    break;
                case "put elsewhere":
                    deck.Teleport(Vector3.down * 20f, Quaternion.identity);
                    Physics.SyncTransforms();
                    break;
                case "disabled" or "destroyed":
                    LetThrough(ground, mover, how);
                    break;
            }

            Vector3 last = mover.Position;

            for (int i = 0; i < 10; i++)
            {
                Step();
                Assert.GreaterOrEqual(mover.Position.x, last.x - 0.0001f, $"{i}");
                Assert.GreaterOrEqual(mover.Position.z, last.z - 0.0001f, $"{i}");
                last = mover.Position;
            }
        }

        /// <summary>
        /// The same with something in the way of the platform that it slides on, or with other ground just below. What holds it back there makes
        /// the platform no slower, and what it slides is over as soon as the platform is gone.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoHasJustLandedNextToSomething_IsNotThrownBack(
            [Values("floor", "floor, blow", "wall", "wall 5 cm on", "character")] string what,
            [Values("stands", "slower", "disabled", "destroyed", "trigger", "ends")] string how, [Values(1, 2, 4, 7)] int ticksOnIt)
        {
            bool hasFloor = what.StartsWith("floor");
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            Collider ground = deck.GetComponent<Collider>();
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);

            switch (what)
            {
                case "floor" or "floor, blow":
                    CreateBox(Vector3.down * (what == "floor" ? 0.505f : 0.549f), new(60f, 1f, 20f));
                    break;
                case "character":
                    CreateMover(Vector3.right * 0.82f).IsDriven = true;
                    break;
                default:
                    CreateBox(new(what == "wall" ? 0.52f : 0.55f, 2f, 0f), new(0.2f, 6f, 20f));
                    break;
            }

            Vector3 place = Vector3.zero;
            float speed = 6f;
            move = () =>
            {
                if (deck != null && deck.isActiveAndEnabled && speed > 0f)
                {
                    deck.MoveTo(place += Vector3.right * (speed * deltaTime), Quaternion.identity);
                }
            };
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 1);
            Assert.AreSame(ground, mover.Support, "setup");

            switch (how)
            {
                case "stands":
                    speed = 0f;
                    break;
                case "slower":
                    speed = 3f;
                    break;
                case "ends":
                    // Its end goes by below in this tick.
                    deck.Teleport(place += Vector3.right * (mover.Position.x + 29.5f - place.x + 0.6f), Quaternion.identity);
                    Physics.SyncTransforms();
                    break;
                default:
                    LetThrough(ground, mover, how);
                    break;
            }

            mover.AddImpulse(Vector3.down * (what == "floor, blow" ? 8f : 0f));
            float last = mover.Position.x;

            for (int i = 0; i < 10; i++)
            {
                Step();
                Assert.GreaterOrEqual(mover.Position.x, last - 0.0001f, $"{i}");
                last = mover.Position.x;
            }

            if (hasFloor && how is not "slower" and not "ends")
            {
                Assert.AreEqual(0f, mover.Velocity.x, 0.0001f);
            }
        }

        /// <summary>
        /// It attacks or dashes right after it has come down there, and keeps what it had until then. When the platform stops meanwhile or is gone,
        /// that does not lead it back either, for as long as that takes.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_InADashRightAfterTheLanding_LeadsNobodyBack([Values("stands", "slower", "destroyed", "goes on")] string how, [Values(0, 3)] int ticksBefore,
            [Values(0, 1, 3)] int ticksInPhase, [Values(0f, 45f, 90f)] float angle, [Values(0f, 4f)] float dash, [Values(1, 20)] int length)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.05f, 20f));
            Collider ground = deck.GetComponent<Collider>();
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            Vector3 place = Vector3.zero;
            float speed = 6f;
            move = () =>
            {
                if (deck != null && speed > 0f)
                {
                    deck.MoveTo(place += Vector3.right * (speed * deltaTime), Quaternion.identity);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksBefore);
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.right;
            Assert.IsTrue(mover.TryBeginPhase(new(direction, dash, length * deltaTime, 0f), 1, out _), "setup");
            Step(ticksInPhase);
            Assert.AreSame(ground, mover.Support, "setup");
            Vector3 given = GetGiven(mover);
            speed = how switch { "stands" => 0f, "slower" => 3f, _ => 6f };

            if (how == "destroyed")
            {
                LetThrough(ground, mover, how);
            }

            for (int i = 0; i < 12; i++)
            {
                Vector3 last = mover.Position;
                bool isInPhase = mover.ActivePhaseId != 0;
                Step();
                Vector3 way = Vector3.ProjectOnPlane(mover.Position - last, Vector3.up) / deltaTime;
                Vector3 own = isInPhase ? direction * dash : Vector3.zero;
                Assert.GreaterOrEqual((way - own).x, -0.005f, $"{i} {way}");

                // From a platform that stands still it has nothing but the phase, and what it has been given before.
                if (how == "stands")
                {
                    AssertSlidesOut(ref given, way - own, $"{i} {way}");
                }
            }
        }

        /// <summary>The same when one phase takes the place of another, and when it goes by displacement, as an animation does.</summary>
        [Test]
        public void PlatformThatStops_InSeveralPhases_LeadsNobodyBack([Values(0f, 30f, 60f, 90f)] float first, [Values(-45f, 0f, 45f, 90f, null)] float? second, [Values(0, 1, 3)] int ticksBetween,
            [Values] bool isGone)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.05f, 20f));
            Collider ground = deck.GetComponent<Collider>();
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            Vector3 place = Vector3.zero;
            bool isUnderWay = true;
            move = () =>
            {
                if (isUnderWay)
                {
                    deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            VelocityPhase GetPhase(float angle) => new(Quaternion.Euler(0f, angle, 0f) * Vector3.right, 0f, 0.4f, 0f, canceledBy: ~0u);
            Assert.IsTrue(mover.TryBeginPhase(GetPhase(first), 1, out _), "setup");
            Step(ticksBetween);
            VelocityPhase last = second.HasValue ? GetPhase(second.Value) : VelocityPhase.ByDisplacement(GravityMode.Apply, 0.4f, EntryVelocity.Keep);
            Assert.IsTrue(mover.TryBeginPhase(last, 1, out int id), "setup");
            Vector3 displacement = second.HasValue ? Vector3.zero : Vector3.left * 0.05f;
            Step(2);
            Assert.AreSame(ground, mover.Support, "setup");
            isUnderWay = false;
            Vector3 given = GetGiven(mover);

            if (isGone)
            {
                LetThrough(ground, mover, "destroyed");
            }

            for (int i = 0; i < 6; i++)
            {
                Vector3 before = mover.Position;
                Assert.IsTrue(second.HasValue || mover.MovePhase(id, displacement), "setup");
                Step();
                Vector3 way = Vector3.ProjectOnPlane(mover.Position - before - displacement, Vector3.up) / deltaTime;
                Assert.GreaterOrEqual(way.x, -0.005f, $"{i} {way}");

                if (!isGone)
                {
                    AssertSlidesOut(ref given, way, $"{i} {way}");
                }
            }
        }

        /// <summary>
        /// It runs ahead of the platform and something slower stops it there. Then it has no more speed of its own than that leaves it, so
        /// neither the end of the platform nor a jump over it gives it any back.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoWasStoppedAheadOfIt_StaysBehindThat([Values("walks", "walks slowly", "pushed")] string own, [Values(0f, 2f)] float pace,
            [Values("wall", "driven one", "one at a wall")] string by, [Values(1, 2, 4)] int ticksOfTouch, [Values("stands", "over floor", "gone", "jumps", "jumps over a kerb")] string how)
        {
            // The slow platform has nothing left of its slide by then where that wall goes on. Then it is a walk like any other.
            pace = own == "walks slowly" ? 0f : pace;
            float speed = own == "walks slowly" ? 3f : 6f;
            float height = how == "jumps" ? 0.5f : how == "jumps over a kerb" ? 0.4f : 2f;
            float width = by == "one at a wall" ? 0.8f : 0f;
            Vector3 place = new((own == "pushed" ? 1.45f : 1.3f) + width, 0f, 0f);
            Vector3 deckPlace = Vector3.zero;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            MovingPlatform wall = by == "driven one" ? null : CreatePlatform(place + Vector3.up * (height + 0.01f), new(0.2f, height, 6f));
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            CharacterMover other = by == "wall" ? null : CreateMover(place + (width > 0f ? Vector3.left * 0.51f : Vector3.right * 0.3f));

            if (by == "driven one")
            {
                other.IsDriven = true;
            }

            move = () =>
            {
                deck.MoveTo(deckPlace += Vector3.right * (speed * deltaTime), Quaternion.identity);
                place += Vector3.right * (pace * deltaTime);

                if (wall != null)
                {
                    wall.MoveTo(place + Vector3.up * (height + 0.01f), Quaternion.identity);
                }
                else
                {
                    other.MoveTo(place + Vector3.right * 0.3f);
                }
            };
            Step(4);
            mover.MoveInput = own == "pushed" ? Vector3.zero : Vector3.right;
            mover.MoveSpeed = own == "walks" ? 7f : 4f;
            mover.AddImpulse(own == "pushed" ? Vector3.right * 8f : Vector3.zero);
            StepUntil(() => mover.LastResult.Landed);
            StepUntil(() => place.x - width - 0.5f - mover.Position.x < 0.02f);
            Step(ticksOfTouch);
            Assert.AreSame(deck.GetComponent<Collider>(), mover.Support, "setup");
            mover.MoveInput = Vector3.zero;
            bool jumps = how.StartsWith("jumps");

            if (jumps)
            {
                mover.Jump();
            }
            else
            {
                move = null;
                (wall != null ? wall.gameObject : other.gameObject).SetActive(false);
            }

            if (by == "one at a wall" && !jumps)
            {
                other.gameObject.SetActive(false);
            }

            if (how == "over floor")
            {
                CreateBox(new(0f, -0.505f, 0f), new(90f, 1f, 20f));
            }

            if (how == "over floor" || how == "gone")
            {
                UnityEngine.Object.DestroyImmediate(deck.gameObject);
            }

            Physics.SyncTransforms();

            // Who jumps from the platform is taken along by it for one more tick, and nothing holds it above a kerb. And in the tick in which it gets there the platform has still brought it that last bit of the way.
            float more = how == "jumps over a kerb" ? Grip + 0.01f : how == "gone" && ticksOfTouch == 1 ? 0.5f : 0.03f;

            for (int i = 0; i < 10; i++)
            {
                Vector3 last = mover.Position;
                Step();
                float way = (mover.Position.x - last.x) / deltaTime;
                float left = jumps || how == "gone" ? pace : Mathf.Max(0f, pace - 0.8f * (i + 1));
                Assert.That(way, Is.InRange(-0.005f, left + more), $"{i}");
            }
        }

        /// <summary>A wall that leans towards it or away from it stops it like one that stands upright.</summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoWasStoppedByALeaningWall_StaysThere([Values(60f, 75f, 85f, 95f, 105f, 120f)] float lean, [Values(5f, 7f, 9f)] float push, [Values(0, 1, 4)] int ticksOfTouch)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            Vector3 place = Vector3.zero;
            move = () => deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
            StepUntil(() => mover.LastResult.Landed);
            mover.AddImpulse(Vector3.right * push);
            Quaternion turn = Quaternion.Euler(0f, 0f, lean);
            Collider wall = CreateBox(Vector3.zero, new(6f, 1f, 20f));
            wall.transform.rotation = turn;
            wall.transform.position = new Vector3(mover.Position.x + 1.1f, 0.02f, 0f) + turn * new Vector3(3f, -0.5f, 0f);
            Physics.SyncTransforms();
            Step(2);
            StepUntil(() => mover.LastResult.ActualDisplacement.x < 0.02f * (push - 3f));
            Step(ticksOfTouch);
            Assert.AreSame(deck.GetComponent<Collider>(), mover.Support, "setup");
            move = null;
            wall.gameObject.SetActive(false);
            Physics.SyncTransforms();

            for (int i = 0; i < 6; i++)
            {
                Vector3 last = mover.Position;
                Step();
                Assert.AreEqual(0f, (mover.Position - last).magnitude / deltaTime, 0.01f, $"{i}");
            }
        }

        /// <summary>A wall across at an angle leads it along. As it jumps there it goes on along that wall and never away from it.</summary>
        [Test]
        public void PlatformThatIsLeft_WhoSlidesAlongAWallAtAnAngle_GoesOnAlongIt([Values(30f, 45f, 60f)] float angle, [Values(0f, 8f)] float push, [Values(2, 4, 6)] int ticksOnIt)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 30f));
            Quaternion turn = Quaternion.Euler(0f, angle, 0f);
            Vector3 away = turn * Vector3.left;
            CreateBox(new Vector3(0.05f, 2.01f, 0f) - away * 1.02f, new(1f, 4f, 40f)).transform.rotation = turn;
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            Vector3 place = Vector3.zero;
            move = () => deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            mover.AddImpulse(Vector3.right * push);
            Step(ticksOnIt);
            mover.Jump();
            bool isAtWall = false;

            for (int i = 0; i < 12; i++)
            {
                Vector3 last = mover.Position;
                Step();
                Vector3 way = Vector3.ProjectOnPlane(mover.Position - last, Vector3.up) / deltaTime;
                Assert.IsTrue(!isAtWall || Vector3.Dot(way, away) < 0.05f, $"{i} {way}");
                isAtWall |= i > 0 && Vector3.Dot(way, away) > -0.005f;
            }

            Assert.IsTrue(isAtWall, "setup");
        }

        /// <summary>
        /// A dash up or down at an angle right after the landing. The slide has no part in what it does itself: it is not led up by it, and
        /// once the platform stops, is gone, or is gone in the dash, nothing of it is left. Who leaves the ground goes on with the platform.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_AroundADashAtAnAngle_LeadsNobodyOn([Values(90f, 60f, 45f, 20f, 0f, -45f, -60f)] float up, [Values(0f, 180f, 90f, 40f)] float aside,
            [Values] EntryVelocity entry, [Values(0f, 4f)] float dash, [Values(1, 2, 4)] int ticks, [Values("stands", "over floor", "gone in it", "goes on")] string how)
        {
            Vector3 beside = Vector3.forward * 40f;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            MovingPlatform still = CreatePlatform(beside, new(60f, 0.004f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            CharacterMover control = CreateMover(beside + Vector3.up * 0.5f);
            Vector3 place = Vector3.zero;
            move = () => deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
            StepUntil(() => mover.LastResult.Landed);
            Assert.IsTrue(control.LastResult.Landed, "setup");
            Vector3 direction = Quaternion.Euler(0f, aside, 0f) * Quaternion.Euler(0f, 0f, up) * Vector3.right;
            VelocityPhase phase = new(direction, dash, ticks * deltaTime, 0f, keepsGround: true, entryVelocity: entry);
            Assert.IsTrue(mover.TryBeginPhase(phase, 1, out _) && control.TryBeginPhase(phase, 1, out _), "setup");
            int end = how == "gone in it" ? ticks - 1 : ticks;
            bool isUp = false;
            Vector3 wayBefore = Vector3.zero;
            Vector3 given = Vector3.zero;

            for (int i = 0; i < ticks + 6; i++)
            {
                if (i == end && how != "goes on")
                {
                    given = GetGiven(mover);
                    move = null;

                    if (how != "stands")
                    {
                        CreateBox(new(0f, -0.505f, 0f), new(60f, 1f, 20f));
                        CreateBox(beside + Vector3.down * 0.505f, new(60f, 1f, 20f));
                        UnityEngine.Object.DestroyImmediate(deck.gameObject);
                        UnityEngine.Object.DestroyImmediate(still.gameObject);
                        Physics.SyncTransforms();
                    }
                }

                Vector3 last = mover.Position;
                Vector3 lastOfControl = control.Position;
                Step();
                Vector3 way = (mover.Position - last) / deltaTime;
                Vector3 expected = (control.Position - lastOfControl) / deltaTime;
                isUp |= !control.IsGrounded || !mover.IsGrounded;

                if (!isUp)
                {
                    Assert.AreEqual(expected.y, way.y, 0.005f, $"{i} {way} {expected}");
                }

                // What a phase that goes on in the air makes of the speed of the platform is another matter.
                if (i == 0 || ticks == 1)
                {
                    Assert.LessOrEqual(way.y, Mathf.Max(0f, expected.y) + 0.005f, $"{i} {way} {expected}");
                    Assert.That(way.x - expected.x, Is.InRange(-0.005f, 6.005f), $"{i} {way} {expected}");
                }

                if (how == "goes on")
                {
                    // Then nothing gives it back any of the slide at once.
                    Assert.IsTrue(isUp || i == 0 || i == end || (way - wayBefore).magnitude < 0.81f, $"{i} {way} {wayBefore}");
                }
                else if (i >= end && !isUp)
                {
                    AssertSlidesOut(ref given, way - expected, $"{i} {way} {expected}");
                }

                wayBefore = way;
            }
        }

        /// <summary>A dash right after the landing on a platform that goes on. Wherever it leads, the platform takes it along as it does anybody.</summary>
        [Test, Pairwise]
        public void PlatformThatIsLandedOn_ByWhoDashesAtAnyAngle_TakesItAlongAsAnybody(
            [Values(0f, 0.0001f, 0.001f, 0.1f, 1f, 15f, 30f, 44.99f, 45f, 60f, 90f)] float lean, [Values(0f, 45f, 90f, 180f)] float aside,
            [Values(EntryVelocity.Keep, EntryVelocity.DropVertical)] EntryVelocity entry, [Values(0f, 4f)] float dash, [Values(1, 4)] int ticks)
        {
            CharacterMover mover = LandOnBelt(6f);
            VelocityPhase phase = new(GetAim(lean, aside), dash, ticks * deltaTime, 0f, keepsGround: true, entryVelocity: entry);
            Assert.IsTrue(mover.TryBeginPhase(phase, 1, out _), "setup");
            bool hasLeft = false;

            for (int i = 0; i < ticks; i++)
            {
                Vector3 last = mover.Position;
                Step();

                // In the air it is given nothing more.
                if (!hasLeft)
                {
                    TestAssert.AreEqual(GetAim(lean, aside) * dash + Vector3.right * (Grip * (i + 1)), (mover.Position - last) / deltaTime, $"{i}", 0.01f);
                }

                hasLeft |= !mover.IsGrounded;
            }
        }

        /// <summary>However often the direction of the phase is given and trembles, that makes no difference to what the platform gives.</summary>
        [Test]
        public void PlatformThatIsLandedOn_ByWhoIsSteeredInAPhase_TakesItAlongAsAnybody(
            [Values("trembles", "leans more", "leans less", "turns", "turns upright")] string how, [Values(0f, 45f, 180f)] float aside)
        {
            CharacterMover mover = LandOnBelt(6f);

            Vector3 Aim(int tick) => how switch
            {
                "trembles" => GetAim(30f + (tick % 2 * 0.01f), aside),
                "leans more" => GetAim(tick * 6f, aside),
                "leans less" => GetAim(30f - (tick * 6f), aside),
                "turns" => GetAim(30f, aside + (tick * 18f)),
                _ => GetAim(tick == 0 ? 0f : 0.001f, aside + (tick * 90f)),
            };

            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(Aim(0), 0f, 6f * deltaTime, 0f, keepsGround: true), 1, out int id), "setup");

            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(i == 0 || mover.UpdatePhase(id, Aim(i), 0f), "setup");
                Vector3 last = mover.Position;
                Step();
                TestAssert.AreEqual(Vector3.right * (Grip * (i + 1)), (mover.Position - last) / deltaTime, $"{i}", 0.01f);
            }
        }

        /// <summary>A platform that gets slower while a phase drives it: it goes on from what it has, towards how fast that goes now.</summary>
        [Test]
        public void PlatformThatGetsSlower_InAPhaseThatLeansMore_GoesOnFromWhatItHas([Values(5f, 4f, 2f, 1f, 0f)] float slower, [Values(1, 2, 6)] int wait)
        {
            float speed = 6f;
            CharacterMover mover = LandOnBelt(() => speed);
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(Vector3.up, 0f, 20f * deltaTime, 0f, keepsGround: true), 1, out int id), "setup");
            Step(wait);
            float given = Mathf.Min(6f, wait * Grip);
            speed = slower;

            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(i != wait || mover.UpdatePhase(id, GetAim(30f, 0f), 0f), "setup");
                given = Mathf.MoveTowards(given, slower, Grip);
                Vector3 last = mover.Position;
                Step();
                TestAssert.AreEqual(Vector3.right * given, (mover.Position - last) / deltaTime, $"{i}", 0.01f);
            }
        }

        /// <summary>It goes on as fast as it is in the world, and no faster than what is there now.</summary>
        [Test]
        public void PlatformThatIsThereInstead_InAPhaseThatLeans_ThrowsNobodyBack([Values(5f, 4f, 2f, 0f)] float second, [Values(0f, 15f, 30f, 45f)] float lean)
        {
            // The first one is taken away in the phase. The other one is there instead, right below.
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            MovingPlatform belt = CreatePlatform(Vector3.zero, new(60f, 0.05f, 8f));
            Vector3 place = Vector3.zero;
            move = () => belt.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
            StepUntil(() => mover.LastResult.Landed);
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(GetAim(lean, 0f), 0f, 10f * deltaTime, 0f, keepsGround: true), 1, out _), "setup");
            Step();
            UnityEngine.Object.DestroyImmediate(belt.gameObject);
            MovingPlatform other = CreatePlatform(place, new(60f, 0.05f, 8f));
            Vector3 there = place;
            move = () => other.MoveTo(there += Vector3.right * (second * deltaTime), Quaternion.identity);
            Physics.SyncTransforms();
            Vector3 given = GetGiven(mover);

            for (int i = 0; i < 5; i++)
            {
                Vector3 last = mover.Position;
                Step();
                given = Vector3.MoveTowards(given, Vector3.right * second, Grip);
                TestAssert.AreEqual(given, (mover.Position - last) / deltaTime, $"{i}", 0.01f);
            }
        }

        /// <summary>Its slide stays along its ground, wherever up is by now.</summary>
        [Test]
        public void PlatformThatIsLandedOn_ByWhoTurnsInAPhase_LiftsNobody([Values(-30f, -10f, 10f, 30f)] float turn, [Values] bool turnsWithUp, [Values(0f, 20f)] float lean)
        {
            CharacterMover mover = LandOnBelt(6f);
            Vector3 aim = GetAim(lean, 0f);
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(aim, 0f, 10f * deltaTime, 0f, keepsGround: true, turnsWithUp: turnsWithUp), 1, out _), "setup");
            Step();
            mover.DesiredUp = Quaternion.Euler(0f, 0f, turn) * Vector3.up;

            for (int i = 0; i < 8; i++)
            {
                Step();
                float rise = Vector3.Dot(GetSlide(mover.CaptureState()), mover.Up);
                Assert.AreEqual(0f, rise, 0.005f, $"{i} {GetSlide(mover.CaptureState())}");
            }
        }

        /// <summary>A block that pushes it on faster than the platform has taken it along by then. That is not what the platform has given.</summary>
        [Test]
        public void PlatformThatIsLandedOn_ByWhoIsPushedInAPhase_TakesItAlongAsAnybody([Values(0f, 30f, 45f, 60f)] float turn, [Values(0f, 15f, 30f, 40f)] float lean)
        {
            CharacterMover mover = LandOnBelt(6f);
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(GetAim(lean, 0f), 0f, 100f * deltaTime, 0f, keepsGround: true), 1, out _), "setup");
            Action drive = move;
            Quaternion facing = Quaternion.Euler(0f, turn, 0f);
            Vector3 behind = mover.Position + (facing * Vector3.left * 0.52f) + (Vector3.up * 1.2f);
            MovingPlatform pusher = CreatePlatform(behind, new(0.2f, 1f, 2f));
            pusher.transform.rotation = facing;
            move = () =>
            {
                drive();
                pusher.MoveTo(behind += Vector3.right * (5f * deltaTime), facing);
            };
            Physics.SyncTransforms();
            int pushed = 0;

            for (int i = 1; i < 6; i++)
            {
                Vector3 last = mover.Position;
                Step();
                pushed += (mover.Position.x - last.x) / deltaTime > (Grip * i) + 0.1f ? 1 : 0;
                TestAssert.AreEqual(Vector3.right * (Grip * i), GetGiven(mover), $"{i}", 0.01f);
            }

            Assert.Greater(pushed, 0, "setup");
            UnityEngine.Object.DestroyImmediate(pusher.gameObject);
            move = drive;
            Physics.SyncTransforms();
            Vector3 before = mover.Position;
            Step();
            TestAssert.AreEqual(Vector3.right * 4.8f, (mover.Position - before) / deltaTime, "way", 0.01f);
        }

        /// <summary>One phase after the other, also where one comes right in the place of the other, makes no difference to what the platform gives.</summary>
        [Test]
        public void PlatformThatIsLandedOn_ByWhoDashesTwice_TakesItAlongAsAnybody([Values(15f, 30f, 40f)] float lean, [Values] bool isInItsPlace)
        {
            CharacterMover mover = LandOnBelt(6f);

            for (uint i = 1; i < 3; i++)
            {
                VelocityPhase phase = new(GetAim(lean, 0f), 0f, (isInItsPlace ? 10f : 1f) * deltaTime, 0f, canceledBy: uint.MaxValue, keepsGround: true);
                Assert.IsTrue(mover.TryBeginPhase(phase, i, out _), "setup");
                Step();
                TestAssert.AreEqual(Vector3.right * (Grip * i), GetGiven(mover), $"{i}", 0.01f);
            }
        }

        /// <summary>It is thrown up in a phase and comes down again on a platform that is slower by then. It goes on from what it had in the air.</summary>
        [Test]
        public void PlatformThatIsLandedOn_TwiceInAPhase_GoesOnFromWhatItHas([Values(0f, 1f, 2f, 4f)] float slower, [Values(15f, 30f, 40f)] float lean)
        {
            float speed = 6f;
            CharacterMover mover = LandOnBelt(() => speed);
            VelocityPhase phase = new(Vector3.up, 0f, 200f * deltaTime, 0f, GravityMode.Apply, keepsGround: true);
            Assert.IsTrue(mover.TryBeginPhase(phase, 1, out int id), "setup");
            Step();
            mover.AddImpulse(Vector3.up * 3f);
            StepUntil(() => !mover.IsGrounded, 5);
            float given = GetGiven(mover).x;
            Assert.Greater(given, 0.5f, "setup");
            speed = slower;
            StepUntil(() => mover.LastResult.Landed);
            Assert.AreEqual(given, GetGiven(mover).x, 0.01f, "in the air");
            Assert.IsTrue(mover.UpdatePhase(id, GetAim(lean, 0f), 0f), "setup");

            for (int i = 0; i < 4; i++)
            {
                given = Mathf.MoveTowards(given, slower, Grip);
                Vector3 last = mover.Position;
                Step();

                // Gravity leads it along the phase as well. That is its own speed.
                Vector3 own = Vector3.ProjectOnPlane(mover.OwnVelocity, Vector3.up);
                Assert.That(own.x, Is.InRange(-1e-3f, 0.25f * 20f * deltaTime * 2f * (i + 1)), $"{i}");
                TestAssert.AreEqual(Vector3.right * given, Vector3.ProjectOnPlane(mover.Position - last, Vector3.up) / deltaTime - own, $"{i}", 0.01f);
            }
        }

        /// <summary>What the phase gave ends with it, also against what the platform goes on to give.</summary>
        [Test]
        public void PlatformThatIsLandedOn_ByWhoDashesSlowly_LeavesNothingOfTheDash([Values(0.5f, 1f, 1.4f)] float dash, [Values(15f, 30f, 40f)] float lean, [Values(0f, 180f)] float aside)
        {
            CharacterMover mover = LandOnBelt(6f);
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(GetAim(lean, aside), dash, deltaTime, 0f, keepsGround: true), 1, out _), "setup");
            Step();
            Assert.AreEqual(0, mover.ActivePhaseId, "setup");
            bool isOnIt = mover.IsGrounded;
            Vector3 last = mover.Position;
            Step();
            Assert.AreEqual((isOnIt ? 2f : 1f) * Grip, (mover.Position.x - last.x) / deltaTime, 0.01f);
            Assert.LessOrEqual((mover.Position.y - last.y) / deltaTime, 0.005f);
        }

        /// <summary>From any tick on it goes on just the same: before the phase, in it, as it is steered, leaves the ground, and after it.</summary>
        [Test]
        public void WhoSlidesInAPhase_GoesOnTheSame_FromEveryTick([Values(0f, 1f, 4f)] float dash, [Values(EntryVelocity.Keep, EntryVelocity.DropVertical)] EntryVelocity entry)
        {
            CharacterMover mover = LandOnBelt(6f, out MovingPlatform belt);
            const int Ticks = 12;
            CharacterState[] states = new CharacterState[Ticks + 1];
            PlatformState[] belts = new PlatformState[Ticks + 1];
            Vector3[] places = new Vector3[Ticks + 1];
            Assert.IsTrue(mover.TryBeginPhase(new VelocityPhase(GetAim(5f, 0f), dash, 7f * deltaTime, 2f, keepsGround: true, entryVelocity: entry), 1, out int id), "setup");

            void Go(int tick)
            {
                if (tick is > 1 and < 6)
                {
                    mover.UpdatePhase(id, GetAim(5f + (tick * 6f), tick * 10f), dash);
                }

                Step();
            }

            for (int i = 0; i < Ticks; i++)
            {
                states[i] = mover.CaptureState();
                belts[i] = belt.CaptureState();
                places[i] = place;
                Go(i);
            }

            Vector3 end = mover.Position;
            Vector3 endVelocity = mover.Velocity;

            for (int from = 0; from < Ticks; from++)
            {
                belt.RestoreState(belts[from]);
                place = places[from];
                mover.RestoreState(states[from]);
                Physics.SyncTransforms();

                for (int i = from; i < Ticks; i++)
                {
                    Assert.IsTrue(GetSlide(states[i]).Equals(GetSlide(mover.CaptureState())), $"{from} {i}");
                    Go(i);
                }

                Assert.IsTrue(end.Equals(mover.Position) && endVelocity.Equals(mover.Velocity), $"{from}");
            }
        }

        private Vector3 place;

        private CharacterMover LandOnBelt(float speed) => LandOnBelt(() => speed);

        private CharacterMover LandOnBelt(Func<float> speed) => LandOnBelt(speed, out _);

        private CharacterMover LandOnBelt(float speed, out MovingPlatform belt) => LandOnBelt(() => speed, out belt);

        /// <summary>It has just come straight down on it, and slides as fast as that goes.</summary>
        private CharacterMover LandOnBelt(Func<float> speed, out MovingPlatform belt)
        {
            MovingPlatform deck = belt = CreatePlatform(Vector3.zero, new(60f, 0.05f, 30f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            place = Vector3.zero;
            move = () => deck.MoveTo(place += Vector3.right * (speed() * deltaTime), Quaternion.identity);
            StepUntil(() => mover.LastResult.Landed);
            Assert.AreEqual(speed(), GetSlide(mover.CaptureState()).magnitude, 0.005f, "setup");
            return mover;
        }

        /// <param name="lean">From upright, in degrees.</param>
        /// <param name="aside">Where to, seen from above: 0 is along x.</param>
        private static Vector3 GetAim(float lean, float aside)
        {
            float angle = lean * Mathf.Deg2Rad;
            float heading = aside * Mathf.Deg2Rad;
            return lean == 0f ? Vector3.up : new Vector3(Mathf.Sin(angle) * Mathf.Cos(heading), Mathf.Cos(angle), Mathf.Sin(angle) * Mathf.Sin(heading));
        }

        /// <summary>
        /// What it does itself goes on after the platform has stopped, or is gone over a floor, just as where it has always stood still: it
        /// walks against the platform or with it, or somebody has pushed it.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoMovesByItself_GoesOnAsOnStillGround(
            [Values("against", "with", "aside", "slantwise", "turned", "let go", "pushed on", "pushed far on", "pushed back", "pushed later", "wind", "slope")] string own,
            [Values("stands", "over floor", "slower")] string how, [Values(1, 2, 3, 5, 9)] int ticksOnIt)
        {
            Vector3 aside = Vector3.forward * 40f;
            Quaternion tilt = own == "slope" ? Quaternion.Euler(0f, 0f, 20f) : Quaternion.identity;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            MovingPlatform still = CreatePlatform(aside, new(60f, 0.004f, 20f));
            deck.Teleport(Vector3.zero, tilt);
            still.Teleport(aside, tilt);
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            CharacterMover control = CreateMover(aside + Vector3.up * 0.5f);
            Vector3 place = Vector3.zero;
            float speed = 6f;
            bool isWindy = own == "wind";
            move = () =>
            {
                if (speed > 0f)
                {
                    deck.MoveTo(place += tilt * Vector3.right * (speed * deltaTime), tilt);
                }

                if (isWindy)
                {
                    mover.AddAcceleration(Vector3.right * 60f);
                    control.AddAcceleration(Vector3.right * 60f);
                }
            };

            void Do(Action<CharacterMover> what)
            {
                what(mover);
                what(control);
            }

            Vector3 stick = own switch
            {
                "against" or "turned" or "let go" or "slope" => Vector3.left,
                "with" => Vector3.right,
                "aside" => Vector3.forward,
                "slantwise" => new(-0.6f, 0f, 0.8f),
                _ => Vector3.zero,
            };
            Vector3 push = own switch { "pushed on" => Vector3.right * 3f, "pushed far on" => Vector3.right * 9f, "pushed back" => Vector3.left * 3f, _ => Vector3.zero };
            Step(6);
            Do(it =>
            {
                it.MoveInput = stick;
                it.MoveSpeed = 4f;
                it.AddImpulse(push);
            });
            StepUntil(() => mover.LastResult.Landed);
            Assert.IsTrue(control.LastResult.Landed, "setup");

            for (int i = 1; i < ticksOnIt; i++)
            {
                if (i == 2)
                {
                    Do(it =>
                    {
                        it.MoveInput = own switch { "turned" => Vector3.right, "let go" => Vector3.zero, _ => stick };
                        it.AddImpulse(own == "pushed later" ? Vector3.right * 2.5f : Vector3.zero);
                    });
                }

                Step();
            }

            Assert.AreSame(deck.GetComponent<Collider>(), mover.Support, "setup");
            // Who has come to rest on the platform stops with it. Who still slides on it slides out.
            Vector3 given = how == "stands" && mover.CaptureState().Simulation.IsSettled ? Vector3.zero : Vector3.ProjectOnPlane(GetGiven(mover), Vector3.up);
            speed = how == "slower" ? 3f : 0f;
            isWindy = false;
            Do(it => it.MoveInput = Vector3.zero);

            if (how == "over floor")
            {
                foreach (MovingPlatform platform in new[] { deck, still })
                {
                    Transform at = platform.transform;
                    CreateBox(at.position - at.up * 0.505f, new(60f, 1f, 20f)).transform.rotation = at.rotation;
                    UnityEngine.Object.DestroyImmediate(platform.gameObject);
                }

                speed = 0f;
                Physics.SyncTransforms();
            }

            for (int i = 0; i < 14; i++)
            {
                Vector3 last = mover.Position;
                Vector3 lastOfControl = control.Position;
                Step();
                Vector3 way = Vector3.ProjectOnPlane(mover.Position - last, Vector3.up) / deltaTime;
                Vector3 expected = Vector3.ProjectOnPlane(control.Position - lastOfControl, Vector3.up) / deltaTime;

                if (how == "slower")
                {
                    // It comes to go along with that one from there.
                    Assert.GreaterOrEqual(way.x, Mathf.Min(expected.x, 2.7f) - 0.005f, $"{i} {way} {expected}");
                }
                else
                {
                    AssertSlidesOut(ref given, way - expected, $"{i} {way} {expected}");
                }
            }

            Assert.IsTrue(mover.IsGrounded, "setup");
        }

        /// <summary>
        /// Something pushes it along while it slides, or is just in its way. When that is gone as the platform stops, it has as little of
        /// both as on ground that stands still.
        /// </summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoWasPushedAlong_GoesOnAsOnStillGround([Values] bool isWall, [Values(0f, 3f, 6f, 8f)] float pace, [Values(0.03f, 0.28f)] float gap,
            [Values(-3f, 0f, 3f)] float push, [Values] bool isInDash, [Values(2, 4, 7)] int ticksOnIt)
        {
            const int Landing = 9;
            Vector3 aside = Vector3.forward * 40f;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.05f, 8f));
            CreatePlatform(aside, new(60f, 0.05f, 8f));
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            CharacterMover control = CreateMover(aside + Vector3.up * 0.4f);

            // It would touch them so much after the landing.
            Vector3 start = Vector3.left * ((isWall ? 0.52f : 0.82f) + gap + pace * Landing * deltaTime);
            start.y = isWall ? 2f : 0.4f;
            MovingPlatform[] walls = new MovingPlatform[2];
            CharacterMover[] others = new CharacterMover[2];

            for (int i = 0; i < 2; i++)
            {
                if (isWall)
                {
                    walls[i] = CreatePlatform(start + aside * i, new(0.2f, 3.8f, 4f));
                }
                else
                {
                    others[i] = CreateMover(start + aside * i);
                    others[i].IsDriven = true;
                }
            }

            Vector3 place = Vector3.zero;
            bool isUnderWay = true;
            move = () =>
            {
                if (!isUnderWay)
                {
                    return;
                }

                deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);

                for (int i = 0; i < 2; i++)
                {
                    Vector3 to = start + aside * i + Vector3.right * (pace * Time);

                    if (isWall)
                    {
                        walls[i].MoveTo(to, Quaternion.identity);
                    }
                    else
                    {
                        others[i].MoveTo(to);
                    }
                }
            };
            Physics.SyncTransforms();
            Step(5);
            mover.AddImpulse(Vector3.right * push);
            control.AddImpulse(Vector3.right * push);
            StepUntil(() => mover.LastResult.Landed);
            Assert.IsTrue(control.LastResult.Landed, "setup");

            if (isInDash)
            {
                Assert.IsTrue(mover.TryBeginPhase(new(Vector3.forward, 2f, 0.4f, 0f), 1, out _), "setup");
                Assert.IsTrue(control.TryBeginPhase(new(Vector3.forward, 2f, 0.4f, 0f), 1, out _), "setup");
            }

            Step(ticksOnIt - 1);
            isUnderWay = false;
            Vector3 given = GetGiven(mover);

            // On its slide it may have got past what has stopped the other one, or the other way round. The ground brakes that of each, but not in a dash.
            Vector3[] own = { mover.OwnVelocity, control.OwnVelocity };

            for (int i = 0; i < 2; i++)
            {
                (isWall ? walls[i].gameObject : others[i].gameObject).SetActive(false);
            }

            Physics.SyncTransforms();

            for (int i = 0; i < 8; i++)
            {
                Vector3 last = mover.Position;
                Vector3 lastOfControl = control.Position;
                Step();
                Vector3 way = (mover.Position - last - control.Position + lastOfControl) / deltaTime;

                for (int j = 0; j < 2 && !isInDash; j++)
                {
                    own[j] = Vector3.MoveTowards(own[j], Vector3.zero, Grip);
                }

                Vector3 more = own[0] - own[1];
                float share = more.magnitude > 0.02f ? Mathf.Clamp01(Vector3.Dot(way - Vector3.MoveTowards(given, Vector3.zero, Grip), more) / more.sqrMagnitude) : 0f;
                AssertSlidesOut(ref given, way - more * share, $"{i} {way} {more}");
            }
        }

        /// <summary>Its platform is gone, and another one just below goes as fast. After a tick in which that does not move it yet, it slides on as on one.</summary>
        [Test, Pairwise]
        public void PlatformThatIsGone_WhoMovesByItselfOverAnother_SlidesOnAsOnOne([Values(-3f, 0f, 3f)] float push, [Values(-1f, 0f, 1f)] float stick, [Values(1, 2, 4)] int ticksOnIt)
        {
            Vector3 aside = Vector3.forward * 40f;
            Vector3 low = Vector3.down * 0.005f;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            MovingPlatform below = CreatePlatform(low, new(60f, 0.004f, 20f));
            MovingPlatform whole = CreatePlatform(aside, new(60f, 0.004f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            CharacterMover control = CreateMover(aside + Vector3.up * 0.5f);
            move = () =>
            {
                Vector3 way = Vector3.right * (6f * Time);
                below.MoveTo(low + way, Quaternion.identity);
                whole.MoveTo(aside + way, Quaternion.identity);

                if (deck != null)
                {
                    deck.MoveTo(way, Quaternion.identity);
                }
            };
            Step(6);
            mover.AddImpulse(Vector3.right * push);
            control.AddImpulse(Vector3.right * push);
            mover.MoveInput = control.MoveInput = Vector3.right * stick;
            mover.MoveSpeed = control.MoveSpeed = 4f;
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 1);
            Assert.AreSame(deck.GetComponent<Collider>(), mover.Support, "setup");
            UnityEngine.Object.DestroyImmediate(deck.gameObject);
            Step();
            Assert.AreSame(below.GetComponent<Collider>(), mover.Support, "setup");

            for (int i = 0; i < 10; i++)
            {
                Assert.AreEqual(control.Velocity.x, mover.Velocity.x, 0.001f, $"{i}");
                float last = mover.Position.x - control.Position.x;
                Step();
                Assert.AreEqual(last, mover.Position.x - control.Position.x, 0.0001f, $"{i}");
            }
        }

        /// <summary>Who is frozen while it slides stands on the platform then. Nothing of the slide comes back.</summary>
        [Test]
        public void PlatformThatStops_WhoWasFrozenWhileItSlid_StaysThere([Values(1, 3)] int ticksFrozen, [Values] bool isGone)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            float place = 0f;
            float speed = 6f;
            move = () =>
            {
                if (deck != null)
                {
                    deck.MoveTo(Vector3.right * (place += speed * deltaTime), Quaternion.identity);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            Step();
            Assert.Less(mover.Velocity.x, -4f, "setup");
            mover.Frozen = true;
            Step(ticksFrozen);
            mover.Frozen = false;
            speed = 0f;

            if (isGone)
            {
                CreateBox(Vector3.down * 0.505f, new(60f, 1f, 20f));
                LetThrough(deck.GetComponent<Collider>(), mover, "destroyed");
                Physics.SyncTransforms();
            }

            float x = mover.Position.x;
            Step(5);

            // Where the platform is gone it has the speed of that, and slides out on the floor.
            float slid = 0f;

            for (int i = 1; isGone && i <= 5; i++)
            {
                slid += Mathf.Max(0f, 6f - (i * Grip)) * deltaTime;
            }

            Assert.AreEqual(x + slid, mover.Position.x, 0.0001f);
        }

        /// <summary>The stick is held in a dash, which does not walk. As the dash ends right then, that has slowed down nothing yet.</summary>
        [Test, Pairwise]
        public void PlatformThatStops_AsADashEndsWithTheStickHeld_GoesOnAsOnStillGround([Values(-6f, 6f)] float walk, [Values("stands", "over floor")] string how,
            [Values(1, 2, 5)] int length, [Values("aside", "slantwise", "by displacement", "canceled")] string dash)
        {
            Vector3 aside = Vector3.forward * 40f;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            MovingPlatform still = CreatePlatform(aside, new(60f, 0.004f, 20f));
            CharacterMover[] both = { CreateMover(Vector3.up * 0.5f), CreateMover(aside + Vector3.up * 0.5f) };
            Vector3 place = Vector3.zero;
            float speed = 6f;
            move = () =>
            {
                if (speed > 0f)
                {
                    deck.MoveTo(place += Vector3.right * (speed * deltaTime), Quaternion.identity);
                }

                foreach (CharacterMover it in both)
                {
                    if (dash == "by displacement" && it.ActivePhaseId != 0)
                    {
                        it.MovePhase(it.ActivePhaseId, Vector3.forward * 0.05f);
                    }
                }
            };
            StepUntil(() => both[0].LastResult.Landed);
            Step();

            foreach (CharacterMover it in both)
            {
                it.MoveInput = Vector3.right * Mathf.Sign(walk);
                it.MoveSpeed = Mathf.Abs(walk);
                float time = (dash == "canceled" ? 20 : length) * deltaTime;
                Vector3 direction = dash == "slantwise" ? new Vector3(1f, 0f, 1f).normalized : Vector3.forward;
                VelocityPhase phase = dash == "by displacement" ? VelocityPhase.ByDisplacement(GravityMode.Apply, time, EntryVelocity.Keep) : new(direction, 4f, time, 0f, canceledBy: ~0u);
                Assert.IsTrue(it.TryBeginPhase(phase, 1, out _), "setup");
            }

            Step(length);

            foreach (CharacterMover it in both)
            {
                Assert.AreEqual(dash == "canceled", it.ActivePhaseId != 0, "setup");
                it.TryCancelPhase(1);
                it.MoveInput = Vector3.zero;
            }

            speed = 0f;
            Vector3 given = GetGiven(both[0]);

            if (how == "over floor")
            {
                CreateBox(Vector3.down * 0.505f, new(60f, 1f, 20f));
                CreateBox(aside + Vector3.down * 0.505f, new(60f, 1f, 20f));
                UnityEngine.Object.DestroyImmediate(deck.gameObject);
                UnityEngine.Object.DestroyImmediate(still.gameObject);
                Physics.SyncTransforms();
            }

            for (int i = 0; i < 8; i++)
            {
                Vector3 last = both[0].Position;
                Vector3 lastOfControl = both[1].Position;
                Step();
                Vector3 way = (both[0].Position - last - both[1].Position + lastOfControl) / deltaTime;
                AssertSlidesOut(ref given, way, $"{i} {way}");
            }
        }

        /// <summary>A dash that drops what it had drops that it slides as well, also when its platform is gone in that very tick.</summary>
        [Test]
        public void PlatformThatIsGone_InTheTickInWhichADashDropsAllSpeed_LeavesNothingOfTheSlide([Values(-3f, 0f, 6f)] float next, [Values(1, 2, 4)] int ticksOnIt,
            [Values(0f, 4f)] float dash)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.004f, 20f));
            MovingPlatform below = CreatePlatform(Vector3.down * 0.005f, new(60f, 0.004f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            Vector3 place = Vector3.zero;
            Vector3 placeBelow = Vector3.down * 0.005f;
            move = () =>
            {
                below.MoveTo(placeBelow += Vector3.right * (next * deltaTime), Quaternion.identity);

                if (deck != null)
                {
                    deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 1);
            Assert.AreSame(deck.GetComponent<Collider>(), mover.Support, "setup");
            Vector3 given = GetGiven(mover);
            UnityEngine.Object.DestroyImmediate(deck.gameObject);
            Assert.IsTrue(mover.TryBeginPhase(new(Vector3.forward, dash, 0.4f, 0f, entryVelocity: EntryVelocity.Drop), 1, out _), "setup");
            Step();
            given = Vector3.MoveTowards(given, Vector3.right * next, Grip);
            Assert.AreSame(below.GetComponent<Collider>(), mover.Support, "setup");

            for (int i = 0; i < 8; i++)
            {
                Vector3 last = mover.Position;
                Step();
                Vector3 way = (mover.Position - last) / deltaTime;
                given = Vector3.MoveTowards(given, Vector3.right * next, Grip);
                TestAssert.AreEqual(given + Vector3.forward * dash, way, $"{i}", 0.01f);
            }
        }

        /// <summary>It comes down on the platform in the middle of a dash. What the platform took of that is over with it as well.</summary>
        [Test, Pairwise]
        public void PlatformThatStops_WhoLandsInADash_IsNotThrownBack([Values(0f, 45f, 90f)] float angle, [Values(0f, 4f)] float dash, [Values(1, 2, 4)] int ticksOnIt, [Values] bool isGone)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.05f, 20f));
            Collider ground = deck.GetComponent<Collider>();
            CharacterMover mover = CreateMover(Vector3.up * 0.3f);
            Vector3 place = Vector3.zero;
            bool isUnderWay = true;
            move = () =>
            {
                if (isUnderWay)
                {
                    deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
                }
            };
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.right;
            Assert.IsTrue(mover.TryBeginPhase(new(direction, dash, 1f, 0f, GravityMode.Apply), 1, out _), "setup");
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 1);
            Assert.AreSame(ground, mover.Support, "setup");
            isUnderWay = false;
            Vector3 given = GetGiven(mover);

            if (isGone)
            {
                LetThrough(ground, mover, "destroyed");
            }

            for (int i = 0; i < 10; i++)
            {
                Vector3 last = mover.Position;
                Step();
                Vector3 way = Vector3.ProjectOnPlane(mover.Position - last, Vector3.up) / deltaTime - direction * dash;
                Assert.GreaterOrEqual(way.x, -0.005f, $"{i} {way}");

                if (!isGone)
                {
                    AssertSlidesOut(ref given, way, $"{i} {way}");
                }
            }
        }

        /// <summary>A wall leads it aside while it slides, slowly. When the platform is gone, or ends there, it goes on along the wall just as slowly.</summary>
        [Test, Pairwise]
        public void PlatformThatIsGone_WhoSlidesAlongAWall_GoesOnAlongIt([Values(-60f, -30f, 30f, 60f)] float angle, [Values(2, 4, 6)] int ticksOnIt,
            [Values("destroyed", "trigger", "under its feet")] string how, [Values] bool isCharacter)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.05f, 20f));
            Collider ground = deck.GetComponent<Collider>();
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            Quaternion turn = Quaternion.Euler(0f, angle, 0f);

            if (isCharacter)
            {
                CreateMover(turn * Vector3.right * 0.801f).IsDriven = true;
            }
            else
            {
                CreateBox(turn * new Vector3(0.501f, 0f, 0f) + Vector3.up * 2f, new(0.2f, 6f, 20f)).transform.rotation = turn;
            }

            Vector3 place = Vector3.zero;
            move = () =>
            {
                if (deck != null)
                {
                    deck.MoveTo(place += Vector3.right * (6f * deltaTime), Quaternion.identity);
                }
            };
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 2);
            Vector3 last = mover.Position;
            Step();
            Assert.AreSame(ground, mover.Support, "setup");
            float before = Vector3.ProjectOnPlane(mover.Position - last, Vector3.up).magnitude / deltaTime;

            if (how == "under its feet")
            {
                // Its end comes by in this tick.
                deck.GetComponent<BoxCollider>().center += Vector3.right * (mover.Position.x - place.x + 30f);
                Physics.SyncTransforms();
            }
            else
            {
                LetThrough(ground, mover, how);
            }

            for (int i = 0; i < 14; i++)
            {
                last = mover.Position;
                bool isThere = deck != null && mover.Support == ground && !ground.isTrigger;
                Step();
                Vector3 way = Vector3.ProjectOnPlane(mover.Position - last, Vector3.up) / deltaTime;
                Assert.GreaterOrEqual(way.x, -0.005f, $"{i} {way} {before}");

                // As long as the platform is there, it takes it along faster and faster.
                before += isThere ? 1.7f : 0f;
                Assert.LessOrEqual(way.magnitude, before + 0.005f, $"{i} {way} {before}");
                before = isThere ? way.magnitude : before;
            }

            // Around the character it may get away and ride on.
            Assert.IsTrue(isCharacter || mover.Support is null, "setup");
        }

        /// <summary>The platform in the way of a wall goes by below. Who is held back there and slides has nothing of it, and falls straight down.</summary>
        [Test]
        public void PlatformThatEnds_WhoIsHeldByAWall_FallsStraight([Values(0.01f, 0.1f, 0.3f, 0.6f)] float left, [Values] bool jumps)
        {
            MovingPlatform deck = CreatePlatform(Vector3.right * (10f - left), new(20f, 0.1f, 20f));
            CreateBox(new(0.51f, 2f, 0f), new(0.2f, 8f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.3f);
            float x = 10f - left;
            bool isUnderWay = false;
            move = () =>
            {
                if (isUnderWay)
                {
                    deck.MoveTo(Vector3.right * (x += 6f * deltaTime), Quaternion.identity);
                }
            };
            Physics.SyncTransforms();

            // It starts in time for the landing, with that much still to go.
            StepUntil(() => mover.Position.y < 0.12f);
            isUnderWay = true;
            StepUntil(() => mover.LastResult.Landed || mover.Position.y < -0.2f);

            if (jumps)
            {
                mover.Jump();
            }

            for (int i = 0; i < 20; i++)
            {
                Step();
                Assert.Greater(mover.Position.x, -0.001f, $"{i}");
                Assert.Less(mover.Position.x, 0.02f, $"{i}");
            }
        }

        /// <summary>From one platform to the next it slides on as on one, however that lies there. One that is slower or stands still does not throw it back.</summary>
        [Test, Pairwise]
        public void SlideOntoAnotherPlatform_GoesOnAsOnOne([Values("beside", "below", "below, after a blow")] string how, [Values(-3f, 0f, 3f, 6f, 9f)] float next,
            [Values(1, 2, 4, 6)] int ticksOnIt)
        {
            const float Speed = 6f;
            const int Landing = 11;
            Vector3 aside = Vector3.forward * 100f;
            bool isBelow = how != "beside";
            float low = how == "below" ? -0.005f : isBelow ? -0.05f : 0f;
            int change = Landing + ticksOnIt;

            // The end of the first comes by below it in the tick after that, where it has slid to by then. From the next one on the second,
            // which begins there, has its own speed.
            float end = isBelow ? -100f : 0.008f * ticksOnIt * (ticksOnIt + 1) - 0.002f - Speed * change * deltaTime;
            change += isBelow ? 0 : 1;
            MovingPlatform first = CreatePlatform(Vector3.right * (end + 100f), new(200f, 0.004f, 20f));
            MovingPlatform second = CreatePlatform(new(isBelow ? 0f : end - 100f, low, 0f), new(200f, 0.004f, 20f));
            MovingPlatform whole = CreatePlatform(aside, new(200f, 0.004f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            CharacterMover other = CreateMover(aside + Vector3.up * 0.5f);
            Vector3 atFirst = first.transform.position;
            Vector3 atSecond = second.transform.position;
            move = () =>
            {
                float x = Speed * deltaTime * Mathf.Min(tick, change) + next * deltaTime * Mathf.Max(0, tick - change);

                if (first != null)
                {
                    first.MoveTo(atFirst + Vector3.right * Mathf.Max(x, Speed * Time), Quaternion.identity);
                }

                second.MoveTo(atSecond + Vector3.right * x, Quaternion.identity);
                whole.MoveTo(aside + Vector3.right * x, Quaternion.identity);
            };
            Physics.SyncTransforms();
            StepUntil(() => mover.LastResult.Landed);
            Assert.AreEqual(Landing, tick, "setup");
            Step(ticksOnIt - 1);
            Assert.AreSame(first.GetComponent<Collider>(), mover.Support, "setup");
            Step();

            if (isBelow)
            {
                UnityEngine.Object.DestroyImmediate(first.gameObject);
                mover.AddImpulse(Vector3.down * (how == "below" ? 0f : 8f));
            }

            Assert.AreEqual((other.Position - aside).x, mover.Position.x, 0.0001f, "setup");

            float way = 0f;

            for (int i = 0; i < 12; i++)
            {
                float last = mover.Position.x;
                Step();
                way = (mover.Position.x - last) / deltaTime;
                Assert.GreaterOrEqual(way, Mathf.Min(0f, next) - 0.005f, $"{i}");

                // It gets faster as it does on one, and by as much as the platform does.
                Assert.LessOrEqual(way, 0.8f * (ticksOnIt + i + 1) + Mathf.Max(0f, next - Speed) + 0.005f, $"{i}");
            }

            // Beside a platform that falls behind it slides on over the end of that, and what it has come from may still be there. So it may
            // where both go on alike.
            bool isBack = !isBelow && next <= Speed && ticksOnIt >= 4 && mover.Support == first.GetComponent<Collider>();
            Assert.IsTrue(isBack || mover.Support == second.GetComponent<Collider>(), "setup");
            Assert.AreEqual(isBack ? Speed : next, way, 0.005f);

            if (isBack)
            {
                return;
            }

            // What it lies on is new to it for a tick, in which it still falls on as it slid until then.
            float fall = how == "below, after a blow" ? 0.8f * (ticksOnIt + 1) : 0f;
            Assert.AreEqual((other.Position - aside).x, mover.Position.x, (Mathf.Max(Speed, Mathf.Abs(next)) + fall) * deltaTime + 0.001f);
        }

        /// <summary>A platform that gets faster for a while and then goes on as before has made no difference to what it slides.</summary>
        [Test]
        public void PlatformThatIsFasterForAWhile_WhoHasJustLanded_SlidesOn([Values(1, 3)] int ticksOnIt, [Values(1, 2)] int ticksFaster)
        {
            Vector3 aside = Vector3.forward * 100f;
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.1f, 20f));
            MovingPlatform even = CreatePlatform(aside, new(60f, 0.1f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            CharacterMover other = CreateMover(aside + Vector3.up * 0.5f);
            float x = 0f;
            float speed = 6f;
            move = () =>
            {
                deck.MoveTo(Vector3.right * (x += speed * deltaTime), Quaternion.identity);
                even.MoveTo(aside + Vector3.right * (6f * Time), Quaternion.identity);
            };
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt - 1);
            speed = 10f;
            Step(ticksFaster);
            speed = 6f;
            Step(2);
            Assert.AreEqual(other.Velocity.x, mover.Velocity.x, 0.001f);
            Assert.AreEqual((other.Position - aside).x, mover.Position.x, 0.001f);
        }

        /// <summary>What the character does itself on the platform goes on when that stops, also against its way.</summary>
        [Test]
        public void PlatformThatStops_WhoRunsThere_RunsOn([Values(-4f, 4f)] float run, [Values] bool hasLanded)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * (hasLanded ? 0.5f : 0f));
            mover.MoveInput = Vector3.right * Mathf.Sign(run);
            mover.MoveSpeed = Mathf.Abs(run);
            float x = 0f;
            float speed = 6f;
            move = () => deck.MoveTo(Vector3.right * (x += speed * deltaTime), Quaternion.identity);
            Step(40);
            Assert.AreEqual(run, mover.Velocity.x, 0.001f, "setup");
            speed = 0f;
            float start = mover.Position.x;
            Step(5);
            Assert.AreEqual(run, mover.Velocity.x, 0.001f);
            Assert.AreEqual(start + run * 5f * deltaTime, mover.Position.x, 0.001f);
        }

        /// <summary>It slides off the end of the platform to ground that stands still. There it stops, and does not slide back.</summary>
        [Test]
        public void SlideOffAPlatform_EndsOnOtherGround([Values(-0.05f, 0f, 0.05f)] float fromEnd)
        {
            MovingPlatform deck = CreatePlatform(Vector3.right * 10f, new(20f, 0.05f, 20f));
            BoxCollider still = CreateBox(new(0f, -0.12f, 0f), new(60f, 0.2f, 20f));
            CharacterMover mover = CreateMover(new(0.45f + fromEnd, 0.5f, 0f));
            float x = 10f;
            move = () =>
            {
                if (mover.Position.y < 0.15f)
                {
                    deck.MoveTo(Vector3.right * (x += 0.12f), Quaternion.identity);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            Assert.AreSame(deck.GetComponent<Collider>(), mover.Support, "setup");
            StepUntil(() => mover.Support == still);
            float start = mover.Position.x;
            float given = GetGiven(mover).x;
            float slid = 0f;

            for (int i = 1; i <= 10; i++)
            {
                slid += Mathf.Max(0f, given - (i * Grip)) * deltaTime;
            }

            Step(10);
            Assert.AreSame(still, mover.Support, "setup");
            Assert.AreEqual(start + slid, mover.Position.x, 0.001f);
        }

        /// <summary>However it came to stand there, a platform that has not carried it yet leaves it no speed.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoWasNotCarriedYet_FallsStraight([Values("ground gone", "put there", "phase", "frozen")] string how,
            [Values("trigger", "layer", "ignored")] string way)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 4f));
            Collider ground = deck.GetComponent<Collider>();
            BoxCollider above = CreateBox(new(0f, 0.001f, 0f), new(4f, 0.002f, 4f));
            float height = how == "frozen" ? -0.05f : 0f;
            move = () => deck.MoveTo(new(6f * Time, height, 0f), Quaternion.identity);
            above.enabled = how is "ground gone" or "phase";
            CharacterMover mover = CreateMover(Vector3.up * (how == "put there" ? 5f : 0f));
            mover.Frozen = how == "frozen";
            Physics.SyncTransforms();
            Step(3);

            switch (how)
            {
                case "ground gone":
                    Assert.AreSame(above, mover.Support, "setup");
                    above.enabled = false;
                    break;
                case "put there":
                    mover.Teleport(Vector3.zero);
                    break;
                case "phase":
                    Assert.IsTrue(mover.TryBeginPhase(new(Vector3.forward, 0f, deltaTime, 0f, keepsGround: false), 1, out _), "setup");
                    above.enabled = false;
                    break;
                case "frozen":
                    height = 0f;
                    break;
            }

            Step();
            mover.Frozen = false;
            Assert.IsNotNull(mover.Support, "setup");
            Assert.AreSame(ground, mover.Support, "setup");
            LetThrough(ground, mover, way);
            float x = mover.Position.x;
            Step(5);
            Assert.IsFalse(mover.IsGrounded, "setup");

            // Who is put on a platform stands still on it. Who comes onto it is taken along tick by tick.
            float given = how switch { "put there" => 6f, "ground gone" => Grip, _ => 0f };
            Assert.AreEqual(x + given * 5f * deltaTime, mover.Position.x, 0.0001f);
            Assert.AreEqual(given, mover.Velocity.x, 0.0001f);
        }

        /// <summary>
        /// From other ground it walks onto the platform. That takes it along from the next tick on, and only then it has that speed. Until
        /// then it has that of the ground before.
        /// </summary>
        [Test]
        public void PlatformThatLetsThrough_WhoHasJustWalkedOnIt_HasNoneOfItsSpeed([Values(0f, -6f, 6f)] float before, [Values(1, 2)] int ticksOnIt)
        {
            MovingPlatform first = CreatePlatform(Vector3.left * 10f, new(20f, 0.2f, 60f));
            MovingPlatform deck = CreatePlatform(Vector3.right * 10f, new(20f, 0.2f, 60f));
            CharacterMover mover = CreateMover(Vector3.left);
            mover.MoveInput = Vector3.right;
            mover.MoveSpeed = 4f;
            move = () =>
            {
                first.MoveTo(new(-10f, 0f, before * Time), Quaternion.identity);
                deck.MoveTo(new(10f, 0f, 6f * Time), Quaternion.identity);
            };
            StepUntil(() => mover.Support != null && mover.Support.gameObject == deck.gameObject);
            Step(ticksOnIt - 1);
            LetThrough(first.GetComponent<Collider>(), mover, "ignored");
            LetThrough(deck.GetComponent<Collider>(), mover, "ignored");
            float z = mover.Position.z;
            Step(5);
            Assert.AreEqual(z + (ticksOnIt == 1 ? before : Mathf.MoveTowards(before, 6f, Grip)) * 0.1f, mover.Position.z, 0.001f);
        }

        /// <summary>
        /// It walks from one platform over to another. Both are gone in the tick after that, before the other one has moved it, so it goes on
        /// as it has moved until then: also who has only just come down and still slides, and also where the other one is a floor.
        /// </summary>
        [Test]
        public void PlatformsThatAreGone_WhoHasJustGoneFromOneToTheOther_GoesOnAsItHasMoved([Values(6f, 9f, 3f, 0f, -6f, null)] float? next, [Values(-2.98f, -0.5f)] float from,
            [Values("disabled", "destroyed", "ignored")] string way)
        {
            Vector3 aside = Vector3.forward * 60f;
            Vector3 atSecond = Vector3.forward * 10f;
            MovingPlatform first = CreatePlatform(-atSecond, new(100f, 0.05f, 20f));
            MovingPlatform second = next.HasValue ? CreatePlatform(atSecond, new(100f, 0.05f, 20f)) : null;
            MovingPlatform whole = CreatePlatform(aside, new(100f, 0.05f, 40f));
            Collider ground = next.HasValue ? second.GetComponent<Collider>() : CreateBox(atSecond + Vector3.down * 0.025f, new(100f, 0.05f, 20f));
            CharacterMover mover = CreateMover(new(0f, 0.4f, from));
            CharacterMover control = CreateMover(aside + new Vector3(0f, 0.4f, from));
            bool isGone = false;
            move = () =>
            {
                if (isGone)
                {
                    return;
                }

                first.MoveTo(-atSecond + Vector3.right * (6f * Time), Quaternion.identity);
                whole.MoveTo(aside + Vector3.right * (6f * Time), Quaternion.identity);

                if (next.HasValue)
                {
                    second.MoveTo(atSecond + Vector3.right * (next.Value * Time), Quaternion.identity);
                }
            };
            Physics.SyncTransforms();
            mover.MoveInput = control.MoveInput = Vector3.forward;
            mover.MoveSpeed = control.MoveSpeed = 4f;
            StepUntil(() => mover.LastResult.Landed);
            Assert.AreSame(first.GetComponent<Collider>(), mover.Support, "setup");
            StepUntil(() => ReferenceEquals(mover.Support, ground));
            Assert.AreEqual(control.Position.x, mover.Position.x, 0.0001f, "setup");
            isGone = true;

            foreach (Collider it in new[] { first.GetComponent<Collider>(), ground, whole.GetComponent<Collider>() })
            {
                LetThrough(it, mover, way);

                if (way == "ignored")
                {
                    LetThrough(it, control, way);
                }
            }

            for (int i = 0; i < 6; i++)
            {
                Step();
                Assert.IsFalse(mover.IsGrounded, "setup");
                Assert.AreEqual(0f, (mover.Position + aside - control.Position).magnitude, 0.001f, $"{i} {mover.Velocity} {control.Velocity}");
            }

            Assert.Greater(mover.Velocity.x, 0.5f, "setup");
        }

        /// <summary>What another character has held back it does not get later either, also when that one is gone in the same tick.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoWasHeldByAnother_FallsStraight([Values] bool isDriven, [Values] bool isGone, [Values(1, 2)] int count)
        {
            // Its end is below the still ground, on which the other one stands.
            MovingPlatform deck = CreatePlatform(Vector3.left * 9.58f, new(20f, 0.2f, 4f));
            CreateBox(new(10.42f, -0.095f, 0f), new(20f, 0.2f, 4f));
            CharacterMover other = CreateMover(new(0.83f, 0.005f, 0f));
            CharacterMover[] held = new CharacterMover[count];
            other.IsDriven = isDriven;

            for (int i = 0; i < count; i++)
            {
                held[i] = CreateMover(Vector3.left * (0.81f * i));
            }

            move = () => deck.MoveTo(new(-9.58f + 6f * Time, 0f, 0f), Quaternion.identity);
            Step(6);
            Assert.AreSame(deck.GetComponent<Collider>(), held[0].Support, "setup");
            Assert.AreEqual(0f, held[0].Position.x, 0.03f, "setup");
            float x = held[^1].Position.x;
            LetThrough(deck.GetComponent<Collider>(), held[^1], "trigger");
            other.gameObject.SetActive(!isGone);
            Step(5);
            Assert.IsFalse(held[^1].IsGrounded, "setup");
            Assert.AreEqual(x, held[^1].Position.x, 0.001f);
        }

        /// <summary>Who rides along beside it holds nothing back, on a turntable either.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoRodeWithOthers_KeepsItsSpeed([Values(0f, 120f)] float turn, [Values] bool isLine)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 60f));
            CharacterMover[] riders = new CharacterMover[3];

            for (int i = 0; i < riders.Length; i++)
            {
                riders[i] = CreateMover(new Vector3(3f, 0f, 0f) + (isLine ? Vector3.right : Vector3.forward) * (0.81f * i));
            }

            move = () => deck.MoveTo(Vector3.right * (turn == 0f ? 6f * Time : 0f), Quaternion.Euler(0f, turn * Time, 0f));
            riders[0].MoveInput = isLine ? Vector3.right : Vector3.forward;
            riders[0].MoveSpeed = 1f;
            Step(8);
            riders[0].MoveInput = Vector3.zero;
            Assert.AreEqual(1, riders[0].Contacts.Length, "setup");
            Vector3[] speeds = new Vector3[riders.Length];

            for (int i = 0; i < riders.Length; i++)
            {
                speeds[i] = turn == 0f ? Vector3.right * 6f : Vector3.Cross(Vector3.up * (turn * Mathf.Deg2Rad), Vector3.ProjectOnPlane(riders[i].Position, Vector3.up));
            }

            for (int i = 0; i < riders.Length; i++)
            {
                TestAssert.AreEqual(speeds[i], riders[i].CaptureState().Simulation.GivenVelocity, $"{i}", 0.02f);
            }

            LetThrough(deck.GetComponent<Collider>(), riders[0], "trigger");
            Step(5);

            for (int i = 1; i < riders.Length; i++)
            {
                TestAssert.AreEqual(speeds[i], Vector3.ProjectOnPlane(riders[i].Velocity, Vector3.up), $"{i}", 0.02f);
            }
        }

        /// <summary>Down may be somewhere else in the tick in which the platform lets it through, or in every tick, as on a planet.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoIsTurned_KeepsItsSpeed([Values(0.5f, 5f)] float turn, [Values] bool inEveryTick, [Values("disabled", "trigger", "layer", "ignored")] string way)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 20f));
            CharacterMover mover = CreateMover(Vector3.zero);
            float angle = 0f;
            move = () =>
            {
                deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
                angle += inEveryTick ? turn : 0f;
                mover.DesiredUp = Quaternion.Euler(angle, 0f, 0f) * Vector3.up;
            };
            Step(6);
            Assert.IsTrue(mover.IsGrounded, "setup");
            LetThrough(deck.GetComponent<Collider>(), mover, way);
            angle += inEveryTick ? 0f : turn;
            float x = mover.Position.x;
            Step(5);
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.AreEqual(x + 0.6f, mover.Position.x, 0.001f);
        }

        /// <summary>It only grazes other ground in that tick and flies on. That takes nothing of what the platform has given, while who was thrown slows down in the air.</summary>
        [Test]
        public void PlatformThatLetsThrough_WhoGrazesALedge_FliesOnWithItsSpeed()
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(80f, 0.01f, 8f));
            CharacterMover[] movers = { CreateMover(Vector3.zero), CreateMover(Vector3.forward * 40f) };
            move = () => deck.MoveTo(Vector3.right * (28f * Time), Quaternion.identity);
            CreateBox(new(0f, -0.005f, 40f), new(4f, 0.01f, 4f)).gameObject.name = "Still";
            Physics.SyncTransforms();
            Step(8);
            LetThrough(movers[1].Support, movers[1], "disabled");
            LetThrough(deck.GetComponent<Collider>(), movers[0], "ignored");
            Vector3[] starts = { movers[0].Position, movers[1].Position };

            foreach (Vector3 start in starts)
            {
                CreateBox(new(start.x - 0.85f, -0.295f, start.z), new(2f, 0.5f, 5f));
            }

            Physics.SyncTransforms();
            movers[0].AddImpulse(Vector3.down * 10f);
            movers[1].AddImpulse(new(28f, -10f, 0f));
            Step();
            Assert.IsTrue(movers[0].LastResult.Landed && movers[1].LastResult.Landed, "setup");
            Assert.IsTrue(movers[0].Support == null && movers[1].Support == null, "setup");
            Step(5);
            Assert.AreEqual(28f, movers[0].Velocity.x, 0.001f);
            Assert.AreEqual(28f * 6f * deltaTime, movers[0].Position.x - starts[0].x, 0.001f);
            Assert.Less(movers[1].Velocity.x, 27.9f);
        }

        [Test]
        public void PlatformThatLetsThrough_LeavesNoSpeed_WhereThatIsSwitchedOffOrTheCharacterFrozen([Values] bool isKept)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.2f, 4f));
            CharacterMover mover = CreateMover(Vector3.zero, isKept);
            move = () => deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            Step(8);
            float x = mover.Position.x;
            LetThrough(deck.GetComponent<Collider>(), mover, "ignored");
            mover.Frozen = isKept;
            Step();
            mover.Frozen = false;
            Step(4);
            Assert.IsFalse(mover.IsGrounded, "setup");
            Assert.AreEqual(x, mover.Position.x, 0.0001f);
            Assert.AreEqual(0f, mover.Velocity.x, 0.0001f);
        }

        /// <summary>A dash along the ground goes where it leads. Across that the speed of the platform stays, as with any other.</summary>
        [Test]
        public void PlatformThatLetsThrough_InADash_LeavesWhatLeadsAcross([Values] bool hasBegun, [Values] EntryVelocity entry)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.2f, 40f));
            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => deck.MoveTo(new Vector3(6f, 0f, 3f) * Time, Quaternion.identity);
            Step(8);
            Assert.IsTrue(mover.TryBeginPhase(new(Vector3.forward, 10f, 0.3f, 10f, entryVelocity: entry), 1, out _), "setup");

            if (hasBegun)
            {
                Step(3);
            }

            Vector3 start = mover.Position;
            LetThrough(deck.GetComponent<Collider>(), mover, "trigger");
            Step(3);
            bool isDropped = entry == EntryVelocity.Drop && !hasBegun;
            Assert.AreEqual(start.x + (isDropped ? 0f : 0.36f), mover.Position.x, 0.001f);
            Assert.AreEqual(start.z + 0.6f + (hasBegun ? 0.18f : 0f), mover.Position.z, 0.001f);
        }

        /// <summary>A jump off a slope that lets the character through in that tick rises as high, however fast the slope was under way.</summary>
        [Test]
        public void SlopeThatLetsThrough_JumpIsAsHigh([Values(0f, -6f, 6f)] float speed, [Values(0f, 4f)] float run)
        {
            Quaternion tilt = Quaternion.Euler(0f, 0f, 20f);
            MovingPlatform slope = CreatePlatform(Vector3.zero, new(80f, 0.2f, 6f));
            slope.Teleport(Vector3.zero, tilt);
            Physics.SyncTransforms();
            CharacterMover mover = CreateMover(Vector3.up * 0.05f);
            mover.MoveInput = Vector3.right;
            mover.MoveSpeed = run;
            move = () => slope.MoveTo(Vector3.right * (speed * Time), tilt);
            Step(25);
            Assert.IsTrue(mover.IsGrounded, "setup");
            LetThrough(slope.GetComponent<Collider>(), mover, "ignored");
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped, "setup");
            Assert.AreEqual(6.73f + run * Mathf.Sin(20f * Mathf.Deg2Rad), mover.Velocity.y, MaxError);
            Assert.AreEqual(speed, mover.CaptureState().Simulation.GivenVelocity.x, MaxError);
        }

        /// <summary>Who has come down on the slope only in the tick before does not climb it with the speed that it came with.</summary>
        [Test]
        public void SlopeThatIsGone_JumpOfWhoHasJustLanded_IsAsHigh([Values(-6f, 6f)] float speed, [Values("disabled", "ignored")] string way)
        {
            Quaternion tilt = Quaternion.Euler(0f, 0f, 20f);
            MovingPlatform slope = CreatePlatform(Vector3.zero, new(80f, 0.2f, 6f));
            slope.Teleport(Vector3.zero, tilt);
            Physics.SyncTransforms();
            CharacterMover mover = CreateMover(Vector3.up * 0.4f);
            mover.AddImpulse(Vector3.right * speed);
            mover.MoveInput = Vector3.right * Mathf.Sign(speed);
            mover.MoveSpeed = Mathf.Abs(speed);
            float x = 0f;
            move = () =>
            {
                if (slope.GetComponent<Collider>().enabled)
                {
                    slope.MoveTo(Vector3.right * (x += speed * deltaTime), tilt);
                }
            };
            StepUntil(() => mover.LastResult.Landed);
            Assert.IsTrue(mover.IsGrounded, "setup");
            LetThrough(slope.GetComponent<Collider>(), mover, way);

            // It may have come down a little faster or slower than the slope goes. Up the slope that counts.
            float climb = Mathf.Max(0f, mover.Velocity.x * Mathf.Tan(20f * Mathf.Deg2Rad));
            Assert.Less(climb, 0.3f, "setup");
            mover.MoveInput = Vector3.zero;
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped, "setup");
            Assert.AreEqual(6.73f + climb, mover.Velocity.y, MaxError);
            Assert.AreEqual(speed, mover.Velocity.x, 0.5f);
        }

        /// <summary>Also while it still slides on a platform that then stops.</summary>
        [Test]
        public void PlatformThatStops_CanBePlayedAgain([Values(0, 3)] int ticksOnIt)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(60f, 0.2f, 20f));
            CharacterMover mover = CreateMover(Vector3.up * 0.5f);
            Vector3 place = Vector3.zero;
            float speed = 6f;
            move = () => deck.MoveTo(place += Vector3.right * (speed * deltaTime), Quaternion.identity);
            StepUntil(() => mover.LastResult.Landed);
            Step(ticksOnIt);
            (CharacterState, PlatformState, Vector3) before = (mover.CaptureState(), deck.CaptureState(), place);
            speed = 0f;
            Step(5);
            CharacterState once = mover.CaptureState();
            deck.RestoreState(before.Item2);
            mover.RestoreState(before.Item1, deck.GetComponent<Collider>());
            place = before.Item3;
            Step(5);
            Assert.AreEqual(once, mover.CaptureState());
            Assert.AreEqual(0f, mover.Velocity.x, 0.0001f);
        }

        /// <summary>The tick in which the platform lets it through can be played again from the state before.</summary>
        [Test]
        public void PlatformThatLetsThrough_CanBePlayedAgain([Values(0, 1, 2)] int ticksBefore, [Values] bool jumps, [Values] bool hasJustLanded)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, new(40f, 0.2f, 4f));
            BoxCollider wall = CreateBox(new(1.5f, 1.2f, 0f), new(0.2f, 2f, 6f));
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(new(-0.9f, 0f, 0.3f));
            Collider ground = deck.GetComponent<Collider>();
            move = () => deck.MoveTo(Vector3.right * (6f * Time), Quaternion.identity);
            Step(8 - ticksBefore);

            if (hasJustLanded)
            {
                mover.Teleport(mover.Position + new Vector3(0.1f, 0.3f, 0f));
                StepUntil(() => mover.LastResult.Landed);
                Assert.AreNotEqual(Vector3.zero, GetSlide(mover.CaptureState()), "setup");
            }

            (CharacterState, CharacterState, PlatformState) before = (mover.CaptureState(), other.CaptureState(), deck.CaptureState());
            int first = tick;
            CharacterState[] Play()
            {
                CharacterState[] states = new CharacterState[20];
                Step(ticksBefore);
                LetThrough(ground, mover, "ignored");

                if (jumps)
                {
                    mover.Jump();
                }

                for (int i = 0; i < 20; i += 2)
                {
                    Step();
                    states[i] = mover.CaptureState();
                    states[i + 1] = other.CaptureState();
                }

                return states;
            }

            CharacterState[] once = Play();
            Physics.IgnoreCollision(mover.GetComponent<Collider>(), ground, false);
            tick = first;
            deck.RestoreState(before.Item3);
            mover.RestoreState(before.Item1, ground);
            other.RestoreState(before.Item2, ground);
            CharacterState[] again = Play();

            for (int i = 0; i < once.Length; i++)
            {
                Assert.AreEqual(once[i], again[i], $"{i}");
            }

            Assert.IsNotNull(wall);
        }

        /// <summary>
        /// One part of a platform is gone and another one is right below. That it lets the character through makes no difference to its being switched
        /// off, also when the platform is put elsewhere in the same tick.
        /// </summary>
        [Test, Pairwise]
        public void PartThatLetsThrough_IsAsOneThatIsSwitchedOff([Values("trigger", "layer", "ignored")] string way, [Values(0f, 0.3f, 60f)] float put,
            [Values(-5.8f, 0f, 5.8f)] float rise, [Values(0f, 6f)] float aside, [Values] bool jumps)
        {
            (Vector3 Way, Vector3 Velocity, bool Jumped, bool IsGrounded)[] results = new (Vector3, Vector3, bool, bool)[2];

            for (int i = 0; i < 2; i++)
            {
                Vector3 at = Vector3.forward * (i * 40f);
                MovingPlatform platform = CreatePlatform(at, new(40f, 0.002f, 4f));
                BoxCollider lower = platform.gameObject.AddComponent<BoxCollider>();
                lower.size = new(40f, 0.2f, 4f);
                lower.center = Vector3.down * 0.102f;

                // On a child, so that it can have a layer of its own.
                BoxCollider upper = new GameObject("Part").AddComponent<BoxCollider>();
                upper.transform.SetParent(platform.transform, false);
                upper.center = Vector3.down * 0.001f;
                upper.size = new(40f, 0.002f, 4f);
                UnityEngine.Object.DestroyImmediate(platform.GetComponent<BoxCollider>());
                CharacterMover mover = CreateMover(at);
                mover.JumpTolerance = 0f;
                Physics.SyncTransforms();
                Step(5);
                Assert.IsTrue(mover.IsGrounded && mover.Support == upper, "setup");
                Vector3 there = platform.CaptureState().Position + Vector3.right * put;

                if (put != 0f)
                {
                    platform.Teleport(there, Quaternion.identity);
                }

                LetThrough(upper, mover, i == 0 ? "disabled" : way);
                platform.MoveTo(there + new Vector3(aside, rise, 0f) * deltaTime, Quaternion.identity);

                if (jumps)
                {
                    mover.Jump();
                }

                Step();
                results[i] = (mover.Position - at, mover.Velocity, mover.LastResult.Jumped, mover.IsGrounded);
            }

            TestAssert.AreEqual(results[0].Way, results[1].Way, "way", 0.0001f);
            TestAssert.AreEqual(results[0].Velocity, results[1].Velocity, "velocity", 0.0001f);
            Assert.AreEqual(results[0].Jumped, results[1].Jumped);
            Assert.AreEqual(results[0].IsGrounded, results[1].IsGrounded);
        }

        /// <summary>A platform that is put elsewhere leaves its riders behind. What it does then is nothing to them, whichever part of it is below by now.</summary>
        [Test]
        public void PlatformThatIsPutElsewhere_DoesNotLiftWhoJumps([Values(-0.3f, 0f, 0.3f)] float seam, [Values(-5f, -1f, 1f, 5f, 60f)] float way)
        {
            MovingPlatform platform = CreatePlatform(Vector3.right * (seam - 5f), new(10f, 1f, 10f));
            BoxCollider part = platform.gameObject.AddComponent<BoxCollider>();
            part.size = new(10f, 1f, 10f);
            part.center = platform.GetComponent<BoxCollider>().center + Vector3.right * 10f;
            CharacterMover mover = CreateMover(Vector3.zero);
            Step(5);
            Assert.IsTrue(mover.IsGrounded, "setup");
            Vector3 there = platform.CaptureState().Position + Vector3.right * way;
            platform.Teleport(there, Quaternion.identity);
            Physics.SyncTransforms();
            platform.MoveTo(there + Vector3.up * 0.116f, Quaternion.identity);
            mover.Jump();
            Step();
            Assert.IsTrue(mover.LastResult.Jumped, "setup");
            Assert.AreEqual(6.73f, mover.Velocity.y, MaxError);
            Assert.AreEqual(Vector3.zero, mover.CaptureState().Simulation.GivenVelocity);
        }

        /// <summary>A phase that does not keep the ground takes a platform for a wall: it finds none below when that sinks, but goes on along it.</summary>
        [Test]
        public void Dash_OnAPlatformThatSinks_DoesNotLand([Values(0f, -0.3f)] float lead, [Values(1f, 3f)] float sinking, [Values(1, 80)] int parts)
        {
            float length = 40f / parts;
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(length, 1f, 10f));

            for (int i = 1; i < parts; i++)
            {
                BoxCollider part = platform.gameObject.AddComponent<BoxCollider>();
                part.size = new(length, 1f, 10f);
                part.center = new(length * (i % 2 == 0 ? i / 2 : -(i + 1) / 2), -0.5f, 0f);
            }

            CharacterMover mover = CreateMover(Vector3.zero);
            move = () => platform.MoveTo(Vector3.down * (sinking * Time), Quaternion.identity);
            Step(5);
            Assert.IsTrue(mover.TryBeginPhase(new(new Vector3(1f, lead, 0f).normalized, 12f, 0.3f, float.PositiveInfinity, keepsGround: false), 1, out _), "setup");
            int stood = 0;

            for (int i = 0; i < 12; i++)
            {
                bool wasGrounded = mover.IsGrounded;
                Step();
                stood += wasGrounded && mover.IsGrounded ? 1 : 0;
                Assert.IsFalse(wasGrounded && mover.LastResult.Landed, $"{i}: at {mover.LastResult.LandingSpeed}");
            }

            Assert.IsTrue(lead == 0f || stood > 5, "setup");
        }

        /// <summary>A lift that goes on into the floor only hands it over.</summary>
        [Test]
        public void Lift_ThatSinksIntoTheFloor_DoesNotLand([Values(1f, 5f, 20f)] float speed)
        {
            CreateBox(Vector3.down * 0.5f, new(30f, 1f, 30f));
            float top = 0.03f + speed * deltaTime * 15.5f;
            MovingPlatform lift = CreatePlatform(Vector3.up * top, new(4f, 0.05f, 4f));
            CharacterMover mover = CreateMover(Vector3.up * top);
            move = () => lift.MoveTo(Vector3.up * (top - speed * Mathf.Max(0f, Time - 5f * deltaTime)), Quaternion.identity);

            for (int i = 0; i < 40; i++)
            {
                Step();
                Assert.IsFalse(i > 0 && mover.LastResult.Landed, $"{i}");
            }

            Assert.AreEqual(0f, mover.Position.y, 0.02f);
        }

        /// <summary>Nothing is done for a scene with nobody in it, so nothing is set up for it either.</summary>
        [Test]
        public void SceneWithoutAnyone_IsNotStepped()
        {
            int age = Surroundings.Age;
            Step();
            Assert.AreEqual(age, Surroundings.Age);
            CreatePlatform(Vector3.zero, Vector3.one);
            Step();
            Assert.AreNotEqual(age, Surroundings.Age);
        }

        /// <summary>Rules that hold whatever it does. Whoever waits for the landing after it has left the ground must be told.</summary>
        [Test]
        public void Rules_AtRandom([Values(1, 2, 3, 4)] int seed)
        {
            Func<float, float, float> random = GetRandom(seed);
            int slow = 0;

            for (int i = 0; i < 30; i++)
            {
                deltaTime = GetRandomTick(random);
                Vector3 at = Vector3.forward * (200f * i);
                float from = Time;
                Vector3 velocity = new(random(-8f, 8f), random(-3f, 3f), random(-3f, 3f));
                float turn = random(0f, 1f) < 0.3f ? random(-90f, 90f) : 0f;
                bool isKept = random(0f, 1f) < 0.7f;
                MovingPlatform platform = CreatePlatform(at, new(10f, 1f, 10f));
                CharacterMover mover = CreateMover(at + new Vector3(random(-2f, 2f), random(0f, 2f), 0f), isKept);
                CreateBox(at + Vector3.down * 9f, new(150f, 1f, 90f));
                CreateBox(at + new Vector3(3f, 3.2f, 0f), new(8f, 0.5f, 8f));
                CreateBox(at + new Vector3(3.5f, 1.5f, 0f), new(0.5f, 4f, 10f));
                move = () => platform.MoveTo(at + velocity * (Time - from), Quaternion.Euler(0f, turn * (Time - from), 0f));
                Step();

                for (int j = 0; j < 100; j++)
                {
                    float action = random(0f, 10f);
                    bool isPut = action is > 9.7f;

                    if (action < 3f)
                    {
                        mover.MoveInput = new(random(-1f, 1f), 0f, random(-1f, 1f));
                    }
                    else if (action < 4f)
                    {
                        mover.Jump();
                    }
                    else if (action < 4.6f)
                    {
                        mover.AddImpulse(new(random(-6f, 6f), random(-6f, 6f), random(-6f, 6f)));
                    }
                    else if (action < 5f)
                    {
                        mover.AddAcceleration(new(random(-20f, 20f), random(-20f, 40f), 0f));
                    }
                    else if (action < 5.4f)
                    {
                        Vector3 direction = new Vector3(random(-1f, 1f), random(-0.3f, 0.3f), random(-1f, 1f)).normalized;
                        mover.TryBeginPhase(new(direction, random(4f, 16f), deltaTime * (int)random(1f, 6f), float.PositiveInfinity, entryVelocity: (EntryVelocity)(int)random(0f, 2.999f), keepsGround: action < 5.2f), 1, out _);
                    }
                    else if (isPut)
                    {
                        mover.Teleport(platform.CaptureState().Position + new Vector3(random(-3f, 3f), random(0f, 2f), random(-3f, 3f)));
                    }

                    bool stood = mover.IsGrounded;
                    bool wasHeld = mover.Support != null;
                    Step();
                    CharacterState state = mover.CaptureState();
                    string label = $"{i}, {j}";
                    Assert.Less(mover.Velocity.magnitude, 100f, label);
                    Assert.IsTrue(state.Landed || state.LandingSpeed == 0f, label);
                    Assert.IsTrue(state.LandingSpeed >= 0f, label);
                    Assert.IsFalse(stood && !isPut && state.Landed, $"{label}: stood already");

                    if (!stood && !isPut && mover.IsGrounded)
                    {
                        Assert.IsTrue(state.Landed, $"{label}: not told");
                        slow += wasHeld ? 1 : 0;
                    }

                    if (mover.Support == null && !isKept)
                    {
                        Assert.AreEqual(Vector3.zero, state.Simulation.GivenVelocity, label);
                    }
                    else if (state.Simulation.IsSettled && mover.PlatformVelocity != Vector3.zero)
                    {
                        // Where that turns, the way of a tick is not quite as long as its arc. Walls take of it.
                        Assert.LessOrEqual(state.Simulation.GivenVelocity.magnitude, mover.PlatformVelocity.magnitude + 0.3f, label);
                    }
                }
            }

            Assert.Greater(slow, 0, "setup: it never rose so slowly that the ground still held it");
        }
    }
}
