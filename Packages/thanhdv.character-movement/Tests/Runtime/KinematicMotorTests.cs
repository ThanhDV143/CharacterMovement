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

        [Test]
        public void Move_RejectsNonPositiveDeltaTime()
        {
            KinematicMotor motor = CreateMotor(Vector3.zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => motor.Move(new MovementRequest(), 0f));
        }
    }
}
