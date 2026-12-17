using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public enum GravityMode
    {
        Ignore,
        Apply,
    }

    /// <summary>Holds the velocity along one axis at a fixed speed, every tick, while active.</summary>
    public sealed class VelocityPhase
    {
        public Vector3 Direction { get; }
        public float Speed { get; }
        public GravityMode GravityMode { get; }
        public bool EndOnContact { get; }

        public VelocityPhase(Vector3 direction, float speed, GravityMode gravityMode, bool endOnContact)
        {
            if (direction.normalized == Vector3.zero)
            {
                throw new ArgumentException("Direction must not be zero.", nameof(direction));
            }

            if (speed < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), "Speed must not be negative. Reverse the direction instead.");
            }

            Direction = direction.normalized;
            Speed = speed;
            GravityMode = gravityMode;
            EndOnContact = endOnContact;
        }
    }
}
