using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Who leaves a platform goes on with its speed, who comes down on one takes that over, and what a landing tells.</summary>
    public sealed class LeavingAndLandingTests : PhysicsSceneTestBase
    {
        private const float MaxError = 0.05f;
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
            JsonUtility.FromJsonOverwrite($"{{\"locomotionSettings\":{{\"KeepPlatformVelocity\":{(isKept ? "true" : "false")}}}}}", mover);
            go.SetActive(true);
            return mover;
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

        [Test]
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

        [Test]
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
            Assert.AreEqual(0f, mover.CaptureState().Simulation.KeptVelocity.x, 0.01f);
            mover.MoveInput = Vector3.left;
            Step(5);
            Assert.AreEqual(-15f * 5f * deltaTime, mover.Velocity.x, 0.05f);
        }

        [Test]
        public void Nothing_IsKept([Values("off", "teleported", "platform teleported", "frozen", "phase in the air", "ground")] string why)
        {
            MovingPlatform train = CreatePlatform(Vector3.zero, new(5f, 1f, 5f));
            CharacterMover mover = CreateMover(Vector3.zero, why != "off");
            float from = 0f;
            move = () => train.MoveTo(Vector3.right * (from + 10f * Time), Quaternion.identity);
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

                case "platform teleported":
                    from = 30f;
                    train.Teleport(Vector3.right * (from + 10f * Time), Quaternion.identity);
                    break;

                case "frozen":
                    mover.Frozen = true;
                    move = () => train.gameObject.SetActive(false);
                    break;

                case "phase in the air":
                    mover.TryBeginPhase(new VelocityPhase(Vector3.up, 5f, 0.2f, 0f, keepsGround: false), 1, out _);
                    break;

                case "ground":
                    CreateBox(new(mover.Position.x, -0.55f, 5f), new(40f, 1f, 5f));
                    mover.MoveInput = Vector3.forward;
                    StepUntil(() => mover.Support is BoxCollider box && box.attachedRigidbody == null);
                    break;
            }

            Step();
            Assert.AreEqual(0f, mover.Velocity.x, 0.01f);
            Assert.AreEqual(Vector3.zero, mover.CaptureState().Simulation.KeptVelocity);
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
            Assert.AreEqual(0f, mover.CaptureState().Simulation.KeptVelocity.x, 0.01f);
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
            TestAssert.AreEqual(new Vector3(5f, 3f, 0f), mover.CaptureState().Simulation.KeptVelocity, "setup", 0.01f);
            mover.TryBeginPhase(new VelocityPhase(Vector3.forward, 10f, 0.1f, 10f, entryVelocity: EntryVelocity.DropVertical), 1, out _);
            Step();
            TestAssert.AreEqual(Vector3.right * 5f, mover.CaptureState().Simulation.KeptVelocity, "kept", 0.01f);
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
            Vector3 kept = mover.CaptureState().Simulation.KeptVelocity;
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
            Assert.AreEqual(Vector3.zero, Vector3.ProjectOnPlane(mover.CaptureState().Simulation.KeptVelocity, Vector3.up));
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
                Assert.AreEqual(10f, mover.CaptureState().Simulation.KeptVelocity.x, 0.01f, "setup");

                do
                {
                    mover.Jump();
                    Step();
                }
                while (!mover.LastResult.Jumped && Time - from < 3f);

                Assert.IsTrue(mover.LastResult.Jumped, "setup");
                both += mover.LastResult.Landed ? 1 : 0;
                Assert.AreEqual(0f, mover.CaptureState().Simulation.KeptVelocity.x, 0.01f, $"{i}");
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
                    Assert.AreEqual(0f, mover.Velocity.x, 0.01f, $"{i}");
                    Step(5);
                    Assert.AreEqual(0f, mover.Velocity.x, 0.01f, $"{i}");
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
            Assert.AreEqual(Vector3.zero, mover.CaptureState().Simulation.KeptVelocity);
            Assert.IsTrue(other.IsGrounded);
        }

        /// <summary>A dash that does not keep the ground goes straight on, also where it comes down on a train.</summary>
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
            Assert.AreEqual(place, mover.Position.x, 0.01f);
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
        [Test]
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
    }
}
