using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What happens when something is set wrong, or is asked too early.</summary>
    public sealed class SetupTests
    {
        private readonly List<GameObject> created = new();

        [SetUp]
        public void SetUp() => MovementRunner.AutoSimulate = false;

        [TearDown]
        public void TearDown()
        {
            MovementRunner.AutoSimulate = true;
            created.ForEach(UnityEngine.Object.DestroyImmediate);
            created.Clear();
        }

        /// <summary>Not awake yet.</summary>
        private GameObject Create(string name)
        {
            GameObject go = new(name);
            created.Add(go);
            go.SetActive(false);
            go.transform.position = new Vector3(500f, 1f, 500f);
            return go;
        }

        private CharacterMover CreateMover()
        {
            CharacterMover mover = Create("Mover").AddComponent<CharacterMover>();
            CapsuleCollider capsule = mover.GetComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.center = new(0f, 0.9f, 0f);
            return mover;
        }

        [Test]
        public void Mistake_IsTold_AndSwitchesItOff([Values("axis", "scale", "radius", "up")] string what)
        {
            CharacterMover mover = CreateMover();

            switch (what)
            {
                case "axis": mover.GetComponent<CapsuleCollider>().direction = 0; break;
                case "scale": mover.transform.localScale = Vector3.zero; break;
                case "radius": mover.GetComponent<CapsuleCollider>().radius = 0f; break;
                default: JsonUtility.FromJsonOverwrite("{\"motorSettings\":{\"Up\":{\"x\":0,\"y\":0,\"z\":0}}}", mover); break;
            }

            LogAssert.Expect(LogType.Error, new Regex("CharacterMover of Mover is switched off: it needs .*" + (what == "axis" ? "Y axis" : what == "up" ? "Up" : "scale")));
            mover.gameObject.SetActive(true);
            Assert.IsFalse(mover.enabled);

            // Also when somebody switches it on again, and nothing else fails because of that.
            mover.enabled = true;
            Assert.IsFalse(mover.enabled);
            mover.Jump();
            mover.Teleport(mover.Position);
            Assert.IsTrue(mover.TrySetHeight(1.2f));
            Assert.IsFalse(float.IsNaN(mover.Position.sqrMagnitude) || float.IsInfinity(mover.GetComponent<CapsuleCollider>().height));
            Vector3 position = mover.Position;
            MovementRunner.Step(0.02f);
            Assert.AreEqual(position, mover.Position);
        }

        [Test]
        public void Character_CanBeRead_BeforeItIsAwake()
        {
            CharacterMover mover = CreateMover();
            Assert.AreEqual(mover.transform.position, mover.Position);
            Assert.AreEqual(mover.transform.rotation, mover.Rotation);
            Assert.AreEqual(Vector3.up, mover.Up);
            Assert.AreEqual(Vector3.zero, mover.Velocity);
            Assert.IsFalse(mover.IsGrounded);
            Assert.IsNull(mover.Support);
            Assert.AreEqual(0, mover.ActivePhaseId);
            Assert.AreEqual(0f, mover.ActivePhase.Duration);
            Assert.AreEqual(0, mover.LastPhaseEnd.Id);
            Assert.AreEqual(0, mover.Contacts.Length);
            Assert.AreEqual(new Vector3(0f, -20f, 0f), mover.Gravity);
        }

        [Test]
        public void Character_KeepsWhatIsSet_BeforeItIsAwake()
        {
            CharacterMover mover = CreateMover();
            mover.Gravity = Vector3.down * 5f;
            mover.DesiredUp = Vector3.right;
            mover.MoveSpeed = 7f;
            mover.MoveInput = Vector3.forward;
            mover.IsDriven = true;
            mover.gameObject.SetActive(true);
            Assert.AreEqual(Vector3.down * 5f, mover.Gravity);
            Assert.AreEqual(Vector3.right, mover.DesiredUp);
            Assert.AreEqual(7f, mover.MoveSpeed);
            Assert.AreEqual(Vector3.forward, mover.MoveInput);
            Assert.IsTrue(mover.IsDriven);
        }

        [Test]
        public void MovingItTooEarly_IsTold()
        {
            CharacterMover mover = CreateMover();
            MovingPlatform platform = Create("Platform").AddComponent<MovingPlatform>();
            Action[] calls =
            {
                () => mover.Teleport(Vector3.zero), () => mover.AddImpulse(Vector3.up), () => mover.AddAcceleration(Vector3.up), () => mover.TrySetHeight(1f),
                () => mover.TryBeginPhase(new VelocityPhase(Vector3.up, 1f, 1f, 1f), 0, out _), () => mover.UpdatePhase(1, Vector3.up, 1f),
                () => mover.MovePhase(1, Vector3.up), () => mover.TryCancelPhase(0), () => mover.EndPhase(1), () => mover.CaptureState(),
                () => mover.RestoreState(default), () => mover.RestoreContacts(default),
                () => platform.Teleport(Vector3.zero, Quaternion.identity), () => platform.CaptureState(), () => platform.RestoreState(default),
            };

            foreach (Action call in calls)
            {
                Assert.That(Assert.Throws<InvalidOperationException>(() => call()).Message, Does.Contain("not awake yet"));
            }
        }

        private sealed class Asker : MonoBehaviour
        {
            private void Awake() => GetComponent<CharacterMover>().AddImpulse(Vector3.up);
        }

        /// <summary>The order of the components on the object does not matter.</summary>
        [Test]
        public void Character_IsAwakeBeforeOtherScripts()
        {
            GameObject go = Create("Player");
            go.AddComponent<Asker>();
            go.AddComponent<CharacterMover>();
            go.SetActive(true);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>The Inspector calls it.</summary>
        [Test]
        public void Capsule_IsMadeForAPerson_WhenItIsAdded([Values] bool isSetAlready)
        {
            GameObject go = Create("Mover");
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = isSetAlready ? 3f : capsule.height;
            CharacterMover mover = go.AddComponent<CharacterMover>();
            typeof(CharacterMover).GetMethod("Reset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(mover, null);
            Assert.AreEqual(isSetAlready ? 3f : 1.8f, capsule.height);
            Assert.AreEqual(isSetAlready ? 0.5f : 0.4f, capsule.radius);
            Assert.AreEqual(isSetAlready ? 0f : 0.9f, capsule.center.y);
        }
    }
}
