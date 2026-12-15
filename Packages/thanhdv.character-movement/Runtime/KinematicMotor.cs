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

        /// <summary>Upward speed that counts as rising. Less may be rounding error.</summary>
        internal const float SpeedTolerance = 1e-3f;

        private const float GroundTolerance = 0.01f;
        private const float LedgeProbe = 0.01f;
        private const float MinMove = 1e-7f;
        private const float PlaneTolerance = 1e-5f;
        private const float MinStepProgress = 1e-4f;
        private const float ObstructionTolerance = 0.01f;

        /// <summary>Slope, as a sine, from which on a trough leads down. Less may be rounding error.</summary>
        private const float MinDescent = 1e-3f;
        private const int MaxSlideIterations = 6;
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
        private Collider[] overlaps = new Collider[16];
        private RaycastHit[] hits = new RaycastHit[16];
        private int planeCount;

        // Valid during Move only.
        private Vector3 trackedIntent;
        private Vector3 resolvedVelocity;
        private Vector3 sideVelocity;
        private bool intentBlocked;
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

            bool supported = FindGround(GroundTolerance, out Contact ground, out _);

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
            float startHeight = Vector3.Dot(Position, Up);

            for (int i = 0; i < MaxSlideIterations; i++)
            {
                float distance = remaining.magnitude;

                if (distance <= MinMove)
                {
                    break;
                }

                Vector3 direction = remaining / distance;

                if (!FindContact(Position, direction, distance, out Contact contact))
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

            if (grounded && !IsLeavingGround(velocity, groundNormal) && FindGround(stepHeight + climbed, out Contact ground, out groundNormal))
            {
                Position -= Up * ground.Distance;
                ApplyGroundContact();
            }
        }

        private bool TryLand(in Contact contact, Vector3 remaining)
        {
            Vector3 normal = contact.Normal;

            // Already on the ground, an edge is there to step up, also where the ground leads down.
            bool isGround = IsWalkable(normal)
                || (!grounded && Vector3.Dot(remaining, Up) < 0f && IsWalkableLedge(contact, GetFoot(Position), out normal));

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

            if (!IsWalkable(normal) && !IsWalkableLedge(landing, foot, out normal))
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
            float scale = vector.magnitude;

            // No tolerance here: even a tiny part left pointing into a wall hits it again and stops all movement.
            if (IsAllowedByPlanes(vector, 0f))
            {
                return vector;
            }

            for (int i = 0; i < planeCount; i++)
            {
                Vector3 clipped = Vector3.ProjectOnPlane(vector, planes[i]);

                if (Vector3.Dot(vector, planes[i]) < 0f && IsAllowedByPlanes(clipped, scale))
                {
                    return clipped;
                }
            }

            for (int i = 0; i < planeCount; i++)
            {
                for (int j = i + 1; j < planeCount; j++)
                {
                    Vector3 alongCrease = Vector3.Project(vector, Vector3.Cross(planes[i], planes[j]));

                    if (IsAllowedByPlanes(alongCrease, scale))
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
            for (int i = 0; i < planeCount; i++)
            {
                if (Vector3.Dot(vector, planes[i]) < -PlaneTolerance * scale)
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

        private Vector3 RemoveDownward(Vector3 velocity)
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
            normal = Up;

            if (!FindContact(Position, -Up, distance, out contact))
            {
                return false;
            }

            // Ledge first: on an edge the capsule's own normal is tilted even when the surface is flat.
            return IsWalkableLedge(contact, GetFoot(Position), out normal) || IsWalkable(normal)
                || FindGroundBeside(distance, ref contact, ref normal);
        }

        /// <summary>
        /// At the foot of a steep slope the slope and the floor stop the capsule at the same distance, and either may be
        /// reported. Looks for ground that is reached together with the steep contact, which still limits the distance.
        /// </summary>
        private bool FindGroundBeside(float distance, ref Contact contact, ref Vector3 normal)
        {
            float limit = contact.Distance;
            float nearest = limit + ContactMargin;
            bool found = false;
            int count = Cast(Position, -Up, distance + Skin);

            for (int i = 0; i < count; i++)
            {
                if (!TryGetContact(hits[i], Position, -Up, distance, out Contact candidate) || candidate.Distance >= nearest)
                {
                    continue;
                }

                if (IsWalkableLedge(candidate, GetFoot(Position), out Vector3 candidateNormal) || IsWalkable(candidateNormal))
                {
                    found = true;
                    nearest = candidate.Distance;
                    normal = candidateNormal;
                    contact = candidate;
                    contact.Distance = Mathf.Min(nearest, limit);
                }
            }

            return found;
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
        /// </summary>
        private bool FindContact(Vector3 position, Vector3 direction, float distance, out Contact contact)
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
            count = Cast(position, direction, distance + Skin);

            for (int i = 0; i < count; i++)
            {
                if (TryGetContact(hits[i], position, direction, distance, out Contact candidate) && candidate.Distance < contact.Distance)
                {
                    contact = candidate;
                }
            }

            return contact.Collider != null;
        }

        private bool TryGetContact(in RaycastHit hit, Vector3 position, Vector3 direction, float distance, out Contact contact)
        {
            contact = default;

            if (IsIgnored(hit.collider))
            {
                return false;
            }

            // Distance zero marks a collider that the cast started inside of.
            if (hit.distance <= 0f)
            {
                return TryGetNearContact(hit.collider, position, direction, distance, out contact);
            }

            float approach = Mathf.Max(-Vector3.Dot(direction, hit.normal), PlaneTolerance);
            contact.Collider = hit.collider;
            contact.Normal = hit.normal;
            contact.Distance = Mathf.Max(0f, hit.distance - Skin / approach);
            contact.Point = hit.point;
            contact.HasPoint = true;
            return true;
        }

        /// <summary>
        /// Close to a box, above all to a large one, a cast may report an overlap that is not there. ComputePenetration is
        /// exact, so a thicker capsule tells how far the surface is. Advances by that gap until it is closed.
        /// </summary>
        private bool TryGetNearContact(Collider other, Vector3 position, Vector3 direction, float distance, out Contact contact)
        {
            contact = default;

            // Other shapes do not have this problem, and a thicker capsule would touch several of their faces at once.
            if (!IsConvex(other))
            {
                return false;
            }

            float reach = distance + Skin;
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

        private int Cast(Vector3 position, Vector3 direction, float distance)
        {
            while (true)
            {
                int count = physicsScene.CapsuleCast(position - capOffset, position + capOffset, Radius, direction, hits, distance, collisionMask, QueryTriggerInteraction.Ignore);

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

        private int Overlap(Vector3 position)
        {
            while (true)
            {
                int count = physicsScene.OverlapCapsule(position - capOffset, position + capOffset, Radius + ContactMargin, overlaps, collisionMask, QueryTriggerInteraction.Ignore);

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
