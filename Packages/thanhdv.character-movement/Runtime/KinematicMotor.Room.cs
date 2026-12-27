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

        /// <summary>
        /// The capsule touches the floor where that is nearest. Something convex is never above the plane through that point, so what
        /// goes along that plane never meets it.
        /// </summary>
        /// <param name="way">About how far the character goes in this tick.</param>
        private void LookAround(float way)
        {
            isRoomOpen = false;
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
            Surroundings.Area area = Surroundings.Find(physicsScene, collisionMask, bounds);

            if (area == null)
            {
                return MaxRoomColliders + 1;
            }

            int count = 0;

            for (int i = 0; i < area.Count && count <= MaxRoomColliders; i++)
            {
                if (bounds.Intersects(area.BoundsOfColliders[i]) && !IsIgnored(area.Colliders[i]))
                {
                    overlaps[count++] = area.Colliders[i];
                }
            }

            return count;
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
            float distance = Radius + roomReach;
            bool isShared = false;
            point = roomNormal = Vector3.zero;

            for (int i = 0; i < count; i++)
            {
                if (overlaps[i].Raycast(down, out RaycastHit hit, distance + EdgeTolerance))
                {
                    if (Mathf.Abs(hit.distance - distance) <= EdgeTolerance && roomFloor is not null)
                    {
                        isShared = true;
                        continue;
                    }

                    isShared = false;
                    distance = hit.distance;
                    roomFloor = overlaps[i];
                    roomNormal = hit.normal;
                    point = hit.point;
                    roomHit = hit;
                    isRoomHitKnown = roomNormal.Equals(Up);
                }
            }

            // Which one of two that lie at the same height it stands on must not depend on the order in which they were found.
            if (roomFloor == null || isShared || !IsWalkable(roomNormal))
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

            float below = Mathf.Max(0f, (GetHeightAboveFloor(place) - Skin) / Vector3.Dot(roomNormal, Up));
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

            ground = new Contact { Collider = roomFloor, Normal = roomNormal, Distance = below, Point = hit.point, HasPoint = true };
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
