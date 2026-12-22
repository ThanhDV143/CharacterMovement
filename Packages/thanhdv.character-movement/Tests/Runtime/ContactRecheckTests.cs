using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What is still told of what a character had met, once others have moved it to another place. The faces are of one mesh.</summary>
    public class ContactRecheckTests : PhysicsSceneTestBase
    {
        private readonly List<Vector3> vertices = new();
        private float radius;
        private float height;

        private Vector3 Lower => Vector3.down * (0.5f * height - radius);

        [SetUp]
        public void SetSize()
        {
            radius = 0.4f;
            height = 1.8f;
        }

        /// <summary>A face that far off from the bare capsule, which is in the middle of the world then.</summary>
        private void AddFace(Vector3 normal, float gap)
        {
            Vector3 center = (normal.y >= 0f ? Lower : -Lower) - normal * (radius + gap);
            Quaternion turn = Quaternion.LookRotation(normal);
            AddQuad(center, turn * Vector3.right * 3f, turn * Vector3.up * 3f);
        }

        private void AddQuad(Vector3 center, Vector3 right, Vector3 up)
        {
            vertices.AddRange(new[] { center - right - up, center + right - up, center + right + up, center - right - up, center + right + up, center - right + up });
        }

        /// <summary>It has met a face with this normal elsewhere.</summary>
        private MovementContact[] MoveThere(Vector3 met)
        {
            GameObject go = new("Mesh");
            SceneManager.MoveGameObjectToScene(go, Scene);
            MeshCollider collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = new Mesh { vertices = vertices.ToArray(), triangles = Enumerable.Range(0, vertices.Count).ToArray() };
            vertices.Clear();
            Physics.SyncTransforms();

            KinematicMotor motor = new(PhysicsScene, radius, height, new(0f, 50f, 0f));
            motor.Move(new MovementRequest(), 0.02f);
            motor.AddContact(collider, met);
            motor.Shift(Vector3.zero, Vector3.zero, out _);
            motor.Position = Vector3.zero;
            motor.ForgetContactsOutOfReach();
            MovementContact[] contacts = motor.Contacts.ToArray();

            foreach (MovementContact contact in contacts.Where(contact => contact.HasPoint))
            {
                Vector3 onSpine = Vector3.up * Mathf.Clamp(contact.Point.y, Lower.y, -Lower.y);
                Assert.Less((contact.Point - onSpine).magnitude, radius + 10.6e-3f, "The point is out of reach.");
            }

            return contacts;
        }

        private static Vector3 GetNormal(float steepness, float yaw = 0f)
        {
            return Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, steepness - 90f) * Vector3.left;
        }

        [TestCase(35f, 0f, 5f, 90f, 9.36f)]
        [TestCase(45f, 0f, 5f, 90f, 9.5f)]
        [TestCase(45f, 0f, 5f, 75f, 9.5f)]
        [TestCase(45f, 0f, 5f, 55f, 8.4f)]
        [TestCase(45f, 26.8f, 5f, 60f, 9.5f)]
        [TestCase(49f, 26.39f, 5f, 65f, 9.59f)]
        [TestCase(48f, 4f, 5f, 70f, 8.93f)]
        [TestCase(40f, 15f, 1f, 60f, 7f)]
        public void Wall_IsTold_BehindASlope(float slope, float slopeYaw, float slopeGap, float steepness, float wallGap)
        {
            AddFace(GetNormal(slope, slopeYaw), 1e-3f * slopeGap);
            AddFace(GetNormal(steepness), 1e-3f * wallGap);
            MovementContact[] contacts = MoveThere(GetNormal(steepness));
            Assert.AreEqual(1, contacts.Length);
            Assert.Less(Vector3.Angle(GetNormal(steepness), contacts[0].Normal), 0.1f);
        }

        [TestCase(45f, 4f, 75f, 9.5f)]
        [TestCase(45f, 5f, 90f, 9.5f)]
        [TestCase(40f, 1f, 70f, 9f)]
        public void Wall_IsTold_ToAThinCharacter_BehindASlope(float slope, float slopeGap, float steepness, float wallGap)
        {
            radius = 0.04f;
            Wall_IsTold_BehindASlope(slope, 0f, slopeGap, steepness, wallGap);
        }

        [Test]
        public void Wall_IsTold_ToALargeCharacter_BehindASlope_UnderACeiling()
        {
            radius = 1f;
            height = 3f;
            AddQuad(new Vector3(0f, 0.5f * height + 0.02f, 0f), Vector3.right * 3f, Vector3.back * 3f);
            Wall_IsTold_BehindASlope(45f, 0f, 5f, 55f, 8f);
        }

        /// <summary>The wall that was met has ended, and goes on less steep.</summary>
        [Test]
        public void WallThatBends_IsTold_BehindASlope()
        {
            AddFace(GetNormal(45f), 5e-3f);
            AddFace(GetNormal(61f), 6.5e-3f);
            MovementContact[] contacts = MoveThere(GetNormal(75f));
            Assert.AreEqual(1, contacts.Length);
            Assert.Less(Vector3.Angle(GetNormal(61f), contacts[0].Normal), 0.1f);
        }

        [TestCase(0f, 10.5f)]
        [TestCase(35f, 10.5f)]
        [TestCase(45f, 10.5f)]
        [TestCase(45f, 14f)]
        public void Wall_OutOfReach_IsNotTold(float slope, float wallGap)
        {
            AddFace(GetNormal(slope), 5e-3f);
            AddFace(Vector3.left, 1e-3f * wallGap);
            Assert.IsEmpty(MoveThere(Vector3.left));
        }

        /// <summary>It faces much the same way as the wall that was met, and only a look from higher up would reach it.</summary>
        [TestCase(11f)]
        [TestCase(12f)]
        public void Overhang_OutOfReach_IsNotTold_InPlaceOfAWall(float gap)
        {
            AddFace(GetNormal(35f), 5e-3f);
            AddFace(new Vector3(-0.9165f, -0.4f, 0f).normalized, 1e-3f * gap);
            Assert.IsEmpty(MoveThere(Vector3.left));
        }

        /// <summary>Its lower edge is that far above where the side of the capsule ends.</summary>
        [TestCase(0.4f, 35f, 5f, 0.05f, 7.6f, 0)]
        [TestCase(0.4f, 35f, 5f, 0.05f, 5.5f, 1)]
        [TestCase(0.4f, 35f, 5f, 0.01f, 7.6f, 1)]
        [TestCase(0.04f, 62f, 5f, 0.018f, 9f, 0)]
        [TestCase(0.04f, 60f, 6.5f, 0.017f, 7.8f, 0)]
        [TestCase(0.04f, 62f, 5f, 0.005f, 8f, 1)]
        [TestCase(0.04f, 62f, 5f, 0.005f, 9f, 1)]
        public void EdgeAbove_IsToldWithinReachOnly(float ofRadius, float slope, float slopeGap, float above, float gap, int count)
        {
            radius = ofRadius;
            AddFace(GetNormal(slope), 1e-3f * slopeGap);
            AddQuad(new Vector3(radius + 1e-3f * gap, above + 2f, 0f) - Lower, Vector3.forward * 3f, Vector3.up * 2f);
            Assert.AreEqual(count, MoveThere(Vector3.left).Length);
        }

        /// <summary>The wall only begins above where the character is, and there another face takes its place.</summary>
        [TestCase(30f, false)]
        [TestCase(10f, true)]
        public void FaceBelowTheEdgeOfAWall_IsToldAsWhatItIs(float yaw, bool isTold)
        {
            radius = 0.04f;
            AddFace(GetNormal(60f), 1e-3f);
            Vector3 foot = new Vector3(radius + 9.5e-3f, 0f, 0f) - Lower;
            AddQuad(foot + Vector3.up * 2.01615f, Vector3.forward * 3f, Vector3.up * 2f);
            Vector3 normal = GetNormal(90f, yaw);
            Vector3 along = Vector3.Cross(Vector3.up, normal);
            AddQuad(foot + new Vector3(1e-4f, 0f, -3e-4f) + along * 2f, along * 2f, Vector3.up * 8e-3f);
            MovementContact[] contacts = MoveThere(Vector3.left);
            Assert.AreEqual(isTold ? 1 : 0, contacts.Length);
            Assert.IsTrue(contacts.All(contact => Vector3.Angle(normal, contact.Normal) < 0.1f));
        }
    }
}
