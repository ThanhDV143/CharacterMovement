using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    // Platforms that the character does not stand on, and that come by in the same tick: doors, crushers, other lifts.
    public sealed partial class KinematicMotor
    {
        /// <summary>Flatter than this, as a sine, a slope that comes down does not squeeze the character out sideways.</summary>
        private const float MinSlant = 0.1f;
        private const int MaxGiveWayIterations = 4;
        private const int MaxGiveWayRounds = 3;

        private readonly List<MovingPlatform> comingBy = new();
        private FrameFilter frameFilter;
        private Component filteredFrame;

        /// <summary>Whether a platform that the character does not stand on may have pushed it in the last move.</summary>
        internal bool HasMetPlatform => comingBy.Count > 0;

        /// <summary>Which platforms the queries leave out. They all stand at the end of their way already.</summary>
        private enum FrameFilter
        {
            None,
            AllButOne,
            One,

            /// <summary>All that move, except for what moves as one with the platform that carries the character.</summary>
            Moving,
        }

        private bool IsOtherFrame(Collider other)
        {
            Component frame = MovingPlatform.GetFrame(other);

            if (frameFilter == FrameFilter.Moving)
            {
                return frame != carrierFrame && frame is MovingPlatform { Moves: true };
            }

            return frame == filteredFrame == (frameFilter == FrameFilter.One);
        }

        private void SetFrameFilter(FrameFilter filter, Component frame = null)
        {
            frameFilter = filter;
            filteredFrame = frame;
            ForgetPlace();
        }

        /// <summary>Looks for platforms that may reach the character while it is carried along.</summary>
        /// <param name="staysBehind">Whether the world may stop the character on its way.</param>
        private bool FindComingBy(Vector3[] carry, bool staysBehind)
        {
            comingBy.Clear();
            Vector3 carried = Position + Sum(carry);
            float reach = 0f;

            foreach (MovingPlatform platform in MovingPlatform.OnTheirWay)
            {
                if (platform == carrierFrame)
                {
                    continue;
                }

                Vector3 passed = platform.ToEnd(Position);
                float way = (passed - carried).magnitude;

                if (staysBehind)
                {
                    way = Mathf.Max(way, (passed - Position).magnitude);
                }

                if (way > reach && platform.IsWithin(carried, way + 0.5f * Height + Skin))
                {
                    reach = way;
                }
            }

            if (reach <= ContactMargin)
            {
                return false;
            }

            int count = Overlap(carried, reach + Skin);

            for (int i = 0; i < count; i++)
            {
                if (MovingPlatform.GetFrame(overlaps[i]) is MovingPlatform { Moves: true } platform && platform != carrierFrame
                    && !comingBy.Contains(platform) && !IsIgnored(overlaps[i]))
                {
                    comingBy.Add(platform);
                }
            }

            return comingBy.Count > 0;
        }

        /// <summary>
        /// One after the other: the platform carries the character, what comes by pushes it out of the way, and it walks where
        /// everything has arrived. So nothing gets past it unnoticed. False when it is crushed.
        /// </summary>
        private bool TryMoveAmongPlatforms(in MovementRequest request, float deltaTime)
        {
            Vector3 start = Position;
            Vector3[] carry = request.CarryDisplacements;
            bool isFree = true;
            SetFrameFilter(FrameFilter.Moving);

            if (carry != null && carry.Length > 0)
            {
                trackedIntent = resolvedVelocity = sideVelocity = Vector3.zero;
                isFree = TryMoveAlong(new MovementRequest { CarryDisplacements = carry, Carrier = request.Carrier, CarrierTurn = request.CarrierTurn }, deltaTime);
                trackedIntent = request.TrackedIntent.normalized;
                resolvedVelocity = request.SelfVelocity;
                sideVelocity = request.SideVelocity;
                intentBlocked = false;
            }

            Vector3 carried = Position;
            bool stands = FindGround(out _, out groundNormal) && !IsLeavingGround(resolvedVelocity, groundNormal);

            bool hasGivenWay = false;
            Vector3 before = Vector3.positiveInfinity;

            // Again when two of them push at once, because the first one did not know yet where the second one leads.
            for (int i = 0; i < MaxGiveWayRounds && (!hasGivenWay || (Position - before).magnitude > ContactMargin); i++)
            {
                hasGivenWay = true;
                before = Position;

                foreach (MovingPlatform platform in comingBy)
                {
                    hasGivenWay &= TryGiveWay(platform, start, carried, carry, stands, deltaTime);
                }

                if (comingBy.Count == 1)
                {
                    break;
                }
            }

            SetFrameFilter(FrameFilter.None);

            // Where it was pushed, it need not walk any more.
            Vector3 pushed = Position - carried;
            Vector3 selfMove = request.SelfVelocity * deltaTime;
            Vector3 covered = pushed.normalized * Mathf.Clamp(Vector3.Dot(selfMove, pushed.normalized), 0f, pushed.magnitude);
            Depenetrate(Vector3.ProjectOnPlane(selfMove - covered, Up));

            // Together with what the world has cut off from the carry: walking the other way, it might not have come that far.
            MoveSubstep(resolvedVelocity, start + Sum(carry) - carried - covered, deltaTime);
            return isFree && hasGivenWay;
        }

        /// <summary>
        /// Seen from the platform, the character moves towards it. There it slides along what it meets, and where that leads is
        /// where the platform pushes it. False when the world leaves no way to give in.
        /// </summary>
        private bool TryGiveWay(MovingPlatform platform, Vector3 start, Vector3 carried, Vector3[] carry, bool stands, float deltaTime)
        {
            int count = Mathf.Max(platform.GetPieceCount(start), carry == null ? 1 : carry.Length);
            bool isCarried = (carried - start - Sum(carry)).magnitude < ContactMargin;
            Vector3 pushedBefore = Position - carried;
            Vector3 pushed = Vector3.zero;
            Vector3 place = platform.ToEnd(start);
            bool isMet = false;
            SetFrameFilter(FrameFilter.AllButOne, platform);

            for (int i = 1; i <= count; i++)
            {
                float share = (float)i / count;
                Vector3 way = start + (isCarried ? GetCarried(carry, share) : (carried - start) * share) + pushedBefore * share;
                isMet |= SlideAlongPlatform(ref place, platform.ToEnd(way + pushed, share), stands);
                pushed = platform.FromEnd(place, share) - way;
            }

            Vector3 push = isMet ? place - Position : Vector3.zero;
            float depth = 0f;

            for (int i = 0; i < MaxGiveWayIterations && push.magnitude > MinMove; i++)
            {
                // Up on its own. What lifts the character is left out here, so it would be put down on the ground again.
                bool isLifted = Vector3.Dot(push, Up) > MinMove;
                SetFrameFilter(FrameFilter.One, platform);
                MoveSubstep(Vector3.zero, stands || isLifted ? Vector3.ProjectOnPlane(push, Up) : push, deltaTime);
                float lift = isLifted ? Vector3.Dot(place - Position, Up) : 0f;

                if (lift > MinMove)
                {
                    if (FindContact(Position, Up, lift, out Contact ceiling))
                    {
                        lift = ceiling.Distance;
                        planes[planeCount++] = ceiling.Normal;
                    }

                    Position += Up * lift;
                }

                SetFrameFilter(FrameFilter.AllButOne, platform);
                Vector3 way = Position - place;
                float length = way.magnitude;

                if (length <= MinMove || !FindContact(place, way / length, length, out Contact contact))
                {
                    return true;
                }

                // The world has led it elsewhere, back into the way. It may still get out along what stopped it there.
                depth = Vector3.Dot(way, contact.Normal) * (contact.Distance / length - 1f);

                if (depth <= ContactMargin)
                {
                    return true;
                }

                push = ClipToPlanes(GetWayOut(contact.Normal, stands));
                float gain = Vector3.Dot(push, contact.Normal);

                if (gain < MinSlant * push.magnitude || gain <= PlaneTolerance)
                {
                    break;
                }

                push *= depth / gain;
            }

            // If only the skin on both sides is missing, recovery finds the place in between.
            return depth <= 2f * Skin;
        }

        /// <summary>Moves a place to another one next to the platform alone, and along what is in the way.</summary>
        private bool SlideAlongPlatform(ref Vector3 place, Vector3 to, bool stands)
        {
            bool isMet = false;

            for (int i = 0; i < MaxSlideIterations; i++)
            {
                Vector3 way = to - place;
                float length = way.magnitude;

                if (length <= MinMove)
                {
                    return isMet;
                }

                if (!FindContact(place, way / length, length, out Contact contact))
                {
                    place = to;
                    return isMet;
                }

                isMet = true;
                place += way * (contact.Distance / length);
                Vector3 wayOut = GetWayOut(contact.Normal, stands);
                to += wayOut * (Mathf.Max(0f, Vector3.Dot(place - to, contact.Normal)) / Vector3.Dot(wayOut, contact.Normal));
            }

            return isMet;
        }

        /// <summary>On the ground, the character gives way sideways, or is lifted by what it can stand on.</summary>
        private Vector3 GetWayOut(Vector3 normal, bool stands)
        {
            if (IsWalkable(normal))
            {
                return Up;
            }

            Vector3 sideways = Vector3.ProjectOnPlane(normal, Up);
            return stands && sideways.magnitude > MinSlant ? sideways.normalized : normal;
        }

        private static Vector3 GetCarried(Vector3[] carry, float share)
        {
            Vector3 carried = Vector3.zero;

            for (int i = 0; carry != null && i < carry.Length; i++)
            {
                carried += carry[i] * Mathf.Clamp01(share * carry.Length - i);
            }

            return carried;
        }
    }
}
