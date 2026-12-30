using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Moves a capsule through a physics scene. Only knows world-space vectors: no phases, and of platforms only what moves as one.
    /// </summary>
    internal sealed partial class KinematicMotor
    {
        /// <summary>Gap the motor aims for. Grazing a surface can shrink it to nothing, within rounding error.</summary>
        internal const float Skin = 0.005f;

        /// <summary>
        /// Surfaces closer than this count as touching. At the exact point of contact a cast already skips the surface
        /// while ComputePenetration does not report it yet, so without a margin the capsule could pass through.
        /// </summary>
        private const float ContactMargin = 5e-4f;

        /// <summary>What is left of the skin where two surfaces are too close for all of it.</summary>
        private const float NarrowSkin = 1e-3f;

        /// <summary>A probe so short that only a surface that is in the skin already counts.</summary>
        private const float InSkinOnly = 10f * MinMove;

        /// <summary>
        /// How much farther than its move a bare capsule on the ground is cast. The flatter it approaches a surface, the longer
        /// its way across the skin. Less, and a slow move along a bank wears the skin away unnoticed, until the character is
        /// pushed back out of it and off the ground. In the air the skin may wear away: that lets it fall through a narrow gap.
        /// </summary>
        private const float GrazingReach = 10f * Skin;

        /// <summary>Upward speed that counts as rising. Less may be rounding error.</summary>
        internal const float SpeedTolerance = 1e-3f;

        private const float GroundTolerance = 0.01f;

        /// <summary>Two surfaces are at the same height up to this. More than the queries are out by.</summary>
        private const float SameHeight = 1e-4f;
        private const float LedgeProbe = 0.01f;

        /// <summary>How far beside a contact to look at the face itself, and how close its normal must be: within 15 degrees.</summary>
        private const float FaceProbe = 1e-3f;
        private const float MinFaceAgreement = 0.966f;

        /// <summary>Every tread is deeper than this. What sticks out less from a wall is a molding, not a step.</summary>
        private const float MinTreadDepth = 0.1f;
        private const float MinMove = 1e-7f;

        /// <summary>A wall may lean by up to 30 degrees, either way. Beyond that, it is a ceiling or a bank.</summary>
        private const float MaxWallLean = 0.5f;

        private const float PlaneTolerance = 1e-5f;
        private const float MinStepProgress = 1e-4f;

        /// <summary>How far ground ahead may be off the plane of the present ground and still count as the same slope.</summary>
        private const float EvenTolerance = 2e-3f;

        /// <summary>A face built exactly as steep as the limit may come out a little steeper by rounding: it stays walkable.</summary>
        private const float SlopeAngleTolerance = 0.01f;

        /// <summary>
        /// How far the look ahead past a steep bank leads at least, how closely it samples the floor there, and how closely the
        /// height at which the capsule rests on that floor. A tread must not slip through between two samples of the floor.
        /// </summary>
        private const float MinLookAhead = 0.65f;
        private const float FloorStride = MinTreadDepth;
        private const float RestStride = 0.04f;
        private const float MaxTurn = 135f * Mathf.Deg2Rad;

        /// <summary>How close a bank must be, apart from the move itself, before the look ahead pays attention to it.</summary>
        private const float BankReach = 0.15f;

        /// <summary>How far the rays go that look for banks, in radii.</summary>
        private const float BankRayLength = 3.5f;

        private const float ObstructionTolerance = 0.01f;

        /// <summary>Slope, as a sine, from which on a trough leads down. Less may be rounding error.</summary>
        private const float MinDescent = 1e-3f;
        /// <summary>How far a head may get in one piece of a lean before it is looked at more closely.</summary>
        private const float LeanStep = 0.01f;
        private const float MinLean = 1e-4f;
        private const int MaxLeanSteps = 64;

        /// <summary>How far the upper end of the spine may be off the tilt that a piece of a lean is looked at with.</summary>
        private const float MaxLeanSpread = 2.5e-4f;

        /// <summary>How far a straight piece of a climb over an edge may lie below the curve, and how often a piece is halved at most.</summary>
        private const float MaxClimbSag = 2.5e-4f;
        private const int MaxClimbSplits = 5;
        private const int MaxSlideIterations = 6;

        /// <summary>One more for the wall on the platform.</summary>
        internal const int MaxPlanes = MaxSlideIterations + 1;

        private const int MaxStepAttempts = 3;

        /// <summary>How deep inside a wall an edge may lie and still count as flush with it. Only for rounding errors.</summary>
        private const float EdgeTolerance = 1e-4f;
        private const int MaxDepenetrationIterations = 4;
        private const int MaxAdvanceIterations = 8;

        private PhysicsScene physicsScene;
        private readonly float stepHeight;
        private readonly float minWalkableDot;
        private readonly float maxSlopeTangent;
        private readonly int collisionMask;
        private Quaternion rotation;
        private Vector3 capOffset;

        /// <summary>The real <see cref="Up"/> while the character leans, see <see cref="LeanOver"/>.</summary>
        private Vector3 upright;
        private readonly Vector3[] planes = new Vector3[MaxPlanes];
        private readonly Vector3[] snapPlanes = new Vector3[MaxSlideIterations];
        private readonly Bank[] banks = new Bank[8];
        private readonly FloorPoint[] route = new FloorPoint[16];
        private readonly FloorEdge[] edges = new FloorEdge[16];

        /// <summary>For so many things around a single character there is room before they are there.</summary>
        private const int MaxFoundAhead = 4096;

        // One character after the other uses these, so in a throng they do not have to grow for each of them.
        private static Collider[] overlaps = new Collider[MaxFoundAhead];
        private static Contact[] metAtOnce = new Contact[MaxFoundAhead];
        private static RaycastHit[] hits = new RaycastHit[MaxFoundAhead];
        private static RaycastHit[] rayHits = new RaycastHit[MaxFoundAhead];

        private int planeCount;
        private int bankCount;
        private int routeCount;
        private int edgeCount;

        // Of the floor that is looked at.
        private FloorEnd end;

        /// <summary>What <see cref="MovementRequest.IgnoresGround"/> of the last move says. It holds for <see cref="Shift"/> as well.</summary>
        internal bool KeepsGround { get; private set; } = true;

        // Valid during Move only.
        private Vector3 trackedIntent;
        private Vector3 resolvedVelocity;
        private Vector3 sideVelocity;
        private Vector3 fullVelocity;
        private bool intentBlocked;
        private bool stopsOnContact;
        private bool needsOwnWay;
        private bool grounded;

        /// <summary>The platform has gone down with it already, and the carry is yet to follow.</summary>
        private bool hasGroundLeft;
        private Vector3 groundNormal;

        // From the foot to what it stands on. The round bottom hangs a little below an edge, the skin keeps it a little above a floor.
        private float groundOffset;

        // What is below one place, for as long as the world around cannot have changed: within one tick.
        private bool isGroundKnown;
        private bool knownSupport;
        private bool isKnownGroundMet;
        private Vector3 knownPlace;
        private Contact knownGround;
        private Vector3 knownNormal;
        private bool isCarryKnown;
        private bool knownCarryClear;

        /// <summary>The last collider that was found to count. Most queries meet the same one as the query before.</summary>
        private Collider lastCounted;

        /// <summary>What rounding has left out of the carry so far. Far from the origin it adds up to a visible drift.</summary>
        private Vector3 carryRest;

        /// <summary>How far the platform takes the character in this tick without its walk. Less than it goes itself where something is in the way.</summary>
        internal Vector3 WayOfCarry { get; private set; }

        /// <summary>How far below it the ground is that it has found last. Less than zero when that is within its skin already, as at the edge of a step.</summary>
        internal float WayToGround { get; private set; }

        /// <summary>
        /// What it stands on. That stays its ground for as long as it bears the character, whatever else there is at the same height: two
        /// that go past each other would pull it to and fro otherwise.
        /// </summary>
        internal Collider StandsOn { get; set; }

        /// <summary>And what it stood on when the tick began.</summary>
        private Collider stoodOn;

        /// <summary>
        /// Before it is looked for what bears the character, at the start of a tick or between two. Nothing of what it stood on before that
        /// counts any more: a state that is put back does not know it.
        /// </summary>
        internal void BeginOn(Collider support)
        {
            StandsOn = stoodOn = support;
            isBearerKnown = false;
        }

        /// <summary>
        /// Whose ground that is which it has found last. Only the speed of the ground and what is told of it come from this one. The way
        /// over it goes by what the queries have met: at a crest another one there may have another slope.
        /// </summary>
        private Collider bearer;

        /// <summary>What it stood on when that was found. Null while it has not been looked for here.</summary>
        private Collider bearerFor;
        private bool isBearerKnown;
        private Collider carrier;

        /// <summary>What has the same frame as the carrier moves along with the character. Null when the carrier has no rigidbody.</summary>
        private Component carrierFrame;
        private CarrierFilter carrierFilter;

        /// <summary>
        /// How far the character has got into steps on the platform, as the platform stands at the end. During the carry they do
        /// not hold it. It is lifted onto them once the carry is done.
        /// </summary>
        private Vector3 intoStep;

        /// <summary>How far the character has to be lifted to get over what it is in.</summary>
        private float stepRaise;

        /// <summary>The wall on the platform that the walk was last found to lead into.</summary>
        private Contact mountedWall;

        /// <summary>Steps on the platform hold the character during the carry: they could not be climbed at once.</summary>
        private bool stepsHold;
        private Vector3 snapped;
        private Vector3 settled;
        private Vector3 recovered;
        private Collider touchedGround;

        public float Radius { get; }
        public float Height { get; private set; }
        public Vector3 Up { get; private set; }

        /// <summary>Capsule center. Setting it teleports: nothing in between is checked.</summary>
        public Vector3 Position { get; set; }

        /// <summary>Center of the round bottom. It keeps its distance to the ground when that tilts.</summary>
        internal Vector3 LowerCenter => Position - capOffset;

        /// <summary>What has held the character up at any time of its last move, or null. It may have gone over the edge of it since.</summary>
        internal Collider TouchedGround { get; private set; }

        /// <summary>
        /// The character's own collider, if it has one. The motor passes through it, through every collider on the same
        /// rigidbody, and through pairs set with Physics.IgnoreCollision.
        /// </summary>
        public Collider OwnCollider { get; set; }

        /// <summary>Whether characters are not in the way, because all of them get out of each other's way after they have moved.</summary>
        internal bool LeavesMoversAside { get; set; }

        /// <summary>Which colliders of the platform that carries the character the queries leave out.</summary>
        private enum CarrierFilter
        {
            None,

            /// <summary>All of them: nothing on it comes closer while it takes the character along.</summary>
            Whole,

            /// <summary>All but the one that carries. The others stand at the end of their way already, and may be in the way here.</summary>
            Mounted,

            /// <summary>Everything else, and the collider that carries.</summary>
            AllButMounted,
        }

        /// <summary>The way up over a step: straight up, and next to a wall that leans over it along that from where it is met.</summary>
        private struct WayUp
        {
            public Vector3 Aside;
            public float From;
            public float Height;
        }

        private struct Contact
        {
            public Collider Collider;
            public Vector3 Normal;
            public float Distance;
            public Vector3 Point;
            public bool HasPoint;

            /// <summary>How far that is within the skin already, straight up. Only told of what is below.</summary>
            public float Within;
        }

        /// <summary>A face too steep to stand on. Gap is how far the skin of the capsule is away from it at the start of the look ahead.</summary>
        private struct Bank
        {
            public Vector3 Normal;
            public Vector3 Out;
            public float Level;
            public float Upward;
            public float Gap;

            /// <summary>Length of the way up to which it counts.</summary>
            public float End;

            public readonly float GetGap(in Vector3 place, float height)
            {
                return Gap + Dot(Normal, place) + Upward * height;
            }
        }

        private struct FloorPoint
        {
            public Vector3 Place;
            public float Length;
            public float Height;

            /// <summary>How much higher than that the capsule rests on a slope, as the round touches it beside its lowest point.</summary>
            public float Lift;

            /// <summary>Where the floor changes to this height at once, or negative infinity when it leads here evenly from the last point.</summary>
            public float Edge;

            public FloorEnd End;
        }

        private struct FloorEdge
        {
            public Vector3 Outward;

            /// <summary>How far out it lies.</summary>
            public float At;
            public float Height;
            public FloorEnd End;
        }

        /// <summary>Where a floor or an edge ends beside the way, or default where no end is known.</summary>
        private struct FloorEnd
        {
            public Vector3 Place;
            public Vector3 Out;
            public bool IsKnown;

            /// <summary>Square of how far the place lies beyond a known end, less than the radius of the round above it.</summary>
            public readonly float GetSqrBeyond(in Vector3 place, float radius)
            {
                float beyond = Mathf.Clamp(Dot(place, Out) - Dot(Place, Out), 0f, radius - Skin);
                return beyond * beyond;
            }
        }

        public KinematicMotor(PhysicsScene physicsScene, float radius, float height, Vector3 position, KinematicMotorSettings settings = null)
        {
            if (!physicsScene.IsValid())
            {
                throw new ArgumentException("PhysicsScene is not valid.", nameof(physicsScene));
            }

            if (radius <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(radius), "Radius must be positive.");
            }

            if (height < 2f * radius)
            {
                throw new ArgumentOutOfRangeException(nameof(height), "Height must be at least 2*radius.");
            }

            settings ??= new KinematicMotorSettings();

            if (settings.Up.normalized == Vector3.zero)
            {
                throw new ArgumentException("Up must not be zero.", nameof(settings));
            }

            this.physicsScene = physicsScene;
            Radius = radius;
            Height = height;
            Position = position;
            SetUp(settings.Up.normalized);
            stepHeight = settings.StepHeight;
            minWalkableDot = Mathf.Cos((settings.MaxSlopeAngle + SlopeAngleTolerance) * Mathf.Deg2Rad);
            maxSlopeTangent = Mathf.Sqrt(Mathf.Max(0f, 1f - minWalkableDot * minWalkableDot)) / Mathf.Max(minWalkableDot, 0.01f);
            collisionMask = settings.CollisionMask;
        }

        internal void Teleport(Vector3 position, Vector3 up)
        {
            Position = position;

            if (IsOtherUp(up))
            {
                SetUp(up.normalized);
            }
        }

        private void SetUp(Vector3 up)
        {
            Up = up;
            rotation = Spines.GetTurn(Vector3.up, up);
            capOffset = up * (Height * 0.5f - Radius);
        }

        public MovementResult Move(in MovementRequest request, float deltaTime)
        {
            ForgetPlace();
            return MoveInSameTick(request, deltaTime);
        }

        /// <summary>Right after <see cref="FindSupportAfterCarry"/>, without the world changing in between.</summary>
        internal MovementResult MoveInSameTick(in MovementRequest request, float deltaTime)
        {
            if (deltaTime <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be positive.");
            }

            Vector3 start = Position;

            trackedIntent = request.TrackedIntent.normalized;
            resolvedVelocity = request.SelfVelocity;
            sideVelocity = request.SideVelocity;
            fullVelocity = request.FullVelocity;
            intentBlocked = false;
            stopsOnContact = request.StopsOnContact;
            needsOwnWay = request.NeedsOwnWay;
            KeepsGround = !request.IgnoresGround;
            SetCarrier(request.Carrier);
            snapped = settled = recovered = Vector3.zero;
            touchedGround = null;
            intoStep = Vector3.zero;
            HasLostPlace = false;
            ForgetContacts();

            bool caught = FindComingBy(request, deltaTime, false) ? !TryMoveAmongPlatforms(request, deltaTime) : !TryMoveAlong(request, deltaTime);
            bool crushed = !Depenetrate(Vector3.zero) || caught;
            PlaceContacts();
            bool supported = FindGround(out Contact ground, out Vector3 supportNormal);
            StandsOn = bearer;

            if (KeepsGround && supported && !IsLeavingGround(resolvedVelocity, supportNormal))
            {
                resolvedVelocity = RemoveDownward(resolvedVelocity);
                sideVelocity = RemoveDownward(sideVelocity);
                fullVelocity = fullVelocity == Vector3.zero ? Vector3.zero : RemoveDownward(fullVelocity);
                touchedGround = bearer;
            }

            // Kept here, as others may still push the character aside in this tick.
            TouchedGround = touchedGround;

            // Not while rising: the simulation still needs the planes of this move then.
            bool rising = Vector3.Dot(resolvedVelocity, Up) > SpeedTolerance;

            return new MovementResult
            {
                ActualDisplacement = Position - start,
                ResolvedVelocity = resolvedVelocity,
                IntentBlocked = intentBlocked,
                Support = bearer,
                SupportNormal = supported ? supportNormal : Up,
                Wedged = !supported && !rising && !CanDescend(),
                Crushed = crushed,
                ResolvedSideVelocity = sideVelocity,
                ResolvedFullVelocity = fullVelocity,
                Snap = snapped,
                Settling = settled,
                Recovery = recovered,
            };
        }

        /// <summary>Moves the character with the platform that carries it, and by itself. False when something mounted there crushes it.</summary>
        private bool TryMoveAlong(in MovementRequest request, float deltaTime)
        {
            Vector3 start = Position;
            Vector3[] carry = request.CarryDisplacements;
            bool caught = false;

            if (carry == null || carry.Length == 0)
            {
                carryRest = Vector3.zero;

                if (!isRoomKnown)
                {
                    LookAround(request.SelfVelocity.magnitude * deltaTime);
                }

                Depenetrate(Vector3.ProjectOnPlane(request.SelfVelocity * deltaTime, Up));
                MoveSubstep(resolvedVelocity, Vector3.zero, deltaTime);
            }
            else if (TryRideAlong(carry, request.CarrierTurn, deltaTime, request.SelfVelocity.magnitude * deltaTime))
            {
                carryRest += Sum(carry) - (Position - start);
                Vector3 carried = Position;

                // As far as the head leans over by the end of the tick, it may be inside of what the walk gets past before that.
                carrierFilter = GetLean(request.CarrierTurn) > 0f ? CarrierFilter.Mounted : CarrierFilter.None;
                Depenetrate(Vector3.ProjectOnPlane(request.SelfVelocity * deltaTime, Up));
                carrierFilter = CarrierFilter.None;
                MoveSubstep(resolvedVelocity, Vector3.zero, deltaTime);
                KeepWayClear(carried, request.CarrierTurn);
            }
            else if (frameFilter == FrameFilter.None && FindComingBy(request, deltaTime, true))
            {
                // It cannot keep pace with what goes the same way.
                return TryMoveInTurn(request, deltaTime, 0f);
            }
            else
            {
                Vector3 whole = Sum(carry);
                carryRest = Vector3.zero;
                bool hasMounted = carrierFrame != null;
                carrierFilter = hasMounted ? CarrierFilter.Mounted : CarrierFilter.None;

                // A platform is already at its end pose, so it may overlap its rider until the carry is done.
                // Only the overlap that this tick's movement will not clear is pushed out here. Vertical self velocity
                // does not count: the ground cancels it.
                Depenetrate(whole + Vector3.ProjectOnPlane(request.SelfVelocity * deltaTime, Up));
                Vector3 from = Position;
                Vector3 carried = GetPlaceAtEnd(start, start + whole, request.CarrierTurn);
                int contactsBefore = contactCount;
                caught = !TryCarry(request, start, whole, hasMounted, deltaTime);
                bool climbs = intoStep.magnitude > MinMove;

                if (climbs && !TryClimbMountedStep())
                {
                    // Several steps at once, or one that cannot be climbed after all. Then the character gets past the world without
                    // them, and does this part of its walk when the platform has arrived.
                    Vector3 left = intoStep;
                    Position = from;
                    contactCount = contactsBefore;
                    resolvedVelocity = request.SelfVelocity;
                    sideVelocity = request.SideVelocity;
                    fullVelocity = request.FullVelocity;
                    intentBlocked = false;
                    snapped = settled = intoStep = Vector3.zero;
                    carrierFilter = CarrierFilter.Mounted;
                    stepsHold = true;
                    caught = !TryCarry(request, start, whole, true, deltaTime);
                    stepsHold = false;

                    if (!caught)
                    {
                        MoveSubstep(left / deltaTime, Vector3.zero, deltaTime);
                    }
                }

                // Only for the tilt: the straight way it stands for may cut across a step or a corner that the walk went around.
                // Nor after a climb, which that way would cut through the edge of.
                if (!caught && !climbs && hasMounted && GetLean(request.CarrierTurn) > 0f)
                {
                    KeepWayClear(carried, request.CarrierTurn);
                }
            }

            return !caught;
        }

        /// <summary>Moves the character with its platform while it walks. False when something mounted on the platform crushes it.</summary>
        private bool TryCarry(in MovementRequest request, Vector3 start, Vector3 whole, bool hasMounted, float deltaTime)
        {
            Vector3[] carry = request.CarryDisplacements;
            Vector3 carriedTo = start;
            Vector3 toComeBefore = request.CarrierTurn;
            Vector3 place = GetPlaceAtEnd(start, start + whole, toComeBefore);
            Vector3 front = place;
            bool isClear = true;

            for (int i = 0; i < carry.Length; i++)
            {
                Vector3 toCome = request.CarrierTurn * (carry.Length - i - 1) / carry.Length;
                Vector3? placeAtEnd = hasMounted ? place + GetRaiseInStep(toComeBefore) : null;
                Vector3 met = MoveSubstep(resolvedVelocity, carry[i], deltaTime / carry.Length, placeAtEnd, toComeBefore, toCome);
                carriedTo += carry[i];

                if (hasMounted)
                {
                    isClear &= TryKeepClearOfMounted(place, front, carriedTo, start + whole, toComeBefore, toCome, met, request.SelfVelocity);
                    place = GetPlaceAtEnd(carriedTo, start + whole, toCome);
                    front = place - intoStep;
                }

                toComeBefore = toCome;
            }

            carrierFilter = CarrierFilter.None;
            return isClear;
        }

        /// <summary>
        /// Where nothing is in the way of the carry, the character stays where it is on its platform. Then it is enough to move
        /// it along and to let it walk there, where the platform already is. Moves nothing when it returns false.
        /// </summary>
        /// <param name="way">About how far it goes by itself in this tick.</param>
        private bool TryRideAlong(Vector3[] carry, Vector3 turn, float deltaTime, float way)
        {
            Vector3 start = Position;

            if (!isCarryKnown)
            {
                knownCarryClear = IsWayClear(start, carry, Vector3.zero, Vector3.zero, 1f);
                isCarryKnown = true;
            }

            if (!knownCarryClear)
            {
                return false;
            }

            Position += Sum(carry) + carryRest;

            if (!isRoomKnown)
            {
                LookAround(way);
            }

            if (FindGround(out _, out groundNormal))
            {
                Vector3 selfMove = resolvedVelocity * deltaTime;

                if (!IsLeavingGround(resolvedVelocity, groundNormal))
                {
                    selfMove = FollowGround(selfMove);
                }

                Vector3 walk = selfMove;
                Vector3 leaning = selfMove;
                float share = 1f;
                float leaningShare = 1f;
                bool isOpen = false;

                // What walls on the platform leave of the walk when it has arrived, and as it leans until then.
                if (turn == Vector3.zero)
                {
                    selfMove = leaning = StopAtMounted(walk, Position, turn, turn, true, out share, out _);
                }
                else if (Vector3.Dot(turn, Up) == 0f)
                {
                    // Along a wall, the walk may lead up the ground more steeply, and is longer then.
                    isOpen = IsOpen(carry, selfMove.magnitude / Vector3.Dot(groundNormal, Up));
                    leaning = StopAtMounted(walk, Position, turn, Vector3.zero, true, out leaningShare, out _);

                    if (!isOpen)
                    {
                        selfMove = StopAtMounted(walk, Position, Vector3.zero, Vector3.zero, true, out share, out _);
                    }
                }

                Vector3 corner = walk * share;

                // Either way: both at once, as it really goes, and one after the other, as it is worked out from here on.
                // A wall that gets upright meanwhile turns the character aside somewhere between its two ways.
                if ((isOpen || selfMove.magnitude <= MinMove
                        || (IsClear(Position, corner, GrazingReach) && IsClear(Position + corner, selfMove - corner, GrazingReach) && IsWayClear(start, carry, selfMove, walk, share)))
                    && (isOpen || leaning == selfMove || IsWayClear(start, carry, leaning, walk, leaningShare))
                    && (leaning.magnitude <= MinMove || IsClearOfMounted(leaning, turn)))
                {
                    return true;
                }
            }

            Position = start;
            isRoomKnown = isRoomOpen = false;
            return false;
        }

        /// <summary>See <see cref="GetWayPush"/>. <paramref name="carried"/> is where the platform has taken the start of the tick.</summary>
        private void KeepWayClear(Vector3 carried, Vector3 turn)
        {
            if (carrierFrame == null || turn == Vector3.zero)
            {
                return;
            }

            carrierFilter = CarrierFilter.AllButMounted;
            float push = GetWayPush(carried, Position - carried, turn, out Vector3 normal);
            carrierFilter = CarrierFilter.None;

            if (push > PlaneTolerance)
            {
                TryLeaveMounted(normal, push, Vector3.zero, out _);
            }
        }

        /// <summary>Whether there is nothing but the platform as far as the carry and the walk may have led here.</summary>
        private bool IsOpen(Vector3[] carry, float distance)
        {
            foreach (Vector3 step in carry)
            {
                distance += step.magnitude;
            }

            carrierFilter = CarrierFilter.Whole;
            bool isOpen = IsFree(Position, distance + Skin);
            carrierFilter = CarrierFilter.None;
            return isOpen;
        }

        /// <summary>
        /// Whether the carry and the walk lead past the world together. For a <paramref name="share"/> of the time the character
        /// heads for where <paramref name="walk"/> would lead, and from there on for where it ends up with <paramref name="selfMove"/>.
        /// </summary>
        private bool IsWayClear(Vector3 place, Vector3[] carry, Vector3 selfMove, Vector3 walk, float share)
        {
            Vector3 corner = walk * share;
            Vector3 along = share < 1f ? (selfMove - corner) / (1f - share) : Vector3.zero;

            for (int i = 0; i < carry.Length; i++)
            {
                // Up to the corner, and what is left of this part of the carry behind it.
                float before = Mathf.Clamp01(share * carry.Length - i);
                Vector3 first = (carry[i] + walk / carry.Length) * before;
                Vector3 second = (carry[i] + along / carry.Length) * (1f - before);

                if (!IsClear(place, first) || !IsClear(place + first, second))
                {
                    return false;
                }

                place += first + second;
            }

            return true;
        }

        /// <summary>
        /// What walls on the platform leave of the walk. What stands behind them is not in the way. They stand at the end of the
        /// turn already, where the character has come from <paramref name="place"/>. The walk reaches the wall after that
        /// <paramref name="share"/> of it, and leads on along it from there. A step leaves the walk as it is, see <see cref="intoStep"/>.
        /// </summary>
        /// <param name="toComeBefore">How far the platform still has to turn when the walk begins.</param>
        /// <param name="turnToCome">The same when it ends.</param>
        private Vector3 StopAtMounted(Vector3 selfMove, Vector3 place, Vector3 toComeBefore, Vector3 turnToCome, bool onGround, out float share, out Vector3 normal)
        {
            float distance = selfMove.magnitude;
            normal = Vector3.zero;
            share = 1f;

            if (carrierFrame == null || distance <= MinMove)
            {
                return selfMove;
            }

            CarrierFilter filter = carrierFilter;
            carrierFilter = CarrierFilter.AllButMounted;

            if (!IsFree(place, distance + GetLean(toComeBefore) + Skin))
            {
                Quaternion turn = ToRotation(turnToCome);

                bool isMet = FindMountedWall(place, turn * selfMove / distance, distance, onGround ? GrazingReach : Skin, onGround, toComeBefore, turnToCome, out Contact step, out Contact met);
                bool isHeld = stepsHold && step.Collider != null;

                if (isMet || isHeld)
                {
                    met = mountedWall = isHeld ? step : met;
                    normal = Quaternion.Inverse(turn) * met.Normal;
                    share = met.Distance / distance;
                    Vector3 rest = selfMove * (1f - share);
                    rest = onGround ? FollowGround(Vector3.ProjectOnPlane(rest, FlattenObstruction(normal))) : Vector3.ProjectOnPlane(rest, normal);
                    selfMove = selfMove * share + rest;
                    normal = isHeld ? Vector3.zero : normal;
                }
            }

            carrierFilter = filter;
            return selfMove;
        }

        /// <summary>
        /// What is mounted on the platform and stops a walk there, also behind or beside a step that the walk leads up.
        /// <paramref name="step"/> is the first of those.
        /// </summary>
        private bool FindMountedWall(Vector3 place, Vector3 direction, float distance, float reach, bool onGround, Vector3 toComeBefore, Vector3 turnToCome, out Contact step, out Contact wall)
        {
            step = wall = default;
            Vector3 start = place;
            Contact riser = default;
            Vector3 riserAt = Vector3.zero;

            for (int i = 0; i <= MaxStepAttempts && FindContactWhileLeaning(place, direction, distance, toComeBefore, turnToCome, reach, out wall); i++)
            {
                Vector3 at = GetWayPoint(place, direction * distance, wall.Distance / distance, toComeBefore, turnToCome);
                bool isStep = onGround && IsStep(at + LeanOver(Vector3.Lerp(toComeBefore, turnToCome, wall.Distance / distance)), wall);
                StandUpright();

                if (!isStep)
                {
                    // Met at the height that the climb reaches only at the end. It may pass below while it is still lower.
                    return i != 1 || IsOnClimb(start, riserAt, riser, direction, distance, toComeBefore, turnToCome, ref wall);
                }

                step = i == 0 ? wall : step;
                riser = wall;
                riserAt = at;
                place += Up * GetRaiseOver(at, wall, direction * (distance - wall.Distance));
            }

            return false;
        }

        /// <summary>
        /// Whether what the walk meets up a step at the height of the end of the climb is in the way of the climb itself. That rises
        /// as the round bottom rolls up over the edge, so only from where the wall was met on: before, the way was free even higher
        /// up, and before the riser it was free at the height of the walk. The climb is followed in straight pieces, each lifted by how
        /// far it lies below the curve. False when it passes. What it meets from below keeps it from climbing on: there the step
        /// stops it.
        /// </summary>
        /// <param name="riserAt">Where it met the riser.</param>
        private bool IsOnClimb(Vector3 place, Vector3 riserAt, Contact riser, Vector3 direction, float distance, Vector3 toComeBefore, Vector3 turnToCome, ref Contact wall)
        {
            float rest = distance - riser.Distance;
            float from = Mathf.Max(0f, wall.Distance - riser.Distance);

            if (rest <= MinMove || GetRaise(from) >= GetRaise(rest) - MinMove)
            {
                return true;
            }

            if (!IsMetOn(from, rest, MaxClimbSplits, out Contact met))
            {
                return false;
            }

            if (Vector3.Dot(met.Normal, Up) < -PlaneTolerance && !IsLeaningWall(met, place))
            {
                float at = met.Distance;
                met = riser;
                met.Distance = at;
            }

            wall = met;
            return true;

            // A piece that lies too far below the curve is halved, and the earlier half is followed first.
            bool IsMetOn(float a, float b, int splits, out Contact contact)
            {
                float sag = GetSag(a, b);

                if (sag > MaxClimbSag && splits > 0)
                {
                    float middle = 0.5f * (a + b);
                    return IsMetOn(a, middle, splits - 1, out contact) || IsMetOn(middle, b, splits - 1, out contact);
                }

                float lift = 2f * sag + ContactMargin;
                Vector3 begin = direction * a + Up * (GetRaise(a) + lift);
                Vector3 chord = direction * b + Up * (GetRaise(b) + lift) - begin;
                float length = chord.magnitude;
                Vector3 before = Vector3.Lerp(toComeBefore, turnToCome, (riser.Distance + a) / distance);
                Vector3 after = Vector3.Lerp(toComeBefore, turnToCome, (riser.Distance + b) / distance);

                if (!FindContactWhileLeaning(place + direction * riser.Distance + begin, chord / length, length, before, after, Skin, out contact))
                {
                    return false;
                }

                contact.Distance = riser.Distance + a + (b - a) * contact.Distance / length;
                return true;
            }

            // No walk, or one too short to tell from none, would count as all the way up. A tenth of a millimetre on is a hair higher,
            // so on the safe side.
            float GetRaise(float walked) => GetRaiseOver(riserAt, riser, direction * Mathf.Max(walked, 1e-4f));

            float GetSag(float a, float b) => Mathf.Max(0f, GetRaise(0.5f * (a + b)) - 0.5f * (GetRaise(a) + GetRaise(b)));
        }

        /// <summary>
        /// First thing in the way next to the platform. Seen from there, the character starts out leaning, and gets upright as the
        /// platform turns. All of it follows its lower end, so places are told as if it stood upright on that all the time. The walk
        /// goes straight past the world, so seen from the platform it turns the other way: see <see cref="GetWayPoint"/>. How far
        /// it gets is told along the straight way, in proportion to the time.
        /// </summary>
        private bool FindContactWhileLeaning(Vector3 place, Vector3 direction, float distance, Vector3 toComeBefore, Vector3 turnToCome, float reach, out Contact contact)
        {
            float whole = GetLean(toComeBefore - turnToCome);
            float bow = GetBow(distance, toComeBefore - turnToCome);
            Vector3 way = direction * distance;
            int count = Mathf.Clamp(Mathf.CeilToInt(whole / LeanStep), 1, MaxLeanSteps);

            // The lower end follows the way, the upper one turns about it: so far at most off the tilt in the middle of a piece.
            float spread = 0.5f * whole / count * (Height - 2f * Radius) / Height;

            for (int i = 0; i < count; i++)
            {
                if (FindInPiece(i, count, spread, out contact))
                {
                    return true;
                }
            }

            contact = default;
            return false;

            // Halved, the earlier half first, while something is near enough that the tilt or the curve matters.
            bool FindInPiece(int index, int pieces, float off, out Contact met)
            {
                Vector3 center = GetWayPoint(place, way, (float)index / pieces, toComeBefore, turnToCome);
                Vector3 chord = GetWayPoint(place, way, (index + 1f) / pieces, toComeBefore, turnToCome) - center;
                float length = chord.magnitude;
                Vector3 along = length > MinMove ? chord / length : direction;
                float curve = bow / (pieces * pieces);
                Vector3 lean = LeanOver(Vector3.Lerp(toComeBefore, turnToCome, (index + 0.5f) / pieces));

                if (off + curve > MaxLeanSpread && pieces < MaxLeanSteps * MaxLeanSteps)
                {
                    bool isNear = IsNear(center + lean, along, length + reach, off, curve);
                    StandUpright();
                    met = default;
                    return isNear && (FindInPiece(2 * index, 2 * pieces, 0.5f * off, out met) || FindInPiece(2 * index + 1, 2 * pieces, 0.5f * off, out met));
                }

                bool isFound = FindContact(center + lean, along, length, out met, reach) && (whole == 0f || IsClosing(met, center + lean, along, length, index, pieces));

                met.Distance = distance * (index + (length > MinMove ? met.Distance / length : 0f)) / pieces;
                StandUpright();
                return isFound;
            }

            // Where the tilt takes what was met away faster than the walk leads into it, the walk goes on.
            bool IsClosing(in Contact met, Vector3 position, Vector3 along, float length, int index, int pieces)
            {
                float spine = Height - 2f * Radius;
                float high = spine <= 0f ? 0f : met.HasPoint
                    ? Mathf.Clamp01(Vector3.Dot(met.Point - (position + along * met.Distance - capOffset), Up) / spine)
                    : Vector3.Dot(Up, met.Normal) < 0f ? 1f : 0f;
                Vector3 from = ToRotation(Vector3.Lerp(toComeBefore, turnToCome, (float)index / pieces)) * upright;
                Vector3 to = ToRotation(Vector3.Lerp(toComeBefore, turnToCome, (float)(index + 1) / pieces)) * upright;
                return Vector3.Dot(along * length + (to - from) * (spine * high), met.Normal) < 0f;
            }
        }

        /// <summary>
        /// How far the end of the tick has to be off along <paramref name="normal"/>, so that the character does not get into what
        /// is mounted on the platform on its way there. Seen from the platform, the walk turns the other way meanwhile, and the
        /// character starts out leaning. Between the ends of the tick it is seen as going straight, so the end is moved off by
        /// as much more as it would get in early. What it is in at the start already only counts as far as it gets further in.
        /// </summary>
        /// <param name="place">Where the platform has taken the start of the tick.</param>
        /// <param name="way">From there to the end of the tick.</param>
        private float GetWayPush(Vector3 place, Vector3 way, Vector3 turn, out Vector3 normal)
        {
            float whole = GetLean(turn);
            float bow = GetBow(way.magnitude, turn);
            float push = 0f;
            Vector3 pushNormal = Vector3.zero;

            if (turn != Vector3.zero && !IsFree(place, way.magnitude + whole + bow + Skin))
            {
                int count = Mathf.Clamp(Mathf.CeilToInt(whole / LeanStep), 1, MaxLeanSteps);

                for (int i = 0; i < count; i++)
                {
                    Visit(i, count);
                }
            }

            normal = pushNormal;
            return push;

            Vector3 GetPlace(float share)
            {
                return GetWayPoint(place, way, share, turn, Vector3.zero);
            }

            // Halved while something is near enough that the tilt or the curve matters.
            void Visit(int index, int pieces)
            {
                float spread = 0.5f * whole / pieces * (Height - 2f * Radius) / Height;
                float offCurve = bow / (pieces * pieces);

                if (spread + offCurve > MaxLeanSpread && pieces < MaxLeanSteps * MaxLeanSteps)
                {
                    Vector3 from = GetPlace((float)index / pieces);
                    Vector3 step = GetPlace((float)(index + 1) / pieces) - from;
                    float length = step.magnitude;
                    Vector3 lean = LeanOver(turn * (1f - (index + 0.5f) / pieces));
                    bool isNear = IsNear(from + lean, length > MinMove ? step / length : Up, length + ContactMargin, spread, offCurve);
                    StandUpright();

                    if (isNear)
                    {
                        Visit(2 * index, 2 * pieces);
                        Visit(2 * index + 1, 2 * pieces);
                    }

                    return;
                }

                float share = (float)(index + 1) / pieces;
                Vector3 at = GetPlace(share);
                int found = Overlap(at + LeanOver(turn * (1f - share)), 0f);
                StandUpright();

                for (int k = 0; k < found; k++)
                {
                    Collider other = overlaps[k];
                    bool isIn = ComputePenetration(at + LeanOver(turn * (1f - share)), other, 0f, out Vector3 into, out float depth) && depth > PlaneTolerance;
                    StandUpright();

                    if (!isIn)
                    {
                        continue;
                    }

                    float before = ComputePenetration(place + LeanOver(turn), other, 0f, out _, out float startDepth) ? Mathf.Max(0f, startDepth) : 0f;
                    StandUpright();
                    float needed = depth > before + PlaneTolerance ? (depth - before) / share : 0f;

                    if (needed > push || (push > 0f && needed.Equals(push) && Compare(into, pushNormal) < 0))
                    {
                        push = needed;
                        pushNormal = into;
                    }
                }
            }
        }

        /// <summary>
        /// Where a walk next to the platform has got after a <paramref name="share"/> of it, as seen at the end of the turn. It keeps
        /// its heading in the world, so the platform turns it the other way, as far as it turns about up. The feet stay on the
        /// platform, so it does not turn the walk out of that.
        /// </summary>
        /// <param name="way">The whole walk, as seen at the end of the turn.</param>
        private Vector3 GetWayPoint(Vector3 place, Vector3 way, float share, Vector3 toComeBefore, Vector3 turnToCome)
        {
            return place + ToRotation(Vector3.Project(Vector3.Lerp(toComeBefore, turnToCome, share) - turnToCome, Up)) * way * share;
        }

        /// <summary>How far a walk that turns as far as <paramref name="turn"/> on its way gets off its chord at most. See <see cref="GetWayPoint"/>.</summary>
        private float GetBow(float distance, Vector3 turn)
        {
            float angle = Mathf.Abs(Vector3.Dot(turn, Up)) * Mathf.Deg2Rad;
            return distance * angle * (2f + angle) / 8f;
        }

        /// <summary>
        /// Whether anything may be in reach of the capsule on its way while its upper end may be so far <paramref name="off"/>, and
        /// all of it so far <paramref name="aside"/>. The lower end does not lean, so the round below is raised by as much as the
        /// upper end may be off: then it reaches no further down than that.
        /// </summary>
        private bool IsNear(Vector3 position, Vector3 direction, float distance, float off, float aside = 0f)
        {
            Vector3 lower = position - capOffset + Up * off;
            Vector3 upper = position + capOffset;
            float radius = Radius + off + aside + ContactMargin;
            int count = Overlap(lower, upper, radius);

            for (int i = 0; i < count; i++)
            {
                if (!IsIgnored(overlaps[i]))
                {
                    return true;
                }
            }

            count = Cast(lower, upper, radius, direction, distance);

            for (int i = 0; i < count; i++)
            {
                if (!IsIgnored(hits[i].collider))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>How far the head gets while the platform turns and the feet stay. Zero as long as it turns around up.</summary>
        private float GetLean(Vector3 turn)
        {
            float lean = Vector3.ProjectOnPlane(turn, Up).magnitude * Mathf.Deg2Rad * Height;
            return lean > MinLean ? lean : 0f;
        }

        /// <summary>
        /// As the character stands next to the platform when that still has so far to turn, though it is at the end of its turn already.
        /// Until <see cref="StandUpright"/>, so that everything tells walls from floors as it does on the platform. Returns how far
        /// the center shifts.
        /// </summary>
        private Vector3 LeanOver(Vector3 turnToCome)
        {
            upright = Up;

            if (GetLean(turnToCome) == 0f)
            {
                return Vector3.zero;
            }

            Vector3 before = capOffset;
            SetUp((ToRotation(turnToCome) * Up).normalized);
            return capOffset - before;
        }

        private void StandUpright()
        {
            if (!Up.Equals(upright))
            {
                SetUp(upright);
            }
        }

        /// <param name="turn">See <see cref="MovementRequest.CarrierTurn"/>.</param>
        private static Quaternion ToRotation(Vector3 turn)
        {
            return Quaternion.AngleAxis(turn.magnitude, turn);
        }

        /// <summary>The step on the platform that the way to a place leads into, straight or along a wall.</summary>
        private bool FindMountedStep(Vector3 from, Vector3 to, Vector3 turnToCome, out Vector3 at, out Contact step)
        {
            Vector3 way = to - from;
            at = from;
            step = default;
            carrierFilter = CarrierFilter.AllButMounted;
            bool isFound = false;
            Vector3 lean = LeanOver(turnToCome);

            for (int i = 0; i < 2 && !isFound && way.magnitude > MinMove; i++)
            {
                Vector3 direction = way.normalized;

                if (!FindContact(at + lean, direction, way.magnitude, out step, GrazingReach))
                {
                    break;
                }

                at += direction * step.Distance;

                // From deep inside of it, the character cannot tell whether it is a step, nor get up onto it.
                isFound = !(step.Distance <= 0f && ComputePenetration(at + lean, step.Collider, 0f, out _, out float depth) && depth > ContactMargin) && IsStep(at + lean, step);
                way = Vector3.ProjectOnPlane(to - at, step.Normal);
            }

            StandUpright();
            carrierFilter = CarrierFilter.Mounted;
            return isFound;
        }

        /// <summary>A character that is in a step on the platform meets walls there from above the step.</summary>
        private Vector3 GetRaiseInStep(Vector3 turnToCome)
        {
            return intoStep != Vector3.zero ? ToRotation(turnToCome) * Up * stepRaise : Vector3.zero;
        }

        /// <summary>
        /// No more than a walk needs to get up a step or a ramp: higher up, something may be in the way that the character passes
        /// below. Without a walk, right up onto the step.
        /// </summary>
        private float GetRaiseOver(Vector3 place, in Contact step, Vector3 walk)
        {
            float slope = Vector3.Dot(step.Normal, Up);

            if (IsWalkable(step.Normal))
            {
                return Mathf.Max(0f, -Vector3.Dot(walk, step.Normal) / slope) + Skin;
            }

            if (!step.HasPoint || slope <= PlaneTolerance)
            {
                // Below its round bottom, the character cannot see the height of the step from here.
                return stepHeight;
            }

            // The round bottom rolls up over the edge, and is all the way up only when that is right below its middle.
            float reach = Radius + Skin;
            Vector3 into = -Vector3.ProjectOnPlane(step.Normal, Up).normalized;
            float ahead = walk == Vector3.zero ? 0f : Mathf.Clamp(Vector3.Dot(step.Point - place - walk, into), 0f, reach);
            float above = Mathf.Sqrt(reach * reach - ahead * ahead) - Radius + (ahead > 0f ? ContactMargin : 0f);
            return Mathf.Clamp(Vector3.Dot(step.Point - GetFoot(place), Up) + above, 0f, stepHeight);
        }

        /// <summary>Whether what stops a walk at a place leaves the way free a step higher. Climbing it tells the rest.</summary>
        private bool IsStep(Vector3 place, Contact met)
        {
            Vector3 normal = met.Normal;
            Vector3 into = -Vector3.ProjectOnPlane(normal, Up);

            if (into.magnitude <= PlaneTolerance || IsWalkable(normal) || stepHeight <= 0f)
            {
                return into.magnitude > PlaneTolerance && IsWalkable(normal);
            }

            // A wall that leans back is so much farther off higher up.
            float slant = Mathf.Max(0f, Vector3.Dot(normal, Up)) / into.magnitude;
            float reach = (Skin + ContactMargin) / into.magnitude;
            into.Normalize();
            float low = GetRaiseOver(place, met, Vector3.zero);
            return IsFreeAbove(stepHeight) || (low < stepHeight && IsFreeAbove(low));

            // What stands next to the step does not count, only the same face going on upwards.
            bool IsFreeAbove(float raise)
            {
                return !FindContact(place + Up * raise, into, reach + slant * raise, out Contact above) || above.Distance < slant * raise - reach
                    || Vector3.Dot(FlattenObstruction(above.Normal), FlattenObstruction(normal)) < MinFaceAgreement;
            }
        }

        /// <summary>Lifts the character onto the step on the platform that its walk has led into during the carry.</summary>
        private bool TryClimbMountedStep()
        {
            Vector3 reached = Position;
            float distance = intoStep.magnitude;
            Vector3 direction = intoStep / distance;
            carrierFilter = CarrierFilter.AllButMounted;
            bool isMet = FindContact(reached - intoStep, direction, distance, out Contact riser);
            carrierFilter = CarrierFilter.None;

            if (!isMet)
            {
                return true;
            }

            Position = reached - intoStep;
            float highest = GetHeightForStep(riser, out Vector3 foot);
            Position = reached;
            WayUp wayUp = GetWayUp(riser, highest);

            bool isFound = FindLanding(wayUp, wayUp.Height, Vector3.zero, out Contact landing);
            Vector3 landed = GetOnWayUp(wayUp, wayUp.Height - landing.Distance);

            if (isFound && Vector3.Dot(landing.Normal, Up) > PlaneTolerance && IsLeaningWall(landing, landed))
            {
                // Down along a wall that leans away, where the climb has started within its skin.
                float slope = Vector3.Dot(landing.Normal, Up);
                Vector3 outward = landing.Normal - Up * slope;
                Vector3 down = outward * (slope / outward.sqrMagnitude) - Up;
                float length = down.magnitude * (wayUp.Height - landing.Distance);
                isFound = FindContactWithSkin(landed, down.normalized, length, Skin, out landing) && landing.Distance < length;
                landed += down.normalized * landing.Distance;
            }

            if (!isFound || landing.Distance <= 0f || !IsOnStep(landing, foot, out Vector3 normal))
            {
                return false;
            }

            Position = landed;
            groundNormal = normal;
            groundOffset = GetGroundOffset(landing);
            return true;
        }

        /// <summary>
        /// Whether walking meets nothing that is mounted on a turning platform. Seen from there, the way starts out turned by
        /// what the platform still has to turn, and ends in the direction of the walk.
        /// </summary>
        private bool IsClearOfMounted(Vector3 selfMove, Vector3 turn)
        {
            if (turn == Vector3.zero || carrierFrame == null)
            {
                return true;
            }

            carrierFilter = CarrierFilter.AllButMounted;
            bool isClear = true;

            if (!IsFree(Position, selfMove.magnitude + GetLean(turn) + Skin))
            {
                isClear = !FindContact(Position, selfMove.normalized, selfMove.magnitude, out _, GrazingReach)
                    && !FindContactWhileLeaning(Position, selfMove.normalized, selfMove.magnitude, turn, Vector3.zero, GrazingReach, out _);
            }

            carrierFilter = CarrierFilter.None;
            return isClear;
        }

        /// <summary>Whether nothing but the platform is in the way. See <see cref="FindContact"/> for how far it looks.</summary>
        private bool IsClear(Vector3 place, Vector3 step, float reach = Skin)
        {
            float distance = step.magnitude;
            carrierFilter = CarrierFilter.Whole;
            bool isClear = distance <= MinMove || !FindContact(place, step / distance, distance, out _, reach);
            carrierFilter = CarrierFilter.None;
            return isClear;
        }

        /// <summary>
        /// Where the platform would take the character from here until the end of the tick, with nothing in the way. That is its
        /// place next to what is mounted there. Off the way of the carry, it also depends on how far the platform turns.
        /// </summary>
        private Vector3 GetPlaceAtEnd(Vector3 carriedTo, Vector3 end, Vector3 turnToCome)
        {
            return end + ToRotation(turnToCome) * (Position - carriedTo);
        }

        /// <summary>
        /// What is mounted on the platform stands at the end of its way already. Next to that, the character has come from
        /// <paramref name="place"/>. False when something mounted reaches it and the world leaves no way to give in. What the walk
        /// was headed for only counts as met once it is reached: the world may have stopped the character before.
        /// A step is left to be climbed, also when the character is pressed against it: how far it is in there by now is seen from
        /// the place in <paramref name="front"/> of the step.
        /// </summary>
        private bool TryKeepClearOfMounted(Vector3 place, Vector3 front, Vector3 carriedTo, Vector3 end, Vector3 toComeBefore, Vector3 turnToCome, Vector3 walkedInto, Vector3 walk)
        {
            Vector3 raise = GetRaiseInStep(turnToCome);
            Vector3 reached = GetPlaceAtEnd(carriedTo, end, turnToCome);
            Vector3 way = reached - place;
            float length = way.magnitude;

            if (walkedInto != Vector3.zero)
            {
                carrierFilter = CarrierFilter.AllButMounted;
                bool isReached = FindContact(reached + raise + LeanOver(turnToCome), ToRotation(turnToCome) * -walkedInto, Skin, out _);
                StandUpright();
                carrierFilter = CarrierFilter.Mounted;

                if (isReached)
                {
                    planeCount = 0;
                    AddContact(mountedWall);
                    AddObstruction(walkedInto);
                }
            }

            if (length <= MinMove)
            {
                return true;
            }

            Vector3 direction = way / length;
            carrierFilter = CarrierFilter.AllButMounted;
            bool isMet = FindMountedWall(place + raise, direction, length, GrazingReach, grounded, toComeBefore, turnToCome, out Contact step, out Contact wall);
            carrierFilter = CarrierFilter.Mounted;
            Vector3 stepAt = place + direction * step.Distance;
            bool isInStep = step.Collider != null;
            bool isClear = true;

            if (isMet)
            {
                planeCount = 0;
                AddContact(wall);
                AddObstruction(ToRotation(-turnToCome) * wall.Normal);
                isClear = TryLeaveMounted(wall.Normal, (length - wall.Distance) * -Vector3.Dot(direction, wall.Normal), turnToCome, out _);
                reached = GetPlaceAtEnd(carriedTo, end, turnToCome);
            }

            if (grounded && (isMet || intoStep != Vector3.zero))
            {
                isInStep = FindMountedStep(front, reached, turnToCome, out stepAt, out step);
            }

            intoStep = Vector3.zero;

            if (!isInStep)
            {
                return isClear;
            }

            float depth = Vector3.Dot(stepAt - reached, step.Normal);

            if (stepsHold)
            {
                return TryLeaveMounted(step.Normal, depth, turnToCome, out _) && isClear;
            }

            if (Vector3.Dot(walk, ToRotation(-turnToCome) * step.Normal) >= 0f)
            {
                TryLeaveMounted(step.Normal, depth, turnToCome, out depth);
            }

            Vector3 outward = FlattenObstruction(step.Normal);
            intoStep = -outward * Mathf.Max(0f, depth) / Mathf.Max(Vector3.Dot(step.Normal, outward), PlaneTolerance);
            stepRaise = GetRaiseOver(stepAt, step, intoStep);
            return isClear;
        }

        /// <summary>
        /// Out of what is in the way only, the part of the way along its face stays. <paramref name="depth"/> is measured along the
        /// normal, and so is what the world has <paramref name="left"/> of it.
        /// </summary>
        private bool TryLeaveMounted(Vector3 normalAtEnd, float depth, Vector3 turnToCome, out float left)
        {
            Vector3 normal = ToRotation(-turnToCome) * normalAtEnd;
            Vector3 outward = normal;

            if (grounded)
            {
                // Up the platform where that slopes against it.
                outward = FlattenObstruction(normal);
                outward = (outward + Up * GetClimb(outward)).normalized;
            }

            float slant = Mathf.Max(Vector3.Dot(normal, outward), PlaneTolerance);
            float distance = depth / slant;
            left = 0f;

            if (distance <= MinMove)
            {
                return true;
            }

            bool isStopped = FindContact(Position, outward, distance, out Contact stop);

            if (isStopped)
            {
                AddContact(stop);
            }

            Position += outward * (isStopped ? stop.Distance : distance);
            left = isStopped ? (distance - stop.Distance) * slant : 0f;

            // Skimming along the platform may stop it right at the end.
            return left <= ContactMargin;
        }

        private void SetCarrier(Collider value)
        {
            carrier = value;
            carrierFrame = MovingPlatform.GetFrame(value);
        }

        private void ForgetPlace()
        {
            isGroundKnown = false;
            isCarryKnown = false;
            isRoomKnown = isRoomOpen = isFreeKnown = false;
            lastCounted = null;
        }

        /// <summary>Looks for a way down from here, along the surfaces that are in the way. Overwrites the known planes.</summary>
        private bool CanDescend()
        {
            Vector3 direction = -Up;

            for (planeCount = 0; direction.magnitude > MinDescent; direction = ClipToPlanes(-Up))
            {
                // Searched farther than it has to be free: the steeper a face, the longer the way down to it across the skin.
                // This is enough for every face that is less steep than the limit below which a trough counts as level.
                if (planeCount == planes.Length
                    || !FindContact(Position, direction.normalized, Skin / MinDescent, out Contact contact) || contact.Distance > GroundTolerance)
                {
                    return true;
                }

                planes[planeCount++] = contact.Normal;
            }

            return false;
        }

        /// <summary>
        /// Walkable ground under the place the carry alone leads to, or null. A platform is already at its end pose, so it
        /// may be gone from here, and something may stop the carry on the way. For a jump from a platform that was put somewhere
        /// since, what counts is whether it stood there before that moved: where that only comes to at the end, it is no ground for
        /// the jump.
        /// </summary>
        /// <param name="takesOff">Whether the character jumps if it stands.</param>
        /// <param name="speed">How fast it is before this tick changes that.</param>
        internal Collider FindSupportAfterCarry(Vector3[] carry, float deltaTime, out Vector3 normal, Collider carriedBy = null, Vector3 turn = default, bool takesOff = false,
            float speed = 0f)
        {
            Vector3 start = Position;
            ForgetPlace();

            if (carry != null && carry.Length > 0)
            {
                SetCarrier(carriedBy);
                resolvedVelocity = Vector3.zero;

                if (!TryRideAlong(carry, turn, deltaTime, speed * deltaTime))
                {
                    MoveInSameTick(new MovementRequest { CarryDisplacements = carry, Carrier = carriedBy, CarrierTurn = turn }, deltaTime);
                }
            }
            else
            {
                LookAround(speed * deltaTime);
            }

            WayOfCarry = Position - start;

            MovingPlatform platform = carry is not { Length: > 0 } ? MovingPlatform.Find(carriedBy) : null;
            bool isPut = takesOff && platform is { Moves: true, LeavesRiders: true } && IsSolid(carriedBy);

            if (isPut)
            {
                // Anything else there is far from where the character is.
                SetFrameFilter(FrameFilter.AllButOne, platform.Frame);
                bool isFound = FindGroundAtEnd(start + platform.ToEnd(LowerCenter) - LowerCenter, platform.Turn, out _, out normal);
                SetFrameFilter(FrameFilter.None);

                if (isFound)
                {
                    return bearer;
                }
            }

            if (isPut)
            {
                SetFrameFilter(FrameFilter.One, platform.Frame);
            }

            Collider support = FindSupport(out normal);

            if (isPut)
            {
                SetFrameFilter(FrameFilter.None);
            }

            Position = start;
            return support;
        }

        /// <summary>What of a platform it would stand on at the end of this tick, had that taken it along. Null for nothing.</summary>
        /// <param name="before">How far above its ground it was. What is at another height does not count.</param>
        internal Collider FindGroundOn(MovingPlatform platform, float before, float tolerance)
        {
            BeginOn(null);
            SetFrameFilter(FrameFilter.AllButOwn, platform);
            Vector3 here = Position;
            Position += (platform.Moves ? platform.ToEnd(LowerCenter) - LowerCenter : Vector3.zero) + LeanOver(platform.Moves ? platform.Turn : Vector3.zero);
            Collider found = FindGround(out _, out _) ? bearer : null;
            found = found is not null && Mathf.Abs(WayToGround - before) <= tolerance ? found : null;
            Position = here;
            StandUpright();
            SetFrameFilter(FrameFilter.None);
            return found;
        }

        /// <summary>
        /// Whether a part of a platform is still where it bore the character when the last tick was over. Somebody may have moved it within
        /// the platform. All of them stand at the end of their way already, so that is where it is looked for.
        /// </summary>
        internal bool IsStillAt(Collider part, MovingPlatform platform)
        {
            Vector3 center = platform.Moves ? platform.ToEnd(LowerCenter) : LowerCenter;
            int count = physicsScene.OverlapSphere(center, Radius + Skin + GroundTolerance + ContactMargin, overlaps, collisionMask, QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                if (ReferenceEquals(overlaps[i], part))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Where it looks around. Only while it stands on nothing.</summary>
        internal PhysicsScene World
        {
            get => physicsScene;
            set
            {
                physicsScene = value;
                ForgetPlace();
            }
        }

        internal bool IsInSameWorld(KinematicMotor other)
        {
            return physicsScene == other.physicsScene;
        }

        internal bool Sees(int layer)
        {
            return (collisionMask & (1 << layer)) != 0;
        }

        /// <summary>Whether that can still be ground for it, wherever it is.</summary>
        internal bool IsSolid(Collider ground)
        {
            return ground != null && ground.enabled && !ground.isTrigger && ground.gameObject.activeInHierarchy && Sees(ground.gameObject.layer)
                && (OwnCollider == null || !IsNeverMet(ground));
        }

        /// <summary>Moves the character aside, after its own move and as far as the world lets it. Returns what it stands on then.</summary>
        /// <param name="velocity">It does not move by this here, but one that leaves the ground is not put down on it again.</param>
        internal Collider Shift(Vector3 displacement, Vector3 velocity, out Vector3 normal)
        {
            isCarryKnown = false;
            trackedIntent = resolvedVelocity = sideVelocity = fullVelocity = Vector3.zero;
            MoveSubstep(velocity, displacement, 0f);
            Depenetrate(Vector3.zero);
            PlaceContacts();
            return FindSupport(out normal);
        }

        /// <summary>
        /// What walls that the character touches here leave of a velocity that others have stopped already, so that neither turns
        /// it back into the other. It stays where it is.
        /// </summary>
        /// <param name="stops">The directions away from those others. The walls are added behind them.</param>
        internal Vector3 StopAtWalls(Vector3 velocity, Vector3 selfVelocity, Vector3[] stops, int count)
        {
            if (velocity.magnitude <= SpeedTolerance)
            {
                return velocity;
            }

            bool isOnGround = grounded;

            // To all sides: a wall that the velocity hardly goes into would be reached far ahead only, or may have ended by then.
            // So is a ceiling that slopes a little.
            Vector3 sideways = Vector3.Cross(Up, velocity);
            sideways = (sideways.magnitude > PlaneTolerance * velocity.magnitude ? sideways : Spines.GetSideways(Up, Up)).normalized;
            Vector3 upward = Vector3.Cross(velocity, sideways).normalized;
            AddWalls(sideways, selfVelocity, stops, ref count);
            AddWalls(-sideways, selfVelocity, stops, ref count);

            // On the ground only one that is in the skin already, however it slopes: the character does not rise into it. On the
            // ground a ceiling is a crease with the floor, so the velocity follows the floor beneath it.
            AddWalls(upward, selfVelocity, stops, ref count, isOnGround ? InSkinOnly : ContactMargin);

            if (!isOnGround)
            {
                AddWalls(-upward, selfVelocity, stops, ref count);
            }

            velocity = ClipToPlanes(velocity, stops, count);

            while (velocity.magnitude > SpeedTolerance && AddWalls(velocity.normalized, selfVelocity, stops, ref count))
            {
                velocity = ClipToPlanes(velocity, stops, count);
            }

            return velocity;
        }

        /// <summary>Those that it touches in this direction.</summary>
        /// <param name="distance">How far a surface may be beyond the skin and still count.</param>
        /// <returns>Whether there was one that is not among the planes yet.</returns>
        private bool AddWalls(Vector3 direction, Vector3 selfVelocity, Vector3[] stops, ref int count, float distance = ContactMargin)
        {
            Vector3 place = Position;
            int contactsBefore = contactCount;
            int before = count;
            ForgetPlace();
            trackedIntent = resolvedVelocity = sideVelocity = fullVelocity = Vector3.zero;
            MoveSubstep(selfVelocity, direction * distance, 0f, reach: GrazingReach);
            bool isOnGround = grounded;
            Position = place;
            contactCount = contactsBefore;
            ForgetPlace();

            for (int i = 0; i < planeCount && count < stops.Length; i++)
            {
                // On the ground a ceiling has become its crease with the floor. One parallel to the floor meets it nowhere: the velocity
                // is horizontal there and the motor adds the climb, so the way leads along that ceiling, not into it.
                bool isKnown = isOnGround && Vector3.Dot(planes[i], Up) < -PlaneTolerance;

                for (int k = 0; k < count; k++)
                {
                    isKnown |= Vector3.Dot(stops[k], planes[i]) > 0.9999f;
                }

                if (!isKnown)
                {
                    stops[count++] = planes[i];
                }
            }

            return count > before;
        }

        /// <summary>A wall that the character touches here in this direction. It may stand right beside one that it has never moved into.</summary>
        /// <param name="distance">How far it can still go that way.</param>
        internal bool FindWall(Vector3 direction, out Vector3 normal, out float distance)
        {
            bool isFound = FindContact(Position, direction, ContactMargin, out Contact contact) && !IsWalkable(contact.Normal)
                && Vector3.Dot(direction, contact.Normal) < 0f;
            normal = isFound ? contact.Normal : Vector3.zero;
            distance = isFound ? contact.Distance : 0f;
            return isFound;
        }

        /// <summary>Within the same tick.</summary>
        internal Collider GoBack(Vector3 place, out Vector3 normal)
        {
            Position = place;
            return FindSupport(out normal);
        }

        /// <summary>After the character was put somewhere else.</summary>
        /// <param name="platform">Only the parts of this one, if there is one.</param>
        internal Collider FindSupportHere(out Vector3 normal, MovingPlatform platform = null)
        {
            ForgetPlace();

            if (platform is null)
            {
                return FindSupport(out normal);
            }

            SetFrameFilter(FrameFilter.AllButOwn, platform);
            Collider found = FindSupport(out normal);
            SetFrameFilter(FrameFilter.None);
            return found;
        }

        private Collider FindSupport(out Vector3 normal)
        {
            return FindGround(out _, out normal) ? bearer : null;
        }

        private static Vector3 Sum(Vector3[] displacements)
        {
            Vector3 total = Vector3.zero;

            for (int i = 0; displacements != null && i < displacements.Length; i++)
            {
                total += displacements[i];
            }

            return total;
        }

        /// <summary>
        /// Returns the normal of what is in the way on the platform, when the world stopped the character before it got there.
        /// Otherwise zero. See <see cref="StopAtMounted"/>.
        /// </summary>
        private Vector3 MoveSubstep(Vector3 velocity, Vector3 carry, float substepTime, Vector3? placeAtEnd = null, Vector3 toComeBefore = default, Vector3 turnToCome = default, float? reach = null)
        {
            Vector3 met = Vector3.zero;
            Vector3 mountedPlane = Vector3.zero;
            float share = 1f;
            planeCount = 0;
            Contact standing = default;
            bool isStanding = KeepsGround && FindGround(out standing, out groundNormal);
            hasGroundLeft = !isStanding && placeAtEnd.HasValue && FindGroundAtEnd(placeAtEnd.Value, toComeBefore, out standing, out groundNormal);
            grounded = (isStanding || hasGroundLeft) && !IsLeavingGround(velocity, groundNormal);

            if (grounded)
            {
                touchedGround = bearer;
                groundOffset = GetGroundOffset(standing);
                ApplyGroundContact();
                velocity = RemoveDownward(velocity);
            }

            Vector3 selfMove = velocity * substepTime;

            if (grounded)
            {
                selfMove = FollowGround(selfMove);
            }

            Vector3 walk = selfMove;
            Vector3 approach = selfMove;

            if (placeAtEnd.HasValue)
            {
                selfMove = StopAtMounted(walk, placeAtEnd.Value, toComeBefore, turnToCome, grounded, out share, out met);
                approach *= share;
            }

            float startHeight = Vector3.Dot(Position, Up);
            Vector3 startPosition = Position;
            Vector3 stood = standing.HasPoint ? standing.Point : Position - capOffset - groundNormal * (Radius + Skin);
            Vector3 stoodNormal = groundNormal;

            // The ground found next to the platform at the end is told as if it were here. Where the platform turns, the crest is left out.
            bool startsGrounded = grounded && (!hasGroundLeft || toComeBefore == Vector3.zero);
            stood += hasGroundLeft ? placeAtEnd.Value - Position : Vector3.zero;

            if (grounded && !hasGroundLeft && FindBankGuide(Vector3.ProjectOnPlane(selfMove, Up), carry, standing, out Vector3 carried, out Vector3 bankWall, out Vector3 bankAhead))
            {
                // The wall only steers. What this tick really runs into is the bank itself.
                Contact bankInTheWay = default;
                Vector3 blocking = trackedIntent == Vector3.zero ? Vector3.zero : FindBankInTheWay(selfMove, carried, out bankInTheWay);
                bool isBlocked = IsInTheWayOfIntent(blocking);
                intentBlocked |= isBlocked;

                if (isBlocked)
                {
                    AddContact(bankInTheWay);
                }

                // A dash that ends on contact and aims at the bank is there to reach it, not to be led past.
                if (!stopsOnContact || (!isBlocked && Vector3.Dot(trackedIntent, bankAhead) >= -ObstructionTolerance))
                {
                    if (Vector3.Dot(selfMove, bankWall) < 0f)
                    {
                        selfMove = FollowGround(Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(selfMove, Up), bankWall));
                        walk = share < 1f ? FollowGround(Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(walk, Up), bankWall)) : selfMove;
                        approach = walk * share;
                    }

                    if (Vector3.Dot(resolvedVelocity, bankWall) < 0f)
                    {
                        resolvedVelocity = Vector3.ProjectOnPlane(resolvedVelocity, bankWall);
                    }

                    if (Vector3.Dot(sideVelocity, blocking) < 0f)
                    {
                        sideVelocity = Vector3.ProjectOnPlane(sideVelocity, blocking);
                    }

                    if (Vector3.Dot(fullVelocity, bankWall) < 0f)
                    {
                        fullVelocity = Vector3.ProjectOnPlane(fullVelocity, bankWall);
                    }
                }
            }

            // Up to the wall on the platform first, then along it: the straight way there may lead through something else.
            // Carry is not held to the ground plane up front: on a descending platform the ground has moved away too.
            Vector3 start = Position;
            Vector3 carryLeft = carry;
            Vector3 remaining = approach + carry * share;
            Vector3 wallAt = Position + remaining;
            Vector3 whole = remaining;

            // The same without the climb that following the ground adds: that depends on what walls leave of the move.
            Vector3 withoutClimb = Vector3.ProjectOnPlane(approach, Up) + Vector3.Project(carry * share, Up);

            timeLeft = 1f;
            trailCount = 0;
            trail[trailCount++] = (Position, 0f);

            for (int i = 0; i < MaxSlideIterations; i++)
            {
                float distance = remaining.magnitude;
                Vector3 direction = distance > MinMove ? remaining / distance : Vector3.zero;

                if (distance <= MinMove || !FindContact(Position, direction, distance, out Contact contact, reach ?? (grounded ? GrazingReach : Skin)))
                {
                    Position += distance > MinMove ? remaining : Vector3.zero;

                    if (share == 1f)
                    {
                        break;
                    }

                    carryLeft *= 1f - share;

                    if ((Position - wallAt).magnitude < ContactMargin)
                    {
                        if (met != Vector3.zero)
                        {
                            // Only for the velocity and the intent. The rest of the walk leads along the wall already, and the carry takes the wall along.
                            AddContact(mountedWall);
                            AddObstruction(met);
                            mountedPlane = planes[--planeCount];
                            met = Vector3.zero;
                        }

                        approach = selfMove -= approach;
                        share = 1f;
                    }
                    else
                    {
                        // The world has led the character elsewhere, or up a step, so it may miss the wall or meet another one. What
                        // the world leaves of the walk and the carry together, less the carry, is its way on the platform.
                        walk *= 1f - share;
                        withoutClimb = Vector3.ProjectOnPlane(walk, Up) + Vector3.Project(carryLeft, Up);
                        walk = Constrain(walk + carryLeft, ref withoutClimb) - carryLeft;
                        walk = grounded ? FollowGround(walk) : walk;
                        toComeBefore = Vector3.Lerp(toComeBefore, turnToCome, share);
                        Vector3 place = placeAtEnd.Value + ToRotation(turnToCome) * (Position - start - carry + carryLeft);
                        selfMove = StopAtMounted(walk, place, toComeBefore, turnToCome, grounded, out share, out met);
                        approach = walk * share;
                    }

                    remaining = approach + carryLeft * share;
                    withoutClimb = Vector3.ProjectOnPlane(approach, Up) + Vector3.Project(carryLeft * share, Up);
                    whole = remaining;
                    remaining = Constrain(remaining, ref withoutClimb);
                    wallAt = Position + remaining;
                    continue;
                }

                Position += direction * contact.Distance;
                remaining -= direction * contact.Distance;
                withoutClimb *= 1f - contact.Distance / distance;
                timeLeft *= 1f - contact.Distance / distance;
                trail[trailCount++] = (Position, 1f - timeLeft);

                if (TryLand(contact, remaining))
                {
                    standing = contact;
                    ApplyGroundContact();
                }
                else if (grounded && !hasGroundLeft && TryPassBelow(contact, startHeight + Mathf.Max(0f, Vector3.Dot(carry, Up)), ref remaining))
                {
                    trail[trailCount++] = (Position, 1f - timeLeft);
                }
                else if (!grounded || (!TryStepUp(contact, ref remaining, ref withoutClimb) && !TryStepOn(contact, standing, ref remaining, ref withoutClimb)))
                {
                    AddContact(contact);
                    AddObstruction(contact.Normal);
                }
                else
                {
                    trail[trailCount++] = (Position, 1f - timeLeft);
                }

                remaining = Constrain(remaining, ref withoutClimb);

                // In a corner, what one wall leaves of the move may lead back along the other one. It ends there instead. On the
                // ground only the way over it counts: along a wall, that may lead down where the move led up.
                if (planeCount > 1 && Vector3.Dot(remaining, grounded ? Vector3.ProjectOnPlane(whole, Up) : whole) < 0f)
                {
                    remaining = withoutClimb = Vector3.zero;
                }
            }

            resolvedVelocity = Vector3.Dot(resolvedVelocity, velocity) < 0f ? Vector3.zero : resolvedVelocity;

            // Height gained by following a slope is given back, so running over its crest does not launch the character.
            float climbed = Mathf.Max(0f, Vector3.Dot(Position, Up) - startHeight);
            trail[trailCount++] = (Position, 1f);

            if (grounded && (!hasGroundLeft || turnToCome == Vector3.zero) && !IsLeavingGround(velocity, groundNormal))
            {
                // Never less than what counts as standing, or a character that cannot step would hover there.
                float maxDrop = Mathf.Max(stepHeight + climbed, GroundTolerance);

                // Past a crest a walkable slope may go down faster than any step: as far as it can have gone down on the way, from as
                // high as it started. A platform is at its end pose already, so its carry is no way over the ground.
                Vector3 way = Vector3.ProjectOnPlane(Position - startPosition - carry, Up);
                float crestDrop = startsGrounded ? way.magnitude * maxSlopeTangent + climbed : 0f;

                // Straight down only. Where a bank is in the way, the character falls along it like along any other obstacle.
                bool isFound = IsGroundKnownHere(true);
                Contact ground = knownGround;
                Vector3 snapNormal = knownNormal;
                Contact blocker = default;

                if (!isFound)
                {
                    isFound = FindGroundAt(Position, Mathf.Max(maxDrop, crestDrop), out ground, out snapNormal, out blocker);
                }

                if (isFound && ground.Distance > maxDrop && !GoesOnFrom(stood, stoodNormal, ground, snapNormal, way.normalized))
                {
                    isFound = false;
                    blocker = default;
                }

                if (isFound)
                {
                    Position -= Up * ground.Distance;
                    snapped -= Up * ground.Distance;
                    ground.Distance = 0f;

                    KnowGround(true, true, ground, snapNormal);
                    groundNormal = snapNormal;
                    ApplyGroundContact();
                }
                else if (blocker.Collider != null && blocker.Distance <= maxDrop)
                {
                    Vector3 before = Position;
                    Position -= Up * blocker.Distance;
                    blocker.Distance = 0f;

                    if (TrySettle(blocker, out Vector3 landed, out snapNormal, out Vector3 bankNormal, out _))
                    {
                        Position = landed;
                        settled += landed - before;
                        groundNormal = snapNormal;
                        AddContact(blocker);
                        intentBlocked |= IsInTheWayOfIntent(FlattenObstruction(bankNormal));
                        ApplyGroundContact();
                    }
                    else
                    {
                        Position = before;
                    }
                }
            }

            trail[trailCount++] = (Position, 1f);

            if (mountedPlane != Vector3.zero && planeCount < planes.Length)
            {
                planes[planeCount++] = mountedPlane;
            }

            return met;
        }

        /// <summary>
        /// What banks that are too steep leave of a change of the velocity by steering in the air. Horizontal. Once touched, they
        /// stop it like walls, or the character could climb there by steering.
        /// </summary>
        internal Vector3 StopAtBanks(Vector3 steering)
        {
            for (int i = 0; i < MaxSlideIterations; i++)
            {
                // Touched is what is in the skin: in the air a slow approach is not stopped before most of that is used up.
                if (steering.magnitude <= SpeedTolerance
                    || !FindContact(Position, steering.normalized, ContactMargin, out Contact contact, GrazingReach)
                    || IsWalkable(contact.Normal) || Vector3.Dot(contact.Normal, Up) < -PlaneTolerance)
                {
                    return steering;
                }

                steering = Vector3.ProjectOnPlane(steering, Vector3.ProjectOnPlane(contact.Normal, Up));
            }

            return Vector3.zero;
        }

        /// <summary>
        /// Whether the ground found at the end goes on from where the character touched the ground at the start, also an edge it
        /// stood on, with no gap or drop between. Along the way there is ground at least every so far, and each place joins the one
        /// before: as over a crest, where the face of the next passes no lower than the one before, or as into a hollow, where the
        /// next lies no lower than the face of the one before. A drop is neither. And beyond where it touches the ground goes on too,
        /// so that is no edge above a drop either.
        /// </summary>
        private bool GoesOnFrom(Vector3 stood, Vector3 stoodNormal, in Contact ground, Vector3 normal, Vector3 heading)
        {
            Vector3 touches = ground.HasPoint ? ground.Point : Position - Up * ground.Distance - capOffset - normal * (Radius + Skin);

            // Where it touches the very edge it stood on, only the ground beyond counts.
            if ((touches - stood).sqrMagnitude > LedgeProbe * LedgeProbe)
            {
                // The round bottom bridges a gap this wide within the tolerance, so a wider one holds one of these places. On a slope
                // the gap counts along it, and the tolerance across it is less by as much.
                float reached = Vector3.Dot(touches - stood, heading);
                int count = Mathf.CeilToInt(reached * Mathf.Pow(1f + maxSlopeTangent * maxSlopeTangent, 0.75f) / (2f * Mathf.Sqrt(2f * Radius * GroundTolerance)));
                float step = reached / Mathf.Max(count, 1);
                float rise = step * maxSlopeTangent;
                Vector3 last = stood;

                // The face where it stood, unless the round bottom touched an edge there: then the normal is that of neither face.
                Vector3 lastNormal = TryFindNearestRay(stood + Up * LedgeProbe, -Up, 2f * LedgeProbe, out RaycastHit face) && Vector3.Dot(face.normal, stoodNormal) >= 0.9999f
                    ? stoodNormal : Vector3.zero;

                for (int i = 1; i < count; i++)
                {
                    // As far up and down as the steepest walkable slope goes.
                    if (!TryFindNearestRay(last + heading * step + Up * (rise + LedgeProbe), -Up, 2f * rise + LedgeProbe + GroundTolerance, out RaycastHit hit)
                        || !IsWalkable(hit.normal) || !Joins(last, lastNormal, hit.point, hit.normal))
                    {
                        return false;
                    }

                    last = hit.point;
                    lastNormal = hit.normal;
                }

                if (!Joins(last, lastNormal, touches, normal))
                {
                    return false;
                }
            }

            // Beyond, the ground goes on from where it touches, no lower.
            Vector3 ahead = touches + heading * LedgeProbe + Up * LedgeProbe;
            return TryFindNearestRay(ahead, -Up, LedgeProbe * (2f + maxSlopeTangent), out RaycastHit beyond) && IsWalkable(beyond.normal)
                && Vector3.Dot(beyond.point - touches, beyond.normal) / Vector3.Dot(Up, beyond.normal) >= -GroundTolerance;
        }

        /// <summary>
        /// Whether ground at one place goes on to the next without a drop: the face of the next passes no lower than the first, or
        /// the next lies no lower than the face of the first, if that is known. Both within the tolerance.
        /// </summary>
        private bool Joins(Vector3 from, Vector3 fromNormal, Vector3 to, Vector3 toNormal)
        {
            return Vector3.Dot(to - from, toNormal) / Vector3.Dot(Up, toNormal) >= -GroundTolerance
                || (fromNormal != Vector3.zero && Vector3.Dot(to - from, fromNormal) / Vector3.Dot(Up, fromNormal) >= -GroundTolerance);
        }

        private bool IsSteepBank(Vector3 normal)
        {
            return !IsWalkable(normal) && Vector3.Dot(normal, Up) > PlaneTolerance;
        }

        /// <summary>
        /// Where the way leads down beside a steep bank, the bank would hold the capsule up off the next lower ground. Follows the
        /// floor ahead with rays, works out how deep the capsule will come to rest there, and returns the wall that leads past the
        /// bank from now on, instead of a push at the drop. <paramref name="bankAhead"/> is the horizontal normal of that bank.
        /// </summary>
        private bool FindBankGuide(Vector3 planarMove, Vector3 carry, in Contact ground, out Vector3 start, out Vector3 wall, out Vector3 bankAhead)
        {
            start = Position;
            wall = default;
            bankAhead = Vector3.zero;
            float tick = planarMove.magnitude;

            if (tick < MinStepProgress || stepHeight <= 0f)
            {
                return false;
            }

            // The surroundings already stand where they will be at the end of the move: look ahead from where they carry the character.
            float carried = carry.magnitude;

            if (carried > MinMove)
            {
                Vector3 direction = carry / carried;
                start += direction * (FindContact(start, direction, carried, out Contact inTheWay) ? inTheWay.Distance : carried);
            }

            if (!MayMeetBank(start) || IsOnOpenFloor(start, tick, ground))
            {
                return false;
            }

            Vector3 heading = planarMove / tick;
            float look = Mathf.Max(MinLookAhead, Radius * 1.75f);
            bankCount = 0;
            FindBanksBeside(start, heading);

            if (!IsBankInReach(heading, look))
            {
                return false;
            }

            FollowFloor(start, heading, look, ground);

            if (OnlyStepsUp())
            {
                return false;
            }

            while (TryFindTurn(heading, tick, out Vector3 across, out float turn, out int bank, out float at, out Vector3 rest))
            {
                // A bank may end before that place. Then it only counts up to there.
                if (!HasBankAt(start - capOffset + rest, banks[bank].Normal))
                {
                    banks[bank].End = at;
                    continue;
                }

                // Keep cos(turn) > 0 so ProjectOnPlane never flips displacement back into the bank.
                turn = Mathf.Min(turn, 89f * Mathf.Deg2Rad);
                wall = across * Mathf.Cos(turn) - heading * Mathf.Sin(turn);
                bankAhead = FlattenObstruction(banks[bank].Normal);
                return true;
            }

            return false;
        }

        /// <summary>The horizontal normal of the steep face that stops this very move, or zero.</summary>
        private Vector3 FindBankInTheWay(Vector3 move, Vector3 start, out Contact contact)
        {
            float distance = move.magnitude;
            return FindContact(start, move / distance, distance, out contact) && IsSteepBank(contact.Normal) ? FlattenObstruction(contact.Normal) : Vector3.zero;
        }

        /// <summary>Whether nothing but the one level floor below is near. Then there is no bank, and no ray is needed to tell.</summary>
        private bool IsOnOpenFloor(Vector3 position, float tick, in Contact ground)
        {
            if (Vector3.Dot(ground.Normal, Up) < 0.9999f || !IsConvex(ground.Collider))
            {
                return false;
            }

            if (isRoomKnown && ReferenceEquals(onlyInRoom, ground.Collider) && (position - roomPlace).magnitude + tick + BankReach < roomReach)
            {
                return true;
            }

            int count = Overlap(position, tick + BankReach);

            for (int i = 0; i < count; i++)
            {
                if (overlaps[i] != ground.Collider && !IsIgnored(overlaps[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The rays lead a little ahead, so they also meet a bank the character walks straight at. The lower ones find a bank
        /// that does not reach up to the first.
        /// </summary>
        private void FindBanksBeside(Vector3 position, Vector3 heading)
        {
            Vector3 center = position - capOffset;
            Vector3 flank = Vector3.Cross(Up, heading) * 0.866f;
            Vector3 ahead = heading * 0.5f;
            Vector3 low = center - Up * (Radius * 0.65f);
            FindBanks(center, center, ahead + flank);
            FindBanks(center, center, ahead - flank);

            // Down along with stairs, or they would pass over a low bank beside them.
            ahead -= Up * 0.3f;
            FindBanks(center, low, ahead + flank);
            FindBanks(center, low, ahead - flank);
        }

        private void FindBanks(Vector3 center, Vector3 origin, Vector3 direction)
        {
            int count = CastRay(origin, direction, Radius * BankRayLength);

            for (int i = 0; i < count; i++)
            {
                AddBank(center, rayHits[i]);
            }
        }

        private void AddBank(Vector3 center, in RaycastHit hit)
        {
            float upward = Vector3.Dot(hit.normal, Up);

            if (upward <= 0.01f || upward >= minWalkableDot || bankCount == banks.Length || IsIgnored(hit.collider))
            {
                return;
            }

            float gap = Vector3.Dot(center - hit.point, hit.normal) - Radius - Skin;

            for (int i = 0; i < bankCount; i++)
            {
                if (Vector3.Dot(banks[i].Normal, hit.normal) > 0.9999f && Mathf.Abs(banks[i].Gap - gap) < ContactMargin)
                {
                    return;
                }
            }

            Vector3 planar = Vector3.ProjectOnPlane(hit.normal, Up);
            float level = planar.magnitude;
            banks[bankCount++] = new Bank { Normal = hit.normal, Out = planar / level, Level = level, Upward = upward, Gap = gap, End = float.PositiveInfinity };
        }

        private bool IsBankInReach(Vector3 heading, float look)
        {
            // The floor leads down no steeper than it can be walked, apart from the edge of a step.
            float drop = look * Mathf.Sqrt(1f - minWalkableDot * minWalkableDot) / minWalkableDot + stepHeight;

            for (int i = 0; i < bankCount; i++)
            {
                if (banks[i].Gap + Mathf.Min(0f, Vector3.Dot(banks[i].Normal, heading)) * look < banks[i].Upward * drop)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Walks ahead past the banks and notes the floor. All heights count from the lowest point of the capsule with its skin, all
        /// places from its center.
        /// </summary>
        private void FollowFloor(Vector3 start, Vector3 heading, float look, in Contact ground)
        {
            Vector3 center = start - capOffset;
            float reach = Radius + Skin;
            float first = 0f;
            float level = 0f;
            Vector3 floorNormal = groundNormal;
            routeCount = 0;
            edgeCount = 0;
            end = default;

            bool isCarriedAhead = false;

            if (ground.HasPoint && Vector3.Dot(ground.Normal, groundNormal) < 0.9999f)
            {
                // An edge. Several treads of steep stairs may lie between what carries the capsule now and the floor right below it.
                Vector3 way = ground.Point - (Position - capOffset);
                Vector3 outward = Vector3.ProjectOnPlane(ground.Normal, Up);
                float size = outward.magnitude;
                float edge = Vector3.Dot(way, Up) + reach;

                // The end of a tread beside the way carries too. Only its front edge is left behind.
                Vector3 away = banks[GetNearestBank(Vector3.zero, edge)].Out;
                Vector3 outside = Vector3.ProjectOnPlane(way, Up) - (away + heading) * GroundTolerance;

                if (TryFindEnd(center, outside, edge - GroundTolerance, away, heading, 2f * GroundTolerance))
                {
                    outward = Vector3.ProjectOnPlane(outward, end.Out);
                }

                float across = Vector3.Dot(outward, heading);

                if (across > 0.3f * size)
                {
                    // Where the way crosses it, which may lie aside of where the capsule touches it.
                    first = Vector3.Dot(way, outward) / across;
                    AddEdge(way, edge, outward, end);
                }

                isCarriedAhead = across < -0.3f * size;
                level = end.IsKnown || across > 0.3f * size ? edge : level;
            }
            else
            {
                level = reach - reach / Vector3.Dot(groundNormal, Up);
            }

            for (float at = first < -FloorStride ? Mathf.Ceil(first / FloorStride) * FloorStride : 0f; at < -MinStepProgress; at += FloorStride)
            {
                FloorEnd lastEnd = end;
                Vector3 sampled = heading * at;
                end = default;

                if (!TryFindFloor(center + sampled, level, out RaycastHit hit, out float height) || !IsWalkable(hit.normal))
                {
                    sampled += GetWayBack(center, sampled, level, heading);

                    if (!TryFindFloor(center + sampled, level, out hit, out height) || !IsWalkable(hit.normal))
                    {
                        end = lastEnd;
                        continue;
                    }
                }

                if (level - height > stepHeight + Skin)
                {
                    return;
                }

                Vector3 riser = heading;
                FindEdge(center, sampled, heading, at, at - Mathf.Max(first, at - FloorStride), level, floorNormal, lastEnd, height, hit.normal, ref riser);
                level = height;
                floorNormal = hit.normal;
            }

            Vector3 place = Vector3.zero;
            float lift = 0f;
            float length = 0f;
            Vector3 treadOut = heading;

            while (routeCount < route.Length && length < look)
            {
                Vector3 last = place;
                float lastHeight = level;
                FloorEnd lastEnd = end;

                if (routeCount > 0)
                {
                    // Not lower than the last floor and the edges known so far allow. The floor found here may take it further down,
                    // as may its end: where the last one ends beside the way says nothing about this one.
                    place += heading * FloorStride;
                    Vector3 way = place - last;
                    PassBanks(ref place, GetRestHeight(place, level + lift - Vector3.Dot(floorNormal, way) / Vector3.Dot(floorNormal, Up), default));
                    end = default;
                }

                Vector3 sampled = place;

                if (routeCount > 0)
                {
                    PassBanks(ref sampled, level, treadOut);
                }

                bool isFound = TryFindFloor(center + sampled, level, out RaycastHit hit, out float height);

                if (!isFound || !IsWalkable(hit.normal))
                {
                    Vector3 beside = sampled;
                    float below = isFound ? height : float.NegativeInfinity;

                    if (isFound)
                    {
                        // The bank itself. It bends, or it covers the next tread here.
                        AddBank(center, hit);
                        PassBanks(ref beside, level - stepHeight, treadOut);
                    }
                    else
                    {
                        // The floor may end before the bank, with the capsule still resting on its edge.
                        beside += GetWayBack(center, sampled, level, heading);
                    }

                    if (!TryFindFloor(center + beside, level, out hit, out height) || !IsWalkable(hit.normal))
                    {
                        return;
                    }

                    if (below < height - 2f * GroundTolerance && beside != sampled)
                    {
                        TryFindEnd(center, sampled, height - GroundTolerance, (beside - sampled).normalized, heading, 0.95f * Radius);
                    }

                    sampled = beside;
                }

                if (Mathf.Abs(height - level) > stepHeight + Skin)
                {
                    return;
                }

                // The same floor at the place itself.
                Vector3 aside = sampled - place;
                height += Vector3.Dot(hit.normal, aside) / Vector3.Dot(hit.normal, Up);
                float edge = float.NegativeInfinity;
                lift = reach / Vector3.Dot(hit.normal, Up) - reach;

                if (routeCount == 0)
                {
                    if (first < 0f)
                    {
                        FindEdge(center, sampled, heading, 0f, Mathf.Min(-first, FloorStride), lastHeight, floorNormal, lastEnd, height, hit.normal, ref treadOut);
                    }
                    else if (lastHeight - height > 2f * GroundTolerance && edgeCount == 0 && !isCarriedAhead)
                    {
                        // The floor right below is too low to carry the capsule, so it stands on an edge about here.
                        AddEdge(Vector3.zero, lastHeight, heading, lastEnd);
                    }
                }
                else
                {
                    Vector3 stride = place - last;
                    float size = stride.magnitude;

                    if (size < MinStepProgress || Vector3.Dot(stride, heading) < -MinStepProgress)
                    {
                        return;
                    }

                    Vector3 direction = stride / size;
                    edge = FindEdge(center, sampled, direction, length + size, size, lastHeight, floorNormal, lastEnd, height, hit.normal, ref treadOut);

                    if (float.IsNegativeInfinity(edge))
                    {
                        // The floor may have been found a little farther along the way, not only aside of it.
                        edge = FindWidthChange(center, sampled - direction * Vector3.Dot(aside, direction), direction, length + size, size, lastHeight, lastEnd, height);
                    }

                    Vector3 before = place;
                    PassBanks(ref place, GetRestHeight(place, height + lift, end));
                    height -= Vector3.Dot(hit.normal, place - before) / Vector3.Dot(hit.normal, Up);
                    length += size;
                }

                route[routeCount++] = new FloorPoint { Place = place, Length = length, Height = height, Lift = lift, Edge = edge, End = end };
                level = height;
                floorNormal = hit.normal;
            }
        }

        /// <summary>Whether the way leads up a step and nowhere down. There the capsule gets away from the banks by itself.</summary>
        private bool OnlyStepsUp()
        {
            bool hasRiser = false;

            for (int i = 1; i < routeCount; i++)
            {
                float rise = route[i].Height - route[i - 1].Height;

                if (rise < -ContactMargin)
                {
                    return false;
                }

                hasRiser |= !float.IsNegativeInfinity(route[i].Edge);
            }

            return hasRiser && edgeCount == 0;
        }

        /// <summary>
        /// From a place with no floor below, away from the nearest bank to where the floor should be. Straight and just onto it
        /// where its end can be seen, as another tread may be near.
        /// </summary>
        private Vector3 GetWayBack(Vector3 center, Vector3 place, float level, Vector3 heading)
        {
            // Near its front edge, the ray may pass over the next tread. So it looks another step deeper.
            Vector3 away = GetWayAside(banks[GetNearestBank(place, level)].Out);
            float far = 0.95f * Radius;
            return TryFindEnd(center, place, level - stepHeight, away, heading, far) || TryFindEnd(center, place, level - 2f * stepHeight, away, heading, far)
                ? end.Place - end.Out * GroundTolerance - place
                : away * far;
        }

        /// <summary>The same along the last edge, as treads are narrow and the next one may end elsewhere.</summary>
        private Vector3 GetWayAside(Vector3 away)
        {
            Vector3 along = edgeCount > 0 ? Vector3.ProjectOnPlane(away, edges[edgeCount - 1].Outward) : away;
            return along.magnitude > 0.3f ? along.normalized : away;
        }

        private int GetNearestBank(Vector3 place, float level)
        {
            int nearest = 0;

            for (int i = 1; i < bankCount; i++)
            {
                nearest = banks[i].GetGap(place, level) < banks[nearest].GetGap(place, level) ? i : nearest;
            }

            return nearest;
        }

        /// <summary>Finds where the floor ends beside the way, by its face at that height. A face against the way is the next riser.</summary>
        private bool TryFindEnd(Vector3 center, Vector3 place, float height, Vector3 away, Vector3 heading, float far)
        {
            if (!TryFindNearestRay(center + place + Up * (height - Radius - Skin), away, far, out RaycastHit face)
                || Vector3.Dot(face.normal, Up) > 0.01f || Vector3.Dot(face.normal, heading) < -0.3f)
            {
                return false;
            }

            Vector3 outward = Vector3.ProjectOnPlane(face.normal, Up).normalized;
            end = new FloorEnd { Place = place + outward * (face.distance * Vector3.Dot(away, outward)), Out = outward, IsKnown = true };
            return true;
        }

        /// <summary>Moves the place aside, out of the banks that a capsule standing there at that height would be in.</summary>
        private void PassBanks(ref Vector3 place, float height)
        {
            for (int i = 0; i < bankCount; i++)
            {
                float gap = banks[i].GetGap(place, height);

                if (gap < 0f)
                {
                    place -= banks[i].Out * (gap / banks[i].Level);
                }
            }
        }

        /// <summary>The same along a tread, so that the place stays on it.</summary>
        private void PassBanks(ref Vector3 place, float height, Vector3 treadOut)
        {
            Vector3 along = Vector3.Cross(Up, treadOut);

            for (int i = 0; i < bankCount; i++)
            {
                float gap = banks[i].GetGap(place, height);

                if (gap < 0f)
                {
                    float approach = Vector3.Dot(banks[i].Normal, along);
                    place -= Mathf.Abs(approach) > 0.3f * banks[i].Level ? along * (gap / approach) : banks[i].Out * (gap / banks[i].Level);
                }
            }
        }

        private bool TryFindFloor(Vector3 place, float level, out RaycastHit hit, out float height)
        {
            float reach = Radius + Skin;
            bool found = TryFindNearestRay(place + Up * level, -Up, reach + stepHeight + 2f * Skin, out hit);
            height = level + reach - hit.distance;
            return found;
        }

        /// <summary>
        /// Where the floor does not lead evenly from the last place to this one, but changes its height at once. Where it drops, the
        /// edge of the upper part carries the capsule on. Negative infinity when it is even.
        /// </summary>
        private float FindEdge(Vector3 center, Vector3 place, Vector3 direction, float length, float stride, float lastHeight, Vector3 lastNormal, in FloorEnd lastEnd, float height, Vector3 normal, ref Vector3 treadOut)
        {
            // Halfway the floor may bend, from the slope there to the one here.
            float climb = -0.5f * stride * (Vector3.Dot(lastNormal, direction) / Vector3.Dot(lastNormal, Up) + Vector3.Dot(normal, direction) / Vector3.Dot(normal, Up));
            float drop = lastHeight - height;

            if (Mathf.Abs(drop + climb) < 2f * GroundTolerance)
            {
                return float.NegativeInfinity;
            }

            if (drop < 2f * GroundTolerance)
            {
                return length;
            }

            bool found = TryFindNearestRay(center + place + Up * (lastHeight - GroundTolerance - Radius - Skin), -direction, stride, out RaycastHit riser);
            float back = found ? riser.distance : stride;

            Vector3 at = place - direction * back;
            FloorEnd floorEnd = lastEnd;

            if (found)
            {
                treadOut = Vector3.ProjectOnPlane(riser.normal, Up).normalized;
                float across = Vector3.Dot(treadOut, direction);
                Vector3 along = Vector3.ProjectOnPlane(direction, treadOut).normalized;
                Vector3 inside = place - treadOut * (back * across + GroundTolerance);

                // The way may leave the upper floor past its end beside the way. Its front edge is found from just inside that end.
                if (across < 0.7f && TryFindNearestRay(center + inside + Up * (lastHeight - GroundTolerance - Radius - Skin), -along, stride, out riser))
                {
                    floorEnd = new FloorEnd { Place = at, Out = treadOut, IsKnown = true };
                    treadOut = Vector3.ProjectOnPlane(riser.normal, Up).normalized;
                    at = inside - along * riser.distance;
                }
            }

            AddEdge(at, lastHeight, found ? treadOut : direction, floorEnd);
            return length - Vector3.Dot(place - at, direction);
        }

        /// <summary>
        /// The same as <see cref="FindEdge"/> where the floor leads on evenly, but one part of the floor ends nearer beside the way than the other. The edge of the
        /// wide part carries the capsule on over the gap beside the narrow one.
        /// </summary>
        private float FindWidthChange(Vector3 center, Vector3 place, Vector3 direction, float length, float stride, float lastHeight, in FloorEnd lastEnd, float height)
        {
            if (!end.IsKnown && !lastEnd.IsKnown)
            {
                return float.NegativeInfinity;
            }

            Vector3 last = place - direction * stride;
            bool getsNarrow = end.IsKnown && (!lastEnd.IsKnown || Vector3.Dot(lastEnd.Place - end.Place, end.Out) > GroundTolerance);

            if (!getsNarrow && end.IsKnown && Vector3.Dot(end.Place - lastEnd.Place, lastEnd.Out) <= GroundTolerance)
            {
                return float.NegativeInfinity;
            }

            // From the gap beside the narrow part towards the wide one.
            FloorEnd narrow = getsNarrow ? end : lastEnd;
            Vector3 from = getsNarrow ? place : last;
            Vector3 toWide = getsNarrow ? -direction : direction;
            from += narrow.Out * (Vector3.Dot(narrow.Place - from, narrow.Out) + GroundTolerance);

            // With rays from above, as a floor may have no side face. Another tread, or the end of the same part, is no wide part.
            bool IsWide(float distance, out float wideHeight)
            {
                Vector3 at = from + toWide * distance;
                bool found = TryFindFloor(center + at, height, out _, out wideHeight);
                return found && Mathf.Abs(wideHeight - Mathf.Lerp(lastHeight, height, Vector3.Dot(at - last, direction) / stride)) < 2f * GroundTolerance;
            }

            float wide = stride;

            if (!IsWide(wide, out float edgeHeight))
            {
                return float.NegativeInfinity;
            }

            for (float part = 0.5f * stride; part > 0.05f * stride; part *= 0.5f)
            {
                if (IsWide(wide - part, out float nearer))
                {
                    wide -= part;
                    edgeHeight = nearer;
                }
            }

            AddEdge(from + toWide * wide, edgeHeight, -toWide, getsNarrow ? lastEnd : end);
            return getsNarrow ? length - wide : length - stride + wide;
        }

        private void AddEdge(Vector3 place, float height, Vector3 outward, in FloorEnd floorEnd)
        {
            if (edgeCount < edges.Length)
            {
                outward = outward.normalized;
                edges[edgeCount++] = new FloorEdge { Outward = outward, At = Vector3.Dot(place, outward), Height = height, End = floorEnd };
            }
        }

        /// <summary>How high the capsule rests where the way has that length, behind the given point of the route.</summary>
        private float GetRestHeight(float length, int point, out Vector3 place)
        {
            ref readonly FloorPoint from = ref route[point];
            ref readonly FloorPoint to = ref route[point + 1];
            float part = (length - from.Length) / (to.Length - from.Length);
            place = Vector3.Lerp(from.Place, to.Place, part);

            if (float.IsNegativeInfinity(to.Edge))
            {
                return GetRestHeight(place, Mathf.Lerp(from.Height + from.Lift, to.Height + to.Lift, part), to.End.IsKnown ? ref to.End : ref from.End);
            }

            return length < to.Edge ? GetRestHeight(place, from.Height + from.Lift, from.End) : GetRestHeight(place, to.Height + to.Lift, to.End);
        }

        /// <summary>
        /// The same where the floor alone would let it rest at that height: an edge behind may hold it higher up. Beyond the end
        /// of a floor the round bottom sinks in beside it.
        /// </summary>
        private float GetRestHeight(in Vector3 place, float height, in FloorEnd floorEnd)
        {
            float round = Radius + Skin;

            if (floorEnd.IsKnown)
            {
                height += Mathf.Sqrt(round * round - floorEnd.GetSqrBeyond(place, round)) - round;
            }

            for (int i = 0; i < edgeCount; i++)
            {
                ref readonly FloorEdge edge = ref edges[i];

                // The round bottom hangs at most as high as the edge.
                if (edge.Height <= height)
                {
                    continue;
                }

                float aside = Dot(place, edge.Outward) - edge.At;

                // The round passes the edge without a touch. Most edges are sorted out here, before any root.
                float above = height + round - edge.Height;
                above = above > 0f ? above : 0f;
                float left = round * round - aside * aside;

                if (aside <= 0f || left <= above * above)
                {
                    continue;
                }

                left -= edge.End.IsKnown ? edge.End.GetSqrBeyond(place, round) : 0f;

                if (left > above * above)
                {
                    height = edge.Height - round + Mathf.Sqrt(left);
                }
            }

            return height;
        }

        /// <summary>
        /// The least turn from the heading that passes the banks at every place where the floor leaves the plane of the present
        /// ground. Along an even slope the real move slides along the bank by itself and needs no guide.
        /// </summary>
        private bool TryFindTurn(Vector3 heading, float tick, out Vector3 across, out float turn, out int bank, out float at, out Vector3 rest)
        {
            across = default;
            turn = 0f;
            bank = -1;
            at = 0f;
            rest = default;

            if (routeCount < 2)
            {
                return false;
            }

            Vector3 left = Vector3.Cross(Up, heading);
            float end = route[routeCount - 1].Length;
            float atStart = GetRestHeight(0f, 0, out _);
            Vector3 climb = -groundNormal / Vector3.Dot(Up, groundNormal);

            for (int i = 0; i < bankCount; i++)
            {
                Vector3 side = Vector3.Dot(left, banks[i].Out) < 0f ? -left : left;
                float last = Mathf.Min(end, banks[i].End);
                float most = 0f;
                float mostAt = 0f;
                float needed = 0f;
                float neededAt = 0f;

                for (float length = tick; length < last; length += RestStride)
                {
                    float angle = GetTurn(banks[i], heading, side, length, tick, atStart, climb, out bool isEven, out _);

                    if (angle > most && angle <= MaxTurn)
                    {
                        most = angle;
                        mostAt = length;
                    }

                    if (angle > 0f && !isEven)
                    {
                        needed = most;
                        neededAt = mostAt;
                    }
                }

                if (needed <= turn)
                {
                    continue;
                }

                // Between the treads lies a deepest place, where the bank leaves the least room.
                for (float stride = 0.5f * RestStride; stride > 0.1f * RestStride; stride *= 0.5f)
                {
                    float center = neededAt;

                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        float length = center + sign * stride;
                        float angle = length < tick || length >= last ? 0f : GetTurn(banks[i], heading, side, length, tick, atStart, climb, out _, out _);

                        if (angle > needed && angle <= MaxTurn)
                        {
                            needed = angle;
                            neededAt = length;
                        }
                    }
                }

                // The turn itself makes this move shorter, so it may end before the first of these places.
                for (float length = tick - 0.5f * RestStride; length > tick * Mathf.Cos(needed) && length > 0f; length -= 0.5f * RestStride)
                {
                    float angle = GetTurn(banks[i], heading, side, length, tick, atStart, climb, out bool isEven, out _);

                    if (angle > needed && angle <= MaxTurn && !isEven)
                    {
                        needed = angle;
                        neededAt = length;
                    }
                }

                turn = needed;
                across = side;
                bank = i;
                at = neededAt;
                GetTurn(banks[i], heading, side, at, tick, atStart, climb, out _, out rest);
            }

            return bank >= 0;
        }

        /// <summary>
        /// The turn that passes the bank where the way has that length, and where the lower center of the capsule is then. Zero
        /// where none is needed.
        /// </summary>
        private float GetTurn(in Bank bank, in Vector3 heading, in Vector3 side, float length, float tick, float atStart, in Vector3 climb, out bool isEven, out Vector3 passing)
        {
            int point = 0;

            while (length > route[point + 1].Length)
            {
                point++;
            }

            float height = GetRestHeight(length, point, out Vector3 place);
            isEven = true;
            passing = default;

            // Aims at passing the bank, not at grazing it. Not within this very move, or the margin itself would be a push.
            float margin = length > tick ? Skin * (length - tick) / (route[routeCount - 1].Length - tick) : 0f;
            float room = (bank.GetGap(place, height) - margin) / bank.Level;
            float aside = Dot(place, side) - room * Dot(bank.Out, side);

            if (aside < 0f)
            {
                return 0f;
            }

            passing = place - bank.Out * room + Up * height;
            isEven = Mathf.Abs(height - atStart - Dot(place, climb)) <= EvenTolerance;
            return Mathf.Atan2(aside, Dot(place, heading) - room * Dot(bank.Out, heading));
        }

        /// <summary>For what runs dozens of times per tick: Mono takes longer to copy the vectors than to multiply them.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Dot(in Vector3 a, in Vector3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        /// <summary>Whether a capsule at rest there, with its lower center at that place, would really touch such a bank.</summary>
        private bool HasBankAt(Vector3 center, Vector3 normal)
        {
            return TryFindNearestRay(center, -normal, Radius + 4f * Skin, out RaycastHit hit) && !IsWalkable(hit.normal);
        }

        private int CastRay(Vector3 origin, Vector3 direction, float distance)
        {
            if (!MayTouch(origin, origin, 0f, direction * distance))
            {
                return 0;
            }

            int count = physicsScene.Raycast(origin, direction, rayHits, distance, collisionMask, QueryTriggerInteraction.Ignore);

            while (count == rayHits.Length)
            {
                rayHits = new RaycastHit[rayHits.Length * 2];
                count = physicsScene.Raycast(origin, direction, rayHits, distance, collisionMask, QueryTriggerInteraction.Ignore);
            }

            PutInOrder(rayHits, count);
            return count;
        }

        private bool TryFindNearestRay(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
        {
            int count = CastRay(origin, direction, distance);

            for (int i = 0; i < count; i++)
            {
                if (!IsIgnored(rayHits[i].collider))
                {
                    nearest = rayHits[i];
                    return true;
                }
            }

            nearest = default;
            return false;
        }

        /// <summary>
        /// The nearest one first. PhysX lists them in an order that depends on what has happened before, so without this it could matter
        /// which of two that are just as far was there first.
        /// </summary>
        private static void PutInOrder(RaycastHit[] found, int count)
        {
            for (int i = 1; i < count; i++)
            {
                RaycastHit hit = found[i];
                int at = i;

                for (; at > 0 && IsBefore(hit, found[at - 1]); at--)
                {
                    found[at] = found[at - 1];
                }

                found[at] = hit;
            }
        }

        private static bool IsBefore(in RaycastHit a, in RaycastHit b)
        {
            if (!a.distance.Equals(b.distance))
            {
                return a.distance < b.distance;
            }

            int order = Compare(a.normal, b.normal);
            order = order != 0 ? order : Compare(a.point, b.point);
            return order != 0 ? order < 0 : ComesFirst(a.collider, b.collider);
        }

        internal static int Compare(Vector3 p, Vector3 q)
        {
            return !p.x.Equals(q.x) ? p.x.CompareTo(q.x) : !p.y.Equals(q.y) ? p.y.CompareTo(q.y) : p.z.CompareTo(q.z);
        }

        /// <summary>
        /// Of two that feel the same. On which of them the character stands still matters: rather on a platform. Only two in the same place go by
        /// when they were made.
        /// </summary>
        private static bool ComesFirst(Collider a, Collider b)
        {
            MovingPlatform platform = MovingPlatform.Find(a);
            MovingPlatform other = MovingPlatform.Find(b);

            if (platform != other)
            {
                int order = platform == null ? 1 : other == null ? -1 : platform.CompareTo(other);

                if (order != 0)
                {
                    return order < 0;
                }
            }

            GetPhysicsPose(a, out Vector3 position, out Quaternion rotation, out Vector3 scale);
            GetPhysicsPose(b, out Vector3 otherPosition, out Quaternion otherRotation, out Vector3 otherScale);
            int byPlace = Compare(position, otherPosition);
            byPlace = byPlace != 0 ? byPlace : Compare(rotation * Vector3.right, otherRotation * Vector3.right);
            byPlace = byPlace != 0 ? byPlace : Compare(rotation * Vector3.up, otherRotation * Vector3.up);
            byPlace = byPlace != 0 ? byPlace : Compare(scale, otherScale);
            byPlace = byPlace != 0 ? byPlace : CompareShapes(a, b);
            return byPlace != 0 ? byPlace < 0 : a.GetInstanceID() < b.GetInstanceID();
        }

        /// <summary>By what they are built like. Not by their bounds: those hang in the last digits on how the body has turned before.</summary>
        private static int CompareShapes(Collider a, Collider b)
        {
            GetShape(a, out int kind, out Vector3 center, out Vector3 size, out Vector3 more);
            GetShape(b, out int otherKind, out Vector3 otherCenter, out Vector3 otherSize, out Vector3 otherMore);
            int order = kind.CompareTo(otherKind);
            order = order != 0 ? order : Compare(center, otherCenter);
            order = order != 0 ? order : Compare(size, otherSize);
            order = order != 0 ? order : Compare(more, otherMore);
            return order != 0 || a is not MeshCollider first || b is not MeshCollider second ? order : MeshContent.Compare(first.sharedMesh, second.sharedMesh);
        }

        private static void GetShape(Collider other, out int kind, out Vector3 center, out Vector3 size, out Vector3 more)
        {
            (kind, center, size, more) = other switch
            {
                BoxCollider box => (0, box.center, box.size, Vector3.zero),
                SphereCollider sphere => (1, sphere.center, sphere.radius * Vector3.one, Vector3.zero),
                CapsuleCollider capsule => (2, capsule.center, new Vector3(capsule.radius, capsule.height, capsule.direction), Vector3.zero),
                MeshCollider { sharedMesh: { } mesh } own when mesh != null => (3, mesh.bounds.center, mesh.bounds.size, new Vector3(mesh.vertexCount, own.convex ? 1f : 0f, 0f)),
                _ => (4, Vector3.zero, other.bounds.size, Vector3.zero),
            };
        }

        /// <summary>
        /// Casts the capsule together with its skin, which is exact however flat the way leads to a surface. One that is already
        /// closer than its skin counts when the bare capsule would meet it within <paramref name="reach"/> after the move.
        /// </summary>
        private bool FindContactWithSkin(Vector3 position, Vector3 direction, float distance, float reach, out Contact contact)
        {
            contact = default;
            contact.Distance = float.PositiveInfinity;
            bool hasWornSkin = false;

            // Searched a little farther, as the margin left out is crossed at the same flat angle.
            int count = Cast(position, direction, distance + 4f * Skin, Skin - ContactMargin);

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];

                if (IsIgnored(hit.collider))
                {
                    continue;
                }

                Contact candidate;

                if (hit.distance > 0f)
                {
                    candidate = GetContact(hit, direction, ContactMargin);
                }
                else if (!IsConvex(hit.collider))
                {
                    hasWornSkin = true;
                    continue;
                }
                else if (!TryGetNearContact(hit.collider, position, direction, distance + reach, out candidate))
                {
                    continue;
                }

                if (candidate.Distance < contact.Distance)
                {
                    contact = candidate;
                }
            }

            // Only for what the capsule is that close to. It must neither hide other surfaces nor add those the skin has not met.
            count = hasWornSkin ? Cast(position, direction, distance + reach) : 0;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];

                if (IsIgnored(hit.collider) || IsConvex(hit.collider))
                {
                    continue;
                }

                if (hit.distance <= 0f)
                {
                    return FindContact(position, direction, distance, out contact);
                }

                Contact candidate = GetContact(hit, direction, Skin);

                if (candidate.Distance < contact.Distance && ComputePenetration(position, hit.collider, Skin, out _, out _))
                {
                    contact = candidate;
                }
            }

            return contact.Collider != null;
        }

        /// <summary><paramref name="gap"/> is what the capsule that was cast lacks to the skin.</summary>
        private static Contact GetContact(in RaycastHit hit, Vector3 direction, float gap)
        {
            float approach = Mathf.Max(-Vector3.Dot(direction, hit.normal), PlaneTolerance);
            return new Contact
            {
                Collider = hit.collider,
                Normal = hit.normal,
                Distance = Mathf.Max(0f, hit.distance - gap / approach),
                Point = hit.point,
                HasPoint = true,
                Within = Mathf.Max(0f, gap / approach - hit.distance),
            };
        }

        /// <summary>Slides down along the steep faces in the way, as gravity would, to reach walkable ground within that drop.</summary>
        private bool TryDescendAlongObstructions(float maxDrop, in Contact initialBlocker, out Vector3 landed, out Vector3 normal, out Vector3 firstBank, out Collider support)
        {
            support = null;
            landed = Position;
            normal = Up;
            Vector3 candidate = Position - Up * initialBlocker.Distance;
            float startHeight = Vector3.Dot(Position, Up);
            firstBank = initialBlocker.Normal;
            snapPlanes[0] = initialBlocker.Normal;

            for (int count = 1; TryGetDescentDirection(count, out Vector3 direction);)
            {
                float remainingDrop = maxDrop - (startHeight - Vector3.Dot(candidate, Up));

                if (remainingDrop <= MinMove
                    || !FindContactWithSkin(candidate, direction, remainingDrop / -Vector3.Dot(direction, Up), 40f * Skin, out Contact contact))
                {
                    return false;
                }

                candidate += direction * contact.Distance;

                if (startHeight - Vector3.Dot(candidate, Up) > maxDrop + ContactMargin)
                {
                    return false;
                }

                Contact reached = contact;
                reached.Distance = 0f;

                if (IsGroundAt(candidate, ref reached, out normal))
                {
                    landed = candidate;
                    support = reached.Collider;
                    return true;
                }

                if (FindGroundAt(candidate, GroundTolerance, out Contact beside, out Vector3 besideNormal, out _))
                {
                    Vector3 settled = candidate - Up * beside.Distance;

                    if (startHeight - Vector3.Dot(settled, Up) <= maxDrop + ContactMargin)
                    {
                        landed = settled;
                        normal = besideNormal;
                        support = beside.Collider;
                        return true;
                    }
                }

                if (count == snapPlanes.Length)
                {
                    return false;
                }

                snapPlanes[count++] = reached.Normal;
            }

            return false;
        }

        private bool TryGetDescentDirection(int count, out Vector3 direction)
        {
            direction = ClipToPlanes(-Up, snapPlanes, count);
            float size = direction.magnitude;
            direction /= Mathf.Max(size, PlaneTolerance);
            return size > MinDescent;
        }

        private bool TryLand(in Contact contact, Vector3 remaining)
        {
            Vector3 normal = contact.Normal;

            if (!KeepsGround)
            {
                return false;
            }

            // The character has already moved up to it.
            Contact reached = contact;
            reached.Distance = 0f;

            // Already on the ground, an edge is there to step up, also where the ground leads down.
            bool isGround = (IsWalkable(normal) && !IsInsideSteepFace(contact, out _))
                || (!grounded && Vector3.Dot(remaining, Up) < 0f && IsGround(reached, out normal));

            // Only the carry can bring a character that moves away from the ground down onto it. That is no landing.
            if (!isGround || IsLeavingGround(resolvedVelocity, normal))
            {
                return false;
            }

            grounded = true;
            touchedGround = contact.Collider;
            hasGroundLeft = false;
            groundNormal = normal;
            groundOffset = GetGroundOffset(contact);

            for (int i = 0; i < planeCount; i++)
            {
                planes[i] = FlattenObstruction(planes[i]);
            }

            return true;
        }

        private float GetGroundOffset(in Contact ground)
        {
            return ground.HasPoint ? Vector3.Dot(ground.Point - GetFoot(Position), Up) : -Skin;
        }

        /// <summary>The height of the ground right in front of what is in the way, above the foot.</summary>
        private float GetFloorOffset(in Contact riser)
        {
            Vector3 away = Vector3.ProjectOnPlane(riser.Normal, Up).normalized;
            Vector3 face = riser.HasPoint ? riser.Point : Position - capOffset - away * (Radius + Skin);

            if (!TryFindNearestRay(face + (away + Up) * LedgeProbe, -Up, 2f * (Radius + stepHeight), out RaycastHit floor) || !IsWalkable(floor.normal)
                || Mathf.Min(Vector3.Dot(groundNormal, Up), Vector3.Dot(floor.normal, Up)) > 0.9999f)
            {
                return groundOffset;
            }

            // Back over the little way the ray was away from it.
            return Vector3.Dot(floor.point - GetFoot(Position), Up) + LedgeProbe * Vector3.Dot(away, floor.normal) / Vector3.Dot(Up, floor.normal);
        }

        private void ApplyGroundContact()
        {
            bool movesIntoGround = Vector3.Dot(resolvedVelocity, groundNormal) < 0f;

            // Upward too: where the ground rises at least as fast, that speed has no effect and must not linger.
            resolvedVelocity = Vector3.ProjectOnPlane(resolvedVelocity, Up);
            sideVelocity = Vector3.ProjectOnPlane(sideVelocity, Up);
            fullVelocity = fullVelocity == Vector3.zero ? Vector3.zero : Vector3.ProjectOnPlane(fullVelocity, Up);
            ClipVelocities();

            // Walkable ground only obstructs an intent that points down into it, not one that can follow the slope.
            if (movesIntoGround && Vector3.Dot(trackedIntent, Up) < -ObstructionTolerance && Vector3.Dot(trackedIntent, groundNormal) < -ObstructionTolerance)
            {
                intentBlocked = true;
            }
        }

        private void AddObstruction(Vector3 normal)
        {
            // A ceiling stops an upward intent, also where it acts as a wall for walking.
            bool isCeilingAhead = Vector3.Dot(normal, Up) < 0f && Vector3.Dot(trackedIntent, Up) > ObstructionTolerance && IsInTheWayOfIntent(normal);

            if (grounded)
            {
                normal = FlattenObstruction(normal);
            }

            intentBlocked |= isCeilingAhead || IsInTheWayOfIntent(normal);
            planes[planeCount++] = normal;
            ClipVelocities();
        }

        /// <summary>Ask before the velocity is clipped by it. What has turned the velocity before counts: one wall may lead into another.</summary>
        private bool IsInTheWayOfIntent(Vector3 normal)
        {
            Vector3 velocity = fullVelocity == Vector3.zero ? resolvedVelocity : fullVelocity;
            return Vector3.Dot(trackedIntent, normal) < -ObstructionTolerance && (!needsOwnWay || Vector3.Dot(velocity, normal) < -SpeedTolerance);
        }

        /// <summary>
        /// While grounded a steep surface acts as a vertical wall, so it neither lifts nor presses down the character. The
        /// wall stands on the line where the surface meets the ground: on a slope, that is not the surface's own heading.
        /// </summary>
        private Vector3 FlattenObstruction(Vector3 normal)
        {
            Vector3 horizontal = normal - groundNormal * (Vector3.Dot(normal, Up) / Vector3.Dot(groundNormal, Up));

            // Little is left below a ceiling that comes down gently, so rounding errors would tilt the wall.
            horizontal = Vector3.ProjectOnPlane(horizontal, Up);

            // A ceiling parallel to the ground meets it nowhere.
            return horizontal.magnitude > PlaneTolerance ? horizontal.normalized : normal;
        }

        /// <summary>
        /// The round edge of a step, followed as a plane, leads higher than the edge itself. What hangs low above it, like a lintel,
        /// may still leave the way free lower down: then the character goes back down onto the ground, straight down.
        /// </summary>
        /// <param name="lifted">How high the character would be without its climb. What carries it up is no climb.</param>
        private bool TryPassBelow(in Contact contact, float lifted, ref Vector3 remaining)
        {
            float climbed = Vector3.Dot(Position, Up) - lifted;
            bool isOverhead = Vector3.Dot(contact.Normal, Up) < -PlaneTolerance || (contact.HasPoint && Vector3.Dot(contact.Point - Position - capOffset, Up) > 0f);

            if (!isOverhead || climbed <= Skin || Vector3.ProjectOnPlane(remaining, Up).magnitude <= MinMove
                || !FindGroundAt(Position, climbed, out Contact ground, out Vector3 normal, out _) || ground.Distance <= Skin)
            {
                return false;
            }

            Position -= Up * ground.Distance;
            snapped -= Up * ground.Distance;
            groundNormal = normal;
            groundOffset = GetGroundOffset(ground);
            remaining = FollowGround(Vector3.ProjectOnPlane(remaining, Up));
            return true;
        }

        /// <summary>
        /// Halfway up the edge of a step, a wall that leans over the character may push it back by more than the walk leads on along the
        /// edge. It climbs the rest of the step at once then.
        /// </summary>
        private bool TryStepOn(in Contact wall, in Contact edge, ref Vector3 remaining, ref Vector3 withoutClimb)
        {
            return Vector3.Dot(wall.Normal, Up) < -PlaneTolerance && Vector3.Dot(edge.Normal, Up) < 1f - PlaneTolerance
                && TryStepUp(edge, ref remaining, ref withoutClimb);
        }

        private bool TryStepUp(in Contact riser, ref Vector3 remaining, ref Vector3 withoutClimb)
        {
            Vector3 forward = Vector3.ProjectOnPlane(remaining, Up);
            float forwardDistance = forward.magnitude;

            if (forwardDistance < MinStepProgress)
            {
                return remaining.magnitude < MinStepProgress && TryStopAtStep(riser, ref remaining, ref withoutClimb);
            }

            WayUp wayUp = GetWayUp(riser, GetHeightForStep(riser, out Vector3 foot));
            Vector3 direction = forward / forwardDistance;
            float progress = GetWayOverStep(riser, wayUp, direction, forwardDistance, out float raise, out Contact wall);
            bool isAlongWall = progress < MinStepProgress;

            if (isAlongWall && !TryTurnAlong(wall, wayUp, riser, ref forward, ref direction, ref forwardDistance, ref progress, ref raise))
            {
                return false;
            }


            for (int attempt = 0; attempt < MaxStepAttempts && progress >= MinStepProgress; attempt++, progress *= 0.5f)
            {
                // With the skin: a slow move touches the edge of the step only just, far up on the side of the round bottom.
                bool isLanding = FindLanding(wayUp, raise, direction * progress, out Contact landing);

                if (isLanding && !isAlongWall && Vector3.Dot(landing.Normal, Up) > PlaneTolerance && IsLeaningWall(landing, GetOnWayUp(wayUp, raise - landing.Distance) + direction * progress))
                {
                    // Higher up, a wall that leans away was out of reach.
                    isAlongWall = true;
                    wall = landing;

                    if (!TryTurnAlong(wall, wayUp, riser, ref forward, ref direction, ref forwardDistance, ref progress, ref raise))
                    {
                        return false;
                    }

                    isLanding = FindLanding(wayUp, raise, direction * progress, out landing);
                }

                float into = -Vector3.Dot(direction, riser.Normal);

                if (!isLanding)
                {
                    // Back on the floor: past a narrow step, or still in front of a wall.
                    if (progress * into <= 2f * Skin)
                    {
                        return forwardDistance <= 2f * Skin && TryStopAtStep(riser, ref remaining, ref withoutClimb);
                    }

                    continue;
                }

                // Too high may be the step after this one, when a fast move leads past both.
                if (!IsOnStep(landing, foot, out Vector3 normal))
                {
                    continue;
                }

                if (isAlongWall)
                {
                    AddContact(wall);
                    AddObstruction(wall.Normal);
                }

                Position = GetOnWayUp(wayUp, raise - landing.Distance) + direction * progress;
                groundNormal = normal;
                groundOffset = GetGroundOffset(landing);
                remaining = forward - direction * progress;
                withoutClimb = Vector3.ProjectOnPlane(withoutClimb, Up) * (1f - progress / forwardDistance);
                timeLeft *= 1f - progress / forwardDistance;
                return true;
            }

            return false;
        }

        /// <summary>Held by what stands beside the step, like the wall of a staircase. The step may still be climbed along it.</summary>
        private bool TryTurnAlong(in Contact wall, in WayUp wayUp, in Contact riser, ref Vector3 forward, ref Vector3 direction, ref float distance, ref float progress, ref float raise)
        {
            if (IsWalkable(wall.Normal))
            {
                return false;
            }

            forward = Vector3.ProjectOnPlane(forward, Vector3.ProjectOnPlane(wall.Normal, Up));
            distance = forward.magnitude;

            if (distance < MinStepProgress || Vector3.Dot(forward, riser.Normal) > -PlaneTolerance * distance)
            {
                return false;
            }

            direction = forward / distance;
            progress = GetWayOverStep(riser, wayUp, direction, distance, out raise, out _);
            return true;
        }

        /// <summary>
        /// How far the character gets above a step. Something low may hang right above it, like the lintel of a door:
        /// then it is raised no more than the way up the step takes, and passes below.
        /// </summary>
        private float GetWayOverStep(in Contact riser, in WayUp wayUp, Vector3 direction, float distance, out float raise, out Contact wall)
        {
            raise = wayUp.Height;

            if (!FindContact(GetOnWayUp(wayUp, raise), direction, distance, out wall))
            {
                return distance;
            }

            float low = GetRaiseOver(Position, riser, direction * distance);
            bool isOverhead = Vector3.Dot(wall.Normal, Up) < -PlaneTolerance
                || (wall.HasPoint && Vector3.Dot(wall.Point - GetFoot(Position), Up) > low + Height - ContactMargin);

            if (!isOverhead || low >= raise || IsInsideSteepFace(riser, out _))
            {
                return wall.Distance;
            }

            float progress = FindContact(GetOnWayUp(wayUp, low), direction, distance, out Contact below) ? below.Distance : distance;

            if (progress <= wall.Distance)
            {
                return wall.Distance;
            }

            raise = low;
            wall = below;
            return progress;
        }

        /// <summary>How high up a step may be from here.</summary>
        /// <param name="foot">The floor in front of the step, which its height counts from.</param>
        private float GetHeightForStep(in Contact riser, out Vector3 foot)
        {
            // The step counts from the floor in front of it. Running up a slope, the round bottom is still lower than that.
            foot = GetFoot(Position) + Up * (GetFloorOffset(riser) + Skin);
            return stepHeight + Mathf.Max(0f, Vector3.Dot(foot - GetFoot(Position), Up));
        }

        /// <summary>How the character gets up from here, no higher than <paramref name="height"/>.</summary>
        private WayUp GetWayUp(in Contact riser, float height)
        {
            WayUp wayUp = new() { From = height, Height = height };

            if (!FindContact(Position, Up, height, out Contact ceiling))
            {
                return wayUp;
            }

            wayUp.From = wayUp.Height = ceiling.Distance;

            // What is to be climbed does not lead up itself.
            if ((ceiling.Collider == riser.Collider && Vector3.Dot(ceiling.Normal, riser.Normal) > 1f - PlaneTolerance) || !IsLeaningWall(ceiling, Position + Up * ceiling.Distance))
            {
                return wayUp;
            }

            float slope = Vector3.Dot(ceiling.Normal, Up);
            Vector3 outward = ceiling.Normal - Up * slope;
            wayUp.Aside = outward * (-slope / outward.sqrMagnitude);
            Vector3 way = (Up + wayUp.Aside) * (height - wayUp.From);
            float length = way.magnitude;
            wayUp.Height = length > MinMove && FindContact(Position + Up * wayUp.From, way / length, length, out Contact stop)
                ? wayUp.From + (height - wayUp.From) * stop.Distance / length : height;
            return wayUp;
        }

        private Vector3 GetOnWayUp(in WayUp wayUp, float height)
        {
            return Position + Up * height + wayUp.Aside * Mathf.Max(0f, height - wayUp.From);
        }

        /// <summary>
        /// What the character comes down on, back the way it got up, after it has gone some way at that height.
        /// Its distance is told as a height. False when it gets all the way down.
        /// </summary>
        private bool FindLanding(in WayUp wayUp, float raise, Vector3 forward, out Contact landing)
        {
            float leaning = wayUp.Aside == Vector3.zero ? 0f : Mathf.Max(0f, raise - wayUp.From);

            if (leaning > MinMove)
            {
                Vector3 way = Up + wayUp.Aside;
                float length = way.magnitude;

                if (FindContactWithSkin(GetOnWayUp(wayUp, raise) + forward, -way / length, leaning * length, Skin, out landing) && landing.Distance < leaning * length)
                {
                    landing.Distance /= length;
                    return true;
                }

                raise = wayUp.From;
            }

            bool isFound = FindContactWithSkin(GetOnWayUp(wayUp, raise) + forward, -Up, raise, Skin, out landing) && landing.Distance < raise;
            landing.Distance += leaning;
            return isFound;
        }

        /// <summary>Whether a face goes on above and below where the capsule meets it, and leans no more than a wall may.</summary>
        private bool IsLeaningWall(in Contact contact, Vector3 position)
        {
            Vector3 normal = contact.Normal;
            float slope = Vector3.Dot(normal, Up);

            if (slope == 0f || Mathf.Abs(slope) > MaxWallLean)
            {
                return false;
            }

            // Where they overlap already, the point is not told.
            Vector3 point = contact.HasPoint ? contact.Point : position + (slope > 0f ? -capOffset : capOffset) - normal * Radius;
            Vector3 along = (Up - normal * slope).normalized * LedgeProbe;
            return IsFaceAt(contact, point + along) && IsFaceAt(contact, point - along);
        }

        private static bool IsFaceAt(in Contact contact, Vector3 point)
        {
            return contact.Collider.Raycast(new Ray(point + contact.Normal * LedgeProbe, -contact.Normal), out RaycastHit hit, 2f * LedgeProbe)
                && Vector3.Dot(hit.normal, contact.Normal) > MinFaceAgreement;
        }

        private bool IsOnStep(in Contact landing, Vector3 foot, out Vector3 normal)
        {
            normal = landing.Normal;
            return (!landing.HasPoint || Vector3.Dot(landing.Point - foot, Up) <= stepHeight - Skin + ContactMargin)
                && ((IsWalkable(normal) && !IsInsideSteepFace(landing, out _)) || IsWalkableLedge(landing, foot, out normal));
        }

        /// <summary>
        /// A step that is reached with the very end of a move is not in the way: the next move climbs it. Only for a character
        /// that comes from farther off, or one that cannot climb it would never be told.
        /// </summary>
        private bool TryStopAtStep(in Contact riser, ref Vector3 remaining, ref Vector3 withoutClimb)
        {
            if (riser.Distance <= ContactMargin)
            {
                return false;
            }

            Vector3 into = -Vector3.ProjectOnPlane(riser.Normal, Up).normalized;
            WayUp wayUp = GetWayUp(riser, GetHeightForStep(riser, out Vector3 foot));

            if (into == Vector3.zero)
            {
                return false;
            }

            Vector3 trial = into * 3f * Skin;

            if (GetWayOverStep(riser, wayUp, into, 3f * Skin, out float raise, out Contact wall) < 3f * Skin)
            {
                // Beside a wall, the step may still be climbed along it, see TryStepUp.
                Vector3 along = IsWalkable(wall.Normal) ? Vector3.zero : Vector3.ProjectOnPlane(into, FlattenObstruction(wall.Normal)).normalized;
                float share = Vector3.Dot(along, into);

                if (share * Radius <= 3f * Skin)
                {
                    return false;
                }

                trial = along * (3f * Skin / share);

                if (GetWayOverStep(riser, wayUp, along, trial.magnitude, out raise, out _) < trial.magnitude)
                {
                    return false;
                }
            }

            if (!FindLanding(wayUp, raise, trial, out Contact landing) || !IsOnStep(landing, foot, out _))
            {
                return false;
            }

            remaining = withoutClimb = Vector3.zero;
            return true;
        }

        /// <summary>
        /// Removes the parts of a displacement that known walls and ground do not allow. What a wall takes away from a walk
        /// takes its climb along, or the rest would lead up off the slope. The height of the carry stays.
        /// </summary>
        private Vector3 Constrain(Vector3 displacement, ref Vector3 withoutClimb)
        {
            Vector3 clipped = ClipToPlanes(displacement);

            if (grounded)
            {
                withoutClimb = ClipToPlanes(withoutClimb);
                float height = Vector3.Dot(withoutClimb, Up) + GetClimb(withoutClimb);
                height = hasGroundLeft ? height : Mathf.Max(height, GetClimb(clipped));
                Vector3 following = Vector3.ProjectOnPlane(clipped, Up) + Up * height;
                clipped = IsAllowedByPlanes(following, displacement.magnitude) ? following : clipped;
            }

            displacement = clipped;

            if (grounded && !hasGroundLeft && Vector3.Dot(displacement, groundNormal) < 0f)
            {
                displacement = FollowGround(displacement);
            }

            return IsAllowedByPlanes(displacement, displacement.magnitude) ? displacement : Vector3.zero;
        }

        /// <summary>Keeps the horizontal distance on slopes. How fast to run there is up to the caller.</summary>
        private Vector3 FollowGround(Vector3 displacement)
        {
            return Vector3.ProjectOnPlane(displacement, Up) + Up * GetClimb(displacement);
        }

        private float GetClimb(Vector3 displacement)
        {
            return -Vector3.Dot(Vector3.ProjectOnPlane(displacement, Up), groundNormal) / Vector3.Dot(Up, groundNormal);
        }

        private void ClipVelocities()
        {
            // In a short last tick of a phase a push may have turned the velocity round, but not this one.
            fullVelocity = fullVelocity == Vector3.zero ? Vector3.zero : ClipToPlanes(fullVelocity);

            // The carry may have hit a surface that the velocity itself does not move into.
            if (IsAllowedByPlanes(resolvedVelocity, 0f))
            {
                return;
            }

            resolvedVelocity = ClipToPlanes(resolvedVelocity);
            sideVelocity = ClipToPlanes(sideVelocity);
        }

        /// <summary>Removes what points into the surfaces that the last move has hit.</summary>
        internal Vector3 ClipToPlanes(Vector3 vector)
        {
            return ClipToPlanes(vector, planes, planeCount);
        }

        private static Vector3 ClipToPlanes(Vector3 vector, Vector3[] clipPlanes, int count)
        {
            float scale = vector.magnitude;

            // No tolerance here: even a tiny part left pointing into a wall hits it again and stops all movement.
            if (IsAllowedByPlanes(vector, 0f, clipPlanes, count))
            {
                return vector;
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 clipped = Vector3.ProjectOnPlane(vector, clipPlanes[i]);

                if (Vector3.Dot(vector, clipPlanes[i]) < 0f && IsAllowedByPlanes(clipped, scale, clipPlanes, count))
                {
                    return clipped;
                }
            }

            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    Vector3 alongCrease = Vector3.Project(vector, Vector3.Cross(clipPlanes[i], clipPlanes[j]));

                    if (IsAllowedByPlanes(alongCrease, scale, clipPlanes, count))
                    {
                        return alongCrease;
                    }
                }
            }

            return Vector3.zero;
        }

        // The tolerance is relative to the unclipped length, so it fits velocities and displacements alike.
        private bool IsAllowedByPlanes(Vector3 vector, float scale)
        {
            return IsAllowedByPlanes(vector, scale, planes, planeCount);
        }

        private static bool IsAllowedByPlanes(Vector3 vector, float scale, Vector3[] clipPlanes, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (Vector3.Dot(vector, clipPlanes[i]) < -PlaneTolerance * scale)
                {
                    return false;
                }
            }

            return true;
        }

        internal bool IsLeavingGround(Vector3 velocity, Vector3 normal)
        {
            return Vector3.Dot(velocity, Up) > PlaneTolerance && Vector3.Dot(velocity, normal) > PlaneTolerance;
        }

        internal Vector3 RemoveDownward(Vector3 velocity)
        {
            return velocity - Up * Mathf.Min(0f, Vector3.Dot(velocity, Up));
        }

        private Vector3 GetFoot(Vector3 position)
        {
            return position - Up * (Height * 0.5f);
        }

        internal bool IsWalkable(Vector3 normal)
        {
            return Vector3.Dot(normal, Up) >= minWalkableDot;
        }

        private bool FindGround(out Contact contact, out Vector3 normal)
        {
            if (IsGroundKnownHere(false))
            {
                contact = knownGround;
                normal = knownNormal;
                WayToGround = contact.Distance - contact.Within;
                FindBearer(knownSupport, contact);
                return knownSupport;
            }

            bool isMet = FindGroundAt(Position, GroundTolerance, out contact, out normal, out Contact blocker);
            bool supported = isMet;

            if (!supported)
            {
                contact = default;
                supported = TrySettle(blocker, out _, out normal, out _, out contact.Collider);
                contact.Normal = normal;
            }

            WayToGround = contact.Distance - contact.Within;
            KnowGround(supported, isMet, contact, normal);
            FindBearer(supported, contact);
            return supported;
        }

        private void FindBearer(bool supported, in Contact ground)
        {
            if (!supported || ReferenceEquals(ground.Collider, StandsOn))
            {
                bearer = supported ? StandsOn : null;
                isBearerKnown = false;
            }
            else if (!isBearerKnown || !ReferenceEquals(bearerFor, StandsOn))
            {
                bearer = GetBearer(ground);
                bearerFor = StandsOn;
                isBearerKnown = isGroundKnown;
            }
        }

        /// <summary>
        /// Of all the ground at the same height as the highest one: what it has stood on, or else another part of the same platform, or else the
        /// same of what it stood on when the tick began, or else the one that comes first by where it is. The queries tell of one or the other,
        /// whichever rounding makes a little nearer.
        /// </summary>
        private Collider GetBearer(in Contact ground)
        {
            int count = Cast(Position + Up * Skin, -Up, GroundTolerance + 2f * Skin, Skin - ContactMargin);
            int others = 0;

            for (int i = 0; i < count; i++)
            {
                others += IsIgnored(hits[i].collider) || ReferenceEquals(hits[i].collider, ground.Collider) ? 0 : 1;
            }

            if (others == 0)
            {
                return ground.Collider;
            }

            float height = ground.Distance;

            // First how high the highest is, as what is at the same height as that must not depend on which one comes first here.
            for (int i = 0; i < count; i++)
            {
                if (TryMeasureGround(hits[i], out _, out float down))
                {
                    height = Mathf.Min(height, down);
                }
            }

            Component owner = MovingPlatform.GetOwner(StandsOn);
            Component ownerBefore = MovingPlatform.GetOwner(stoodOn);
            Collider best = null;
            int bestRank = -1;

            for (int i = 0; i < count; i++)
            {
                if (!TryMeasureGround(hits[i], out Collider found, out float down) || down > height + SameHeight)
                {
                    continue;
                }

                Component ownerOfFound = MovingPlatform.GetOwner(found);
                int rank = ReferenceEquals(found, StandsOn) ? 4 : ownerOfFound is not null && ReferenceEquals(ownerOfFound, owner) ? 3
                    : ReferenceEquals(found, stoodOn) ? 2 : ownerOfFound is not null && ReferenceEquals(ownerOfFound, ownerBefore) ? 1 : 0;

                if (rank > bestRank || (rank == bestRank && ComesFirst(found, best)))
                {
                    (best, bestRank) = (found, rank);
                }
            }

            return best is not null ? best : ground.Collider;
        }

        /// <param name="down">How far it is to it. Not cut off at zero: what is a little higher bears the character alone.</param>
        private bool TryMeasureGround(in RaycastHit hit, out Collider ground, out float down)
        {
            ground = null;
            Contact contact;
            down = 0f;

            if (IsIgnored(hit.collider))
            {
                return false;
            }

            if (hit.distance > 0f)
            {
                down = hit.distance - Skin - ContactMargin / Mathf.Max(Vector3.Dot(hit.normal, Up), PlaneTolerance);
                contact = new Contact { Collider = hit.collider, Normal = hit.normal, Distance = Mathf.Max(0f, down), Point = hit.point, HasPoint = true };
            }
            else if (TryMeasureWayDownAt(Position, hit.collider, GroundTolerance, out contact) && contact.Collider != null)
            {
                down = contact.Distance;
            }
            else
            {
                return false;
            }

            ground = contact.Collider;
            return IsGroundAt(Position, ref contact, out _);
        }

        /// <summary>What the character stands on next to the platform at the end of its way, told as if that were here.</summary>
        private bool FindGroundAtEnd(Vector3 place, Vector3 turnToCome, out Contact contact, out Vector3 normal)
        {
            Vector3 here = Position;
            Position = place + LeanOver(turnToCome);
            bool isFound = FindGround(out contact, out normal);
            Quaternion back = ToRotation(-turnToCome);
            contact.Point = here + back * (contact.Point - Position);
            normal = back * normal;
            Position = here;
            StandUpright();
            return isFound;
        }

        private void KnowGround(bool supported, bool isMet, in Contact contact, Vector3 normal)
        {
            // Only with everything that is there.
            isGroundKnown = carrierFilter == CarrierFilter.None && frameFilter == FrameFilter.None;
            isBearerKnown = false;
            knownSupport = supported;
            isKnownGroundMet = isMet;
            knownPlace = Position;
            knownGround = contact;
            knownNormal = normal;
        }

        /// <summary>
        /// A steep face may hold the capsule up a little. That counts as standing only where it can slide down to the ground, and
        /// then the snap takes it there at once. So the way must not lead far aside: that has to stay invisible.
        /// </summary>
        private bool TrySettle(in Contact blocker, out Vector3 landed, out Vector3 normal, out Vector3 bankNormal, out Collider support)
        {
            landed = Position;
            normal = Up;
            bankNormal = Vector3.zero;
            support = null;

            if (blocker.Collider == null || !IsSteepBank(blocker.Normal))
            {
                return false;
            }

            return (TryDescendAlongObstructions(GroundTolerance, blocker, out landed, out normal, out bankNormal, out support)
                    && Vector3.ProjectOnPlane(landed - Position, Up).sqrMagnitude <= GroundTolerance * GroundTolerance)
                || TryPressDown(blocker, out landed, out normal, out bankNormal, out support);
        }

        /// <summary>
        /// Straight down, where only the skin rests on the steep faces: between several of them, or where the way along them leads
        /// too far aside. They may take up some of the skin, as long as the bare capsule stays free of them.
        /// </summary>
        private bool TryPressDown(in Contact blocker, out Vector3 landed, out Vector3 normal, out Vector3 bankNormal, out Collider support)
        {
            landed = Position;
            normal = Up;
            bankNormal = blocker.Normal;
            support = null;
            Vector3 center = Position - capOffset;
            float reach = Radius + Skin;

            // A ray, as a cast of the capsule may be told of the banks only. The round touches a slope beside its lowest point.
            if (!TryFindNearestRay(center, -Up, reach / minWalkableDot + GroundTolerance, out RaycastHit ground) || !IsWalkable(ground.normal))
            {
                return false;
            }

            float drop = Mathf.Max(0f, (Vector3.Dot(center - ground.point, ground.normal) - reach) / Vector3.Dot(ground.normal, Up));

            if (drop > GroundTolerance
                || !TryFindNearestRay(center - Up * drop, -ground.normal, reach + ContactMargin, out RaycastHit touched) || !IsSameFace(touched, ground))
            {
                return false;
            }

            landed -= Up * drop;

            // More than what counts as touching, or the steep faces would push the character back up.
            if (!IsFree(landed, 2f * ContactMargin))
            {
                return false;
            }

            normal = ground.normal;
            support = touched.collider;
            return true;
        }

        /// <summary>Whether nothing is closer than the margin.</summary>
        private bool IsFree(Vector3 position, float margin)
        {
            int count = Overlap(position, margin);

            for (int i = 0; i < count; i++)
            {
                if (ComputePenetration(position, overlaps[i], margin, out _, out _))
                {
                    return false;
                }
            }

            return true;
        }

        private bool FindGroundAt(Vector3 probePos, float distance, out Contact contact, out Vector3 normal, out Contact blocker)
        {
            blocker = default;

            if (TryFindGroundInRoom(probePos, distance, out contact, out normal, out bool isInRoom))
            {
                return isInRoom;
            }

            if (TryFindGroundWithSkinAt(probePos, Skin, distance, out contact, out normal, out bool isGround, out blocker))
            {
                return isGround;
            }

            if (TryFindGroundWithSkinAt(probePos, Skin - ContactMargin, distance, out contact, out normal, out isGround, out blocker))
            {
                return isGround;
            }

            if (!FindContact(probePos, -Up, distance, out contact))
            {
                return false;
            }

            bool isFirstGround = IsGroundAt(probePos, ref contact, out normal);
            blocker = contact;
            return isFirstGround || FindGroundBesideAt(probePos, distance, ref contact, ref normal);
        }

        /// <summary>
        /// At the foot of a steep slope the slope and the floor stop the capsule at the same distance, and either may be
        /// reported. Looks for ground that is reached together with the steep contact, which still limits the distance.
        /// </summary>
        private bool FindGroundBesideAt(Vector3 probePos, float distance, ref Contact contact, ref Vector3 normal)
        {
            float limit = contact.Distance;
            float nearest = limit + ContactMargin;
            bool found = false;
            int count = Cast(probePos, -Up, distance + Skin);

            for (int i = 0; i < count; i++)
            {
                if (!TryGetContact(hits[i], probePos, -Up, distance + Skin, out Contact candidate) || candidate.Distance >= nearest)
                {
                    continue;
                }

                if (IsGroundAt(probePos, ref candidate, out Vector3 candidateNormal))
                {
                    found = true;
                    nearest = candidate.Distance;
                    normal = candidateNormal;
                    contact = candidate;
                    contact.Distance = Mathf.Min(nearest, limit);
                }
            }

            // PhysX returns at most one hit per collider: on a non-convex mesh/terrain a steep bank triangle can hide the floor.
            if (!found && !IsConvex(contact.Collider) && IsSteepBank(contact.Normal))
            {
                found = TryFindGroundOnSameColliderAt(probePos, distance, limit, ref contact, ref normal);
            }

            return found;
        }

        /// <summary>
        /// Looks for ground on a collider that has reported its steep bank. A thinner capsule meets the floor before the banks
        /// on all sides, as the gap to a steep face is the longer one on the way down. Thinner than the skin alone, because a
        /// move past several faces of one collider is told of one only and may wear away the skin to the others.
        /// </summary>
        private bool TryFindGroundOnSameColliderAt(Vector3 probePos, float distance, float limit, ref Contact contact, ref Vector3 normal)
        {
            float nearest = limit + ContactMargin;
            bool found = false;
            int count = Cast(probePos + Up * Skin, -Up, distance + 10f * Skin, -4f * Skin);

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (IsIgnored(hit.collider) || hit.distance <= 0f)
                {
                    continue;
                }

                float upDot = Vector3.Dot(hit.normal, Up);
                if (upDot <= PlaneTolerance)
                {
                    continue;
                }

                // How far the round bottom has to go down, with its skin, until it touches that point.
                Vector3 toCenter = probePos - capOffset - hit.point;
                float beside = Vector3.ProjectOnPlane(toCenter, Up).magnitude;
                float reach = Radius + Skin;

                if (beside >= reach)
                {
                    continue;
                }

                float exactDist = Mathf.Max(0f, Vector3.Dot(toCenter, Up) - Mathf.Sqrt(reach * reach - beside * beside));
                float faceDist = Mathf.Max(0f, (Vector3.Dot(toCenter, hit.normal) - reach) / upDot);

                // On a slope the full round touches the face farther up than the thin one does, if the face goes on that far.
                if (HasFaceBefore(probePos - capOffset - Up * faceDist, hit, reach + ContactMargin))
                {
                    exactDist = faceDist;
                }

                if (exactDist >= nearest || exactDist > distance)
                {
                    continue;
                }

                Contact candidate = new Contact
                {
                    Collider = hit.collider,
                    Normal = hit.normal,
                    Distance = exactDist,
                    Point = hit.point,
                    HasPoint = true,
                };

                if (IsGroundAt(probePos, ref candidate, out Vector3 candidateNormal))
                {
                    found = true;
                    nearest = exactDist;
                    normal = candidateNormal;
                    contact = candidate;
                    contact.Distance = Mathf.Min(exactDist, limit);
                }
            }

            return found;
        }

        /// <summary>
        /// Casts the capsule together with its skin. Unlike the way back from a bare hit, this is exact on edges too. False
        /// when it cannot tell, because something is already closer than the margin.
        /// </summary>
        private bool TryFindGroundWithSkinAt(Vector3 probePos, float margin, float distance, out Contact ground, out Vector3 normal, out bool isGround, out Contact nearestBlocker)
        {
            ground = default;
            normal = Up;
            isGround = false;
            nearestBlocker = default;
            float nearest = distance;
            float nearestGround = distance;

            // Starts higher by the skin, or everything that the capsule rests on would already touch.
            int count = Cast(probePos + Up * Skin, -Up, distance + 2f * Skin, margin);

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];

                if (IsIgnored(hit.collider))
                {
                    continue;
                }

                Contact candidate;

                if (hit.distance > 0f)
                {
                    float approach = Mathf.Max(Vector3.Dot(hit.normal, Up), PlaneTolerance);
                    float down = hit.distance - Skin - (Skin - margin) / approach;
                    candidate = new Contact
                    {
                        Collider = hit.collider,
                        Normal = hit.normal,
                        Distance = Mathf.Max(0f, down),
                        Point = hit.point,
                        HasPoint = true,
                        Within = Mathf.Max(0f, -down),
                    };
                }
                else if (!TryMeasureWayDownAt(probePos, hit.collider, distance, out candidate))
                {
                    return false;
                }

                if (candidate.Collider == null)
                {
                    continue;
                }

                if (candidate.Distance < nearestGround && IsGroundAt(probePos, ref candidate, out Vector3 candidateNormal))
                {
                    nearestGround = candidate.Distance;
                    ground = candidate;
                    normal = candidateNormal;
                }

                if (candidate.Distance < nearest)
                {
                    nearest = candidate.Distance;
                    nearestBlocker = candidate;
                }
            }

            // At the foot of a steep slope both stop the capsule, and the slope still limits the distance.
            isGround = ground.Collider != null && nearestGround < nearest + ContactMargin;
            ground.Distance = nearest;

            if (!isGround && nearestBlocker.Collider != null && !IsConvex(nearestBlocker.Collider) && IsSteepBank(nearestBlocker.Normal))
            {
                isGround = TryFindGroundOnSameColliderAt(probePos, distance, nearest, ref ground, ref normal);
            }

            return true;
        }

        /// <summary>
        /// The same for a collider that the cast reports as touching, which may be wrong: see TryGetNearContact. No contact when
        /// it is not in the way. False when it cannot tell. Only the round bottom can meet something on the way down.
        /// </summary>
        private bool TryMeasureWayDownAt(Vector3 probePos, Collider other, float distance, out Contact contact)
        {
            contact = default;

            if (other is not (BoxCollider or SphereCollider or CapsuleCollider or MeshCollider { convex: true }))
            {
                return false;
            }

            Collider same = PenetrationProbe.GetSame(physicsScene, other, out Vector3 otherPosition, out Quaternion otherRotation);
            bool isKnown = TryMeasureWayDownAt(probePos, other, same, otherPosition, otherRotation, distance, out contact);
            PenetrationProbe.PutAway(other, same);
            return isKnown;
        }

        /// <param name="same">Has the same shape at that pose.</param>
        private bool TryMeasureWayDownAt(Vector3 probePos, Collider other, Collider same, Vector3 otherPosition, Quaternion otherRotation, float distance, out Contact contact)
        {
            contact = default;
            float travelled = 0f;

            for (int i = 0; i < MaxAdvanceIterations; i++)
            {
                Vector3 center = probePos - capOffset - Up * travelled;
                Vector3 point = Physics.ClosestPoint(center, same, otherPosition, otherRotation);
                Vector3 away = center - point;

                // The center is inside.
                if (away == Vector3.zero)
                {
                    return false;
                }

                Vector3 normal = away.normalized;
                float gap = away.magnitude - Radius - Skin;
                float approach = Vector3.Dot(normal, Up);

                // Beside or above, so it is never reached.
                if (approach < PlaneTolerance || travelled > distance)
                {
                    return true;
                }

                if (gap <= PlaneTolerance)
                {
                    contact = new Contact { Collider = other, Normal = normal, Distance = travelled, Point = point, HasPoint = true, Within = i == 0 ? Mathf.Max(0f, -gap / approach) : 0f };
                    return true;
                }

                // Never too far: the whole shape lies behind the plane through its nearest point.
                travelled += gap / approach;
            }

            return false;
        }

        /// <summary>Whether the character can stand on what it finds straight below.</summary>
        private bool IsGround(Contact contact, out Vector3 normal)
        {
            return IsGroundAt(Position, ref contact, out normal);
        }

        /// <summary>
        /// A contact with a steep face that looked walkable gets the normal of that face, so that the search goes on as beside any
        /// other bank.
        /// </summary>
        private bool IsGroundAt(Vector3 probePos, ref Contact contact, out Vector3 normal)
        {
            normal = contact.Normal;

            if (Vector3.Dot(normal, Up) > 0.9999f)
            {
                return true;
            }

            Vector3 foot = GetFoot(probePos - Up * contact.Distance);

            // Ledge first: on an edge the capsule's own normal is tilted even when the surface is flat.
            if (IsWalkableLedge(contact, foot, out normal))
            {
                return IsWalkable(contact.Normal) || IsExposed(foot + Up * Radius, contact);
            }

            if (IsWalkable(normal))
            {
                if (!IsInsideSteepFace(contact, out Vector3 faceNormal))
                {
                    return true;
                }

                contact.Normal = normal = faceNormal;
                return false;
            }

            if (!contact.HasPoint || Vector3.Dot(contact.Point - foot, Up) <= stepHeight + Skin)
            {
                return false;
            }

            // On steep stairs a wide capsule rests on an edge two steps up, which may be higher above the foot than one step. It is
            // stairs when the next tread lies a step below that edge, and the one after it a step below the foot. The wider the capsule
            // and the steeper the stairs, the more treads lie between: then each lies a step below the one before.
            Vector3 beforeEdge = contact.Point + Vector3.ProjectOnPlane(contact.Normal, Up).normalized * MinTreadDepth;
            return IsWalkableLedge(contact, contact.Point, out normal) && HasGroundAStepBelow(beforeEdge, contact.Point)
                && (HasGroundAStepBelow(foot, contact.Point) || HasTreadsDownTo(contact.Point, foot)) && IsExposed(foot + Up * Radius, contact);
        }

        /// <summary>
        /// Where the capsule touches the line between two triangles of one flat face, PhysX may report a normal that is several
        /// degrees off, which makes a steep face look walkable. A real edge has another face on one side.
        /// </summary>
        private bool IsInsideSteepFace(in Contact contact, out Vector3 faceNormal)
        {
            faceNormal = contact.Normal;

            if (!contact.HasPoint || IsConvex(contact.Collider) || Vector3.Dot(contact.Normal, Up) > 0.9999f)
            {
                return false;
            }

            Vector3 outward = Vector3.ProjectOnPlane(contact.Normal, Up).normalized * FaceProbe;
            Vector3 across = Vector3.Cross(Up, outward);

            return IsSteepBelow(contact, outward, out _) && IsSteepBelow(contact, -outward, out _)
                && IsSteepBelow(contact, across, out _) && IsSteepBelow(contact, -across, out faceNormal);
        }

        private bool IsSteepBelow(in Contact contact, Vector3 aside, out Vector3 normal)
        {
            bool isHit = contact.Collider.Raycast(new Ray(contact.Point + aside + Up * LedgeProbe, -Up), out RaycastHit hit, 2f * LedgeProbe);
            normal = hit.normal;
            return isHit && !IsWalkable(normal) && Vector3.Dot(normal, contact.Normal) > MinFaceAgreement;
        }

        /// <summary>An edge inside a wall does not carry. Looks beside the point too, as something small may lie in front of it.</summary>
        private bool IsExposed(Vector3 center, in Contact edge)
        {
            Vector3 along = Vector3.Cross(Up, edge.Normal).normalized * GroundTolerance;
            return IsInSight(center, edge.Point) || IsEdgeInSight(center, edge, along) || IsEdgeInSight(center, edge, -along);
        }

        private bool IsInSight(Vector3 center, Vector3 point)
        {
            Vector3 way = point - center;
            float distance = way.magnitude;
            return !TryFindNearestRay(center, way / distance, distance - EdgeTolerance, out _);
        }

        /// <summary>Whether the edge goes on that far to the side and can be seen there. Beside its end there is nothing to stand on.</summary>
        private bool IsEdgeInSight(Vector3 center, in Contact edge, Vector3 aside)
        {
            // Slightly behind the edge, or the ray may pass it by a rounding error.
            Vector3 way = edge.Point + aside - Vector3.ProjectOnPlane(edge.Normal, Up).normalized * EdgeTolerance - center;
            float distance = way.magnitude;
            return TryFindNearestRay(center, way / distance, distance + 2f * EdgeTolerance, out RaycastHit hit)
                && hit.collider == edge.Collider && hit.distance > distance - 2f * EdgeTolerance;
        }

        /// <summary>Where the ground there leads up to the edge, it counts from as high up as it gets.</summary>
        private bool HasGroundAStepBelow(Vector3 point, Vector3 edge)
        {
            return HasGroundAStepBelow(point, edge, out _);
        }

        private bool HasGroundAStepBelow(Vector3 point, Vector3 edge, out Vector3 ground)
        {
            Vector3 way = Vector3.ProjectOnPlane(edge - point, Up);
            float steepest = Mathf.Sqrt(1f - minWalkableDot * minWalkableDot) / minWalkableDot;
            float reach = LedgeProbe + stepHeight + Skin;
            bool isFound = TryFindNearestRay(point + Up * LedgeProbe, -Up, reach + way.magnitude * steepest, out RaycastHit hit) && IsWalkable(hit.normal)
                && hit.distance <= reach + Mathf.Max(0f, -Vector3.Dot(way, hit.normal) / Vector3.Dot(Up, hit.normal));
            ground = hit.point;
            return isFound;
        }

        /// <summary>From the edge to below the foot each tread lies a step below the one before. Looked at no farther apart than the shallowest tread.</summary>
        private bool HasTreadsDownTo(Vector3 edge, Vector3 foot)
        {
            Vector3 way = Vector3.ProjectOnPlane(foot - edge, Up);
            int count = Mathf.CeilToInt(way.magnitude / FloorStride);
            Vector3 last = edge;

            for (int i = 1; i <= count; i++)
            {
                Vector3 point = edge + way * ((float)i / count);

                if (!HasGroundAStepBelow(point + Up * Vector3.Dot(last - point, Up), last, out last))
                {
                    return false;
                }
            }

            return count > 0;
        }

        /// <summary>
        /// The round bottom of the capsule reports a steep normal on a step edge. Look at the face behind the edge instead.
        /// </summary>
        private bool IsWalkableLedge(in Contact contact, Vector3 foot, out Vector3 normal)
        {
            normal = contact.Normal;

            if (!contact.HasPoint || Vector3.Dot(contact.Point - foot, Up) > stepHeight + Skin)
            {
                return false;
            }

            Vector3 outward = Vector3.ProjectOnPlane(contact.Normal, Up);
            float upward = Vector3.Dot(contact.Normal, Up);

            if (upward < PlaneTolerance)
            {
                return false;
            }

            // Start above the contact plane. From below it, the ray would miss a steep face and find whatever is behind.
            float height = LedgeProbe * (2f + outward.magnitude / upward);
            Vector3 origin = contact.Point - outward.normalized * LedgeProbe + Up * height;

            if (!contact.Collider.Raycast(new Ray(origin, -Up), out RaycastHit hit, height + 2f * LedgeProbe))
            {
                return false;
            }

            // Lower than the edge: maybe a face that another collider covers, where two meet at that edge. Then that one is the ground.
            if (Vector3.Dot(hit.point - contact.Point, Up) < -ContactMargin && !TryFindNearestRay(origin, -Up, height + 2f * LedgeProbe, out hit))
            {
                return false;
            }

            if (!IsWalkable(hit.normal))
            {
                return false;
            }

            // On a nearly vertical wall the ray starts far up and may find the top of the wall instead of the edge touched here.
            if (Vector3.Dot(hit.point - contact.Point, Up) > 2f * LedgeProbe)
            {
                return false;
            }

            normal = hit.normal;
            return true;
        }

        /// <summary>
        /// First surface that stops a move. <see cref="Contact.Distance"/> is how far the capsule may travel while keeping the skin gap.
        /// A surface is found when the bare capsule meets it within <paramref name="reach"/> after the move.
        /// </summary>
        private bool FindContact(Vector3 position, Vector3 direction, float distance, out Contact contact, float reach = Skin)
        {
            contact = default;

            if (isRoomOpen && IsInOpenRoom(position) && IsInOpenRoom(position + direction * (distance + reach)))
            {
                contact.Distance = distance;
                return false;
            }

            // Casts ignore colliders they start inside of, so those are handled first.
            float mostOpposed = -PlaneTolerance;
            int count = IsFreeKnownAt(position) ? 0 : Overlap(position);

            for (int i = 0; i < count; i++)
            {
                if (!ComputePenetration(position, overlaps[i], ContactMargin, out Vector3 normal, out _))
                {
                    continue;
                }

                float dot = Vector3.Dot(direction, normal);

                if (dot < mostOpposed || (dot.Equals(mostOpposed) && contact.Collider != null && ComesFirst(normal, overlaps[i], contact)))
                {
                    mostOpposed = dot;
                    contact.Collider = overlaps[i];
                    contact.Normal = normal;
                }
            }

            if (contact.Collider != null)
            {
                return true;
            }

            contact.Distance = distance;
            count = Cast(position, direction, distance + reach);

            for (int i = 0; i < count; i++)
            {
                if (!TryGetContact(hits[i], position, direction, distance + reach, out Contact candidate) || candidate.Distance >= contact.Distance)
                {
                    continue;
                }

                // The way back from a hit farther off is exact for a flat face only. A corner there may be passed without a touch.
                if (hits[i].distance > distance + Skin && !IsFaceInSkin(hits[i], direction, distance))
                {
                    candidate.Distance = GetDistanceToPoint(hits[i], direction);
                }

                if (candidate.Distance < contact.Distance)
                {
                    contact = candidate;
                }
            }

            return contact.Collider != null;
        }

        /// <summary>Whether the face that was hit reaches into the skin at the end of the move already.</summary>
        private bool IsFaceInSkin(in RaycastHit hit, Vector3 direction, float distance)
        {
            Vector3 center = hit.point + hit.normal * Radius - direction * (hit.distance - distance);
            return HasFaceBefore(center, hit, Radius + Skin);
        }

        /// <summary>Whether the flat face that was hit goes on to where it is nearest to a point. Another face there does not count.</summary>
        private static bool HasFaceBefore(Vector3 center, in RaycastHit hit, float reach)
        {
            return hit.collider.Raycast(new Ray(center, -hit.normal), out RaycastHit face, reach) && IsSameFace(face, hit);
        }

        private static bool IsSameFace(in RaycastHit a, in RaycastHit b)
        {
            return Vector3.Dot(a.normal, b.normal) > 0.9999f && Mathf.Abs(Vector3.Dot(a.point - b.point, b.normal)) < ContactMargin;
        }

        /// <summary>How far the round of the capsule can go until the point that was hit reaches its skin.</summary>
        private float GetDistanceToPoint(in RaycastHit hit, Vector3 direction)
        {
            float approach = -Vector3.Dot(direction, hit.normal) * Radius;
            return Mathf.Max(0f, hit.distance + approach - Mathf.Sqrt(approach * approach + (2f * Radius + Skin) * Skin));
        }

        private bool TryGetContact(in RaycastHit hit, Vector3 position, Vector3 direction, float reach, out Contact contact)
        {
            contact = default;

            if (IsIgnored(hit.collider))
            {
                return false;
            }

            // Distance zero marks a collider that the cast started inside of.
            if (hit.distance <= 0f)
            {
                return TryGetNearContact(hit.collider, position, direction, reach, out contact);
            }

            contact = GetContact(hit, direction, Skin);
            return true;
        }

        /// <summary>
        /// Close to a box, above all to a large one, a cast may report an overlap that is not there. ComputePenetration is
        /// exact, so a thicker capsule tells how far the surface is. Advances by that gap until it is closed.
        /// </summary>
        private bool TryGetNearContact(Collider other, Vector3 position, Vector3 direction, float reach, out Contact contact)
        {
            contact = default;

            // Other shapes do not have this problem, and a thicker capsule would touch several of their faces at once.
            if (!IsConvex(other))
            {
                return false;
            }

            float travelled = 0f;

            for (int i = 0; i < MaxAdvanceIterations; i++)
            {
                if (!ComputePenetration(position + direction * travelled, other, reach - travelled + ContactMargin, out Vector3 normal, out float depth))
                {
                    return false;
                }

                // A convex shape that the capsule does not approach any more is passed for good.
                float approach = -Vector3.Dot(direction, normal);

                if (approach < PlaneTolerance)
                {
                    return false;
                }

                float gap = Mathf.Max(0f, -depth);
                contact.Collider = other;
                contact.Normal = normal;
                contact.Distance = Mathf.Max(0f, travelled - Skin / approach);

                // Where one of the round ends touches. On the side of the capsule there is no single point.
                float upward = Vector3.Dot(normal, Up);
                contact.Point = position + direction * travelled + (upward > 0f ? -capOffset : capOffset) - normal * (Radius + gap);
                contact.HasPoint = Mathf.Abs(upward) > PlaneTolerance;

                if (gap <= PlaneTolerance)
                {
                    return true;
                }

                // Never too far: the whole shape lies behind the plane through its nearest point.
                travelled += gap / approach;

                if (travelled > reach)
                {
                    contact = default;
                    return false;
                }
            }

            return true;
        }

        private static bool IsConvex(Collider other)
        {
            return other is not TerrainCollider && other is not MeshCollider { convex: false };
        }

        private bool IsIgnored(Collider other)
        {
            if (frameFilter != FrameFilter.None && IsOtherFrame(other))
            {
                return true;
            }

            if (carrierFilter != CarrierFilter.None && IsLeftOut(other))
            {
                return true;
            }

            if (ReferenceEquals(other, lastCounted) || OwnCollider == null)
            {
                return false;
            }

            if (IsNeverMet(other))
            {
                return true;
            }

            lastCounted = other;
            return false;
        }

        /// <summary>Its own colliders, those of other characters where they are left aside, and what it shall ignore.</summary>
        private bool IsNeverMet(Collider other)
        {
            Rigidbody body = other.attachedRigidbody;
            return other == OwnCollider
                || (body != null && (body == OwnCollider.attachedRigidbody || (LeavesMoversAside && MovementRunner.IsMover(body))))
                || Physics.GetIgnoreCollision(OwnCollider, other);
        }

        private bool IsLeftOut(Collider other)
        {
            if (carrier == null)
            {
                return false;
            }

            bool isMounted = other != carrier && carrierFrame != null && MovingPlatform.GetFrame(other) == carrierFrame;
            return carrierFilter == CarrierFilter.AllButMounted ? !isMounted : isMounted || (carrierFilter == CarrierFilter.Whole && other == carrier);
        }

        private int Cast(Vector3 position, Vector3 direction, float distance, float margin = 0f)
        {
            return Cast(position - capOffset, position + capOffset, Radius + margin, direction, distance);
        }

        private int Cast(Vector3 lower, Vector3 upper, float radius, Vector3 direction, float distance)
        {
            if (!MayTouch(lower, upper, radius, direction * distance))
            {
                return 0;
            }

            while (true)
            {
                int count = physicsScene.CapsuleCast(lower, upper, radius, direction, hits, distance, collisionMask, QueryTriggerInteraction.Ignore);

                if (count < hits.Length)
                {
                    count = LeavesMoversAside ? LeaveOutMovers(count) : count;
                    PutInOrder(hits, count);
                    return count;
                }

                hits = new RaycastHit[hits.Length * 2];
            }
        }

        /// <summary>In a throng most of what the queries find are others. <see cref="IsIgnored"/> would tell the same, one by one.</summary>
        private int LeaveOutMovers(int count)
        {
            int kept = 0;

            for (int i = 0; i < count; i++)
            {
                if (!MovementRunner.IsCapsuleOfMover(hits[i].colliderInstanceID))
                {
                    if (kept < i)
                    {
                        hits[kept] = hits[i];
                    }

                    kept++;
                }
            }

            return kept;
        }

        private int LeaveOutMoversNear(int count)
        {
            int kept = 0;

            for (int i = 0; i < count; i++)
            {
                if (!MovementRunner.IsCapsuleOfMover(overlaps[i].GetInstanceID()))
                {
                    overlaps[kept++] = overlaps[i];
                }
            }

            return kept;
        }

        /// <summary>False when there is no free place nearby. In a narrow one the skin gives way.</summary>
        private bool Depenetrate(Vector3 expectedMove)
        {
            if (IsInOpenRoom(Position) || IsFreeKnownAt(Position))
            {
                return true;
            }

            return TryDepenetrate(expectedMove, ContactMargin, Skin, out bool isInside) || (!isInside && TryDepenetrate(expectedMove, 0f, NarrowSkin, out _));
        }

        private bool TryDepenetrate(Vector3 expectedMove, float margin, float skin, out bool isInside)
        {
            Vector3 start = Position;
            isInside = false;

            // One pass more than the limit, to see whether the last push was enough.
            for (int iteration = 0; iteration <= MaxDepenetrationIterations; iteration++)
            {
                bool moved = false;
                bool isFree = margin >= ContactMargin;
                isInside = false;
                int count = Overlap(Position, margin);
                int met = 0;

                for (int i = 0; i < count; i++)
                {
                    if (!ComputePenetration(Position, overlaps[i], margin, out Vector3 way, out float deep))
                    {
                        // Inside a mesh, PhysX may find the overlap but no way out of it. For a convex one the overlap is wrong.
                        isInside |= !IsConvex(overlaps[i]) && !IsIgnored(overlaps[i]);
                        continue;
                    }

                    AddMet(met++, new Contact { Collider = overlaps[i], Normal = way, Distance = deep });
                }

                isFree &= met == 0;

                // Each push changes how deep it is in the others, so the result depends on which one comes first.
                for (int i = 0; i < met; i++)
                {
                    (Collider other, Vector3 normal, float depth) = (metAtOnce[i].Collider, metAtOnce[i].Normal, metAtOnce[i].Distance);

                    if (moved && !ComputePenetration(Position, other, margin, out normal, out depth))
                    {
                        isInside |= !IsConvex(other);
                        continue;
                    }

                    // The move is not expected to clear what these pushes add: between two surfaces, each push would
                    // then press the character further into the other one.
                    float push = depth + skin;
                    float added = Mathf.Max(0f, Vector3.Dot(start - Position, normal));
                    push -= Mathf.Clamp(Vector3.Dot(expectedMove, normal), 0f, Mathf.Max(0f, push - added));

                    if (push > PlaneTolerance)
                    {
                        Position += normal * push;
                        AddContact(new Contact { Collider = other, Normal = normal });
                        moved = true;
                    }
                }

                if (!moved)
                {
                    if (isInside)
                    {
                        break;
                    }

                    if (isFree)
                    {
                        KnowFree();
                    }

                    recovered += Position - start;
                    return true;
                }
            }

            // Staying put is safer than ending up on the far side of a wall or floor.
            Position = start;
            return false;
        }

        private int Overlap(Vector3 position, float margin = ContactMargin)
        {
            return Overlap(position - capOffset, position + capOffset, Radius + margin);
        }

        private int Overlap(Vector3 lower, Vector3 upper, float radius)
        {
            if (!MayTouch(lower, upper, radius, Vector3.zero))
            {
                return 0;
            }

            while (true)
            {
                int count = physicsScene.OverlapCapsule(lower, upper, radius, overlaps, collisionMask, QueryTriggerInteraction.Ignore);

                if (count < overlaps.Length)
                {
                    return LeavesMoversAside ? LeaveOutMoversNear(count) : count;
                }

                // A full buffer may have dropped a collider, and a dropped wall can be walked through.
                overlaps = new Collider[overlaps.Length * 2];
            }
        }

        /// <summary>True when closer than the margin or overlapping. The depth is negative as long as there is a gap.</summary>
        private bool ComputePenetration(Vector3 position, Collider other, float margin, out Vector3 normal, out float depth)
        {
            normal = Vector3.zero;
            depth = 0f;

            if (IsIgnored(other))
            {
                return false;
            }

            CapsuleCollider probe = PenetrationProbe.Get(physicsScene, other);
            probe.radius = Radius + margin;
            probe.height = Height + 2f * margin;

            // Always reports false for a disabled collider. Enabled only for this call, so no query can ever see it.
            probe.enabled = true;
            Collider same = PenetrationProbe.GetSame(physicsScene, other, out Vector3 otherPosition, out Quaternion otherRotation);
            bool penetrates = Physics.ComputePenetration(probe, position, rotation, same, otherPosition, otherRotation, out normal, out depth);
            probe.enabled = false;
            PenetrationProbe.PutAway(other, same);
            depth -= margin;
            return penetrates;
        }

        /// <summary>The deepest one first. PhysX lists them in an order that depends on what has happened before.</summary>
        private void AddMet(int count, in Contact contact)
        {
            if (count == metAtOnce.Length)
            {
                Array.Resize(ref metAtOnce, 2 * count);
            }

            int i = count;

            for (; i > 0 && IsBefore(contact, metAtOnce[i - 1]); i--)
            {
                metAtOnce[i] = metAtOnce[i - 1];
            }

            metAtOnce[i] = contact;
        }

        private static bool IsBefore(in Contact a, in Contact b)
        {
            return a.Distance.Equals(b.Distance) ? ComesFirst(a.Normal, a.Collider, b) : a.Distance > b.Distance;
        }

        /// <summary>Of two that are the same otherwise. Which of two platforms it is matters even if both feel the same.</summary>
        private static bool ComesFirst(Vector3 normal, Collider collider, in Contact other)
        {
            int order = Compare(normal, other.Normal);
            return order != 0 ? order < 0 : ComesFirst(collider, other.Collider);
        }

        /// <summary>
        /// Where the queries see the collider. The transform of a body is behind, or on its way between two ticks: how far depends on
        /// the frame rate, and by that much its rounding errors would differ. So this goes by where the parts are within the body.
        /// </summary>
        /// <param name="scale">Of the collider in the world, along its own axes.</param>
        /// <returns>Whether that is what Unity makes of it as well: not with stretched or mirrored parents.</returns>
        internal static bool GetPhysicsPose(Collider other, out Vector3 position, out Quaternion rotation, out Vector3 scale)
        {
            Transform place = other.transform;
            Rigidbody body = other.attachedRigidbody;

            if (body == null)
            {
                position = place.position;
                rotation = place.rotation;
                scale = place.lossyScale;
                return false;
            }

            Transform root = body.transform;
            Vector3 within = Vector3.zero;
            Quaternion turn = Quaternion.identity;
            bool isPlain = true;
            scale = Vector3.one;

            for (Transform part = place; isPlain && !ReferenceEquals(part, root); part = part.parent)
            {
                Vector3 own = part.localScale;
                isPlain = own is { x: > 0f, y: > 0f, z: > 0f } && (IsUniform(own) || ReferenceEquals(part, place));
                within = part.localPosition + part.localRotation * Vector3.Scale(own, within);
                turn = part.localRotation * turn;
                scale = Vector3.Scale(scale, own);
            }

            for (Transform part = root; isPlain && part is not null && part != null; part = part.parent)
            {
                Vector3 own = part.localScale;
                isPlain = own is { x: > 0f, y: > 0f, z: > 0f } && (IsUniform(own) || (ReferenceEquals(part, root) && ReferenceEquals(place, root)));
                within = Vector3.Scale(own, within);
                scale = Vector3.Scale(scale, own);
            }

            if (isPlain)
            {
                position = body.position + body.rotation * within;
                rotation = body.rotation * turn;
                return true;
            }

            // Stretched or mirrored parents: only Unity knows what it makes of these.
            Quaternion behind = body.rotation * Quaternion.Inverse(root.rotation);
            position = body.position + behind * (place.position - root.position);
            rotation = behind * place.rotation;
            scale = place.lossyScale;
            return false;
        }

        private static bool IsUniform(Vector3 scale)
        {
            return scale.x.Equals(scale.y) && scale.y.Equals(scale.z);
        }
    }
}
