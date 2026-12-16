using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Moves a capsule through a physics scene. Only knows world-space vectors: no phases, no platforms.
    /// </summary>
    public sealed class KinematicMotor
    {
        /// <summary>Gap the motor aims for. Grazing a surface can shrink it to nothing, within rounding error.</summary>
        internal const float Skin = 0.005f;

        /// <summary>
        /// Surfaces closer than this count as touching. At the exact point of contact a cast already skips the surface
        /// while ComputePenetration does not report it yet, so without a margin the capsule could pass through.
        /// </summary>
        private const float ContactMargin = 5e-4f;

        /// <summary>
        /// How much farther than its move a bare capsule on the ground is cast. The flatter it approaches a surface, the longer
        /// its way across the skin. Less, and a slow move along a bank wears the skin away unnoticed, until the character is
        /// pushed back out of it and off the ground. In the air the skin may wear away: that lets it fall through a narrow gap.
        /// </summary>
        private const float GrazingReach = 10f * Skin;

        /// <summary>Upward speed that counts as rising. Less may be rounding error.</summary>
        internal const float SpeedTolerance = 1e-3f;

        private const float GroundTolerance = 0.01f;
        private const float LedgeProbe = 0.01f;

        /// <summary>How far beside a contact to look at the face itself, and how close its normal must be: within 15 degrees.</summary>
        private const float FaceProbe = 1e-3f;
        private const float MinFaceAgreement = 0.966f;

        /// <summary>Every tread is deeper than this. What sticks out less from a wall is a molding, not a step.</summary>
        private const float MinTreadDepth = 0.1f;
        private const float MinMove = 1e-7f;

        /// <summary>How far one snap onto the ground may move the character sideways along a steep slope.</summary>
        private const float MaxSnapSlide = 0.035f;
        private const float PlaneTolerance = 1e-5f;
        private const float MinStepProgress = 1e-4f;

        /// <summary>How far ground ahead may be off the plane of the present ground and still count as the same slope.</summary>
        private const float EvenTolerance = 2e-3f;

        private const float ObstructionTolerance = 0.01f;

        /// <summary>Slope, as a sine, from which on a trough leads down. Less may be rounding error.</summary>
        private const float MinDescent = 1e-3f;
        private const int MaxSlideIterations = 6;

        /// <summary>How deep inside a wall an edge may lie and still count as flush with it. Only for rounding errors.</summary>
        private const float EdgeTolerance = 1e-4f;
        private const int MaxDepenetrationIterations = 4;
        private const int MaxAdvanceIterations = 8;

        private static CapsuleCollider penetrationProbe;

        private readonly PhysicsScene physicsScene;
        private readonly float stepHeight;
        private readonly float minWalkableDot;
        private readonly int collisionMask;
        private readonly Quaternion rotation;
        private readonly Vector3 capOffset;
        private readonly Vector3[] planes = new Vector3[MaxSlideIterations];
        private readonly Vector3[] snapPlanes = new Vector3[MaxSlideIterations];
        private readonly Vector3[] trail = new Vector3[12];
        private Collider[] overlaps = new Collider[16];
        private RaycastHit[] hits = new RaycastHit[16];
        private RaycastHit[] rayHits = new RaycastHit[16];
        private int planeCount;

        // Valid during Move only.
        private Vector3 trackedIntent;
        private Vector3 resolvedVelocity;
        private Vector3 sideVelocity;
        private bool intentBlocked;
        private bool stopsOnContact;
        private bool grounded;
        private Vector3 groundNormal;

        public float Radius { get; }
        public float Height { get; }
        public Vector3 Up { get; }

        /// <summary>Capsule center. Setting it teleports: nothing in between is checked.</summary>
        public Vector3 Position { get; set; }

        /// <summary>
        /// The character's own collider, if it has one. The motor passes through it, through every collider on the same
        /// rigidbody, and through pairs set with Physics.IgnoreCollision.
        /// </summary>
        public Collider OwnCollider { get; set; }

        private struct Contact
        {
            public Collider Collider;
            public Vector3 Normal;
            public float Distance;
            public Vector3 Point;
            public bool HasPoint;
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
            Up = settings.Up.normalized;
            stepHeight = settings.StepHeight;
            minWalkableDot = Mathf.Cos(settings.MaxSlopeAngle * Mathf.Deg2Rad);
            collisionMask = settings.CollisionMask;
            rotation = Quaternion.FromToRotation(Vector3.up, Up);
            capOffset = Up * (height * 0.5f - radius);
        }

        public MovementResult Move(in MovementRequest request, float deltaTime)
        {
            if (deltaTime <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be positive.");
            }

            Vector3 start = Position;
            Vector3[] carry = request.CarryDisplacements;
            int substeps = carry == null || carry.Length == 0 ? 1 : carry.Length;
            float substepTime = deltaTime / substeps;

            trackedIntent = request.TrackedIntent.normalized;
            resolvedVelocity = request.SelfVelocity;
            sideVelocity = request.SideVelocity;
            intentBlocked = false;
            stopsOnContact = request.StopsOnContact;

            // A platform is already at its end pose, so it may overlap its rider until the carry is done.
            // Only the overlap that this tick's movement will not clear is pushed out here. Vertical self velocity
            // does not count: the ground cancels it.
            Depenetrate(Sum(carry) + Vector3.ProjectOnPlane(request.SelfVelocity * deltaTime, Up));

            for (int i = 0; i < substeps; i++)
            {
                Vector3 carryDisplacement = carry == null || carry.Length == 0 ? Vector3.zero : carry[i];
                MoveSubstep(resolvedVelocity, carryDisplacement, substepTime);
            }

            Depenetrate(Vector3.zero);

            bool supported = FindGround(GroundTolerance, out Contact ground, out Vector3 supportNormal);

            if (supported && !IsLeavingGround(resolvedVelocity, supportNormal))
            {
                resolvedVelocity = RemoveDownward(resolvedVelocity);
            }

            // Not while rising: the simulation still needs the planes of this move then.
            bool rising = Vector3.Dot(resolvedVelocity, Up) > SpeedTolerance;
            bool wedged = !supported && !rising && !CanDescend();

            return new MovementResult(Position - start, resolvedVelocity, intentBlocked, supported ? ground.Collider : null, wedged, sideVelocity);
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
        /// may be gone from here, and something may stop the carry on the way.
        /// </summary>
        internal Collider FindSupportAfterCarry(Vector3[] carry, float deltaTime, out Vector3 normal)
        {
            Vector3 start = Position;

            if (carry != null)
            {
                Move(new MovementRequest { CarryDisplacements = carry }, deltaTime);
            }

            Collider support = FindSupport(out normal);
            Position = start;
            return support;
        }

        private Collider FindSupport(out Vector3 normal)
        {
            return FindGround(GroundTolerance, out Contact ground, out normal) ? ground.Collider : null;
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

        private void MoveSubstep(Vector3 velocity, Vector3 carry, float substepTime)
        {
            planeCount = 0;
            grounded = FindGround(GroundTolerance, out _, out groundNormal) && !IsLeavingGround(velocity, groundNormal);

            if (grounded)
            {
                ApplyGroundContact();
                velocity = RemoveDownward(velocity);
            }

            Vector3 selfMove = velocity * substepTime;

            if (grounded)
            {
                selfMove = FollowGround(selfMove);
            }

            // Carry is not held to the ground plane up front: on a descending platform the ground has moved away too.
            Vector3 remaining = selfMove + carry;

            // The same without the climb that following the ground adds: that depends on what walls leave of the move.
            Vector3 withoutClimb = Vector3.ProjectOnPlane(selfMove, Up) + Vector3.Project(carry, Up);
            Vector3 startPosition = Position;
            float startHeight = Vector3.Dot(Position, Up);

            if (grounded && FindBankGuide(Vector3.ProjectOnPlane(selfMove, Up), carry, out Vector3 bankWall, out Vector3 bankAhead, out Vector3 blocking))
            {
                // The wall only steers. What this tick really runs into is the bank itself.
                bool isBlocked = Vector3.Dot(trackedIntent, blocking) < -ObstructionTolerance;
                intentBlocked |= isBlocked;

                // A dash that ends on contact and aims at the bank is there to reach it, not to be led past.
                if (!stopsOnContact || (!isBlocked && Vector3.Dot(trackedIntent, bankAhead) >= -ObstructionTolerance))
                {
                    if (Vector3.Dot(selfMove, bankWall) < 0f)
                    {
                        selfMove = FollowGround(Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(selfMove, Up), bankWall));
                        remaining = selfMove + carry;
                        withoutClimb = Vector3.ProjectOnPlane(selfMove, Up) + Vector3.Project(carry, Up);
                    }

                    if (Vector3.Dot(resolvedVelocity, bankWall) < 0f)
                    {
                        resolvedVelocity = Vector3.ProjectOnPlane(resolvedVelocity, bankWall);
                    }

                    if (Vector3.Dot(sideVelocity, blocking) < 0f)
                    {
                        sideVelocity = Vector3.ProjectOnPlane(sideVelocity, blocking);
                    }
                }
            }

            for (int i = 0; i < MaxSlideIterations; i++)
            {
                float distance = remaining.magnitude;

                if (distance <= MinMove)
                {
                    break;
                }

                Vector3 direction = remaining / distance;

                if (!FindContact(Position, direction, distance, out Contact contact, grounded ? GrazingReach : Skin))
                {
                    Position += remaining;
                    break;
                }

                Position += direction * contact.Distance;
                remaining -= direction * contact.Distance;
                withoutClimb *= 1f - contact.Distance / distance;

                if (TryLand(contact, remaining))
                {
                    ApplyGroundContact();
                }
                else if (!grounded || !TryStepUp(ref remaining, ref withoutClimb))
                {
                    AddObstruction(contact.Normal);
                }

                remaining = Constrain(remaining, ref withoutClimb);
            }

            // Height gained by following a slope is given back, so running over its crest does not launch the character.
            float climbed = Mathf.Max(0f, Vector3.Dot(Position, Up) - startHeight);

            if (grounded && !IsLeavingGround(velocity, groundNormal))
            {
                // Never less than what counts as standing, or a character that cannot step would hover there.
                float maxDrop = Mathf.Max(stepHeight + climbed, GroundTolerance);

                // A correction larger than the move itself would be seen.
                float maxSlide = Mathf.Max(Vector3.ProjectOnPlane(Position - startPosition, Up).magnitude, GroundTolerance);

                if (FindGroundAt(Position, maxDrop, out Contact ground, out Vector3 snapNormal, out Contact blocker, fast: false))
                {
                    Position -= Up * ground.Distance;
                    groundNormal = snapNormal;
                    ApplyGroundContact();
                }
                else if (TrySettle(blocker, out Vector3 guided, out snapNormal, out Vector3 bankNormal, out _)
                    || (TryDescendAlongObstructions(Position, Vector3.ProjectOnPlane(velocity, Up).normalized, maxDrop, false, blocker, out guided, out snapNormal, out bankNormal, out _)
                        && Vector3.ProjectOnPlane(guided - Position, Up).sqrMagnitude <= maxSlide * maxSlide))
                {
                    Position = guided;
                    groundNormal = snapNormal;
                    intentBlocked |= Vector3.Dot(trackedIntent, FlattenObstruction(bankNormal)) < -ObstructionTolerance;
                    ApplyGroundContact();
                }
            }
        }

        private bool IsSteepBank(Vector3 normal)
        {
            return !IsWalkable(normal) && Vector3.Dot(normal, Up) > PlaneTolerance;
        }

        /// <summary>
        /// Where the way leads down beside a steep bank, the bank would hold the capsule up off the next lower ground. Walks
        /// the next strides ahead and returns the wall that leads past the bank from now on, instead of a push at the drop.
        /// <paramref name="bankAhead"/> is the horizontal normal of that bank, <paramref name="blocking"/> that of what stands
        /// in the way of this very move, or zero.
        /// </summary>
        private bool FindBankGuide(Vector3 planarMove, Vector3 carry, out Vector3 wall, out Vector3 bankAhead, out Vector3 blocking)
        {
            wall = default;
            bankAhead = Vector3.zero;
            blocking = Vector3.zero;
            float tick = planarMove.magnitude;

            if (tick < MinStepProgress || stepHeight <= 0f)
            {
                return false;
            }

            Vector3 heading = planarMove / tick;
            float look = Mathf.Max(0.65f, Radius * 1.75f);
            float strideStep = Mathf.Max(0.11f, Radius * 0.45f);
            Vector3 start = Position;

            // The surroundings already stand where they will be at the end of the move: look ahead from where they carry the character.
            float carried = carry.magnitude;

            if (carried > MinMove)
            {
                Vector3 direction = carry / carried;
                start += direction * (FindContactFast(start, direction, carried, out Contact inTheWay) ? inTheWay.Distance : carried);
            }

            if (!HasBankBeside(start, heading))
            {
                return false;
            }

            Vector3 pos = start;
            Vector3 outward = Vector3.zero;
            int lastNeeded = -1;
            float done = 0f;
            int count = 0;
            int known = 0;
            bool onFlat = Vector3.Dot(groundNormal, Up) > 0.999f;

            while (done < look && known < trail.Length)
            {
                float stride = count++ == 0 ? tick : strideStep;
                done += stride;

                float raise = 0f;
                Vector3 next = SweepHorizontal(pos, heading * stride, out bool hitRiser, out Vector3 touched);
                blocking = count == 1 ? FlattenObstruction(touched) : blocking;

                if (hitRiser)
                {
                    raise = FindContact(pos, Up, stepHeight, out Contact ceiling) ? ceiling.Distance : stepHeight;
                    if (raise > MinStepProgress)
                    {
                        next = SweepHorizontal(pos + Up * raise, heading * stride, out _, out _);
                    }
                    else
                    {
                        raise = 0f;
                    }
                }

                if (raise == 0f && onFlat && IsFlatBelow(next))
                {
                    trail[known++] = pos = next;
                    continue;
                }

                float drop = raise + stepHeight;

                if (FindGroundAt(next, drop, out Contact ground, out _, out Contact blocker, fast: true))
                {
                    pos = next - Up * ground.Distance;
                }
                else if (TryDescendAlongObstructions(next, heading, drop, true, blocker, out Vector3 lower, out _, out Vector3 bankNormal, out _))
                {
                    Vector3 bank = Vector3.ProjectOnPlane(bankNormal, Up).normalized;

                    // Raised, but no higher than before: that was a wall, not a step. Up a slope it can be the bank that holds it back.
                    if (raise > 0f && GetClimb(heading) <= 0f && Vector3.Dot(lower - pos, Up) <= ContactMargin)
                    {
                        break;
                    }

                    // The edge of a gap also holds the capsule for a while, but it is left behind: there is no floor to keep to.
                    // Along an even slope the real move slides along the bank by itself and needs no guide.
                    bool isEven = Mathf.Abs(Vector3.Dot(lower - start, Up) - GetClimb(lower - start)) <= EvenTolerance;

                    if (!isEven && HasFloorBelow(lower, bank))
                    {
                        Vector3 face = FlattenObstruction(bankNormal);

                        // Where the bank bends, the part that faces the intent most counts.
                        if (bankAhead == Vector3.zero || Vector3.Dot(trackedIntent, face) < Vector3.Dot(trackedIntent, bankAhead))
                        {
                            bankAhead = face;
                        }

                        outward = bank;
                        lastNeeded = known;
                    }

                    // Aims at passing the bank, not at grazing it. Not within this very move, or the margin itself would be a push.
                    pos = count == 1 ? lower : lower + bank * Skin;
                }
                else
                {
                    break;
                }

                trail[known++] = pos;
            }

            if (lastNeeded < 0)
            {
                return false;
            }

            Vector3 across = Vector3.Cross(Up, heading);
            if (Vector3.Dot(across, outward) < 0f)
            {
                across = -across;
            }

            float turn = float.NegativeInfinity;

            for (int i = 0; i <= lastNeeded; i++)
            {
                Vector3 way = trail[i] - start;
                turn = Mathf.Max(turn, Mathf.Atan2(Vector3.Dot(way, across), Vector3.Dot(way, heading)));
            }

            if (turn <= 0f || turn > 135f * Mathf.Deg2Rad)
            {
                return false;
            }

            // Keep cos(turn) > 0 so ProjectOnPlane never flips displacement back into the bank.
            turn = Mathf.Min(turn, 89f * Mathf.Deg2Rad);
            wall = across * Mathf.Cos(turn) - heading * Mathf.Sin(turn);
            return true;
        }

        /// <summary>Whether the ground straight below is still at the height of the feet: then the next stride cannot lead down.</summary>
        private bool IsFlatBelow(Vector3 position)
        {
            Vector3 origin = position - capOffset;
            float reach = Radius + Skin + 2f * ContactMargin;
            return TryFindNearestRay(origin, -Up, reach, out RaycastHit hit) && hit.distance > Radius - GroundTolerance && Vector3.Dot(hit.normal, Up) > 0.999f;
        }

        private Vector3 SweepHorizontal(Vector3 origin, Vector3 move, out bool hitRiser, out Vector3 touched)
        {
            hitRiser = false;
            touched = Vector3.zero;
            Vector3 pos = origin;
            Vector3 way = move;

            for (int i = 0; i < 3; i++)
            {
                float dist = way.magnitude;
                if (dist <= MinMove)
                {
                    break;
                }

                Vector3 dir = way / dist;
                if (!FindContactFast(pos, dir, dist, out Contact side))
                {
                    pos += way;
                    break;
                }

                Vector3 reached = dir * side.Distance;
                pos += reached;

                // A step riser ahead is either a walkable step edge or a non-bank front face opposing travel.
                if (Vector3.Dot(side.Normal, Up) >= -PlaneTolerance
                    && (IsWalkableLedge(side, GetFoot(pos), out _)
                        || (!IsSteepBank(side.Normal) && Vector3.Dot(side.Normal, dir) < -0.5f)))
                {
                    hitRiser = true;
                    break;
                }

                Vector3 face = Vector3.ProjectOnPlane(side.Normal, Up);
                if (face.sqrMagnitude <= PlaneTolerance)
                {
                    break;
                }

                face.Normalize();
                touched = touched == Vector3.zero ? side.Normal : touched;
                way = Vector3.ProjectOnPlane(way - reached, face);
            }

            return pos;
        }

        /// <summary>Fast contact query for virtual lookahead: uses bare cast directly, falling back to full FindContact on overlap.</summary>
        private bool FindContactFast(Vector3 position, Vector3 direction, float distance, out Contact contact)
        {
            contact = default;
            contact.Distance = distance;
            int count = Cast(position, direction, distance + Skin);

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (IsIgnored(hit.collider))
                {
                    continue;
                }

                if (hit.distance <= 0f)
                {
                    return FindContact(position, direction, distance, out contact);
                }

                Contact candidate = GetContact(hit, direction, Skin);
                if (candidate.Distance < contact.Distance)
                {
                    contact = candidate;
                }
            }

            return contact.Collider != null;
        }

        /// <summary>
        /// Whether a look ahead can be worth it. Generous: it only costs time when wrong. The rays lead a little ahead, so they
        /// also meet a bank the character walks straight at. The lower ones find a bank that does not reach up to the first.
        /// </summary>
        private bool HasBankBeside(Vector3 position, Vector3 heading)
        {
            Vector3 origin = position - capOffset;
            Vector3 flank = Vector3.Cross(Up, heading) * 0.866f;
            Vector3 ahead = heading * 0.5f;
            Vector3 low = origin - Up * (Radius * 0.65f);
            return HasBankRay(origin, ahead + flank) || HasBankRay(origin, ahead - flank) || HasBankRay(low, ahead + flank) || HasBankRay(low, ahead - flank);
        }

        private bool HasBankRay(Vector3 origin, Vector3 direction)
        {
            int count = CastRay(origin, direction, Radius * 3.5f);

            for (int i = 0; i < count; i++)
            {
                float upward = Vector3.Dot(rayHits[i].normal, Up);

                if (upward > 0.01f && upward < minWalkableDot && !IsIgnored(rayHits[i].collider))
                {
                    return true;
                }
            }

            return false;
        }

        private int CastRay(Vector3 origin, Vector3 direction, float distance)
        {
            int count = physicsScene.Raycast(origin, direction, rayHits, distance, collisionMask, QueryTriggerInteraction.Ignore);

            while (count == rayHits.Length)
            {
                rayHits = new RaycastHit[rayHits.Length * 2];
                count = physicsScene.Raycast(origin, direction, rayHits, distance, collisionMask, QueryTriggerInteraction.Ignore);
            }

            return count;
        }

        private bool TryFindNearestRay(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            bool found = false;
            int count = CastRay(origin, direction, distance);

            for (int i = 0; i < count; i++)
            {
                if ((!found || rayHits[i].distance < nearest.distance) && !IsIgnored(rayHits[i].collider))
                {
                    nearest = rayHits[i];
                    found = true;
                }
            }

            return found;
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
            };
        }

        /// <summary>Slides down along obstructing steep faces (within maxDrop) to reach walkable ground.</summary>
        private bool TryDescendAlongObstructions(
            Vector3 start,
            Vector3 heading,
            float maxDrop,
            bool inMarch,
            in Contact initialBlocker,
            out Vector3 landed,
            out Vector3 normal,
            out Vector3 firstBank,
            out Collider support)
        {
            support = null;
            landed = start;
            normal = Up;
            firstBank = Vector3.zero;
            Vector3 candidate = start;
            float startHeight = Vector3.Dot(start, Up);
            Vector3 direction = -Up;
            int count = 0;

            if (initialBlocker.Collider != null && IsSteepBank(initialBlocker.Normal))
            {
                candidate -= Up * initialBlocker.Distance;
                firstBank = initialBlocker.Normal;
                snapPlanes[count++] = initialBlocker.Normal;
                if (!TryGetDescentDirection(heading, count, out direction))
                {
                    return false;
                }
            }

            for (int i = count; i < MaxSlideIterations; i++)
            {
                float dropped = startHeight - Vector3.Dot(candidate, Up);
                float remainingDrop = maxDrop - dropped;
                if (remainingDrop <= MinMove)
                {
                    return false;
                }

                float downDot = -Vector3.Dot(direction, Up);
                if (downDot <= MinDescent)
                {
                    return false;
                }

                float travel = remainingDrop / downDot;

                if (!FindContactWithSkin(candidate, direction, travel, 40f * Skin, out Contact contact))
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

                if (IsGroundAt(candidate, ref reached, out normal, !inMarch))
                {
                    if (!inMarch && !IsWithinSnapSlide(start, candidate, heading, firstBank, reached.Normal))
                    {
                        return false;
                    }

                    landed = candidate;
                    support = reached.Collider;
                    return true;
                }

                contact.Normal = reached.Normal;

                if (i > 0 && FindGroundAt(candidate, GroundTolerance, out Contact beside, out Vector3 besideNormal, out _, fast: inMarch))
                {
                    Vector3 settled = candidate - Up * beside.Distance;
                    if (startHeight - Vector3.Dot(settled, Up) <= maxDrop + ContactMargin)
                    {
                        if (!inMarch && !IsWithinSnapSlide(start, settled, heading, firstBank, beside.Normal))
                        {
                            return false;
                        }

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

                if (firstBank == Vector3.zero && IsSteepBank(contact.Normal))
                {
                    firstBank = contact.Normal;
                }

                snapPlanes[count++] = contact.Normal;
                if (!TryGetDescentDirection(heading, count, out direction))
                {
                    return false;
                }
            }

            return false;
        }

        private bool IsWithinSnapSlide(Vector3 start, Vector3 landed, Vector3 heading, Vector3 bankNormal, Vector3 contactNormal)
        {
            float lateralSqr = Vector3.ProjectOnPlane(landed - start, Up).sqrMagnitude;

            // Reactive snap-down is a bounded safety net, not a single-tick sideways teleport.
            if (lateralSqr > MaxSnapSlide * MaxSnapSlide)
            {
                return false;
            }

            if (IsWalkable(contactNormal)
                || Vector3.Dot(contactNormal, heading) <= 0.1f
                || lateralSqr <= GroundTolerance * GroundTolerance)
            {
                return true;
            }

            return HasFloorBelow(landed, Vector3.ProjectOnPlane(bankNormal, Up).normalized);
        }

        private bool HasFloorBelow(Vector3 position, Vector3 bankOut)
        {
            Vector3 foot = GetFoot(position);
            return HasGroundAStepBelow(foot) || (bankOut != Vector3.zero && HasGroundAStepBelow(foot + bankOut * (Radius * 0.5f)));
        }

        private bool TryGetDescentDirection(Vector3 heading, int count, out Vector3 direction)
        {
            if (count == 1 && heading != Vector3.zero && IsSteepBank(snapPlanes[0]))
            {
                Vector3 across = Vector3.Cross(snapPlanes[0], heading);
                float mag = across.magnitude;
                if (mag > PlaneTolerance)
                {
                    across /= mag;
                    if (Vector3.Dot(across, Up) > 0f)
                    {
                        across = -across;
                    }

                    if (-Vector3.Dot(across, Up) > 0.3f)
                    {
                        direction = across;
                        return true;
                    }
                }
            }

            Vector3 next = ClipToPlanes(-Up, snapPlanes, count);
            float nextMag = next.magnitude;
            if (nextMag <= MinDescent)
            {
                direction = Vector3.zero;
                return false;
            }

            direction = next / nextMag;
            return true;
        }

        private bool TryLand(in Contact contact, Vector3 remaining)
        {
            Vector3 normal = contact.Normal;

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
            groundNormal = normal;

            for (int i = 0; i < planeCount; i++)
            {
                planes[i] = FlattenObstruction(planes[i]);
            }

            return true;
        }

        private void ApplyGroundContact()
        {
            bool movesIntoGround = Vector3.Dot(resolvedVelocity, groundNormal) < 0f;

            // Upward too: where the ground rises at least as fast, that speed has no effect and must not linger.
            resolvedVelocity = Vector3.ProjectOnPlane(resolvedVelocity, Up);
            sideVelocity = Vector3.ProjectOnPlane(sideVelocity, Up);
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
            bool isCeilingAhead = Vector3.Dot(normal, Up) < 0f && Vector3.Dot(trackedIntent, Up) > ObstructionTolerance
                && Vector3.Dot(trackedIntent, normal) < -ObstructionTolerance;

            if (grounded)
            {
                normal = FlattenObstruction(normal);
            }

            planes[planeCount++] = normal;
            ClipVelocities();

            if (isCeilingAhead || Vector3.Dot(trackedIntent, normal) < -ObstructionTolerance)
            {
                intentBlocked = true;
            }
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

        private bool TryStepUp(ref Vector3 remaining, ref Vector3 withoutClimb)
        {
            Vector3 forward = Vector3.ProjectOnPlane(remaining, Up);
            float forwardDistance = forward.magnitude;

            if (forwardDistance < MinStepProgress)
            {
                return false;
            }

            Vector3 direction = forward / forwardDistance;
            float raise = FindContact(Position, Up, stepHeight, out Contact ceiling) ? ceiling.Distance : stepHeight;
            Vector3 candidate = Position + Up * raise;
            float progress = FindContact(candidate, direction, forwardDistance, out Contact wall) ? wall.Distance : forwardDistance;

            if (progress < MinStepProgress)
            {
                return false;
            }

            candidate += direction * progress;

            if (!FindContact(candidate, -Up, raise, out Contact landing))
            {
                return false;
            }

            Vector3 foot = GetFoot(Position);

            if (landing.HasPoint && Vector3.Dot(landing.Point - foot, Up) > stepHeight + Skin)
            {
                return false;
            }

            Vector3 normal = landing.Normal;

            if ((!IsWalkable(normal) || IsInsideSteepFace(landing, out _)) && !IsWalkableLedge(landing, foot, out normal))
            {
                return false;
            }

            Position = candidate - Up * landing.Distance;
            groundNormal = normal;
            remaining = forward - direction * progress;
            withoutClimb = Vector3.ProjectOnPlane(withoutClimb, Up) * (1f - progress / forwardDistance);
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
                float height = Mathf.Max(Vector3.Dot(withoutClimb, Up) + GetClimb(withoutClimb), GetClimb(clipped));
                Vector3 following = Vector3.ProjectOnPlane(clipped, Up) + Up * height;
                clipped = IsAllowedByPlanes(following, displacement.magnitude) ? following : clipped;
            }

            displacement = clipped;

            if (grounded && Vector3.Dot(displacement, groundNormal) < 0f)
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

        private bool IsLeavingGround(Vector3 velocity, Vector3 normal)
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

        private bool IsWalkable(Vector3 normal)
        {
            return Vector3.Dot(normal, Up) >= minWalkableDot;
        }

        private bool FindGround(float distance, out Contact contact, out Vector3 normal)
        {
            if (FindGroundAt(Position, distance, out contact, out normal, out Contact blocker, fast: false))
            {
                return true;
            }

            contact = blocker;
            return TrySettle(blocker, out _, out normal, out _, out contact.Collider);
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

            return (TryDescendAlongObstructions(Position, Vector3.zero, GroundTolerance, false, blocker, out landed, out normal, out bankNormal, out support)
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

        private bool FindGroundAt(Vector3 probePos, float distance, out Contact contact, out Vector3 normal, out Contact blocker, bool fast)
        {
            blocker = default;

            // In fast lookahead mode, start directly at Skin - ContactMargin so grazing a bank or terrain succeeds in 1 cast.
            if (!fast && TryFindGroundWithSkinAt(probePos, Skin, distance, false, out contact, out normal, out bool isGround, out blocker))
            {
                return isGround;
            }

            if (TryFindGroundWithSkinAt(probePos, Skin - ContactMargin, distance, fast, out contact, out normal, out isGround, out blocker))
            {
                return isGround;
            }

            if (!FindContact(probePos, -Up, distance, out contact))
            {
                return false;
            }

            bool isFirstGround = IsGroundAt(probePos, ref contact, out normal, !fast);
            blocker = contact;
            return isFirstGround || FindGroundBesideAt(probePos, distance, fast, ref contact, ref normal);
        }

        /// <summary>
        /// At the foot of a steep slope the slope and the floor stop the capsule at the same distance, and either may be
        /// reported. Looks for ground that is reached together with the steep contact, which still limits the distance.
        /// </summary>
        private bool FindGroundBesideAt(Vector3 probePos, float distance, bool fast, ref Contact contact, ref Vector3 normal)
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

                if (IsGroundAt(probePos, ref candidate, out Vector3 candidateNormal, !fast))
                {
                    found = true;
                    nearest = candidate.Distance;
                    normal = candidateNormal;
                    contact = candidate;
                    contact.Distance = Mathf.Min(nearest, limit);
                }
            }

            // PhysX returns at most one hit per collider: on a non-convex mesh/terrain a steep bank triangle can hide the floor.
            if (!fast && !found && !IsConvex(contact.Collider) && IsSteepBank(contact.Normal))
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
        private bool TryFindGroundWithSkinAt(Vector3 probePos, float margin, float distance, bool fast, out Contact ground, out Vector3 normal, out bool isGround, out Contact nearestBlocker)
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
                    candidate = new Contact
                    {
                        Collider = hit.collider,
                        Normal = hit.normal,
                        Distance = Mathf.Max(0f, hit.distance - Skin - (Skin - margin) / approach),
                        Point = hit.point,
                        HasPoint = true,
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

                if (candidate.Distance < nearestGround && IsGroundAt(probePos, ref candidate, out Vector3 candidateNormal, !fast))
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

            if (!fast && !isGround && nearestBlocker.Collider != null && !IsConvex(nearestBlocker.Collider) && IsSteepBank(nearestBlocker.Normal))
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

            GetPhysicsPose(other, out Vector3 otherPosition, out Quaternion otherRotation);
            float travelled = 0f;

            for (int i = 0; i < MaxAdvanceIterations; i++)
            {
                Vector3 center = probePos - capOffset - Up * travelled;
                Vector3 point = Physics.ClosestPoint(center, other, otherPosition, otherRotation);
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
                    contact = new Contact { Collider = other, Normal = normal, Distance = travelled, Point = point, HasPoint = true };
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
        /// The normal may be that of an edge instead of the surface behind it, unless an exact one is asked for. A contact with a steep
        /// face that looked walkable gets the normal of that face, so that the search goes on as beside any other bank.
        /// </summary>
        private bool IsGroundAt(Vector3 probePos, ref Contact contact, out Vector3 normal, bool exactNormal = true)
        {
            normal = contact.Normal;

            if (IsWalkable(normal) && (!exactNormal || Vector3.Dot(normal, Up) > 0.9999f))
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
                if (!exactNormal || !IsInsideSteepFace(contact, out Vector3 faceNormal))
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
            // stairs when the next tread lies a step below that edge, and the one after it a step below the foot.
            Vector3 beforeEdge = contact.Point + Vector3.ProjectOnPlane(contact.Normal, Up).normalized * MinTreadDepth;
            return IsWalkableLedge(contact, contact.Point, out normal) && HasGroundAStepBelow(beforeEdge) && HasGroundAStepBelow(foot)
                && IsExposed(foot + Up * Radius, contact);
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

        private bool HasGroundAStepBelow(Vector3 point)
        {
            return TryFindNearestRay(point + Up * LedgeProbe, -Up, LedgeProbe + stepHeight + Skin, out RaycastHit hit) && IsWalkable(hit.normal);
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

            if (!contact.Collider.Raycast(new Ray(origin, -Up), out RaycastHit hit, height + 2f * LedgeProbe) || !IsWalkable(hit.normal))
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

            // Casts ignore colliders they start inside of, so those are handled first.
            float mostOpposed = -PlaneTolerance;
            int count = Overlap(position);

            for (int i = 0; i < count; i++)
            {
                if (!ComputePenetration(position, overlaps[i], ContactMargin, out Vector3 normal, out _))
                {
                    continue;
                }

                float dot = Vector3.Dot(direction, normal);

                if (dot < mostOpposed)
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
            if (OwnCollider == null)
            {
                return false;
            }

            Rigidbody body = OwnCollider.attachedRigidbody;
            return other == OwnCollider
                || (body != null && other.attachedRigidbody == body)
                || Physics.GetIgnoreCollision(OwnCollider, other);
        }

        private int Cast(Vector3 position, Vector3 direction, float distance, float margin = 0f)
        {
            while (true)
            {
                int count = physicsScene.CapsuleCast(position - capOffset, position + capOffset, Radius + margin, direction, hits, distance, collisionMask, QueryTriggerInteraction.Ignore);

                if (count < hits.Length)
                {
                    return count;
                }

                hits = new RaycastHit[hits.Length * 2];
            }
        }

        private void Depenetrate(Vector3 expectedMove)
        {
            Vector3 start = Position;

            // One pass more than the limit, to see whether the last push was enough.
            for (int iteration = 0; iteration <= MaxDepenetrationIterations; iteration++)
            {
                bool moved = false;
                bool isInside = false;
                int count = Overlap(Position);

                for (int i = 0; i < count; i++)
                {
                    if (!ComputePenetration(Position, overlaps[i], ContactMargin, out Vector3 normal, out float depth))
                    {
                        // Inside a mesh, PhysX may find the overlap but no way out of it. For a convex one the overlap is wrong.
                        isInside |= !IsConvex(overlaps[i]) && !IsIgnored(overlaps[i]);
                        continue;
                    }

                    // The move is not expected to clear what these pushes add: between two surfaces, each push would
                    // then press the character further into the other one.
                    float push = depth + Skin;
                    float added = Mathf.Max(0f, Vector3.Dot(start - Position, normal));
                    push -= Mathf.Clamp(Vector3.Dot(expectedMove, normal), 0f, Mathf.Max(0f, push - added));

                    if (push > PlaneTolerance)
                    {
                        Position += normal * push;
                        moved = true;
                    }
                }

                if (!moved)
                {
                    if (isInside)
                    {
                        break;
                    }

                    return;
                }
            }

            // Crushed: no free place nearby. Staying put is safer than ending up on the far side of a wall or floor.
            Position = start;
        }

        private int Overlap(Vector3 position, float margin = ContactMargin)
        {
            while (true)
            {
                int count = physicsScene.OverlapCapsule(position - capOffset, position + capOffset, Radius + margin, overlaps, collisionMask, QueryTriggerInteraction.Ignore);

                if (count < overlaps.Length)
                {
                    return count;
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

            CapsuleCollider probe = GetPenetrationProbe();
            probe.radius = Radius + margin;
            probe.height = Height + 2f * margin;

            // Always reports false for a disabled collider. Enabled only for this call, so no query can ever see it.
            probe.enabled = true;
            GetPhysicsPose(other, out Vector3 otherPosition, out Quaternion otherRotation);
            bool penetrates = Physics.ComputePenetration(probe, position, rotation, other, otherPosition, otherRotation, out normal, out depth);
            probe.enabled = false;
            depth -= margin;
            return penetrates;
        }

        /// <summary>Where the queries see the collider. The transform of a body that moved in this tick is still behind.</summary>
        private static void GetPhysicsPose(Collider other, out Vector3 position, out Quaternion rotation)
        {
            position = other.transform.position;
            rotation = other.transform.rotation;
            Rigidbody body = other.attachedRigidbody;

            if (body != null)
            {
                Quaternion turn = body.rotation * Quaternion.Inverse(body.transform.rotation);
                position = body.position + turn * (position - body.transform.position);
                rotation = turn * rotation;
            }
        }

        /// <summary>ComputePenetration needs a collider instance. One capsule serves every motor.</summary>
        private static CapsuleCollider GetPenetrationProbe()
        {
            if (penetrationProbe == null)
            {
                GameObject go = new("KinematicMotor.PenetrationProbe");

                if (Application.isPlaying)
                {
                    // Not HideAndDontSave: that would outlive play mode and leak one probe per domain reload.
                    go.hideFlags = HideFlags.HideInHierarchy;
                    UnityEngine.Object.DontDestroyOnLoad(go);
                }
                else
                {
                    go.hideFlags = HideFlags.HideAndDontSave;
                }

                penetrationProbe = go.AddComponent<CapsuleCollider>();
                penetrationProbe.enabled = false;
            }

            return penetrationProbe;
        }
    }
}
