using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Group 6: a half turn in one tick, from x = -3 over z = 3 to x = 3.</summary>
    public class RotatingPlatformTests : PhysicsSceneTestBase
    {
        private static readonly Vector3 Start = new(-3f, 0f, 0f);
        private static readonly Vector3 End = new(3f, 0f, 0f);

        private Vector3 Ride(int segmentCount)
        {
            KinematicMotor motor = new(PhysicsScene, 0.3f, 2f, Start);
            Vector3[] segments = new Vector3[segmentCount];
            PlatformCarry.SampleRotation(Start, Vector3.zero, Vector3.up, 180f, segments);
            motor.Move(new MovementRequest { CarryDisplacements = segments }, 0.02f);
            return motor.Position;
        }

        [Test]
        public void ObstacleOnChordOnly_IsMissedBySampledArc()
        {
            CreateBox(Vector3.zero, new(0.4f, 4f, 0.4f));

            TestAssert.AreEqual(new(-0.505f, 0f, 0f), Ride(1), "control: one segment hits the obstacle", 0.01f);
            TestAssert.AreEqual(End, Ride(8), "sampled arc", 1e-3f);
        }

        [Test]
        public void ObstacleOnArcOnly_IsHitBySampledArc()
        {
            CreateBox(new(0f, 0f, 3f), new(0.4f, 4f, 3f));

            TestAssert.AreEqual(End, Ride(1), "control: one segment misses the obstacle", 1e-3f);
            Assert.Greater(Vector3.Distance(End, Ride(8)), 0.5f, "sampled arc must be obstructed");
        }
    }
}
