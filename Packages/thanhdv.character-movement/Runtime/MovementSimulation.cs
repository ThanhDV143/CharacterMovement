using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>The once-per-tick part of movement: decides the self velocity, then lets the motor resolve it.</summary>
    internal sealed class MovementSimulation
    {
        private const float SpeedTolerance = KinematicMotor.SpeedTolerance;

        /// <summary>Which way a ceiling leans that leans less than this is only rounding. It cannot lead a jump aside by more than the tolerance.</summary>
        private const float MinLean = 1e-4f;

        /// <summary>Two surfaces that are closer to parallel than about 0.006° do not meet. The square of the sine.</summary>
        private const float MinCrease = 1e-8f;

        // For durations that are whole ticks but for rounding.
        private const float PhaseTimeTolerance = 1e-5f;

        /// <summary>Cosine. Found again, the same ground may tell it a little differently.</summary>
        private const float SameNormal = 0.9999f;

        /// <summary>Ground that is farther below than before by more than this once it has carried the character is not where it was any more.</summary>
        private const float SamePlace = 2.5e-4f;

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
        private bool hasPhaseBegunInTheAir;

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

        // In the world it goes as fast as these two together, on the ground and in the air. Nothing but the ground adds to the second one, and
        // phases and steering only ever change the first.
        private Vector3 own;
        private Vector3 given;

        // Once that is as fast as the ground, it is settled and stays so, however fast that gets.
        private bool isSettled;

        // How fast that goes, for SelfVelocity. Zero in the air.
        private Vector3 ground;

        private Vector3 givenBeforeTurn;
        private Vector3 groundBeforeTurn;
        private Vector3 upBeforeTurn;

        // Within a tick: how fast something else comes up from below than what has carried it.
        private float riseOfOther;

        /// <summary>What it stood on as the tick began, if that was put elsewhere just before. For this tick it gives this character nothing.</summary>
        private MovingPlatform putAway;
        private bool keepsGiven;
        private bool wasSliding;

        // What of the way that others see is its slide: as far as it has slid in this tick and still does.
        private Vector3 slideAmongOthers;

        // Within a tick: how fast it wanted to go, both parts, and what is in the way of that, first the world and then others.
        private Vector3 ownInMove;
        private Vector3 givenInMove;
        private Vector3 ownBeforeOthers;
        private Vector3 sideBeforeOthers;
        private Vector3 fullBeforeOthers;
        private readonly Vector3[] stops = new Vector3[2 * KinematicMotor.MaxContacts];
        private readonly float[] speedsOfStops = new float[2 * KinematicMotor.MaxContacts];
        private readonly float[] least = new float[2 * KinematicMotor.MaxContacts];
        private int stopCount;

        // Within a tick that begins in the air: how fast it falls, how much of that is new, and whether there was ground before it moved.
        private float fallSpeed;
        private float fallGain;
        private Collider groundBefore;

        /// <summary>Against what it stands on. In the air, in the world.</summary>
        public Vector3 SelfVelocity => own + Slide;

        /// <summary>How fast the ground has made it by now. In the world.</summary>
        internal Vector3 Given => given;

        internal Vector3 Own => own;

        /// <summary>How fast it goes over what it stands on, for those that it meets.</summary>
        internal Vector3 VelocityAmongOthers => own + slideAmongOthers;

        /// <summary>By how much the ground has not taken it along yet. In the air, what it has from the ground.</summary>
        private Vector3 Slide => given - ground;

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

        /// <summary>How far above that it was when the last tick was over. A landing may leave a little.</summary>
        private float wayToSupport;

        /// <summary>Stands for ground that is gone, when a state is put back and nobody says any more what it was. Like what has been destroyed.</summary>
        private static readonly Collider Gone = new BoxCollider();

        /// <summary>
        /// Whose part it stood on when the last tick was over: a platform, a body of the game, or null. That stays so when the part is
        /// destroyed or goes to another one, and it alone says what is the same ground and what takes it along.
        /// </summary>
        private Component owner;

        internal MovingPlatform Platform => owner as MovingPlatform;

        /// <param name="stillGround">What it stood on when that belonged to nobody, or null.</param>
        internal void RememberOwner(Collider stillGround)
        {
            // The body or the platform itself may have been taken off meanwhile.
            bool isKnown = ReferenceEquals(Support, stillGround) && (owner is null || owner != null);
            owner = Support is null ? null : isKnown ? owner : MovingPlatform.GetOwner(Support);
        }

        /// <summary>What is still ground may have become part of a platform since.</summary>
        internal MovingPlatform FindPlatform()
        {
            if (owner is null && Support is not null)
            {
                owner = MovingPlatform.Find(Support);
            }

            MovingPlatform platform = Platform;
            return platform == null ? null : platform;
        }

        /// <summary>Whether that belongs to what the character stood on when the last tick was over.</summary>
        internal bool IsOfOwner(Collider other)
        {
            return owner != null && ReferenceEquals(MovingPlatform.GetOwner(other), owner);
        }

        /// <summary>
        /// Whether the platform still bears it: the part that it stood on, or in its place another one at the same height. All else is new
        /// ground, also when that is in the same place or goes the same way.
        /// </summary>
        internal bool IsBorneBy(MovingPlatform platform)
        {
            if (motor.IsSolid(Support) && IsOfOwner(Support) && motor.IsStillAt(Support, platform))
            {
                return true;
            }

            Collider other = motor.FindGroundOn(platform, wayToSupport, SamePlace);

            if (other is null)
            {
                return false;
            }

            Support = other;
            return true;
        }

        /// <summary>The ground that was there in this tick before it moved, or null. It may have jumped off that since.</summary>
        internal Collider GroundBefore => groundBefore;

        /// <summary>The same for who has stood before as well: what it stands on may have been exchanged since the last tick.</summary>
        internal Collider GroundAtStart { get; private set; }

        /// <summary>
        /// It stood when the last tick was over, but in this one there was nothing below it any more, even before it moved. Or it is pushed
        /// down, and that is not what bears it now, or not where it was: then it comes down on something.
        /// </summary>
        internal bool HasLostGround { get; private set; }

        /// <summary>The ground that it has stood on is not where it was: put elsewhere, or lower. Up to where that still bears it, that counts only for who is pushed down.</summary>
        internal bool IsGroundElsewhere { get; private set; }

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
        internal Vector3 SideVelocity => sideVelocity + slideAmongOthers;
        internal Vector3 FullVelocity => fullVelocity + slideAmongOthers;

        private bool IsRising => Vector3.Dot(SelfVelocity, motor.Up) > SpeedTolerance;

        /// <summary>By more than what a platform on its way up has given it.</summary>
        private bool IsRisingByItself => Vector3.Dot(own, motor.Up) > SpeedTolerance;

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
            Vector3 led = fullVelocity - sideVelocity;
            bool isCapped = phase.ExitSpeed > 0f && !float.IsPositiveInfinity(phase.ExitSpeed);
            float share = isCapped && phase.KeepsGround && IsGrounded && !motor.IsLeavingGround(led, supportNormal) ? GetShareAlongGround(led, supportNormal) : 1f;
            own = isThrownBack ? fullVelocity : sideVelocity + Vector3.ClampMagnitude(led, phase.ExitSpeed * share);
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
            own = given = ground = Vector3.zero;
            isSettled = false;
            wayToSupport = 0f;
            Support = null;
            owner = null;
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
                velocityBeforeTurn = stoodBeforeTurn && !isPhaseDriving ? own + motor.Up * GetClimbSpeed(own, supportNormal) : own;
                (givenBeforeTurn, groundBeforeTurn, upBeforeTurn) = (given, ground, motor.Up);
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

            motor.BeginOn(Support);
            Support = motor.FindSupportHere(out supportNormal);
            wayToSupport = motor.WayToGround;
            owner = MovingPlatform.GetOwner(Support);
            bool isHeld = stoodBeforeTurn && KeepsGround && Support is not null && Vector3.Dot(velocityBeforeTurn, supportNormal) <= SpeedTolerance;
            own = isHeld ? Vector3.ProjectOnPlane(velocityBeforeTurn, motor.Up) : velocityBeforeTurn;

            // On the ground that turns along. Who has lost it goes on in the world as before.
            bool goesAlong = stoodBeforeTurn && Support is not null;
            Quaternion turn = Spines.GetTurn(upBeforeTurn, motor.Up);
            given = goesAlong ? turn * givenBeforeTurn : givenBeforeTurn;
            ground = goesAlong ? turn * groundBeforeTurn : Vector3.zero;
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
                    HasBegunInTheAir = isPhaseDriving && hasPhaseBegunInTheAir,
                    SideVelocity = isPhaseDriving ? sideVelocity : Vector3.zero,
                    FullVelocity = isPhaseDriving ? fullVelocity : Vector3.zero,
                    IsThrownBack = isPhaseDriving && isThrownBack,
                    PendingDisplacement = pendingDisplacement,
                },
                OwnVelocity = own,
                GivenVelocity = given,
                IsSettled = isSettled,
                WayToSupport = wayToSupport,
                GroundVelocity = ground,
                Gravity = gravity,
                HasSupport = Support is not null,
                IsOnPlatform = Support is not null && owner is MovingPlatform,
                SupportNormal = supportNormal,
                LastGroundNormal = lastGroundNormal,
                JumpedOffNormal = jumpedOffNormal,
                HasLastGroundSpeed = lastGroundSpeed.HasValue,
                LastGroundSpeed = lastGroundSpeed.GetValueOrDefault(),
                PendingAcceleration = pendingAcceleration,
                PendingImpulse = pendingImpulse,
                LastPhaseId = lastPhaseId,
                EndedPhaseId = LastPhaseEnd.Id,
                PhaseEndReason = LastPhaseEnd.Reason,
                HasTurned = hasTurned,
                StoodBeforeTurn = hasTurned && stoodBeforeTurn,
                VelocityBeforeTurn = hasTurned ? velocityBeforeTurn : Vector3.zero,
                GivenBeforeTurn = hasTurned ? givenBeforeTurn : Vector3.zero,
                GroundBeforeTurn = hasTurned ? groundBeforeTurn : Vector3.zero,
                UpBeforeTurn = hasTurned ? upBeforeTurn : Vector3.zero,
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
        /// <param name="platform">
        /// Whose part that was. Only needed where the part may be destroyed or belong to another platform by now, else the part tells it.
        /// </param>
        /// <exception cref="ArgumentException">A value is not possible. Nothing has changed.</exception>
        public void RestoreState(in SimulationState state, Collider support = null, MovingPlatform platform = null)
        {
            MovementRunner.ThrowIfBusy();
            state.Check(motor.Radius);
            motor.RestoreState(state.Motor);
            PhaseState phase = state.Phase.Id == 0 ? default : state.Phase;
            ActivePhaseId = phase.Id;
            activePhase = phase.Id == 0 ? default : new VelocityPhase(phase);
            phaseTimeLeft = phase.TimeLeft;
            isPhaseDriving = phase.IsDriving;
            hasPhaseBegunInTheAir = phase.HasBegunInTheAir;
            sideVelocity = phase.SideVelocity;
            fullVelocity = phase.FullVelocity;
            isThrownBack = phase.IsThrownBack;
            pendingDisplacement = phase.PendingDisplacement;
            displacementIntent = Vector3.zero;
            leavingPhase = default;
            IsInTickOfPhase = false;
            lastPhaseId = state.LastPhaseId;
            LastPhaseEnd = new PhaseEnd(state.EndedPhaseId, state.PhaseEndReason);

            own = state.OwnVelocity;
            given = state.GivenVelocity;
            isSettled = state.IsSettled;
            wayToSupport = state.WayToSupport;
            ground = state.GroundVelocity;
            gravity = state.Gravity;
            supportNormal = state.SupportNormal;
            lastGroundNormal = state.LastGroundNormal;
            jumpedOffNormal = state.JumpedOffNormal;
            lastGroundSpeed = state.HasLastGroundSpeed ? state.LastGroundSpeed : null;
            pendingAcceleration = state.PendingAcceleration;
            pendingImpulse = state.PendingImpulse;
            hasTurned = state.HasTurned;
            stoodBeforeTurn = state.StoodBeforeTurn;
            velocityBeforeTurn = state.VelocityBeforeTurn;
            (givenBeforeTurn, groundBeforeTurn, upBeforeTurn) = (state.GivenBeforeTurn, state.GroundBeforeTurn, state.UpBeforeTurn);

            // Also what has been destroyed counts as handed in: until the next tick it still stands on that.
            Support = state.HasSupport ? support : null;
            motor.BeginOn(null);

            if (state.HasSupport && support is null)
            {
                Collider found = motor.FindSupportHere(out Vector3 normal, platform);

                // Anything at another height is not what it stood on, whatever has become of that.
                bool isSame = found is not null && Mathf.Abs(motor.WayToGround - wayToSupport) <= SamePlace
                    && (platform is null ? MovingPlatform.Find(found) != null == state.IsOnPlatform : ReferenceEquals(MovingPlatform.Find(found), platform));
                Support = isSame ? found : Gone;
                supportNormal = !isSame || Vector3.Dot(normal, supportNormal) > SameNormal ? supportNormal : normal;
            }

            owner = Support is null ? null : platform is not null ? platform : MovingPlatform.GetOwnerOfPart(Support);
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
            input.IsOnPlatform |= carryDisplacements is { Length: > 0 };

            foreach (Vector3 step in carryDisplacements ?? Array.Empty<Vector3>())
            {
                input.GroundVelocity += step / deltaTime;
            }

            MovementResult result = Simulate(deltaTime, input, carryDisplacements, Vector3.zero);
            EndTick(ref result);
            given = Support is null ? Vector3.zero : given;
            ground = Support is null ? Vector3.zero : ground;
            owner = MovingPlatform.GetOwner(Support);
            result.ResolvedVelocity = SelfVelocity;
            return result;
        }

        /// <summary>Without the end of the phase: other characters may still get in its way. See <see cref="EndTick"/>.</summary>
        /// <param name="carrierTurn">See <see cref="MovementRequest.CarrierTurn"/>.</param>
        internal MovementResult Simulate(float deltaTime, MovementInput input, Vector3[] carryDisplacements, Vector3 carrierTurn)
        {
            bool hasPhase = ActivePhaseId != 0;
            carryDisplacements = KeepsGround ? carryDisplacements : null;
            bool isCarried = KeepsGround && input.IsOnPlatform;
            Vector3 slowdown = Vector3.zero;
            Vector3 led = Vector3.zero;
            hasTurned = false;
            riseOfOther = 0f;
            keepsGiven = input.KeepsGiven;

            if (input.Frozen)
            {
                own = Vector3.zero;
                given = ground;
            }

            Vector3 velocityAtStart = SelfVelocity;
            Vector3 slideBefore = Support is null ? Vector3.zero : Slide;

            // Only now: other characters may have moved it after its own move.
            lastGroundNormal = IsGrounded ? supportNormal : lastGroundNormal;

            // Checked again: the ground or the character may have been moved since the last tick.
            bool takesOff = !hasPhase && !input.Frozen && input.Jump && GetPull() > 0f;
            motor.BeginOn(Support);
            Collider found = motor.FindSupportAfterCarry(carryDisplacements, deltaTime, out Vector3 groundNormal, Support, carrierTurn, takesOff, SelfVelocity.magnitude);
            bool supported = found != null;
            bool grounded = supported && !IsRising;
            bool jumps = takesOff && (grounded || (input.JumpsLate && !IsRisingByItself && motor.IsWalkable(lastGroundNormal)));
            bool isRising = IsRising;
            bool isInTheAir = Support is null;
            bool isSame = supported && !input.IsGroundGone && (ReferenceEquals(found, Support) || IsOfOwner(found));
            bool isPushedDown = !isInTheAir && IsPushedDown(deltaTime);
            IsGroundElsewhere = !isInTheAir && KeepsGround && (!supported || (isPushedDown && (input.IsGroundGone || (isSame && (input.IsGroundPut || motor.WayToGround > Mathf.Max(0f, wayToSupport) + SamePlace)))));
            HasLostGround = !isInTheAir && (!supported || (isPushedDown && (!isSame || IsGroundElsewhere)));
            motor.StandsOn = found;
            bool isOffGround = !IsGrounded || HasLostGround;
            GroundAtStart = grounded ? found : null;
            groundBefore = isInTheAir || HasLostGround ? GroundAtStart : null;
            fallGain = 0f;

            if (grounded)
            {
                lastGroundSpeed = input.Speed;
            }
            else if (jumps)
            {
                groundNormal = lastGroundNormal;
            }

            bool isLed = KeepsGround && grounded;
            TakeAlong(found, isLed, isCarried, input, deltaTime);
            Vector3 velocity = own;

            // The ground has taken up the fall. What is left of it must not weaken a jump, and neither must a lift on its way down.
            if (jumps && !isLed)
            {
                given = motor.RemoveDownward(given);
                velocity = motor.RemoveDownward(own + given) - given;
            }
            else if (jumps || (grounded && !hasPhase))
            {
                velocity = motor.RemoveDownward(velocity);
            }

            // Over the ground that it stands on, or stood on.
            Vector3 slide = isLed ? Slide : slideBefore;

            // Speed the character really has. What the input asks for may be blocked, so it must not make a jump higher.
            Vector3 takeoffVelocity = velocity + slide + pendingImpulse;

            if (jumps)
            {
                jumpedOffNormal = groundNormal;
            }
            else if (hasPhase || !isRising || Vector3.Dot(velocity, jumpedOffNormal) <= SpeedTolerance)
            {
                jumpedOffNormal = Vector3.zero;
            }

            if (hasPhase)
            {
                velocity = DrivePhase(deltaTime, isLed, out slowdown, out led);
            }

            // The ground that is there already has caught it after that.
            float pushDown = Mathf.Max(0f, -Vector3.Dot(pendingImpulse + pendingAcceleration * deltaTime, motor.Up));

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
                    velocity += motor.StopAtBanks(ApplyLocomotion(velocity, input, false, steeringNormal, deltaTime) - velocity);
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
                bool leaves = motor.IsLeavingGround(along + slide, groundNormal);

                // Where only the slower one would leave, the ground holds it as it holds the faster one: it loses what goes up.
                if (!leaves || !motor.IsLeavingGround(velocity + slide, groundNormal))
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
                velocity += motor.Up * Mathf.Max(0f, GetClimbSpeed(jumps ? takeoffVelocity : velocity + slide, groundNormal));
            }

            if (input.Frozen)
            {
                velocity = slowdown = led = Vector3.zero;
            }

            isThrownBack = Vector3.Dot(velocity + slowdown, activePhase.Direction) < 0f;
            Vector3 slideInMove = Slide;
            MovementRequest request = new()
            {
                SelfVelocity = velocity + Slide,
                TrackedIntent = PhaseIntent,
                NeedsOwnWay = true,
                CarryDisplacements = carryDisplacements,

                // Otherwise what it stood on is like any other platform.
                Carrier = carryDisplacements is { Length: > 0 } ? Support : null,
                CarrierTurn = carrierTurn,
                SideVelocity = hasPhase ? Vector3.ProjectOnPlane(velocity - led, activePhase.Direction) + Slide : Vector3.zero,
                FullVelocity = slowdown == Vector3.zero ? Vector3.zero : velocity + slowdown + Slide,
                StopsOnContact = activePhase.EndOnContact,
                IgnoresGround = !KeepsGround,
            };

            if (isOffGround)
            {
                fallSpeed = grounded ? fallGain + pushDown - Vector3.Dot(velocityAtStart, motor.Up) : -Vector3.Dot(velocity + Slide, motor.Up);
            }

            MovementResult result = motor.MoveInSameTick(request, deltaTime);
            result.Jumped = jumps;
            Support = result.Support;
            wayToSupport = motor.WayToGround;
            supportNormal = result.SupportNormal;

            // What locomotion gained in the jump tick turns into climb speed only now, as far as no wall has taken it away.
            if (jumps && locomotion.KeepClimbSpeed && Vector3.Dot(result.ResolvedVelocity, motor.Up) > SpeedTolerance)
            {
                Vector3 ofGround = isLed ? Vector3.zero : given - slide;
                float climb = Mathf.Min(GetClimbSpeed(velocity + slide, groundNormal), GetClimbSpeed(result.ResolvedVelocity - ofGround, groundNormal));
                float gained = Mathf.Max(0f, climb - Mathf.Max(0f, GetClimbSpeed(takeoffVelocity, groundNormal)));
                result.ResolvedVelocity = motor.ClipToPlanes(result.ResolvedVelocity + motor.Up * gained);
                velocity += motor.Up * gained;
            }

            if (input.Frozen)
            {
                own = ownInMove = sideVelocity = fullVelocity = Vector3.zero;
                givenInMove = given;
                stopCount = 0;
            }
            else
            {
                StopAtContacts(velocity, request, hasPhase, slowdown, result, deltaTime);
            }

            (ownBeforeOthers, sideBeforeOthers, fullBeforeOthers) = (own, sideVelocity, fullVelocity);
            slideAmongOthers = Support is null || Slide.sqrMagnitude <= slideInMove.sqrMagnitude ? Slide : slideInMove;
            wasSliding = Support is not null && slideAmongOthers.magnitude > SpeedTolerance;

            result.ResolvedVelocity = SelfVelocity;
            IsInTickOfPhase = hasPhase;
            return result;
        }

        /// <param name="isLed">By the ground. Otherwise it flies.</param>
        /// <param name="slowdown">What it lacks in its last tick, to end in time.</param>
        /// <param name="led">What of the velocity is there for this tick only, for a phase that goes by displacement.</param>
        private Vector3 DrivePhase(float deltaTime, bool isLed, out Vector3 slowdown, out Vector3 led)
        {
            Vector3 side = isPhaseDriving ? sideVelocity : own;

            if (!isPhaseDriving)
            {
                isPhaseDriving = true;

                // What the ground goes on giving is not for a phase to take. In the air it goes along the phase as fast as that says, all in all.
                if (activePhase.EntryVelocity == EntryVelocity.Drop)
                {
                    side = Vector3.zero;
                    given = isLed ? given : Vector3.zero;
                }
                else if (activePhase.EntryVelocity == EntryVelocity.DropVertical)
                {
                    side = Vector3.ProjectOnPlane(side, Vector3.ProjectOnPlane(motor.Up, activePhase.Direction).normalized);
                    given = isLed ? given : Vector3.ProjectOnPlane(given, Vector3.ProjectOnPlane(motor.Up, activePhase.Direction).normalized);
                }

                hasPhaseBegunInTheAir = !isLed;
            }

            // Once the ground has led it, what that has given counts as on the way from there.
            hasPhaseBegunInTheAir &= !isLed;
            given = hasPhaseBegunInTheAir && keepsGiven ? Vector3.ProjectOnPlane(given, activePhase.Direction) : given;

            sideVelocity = Vector3.ProjectOnPlane(side, activePhase.Direction);
            float speed = activePhase.Speed * (phaseTimeLeft > deltaTime - PhaseTimeTolerance ? 1f : (float)(phaseTimeLeft / deltaTime));
            slowdown = activePhase.Direction * (activePhase.Speed - speed);
            phaseTimeLeft -= deltaTime;
            led = pendingDisplacement / deltaTime;
            displacementIntent = led.normalized;
            pendingDisplacement = Vector3.zero;
            return sideVelocity + activePhase.Direction * speed + led;
        }

        /// <summary>What the ground gives it in this tick, before it moves. It brakes against that as it would on ground that stands still.</summary>
        /// <param name="on">What it stands on, or null.</param>
        /// <param name="isLed">By that. Not while it flies, also when it has not got off it yet.</param>
        /// <param name="isCarried">The platform that it stood on before takes it along in this tick.</param>
        private void TakeAlong(Collider on, bool isLed, bool isCarried, in MovementInput input, float deltaTime)
        {
            bool wasSettled = isSettled && isCarried;
            putAway = input.IsGroundPut ? Platform : null;

            if (!isLed)
            {
                // Also one that was put elsewhere: that takes nobody along.
                given = input.KeepsGiven && !input.Frozen && !(wasSettled && !IsRising && given == ground) ? given : isCarried ? input.GroundVelocity : Vector3.zero;
                ground = isCarried ? input.GroundVelocity : Vector3.zero;
                isSettled = false;
                return;
            }

            bool isStill = !isCarried && input.IsOnStillGround && ReferenceEquals(on, Support);
            bool isPut = putAway is not null && ReferenceEquals(MovingPlatform.Find(on), putAway);
            Vector3 target = isCarried ? input.GroundVelocity : isStill ? Vector3.zero : GetVelocityOfGround(on, deltaTime);
            Vector3 rise = motor.Up * Vector3.Dot(target, motor.Up);
            Vector3 level = target - rise;
            ground = isCarried ? target : rise;

            // The ground has taken up the fall. What has only made that slower does not throw it up from there.
            float jump = Vector3.Dot(own, motor.Up);

            if (jump > 0f)
            {
                AddOwn(motor.Up * (Mathf.Clamp(jump + Vector3.Dot(given - rise, motor.Up), 0f, jump) - jump));
            }

            riseOfOther = isCarried && input.KeepsGiven && !input.Frozen && !ReferenceEquals(MovingPlatform.GetFrame(on), Platform is { } mine ? mine.Frame : MovingPlatform.GetFrame(Support)) ? Vector3.Dot(GetVelocityOfGround(on, deltaTime, motor.WayOfCarry), motor.Up) : 0f;

            if (input.Frozen || !input.KeepsGiven || wasSettled)
            {
                given = ground;
                isSettled = isCarried;
            }
            else
            {
                float grip = isPut ? 0f : locomotion.GroundDeceleration * deltaTime;
                Vector3 now = input.IsPutThere ? Vector3.zero : Vector3.MoveTowards(Vector3.ProjectOnPlane(given, motor.Up), level, grip);
                isSettled = now == level;
                given = isSettled ? target : now + rise;
            }
        }

        internal Vector3 GetVelocityOfGround(Collider on, float deltaTime, Vector3 aside = default)
        {
            MovingPlatform platform = MovingPlatform.Find(on);
            return platform == null || ReferenceEquals(platform, putAway) ? Vector3.zero : platform.GetVelocity(motor.LowerCenter + aside, deltaTime);
        }

        /// <summary>
        /// What the walls of this move leave of both parts. Of what the ground has given it, each one takes what leads into it, but on the
        /// ground not what the character does itself against that. What it does itself is then stopped as on ground that goes as fast as
        /// what is left. What comes by moves it but gives it no speed.
        /// </summary>
        /// <param name="velocity">What it did itself before the move.</param>
        private void StopAtContacts(Vector3 velocity, in MovementRequest request, bool hasPhase, Vector3 slowdown, in MovementResult result, float deltaTime)
        {
            ReadOnlySpan<MovementContact> contacts = motor.Contacts;
            Vector3 resolved = result.ResolvedVelocity;
            Vector3 slideInMove = Slide;

            if (Support is not null || motor.TouchedGround is not null)
            {
                StopRise(Vector3.Dot(resolved, motor.Up));
            }

            Vector3 slideBefore = Slide;
            Vector3 side = result.ResolvedSideVelocity;
            Vector3 full = slowdown == Vector3.zero ? resolved : result.ResolvedFullVelocity;
            ownInMove = velocity;
            givenInMove = given;
            stopCount = 0;

            if (contacts.Length == 0 || (given == Vector3.zero && ground == Vector3.zero))
            {
                own = resolved - slideBefore;

                if (hasPhase)
                {
                    (sideVelocity, fullVelocity) = (side - slideBefore, full - slideBefore);
                }

                return;
            }

            Component frame = GetFrameOfGround();
            bool isAsSeen = true;

            foreach (MovementContact contact in contacts)
            {
                if (IsInTheWay(contact) && AddStop(contact.Normal, GetVelocityOfWall(contact, frame, deltaTime)))
                {
                    // The motor sees what does not go along with the platform as if it did. And it stops the slide as well there.
                    Vector3 stop = stops[stopCount - 1];
                    isAsSeen &= Mathf.Abs(speedsOfStops[stopCount - 1] - Vector3.Dot(ground, stop)) <= SpeedTolerance && Vector3.Dot(slideBefore, stop) >= -SpeedTolerance;
                }
            }

            StopGiven();
            Vector3 slide = Slide;
            own = GetOwn(resolved, velocity, stopCount);

            if (hasPhase)
            {
                // What it would not go into at the full speed of the phase stops no part of it, also where the ground presses it against that.
                Vector3 whole = slowdown == Vector3.zero ? own : GetOwn(full, velocity + slowdown, stopCount);
                int hit = 0;

                for (int i = 0; i < stopCount; i++)
                {
                    if (Vector3.Dot(whole, stops[i]) <= least[i] + SpeedTolerance)
                    {
                        (stops[hit], stops[i]) = (stops[i], stops[hit]);
                        (least[hit], least[i]) = (least[i], least[hit]);
                        (speedsOfStops[hit], speedsOfStops[i]) = (speedsOfStops[i], speedsOfStops[hit]);
                        hit++;
                    }
                }

                (sideVelocity, fullVelocity) = (GetOwn(side, request.SideVelocity - slideInMove, hit), whole);
            }

            Vector3 GetOwn(Vector3 moved, Vector3 before, int count)
            {
                Vector3 up = motor.Up * Vector3.Dot(moved - slide, motor.Up);
                Vector3 seen = !isAsSeen ? (Support is not null ? Vector3.ProjectOnPlane(before, motor.Up) + up : LeaveSteering(before, givenInMove)) : moved - slide;
                return StopOwn(seen, count);
            }
        }

        /// <summary>
        /// Ground that it has come down on, or that has come up to it, has stopped what an earlier one has given it up or down as well,
        /// and not only what it does itself.
        /// </summary>
        /// <param name="left">How fast it still goes up over that ground, both parts together.</param>
        private void StopRise(float left)
        {
            float rise = Vector3.Dot(given - ground, motor.Up);

            if (rise != 0f)
            {
                given += motor.Up * ((rise < 0f ? Mathf.Clamp(left, rise, 0f) : Mathf.Clamp(left, 0f, rise)) - rise);
                givenInMove = given;
            }
        }

        /// <summary>As fast as it can go up below what it touches there, whatever takes it up.</summary>
        private Vector3 LimitRise(Vector3 velocity, float deltaTime)
        {
            ReadOnlySpan<MovementContact> contacts = motor.Contacts;
            float before = Vector3.Dot(velocity, motor.Up);

            if (contacts.Length == 0 || before <= SpeedTolerance)
            {
                return velocity;
            }

            Vector3 level = velocity - motor.Up * before;
            float rise = before;

            foreach (MovementContact contact in contacts)
            {
                float down = -Vector3.Dot(contact.Normal, motor.Up);

                if (contact.Collider != null && down > MinLean)
                {
                    rise = Mathf.Clamp(Vector3.Dot(level - GetVelocityOf(contact, deltaTime), contact.Normal) / down, 0f, rise);
                }
            }

            return rise == before ? velocity : level + motor.Up * rise;
        }

        /// <summary>What it can stand on is only in the way of who does not heed the ground, and so does not stand.</summary>
        private bool IsInTheWay(in MovementContact contact)
        {
            return contact.Collider != null && (Support is null || !motor.IsWalkable(contact.Normal));
        }

        private Component GetFrameOfGround()
        {
            return ground == Vector3.zero || Support is null ? null : MovingPlatform.GetFrame(Support);
        }

        /// <summary>What goes along with the ground is at rest on it, also where that turns: as fast as the ground is where it stands.</summary>
        private Vector3 GetVelocityOfWall(in MovementContact contact, Component frame, float deltaTime)
        {
            return frame is not null && ReferenceEquals(MovingPlatform.GetFrame(contact.Collider), frame) ? ground : GetVelocityOf(contact, deltaTime);
        }

        /// <param name="velocity">How fast that goes, in the world.</param>
        /// <returns>False for what is no wall for who stands on the ground: that leads it up or down there.</returns>
        private bool AddStop(Vector3 normal, Vector3 velocity)
        {
            Vector3 along = Support is not null ? Vector3.ProjectOnPlane(normal, motor.Up) : normal;
            float size = along.magnitude;

            if (size < MinLean || stopCount == stops.Length)
            {
                return false;
            }

            Vector3 rise = Support is not null ? motor.Up * Vector3.Dot(ground, motor.Up) : Vector3.zero;
            stops[stopCount] = along / size;
            speedsOfStops[stopCount++] = Vector3.Dot(velocity - rise, normal) / size;
            return true;
        }

        /// <summary>For all that is in the way at once, so that it does not matter what comes first.</summary>
        private void StopGiven()
        {
            bool isLevel = Support is not null;

            if (keepsGiven)
            {
                // In the air, what it rises by itself leads it away from a steep face.
                float jump = Mathf.Max(0f, Vector3.Dot(ownInMove, motor.Up));

                for (int i = 0; i < stopCount; i++)
                {
                    least[i] = Mathf.Min(0f, speedsOfStops[i]) - (isLevel ? Mathf.Max(0f, Vector3.Dot(ownInMove, stops[i])) : jump * Mathf.Max(0f, Vector3.Dot(motor.Up, stops[i])));
                }

                Vector3 left = GetGiven(stops.AsSpan(0, stopCount), least.AsSpan(0, stopCount), isLevel);
                given = (left - givenInMove).magnitude > SpeedTolerance ? left : givenInMove;
            }

            for (int i = 0; i < stopCount; i++)
            {
                float rest = Vector3.Dot(given, stops[i]);
                least[i] = Mathf.Min(0f, speedsOfStops[i] - rest);

                // Where the other part goes into it all the same, as below a ceiling that leans, this one makes up for that.
                least[i] = isLevel || !keepsGiven ? least[i] : Mathf.Max(least[i], Mathf.Min(0f, speedsOfStops[i]) - rest);
            }
        }

        /// <summary>
        /// In the air, against the way of its train, a wall stops both together. What it did against that way is not more now that the way
        /// has gone: it speeds up from there.
        /// </summary>
        private Vector3 LeaveSteering(Vector3 velocity, Vector3 givenBefore)
        {
            Vector3 taken = given - givenBefore;
            float size = taken.magnitude;
            return Support is not null || size <= SpeedTolerance ? velocity : velocity - taken * (Mathf.Clamp(Vector3.Dot(velocity, taken) / size, 0f, size) / size);
        }

        private Vector3 StopOwn(Vector3 velocity, int count)
        {
            return GetNearest(velocity, stops.AsSpan(0, count), least.AsSpan(0, count));
        }

        internal static MovementSimulation PrepareAirContact(KinematicMotor motor)
        {
            var simulation = new MovementSimulation(motor, Vector3.zero)
            {
                keepsGiven = true,
                given = Vector3.left,
                givenInMove = Vector3.left,
                isSettled = true,
                ground = Vector3.left,
            };
            MovementResult result = default;
            result.Jumped = true;
            simulation.ChangeGround(Vector3.left, true, false, false, 0.02f, ref result);
            return simulation;
        }

        /// <summary>On the ground, what it does itself goes on into what it is pushed to: there it is told anew in each tick.</summary>
        internal bool CanBeStoppedByOthers => Support is null || (keepsGiven && (wasSliding || given != Vector3.zero));

        /// <summary>The same when all have moved, for the other characters that it touches and for the walls that they have brought it to.</summary>
        /// <param name="contacts">All that it touches. Who is only pushed has taken something as well.</param>
        /// <param name="stopsOfPhase">Where others leave a phase no speed at all.</param>
        internal void StopAtOthers(ReadOnlySpan<Vector3> normals, ReadOnlySpan<Vector3> velocities, ReadOnlySpan<MovementContact> contacts, ReadOnlySpan<Vector3> stopsOfPhase, float deltaTime)
        {
            int ofMove = stopCount;
            bool isStopped = false;
            bool isOwnStopped = false;

            for (int i = 0; i < normals.Length; i++)
            {
                isStopped |= AddStop(normals[i], velocities[i]) && IsStoppedByLast();
            }

            int before = stopCount;
            Component frame = GetFrameOfGround();

            foreach (MovementContact contact in contacts)
            {
                if (IsInTheWay(contact) && !MovementRunner.IsMover(contact.Collider.attachedRigidbody) && AddStop(contact.Normal, GetVelocityOfWall(contact, frame, deltaTime)))
                {
                    isOwnStopped |= Support is null && Vector3.Dot(own + given, stops[stopCount - 1]) < Mathf.Min(0f, speedsOfStops[stopCount - 1]) - SpeedTolerance;

                    if (IsLastAmong(ofMove))
                    {
                        stopCount--;
                    }
                    else
                    {
                        isStopped |= IsStoppedByLast();
                    }
                }
            }

            if (normals.Length == 0 && stopsOfPhase.Length == 0 && stopCount == before && !isOwnStopped)
            {
                return;
            }

            // One alone that takes nothing of what was given leaves no doubt.
            if (!isStopped && !isOwnStopped && (!wasSliding || (stopCount < 2 && stopsOfPhase.Length == 0)))
            {
                stopCount = ofMove;
                return;
            }

            Vector3 givenBefore = given;
            StopGiven();

            // What they have left it of both parts together does not tell how much of each.
            if (Support is null || wasSliding)
            {
                int most = stopCount + contacts.Length + stopsOfPhase.Length;
                Span<Vector3> all = stackalloc Vector3[most];
                Span<float> leastOfAll = stackalloc float[most];
                stops.AsSpan(0, stopCount).CopyTo(all);
                least.AsSpan(0, stopCount).CopyTo(leastOfAll);
                int pushedEnd = stopCount;

                foreach (MovementContact contact in contacts)
                {
                    Vector3 normal = Support is null ? contact.Normal : Vector3.ProjectOnPlane(contact.Normal, motor.Up).normalized;

                    if (IsInTheWay(contact) && MovementRunner.IsMover(contact.Collider.attachedRigidbody) && normal != Vector3.zero && !IsAmong(contact.Normal, normals))
                    {
                        all[pushedEnd++] = normal;
                    }
                }

                int count = pushedEnd;
                own = Stop(ownBeforeOthers, own, all, leastOfAll);

                if (isPhaseDriving)
                {
                    foreach (Vector3 stop in stopsOfPhase)
                    {
                        all[count] = stop;
                        leastOfAll[count++] = 0f;
                    }

                    sideVelocity = Stop(sideBeforeOthers, sideVelocity, all, leastOfAll);
                    fullVelocity = Stop(fullBeforeOthers, fullVelocity, all, leastOfAll);
                }

                Vector3 Stop(Vector3 velocity, Vector3 now, ReadOnlySpan<Vector3> all, Span<float> leastOfAll)
                {
                    // Into those that are only pushed it goes on as they have let it.
                    for (int i = stopCount; i < pushedEnd; i++)
                    {
                        leastOfAll[i] = Mathf.Min(0f, Vector3.Dot(now, all[i]));
                    }

                    // How others have turned it stays, unless they stop what it has from the ground as well.
                    return GetNearest(isStopped || wasSliding ? LeaveSteering(velocity, givenBefore) : now, all[..count], leastOfAll[..count]);
                }
            }

            bool IsStoppedByLast()
            {
                Vector3 stop = stops[stopCount - 1];
                float credit = Support is not null ? Mathf.Max(0f, Vector3.Dot(ownInMove, stop)) : 0f;
                return Vector3.Dot(given, stop) < Mathf.Min(0f, speedsOfStops[stopCount - 1]) - credit - SpeedTolerance;
            }

            bool IsLastAmong(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    if (Vector3.Dot(stops[i], stops[stopCount - 1]) > SameNormal && Mathf.Abs(speedsOfStops[i] - speedsOfStops[stopCount - 1]) <= SpeedTolerance)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// A face that leans only takes from it: where else it would lead that, the ground has never gone.
        /// </summary>
        private Vector3 GetGiven(ReadOnlySpan<Vector3> normals, ReadOnlySpan<float> least, bool isLevel)
        {
            Vector3 left = GetNearest(givenInMove, normals, least);

            if (isLevel)
            {
                return left;
            }

            Span<Vector3> asides = stackalloc Vector3[normals.Length];
            Span<float> leastAside = stackalloc float[normals.Length];
            int count = 0;

            foreach (Vector3 normal in normals)
            {
                Vector3 aside = Vector3.ProjectOnPlane(normal, motor.Up);

                // Which way a level ceiling leans is only rounding.
                if (aside.magnitude >= MinLean)
                {
                    asides[count] = aside.normalized;
                    leastAside[count] = Mathf.Min(0f, Vector3.Dot(left, asides[count]));
                    count++;
                }
            }

            Vector3 level = GetNearest(Vector3.ProjectOnPlane(givenInMove, motor.Up), asides[..count], leastAside[..count]);
            float rise = Vector3.Dot(givenInMove, motor.Up);

            for (int i = 0; i < normals.Length; i++)
            {
                float down = -Vector3.Dot(normals[i], motor.Up);

                if (rise > 0f && down > MinLean)
                {
                    rise = Mathf.Clamp((Vector3.Dot(level, normals[i]) - least[i]) / down, 0f, rise);
                }
            }

            return level + motor.Up * rise;
        }

        /// <summary>Who goes along with what turns gets the speed that leads on from where that has brought it, not the one on the way there.</summary>
        internal void GoAlong(Vector3 velocity, float deltaTime)
        {
            if (isSettled)
            {
                // Up and down as that does, also where a wall has stopped what leads aside.
                given = given == ground ? velocity : given + motor.Up * Vector3.Dot(velocity - given, motor.Up);
                ground = velocity;
            }

            // Below a ceiling it has taken it no farther up than that. How it goes over the ground does not change by that.
            Vector3 left = LimitRise(given, deltaTime);
            ground += left - given;
            given = left;
        }

        /// <summary>At the end of a tick on ground that has not moved, now as before.</summary>
        internal void StayOnStillGround(ref MovementResult result)
        {
            ground = Vector3.zero;
            isSettled = given == Vector3.zero;
            result.ResolvedVelocity = SelfVelocity;
        }

        private void AddOwn(Vector3 velocity)
        {
            own += velocity;

            if (isPhaseDriving)
            {
                sideVelocity += velocity;
                fullVelocity += velocity;
            }
        }

        /// <summary>At the end of a tick, when it stands somewhere else than it did, or nowhere any more.</summary>
        /// <param name="carrier">How fast the platform goes at the end that has carried it, or null.</param>
        /// <param name="isKept">It does not lose what the ground has given it.</param>
        /// <param name="hasLanded">It was in the air until now, or its ground was gone.</param>
        /// <param name="isPutThere">It comes to rest there.</param>
        internal void ChangeGround(Vector3? carrier, bool isKept, bool hasLanded, bool isPutThere, float deltaTime, ref MovementResult result)
        {
            Vector3 up = motor.Up;

            if (Support is null)
            {
                Vector3 velocity = SelfVelocity;
                given = isKept ? (carrier.HasValue && isSettled && given == ground ? carrier.Value : given) : Vector3.zero;
                given = result.Jumped ? motor.RemoveDownward(given) : given;
                given += up * (isKept && riseOfOther > SpeedTolerance ? Mathf.Max(0f, riseOfOther - Vector3.Dot(given, up)) : 0f);

                if (hasLanded && isKept && GroundBetween is not null && Vector3.Dot(GetVelocityOfGround(GroundBetween, deltaTime) - given, up) > SpeedTolerance)
                {
                    // It has touched something and is gone again: that had no time to do more than to lift it.
                    Vector3 rise = up * Mathf.Max(0f, Vector3.Dot(GetVelocityOfGround(GroundBetween, deltaTime), up));
                    float before = Vector3.Dot(velocity, up);
                    given += rise - up * Vector3.Dot(given, up);
                    AddOwn(up * (before - Vector3.Dot(own, up)));
                }

                given = LimitRise(given, deltaTime);
                ground = Vector3.zero;
                isSettled = false;
            }
            else
            {
                Vector3 now = LimitRise(GetVelocityOfGround(Support, deltaTime), deltaTime);
                Vector3 rise = up * Vector3.Dot(now, up);
                Vector3 risen = up * Vector3.Dot(given, up);

                if (hasLanded && (rise != Vector3.zero || risen != Vector3.zero))
                {
                    // It has stopped the fall, but it may also have caught up with who still rises.
                    float before = Vector3.Dot(own + given, up);
                    AddOwn(up * ((before > SpeedTolerance ? Mathf.Max(0f, before - Vector3.Dot(now, up)) : 0f) - Vector3.Dot(own, up)));
                }

                given = isKept && !isPutThere ? given - risen + rise : now;
                isSettled = Vector3.ProjectOnPlane(given - now, up).magnitude <= SpeedTolerance;
                given = isSettled ? now : given;
                ground = now;
            }

            result.ResolvedVelocity = SelfVelocity;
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

        /// <summary>At the end of a tick that did not begin on the ground. Tells whether it has come down, and how fast it was then.</summary>
        /// <param name="ground">How fast that moves.</param>
        /// <param name="carrier">How fast it has been carried in this tick, when it was rising so slowly that the ground still did that.</param>
        internal void EndFall(Vector3 ground, Vector3 carrier, float deltaTime, ref MovementResult result)
        {
            // It may have jumped off again at once, or gone over the edge.
            result.Landed = IsGrounded || GroundBetween is not null;

            if (!result.Landed)
            {
                return;
            }

            float rise = Vector3.Dot(ground, motor.Up);
            float speed = fallSpeed + rise - Vector3.Dot(carrier, motor.Up);

            // A tick moves at one speed, which is right in the middle of it. They met after this share. Not known when it has jumped since.
            float share = result.Jumped || speed <= SpeedTolerance ? 0.5f : Mathf.Clamp01((rise - Vector3.Dot(result.ActualDisplacement, motor.Up) / deltaTime) / speed);
            result.LandingSpeed = Mathf.Max(0f, speed + fallGain * (share - 0.5f));
        }

        /// <summary>
        /// The least change after which a velocity goes along each of the normals at least so fast. Between those that close in on each
        /// other there may be none, or only one that shoots out of the gap. Then none of them pushes, and it only leads into nothing.
        /// </summary>
        internal static Vector3 GetNearest(Vector3 velocity, ReadOnlySpan<Vector3> normals, ReadOnlySpan<float> least)
        {
            Span<Vector3> sorted = stackalloc Vector3[normals.Length];
            Span<float> leastSorted = stackalloc float[normals.Length];

            for (int i = 0; i < normals.Length; i++)
            {
                int k = i;

                for (; k > 0 && IsBefore(normals[i], least[i], sorted[k - 1], leastSorted[k - 1]); k--)
                {
                    (sorted[k], leastSorted[k]) = (sorted[k - 1], leastSorted[k - 1]);
                }

                (sorted[k], leastSorted[k]) = (normals[i], least[i]);
            }

            return GetNearestInOrder(velocity, sorted, leastSorted);
        }

        private static Vector3 GetNearestInOrder(Vector3 velocity, ReadOnlySpan<Vector3> normals, ReadOnlySpan<float> least)
        {
            float push = 0f;

            foreach (float speed in least)
            {
                push = Mathf.Max(push, speed);
            }

            if (TryGetNearest(velocity, normals, least, SpeedTolerance, out Vector3 nearest) && (push == 0f || nearest.magnitude <= velocity.magnitude + push))
            {
                return nearest;
            }

            Span<float> leastWithoutPush = stackalloc float[least.Length];

            for (int i = 0; i < least.Length; i++)
            {
                leastWithoutPush[i] = Mathf.Min(0f, least[i]);
            }

            // To stand still is always possible then, and the nearest one is never faster than it was. Rounding may hide it between two
            // that are nearly parallel.
            for (float tolerance = SpeedTolerance; tolerance < 1f; tolerance *= 4f)
            {
                if (TryGetNearest(velocity, normals, leastWithoutPush, tolerance, out nearest))
                {
                    return nearest;
                }
            }

            return Vector3.zero;
        }

        private static bool IsAmong(Vector3 normal, ReadOnlySpan<Vector3> normals)
        {
            foreach (Vector3 other in normals)
            {
                if (Vector3.Dot(normal, other) > SameNormal)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsBefore(Vector3 a, float leastOfA, Vector3 b, float leastOfB)
        {
            return a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z != b.z ? a.z < b.z : leastOfA < leastOfB;
        }

        internal static bool TryGetNearest(Vector3 velocity, ReadOnlySpan<Vector3> normals, ReadOnlySpan<float> least, float tolerance, out Vector3 nearest)
        {
            int count = normals.Length;
            Vector3 best = nearest = velocity;
            bool isFound = false;

            if (IsHeeded(velocity, normals, least, tolerance))
            {
                return true;
            }

            // The nearest one lies on one of them, where two of them meet, or where three do.
            for (int i = 0; i < count; i++)
            {
                Try(velocity + normals[i] * (least[i] - Vector3.Dot(velocity, normals[i])), normals, least);

                for (int k = i + 1; k < count; k++)
                {
                    Vector3 along = Vector3.Cross(normals[i], normals[k]);
                    float size = along.sqrMagnitude;

                    if (size < MinCrease)
                    {
                        continue;
                    }

                    Vector3 onBoth = (least[i] * Vector3.Cross(normals[k], along) + least[k] * Vector3.Cross(along, normals[i])) / size;
                    Try(onBoth + along * (Vector3.Dot(velocity, along) / size), normals, least);

                    for (int m = k + 1; m < count; m++)
                    {
                        float slant = Vector3.Dot(along, normals[m]);

                        if (slant * slant > MinCrease)
                        {
                            Try(onBoth + along * ((least[m] - Vector3.Dot(onBoth, normals[m])) / slant), normals, least);
                        }
                    }
                }
            }

            nearest = best;
            return isFound;

            void Try(Vector3 other, ReadOnlySpan<Vector3> normals, ReadOnlySpan<float> least)
            {
                if ((!isFound || (other - velocity).sqrMagnitude < (best - velocity).sqrMagnitude) && IsHeeded(other, normals, least, tolerance))
                {
                    best = other;
                    isFound = true;
                }
            }
        }

        private static bool IsHeeded(Vector3 velocity, ReadOnlySpan<Vector3> normals, ReadOnlySpan<float> least, float tolerance)
        {
            for (int i = 0; i < normals.Length; i++)
            {
                if (!(least[i] - Vector3.Dot(velocity, normals[i]) <= tolerance))
                {
                    return false;
                }
            }

            return true;
        }

        internal Vector3 GetVelocityOf(in MovementContact contact, float deltaTime)
        {
            Vector3 point = contact.HasPoint ? contact.Point : motor.Position;
            Rigidbody body = contact.Collider.attachedRigidbody;

            if (body == null)
            {
                return Vector3.zero;
            }

            if (MovingPlatform.TryFind(body, out MovingPlatform platform))
            {
                return platform.GetVelocity(point, deltaTime);
            }

            Vector3 velocity;

            if (MovementRunner.IsMover(body) && body.TryGetComponent(out CharacterMover other))
            {
                // As it has gone, whatever carried it. All of them have in this tick.
                velocity = other.Contact.WayInWorld / deltaTime;

                if (other.IsDriven)
                {
                    return velocity;
                }
            }
            else
            {
                velocity = body.isKinematic ? Vector3.zero : body.GetPointVelocity(point);
            }

            // These are like walls and do not push. But a crate on a train goes along with that, so then it is not in the way of who does so too.
            return contact.Normal * Mathf.Min(0f, Vector3.Dot(velocity, contact.Normal));
        }

        /// <summary>After the character was moved aside by another one. What it still walks then is what that one has left of it.</summary>
        internal void EndContact(Vector3 selfVelocity, Collider support, Vector3 normal, ref MovementResult result)
        {
            own = LeaveOwn(own, selfVelocity);
            result.ResolvedVelocity = SelfVelocity;
            Support = result.Support = support;
            wayToSupport = motor.WayToGround;
            supportNormal = result.SupportNormal = support is null ? motor.Up : normal;
        }

        /// <summary>
        /// Others have left it this much. What that takes from the way that it slides, <see cref="StopAtOthers"/> tells: it must not begin to
        /// walk by itself for that.
        /// </summary>
        private Vector3 LeaveOwn(Vector3 before, Vector3 left)
        {
            Vector3 change = left - slideAmongOthers - before;
            float size = change.magnitude;
            return !wasSliding || size <= SpeedTolerance ? left - slideAmongOthers : before + change * (Mathf.Clamp(-Vector3.Dot(before, change) / size, 0f, size) / size);
        }

        /// <summary>The same for the parts of a phase that drove in this tick.</summary>
        internal void EndContactOfPhase(Vector3 side, Vector3 full, float blockedSpeed, ref MovementResult result)
        {
            sideVelocity = LeaveOwn(sideVelocity, side);
            fullVelocity = LeaveOwn(fullVelocity, full);
            result.IntentBlocked |= blockedSpeed > SpeedTolerance;
        }

        private Vector3 ApplyLocomotion(Vector3 velocity, in MovementInput input, bool grounded, Vector3 surfaceNormal, float deltaTime)
        {
            Vector3 planar = Vector3.ProjectOnPlane(velocity, motor.Up);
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
