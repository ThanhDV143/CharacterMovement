using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>The once-per-tick part of movement: decides the self velocity, then lets the motor resolve it.</summary>
    public sealed class MovementSimulation
    {
        private const float SpeedTolerance = KinematicMotor.SpeedTolerance;

        private readonly KinematicMotor motor;
        private readonly LocomotionSettings locomotion;
        private Vector3 gravity;
        private Vector3 pendingAcceleration;
        private Vector3 pendingImpulse;

        // Velocity beside the active phase's axis. Kept apart from SelfVelocity: what a surface turned aside of the phase
        // itself would otherwise be added on top of the phase again every tick.
        private Vector3 sideVelocity;

        // Slope that the character jumped off and still rises from. Up when there is none.
        private Vector3 jumpedOffNormal;

        // Of what it stood on at the end of the last tick, and of the last tick that left it grounded.
        private Vector3 supportNormal;
        private Vector3 lastGroundNormal;

        // Where a second turn before the next tick starts from as well, so that it does not matter how many there are.
        private bool hasTurned;
        private bool stoodBeforeTurn;
        private Vector3 velocityBeforeTurn;

        // What was asked for in the last tick that began on the ground. None before that.
        private float? lastGroundSpeed;

        public Vector3 SelfVelocity { get; private set; }
        public VelocityPhase ActivePhase { get; private set; }
        public Vector3 Position => motor.Position;

        /// <summary>The axis of the capsule. Independent of gravity. See <see cref="Turn"/>.</summary>
        public Vector3 Up => motor.Up;

        /// <summary>
        /// An acceleration in world space, independent of <see cref="Up"/>. On the ground, what of it pulls aside only moves the
        /// character as far as it is stronger than GroundDeceleration. What is not finite is ignored.
        /// </summary>
        public Vector3 Gravity
        {
            get => gravity;
            set => gravity = float.IsNaN(value.sqrMagnitude) || float.IsInfinity(value.sqrMagnitude) ? gravity : value;
        }

        /// <summary>What it stood on at the end of the last tick, or null.</summary>
        internal Collider Support { get; private set; }

        /// <summary>Supported at the end of the last tick and not moving up. Still true when that ground has been destroyed since.</summary>
        public bool IsGrounded => Support is not null && !IsRising;

        private bool IsRising => Vector3.Dot(SelfVelocity, motor.Up) > SpeedTolerance;

        public MovementSimulation(KinematicMotor motor, Vector3 gravity, LocomotionSettings locomotion = null)
        {
            this.motor = motor ?? throw new ArgumentNullException(nameof(motor));
            Gravity = gravity;
            this.locomotion = locomotion ?? new LocomotionSettings();
        }

        public void BeginPhase(VelocityPhase phase)
        {
            ActivePhase = phase;
            sideVelocity = phase == null ? Vector3.zero : Vector3.ProjectOnPlane(SelfVelocity, phase.Direction);
        }

        /// <summary>Applies during the next tick only. Call every tick for a lasting effect such as wind.</summary>
        public void AddAcceleration(Vector3 acceleration)
        {
            pendingAcceleration += acceleration;
        }

        /// <summary>Added once, in the next tick, after the active phase has written its axis.</summary>
        public void AddImpulse(Vector3 velocityChange)
        {
            pendingImpulse += velocityChange;
        }

        /// <summary>Moves without collision and drops all motion.</summary>
        /// <param name="up">Also turns it, without looking for room. None, or one of no length, keeps the old one.</param>
        public void Teleport(Vector3 position, Vector3 up = default)
        {
            motor.Teleport(position, up);
            jumpedOffNormal = lastGroundNormal = Vector3.zero;
            hasTurned = false;
            SelfVelocity = Vector3.zero;
            ActivePhase = null;
            Support = null;
            lastGroundSpeed = null;
            pendingAcceleration = Vector3.zero;
            pendingImpulse = Vector3.zero;
        }

        /// <summary>
        /// Turns the capsule, before the tick is simulated. On the ground about its feet, otherwise about its center, or the other
        /// way round where that does not fit. When something is in the way it stays as it is, so ask again in the next tick. Turn
        /// little by little for a smooth look. The velocity stays the same in the world. A direction of no length is ignored.
        /// </summary>
        public TurnResult Turn(Vector3 up)
        {
            if (!motor.IsOtherUp(up))
            {
                return TurnResult.Unchanged;
            }

            if (!hasTurned)
            {
                // On the ground the velocity is horizontal and the motor adds the climb. Horizontal will be something else now.
                stoodBeforeTurn = IsGrounded;
                lastGroundNormal = stoodBeforeTurn ? supportNormal : lastGroundNormal;
                velocityBeforeTurn = stoodBeforeTurn && ActivePhase == null ? SelfVelocity + motor.Up * GetClimbSpeed(SelfVelocity, supportNormal) : SelfVelocity;
            }

            if (motor.Turn(up, IsGrounded) == TurnResult.Blocked)
            {
                return TurnResult.Blocked;
            }

            hasTurned = true;
            Support = motor.FindSupportHere(out supportNormal);
            bool isHeld = stoodBeforeTurn && ActivePhase == null && Support is not null && !motor.IsLeavingGround(velocityBeforeTurn, supportNormal);
            SelfVelocity = isHeld ? Vector3.ProjectOnPlane(velocityBeforeTurn, motor.Up) : velocityBeforeTurn;
            return TurnResult.Turned;
        }

        public MovementResult Simulate(float deltaTime, MovementInput input = default, Vector3[] carryDisplacements = null)
        {
            return Simulate(deltaTime, input, carryDisplacements, Vector3.zero);
        }

        /// <param name="carrierTurn">See <see cref="MovementRequest.CarrierTurn"/>.</param>
        internal MovementResult Simulate(float deltaTime, MovementInput input, Vector3[] carryDisplacements, Vector3 carrierTurn)
        {
            VelocityPhase phase = ActivePhase;
            hasTurned = false;

            // Only now: other characters may have moved it after its own move.
            lastGroundNormal = IsGrounded ? supportNormal : lastGroundNormal;

            // Checked again: the ground or the character may have been moved since the last tick.
            bool supported = motor.FindSupportAfterCarry(carryDisplacements, deltaTime, out Vector3 groundNormal, Support, carrierTurn) != null;
            bool grounded = supported && !IsRising;
            bool jumps = phase == null && input.Jump && GetPull() > 0f && (grounded || (input.JumpsLate && !IsRising && motor.IsWalkable(lastGroundNormal)));
            Vector3 velocity = SelfVelocity;

            if (grounded)
            {
                lastGroundSpeed = input.Speed;
            }
            else if (jumps)
            {
                groundNormal = lastGroundNormal;
            }

            // The ground has taken up the fall. What is left of it must not weaken a jump.
            if (jumps || (grounded && phase == null))
            {
                velocity = motor.RemoveDownward(velocity);
            }

            // Speed the character really has. What the input asks for may be blocked, so it must not make a jump higher.
            Vector3 takeoffVelocity = velocity + pendingImpulse;

            if (jumps)
            {
                jumpedOffNormal = groundNormal;
            }
            else if (phase != null || !IsRising || Vector3.Dot(velocity, jumpedOffNormal) <= SpeedTolerance)
            {
                jumpedOffNormal = Vector3.zero;
            }

            if (phase != null)
            {
                velocity = sideVelocity + phase.Direction * phase.Speed;
            }

            // Before locomotion: braking then cancels a push weaker than itself and only lets the excess through.
            velocity += pendingAcceleration * deltaTime;
            pendingAcceleration = Vector3.zero;
            Vector3 gravityAside = grounded && phase == null ? Vector3.ProjectOnPlane(gravity, motor.Up) : Vector3.zero;
            velocity += gravityAside * deltaTime;

            if (phase == null)
            {
                Vector3 steeringNormal = locomotion.KeepClimbSpeed && motor.IsWalkable(jumpedOffNormal) ? jumpedOffNormal : motor.Up;
                Vector3 steered = ApplyLocomotion(velocity, input, grounded, grounded ? groundNormal : steeringNormal, deltaTime);
                velocity = grounded ? steered : velocity + motor.StopAtBanks(steered - velocity);
            }

            if (phase == null || phase.GravityMode == GravityMode.Apply)
            {
                velocity += (gravity - gravityAside) * deltaTime;
            }

            velocity += pendingImpulse;
            pendingImpulse = Vector3.zero;

            if (jumps)
            {
                velocity += motor.Up * GetJumpSpeed(deltaTime);
            }

            // On the ground the velocity is horizontal and the motor adds the climb. That part must not get lost in the air.
            if ((jumps || (grounded && phase == null)) && locomotion.KeepClimbSpeed && Vector3.Dot(velocity, motor.Up) > SpeedTolerance)
            {
                velocity += motor.Up * Mathf.Max(0f, GetClimbSpeed(jumps ? takeoffVelocity : velocity, groundNormal));
            }

            MovementRequest request = new()
            {
                SelfVelocity = velocity,
                TrackedIntent = phase == null ? Vector3.zero : phase.Direction,
                CarryDisplacements = carryDisplacements,
                Carrier = Support,
                CarrierTurn = carrierTurn,
                SideVelocity = phase == null ? Vector3.zero : Vector3.ProjectOnPlane(velocity, phase.Direction),
                StopsOnContact = phase != null && phase.EndOnContact,
            };
            MovementResult result = motor.MoveInSameTick(request, deltaTime);
            result.Jumped = jumps;
            SelfVelocity = result.ResolvedVelocity;
            Support = result.Support;
            supportNormal = result.SupportNormal;

            // What locomotion gained in the jump tick turns into climb speed only now, as far as no wall has taken it away.
            if (jumps && locomotion.KeepClimbSpeed && IsRising)
            {
                float climb = Mathf.Min(GetClimbSpeed(velocity, groundNormal), GetClimbSpeed(SelfVelocity, groundNormal));
                float gained = Mathf.Max(0f, climb - Mathf.Max(0f, GetClimbSpeed(takeoffVelocity, groundNormal)));
                SelfVelocity = motor.ClipToPlanes(SelfVelocity + motor.Up * gained);
                result.ResolvedVelocity = SelfVelocity;
            }

            if (phase != null)
            {
                sideVelocity = Vector3.ProjectOnPlane(result.ResolvedSideVelocity, phase.Direction);
            }

            if (phase != null && phase.EndOnContact && result.IntentBlocked)
            {
                ActivePhase = null;
            }

            return result;
        }

        /// <summary>After the character was moved aside by another one. What it still walks then is what that one has left of it.</summary>
        internal void EndContact(Vector3 selfVelocity, Collider support, Vector3 normal, ref MovementResult result)
        {
            Vector3 lost = SelfVelocity - selfVelocity;
            SelfVelocity = result.ResolvedVelocity = selfVelocity;
            Support = result.Support = support;
            supportNormal = result.SupportNormal = support is null ? motor.Up : normal;

            if (lost == Vector3.zero || ActivePhase == null)
            {
                return;
            }

            sideVelocity -= Vector3.ProjectOnPlane(lost, ActivePhase.Direction);

            if (Vector3.Dot(lost, ActivePhase.Direction) > SpeedTolerance)
            {
                result.IntentBlocked = true;

                if (ActivePhase.EndOnContact)
                {
                    ActivePhase = null;
                }
            }
        }

        private Vector3 ApplyLocomotion(Vector3 velocity, in MovementInput input, bool grounded, Vector3 surfaceNormal, float deltaTime)
        {
            Vector3 planar = Vector3.ProjectOnPlane(velocity, motor.Up);
            Vector3 direction = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(input.Move, motor.Up), 1f);
            Vector3 target = direction * (lastGroundSpeed ?? input.Speed);
            float climb = GetClimbSpeed(direction.normalized, surfaceNormal);

            // The speed counts along the surface. After a jump off a slope this holds for the way up that slope,
            // because speeding up there would let the slope catch up with the character.
            if (grounded || climb > 0f)
            {
                target /= Mathf.Sqrt(1f + climb * climb);
            }

            float acceleration = grounded ? locomotion.GroundAcceleration : locomotion.AirAcceleration;
            float deceleration = grounded ? locomotion.GroundDeceleration : locomotion.AirDeceleration;
            float rate;

            if (Vector3.Dot(planar, target) < 0f)
            {
                rate = Mathf.Max(acceleration, deceleration);
            }
            else
            {
                rate = planar.magnitude > target.magnitude + SpeedTolerance ? deceleration : acceleration;
            }

            return velocity - planar + Vector3.MoveTowards(planar, target, rate * deltaTime);
        }

        private float GetPull()
        {
            return -Vector3.Dot(gravity, motor.Up);
        }

        private float GetJumpSpeed(float deltaTime)
        {
            float pull = GetPull();

            // Gravity already acts in the jump tick. Half a tick of it is given back so the height does not depend on the tick rate.
            return Mathf.Sqrt(2f * pull * locomotion.JumpHeight) + 0.5f * pull * deltaTime;
        }

        private float GetClimbSpeed(Vector3 velocity, Vector3 groundNormal)
        {
            Vector3 planar = Vector3.ProjectOnPlane(velocity, motor.Up);
            return -Vector3.Dot(planar, groundNormal) / Vector3.Dot(motor.Up, groundNormal);
        }
    }
}
