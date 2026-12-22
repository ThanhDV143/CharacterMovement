using System;
using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    public class KinematicMotorTests : PhysicsSceneTestBase
    {
        private const float Radius = 0.5f;
        private const float Height = 2f;

        private KinematicMotor CreateMotor(Vector3 position)
        {
            return new KinematicMotor(PhysicsScene, Radius, Height, position);
        }

        [Test]
        public void Move_InEmptySpace_DisplacesBySelfVelocityTimesDeltaTime()
        {
            KinematicMotor motor = CreateMotor(Vector3.zero);
            MovementRequest request = new() { SelfVelocity = new(2f, 0f, 1f) };

            MovementResult result = motor.Move(request, 0.5f);

            TestAssert.AreEqual(new(1f, 0f, 0.5f), result.ActualDisplacement, "displacement");
            TestAssert.AreEqual(new(1f, 0f, 0.5f), motor.Position, "position");
            TestAssert.AreEqual(request.SelfVelocity, result.ResolvedVelocity, "resolved velocity");

            Assert.IsFalse(result.IntentBlocked, "nothing to block");
        }

        [Test]
        public void Constructor_RejectsNonPositiveRadius()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new KinematicMotor(PhysicsScene, 0f, Height, Vector3.zero));
        }

        [Test]
        public void Constructor_RejectsHeightBelowTwoRadius()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new KinematicMotor(PhysicsScene, Radius, 0.9f, Vector3.zero));
        }

        /// <summary>
        /// On the ground, after others have stopped it, a ceiling that is in the skin of the head already stops the velocity, however
        /// little it slopes and however far ahead it would be met. One just beyond the skin does not.
        /// </summary>
        [Test]
        public void StopAtWalls_OnTheGround_StopsAtACeilingInTheSkin([Values(1f, 5f, 10f, 30f)] float slope)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            KinematicMotor motor = CreateMotor(Vector3.up * (Height * 0.5f + KinematicMotor.Skin));
            motor.Move(new MovementRequest(), 0.02f);
            Vector3 head = motor.Position + Vector3.up * (Height * 0.5f - Radius);
            Quaternion rotation = Quaternion.Euler(0f, 0f, -slope);
            CreateBox(head + rotation * Vector3.up * (Radius + 0.00499f + 0.5f), new(4f, 1f, 20f), rotation);
            Vector3[] stops = new Vector3[8];
            stops[0] = Vector3.back;

            Vector3 velocity = motor.StopAtWalls(Vector3.right * 4f, Vector3.right * 4f, stops, 1);

            Assert.LessOrEqual(Vector3.Dot(velocity, rotation * Vector3.up), 1e-4f, $"into the ceiling, of {velocity:F4}");
            Assert.AreEqual(0f, velocity.y, 1e-4f, $"along the floor, of {velocity:F4}");
        }

        [Test]
        public void StopAtWalls_OnTheGround_KeepsItsWayUnderACeilingBeyondTheSkin([Values(0f, 5f, 10f)] float slope)
        {
            CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f));
            KinematicMotor motor = CreateMotor(Vector3.up * (Height * 0.5f + KinematicMotor.Skin));
            motor.Move(new MovementRequest(), 0.02f);
            Vector3 head = motor.Position + Vector3.up * (Height * 0.5f - Radius);
            Quaternion rotation = Quaternion.Euler(0f, 0f, -slope);
            CreateBox(head + rotation * Vector3.up * (Radius + 0.0051f + 0.5f), new(4f, 1f, 20f), rotation);
            Vector3[] stops = new Vector3[8];
            stops[0] = Vector3.back;

            Vector3 velocity = motor.StopAtWalls(Vector3.right * 4f, Vector3.right * 4f, stops, 1);

            TestAssert.AreEqual(Vector3.right * 4f, velocity, "velocity", 1e-4f);
        }

        /// <summary>Down a slope under a ceiling that goes down alike, in the skin or nearer: the way leads along it, nothing is stopped.</summary>
        [Test]
        public void StopAtWalls_OnASlope_KeepsItsWayUnderAParallelCeiling([Values(0.002f, 0.00499f)] float clearance)
        {
            Quaternion rotation = Quaternion.Euler(0f, 0f, -5f);
            CreateBox(rotation * Vector3.down * 0.5f, new(20f, 1f, 20f), rotation);
            KinematicMotor motor = CreateMotor(Vector3.up * (Height * 0.5f + 0.05f));

            for (int i = 0; i < 5; i++)
            {
                motor.Move(new MovementRequest { SelfVelocity = Vector3.down }, 0.1f);
            }

            Vector3 head = motor.Position + Vector3.up * (Height * 0.5f - Radius);
            CreateBox(head + rotation * Vector3.up * (Radius + clearance + 0.5f), new(4f, 1f, 20f), rotation);
            Vector3[] stops = new Vector3[8];
            stops[0] = Vector3.back;

            Vector3 velocity = motor.StopAtWalls(Vector3.right * 4f, Vector3.right * 4f, stops, 1);

            TestAssert.AreEqual(Vector3.right * 4f, velocity, "velocity", 1e-4f);
        }

        /// <summary>Up a slope under a ceiling that rises less, in the skin: the way leads into it, so it is stopped.</summary>
        [Test]
        public void StopAtWalls_OnASlope_StopsAtACeilingThatRisesLess()
        {
            Quaternion floor = Quaternion.Euler(0f, 0f, 5f);
            CreateBox(floor * Vector3.down * 0.5f, new(20f, 1f, 20f), floor);
            KinematicMotor motor = CreateMotor(Vector3.up * (Height * 0.5f + 0.05f));

            for (int i = 0; i < 5; i++)
            {
                motor.Move(new MovementRequest { SelfVelocity = Vector3.down }, 0.1f);
            }

            Vector3 head = motor.Position + Vector3.up * (Height * 0.5f - Radius);
            Quaternion ceiling = Quaternion.Euler(0f, 0f, 3f);
            CreateBox(head + ceiling * Vector3.up * (Radius + 0.00499f + 0.5f), new(4f, 1f, 20f), ceiling);
            Vector3[] stops = new Vector3[8];
            stops[0] = Vector3.back;

            Vector3 velocity = motor.StopAtWalls(Vector3.right * 4f, Vector3.right * 4f, stops, 1);

            Assert.LessOrEqual(velocity.x, 1e-4f, $"up the slope, of {velocity:F4}");
            Assert.AreEqual(0f, velocity.y, 1e-4f, $"of {velocity:F4}");
        }

        [Test]
        public void Move_RejectsNonPositiveDeltaTime()
        {
            KinematicMotor motor = CreateMotor(Vector3.zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => motor.Move(new MovementRequest(), 0f));
        }
    }
}
