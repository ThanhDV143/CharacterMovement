using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public enum GravityMode
    {
        Ignore,
        Apply,
    }

    /// <summary>What becomes of the velocity across its direction when a phase begins. Along its direction the phase sets it.</summary>
    public enum EntryVelocity
    {
        Keep,

        /// <summary>Neither falls nor rises any more, but keeps its way to the side.</summary>
        DropVertical,
        Drop,
    }

    public enum PhaseEndReason
    {
        None,
        Elapsed,
        Contact,
        Canceled,
        Replaced,
        Teleported,
        Disabled,
    }

    /// <summary>Which phase has ended, and why.</summary>
    public readonly struct PhaseEnd
    {
        public int Id { get; }
        public PhaseEndReason Reason { get; }

        internal PhaseEnd(int id, PhaseEndReason reason)
        {
            Id = id;
            Reason = reason;
        }
    }

    /// <summary>Holds the velocity along one direction at a fixed speed, every tick, while active.</summary>
    public readonly struct VelocityPhase
    {
        public Vector3 Direction { get; }
        public float Speed { get; }

        /// <summary>In seconds, may be infinite. The last tick is slower, so that the distance does not depend on the tick rate.</summary>
        public float Duration { get; }

        /// <summary>The most that is left of the phase's own motion when it ends. Infinite to keep all of it.</summary>
        public float ExitSpeed { get; }
        public GravityMode GravityMode { get; }
        public EntryVelocity EntryVelocity { get; }

        /// <summary>Ends when the world or another character stops it along its direction.</summary>
        public bool EndOnContact { get; }

        /// <summary>The kinds of request, one bit each, that may replace or cancel it. The game decides what each bit means.</summary>
        public uint CanceledBy { get; }

        /// <summary>
        /// When the character turns to another up while it stands on the ground, the direction turns along, and so does what the
        /// phase has kept across. So it follows curved ground such as a planet. Otherwise, and always in the air, the direction stays
        /// the same in the world.
        /// </summary>
        public bool TurnsWithUp { get; }

        public VelocityPhase(Vector3 direction, float speed, float duration, float exitSpeed, GravityMode gravityMode = GravityMode.Ignore,
            EntryVelocity entryVelocity = EntryVelocity.Keep, bool endOnContact = false, uint canceledBy = 0,
            bool turnsWithUp = false)
        {
            if (!KinematicMotor.IsDirection(direction))
            {
                throw new ArgumentException("Direction must be finite and not zero.", nameof(direction));
            }

            if (!(speed >= 0f) || float.IsInfinity(speed))
            {
                throw new ArgumentOutOfRangeException(nameof(speed), "Speed must be finite and not negative. Reverse the direction instead.");
            }

            if (!(duration > 0f))
            {
                throw new ArgumentOutOfRangeException(nameof(duration), "Duration must be positive.");
            }

            if (!(exitSpeed >= 0f))
            {
                throw new ArgumentOutOfRangeException(nameof(exitSpeed), "Exit speed must not be negative.");
            }

            Direction = direction.normalized;
            Speed = speed;
            Duration = duration;
            ExitSpeed = exitSpeed;
            GravityMode = gravityMode;
            EntryVelocity = entryVelocity;
            EndOnContact = endOnContact;
            CanceledBy = canceledBy;
            TurnsWithUp = turnsWithUp;
        }

        internal VelocityPhase With(Vector3 direction, float speed)
        {
            return new VelocityPhase(direction, speed, Duration, ExitSpeed, GravityMode, EntryVelocity, EndOnContact, CanceledBy, TurnsWithUp);
        }
    }
}
