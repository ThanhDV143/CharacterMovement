using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// The capsule of a character: where it is, and what it keeps from one move to the next. These states hold values only, so they can be copied,
    /// compared, sent and stored as they are. What they leave out are settings, and what a game keeps itself.
    /// </summary>
    public struct MotorState
    {
        /// <summary>Of the center of the capsule.</summary>
        public Vector3 Position;
        public Vector3 Up;
        public float Height;

        /// <summary>What rounding has left out of the way with its platform so far.</summary>
        public Vector3 CarryRest;

        /// <summary>Whether the ground led the last move.</summary>
        public bool KeepsGround;

        internal readonly void Check(float radius)
        {
            StateValue.CheckFinite(Position, nameof(Position));
            StateValue.GetDirection(Up, nameof(Up));
            StateValue.CheckFinite(CarryRest, nameof(CarryRest));
            StateValue.Check(Height >= 2f * radius && !float.IsInfinity(Height), nameof(Height));
        }
    }

    /// <summary>The active phase and how far it has come. All zero without one.</summary>
    public struct PhaseState
    {
        /// <inheritdoc cref="CharacterMover.ActivePhaseId"/>
        public int Id;
        public Vector3 Direction;
        public float Speed;
        public float Duration;
        public float ExitSpeed;
        public GravityMode GravityMode;
        public EntryVelocity EntryVelocity;
        public bool EndOnContact;
        public uint CanceledBy;
        public bool TurnsWithUp;
        public bool KeepsGround;

        /// <summary>See <see cref="VelocityPhase.ByDisplacement"/>. Then it has no direction.</summary>
        public bool GoesByDisplacement;

        /// <summary>In seconds, never more than <see cref="Duration"/>.</summary>
        public double TimeLeft;

        /// <summary>It has moved the character already.</summary>
        public bool IsDriving;

        /// <summary>Not led by the ground. Then the speed that a platform has given counts as its own.</summary>
        public bool HasBegunInTheAir;

        /// <summary>The part of the velocity that does not come from the phase.</summary>
        public Vector3 SideVelocity;

        /// <summary>The velocity, had its last tick not been slower to end in time.</summary>
        public Vector3 FullVelocity;

        /// <summary>A push was stronger than the phase.</summary>
        public bool IsThrownBack;

        /// <summary>What <see cref="CharacterMover.MovePhase"/> has asked for since the last tick.</summary>
        public Vector3 PendingDisplacement;

        internal readonly void Check()
        {
            if (Id == 0)
            {
                return;
            }

            if (!GoesByDisplacement)
            {
                StateValue.GetDirection(Direction, nameof(Direction));
            }

            StateValue.Check(Id > 0, nameof(Id));
            StateValue.Check(Speed >= 0f && !float.IsInfinity(Speed), nameof(Speed));
            StateValue.Check(Duration > 0f, nameof(Duration));
            StateValue.Check(ExitSpeed >= 0f, nameof(ExitSpeed));
            StateValue.Check(TimeLeft > 0d && TimeLeft <= Duration, nameof(TimeLeft));
            StateValue.CheckFinite(SideVelocity, nameof(SideVelocity));
            StateValue.CheckFinite(FullVelocity, nameof(FullVelocity));
            StateValue.CheckFinite(PendingDisplacement, nameof(PendingDisplacement));
        }
    }

    /// <summary>How a character moves: all that this keeps from one tick to the next, also what waits for the next one.</summary>
    public struct SimulationState
    {
        public MotorState Motor;
        public PhaseState Phase;

        /// <summary>What it does by itself: walks, jumps, falls, or is led by a phase.</summary>
        public Vector3 OwnVelocity;

        /// <summary>What the ground has given it so far. In the world it goes as fast as both together.</summary>
        public Vector3 GivenVelocity;

        /// <summary>That is as fast as the ground, and stays so however fast that gets.</summary>
        public bool IsSettled;

        /// <summary>How far above its ground it is. Less than what counts as standing.</summary>
        public float WayToSupport;

        /// <summary>How fast that went. Zero in the air.</summary>
        public Vector3 GroundVelocity;

        /// <inheritdoc cref="CharacterMover.Velocity"/>
        public Vector3 Velocity
        {
            readonly get => OwnVelocity + (GivenVelocity - GroundVelocity);
            set => OwnVelocity = value - (GivenVelocity - GroundVelocity);
        }

        public Vector3 Gravity;

        /// <summary>Whether it stood on something. On what, the game has to say: see <see cref="CharacterMover.Support"/>.</summary>
        public bool HasSupport;

        /// <summary>Whether that belonged to a platform. On which, the game may say: see <see cref="CharacterMover.SupportPlatform"/>.</summary>
        public bool IsOnPlatform;
        public Vector3 SupportNormal;

        /// <summary>Of what it stood on in the last tick that left it on the ground. Zero before that, as the next one.</summary>
        public Vector3 LastGroundNormal;

        /// <summary>Of the slope that it jumped off and still rises from.</summary>
        public Vector3 JumpedOffNormal;

        /// <summary>The speed asked for in the last tick that began on the ground counts in the air.</summary>
        public bool HasLastGroundSpeed;
        public float LastGroundSpeed;

        /// <summary>See <see cref="CharacterMover.AddAcceleration"/> and <see cref="CharacterMover.AddImpulse"/>.</summary>
        public Vector3 PendingAcceleration;
        public Vector3 PendingImpulse;

        /// <summary>The highest id of a phase so far. Those that come after it are given again when a tick is played again.</summary>
        public int LastPhaseId;

        /// <inheritdoc cref="CharacterMover.LastPhaseEnd"/>
        public int EndedPhaseId;
        public PhaseEndReason PhaseEndReason;

        /// <summary>It was turned since the last tick. Then also from what.</summary>
        public bool HasTurned;
        public bool StoodBeforeTurn;
        public Vector3 VelocityBeforeTurn;
        public Vector3 GivenBeforeTurn;
        public Vector3 GroundBeforeTurn;
        public Vector3 UpBeforeTurn;

        internal readonly void Check(float radius)
        {
            Motor.Check(radius);
            Phase.Check();
            StateValue.CheckFinite(OwnVelocity, nameof(OwnVelocity));
            StateValue.CheckFinite(GivenVelocity, nameof(GivenVelocity));
            StateValue.CheckFinite(GroundVelocity, nameof(GroundVelocity));
            StateValue.CheckFinite(WayToSupport, nameof(WayToSupport));
            StateValue.CheckFinite(Gravity, nameof(Gravity));
            StateValue.CheckFinite(SupportNormal, nameof(SupportNormal));
            StateValue.CheckFinite(LastGroundNormal, nameof(LastGroundNormal));
            StateValue.CheckFinite(JumpedOffNormal, nameof(JumpedOffNormal));
            StateValue.CheckFinite(LastGroundSpeed, nameof(LastGroundSpeed));
            StateValue.CheckFinite(PendingAcceleration, nameof(PendingAcceleration));
            StateValue.CheckFinite(PendingImpulse, nameof(PendingImpulse));
            StateValue.CheckFinite(VelocityBeforeTurn, nameof(VelocityBeforeTurn));
            StateValue.CheckFinite(GivenBeforeTurn, nameof(GivenBeforeTurn));
            StateValue.CheckFinite(GroundBeforeTurn, nameof(GroundBeforeTurn));
            StateValue.CheckFinite(UpBeforeTurn, nameof(UpBeforeTurn));
            StateValue.Check(LastPhaseId >= Phase.Id, nameof(LastPhaseId));
        }
    }

    /// <summary>
    /// All that a <see cref="CharacterMover"/> keeps from one tick to the next, what the game has set until changed, and what the last
    /// tick has told. Not in it: <see cref="CharacterMover.ContactRule"/>, <see cref="CharacterMover.TieBreaker"/>,
    /// <see cref="CharacterMover.JumpTolerance"/> and the settings.
    /// </summary>
    public struct CharacterState
    {
        public SimulationState Simulation;

        /// <inheritdoc cref="CharacterMover.Rotation"/>
        public Quaternion Rotation;
        public Vector3 MoveInput;
        public float MoveSpeed;
        public bool CanJump;
        public bool Frozen;
        public Vector3 DesiredUp;

        /// <inheritdoc cref="CharacterMover.IsDriven"/>
        public bool Driven;

        /// <summary>Where <see cref="CharacterMover.MoveTo"/> has put it last, and its velocity in the last tick while driven.</summary>
        public Vector3 DrivenPosition;
        public Vector3 DrivenVelocity;

        /// <summary>For how long a call of <see cref="CharacterMover.Jump"/> still counts.</summary>
        public float JumpTimeLeft;

        /// <summary>Since it left the ground. Infinite when no jump may come late any more.</summary>
        public float AirTime;

        /// <summary>It was put where it is since the last tick.</summary>
        public bool IsPutThere;

        /// <summary>For who comes to rest in a throng: where it went last, how it got on lately, and where it wanted to go then.</summary>
        public Vector3 LastStep;
        public Vector3 Progress;
        public Vector3 InputOfLastStep;

        /// <summary>The last step was in the last tick.</summary>
        public bool HasJustStepped;

        /// <summary>Of <see cref="CharacterMover.LastResult"/>. What that stood on comes from <see cref="SimulationState.HasSupport"/>.</summary>
        public Vector3 ActualDisplacement;
        public Vector3 ResolvedVelocity;
        public Vector3 SupportNormal;
        public bool IntentBlocked;
        public bool Jumped;
        public bool Landed;
        public float LandingSpeed;
        public bool Wedged;
        public bool Crushed;

        public TurnResult LastTurn;
        public Vector3 PlatformVelocity;
        public float PlatformTurnSpeed;

        internal readonly void Check(float radius)
        {
            Simulation.Check(radius);
            StateValue.GetRotation(Rotation, nameof(Rotation));
            StateValue.CheckFinite(MoveInput, nameof(MoveInput));
            StateValue.CheckFinite(MoveSpeed, nameof(MoveSpeed));
            StateValue.CheckFinite(DesiredUp, nameof(DesiredUp));
            StateValue.CheckFinite(DrivenPosition, nameof(DrivenPosition));
            StateValue.CheckFinite(DrivenVelocity, nameof(DrivenVelocity));
            StateValue.CheckFinite(JumpTimeLeft, nameof(JumpTimeLeft));
            StateValue.Check(AirTime >= 0f, nameof(AirTime));
            StateValue.CheckFinite(LastStep, nameof(LastStep));
            StateValue.CheckFinite(Progress, nameof(Progress));
            StateValue.CheckFinite(InputOfLastStep, nameof(InputOfLastStep));
            StateValue.CheckFinite(ActualDisplacement, nameof(ActualDisplacement));
            StateValue.CheckFinite(ResolvedVelocity, nameof(ResolvedVelocity));
            StateValue.CheckFinite(SupportNormal, nameof(SupportNormal));
            StateValue.CheckFinite(LandingSpeed, nameof(LandingSpeed));
            StateValue.CheckFinite(PlatformVelocity, nameof(PlatformVelocity));
            StateValue.CheckFinite(PlatformTurnSpeed, nameof(PlatformTurnSpeed));
        }
    }

    /// <summary>
    /// All that a <see cref="MovingPlatform"/> keeps from one tick to the next. Not in it: where its <see cref="MovingPlatform.Source"/>
    /// is and what it is mounted on.
    /// </summary>
    public struct PlatformState
    {
        /// <summary>In the world, at the end of the last tick.</summary>
        public Vector3 Position;
        public Quaternion Rotation;

        /// <summary>It has moved along with a mount. Then also where on that it is.</summary>
        public bool HasMount;
        public Vector3 PositionOnMount;
        public Quaternion RotationOnMount;

        /// <summary><see cref="MovingPlatform.MoveTo"/> was called since the last tick. Then also with what.</summary>
        public bool HasTarget;
        public Vector3 TargetPosition;
        public Quaternion TargetRotation;

        /// <summary>It was put somewhere else since the last tick. In the next one it takes nobody along.</summary>
        public bool LeavesRiders;

        /// <summary>Where its transform stood when Unity worked out last where its colliders are within the body. That differs by rounding errors.</summary>
        public Vector3 ShapePosition;

        /// <inheritdoc cref="ShapePosition"/>
        public Quaternion ShapeRotation;

        internal readonly void Check()
        {
            StateValue.CheckFinite(Position, nameof(Position));
            StateValue.GetRotation(Rotation, nameof(Rotation));
            StateValue.CheckFinite(ShapePosition, nameof(ShapePosition));
            StateValue.GetRotation(ShapeRotation, nameof(ShapeRotation));

            if (HasMount)
            {
                StateValue.CheckFinite(PositionOnMount, nameof(PositionOnMount));
                StateValue.GetRotation(RotationOnMount, nameof(RotationOnMount));
            }

            if (HasTarget)
            {
                StateValue.CheckFinite(TargetPosition, nameof(TargetPosition));
                StateValue.GetRotation(TargetRotation, nameof(TargetRotation));
            }
        }
    }

    /// <summary>What comes from a network may be anything.</summary>
    internal static class StateValue
    {
        /// <summary>What is off by no more than rounding stays as it is, bit for bit.</summary>
        private const float LengthTolerance = 1e-5f;
        private const float MinLength = 1e-6f;

        public static void Check(bool isValid, string name)
        {
            if (!isValid)
            {
                throw new ArgumentException($"{name} of the state is not possible.", "state");
            }
        }

        public static void CheckFinite(float value, string name)
        {
            Check(!float.IsNaN(value) && !float.IsInfinity(value), name);
        }

        public static void CheckFinite(Vector3 value, string name)
        {
            CheckFinite(value.sqrMagnitude, name);
        }

        public static Vector3 GetDirection(Vector3 value, string name)
        {
            Check(KinematicMotor.IsDirection(value), name);
            return Mathf.Abs(value.sqrMagnitude - 1f) < LengthTolerance ? value : value.normalized;
        }

        public static Quaternion GetRotation(Quaternion value, string name)
        {
            float length = Quaternion.Dot(value, value);
            CheckFinite(length, name);
            Check(length > MinLength, name);
            return Mathf.Abs(length - 1f) < LengthTolerance ? value : value.normalized;
        }
    }
}
