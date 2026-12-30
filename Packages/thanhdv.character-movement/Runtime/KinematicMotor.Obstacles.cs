using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    // Platforms that the character does not stand on, and that come by in the same tick: doors, crushers, other lifts.
    internal sealed partial class KinematicMotor
    {
        /// <summary>Flatter than this, as a sine, a slope that comes down does not squeeze the character out sideways.</summary>
        private const float MinSlant = 0.1f;
        private const int MaxGiveWayIterations = 4;
        private const int MaxGiveWayRounds = 3;
        private const int GiveWayPieces = 8;
        private const int MaxWayOutSteps = 32;

        /// <summary>In radii. A wall may end within a step, and then no longer leads the character farther.</summary>
        private const float MaxWayOutStep = 0.25f;

        /// <summary>Between walls that are nearly parallel, what is missing here makes many times as much at the end.</summary>
        private const float DepthTolerance = 1e-4f;

        /// <summary>Of the one that moves just now, found anew each time.</summary>
        private static readonly List<MovingPlatform> ComingBy = new(16);

        // For each of those: where the character is clear of it, and which way it last pushed.
        private static Vector3[] clearPlaces = new Vector3[16];
        private static Vector3[] facesBeside = new Vector3[16];
        private static Vector3[] waysOut = new Vector3[16];
        private static float[] depths = new float[16];
        private FrameFilter frameFilter;
        private Component filteredFrame;

        // Where the character was at which share of the last substep. Straight in between.
        private readonly (Vector3 Place, float Time)[] trail = new (Vector3, float)[2 * MaxSlideIterations + 3];
        private int trailCount;
        private float timeLeft;

        /// <summary>Whether a platform that the character does not stand on has met it in the last move, or come through the place where that began.</summary>
        internal bool HasLostPlace { get; private set; }

        /// <summary>Which platforms the queries leave out. They all stand at the end of their way already.</summary>
        private enum FrameFilter
        {
            None,
            AllButOne,
            One,

            /// <summary>All but the parts of one platform, or of one body.</summary>
            AllButOwn,

            /// <summary>All that move, except for what moves as one with the platform that carries the character.</summary>
            Moving,
        }

        private bool IsOtherFrame(Collider other)
        {
            if (frameFilter == FrameFilter.AllButOwn)
            {
                return !ReferenceEquals(MovingPlatform.GetOwner(other), filteredFrame);
            }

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

        /// <summary>Before they come together, so that nothing grows then.</summary>
        internal static void MakeRoomComingBy(int count)
        {
            ComingBy.Capacity = Mathf.Max(ComingBy.Capacity, count);

            if (depths.Length < ComingBy.Capacity)
            {
                int size = ComingBy.Capacity;
                (clearPlaces, facesBeside, waysOut, depths) = (new Vector3[size], new Vector3[size], new Vector3[size], new float[size]);
            }
        }

        /// <summary>Looks for platforms that may reach the character while it is carried along, or that it may reach by itself.</summary>
        /// <param name="staysBehind">Whether the world may stop the character on its way.</param>
        private bool FindComingBy(in MovementRequest request, float deltaTime, bool staysBehind)
        {
            ComingBy.Clear();

            if (MovingPlatform.OnTheirWay.Count == 0)
            {
                return false;
            }

            Vector3 carried = Position + Sum(request.CarryDisplacements);

            // Uphill the way is longer than the velocity says.
            float ownWay = HasCarry(request) ? 0f : request.SelfVelocity.magnitude * deltaTime / minWalkableDot;
            float reach = 0f;

            foreach (MovingPlatform platform in MovingPlatform.OnTheirWay)
            {
                if (platform == carrierFrame)
                {
                    continue;
                }

                Vector3 passed = platform.ToEnd(Position);
                float way = Mathf.Max((passed - carried).magnitude, ownWay);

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
                    && !ComingBy.Contains(platform) && !IsIgnored(overlaps[i]))
                {
                    int at = ComingBy.Count;

                    while (at > 0 && platform.CompareOnTheirWay(ComingBy[at - 1]) < 0)
                    {
                        at--;
                    }

                    ComingBy.Insert(at, platform);
                }
            }

            return ComingBy.Count > 0;
        }

        /// <summary>
        /// Both at the same time as far as that goes: until the character meets the one platform that comes by. Anything else, and
        /// what is left of the tick then, is done in turn. False when the character is crushed.
        /// </summary>
        private bool TryMoveAmongPlatforms(in MovementRequest request, float deltaTime)
        {
            MovingPlatform platform = ComingBy[0];

            Vector3 start = Position;
            Vector3 normal = Up;
            bool stood = KeepsGround && FindGround(out _, out normal) && !IsLeavingGround(request.SelfVelocity, normal);

            if (HasCarry(request) || ComingBy.Count > 1 || !platform.GoesStraight)
            {
                return TryGiveWayWhileMoving(request, start, stood, deltaTime, 0f) || TryMoveInTurn(request, deltaTime, 0f);
            }

            // Only the platform moves then, so there is nothing to miss. Gravity goes on while the character stands.
            if ((stood ? RemoveDownward(request.SelfVelocity) : request.SelfVelocity).magnitude * deltaTime <= MinMove)
            {
                return TryMoveInTurn(request, deltaTime, 0f);
            }

            MoveUnhindered(request, deltaTime);
            SetFrameFilter(FrameFilter.AllButOne, platform);
            bool isMet = TryFindMeeting(platform, Vector3.zero, out float share, out Vector3 place, out Contact met, out Vector3 way);
            // Also where the platform rises faster than the character: then it comes from below.
            bool isFloor = isMet && KeepsGround && !stood && Vector3.Dot(way, Up) < 0f && IsGroundAt(place, ref met, out normal);

            // On an edge, whether the character gets a hold depends on where the platform ends up.
            bool isLanding = isFloor && IsWalkable(met.Normal);

            // What is low enough to step on is none, and neither is a floor.
            bool isWall = isMet && !isFloor && (!KeepsGround || !IsWalkable(met.Normal))
                && (!stood || TryFindMeeting(platform, Up * stepHeight, out _, out _, out _, out _));
            SetFrameFilter(FrameFilter.None);

            if (!isMet && TryStayUnhindered(platform, stood))
            {
                HasLostPlace = IsInTheWay(platform, start);
                return true;
            }

            StartAgain(start, request);

            if (!isWall && !isLanding)
            {
                return TryMoveInTurn(request, deltaTime, 0f);
            }

            HasLostPlace = true;
            MoveUnhindered(request, deltaTime * share);
            SetFrameFilter(FrameFilter.None);
            Vector3 platformVelocity = (platform.ToEnd(Position) - Position) / deltaTime;

            if (isWall)
            {
                AddContact(met);
                StopAtPlatform(met.Normal, platformVelocity, deltaTime);
            }
            else
            {
                touchedGround = met.Collider;
                LandOnPlatform(normal, platformVelocity);
            }

            return TryMoveInTurn(new MovementRequest { SelfVelocity = resolvedVelocity }, deltaTime * (1f - share), share);
        }

        /// <summary>The platform is not in the way. But where the ground has ended, it may be the next one to stand on.</summary>
        private bool TryStayUnhindered(MovingPlatform platform, bool stood)
        {
            bool isOnGround = FindGround(out Contact ground, out _);

            if (isOnGround ? MovingPlatform.GetFrame(bearer) != platform : !stood)
            {
                return true;
            }

            if (!isOnGround && !FindGroundAt(Position, stepHeight, out ground, out _, out Contact blocker))
            {
                return blocker.Collider == null || MovingPlatform.GetFrame(blocker.Collider) != platform;
            }

            // It has used up some of the skin, so the character has to give way.
            if (ground.Distance <= 0f)
            {
                return false;
            }

            if (stood)
            {
                Position -= Up * ground.Distance;
                snapped -= Up * ground.Distance;
            }

            return true;
        }

        /// <summary>Whether the platform would have met the character if that had stayed where it was.</summary>
        private bool IsInTheWay(MovingPlatform platform, Vector3 place)
        {
            SetFrameFilter(FrameFilter.AllButOne, platform);
            Vector3 from = platform.ToEnd(place);
            bool isInTheWay = FindContact(from, (place - from).normalized, (place - from).magnitude, out _);
            SetFrameFilter(FrameFilter.None);
            return isInTheWay;
        }

        private static bool HasCarry(in MovementRequest request)
        {
            return request.CarryDisplacements != null && request.CarryDisplacements.Length > 0;
        }

        /// <summary>Behind a platform that goes away, the character keeps as much of its velocity as it takes to stay behind it.</summary>
        private void StopAtPlatform(Vector3 normal, Vector3 platformVelocity, float deltaTime)
        {
            Vector3 before = resolvedVelocity;
            Vector3 sideBefore = sideVelocity;
            Vector3 fullBefore = fullVelocity;
            AddObstruction(normal);

            // Not quite as fast, or rounding errors would let it run into the platform and stop after all.
            float away = -Vector3.Dot(platformVelocity, normal) - ContactMargin / deltaTime;
            resolvedVelocity = KeepUp(before, resolvedVelocity, normal, away);
            sideVelocity = KeepUp(sideBefore, sideVelocity, normal, away);
            fullVelocity = KeepUp(fullBefore, fullVelocity, normal, away);
        }

        private static Vector3 KeepUp(Vector3 before, Vector3 velocity, Vector3 normal, float away)
        {
            Vector3 lost = before - velocity;
            float into = -Vector3.Dot(lost.normalized, normal);
            return into > 0f && away > 0f ? velocity + lost.normalized * Mathf.Min(lost.magnitude, away / into) : velocity;
        }

        /// <summary>The fall ends there, except for what it takes to stay on a surface that goes down below the character.</summary>
        private void LandOnPlatform(Vector3 normal, Vector3 platformVelocity)
        {
            float fall = Vector3.Dot(resolvedVelocity, Up);
            float sideFall = Vector3.Dot(sideVelocity, Up);
            float fullFall = Vector3.Dot(fullVelocity, Up);
            groundNormal = normal;
            ApplyGroundContact();
            resolvedVelocity = Sink(resolvedVelocity, fall, normal, platformVelocity);
            sideVelocity = Sink(sideVelocity, sideFall, normal, platformVelocity);
            fullVelocity = Sink(fullVelocity, fullFall, normal, platformVelocity);
        }

        private Vector3 Sink(Vector3 velocity, float fall, Vector3 normal, Vector3 platformVelocity)
        {
            float sink = Vector3.Dot(platformVelocity - velocity, normal) / Vector3.Dot(normal, Up);
            return velocity + Up * Mathf.Min(0f, Mathf.Max(fall, sink));
        }

        /// <summary>As if the platforms that come by were not there. Their filter stays set.</summary>
        private void MoveUnhindered(in MovementRequest request, float deltaTime)
        {
            SetFrameFilter(FrameFilter.Moving);
            TryMoveAlong(request, deltaTime);
        }

        private void StartAgain(Vector3 start, in MovementRequest request)
        {
            Position = start;
            resolvedVelocity = request.SelfVelocity;
            sideVelocity = request.SideVelocity;
            fullVelocity = request.FullVelocity;
            intentBlocked = false;
            contactCount = 0;
            snapped = settled = recovered = Vector3.zero;
            touchedGround = null;
            ForgetPlace();
        }

        /// <summary>When the character meets the platform on the way that it has just gone, as a share of the tick.</summary>
        /// <param name="place">Where it is then, next to the platform at the end of its way.</param>
        /// <param name="way">Where it was going then, as seen from the platform.</param>
        private bool TryFindMeeting(MovingPlatform platform, Vector3 offset, out float share, out Vector3 place, out Contact contact, out Vector3 way)
        {
            for (int i = 1; i < trailCount; i++)
            {
                (Vector3 from, float time) = trail[i - 1];
                (Vector3 to, float nextTime) = trail[i];
                place = platform.ToEnd(from + offset, time);
                Vector3 move = platform.ToEnd(to + offset, nextTime) - place;
                float length = move.magnitude;

                if (length > MinMove && FindContact(place, move / length, length, out contact))
                {
                    share = Mathf.Lerp(time, nextTime, contact.Distance / length);
                    place += move * (contact.Distance / length);
                    contact.Distance = 0f;
                    way = move;
                    return true;
                }
            }

            share = 0f;
            place = way = default;
            contact = default;
            return false;
        }

        /// <summary>
        /// One after the other: the platform carries the character, what comes by pushes it out of the way, and it walks where
        /// everything has arrived. So nothing gets past it unnoticed. False when it is crushed.
        /// </summary>
        /// <param name="since">The share of the platforms' way that is over already.</param>
        private bool TryMoveInTurn(in MovementRequest request, float deltaTime, float since)
        {
            Vector3 start = Position;
            Vector3[] carry = request.CarryDisplacements;
            bool isFree = true;
            SetFrameFilter(FrameFilter.Moving);

            if (carry != null && carry.Length > 0)
            {
                trackedIntent = resolvedVelocity = sideVelocity = fullVelocity = Vector3.zero;
                isFree = TryMoveAlong(new MovementRequest { CarryDisplacements = carry, Carrier = request.Carrier, CarrierTurn = request.CarrierTurn }, deltaTime);
                trackedIntent = request.TrackedIntent.normalized;
                resolvedVelocity = request.SelfVelocity;
                sideVelocity = request.SideVelocity;
                fullVelocity = request.FullVelocity;
                intentBlocked = false;
            }

            Vector3 carried = Position;
            bool stands = KeepsGround && FindGround(out _, out groundNormal) && !IsLeavingGround(resolvedVelocity, groundNormal);

            bool isCaught = !TryGiveWayToAll(start, carried, carry, stands, deltaTime, since) || !isFree;

            if (isCaught && since > 0f && TryGiveWayWhileMoving(request, start, stands, deltaTime, since))
            {
                return true;
            }

            SetFrameFilter(FrameFilter.None);

            // Where it was pushed, it need not walk any more.
            Vector3 pushed = Position - carried;
            Vector3 selfMove = request.SelfVelocity * deltaTime;
            Vector3 covered = pushed.normalized * Mathf.Clamp(Vector3.Dot(selfMove, pushed.normalized), 0f, pushed.magnitude);
            Depenetrate(Vector3.ProjectOnPlane(selfMove - covered, Up));

            // Together with what the world has cut off from the carry: walking the other way, it might not have come that far.
            MoveSubstep(resolvedVelocity, start + Sum(carry) - carried - covered, deltaTime);
            return !isCaught;
        }

        /// <summary>
        /// All at the same time: what comes by pushes the character while the platform carries it and it walks. Changes nothing when
        /// it returns false, because there is no way out like that, or it does not walk.
        /// </summary>
        private bool TryGiveWayWhileMoving(in MovementRequest request, Vector3 start, bool stands, float deltaTime, float since)
        {
            if (request.SelfVelocity.magnitude * deltaTime <= MinMove)
            {
                return false;
            }

            Course before = SaveCourse();
            StartAgain(start, request);
            contactCount = before.ContactCount;
            touchedGround = before.TouchedGround;
            SetFrameFilter(FrameFilter.Moving);
            bool isFree = TryMoveAlong(request, deltaTime) && TryGiveWayToAll(start, Position, null, stands, deltaTime, since);

            for (int i = 0; isFree && i < ComingBy.Count; i++)
            {
                StopWhereItComes(ComingBy[i], deltaTime, since);
            }

            SetFrameFilter(FrameFilter.None);

            if (!isFree)
            {
                ReturnTo(before);
            }

            return isFree;
        }

        /// <summary>What a move may change, to take back one that leads nowhere.</summary>
        private struct Course
        {
            public Vector3 Position, ResolvedVelocity, SideVelocity, FullVelocity, Snapped, Settled, Recovered;
            public bool IntentBlocked, HasLostPlace;
            public int ContactCount;
            public Collider TouchedGround;
        }

        private Course SaveCourse()
        {
            return new Course
            {
                Position = Position,
                ResolvedVelocity = resolvedVelocity,
                SideVelocity = sideVelocity,
                FullVelocity = fullVelocity,
                Snapped = snapped,
                Settled = settled,
                Recovered = recovered,
                IntentBlocked = intentBlocked,
                HasLostPlace = HasLostPlace,
                ContactCount = contactCount,
                TouchedGround = touchedGround,
            };
        }

        private void ReturnTo(in Course course)
        {
            (Position, resolvedVelocity, sideVelocity, fullVelocity) = (course.Position, course.ResolvedVelocity, course.SideVelocity, course.FullVelocity);
            (snapped, settled, recovered) = (course.Snapped, course.Settled, course.Recovered);
            (intentBlocked, HasLostPlace, contactCount) = (course.IntentBlocked, course.HasLostPlace, course.ContactCount);
            touchedGround = course.TouchedGround;
            ForgetPlace();
        }

        /// <summary>The character still walks into the platform when that has arrived.</summary>
        private void StopWhereItComes(MovingPlatform platform, float deltaTime, float since)
        {
            SetFrameFilter(FrameFilter.AllButOne, platform);
            Vector3 platformVelocity = (Position - platform.FromEnd(Position, since)) / deltaTime;
            Vector3 way = resolvedVelocity - platformVelocity;

            if (FindContact(Position, way.normalized, ContactMargin, out Contact contact) && !IsWalkable(contact.Normal))
            {
                AddContact(contact);
                StopAtPlatform(contact.Normal, platformVelocity, deltaTime);
            }
        }

        /// <param name="carried">Where the character would be if nothing came by.</param>
        /// <param name="carry">The way there, unless it is a straight one.</param>
        private bool TryGiveWayToAll(Vector3 start, Vector3 carried, Vector3[] carry, bool stands, float deltaTime, float since)
        {
            bool hasGivenWay = false;
            Vector3 before = Vector3.positiveInfinity;

            if (ComingBy.Count > 1 && TryGiveWayTogether(start, carried, stands, deltaTime, since))
            {
                return true;
            }

            // Again when two of them push at once, because the first one did not know yet where the second one leads.
            for (int i = 0; i < MaxGiveWayRounds && (!hasGivenWay || (Position - before).magnitude > ContactMargin); i++)
            {
                hasGivenWay = true;
                before = Position;

                foreach (MovingPlatform platform in ComingBy)
                {
                    hasGivenWay &= TryGiveWay(platform, start, carried, carry, stands, deltaTime, since);
                }

                if (ComingBy.Count == 1)
                {
                    break;
                }
            }

            return hasGivenWay;
        }

        /// <summary>
        /// Several of them push at once, each when it gets there. False when the character is not clear of all of them at the end.
        /// </summary>
        private bool TryGiveWayTogether(Vector3 start, Vector3 carried, bool stands, float deltaTime, float since)
        {
            Course course = SaveCourse();
            Vector3 from = start;
            Vector3 pushed = Vector3.zero;
            float passed = since;
            bool isMet = false;
            Array.Clear(facesBeside, 0, ComingBy.Count);

            for (int i = 1; i <= GiveWayPieces; i++)
            {
                Vector3 way = Vector3.Lerp(start, carried, (float)i / GiveWayPieces);
                float next = Mathf.Lerp(since, 1f, (float)i / GiveWayPieces);

                for (int step = 0; step < MaxWayOutSteps; step++)
                {
                    int count = 0;
                    float deepest = 0f;

                    for (int wall = 0; wall < ComingBy.Count; wall++)
                    {
                        MovingPlatform platform = ComingBy[wall];
                        SetFrameFilter(FrameFilter.AllButOne, platform);
                        Vector3 here = way + pushed;
                        Vector3 place = step == 0 ? platform.ToEnd(from, passed) : clearPlaces[wall];
                        isMet |= SlideAlongPlatform(ref place, platform.ToEnd(here, next), stands);
                        clearPlaces[wall] = place;
                        Vector3 wayOut = platform.FromEnd(place, next) - here;
                        float depth = wayOut.magnitude;

                        // Which way less than that leads is only rounding.
                        if (depth > ContactMargin)
                        {
                            facesBeside[wall] = wayOut / depth;
                        }
                        else if (facesBeside[wall] == Vector3.zero || !TryFindFaceBeside(platform, here, next, ref facesBeside[wall], out depth))
                        {
                            continue;
                        }

                        waysOut[count] = facesBeside[wall];
                        depths[count++] = depth;
                        deepest = Mathf.Max(deepest, depth);
                    }

                    ReadOnlySpan<Vector3> ways = new(waysOut, 0, count);
                    ReadOnlySpan<float> least = new(depths, 0, count);

                    if (deepest <= DepthTolerance || !MovementSimulation.TryGetNearest(Vector3.zero, ways, least, DepthTolerance, out Vector3 together))
                    {
                        break;
                    }

                    pushed += Vector3.ClampMagnitude(together, MaxWayOutStep * Radius);
                }

                from = way + pushed;
                passed = next;
            }

            Position = carried;
            SetFrameFilter(FrameFilter.Moving);
            MoveSubstep(Vector3.zero, pushed, deltaTime);
            SetFrameFilter(FrameFilter.None);

            if (IsFree(Position, 0f))
            {
                HasLostPlace |= isMet;
                return true;
            }

            ReturnTo(course);
            return false;
        }

        /// <summary>One that the character is clear of by now, but still beside. What the others push it to must not lead back into that.</summary>
        /// <param name="face">Which way that pushed before, and the face that is there now.</param>
        /// <param name="depth">Below zero for what is still free up to there.</param>
        private bool TryFindFaceBeside(MovingPlatform platform, Vector3 place, float share, ref Vector3 face, out float depth)
        {
            Vector3 from = platform.ToEnd(place, share);
            Vector3 towards = (platform.ToEnd(place - face, share) - from).normalized;
            float reach = MaxWayOutStep * Radius + Skin;
            int hitCount = Cast(from, towards, reach);
            depth = float.NegativeInfinity;

            for (int i = 0; i < hitCount; i++)
            {
                if (TryGetContact(hits[i], from, towards, reach, out Contact contact) && Vector3.Dot(towards, contact.Normal) < -MinSlant)
                {
                    float needed = (hits[i].distance - Skin) * Vector3.Dot(towards, contact.Normal);

                    if (needed > depth)
                    {
                        depth = needed;
                        face = (platform.FromEnd(from + contact.Normal, share) - place).normalized;
                    }
                }
            }

            return depth > float.NegativeInfinity;
        }

        /// <summary>
        /// Seen from the platform, the character moves towards it. There it slides along what it meets, and where that leads is
        /// where the platform pushes it. False when the world leaves no way to give in.
        /// </summary>
        private bool TryGiveWay(MovingPlatform platform, Vector3 start, Vector3 carried, Vector3[] carry, bool stands, float deltaTime, float since)
        {
            int count = Mathf.Max(platform.GetPieceCount(start), carry == null ? 1 : carry.Length);
            bool isCarried = (carried - start - Sum(carry)).magnitude < ContactMargin;
            Vector3 pushedBefore = Position - carried;
            Vector3 pushed = Vector3.zero;
            Vector3 place = platform.ToEnd(start, since);
            bool isMet = false;
            SetFrameFilter(FrameFilter.AllButOne, platform);

            for (int i = 1; i <= count; i++)
            {
                float share = (float)i / count;
                Vector3 way = start + (isCarried ? GetCarried(carry, share) : (carried - start) * share) + pushedBefore * share;
                float passed = Mathf.Lerp(since, 1f, share);
                isMet |= SlideAlongPlatform(ref place, platform.ToEnd(way + pushed, passed), stands);
                pushed = platform.FromEnd(place, passed) - way;
            }

            HasLostPlace |= isMet;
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
                        AddContact(ceiling);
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

                // Farther than usual, as a short way at a low angle would end in the skin of what it does not touch yet.
                if (!FindContact(place, way / length, length, out Contact contact, 10f * Skin))
                {
                    place = to;
                    return isMet;
                }

                isMet = true;
                AddContact(contact);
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
                return KeepsGround ? Up : normal;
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
