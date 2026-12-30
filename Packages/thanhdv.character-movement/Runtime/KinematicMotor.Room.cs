using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    // Looks around once in a tick. Where there is nothing but the floor, or nothing at all, the way needs no queries.
    internal sealed partial class KinematicMotor
    {
        /// <summary>The capsule stays farther than this above the floor, so that nothing below that can be closer than <see cref="ContactMargin"/>.</summary>
        private const float RoomMargin = 2f * ContactMargin;

        /// <summary>For what the character gets faster in this tick or is pushed by others.</summary>
        private const float RoomToSpare = 0.05f;

        /// <summary>With more than that around there is hardly ever just a floor.</summary>
        private const int MaxRoomColliders = 4;

        /// <summary>With more than that around, the physics is as fast.</summary>
        private const int MaxNear = 16;

        /// <summary>What seems to be closer than this may touch. And the same for each meter from the origin.</summary>
        private const float NearTolerance = 1e-3f;
        private const float NearTolerancePerMeter = 5e-7f;

        // For as long as the world around cannot have changed, like the known ground.
        private bool isRoomKnown;
        private bool isRoomOpen;
        private float roomReach;
        private Vector3 roomPlace;
        private Vector3 roomCapOffset;

        /// <summary>The only thing there, whether it is open or not. Null as well when there is nothing.</summary>
        private Collider onlyInRoom;

        // A plane that nothing there is above. No collider when nothing is there at all.
        private Collider roomFloor;
        private Vector3 roomNormal;
        private float roomHeight;

        /// <summary>Something else there is as high as the floor, so it may carry the character as well.</summary>
        private bool isFloorShared;

        /// <summary>What a ray against that normal has hit from where it looked around, if it is known.</summary>
        private RaycastHit roomHit;
        private bool isRoomHitKnown;

        private bool isFreeKnown;
        private Vector3 knownFreePlace;

        /// <summary>What it has in common with those around it, for as long as the room is known. Or null.</summary>
        private Surroundings.Area area;

        // The bounds of all that reaches into a box around the character, but for other characters. So most of what cannot touch it
        // is told without a query.
        private readonly Vector3[] nearMin = new Vector3[MaxNear];
        private readonly Vector3[] nearMax = new Vector3[MaxNear];
        private Vector3 nearFrom;
        private Vector3 nearTo;
        private int nearCount;
        private int nearAge = -1;

        /// <summary>
        /// The capsule touches the floor where that is nearest. Something convex is never above the plane through that point, so what
        /// goes along that plane never meets it.
        /// </summary>
        /// <param name="way">About how far the character goes in this tick.</param>
        private void LookAround(float way)
        {
            isRoomOpen = false;
            area = null;
            nearAge = -1;
            isRoomKnown = carrierFilter == CarrierFilter.None && frameFilter == FrameFilter.None;

            if (!isRoomKnown)
            {
                return;
            }

            roomPlace = Position;
            roomCapOffset = capOffset;
            roomReach = way + BankReach + RoomToSpare;

            // Those around it have seen the same floor. Where there is more than that, only what is really near counts.
            bool isSettled = LeavesMoversAside && (TryOpenRoom(FindNearInArea()) || (onlyInRoom is not null && roomFloor is not null));

            if (!isSettled)
            {
                FindBoundsNear();
                TryOpenRoom(FindNear());
            }
        }

        private int FindNear()
        {
            int found = Overlap(Position, roomReach);
            int count = 0;

            for (int i = 0; i < found; i++)
            {
                if (!IsIgnored(overlaps[i]))
                {
                    overlaps[count++] = overlaps[i];
                }
            }

            return count;
        }

        /// <summary>The same from what is known around here already, but as if everything were as large as its bounds.</summary>
        /// <returns>More than there can be when that is not known.</returns>
        private int FindNearInArea()
        {
            Vector3 extents = new(Mathf.Abs(capOffset.x), Mathf.Abs(capOffset.y), Mathf.Abs(capOffset.z));
            Bounds bounds = new(Position, 2f * (extents + (Radius + roomReach + Skin) * Vector3.one));
            area = Surroundings.Find(physicsScene, collisionMask, bounds, BankRayLength * Radius);

            if (area == null)
            {
                return MaxRoomColliders + 1;
            }

            int count = 0;

            for (int i = 0; i < area.Count && count <= MaxRoomColliders; i++)
            {
                if (bounds.Intersects(area.GetBounds(i)) && !IsIgnored(area.GetCollider(i)))
                {
                    overlaps[count++] = area.GetCollider(i);
                }
            }

            return count;
        }

        /// <summary>Where there is more than a floor, for <see cref="MayTouch"/>.</summary>
        private void FindBoundsNear()
        {
            if (area == null || !Up.Equals(Vector3.up))
            {
                return;
            }

            // As far as the character steps up and goes in this tick, and a little more.
            float wide = 2f * (Radius + 2f * roomReach + stepHeight);
            Bounds bounds = new(Position, new(wide, wide + 2f * Mathf.Abs(capOffset.y), wide));

            if (!area.Contains(bounds))
            {
                return;
            }

            nearFrom = bounds.min;
            nearTo = bounds.max;
            nearCount = 0;

            for (int i = 0; i < area.Count; i++)
            {
                Bounds other = area.GetBounds(i);

                if (!bounds.Intersects(other))
                {
                    continue;
                }

                if (nearCount == MaxNear)
                {
                    return;
                }

                nearMin[nearCount] = other.min;
                nearMax[nearCount++] = other.max;
            }

            nearAge = Surroundings.Age;
        }

        /// <summary>
        /// False when nothing comes that close to an upright capsule, a sphere or a point on that way for sure. What the bounds of
        /// something are apart along one direction, they stay apart, but for how far the way leads against that.
        /// </summary>
        private bool MayTouch(Vector3 lower, Vector3 upper, float radius, Vector3 way)
        {
            if (nearAge != Surroundings.Age || !isRoomKnown || !LeavesMoversAside || lower.x != upper.x || lower.z != upper.z)
            {
                return true;
            }

            float low = Mathf.Min(lower.y, upper.y);
            float high = Mathf.Max(lower.y, upper.y);
            float reach = radius + NearTolerance + NearTolerancePerMeter * (Mathf.Abs(lower.x) + Mathf.Abs(high) + Mathf.Abs(lower.z));

            if (Mathf.Min(lower.x, lower.x + way.x) - reach < nearFrom.x || Mathf.Max(lower.x, lower.x + way.x) + reach > nearTo.x
                || Mathf.Min(low, low + way.y) - reach < nearFrom.y || Mathf.Max(high, high + way.y) + reach > nearTo.y
                || Mathf.Min(lower.z, lower.z + way.z) - reach < nearFrom.z || Mathf.Max(lower.z, lower.z + way.z) + reach > nearTo.z)
            {
                return true;
            }

            for (int i = 0; i < nearCount; i++)
            {
                ref Vector3 min = ref nearMin[i];
                ref Vector3 max = ref nearMax[i];
                float x = lower.x < min.x ? lower.x - min.x : lower.x > max.x ? lower.x - max.x : 0f;
                float y = high < min.y ? high - min.y : low > max.y ? low - max.y : 0f;
                float z = lower.z < min.z ? lower.z - min.z : lower.z > max.z ? lower.z - max.z : 0f;
                float gap = x * x + y * y + z * z;

                if (gap <= reach * reach)
                {
                    return true;
                }

                float closer = -(x * way.x + y * way.y + z * way.z);

                if (closer > 0f)
                {
                    gap = Mathf.Sqrt(gap);

                    if (gap - closer / gap <= reach)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Whether a ray that looks for banks from here may meet one. Where all is upright or level around, there is none.</summary>
        private bool MayMeetBank(Vector3 position)
        {
            Vector3 center = position - capOffset;
            Bounds bounds = new(center, 2f * (BankRayLength * Radius + Skin) * Vector3.one);
            return !isRoomKnown || area == null || !area.Contains(bounds) || area.MayLean(bounds, center, Up, minWalkableDot);
        }

        /// <param name="count">So many of <see cref="overlaps"/> are near, and nothing else.</param>
        private bool TryOpenRoom(int count)
        {
            onlyInRoom = roomFloor = null;
            isRoomHitKnown = isFloorShared = false;

            if (count == 0)
            {
                isRoomOpen = true;
                roomNormal = Vector3.zero;
                roomHeight = -1f;
                return true;
            }

            onlyInRoom = count == 1 ? overlaps[0] : null;

            if (count > MaxRoomColliders || !TryFindFloorBelow(count, out Vector3 point))
            {
                return false;
            }

            roomHeight = Vector3.Dot(point, roomNormal) + Radius;

            for (int i = 0; i < count; i++)
            {
                bool isFloor = ReferenceEquals(overlaps[i], roomFloor);

                if (!IsBelowFloor(overlaps[i], EdgeTolerance) && !(isFloor && IsConvex(roomFloor)))
                {
                    return false;
                }

                isFloorShared |= !isFloor && !IsBelowFloor(overlaps[i], -ContactMargin);
            }

            isRoomOpen = true;
            return true;
        }

        private bool TryFindFloorBelow(int count, out Vector3 point)
        {
            Ray down = new(LowerCenter, -Up);
            float farthest = Radius + roomReach + EdgeTolerance;
            float distance = farthest;
            float second = float.PositiveInfinity;
            point = roomNormal = Vector3.zero;

            for (int i = 0; i < count; i++)
            {
                if (overlaps[i].Raycast(down, out RaycastHit hit, farthest))
                {
                    if (roomFloor is not null && hit.distance >= distance)
                    {
                        second = Mathf.Min(second, hit.distance);
                        continue;
                    }

                    second = roomFloor is null ? second : distance;
                    distance = hit.distance;
                    roomFloor = overlaps[i];
                    roomNormal = hit.normal;
                    point = hit.point;
                    roomHit = hit;
                    isRoomHitKnown = roomNormal.Equals(Up);
                }
            }

            // Which one of two that lie at the same height it stands on must not depend on the order in which they were found.
            if (roomFloor == null || second - distance <= EdgeTolerance || !IsWalkable(roomNormal))
            {
                return false;
            }

            // On a slope that is not straight below.
            return Vector3.Dot(roomNormal, Up) > 0.99999f
                || (roomFloor.Raycast(new Ray(LowerCenter, -roomNormal), out RaycastHit touched, distance) && IsOnFloor(touched, out point));

            bool IsOnFloor(in RaycastHit hit, out Vector3 at)
            {
                at = hit.point;
                return (hit.normal - roomNormal).sqrMagnitude < PlaneTolerance * PlaneTolerance;
            }
        }

        private bool IsBelowFloor(Collider other, float margin)
        {
            Bounds bounds = other.bounds;
            Vector3 extents = bounds.extents;
            float size = Mathf.Abs(roomNormal.x) * extents.x + Mathf.Abs(roomNormal.y) * extents.y + Mathf.Abs(roomNormal.z) * extents.z;
            return Vector3.Dot(bounds.center, roomNormal) + size < roomHeight - Radius + margin;
        }

        private bool IsInOpenRoom(Vector3 place)
        {
            return isRoomOpen && carrierFilter == CarrierFilter.None && frameFilter == FrameFilter.None && capOffset.Equals(roomCapOffset)
                && (place - roomPlace).magnitude < roomReach - ContactMargin && GetHeightAboveFloor(place) > RoomMargin;
        }

        private float GetHeightAboveFloor(Vector3 place)
        {
            return Vector3.Dot(place - capOffset, roomNormal) - roomHeight;
        }

        /// <summary>
        /// The same as <see cref="TryFindGroundWithSkinAt"/> in an open room: only the floor can be there, where the capsule is nearest to
        /// it. A ray at the floor alone tells whether it still goes on there.
        /// </summary>
        private bool TryFindGroundInRoom(Vector3 place, float distance, out Contact ground, out Vector3 normal, out bool isGround)
        {
            ground = new Contact { Distance = distance };
            normal = Up;
            isGround = false;

            if (isFloorShared || !IsInOpenRoom(place))
            {
                return false;
            }

            if (roomFloor is null)
            {
                return IsInOpenRoom(place - Up * (distance + 2f * Skin));
            }

            float down = (GetHeightAboveFloor(place) - Skin) / Vector3.Dot(roomNormal, Up);
            float below = Mathf.Max(0f, down);
            Vector3 landed = place - Up * Mathf.Min(below, distance);

            if ((landed - roomPlace).magnitude > roomReach - 2f * Skin)
            {
                return false;
            }

            if (below >= distance)
            {
                return true;
            }

            // On a slope the capsule touches it farther down after it has come down.
            float touch = Radius + GetHeightAboveFloor(landed);
            RaycastHit hit = roomHit;

            if (!(isRoomHitKnown && place.Equals(roomPlace))
                && (!roomFloor.Raycast(new Ray(landed - capOffset, -roomNormal), out hit, touch + EdgeTolerance) || touch - hit.distance > EdgeTolerance
                    || (hit.normal - roomNormal).sqrMagnitude > PlaneTolerance * PlaneTolerance))
            {
                return false;
            }

            ground = new Contact { Collider = roomFloor, Normal = roomNormal, Distance = below, Point = hit.point, HasPoint = true, Within = Mathf.Max(0f, -down) };
            isGround = IsGroundAt(place, ref ground, out normal);
            return isGround;
        }

        /// <summary>Whether nothing is closer than <see cref="ContactMargin"/> here for sure.</summary>
        private bool IsFreeKnownAt(Vector3 place)
        {
            return isFreeKnown && place.Equals(knownFreePlace) && carrierFilter == CarrierFilter.None && frameFilter == FrameFilter.None;
        }

        private void KnowFree()
        {
            isFreeKnown = carrierFilter == CarrierFilter.None && frameFilter == FrameFilter.None;
            knownFreePlace = Position;
        }

        /// <param name="isMet">Only where it is straight below, not where the character settles beside a bank.</param>
        private bool IsGroundKnownHere(bool isMet)
        {
            return isGroundKnown && (!isMet || (isKnownGroundMet && knownSupport))
                && carrierFilter == CarrierFilter.None && frameFilter == FrameFilter.None && Position.Equals(knownPlace);
        }
    }
}
