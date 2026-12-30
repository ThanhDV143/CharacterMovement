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

        /// <summary>
        /// Neither falls nor rises any more, but keeps its way to the side: all of it in an upright phase, in any other one what leads
        /// across it, seen from above.
        /// </summary>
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

    /// <summary>
    /// Holds the velocity along one direction at a fixed speed, every tick, while active. Or goes as far as the game says from tick
    /// to tick, see <see cref="ByDisplacement"/>.
    /// </summary>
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

        /// <summary>
        /// While false, the way is exactly the one that the phase says, for example over a ledge: the ground does not lead it, and
        /// no platform takes the character along. Floors, steps and ramps are only in the way, and it slides along them as in the air.
        /// A platform that runs into it still pushes it. Who is right above the ground still counts as grounded.
        /// </summary>
        public bool KeepsGround { get; }

        /// <summary>It has no direction or speed of its own.</summary>
        internal bool GoesByDisplacement { get; }

        public VelocityPhase(Vector3 direction, float speed, float duration, float exitSpeed, GravityMode gravityMode = GravityMode.Ignore,
            EntryVelocity entryVelocity = EntryVelocity.Keep, bool endOnContact = false, uint canceledBy = 0,
            bool turnsWithUp = false, bool keepsGround = true)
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
            KeepsGround = keepsGround;
            GoesByDisplacement = false;
        }

        private VelocityPhase(float duration, GravityMode gravityMode, EntryVelocity entryVelocity, bool endOnContact, uint canceledBy, bool keepsGround)
        {
            if (!(duration > 0f))
            {
                throw new ArgumentOutOfRangeException(nameof(duration), "Duration must be positive.");
            }

            Direction = Vector3.zero;
            Speed = ExitSpeed = 0f;
            Duration = duration;
            GravityMode = gravityMode;
            EntryVelocity = entryVelocity;
            EndOnContact = endOnContact;
            CanceledBy = canceledBy;
            TurnsWithUp = false;
            KeepsGround = keepsGround;
            GoesByDisplacement = true;
        }

        /// <summary>
        /// For what an animation or a path leads, such as an attack with root motion or a climb. It goes where
        /// <see cref="CharacterMover.MovePhase"/> says and otherwise stays in place. Gravity and impulses move the character besides
        /// that, and what they have made of its velocity is all that is left at the end. Without a duration it goes on until it is
        /// ended, so also end it when the script that leads it is disabled.
        /// </summary>
        /// <param name="entryVelocity">What becomes of all of the velocity, as there is no direction.</param>
        public static VelocityPhase ByDisplacement(GravityMode gravityMode, float duration = float.PositiveInfinity,
            EntryVelocity entryVelocity = EntryVelocity.Drop, bool endOnContact = false, uint canceledBy = 0, bool keepsGround = true)
        {
            return new VelocityPhase(duration, gravityMode, entryVelocity, endOnContact, canceledBy, keepsGround);
        }

        /// <summary>As it was, bit for bit.</summary>
        internal VelocityPhase(in PhaseState state)
        {
            Direction = state.GoesByDisplacement ? Vector3.zero : StateValue.GetDirection(state.Direction, nameof(state.Direction));
            Speed = state.Speed;
            Duration = state.Duration;
            ExitSpeed = state.ExitSpeed;
            GravityMode = state.GravityMode;
            EntryVelocity = state.EntryVelocity;
            EndOnContact = state.EndOnContact;
            CanceledBy = state.CanceledBy;
            TurnsWithUp = state.TurnsWithUp;
            KeepsGround = state.KeepsGround;
            GoesByDisplacement = state.GoesByDisplacement;
        }

        internal VelocityPhase With(Vector3 direction, float speed)
        {
            return new VelocityPhase(direction, speed, Duration, ExitSpeed, GravityMode, EntryVelocity, EndOnContact, CanceledBy, TurnsWithUp, KeepsGround);
        }
    }
}
