using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>The once-per-tick part of movement: decides the self velocity, then lets the motor resolve it.</summary>
    internal sealed class MovementSimulation
    {
        private const float SpeedTolerance = KinematicMotor.SpeedTolerance;

        // For durations that are whole ticks but for rounding.
        private const float PhaseTimeTolerance = 1e-5f;

        /// <summary>Cosine. Found again, the same ground may tell it a little differently.</summary>
        private const float SameNormal = 0.9999f;

        private readonly KinematicMotor motor;
        private readonly LocomotionSettings locomotion;
        private Vector3 gravity;
        private Vector3 pendingAcceleration;
        private Vector3 pendingImpulse;

        private VelocityPhase activePhase;
        private int lastPhaseId;
        private double phaseTimeLeft;

        // For a phase that goes by displacement: what is still to come, and where the last tick of it led.
        private Vector3 pendingDisplacement;
        private Vector3 displacementIntent;

        // The active phase, from its first tick on. Until then it has not changed anything.
        private bool isPhaseDriving;

        // A phase that is ended while the others still move waits here for the end of the tick, because they may stop what it has begun.
        private VelocityPhase leavingPhase;

        // The part of SelfVelocity that does not come from the active phase. Kept apart: what a surface turned aside of the phase
        // itself would otherwise be added on top of the phase again every tick.
        private Vector3 sideVelocity;

        // SelfVelocity, had the last tick of the phase not been slower to end in time.
        private Vector3 fullVelocity;

        // A push was stronger than the phase in this tick. What is left of it is not the phase's own motion.
        private bool isThrownBack;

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

        // What it still has of the speed of the platform that it has left, in the air only.
        private Vector3 keptVelocity;

        // Within a tick: what the velocity would be if nothing but steering had changed it, and what it was when the move began.
        private Vector3 steeredVelocity;
        private Vector3 velocityBeforeMove;

        // Within a tick that begins in the air: how fast it falls, how much of that is new, and whether there was ground before it moved.
        private float fallSpeed;
        private float fallGain;
        private Collider groundBefore;

        public Vector3 SelfVelocity { get; private set; }

        /// <summary>Zero when there is none. Never used twice by the same character.</summary>
        public int ActivePhaseId { get; private set; }

        /// <summary>Only meaningful while <see cref="ActivePhaseId"/> is not zero.</summary>
        public VelocityPhase ActivePhase => activePhase;

        /// <summary>The latest one only. A phase that ends by itself does so at the end of a tick.</summary>
        public PhaseEnd LastPhaseEnd { get; private set; }

        public Vector3 Position => motor.Position;

        /// <summary>
        /// What was in the way in the last tick, or pushed the character: walls, ceilings, slopes that are too steep, platforms and
        /// other characters. Each face once, in no particular order and no more than the first eight. Where others have then held the
        /// character back or moved it, by more than 5 mm since the move that met something, that is looked for again: it is left out
        /// when it is not found, and another part of the same mesh may be told in its place. Not what it can stand on, also when that
        /// ends a phase: for that see <see cref="MovementResult.Support"/>. Only while a phase does not keep the ground, that is in the
        /// way like a wall. Read it before the next tick, <see cref="Teleport"/> or disabling: these write over it.
        /// </summary>
        public ReadOnlySpan<MovementContact> Contacts => motor.Contacts;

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

        /// <summary>
        /// What it stood on at the end of the last tick, or null. Not part of a <see cref="SimulationState"/>: keep it, or what your
        /// game knows it by, beside that.
        /// </summary>
        public Collider Support { get; private set; }

        internal Vector3 SupportNormal => supportNormal;

        /// <summary>The ground that was there in this tick before it moved, or null. It may have jumped off that since.</summary>
        internal Collider GroundBefore => groundBefore;

        /// <summary>The ground that it has touched and left again within this tick, or null.</summary>
        internal Collider GroundBetween => Support is not null ? null : groundBefore is not null ? groundBefore : motor.TouchedGround;

        /// <summary>By an impulse or an acceleration in the next tick, besides gravity.</summary>
        internal bool IsPushedDown(float deltaTime)
        {
            return Vector3.Dot(pendingImpulse + pendingAcceleration * deltaTime, motor.Up) < -SpeedTolerance;
        }

        /// <summary>Supported at the end of the last tick and not moving up. Still true when that ground has been destroyed since.</summary>
        public bool IsGrounded => Support is not null && !IsRising;

        internal bool IsPhaseDriving => isPhaseDriving;

        /// <summary>Whether the ground leads it in the next tick, and what it stands on takes it along.</summary>
        internal bool KeepsGround => ActivePhaseId == 0 || activePhase.KeepsGround;

        /// <summary>A phase has moved it in this tick, and the others still move. Then <see cref="EndTick"/> is needed.</summary>
        internal bool IsInTickOfPhase { get; private set; }

        /// <summary>Where the active phase wants to go. Nowhere without any speed.</summary>
        internal Vector3 PhaseIntent => activePhase.GoesByDisplacement ? displacementIntent : activePhase.Speed > 0f ? activePhase.Direction : Vector3.zero;

        /// <summary>See <see cref="MovementRequest.SideVelocity"/> and <see cref="MovementRequest.FullVelocity"/>. While a phase drives.</summary>
        internal Vector3 SideVelocity => sideVelocity;
        internal Vector3 FullVelocity => fullVelocity;

        private bool IsRising => Vector3.Dot(SelfVelocity, motor.Up) > SpeedTolerance;

        /// <summary>By more than what a platform on its way up has given it.</summary>
        private bool IsRisingByItself => Vector3.Dot(SelfVelocity - keptVelocity, motor.Up) > SpeedTolerance;

        public MovementSimulation(KinematicMotor motor, Vector3 gravity, LocomotionSettings locomotion = null)
        {
            this.motor = motor ?? throw new ArgumentNullException(nameof(motor));
            Gravity = gravity;
            this.locomotion = locomotion ?? new LocomotionSettings();
        }

        /// <summary>
        /// Begins in the next tick and takes the place of the phase that is active, if that one can be canceled by this kind of
        /// request. Otherwise nothing changes. Requests count in the order in which they are made.
        /// </summary>
        /// <param name="kind">The bits that <see cref="VelocityPhase.CanceledBy"/> of the active phase is compared with.</param>
        /// <param name="id">Of the new phase, or zero.</param>
        public bool TryBeginPhase(in VelocityPhase phase, uint kind, out int id)
        {
            if (!(phase.Duration > 0f))
            {
                throw new ArgumentException("Use the constructor with parameters.", nameof(phase));
            }

            id = 0;

            if (!CanCancelPhase(kind))
            {
                return false;
            }

            EndPhase(PhaseEndReason.Replaced);
            activePhase = phase;
            phaseTimeLeft = phase.Duration;
            isPhaseDriving = false;
            ActivePhaseId = id = ++lastPhaseId;
            return true;
        }

        /// <summary>
        /// Gives that phase another direction and speed from the next tick on, for example to chase a target or to follow a speed
        /// curve. Its time goes on, and what it has not written itself is kept.
        /// </summary>
        /// <returns>False if it is not active any more.</returns>
        public bool UpdatePhase(int id, Vector3 direction, float speed)
        {
            if (ActivePhaseId == 0 || ActivePhaseId != id)
            {
                return false;
            }

            if (activePhase.GoesByDisplacement)
            {
                throw new InvalidOperationException("This phase goes by displacement. Use MovePhase.");
            }

            activePhase = activePhase.With(direction, speed);
            return true;
        }

        /// <summary>
        /// Leads a phase that goes by displacement so much farther in the next tick, in world space. All that comes until then adds
        /// up, and counts once: what something in the way has cut off is not made up for. So it can be called whenever there is
        /// something new, as with <c>Animator.deltaPosition</c> in <c>OnAnimatorMove</c>. On the ground, leave out what only lets the
        /// animation bob up and down: going up fast takes the character off the ground. It is part of the velocity during that tick.
        /// </summary>
        /// <returns>False if it is not active any more.</returns>
        public bool MovePhase(int id, Vector3 displacement)
        {
            if (ActivePhaseId == 0 || ActivePhaseId != id)
            {
                return false;
            }

            if (!activePhase.GoesByDisplacement)
            {
                throw new InvalidOperationException("This phase has a direction and a speed. Use UpdatePhase.");
            }

            if (float.IsNaN(displacement.sqrMagnitude) || float.IsInfinity(displacement.sqrMagnitude))
            {
                throw new ArgumentException("Displacement must be finite.", nameof(displacement));
            }

            pendingDisplacement += displacement;
            return true;
        }

        /// <summary>Ends the active phase if it can be canceled by this kind of request.</summary>
        /// <returns>True if none is active now, also when there was none.</returns>
        public bool TryCancelPhase(uint kind)
        {
            if (!CanCancelPhase(kind))
            {
                return false;
            }

            EndPhase(PhaseEndReason.Canceled);
            return true;
        }

        /// <summary>Ends that phase, whatever may cancel it. False if it is not active any more.</summary>
        public bool EndPhase(int id)
        {
            if (ActivePhaseId == 0 || ActivePhaseId != id)
            {
                return false;
            }

            EndPhase(PhaseEndReason.Canceled);
            return true;
        }

        private bool CanCancelPhase(uint kind)
        {
            return ActivePhaseId == 0 || (activePhase.CanceledBy & kind) != 0;
        }

        private void EndPhase(PhaseEndReason reason)
        {
            if (ActivePhaseId == 0)
            {
                return;
            }

            if (isPhaseDriving && IsInTickOfPhase)
            {
                leavingPhase = activePhase;
            }
            else if (isPhaseDriving)
            {
                LeavePhase(activePhase);
            }

            pendingDisplacement = Vector3.zero;
            LastPhaseEnd = new PhaseEnd(ActivePhaseId, reason);
            ActivePhaseId = 0;
            activePhase = default;
            isPhaseDriving = false;
        }

        /// <summary>What a surface has turned aside is the phase's own motion as well, and so counts for its exit speed.</summary>
        private void LeavePhase(in VelocityPhase phase)
        {
            Vector3 own = fullVelocity - sideVelocity;
            bool isCapped = phase.ExitSpeed > 0f && !float.IsPositiveInfinity(phase.ExitSpeed);
            float share = isCapped && phase.KeepsGround && IsGrounded && !motor.IsLeavingGround(own, supportNormal) ? GetShareAlongGround(own, supportNormal) : 1f;
            SelfVelocity = isThrownBack ? fullVelocity : sideVelocity + Vector3.ClampMagnitude(own, phase.ExitSpeed * share);
            hasTurned = false;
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
            Stop(PhaseEndReason.Teleported);
        }

        /// <summary>Drops all motion, also what is still to come.</summary>
        internal void Stop(PhaseEndReason reason)
        {
            EndPhase(reason);
            leavingPhase = default;
            IsInTickOfPhase = false;
            motor.ForgetContacts();
            jumpedOffNormal = lastGroundNormal = Vector3.zero;
            hasTurned = false;
            SelfVelocity = keptVelocity = Vector3.zero;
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
                velocityBeforeTurn = stoodBeforeTurn && !isPhaseDriving ? SelfVelocity + motor.Up * GetClimbSpeed(SelfVelocity, supportNormal) : SelfVelocity;
            }

            Vector3 oldUp = motor.Up;

            if (motor.Turn(up, IsGrounded) == TurnResult.Blocked)
            {
                return TurnResult.Blocked;
            }

            hasTurned = true;

            if (stoodBeforeTurn && activePhase.TurnsWithUp)
            {
                TurnPhase(Spines.GetTurn(oldUp, motor.Up));
            }

            Support = motor.FindSupportHere(out supportNormal);
            bool isHeld = stoodBeforeTurn && !isPhaseDriving && Support is not null && !motor.IsLeavingGround(velocityBeforeTurn, supportNormal);
            SelfVelocity = isHeld ? Vector3.ProjectOnPlane(velocityBeforeTurn, motor.Up) : velocityBeforeTurn;
            return TurnResult.Turned;
        }

        /// <summary>
        /// Makes the capsule lower or higher, in world units, for example to crouch. Its feet stay where they are. Counts at once, so
        /// call it between two ticks. When there is no room to grow, nothing changes: ask again later.
        /// </summary>
        /// <param name="height">At least twice the radius.</param>
        /// <returns>False if there is no room.</returns>
        public bool TrySetHeight(float height)
        {
            return motor.TrySetHeight(height);
        }

        /// <summary>All that the next tick depends on, besides the world around and its input. Between two ticks.</summary>
        public SimulationState CaptureState()
        {
            return new SimulationState
            {
                Motor = motor.CaptureState(),
                Phase = ActivePhaseId == 0 ? default : new PhaseState
                {
                    Id = ActivePhaseId,
                    Direction = activePhase.Direction,
                    Speed = activePhase.Speed,
                    Duration = activePhase.Duration,
                    ExitSpeed = activePhase.ExitSpeed,
                    GravityMode = activePhase.GravityMode,
                    EntryVelocity = activePhase.EntryVelocity,
                    EndOnContact = activePhase.EndOnContact,
                    CanceledBy = activePhase.CanceledBy,
                    TurnsWithUp = activePhase.TurnsWithUp,
                    KeepsGround = activePhase.KeepsGround,
                    GoesByDisplacement = activePhase.GoesByDisplacement,
                    TimeLeft = phaseTimeLeft,
                    IsDriving = isPhaseDriving,
                    SideVelocity = isPhaseDriving ? sideVelocity : Vector3.zero,
                    FullVelocity = isPhaseDriving ? fullVelocity : Vector3.zero,
                    IsThrownBack = isPhaseDriving && isThrownBack,
                    PendingDisplacement = pendingDisplacement,
                },
                Velocity = SelfVelocity,
                Gravity = gravity,
                HasSupport = Support is not null,
                SupportNormal = supportNormal,
                LastGroundNormal = lastGroundNormal,
                JumpedOffNormal = jumpedOffNormal,
                HasLastGroundSpeed = lastGroundSpeed.HasValue,
                LastGroundSpeed = lastGroundSpeed.GetValueOrDefault(),
                KeptVelocity = keptVelocity,
                PendingAcceleration = pendingAcceleration,
                PendingImpulse = pendingImpulse,
                LastPhaseId = lastPhaseId,
                EndedPhaseId = LastPhaseEnd.Id,
                PhaseEndReason = LastPhaseEnd.Reason,
                HasTurned = hasTurned,
                StoodBeforeTurn = hasTurned && stoodBeforeTurn,
                VelocityBeforeTurn = hasTurned ? velocityBeforeTurn : Vector3.zero,
            };
        }

        /// <summary>
        /// Goes on from there as if nothing had happened since: the same ticks in the same world then lead to the same places. Between
        /// two ticks, and after the world around is back as it was. There are no <see cref="Contacts"/> then, see
        /// <see cref="RestoreContacts"/>. Ids of phases that began since are given again.
        /// </summary>
        /// <param name="support">
        /// What it stood on, in the same physics scene. When it stood on something and this is null, that is looked for again. Where
        /// two platforms meet, that may find the other one.
        /// </param>
        /// <exception cref="ArgumentException">A value is not possible. Nothing has changed.</exception>
        public void RestoreState(in SimulationState state, Collider support = null)
        {
            MovementRunner.ThrowIfBusy();
            state.Check(motor.Radius);
            motor.RestoreState(state.Motor);
            PhaseState phase = state.Phase.Id == 0 ? default : state.Phase;
            ActivePhaseId = phase.Id;
            activePhase = phase.Id == 0 ? default : new VelocityPhase(phase);
            phaseTimeLeft = phase.TimeLeft;
            isPhaseDriving = phase.IsDriving;
            sideVelocity = phase.SideVelocity;
            fullVelocity = phase.FullVelocity;
            isThrownBack = phase.IsThrownBack;
            pendingDisplacement = phase.PendingDisplacement;
            displacementIntent = Vector3.zero;
            leavingPhase = default;
            IsInTickOfPhase = false;
            lastPhaseId = state.LastPhaseId;
            LastPhaseEnd = new PhaseEnd(state.EndedPhaseId, state.PhaseEndReason);

            SelfVelocity = state.Velocity;
            gravity = state.Gravity;
            supportNormal = state.SupportNormal;
            lastGroundNormal = state.LastGroundNormal;
            jumpedOffNormal = state.JumpedOffNormal;
            lastGroundSpeed = state.HasLastGroundSpeed ? state.LastGroundSpeed : null;
            keptVelocity = state.KeptVelocity;
            pendingAcceleration = state.PendingAcceleration;
            pendingImpulse = state.PendingImpulse;
            hasTurned = state.HasTurned;
            stoodBeforeTurn = state.StoodBeforeTurn;
            velocityBeforeTurn = state.VelocityBeforeTurn;

            // Also what has been destroyed counts as handed in: until the next tick it still stands on that.
            Support = state.HasSupport ? support : null;

            if (state.HasSupport && support is null)
            {
                Support = motor.FindSupportHere(out Vector3 normal);
                supportNormal = Vector3.Dot(normal, supportNormal) > SameNormal ? supportNormal : normal;
            }
        }

        /// <summary>For who looks at <see cref="Contacts"/> before the next tick. That does not depend on them.</summary>
        /// <param name="contacts">As they were, no more than eight.</param>
        public void RestoreContacts(ReadOnlySpan<MovementContact> contacts)
        {
            MovementRunner.ThrowIfBusy();
            motor.RestoreContacts(contacts);
        }

        private void TurnPhase(Quaternion turn)
        {
            activePhase = activePhase.With(turn * activePhase.Direction, activePhase.Speed);

            if (isPhaseDriving)
            {
                sideVelocity = turn * sideVelocity;
                fullVelocity = turn * fullVelocity;
                velocityBeforeTurn = turn * velocityBeforeTurn;
            }
        }

        public MovementResult Simulate(float deltaTime, MovementInput input = default, Vector3[] carryDisplacements = null)
        {
            MovementResult result = Simulate(deltaTime, input, carryDisplacements, Vector3.zero);
            EndTick(ref result);
            return result;
        }

        /// <summary>Without the end of the phase: other characters may still get in its way. See <see cref="EndTick"/>.</summary>
        /// <param name="carrierTurn">See <see cref="MovementRequest.CarrierTurn"/>.</param>
        internal MovementResult Simulate(float deltaTime, MovementInput input, Vector3[] carryDisplacements, Vector3 carrierTurn)
        {
            bool hasPhase = ActivePhaseId != 0;
            carryDisplacements = KeepsGround ? carryDisplacements : null;
            Vector3 slowdown = Vector3.zero;
            Vector3 led = Vector3.zero;
            hasTurned = false;
            steeredVelocity = SelfVelocity;
            SelfVelocity = input.Frozen ? Vector3.zero : SelfVelocity;
            keptVelocity = input.Frozen ? Vector3.zero : keptVelocity;

            // Only now: other characters may have moved it after its own move.
            lastGroundNormal = IsGrounded ? supportNormal : lastGroundNormal;

            // Checked again: the ground or the character may have been moved since the last tick.
            bool takesOff = !hasPhase && !input.Frozen && input.Jump && GetPull() > 0f;
            Collider found = motor.FindSupportAfterCarry(carryDisplacements, deltaTime, out Vector3 groundNormal, Support, carrierTurn, takesOff, SelfVelocity.magnitude);
            bool supported = found != null;
            bool grounded = supported && !IsRising;
            bool jumps = takesOff && (grounded || (input.JumpsLate && !IsRisingByItself && motor.IsWalkable(lastGroundNormal)));
            Vector3 velocity = SelfVelocity;
            bool isInTheAir = Support is null;
            groundBefore = isInTheAir && grounded ? found : null;
            fallGain = 0f;

            if (grounded)
            {
                lastGroundSpeed = input.Speed;
            }
            else if (jumps)
            {
                groundNormal = lastGroundNormal;
            }

            // The ground has taken up the fall. What is left of it must not weaken a jump.
            if (jumps || (grounded && !hasPhase))
            {
                velocity = motor.RemoveDownward(velocity);
            }

            // Speed the character really has. What the input asks for may be blocked, so it must not make a jump higher.
            Vector3 takeoffVelocity = velocity + pendingImpulse;

            if (jumps)
            {
                jumpedOffNormal = groundNormal;
            }
            else if (hasPhase || !IsRising || Vector3.Dot(velocity, jumpedOffNormal) <= SpeedTolerance)
            {
                jumpedOffNormal = Vector3.zero;
            }

            if (hasPhase)
            {
                velocity = DrivePhase(deltaTime, out slowdown, out led);
            }

            // Before locomotion: braking then cancels a push weaker than itself and only lets the excess through.
            velocity += pendingAcceleration * deltaTime;
            pendingAcceleration = Vector3.zero;
            Vector3 gravityAside = grounded && !hasPhase ? Vector3.ProjectOnPlane(gravity, motor.Up) : Vector3.zero;
            velocity += gravityAside * deltaTime;

            if (!hasPhase)
            {
                if (grounded)
                {
                    velocity = ApplyLocomotion(velocity, input, true, groundNormal, deltaTime);
                }
                else
                {
                    Vector3 steeringNormal = locomotion.KeepClimbSpeed && motor.IsWalkable(jumpedOffNormal) ? jumpedOffNormal : motor.Up;
                    Vector3 before = velocity;
                    velocity += motor.StopAtBanks(ApplyLocomotion(velocity, input, false, steeringNormal, deltaTime) - velocity);
                    steeredVelocity += velocity - before;
                }
            }

            if (!hasPhase || activePhase.GravityMode == GravityMode.Apply)
            {
                velocity += (gravity - gravityAside) * deltaTime;
                fallGain = GetPull() * deltaTime;
            }

            velocity += pendingImpulse;
            pendingImpulse = Vector3.zero;

            // On the ground the speed of the phase counts along the surface, as for walking, unless the character leaves the ground
            // with all else it has in this tick. The motor adds the climb to the horizontal part.
            if (hasPhase && grounded && activePhase.KeepsGround && activePhase.Speed > 0f)
            {
                Vector3 drive = activePhase.Direction * activePhase.Speed - slowdown;
                float share = GetShareAlongGround(drive, groundNormal);
                Vector3 along = velocity - drive * (1f - share);
                bool leaves = motor.IsLeavingGround(along, groundNormal);

                // Where only the slower one would leave, the ground holds it as it holds the faster one: it loses what goes up.
                if (!leaves || !motor.IsLeavingGround(velocity, groundNormal))
                {
                    velocity = leaves ? along - motor.Up * Vector3.Dot(along, motor.Up) : along;
                    slowdown *= share;
                }
            }

            if (jumps)
            {
                velocity += motor.Up * GetJumpSpeed(deltaTime);
            }

            // On the ground the velocity is horizontal and the motor adds the climb. That part must not get lost in the air.
            if ((jumps || (grounded && !hasPhase)) && locomotion.KeepClimbSpeed && Vector3.Dot(velocity, motor.Up) > SpeedTolerance)
            {
                velocity += motor.Up * Mathf.Max(0f, GetClimbSpeed(jumps ? takeoffVelocity : velocity, groundNormal));
            }

            if (input.Frozen)
            {
                velocity = slowdown = led = Vector3.zero;
            }

            isThrownBack = Vector3.Dot(velocity + slowdown, activePhase.Direction) < 0f;
            MovementRequest request = new()
            {
                SelfVelocity = velocity,
                TrackedIntent = PhaseIntent,
                NeedsOwnWay = true,
                CarryDisplacements = carryDisplacements,

                // Otherwise what it stood on is like any other platform.
                Carrier = carryDisplacements is { Length: > 0 } ? Support : null,
                CarrierTurn = carrierTurn,
                SideVelocity = hasPhase ? Vector3.ProjectOnPlane(velocity - led, activePhase.Direction) : Vector3.zero,
                FullVelocity = slowdown == Vector3.zero ? Vector3.zero : velocity + slowdown,
                StopsOnContact = activePhase.EndOnContact,
                IgnoresGround = !KeepsGround,
            };

            if (isInTheAir)
            {
                fallSpeed = grounded ? fallGain - Vector3.Dot(SelfVelocity, motor.Up) : -Vector3.Dot(velocity, motor.Up);
            }

            velocityBeforeMove = velocity;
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

            if (hasPhase)
            {
                sideVelocity = result.ResolvedSideVelocity;
                fullVelocity = slowdown == Vector3.zero ? SelfVelocity : result.ResolvedFullVelocity;
            }

            IsInTickOfPhase = hasPhase;
            return result;
        }

        /// <param name="slowdown">What it lacks in its last tick, to end in time.</param>
        /// <param name="led">What of the velocity is there for this tick only, for a phase that goes by displacement.</param>
        private Vector3 DrivePhase(float deltaTime, out Vector3 slowdown, out Vector3 led)
        {
            if (!isPhaseDriving)
            {
                isPhaseDriving = true;
                bool drops = activePhase.EntryVelocity == EntryVelocity.Drop;
                sideVelocity = drops ? Vector3.zero : SelfVelocity;
                keptVelocity = drops ? Vector3.zero : keptVelocity;

                if (activePhase.EntryVelocity == EntryVelocity.DropVertical)
                {
                    Vector3 dropped = Vector3.ProjectOnPlane(motor.Up, activePhase.Direction).normalized;
                    sideVelocity = Vector3.ProjectOnPlane(sideVelocity, dropped);
                    keptVelocity = Vector3.ProjectOnPlane(keptVelocity, dropped);
                }
            }

            sideVelocity = Vector3.ProjectOnPlane(sideVelocity, activePhase.Direction);

            // What the phase writes itself does not come from the platform any more.
            keptVelocity = Vector3.ProjectOnPlane(keptVelocity, activePhase.Direction);
            float speed = activePhase.Speed * (phaseTimeLeft > deltaTime - PhaseTimeTolerance ? 1f : (float)(phaseTimeLeft / deltaTime));
            slowdown = activePhase.Direction * (activePhase.Speed - speed);
            phaseTimeLeft -= deltaTime;
            led = pendingDisplacement / deltaTime;
            displacementIntent = led.normalized;
            pendingDisplacement = Vector3.zero;
            return sideVelocity + activePhase.Direction * speed + led;
        }

        /// <summary>After everything that can be in the way of the phase in this tick.</summary>
        internal void EndTick(ref MovementResult result)
        {
            IsInTickOfPhase = false;

            if (leavingPhase.Duration > 0f)
            {
                LeavePhase(leavingPhase);
                leavingPhase = default;
            }
            else if (isPhaseDriving && activePhase.EndOnContact && result.IntentBlocked)
            {
                EndPhase(PhaseEndReason.Contact);
            }
            else if (isPhaseDriving && phaseTimeLeft <= PhaseTimeTolerance)
            {
                EndPhase(PhaseEndReason.Elapsed);
            }

            result.ResolvedVelocity = SelfVelocity;
        }

        /// <summary>It has left a platform in this tick and goes on with the speed of that.</summary>
        internal void LeavePlatform(Vector3 velocity, bool hasJumped, ref MovementResult result)
        {
            // A lift on its way down must not weaken a jump.
            keptVelocity = hasJumped ? motor.RemoveDownward(velocity) : velocity;
            AddVelocity(keptVelocity, ref result);
        }

        /// <summary>It has come down and left again in the same tick, so only what lifts it has changed its velocity.</summary>
        /// <param name="velocity">Of the ground in between.</param>
        internal void LeaveAtOnce(Vector3 velocity, ref MovementResult result)
        {
            Vector3 lift = motor.Up * Mathf.Max(0f, Vector3.Dot(velocity, motor.Up));
            Vector3 aside = Vector3.ProjectOnPlane(velocity, motor.Up);

            // Aside it had no time to take over anything: it keeps only what it has already.
            float speed = Mathf.Clamp(Vector3.Dot(SelfVelocity, aside.normalized), 0f, aside.magnitude);
            keptVelocity = lift + aside.normalized * speed;
            AddVelocity(lift, ref result);
        }

        /// <summary>It has come down on a platform in this tick. From now on its velocity is what it has besides that one.</summary>
        internal void LandOnPlatform(Vector3 velocity, ref MovementResult result)
        {
            float rise = Vector3.Dot(velocity, motor.Up);

            // The platform has stopped the fall, but it may also have caught up with who still rises.
            AddVelocity(motor.Up * (rise - (IsRising ? Mathf.Max(0f, rise) : 0f)) - velocity, ref result);
        }

        /// <summary>At the end of a tick that began in the air. Tells whether it is over, and how fast it was then.</summary>
        /// <param name="ground">How fast that moves.</param>
        internal void EndFall(Vector3 ground, float deltaTime, ref MovementResult result)
        {
            // It may have jumped off again at once, or gone over the edge.
            result.Landed = IsGrounded || GroundBetween is not null;

            if (!result.Landed)
            {
                return;
            }

            float rise = Vector3.Dot(ground, motor.Up);
            float speed = fallSpeed + rise;

            // A tick moves at one speed, which is right in the middle of it. They met after this share. Not known when it has jumped since.
            float share = result.Jumped || speed <= SpeedTolerance ? 0.5f : Mathf.Clamp01((rise - Vector3.Dot(result.ActualDisplacement, motor.Up) / deltaTime) / speed);
            result.LandingSpeed = Mathf.Max(0f, speed + fallGain * (share - 0.5f));
        }

        private void AddVelocity(Vector3 velocity, ref MovementResult result)
        {
            SelfVelocity += velocity;
            result.ResolvedVelocity = SelfVelocity;

            if (isPhaseDriving)
            {
                sideVelocity += velocity;
                fullVelocity += velocity;
            }
        }

        /// <summary>What anything but steering has taken away of the speed of the platform does not come back. At the end of a tick.</summary>
        internal void LimitKeptVelocity()
        {
            if (Support is not null)
            {
                keptVelocity = Vector3.zero;
                return;
            }

            if (keptVelocity == Vector3.zero)
            {
                return;
            }

            // One after the other: a push forward does not make up for the wall that it leads into.
            LimitKeptVelocity(steeredVelocity, velocityBeforeMove);
            LimitKeptVelocity(velocityBeforeMove, SelfVelocity);
        }

        private void LimitKeptVelocity(Vector3 before, Vector3 after)
        {
            Vector3 lost = Vector3.ProjectOnPlane(before - after, motor.Up);
            float size = lost.magnitude;

            if (size <= SpeedTolerance)
            {
                return;
            }

            // Only along what has stopped it. Who has come to a stop there has nothing left to go on with, however it steered.
            Vector3 way = lost / size;
            float kept = Mathf.Max(0f, Vector3.Dot(keptVelocity, way));
            keptVelocity -= way * (Vector3.Dot(after, way) <= SpeedTolerance ? kept : Mathf.Min(size, kept));
        }

        /// <summary>After the character was moved aside by another one. What it still walks then is what that one has left of it.</summary>
        internal void EndContact(Vector3 selfVelocity, Collider support, Vector3 normal, ref MovementResult result)
        {
            SelfVelocity = result.ResolvedVelocity = selfVelocity;
            Support = result.Support = support;
            supportNormal = result.SupportNormal = support is null ? motor.Up : normal;
        }

        /// <summary>The same for the parts of a phase that drove in this tick.</summary>
        internal void EndContactOfPhase(Vector3 side, Vector3 full, float blockedSpeed, ref MovementResult result)
        {
            sideVelocity = side;
            fullVelocity = full;
            result.IntentBlocked |= blockedSpeed > SpeedTolerance;
        }

        private Vector3 ApplyLocomotion(Vector3 velocity, in MovementInput input, bool grounded, Vector3 surfaceNormal, float deltaTime)
        {
            // In the air as on the platform that it has left.
            Vector3 planar = Vector3.ProjectOnPlane(grounded ? velocity : velocity - keptVelocity, motor.Up);
            Vector3 direction = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(input.Move, motor.Up), 1f);
            Vector3 target = direction * (lastGroundSpeed ?? input.Speed);
            float climb = direction == Vector3.zero ? 0f : GetClimbSpeed(direction.normalized, surfaceNormal);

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

        /// <summary>How much of its horizontal part to keep, so that with the climb the motor adds on that ground it is as long as before.</summary>
        private float GetShareAlongGround(Vector3 velocity, Vector3 groundNormal)
        {
            Vector3 planar = Vector3.ProjectOnPlane(velocity, motor.Up);
            float climb = GetClimbSpeed(planar.normalized, groundNormal);
            return 1f / Mathf.Sqrt(1f + climb * climb);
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
