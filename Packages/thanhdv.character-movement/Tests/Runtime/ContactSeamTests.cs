using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>A wall that goes on in another collider, or is touched without any gap, once others have moved the character along it.</summary>
    public class ContactSeamTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.4f;
        private const float Height = 1.8f;
        private const float Face = Radius + 0.02f;
        private readonly List<Mesh> meshes = new();

        [TearDown]
        public void DestroyMeshes()
        {
            foreach (Mesh mesh in meshes)
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }

            meshes.Clear();
        }

        /// <summary>The first box becomes one mesh collider in the shape of all of them.</summary>
        private Collider Merge(params BoxCollider[] boxes)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh mesh = new();
            meshes.Add(mesh);
            mesh.CombineMeshes(boxes.Select(box => new CombineInstance
            {
                mesh = cube.GetComponent<MeshFilter>().sharedMesh,
                transform = Matrix4x4.TRS(box.transform.position, box.transform.rotation, box.size),
            }).ToArray());
            UnityEngine.Object.DestroyImmediate(cube);

            foreach (BoxCollider box in boxes)
            {
                box.enabled = false;
            }

            MeshCollider collider = boxes[0].gameObject.AddComponent<MeshCollider>();
            collider.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            collider.sharedMesh = mesh;
            Physics.SyncTransforms();
            return collider;
        }

        private KinematicMotor CreateMotorAtWall()
        {
            KinematicMotor motor = new(PhysicsScene, Radius, Height, Vector3.up * (0.5f * Height + KinematicMotor.Skin));
            motor.ForgetContacts();
            motor.Move(new MovementRequest { SelfVelocity = Vector3.right * 2f, TrackedIntent = Vector3.right }, 0.02f);
            Assert.AreEqual(1, motor.Contacts.Length, "setup: at the wall");
            return motor;
        }

        public enum Wall
        {
            Box,
            Mesh,
            MeshWithFloor,
            TwoBoxes,
            TwoMeshes,
        }

        [Test, Pairwise]
        public void Wall_IsToldFartherAlong([Values] Wall kind, [Values(0f, 0.0005f, 0.005f, 0.009f)] float gap, [Values(-1f, 1f)] float side)
        {
            // Where a wall is made of two of them, they meet right beside the character.
            bool isSplit = kind == Wall.TwoBoxes || kind == Wall.TwoMeshes;
            float end = isSplit ? 0.003f : 5f;
            BoxCollider floor = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            BoxCollider first = CreateBox(new(Face + 0.5f, 3f, end - 5f), new(1f, 6f, 10f));
            BoxCollider second = isSplit ? CreateBox(new(Face + 0.5f, 3f, end + 5f), new(1f, 6f, 10f)) : null;
            Collider[] walls = kind switch
            {
                Wall.Box => new Collider[] { first },
                Wall.Mesh => new[] { Merge(first) },
                Wall.MeshWithFloor => new[] { Merge(first, floor) },
                Wall.TwoBoxes => new Collider[] { first, second },
                _ => new[] { Merge(first), Merge(second) },
            };

            foreach (float along in new[] { 0.006f, 0.02f, 0.06f, 0.2f })
            {
                KinematicMotor motor = CreateMotorAtWall();
                motor.Position = new Vector3(Face - Radius - gap, motor.Position.y, along * side);
                motor.ForgetContactsOutOfReach();
                Assert.AreEqual(1, motor.Contacts.Length, $"told {along} m farther along");
                MovementContact contact = motor.Contacts[0];
                Assert.Contains(contact.Collider, walls);
                Assert.Less(Vector3.Angle(contact.Normal, Vector3.left), 1f);
                Assert.AreEqual(Face, contact.Point.x, 1e-3f);
            }
        }

        /// <summary>The wall goes on a little farther back in another one, which has not stopped the character.</summary>
        [Test]
        public void WallThatEnds_IsNotReplacedByOneFartherBack([Values(0.001f, 0.004f)] float back)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            CreateBox(new(Face + 0.5f, 3f, -4.997f), new(1f, 6f, 10f));
            CreateBox(new(Face + back + 0.5f, 3f, 5.003f), new(1f, 6f, 10f));
            KinematicMotor motor = CreateMotorAtWall();
            motor.Position += Vector3.forward * 0.2f;
            motor.ForgetContactsOutOfReach();
            Assert.AreEqual(0, motor.Contacts.Length);
        }

        /// <summary>Along a wall that it is at already, no point is told. Where the wall is does not depend on how close that was.</summary>
        [Test]
        public void Wall_ThatWasToldWithoutAPoint_IsToldFartherAlong([Values(0f, 0.002f, 0.005f)] float gap, [Values(0f, 0.001f, 0.005f)] float back)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            BoxCollider first = CreateBox(new(Face + 0.5f, 3f, -4.997f), new(1f, 6f, 10f));
            BoxCollider second = CreateBox(new(Face + back + 0.5f, 3f, 5.003f), new(1f, 6f, 10f));
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(Face - Radius - gap, 0.5f * Height + KinematicMotor.Skin, 0f));
            motor.Move(new MovementRequest(), 0.02f);
            motor.ForgetContacts();
            motor.Position = new(Face - Radius - gap, motor.Position.y, 0f);
            motor.AddContact(first, Vector3.left);
            motor.PlaceContacts();
            motor.Position += Vector3.forward * 0.2f;
            motor.ForgetContactsOutOfReach();
            Assert.AreEqual(back == 0f ? 1 : 0, motor.Contacts.Length);
            Assert.IsTrue(back > 0f || motor.Contacts[0].Collider == second);
        }

        /// <summary>A strip on the wall farther along stands out and is nearer, but the wall goes on beside it.</summary>
        [Test]
        public void WallWithAStripOnIt_IsToldFartherAlong([Values(0.001f, 0.004f)] float proud, [Values] bool hasPoint)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            BoxCollider first = CreateBox(new(Face + 0.5f, 3f, -4.997f), new(1f, 6f, 10f));
            BoxCollider second = CreateBox(new(Face + 0.5f, 3f, 5.003f), new(1f, 6f, 10f));
            CreateBox(new(Face - proud + 0.5f, 0.7f, 5.1f), new(1f, 0.2f, 10f));
            KinematicMotor motor = CreateMotorAtWall();

            if (!hasPoint)
            {
                motor.ForgetContacts();
                motor.AddContact(first, Vector3.left);
                motor.PlaceContacts();
            }

            motor.Position += Vector3.forward * 0.2f;
            motor.ForgetContactsOutOfReach();
            Assert.AreEqual(1, motor.Contacts.Length);
            Assert.AreEqual(second, motor.Contacts[0].Collider);
        }

        /// <summary>It was at the upper part, which stands out. The one farther along is flush with the lower part only.</summary>
        [Test]
        public void WallThatStandsOut_DoesNotGoOnInOneFartherBack()
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            Collider first = Merge(CreateBox(new(Radius + 0.5f, 2.2f, -4.997f), new(1f, 2f, 10f)), CreateBox(new(Radius + 0.505f, 0.6f, -4.997f), new(1f, 1.2f, 10f)));
            CreateBox(new(Radius + 0.505f, 3f, 5.003f), new(1f, 6f, 10f));
            KinematicMotor motor = new(PhysicsScene, Radius, Height, new(0f, 0.5f * Height + KinematicMotor.Skin, 0f));
            motor.AddContact(first, Vector3.left);
            motor.PlaceContacts();
            motor.Position += Vector3.forward * 0.42f;
            motor.ForgetContactsOutOfReach();
            Assert.AreEqual(0, motor.Contacts.Length);
        }
    }
}
