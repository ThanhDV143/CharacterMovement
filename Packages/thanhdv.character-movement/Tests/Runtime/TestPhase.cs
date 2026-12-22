using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    internal static class TestPhase
    {
        public const uint Any = uint.MaxValue;

        /// <summary>Until it is replaced, and then all of its speed is left. For tests that are about something else than the end.</summary>
        public static VelocityPhase Endless(Vector3 direction, float speed, GravityMode gravityMode, bool endOnContact)
        {
            return new VelocityPhase(direction, speed, float.PositiveInfinity, float.PositiveInfinity, gravityMode, EntryVelocity.Keep, endOnContact, Any);
        }

        public static int BeginPhase(this MovementSimulation simulation, in VelocityPhase phase)
        {
            Assert.IsTrue(simulation.TryBeginPhase(phase, Any, out int id));
            return id;
        }

        public static int BeginPhase(this CharacterMover mover, in VelocityPhase phase)
        {
            Assert.IsTrue(mover.TryBeginPhase(phase, Any, out int id));
            return id;
        }
    }
}
