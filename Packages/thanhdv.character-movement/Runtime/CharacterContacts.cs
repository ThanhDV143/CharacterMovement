using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Characters among themselves. Each one has gone its way through the world already, as if it were alone. Where two ways
    /// meet, whoever walked into the other one gives back what is too much, so that the order in which they moved does not
    /// matter.
    /// </summary>
    internal static class CharacterContacts
    {
        /// <summary>What is kept free between two characters.</summary>
        private const float Gap = 1e-3f;
        private const float Tolerance = 1e-4f;

        /// <summary>Good enough to stop. Less than the gap, so they still do not touch.</summary>
        private const float MaxLeft = 5e-4f;

        /// <summary>After so many passes in which nobody gave back any of its walk, it no longer matters who does.</summary>
        private const int MaxFairPasses = 12;

        /// <summary>
        /// Those that push may hand on the same way in a circle. When what is missing among them has hardly become less for so many
        /// passes, it no longer matters either.
        /// </summary>
        private const int MaxIdlePasses = 6;
        private const float MinGain = 0.1f;
        private const int MaxPassesPerRound = 100;
        private const int MaxPasses = 300;
        private const int MaxRounds = 8;
        private const int MaxApproaches = 16;

        /// <summary>How fast characters get apart that stand in each other from the start, for example after spawning.</summary>
        private const float SeparationSpeed = 2f;

        /// <summary>How fast a character slips off the middle of another one's head, where nothing else would move it.</summary>
        private const float SlipSpeed = 1f;
        private const float MaxBalance = 0.95f;

        /// <summary>
        /// Who gets on no faster than this and would turn back stays where it is. Otherwise a throng that is stuck trembles.
        /// Who slips past somebody goes on in the same direction, however slowly.
        /// </summary>
        private const float RestSpeed = 0.15f;

        /// <summary>Who has got on more slowly than this does not take the place of one that rests, but rests too.</summary>
        private const float RestTooSpeed = 0.45f;

        /// <summary>
        /// Who is pushed elsewhere than it wants to go gives way only when it gets on for about this long. In a throng that is stuck
        /// one gets a push now and then, and the next tick takes it back.
        /// </summary>
        private const float RestTime = 0.2f;

        /// <summary>Who is held back goes along the others only when that takes it ahead by such a share of its way.</summary>
        private const float MinShareAhead = 0.5f;

        /// <summary>So much is always enough, however fast it is.</summary>
        private const float MinAhead = 0.05f;

        /// <summary>So finely its own way is looked at.</summary>
        private const float MinStep = 0.02f;
        private const int MaxSlides = 8;

        /// <summary>Only those that go farther get sorted by who touches first. In a throng that would change from tick to tick.</summary>
        private const float TouchStep = 0.1f;

        /// <summary>
        /// A turn of the platform under two is followed in slices no wider than this in degrees, and no longer than <see cref="CurveStep"/>.
        /// The chord of each lies less than the tolerance inside the arc.
        /// </summary>
        private const float TurnSlice = 1f;

        private const float CurveStep = 0.02f;

        /// <summary>For so many there is room before they are there. Many characters are hardly ever all that close to each other.</summary>
        private const int MaxPairsAhead = 4096;

        private static readonly Comparison<CharacterMover> ByPlace = (a, b) => ComparePlaces(a, a.Contact.Start, b, b.Contact.Start);

        // Large, so they are looked at where they are and not copied.
        private static Pair[] pairs = new Pair[64];
        private static Pair[] sortedPairs = new Pair[64];
        private static long[] pairKeys = new long[64];
        private static int[] pairOrder = new int[64];
        private static int pairCount;

        /// <summary>So many of them have been in use in this tick.</summary>
        private static int usedPairs;

        /// <summary>The farthest way for which all pairs are there.</summary>
        private static float farthestKnown;

        /// <summary>How far along each one is in the order that <see cref="SetOrder"/> made.</summary>
        private static float[] places = new float[16];

        /// <summary>For each character the first of its pairs, and for each side of a pair the next one, see <see cref="ListPairs"/>.</summary>
        private static int[] firstPairs = new int[16];
        private static int[] nextPairs = new int[128];
        private static Vector3[] starts = new Vector3[16];

        /// <summary>For each two characters whether they have met.</summary>
        private static bool[] met = Array.Empty<bool>();

        /// <summary>Whether those that have a wall right behind count as walls for others.</summary>
        private static bool areOthersWalls;

        private struct Pair
        {
            public CharacterMover A;
            public CharacterMover B;
            public float Distance;

            /// <summary>Half the length of both spines together, when they are parallel. That is simpler to work out.</summary>
            public float? Spine;
            public bool IsMet;

            /// <summary>After how many steps of their way to each other they touch.</summary>
            public int Touch;

            /// <summary>How often the two had been moved when they were last found not to meet, or to leave each other enough room.</summary>
            public int Checked;

            /// <summary>One has moved the other one in this tick, or both have, wherever they are now.</summary>
            public bool HasPushed;

            /// <summary>Only known within <see cref="Rest"/>.</summary>
            public bool IsTouching;
            public CharacterContact RuleOfA;
            public CharacterContact RuleOfB;

            /// <summary>From B to A. How much A moves along it, less what B does, must not get below the room.</summary>
            public Vector3 Normal;
            public float Room;

            /// <summary>
            /// How much farther a platform takes A than B when it carries both. It keeps them as far apart as they are, so this counts as
            /// done before they move. Otherwise one that turns seems to bring them closer, because the way of each is taken as straight.
            /// </summary>
            public Vector3 Carry;

            /// <summary>
            /// How far that platform turns them about their heads, in degrees about its axis, or zero. Then their walks are bent as seen
            /// from it.
            /// </summary>
            public Vector3 Turn;

            public readonly bool IsOver => A.Contact.IsGone || B.Contact.IsGone;
            public readonly bool IsInTheWay => IsMet && !IsOver && RuleOfA != CharacterContact.Pass && RuleOfB != CharacterContact.Pass;
        }

        /// <summary>The part of a character in this.</summary>
        internal sealed class Body
        {
            private const float MinOpposition = 0.1f;
            private const float MaxSlant = 0.9f;
            private const int MaxStops = 4;

            /// <summary>As fast as one that walks and is pushed straight from the side by one of the same speed.</summary>
            private const float MaxSpeedUp = 1.42f;

            public int Index;
            public Vector3 Start;

            /// <summary>The whole way in this tick.</summary>
            public Vector3 Way;

            /// <summary>The same as far as the world has agreed to it.</summary>
            public Vector3 WayInWorld;

            /// <summary>The way that it would go if nobody else were there.</summary>
            public Vector3 OwnWay;

            /// <summary>What it walks on its own account.</summary>
            public Vector3 SelfMove;

            /// <summary>A phase drives it. Then also what does not come from that, what a full tick of it would be, and where it wants to go.</summary>
            public bool HasPhase;
            public Vector3 SideMove;
            public Vector3 FullMove;
            private Vector3 intent;

            /// <summary>The normal of the ground that leads it, or zero off the ground.</summary>
            private Vector3 ground;

            /// <summary>The directions away from those that have stopped the phase. There is room left for the walls it is at then.</summary>
            public readonly Vector3[] Stops = new Vector3[MaxStops + KinematicMotor.MaxPlanes];
            public int StopCount;

            /// <summary>How far others have kept it from going there.</summary>
            public float Blocked;
            public int Moves;
            public bool IsStuck;
            public bool IsAtRest;

            /// <summary>Only known within <see cref="LetGo"/>.</summary>
            public bool IsHeldBack;

            /// <summary>How many are in its way where it is now, or were where the tick began.</summary>
            public int Touching;

            /// <summary>There are at least three that touch each other. Two alone do not tremble.</summary>
            public bool IsInThrong;

            /// <summary>Somebody pushes in there.</summary>
            public bool IsShoved;

            /// <summary>It was disabled or put somewhere else meanwhile, so it has no part in this any more.</summary>
            public bool IsGone;

            /// <summary>No platform has moved it, so there is still room where it started.</summary>
            public bool CanStay;
            public bool DoesWalk;

            /// <summary>Its way comes from elsewhere, see <see cref="CharacterMover.IsDriven"/>: nobody moves it, the others give way to it.</summary>
            public bool IsDriven;

            /// <summary>Whether it has looked for a wall beside it in this tick, see <see cref="FindWall"/>.</summary>
            public bool HasLooked;

            /// <summary>It steps back along a wall, so it goes where it has stepped back to, however little that is.</summary>
            public bool MustFollow;

            /// <summary>How far it goes in this tick, or the one that pushes it. Nobody gets pushed farther than that.</summary>
            private float drive;
            private Vector3 pushed;

            /// <summary>What has moved it apart from its own walk, before it met anyone.</summary>
            private Vector3 carried;

            /// <summary>The platform that it goes along with in this tick, or null. The same for all platforms that move as one.</summary>
            public MovingPlatform Carrier;

            /// <summary>How far that takes it in this tick.</summary>
            public Vector3 WayOfCarrier;

            /// <summary>How far that turns, see <see cref="MovingPlatform.Turn"/>.</summary>
            public Vector3 TurnOfCarrier;

            private Vector3 walk;
            private Vector3 up;

            /// <summary>Who stands still is heavy where there is no clear answer who has to give way.</summary>
            public float Ease => DoesWalk ? 1f : 0.1f;

            private readonly Vector3[] holds = new Vector3[4];
            private readonly Plane[] walls = new Plane[4];
            private int holdCount;
            private int wallCount;

            private readonly Vector3[] stoppedAt = new Vector3[KinematicMotor.MaxContacts];
            private readonly Vector3[] waysOfStoppers = new Vector3[KinematicMotor.MaxContacts];
            private readonly Vector3[] givenToStoppers = new Vector3[KinematicMotor.MaxContacts];
            private readonly Vector3[] walkOfStoppers = new Vector3[KinematicMotor.MaxContacts];

            /// <summary>How much farther a platform that turns takes this one than the other one on it.</summary>
            private readonly Vector3[] shifts = new Vector3[KinematicMotor.MaxContacts];

            /// <summary>Which of them the same platform takes along in this tick.</summary>
            private readonly bool[] areAlong = new bool[KinematicMotor.MaxContacts];
            private int stopperCount;

            /// <summary>How fast the ground has made it by now, see <see cref="MovementSimulation.Given"/>.</summary>
            public Vector3 Given;

            /// <summary>And what it has done itself.</summary>
            public Vector3 OwnVelocity;

            /// <summary>Which of the walls are only others that have one right behind.</summary>
            private readonly bool[] areOthers = new bool[4];

            public void Begin(Vector3 start, Vector3 end, Vector3 selfMove, Vector3 up, bool canStay, bool isDriven = false)
            {
                CanStay = canStay;
                IsDriven = isDriven;
                Start = start;
                Way = WayInWorld = OwnWay = end - start;
                SelfMove = selfMove;
                DoesWalk = Vector3.ProjectOnPlane(selfMove, up).magnitude > Tolerance;
                IsStuck = IsGone = IsAtRest = false;
                Moves = 0;
                drive = Mathf.Max(Way.magnitude, selfMove.magnitude);
                pushed = Vector3.zero;
                carried = Way - selfMove;
                walk = selfMove;
                this.up = up;
                holdCount = wallCount = stopperCount = 0;
                HasPhase = HasLooked = MustFollow = false;
                Blocked = 0f;
            }

            /// <summary>At the end of the tick it touches that one and does not push it.</summary>
            public void AddStopper(Body other, Vector3 normal)
            {
                if (stopperCount < stoppedAt.Length)
                {
                    stoppedAt[stopperCount] = normal;
                    areAlong[stopperCount] = Carrier is not null && ReferenceEquals(Carrier, other.Carrier);
                    shifts[stopperCount] = areAlong[stopperCount] ? WayOfCarrier - other.WayOfCarrier : Vector3.zero;
                    givenToStoppers[stopperCount] = other.Given;
                    walkOfStoppers[stopperCount] = other.OwnVelocity;
                    waysOfStoppers[stopperCount++] = other.WayInWorld;
                }
            }

            /// <summary>
            /// Its way until they met is no speed that it has left: towards those it goes no faster than they do. Otherwise it would go on with
            /// some of that when they are suddenly gone, more or less of it by chance.
            /// </summary>
            /// <param name="velocity">As seen from the platform that has carried it in this tick.</param>
            /// <param name="contacts">All that it touches. They may lead it aside, but not into something else, such as a wall beside it.</param>
            public Vector3 StopAtOthers(Vector3 velocity, ReadOnlySpan<MovementContact> contacts, float deltaTime)
            {
                Span<Vector3> normals = stackalloc Vector3[stopperCount + contacts.Length];
                Span<float> least = stackalloc float[stopperCount + contacts.Length];
                bool isStopped = false;

                for (int i = 0; i < stopperCount; i++)
                {
                    normals[i] = stoppedAt[i];
                    float speed = Vector3.Dot(velocity, normals[i]);
                    float speedOfOther = Vector3.Dot(waysOfStoppers[i] - WayOfCarrier, normals[i]) / deltaTime;
                    least[i] = Mathf.Min(0f, speedOfOther);
                    isStopped |= speed < least[i];
                }

                if (!isStopped)
                {
                    return velocity;
                }

                for (int i = 0; i < contacts.Length; i++)
                {
                    normals[stopperCount + i] = contacts[i].Normal;
                    least[stopperCount + i] = Mathf.Min(0f, Vector3.Dot(velocity, contacts[i].Normal));
                }

                return MovementSimulation.GetNearest(velocity, normals, least);
            }

            /// <summary>See <see cref="Prepare"/>.</summary>
            internal void PrepareAirContact(MovementSimulation simulation, ReadOnlySpan<MovementContact> contacts)
            {
                stopperCount = 1;
                stoppedAt[0] = Vector3.right;
                StopGiven(simulation, false, contacts, 0.02f);
            }

            /// <summary>They hold back what the ground has given it just the same. Who goes along with that ground holds back nothing.</summary>
            public void StopGiven(MovementSimulation simulation, bool isOnGround, ReadOnlySpan<MovementContact> contacts, float deltaTime)
            {
                if (!simulation.CanBeStoppedByOthers || (stopperCount == 0 && contacts.Length == 0 && (!HasPhase || StopCount == 0)))
                {
                    return;
                }

                Span<Vector3> velocities = stackalloc Vector3[stopperCount];

                for (int i = 0; i < stopperCount; i++)
                {
                    // On the same platform the other one goes as it does as seen from there.
                    Vector3 velocity = (waysOfStoppers[i] + shifts[i]) / deltaTime;
                    float walk = Vector3.Dot(waysOfStoppers[i] / deltaTime - givenToStoppers[i], stoppedAt[i]);
                    walk = Mathf.Min(walk, Vector3.Dot(walkOfStoppers[i], stoppedAt[i]));

                    // Who walks against that ground is moved by it just the same, and holds back nothing of it.
                    velocities[i] = velocity - (isOnGround && walk > 0f && areAlong[i] ? stoppedAt[i] * walk : Vector3.zero);
                }

                simulation.StopAtOthers(new ReadOnlySpan<Vector3>(stoppedAt, 0, stopperCount), velocities, contacts, HasPhase ? new ReadOnlySpan<Vector3>(Stops, 0, StopCount) : default, deltaTime);
            }

            public void BeginPhase(Vector3 sideMove, Vector3 fullMove, Vector3 intent, Vector3 ground)
            {
                HasPhase = true;
                SideMove = sideMove;
                FullMove = fullMove;
                this.intent = intent;
                this.ground = ground;
                StopCount = 0;
            }

            /// <summary>
            /// It walks so much less into the other one. A phase leaves it no speed there, as at a wall, also when that one goes away:
            /// what is less here is only the way that is too much, and how the other one goes on is not known yet.
            /// </summary>
            /// <param name="back">The way back for each unit along the normal. See <see cref="TryGetWayBack"/>.</param>
            public void StepBack(Vector3 normal, Vector3 back, float by)
            {
                if (HasPhase && by > 0f)
                {
                    Vector3 away = ground == Vector3.zero ? normal : GetAwayOnGround(normal);
                    SideMove += away * Mathf.Max(0f, -Vector3.Dot(SideMove, away));
                    FullMove += away * Mathf.Max(0f, -Vector3.Dot(FullMove, away));
                    Blocked += by * Mathf.Max(0f, -Vector3.Dot(intent, normal));

                    if (away != Vector3.zero)
                    {
                        AddStop(away);
                    }
                }

                SelfMove += back * by;
            }

            /// <summary>
            /// A contact that leans would turn it up or down past the other one. The ground does not let it go there: it leads it straight
            /// up or down onto itself. So this is the way to the side that takes it away from the other one along the ground. None when
            /// the other one is straight above or below it as the ground stands: then the ground keeps it from there anyway.
            /// </summary>
            private Vector3 GetAwayOnGround(Vector3 normal)
            {
                Vector3 along = Vector3.ProjectOnPlane(normal, ground);
                return (along - ground * (Vector3.Dot(up, along) / Vector3.Dot(up, ground))).normalized;
            }

            private void AddStop(Vector3 normal)
            {
                for (int i = 0; i < StopCount; i++)
                {
                    if (Vector3.Dot(Stops[i], normal) > MaxSlant)
                    {
                        Stops[i] = normal;
                        return;
                    }
                }

                StopCount = Mathf.Min(StopCount + 1, MaxStops);
                Stops[StopCount - 1] = normal;
            }

            /// <summary>It does not walk at all.</summary>
            public void Stop()
            {
                Blocked += HasPhase ? Mathf.Max(0f, Vector3.Dot(SelfMove, intent)) : 0f;
                SelfMove = SideMove = FullMove = Vector3.zero;
            }

            /// <summary>Nobody can push it against this direction, because there is someone who does not give way.</summary>
            public void Hold(Vector3 normal)
            {
                if (!IsHeld(-normal) && holdCount < holds.Length)
                {
                    holds[holdCount++] = normal;
                }
            }

            /// <summary>It wants to walk, but the others have left it little of that.</summary>
            public bool IsHeldUp => DoesWalk && SelfMove.magnitude < 0.5f * walk.magnitude;

            /// <summary>It goes more or less where it wants to.</summary>
            public bool GetsAhead => Vector3.Dot(Way, walk) > 0.5f * Way.magnitude * walk.magnitude;

            /// <summary>Whether it wanted to go in this direction, whatever is left of that.</summary>
            public bool WalksTo(Vector3 direction)
            {
                return Vector3.Dot(walk, direction) > Tolerance;
            }

            /// <summary>
            /// How it can push the other one out of the way. All that push that one together do not move it farther in this
            /// direction than this one goes. Neither does it get any farther ahead than that with what it walks itself: then it
            /// only goes aside.
            /// </summary>
            public Vector3 GetPush(Body other, Vector3 direction, float wanted)
            {
                if (wanted <= 0f || other.IsHeld(direction))
                {
                    return Vector3.zero;
                }

                Vector3 walked = Vector3.ProjectOnPlane(other.SelfMove, other.up);
                Vector3 ahead = walked.normalized;
                Vector3 push = direction * Mathf.Clamp(drive - Vector3.Dot(other.pushed, direction), 0f, wanted);
                float room = Mathf.Max(0f, drive - Vector3.Dot(walked + other.pushed, ahead));
                return push - ahead * Mathf.Max(0f, Vector3.Dot(push, ahead) - room);
            }

            public void Push(Body other, Vector3 by)
            {
                if (by == Vector3.zero)
                {
                    return;
                }

                other.pushed += by;
                other.drive = Mathf.Max(other.drive, drive);
            }

            /// <summary>It has been pushed and gives way no farther in this direction. Otherwise it would shoot out between two that press.</summary>
            public bool IsFarEnough(Vector3 direction)
            {
                Vector3 gone = Way - carried;
                return pushed != Vector3.zero && Vector3.Dot(gone, direction) > 0f && gone.magnitude > MaxSpeedUp * drive;
            }

            /// <summary>The world did not let it get farther against this direction than it is now.</summary>
            public void AddWall(Vector3 normal, bool isOther = false)
            {
                AddWall(normal, Way, isOther);
            }

            /// <summary>The same, where the world stops it.</summary>
            public void AddWall(Vector3 normal, Vector3 at, bool isOther)
            {
                Plane wall = new(normal, at);

                if (!isOther)
                {
                    // What the world has not let through does not count as pushed.
                    pushed += normal * Mathf.Max(0f, -Vector3.Dot(pushed, normal));
                }

                for (int i = 0; i < wallCount; i++)
                {
                    if (areOthers[i] == isOther && Vector3.Dot(walls[i].normal, normal) > MaxSlant)
                    {
                        walls[i] = wall;
                        return;
                    }
                }

                if (isOther && wallCount == walls.Length)
                {
                    return;
                }

                int last = wallCount < walls.Length ? wallCount++ : walls.Length - 1;
                walls[last] = wall;
                areOthers[last] = isOther;
            }

            /// <summary>Keeps only those that the world has.</summary>
            public void ForgetOthersAsWalls()
            {
                int kept = 0;

                for (int i = 0; i < wallCount; i++)
                {
                    if (!areOthers[i])
                    {
                        walls[kept] = walls[i];
                        areOthers[kept++] = false;
                    }
                }

                wallCount = kept;
            }

            public bool IsHeld(Vector3 direction)
            {
                for (int i = 0; i < holdCount; i++)
                {
                    if (Vector3.Dot(direction, holds[i]) < -MinOpposition)
                    {
                        return true;
                    }
                }

                return false;
            }

            public bool IsAtWall(Vector3 direction, float minOpposition = MinOpposition, bool isOther = false)
            {
                for (int i = 0; i < wallCount; i++)
                {
                    if ((areOthers[i] || !isOther) && Vector3.Dot(direction, walls[i].normal) < -minOpposition && walls[i].GetDistanceToPoint(Way) < Tolerance)
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>What the walls that it is at take of its walk is not a walk into anyone else.</summary>
            public void StopWalkAtWalls()
            {
                SelfMove = GetWayAlongWalls(SelfMove);
            }

            /// <summary>The way along the walls that it is at that takes it one further along the normal.</summary>
            /// <returns>False when that leads nowhere, because the wall is right behind or there is another one in a corner. Then it is the normal.</returns>
            public bool TryGetWayBack(Vector3 normal, out Vector3 way)
            {
                way = GetWayAlongWalls(normal);
                float gain = Vector3.Dot(way, normal);

                if (gain < MinOpposition * MinOpposition || IsAtWall(way, Tolerance))
                {
                    way = normal;
                    return false;
                }

                way /= gain;
                return true;
            }

            /// <summary>
            /// The way back along its own walk that takes it one further along the normal, when a wall that it walks along hardly leads
            /// away. It came from there, so nothing is in the way, and no more than its walk is taken back.
            /// </summary>
            public bool TryGetWalkBack(Vector3 normal, out Vector3 way)
            {
                way = -GetWayAlongWalls(SelfMove);
                float gain = Vector3.Dot(way, normal);

                if (gain <= Tolerance * way.magnitude || IsAtWall(way, Tolerance))
                {
                    way = normal;
                    return false;
                }

                way /= gain;
                return true;
            }

            /// <summary>How much of its walk it can take back on that way, as seen along the normal. What it walks away from a wall is no part of it.</summary>
            public float GetWalkAgainst(Vector3 wayBack)
            {
                return Mathf.Max(0f, -Vector3.Dot(SelfMove, wayBack) / wayBack.sqrMagnitude);
            }

            /// <summary>How far something else than its walk and its platform has taken it against the normal.</summary>
            public float GetDrivenAgainst(Vector3 normal)
            {
                return Mathf.Max(0f, -Vector3.Dot(Way - walk - WayOfCarrier, normal));
            }

            private Vector3 GetWayAlongWalls(Vector3 way)
            {
                for (int i = 0; i < wallCount; i++)
                {
                    if (walls[i].GetDistanceToPoint(Way) < Tolerance)
                    {
                        way += walls[i].normal * Mathf.Max(0f, -Vector3.Dot(way, walls[i].normal));
                    }
                }

                return way;
            }

            /// <summary>
            /// Who is moved by a platform and has a wall right behind is as good as a wall itself for the next one. So a wall can push a
            /// long row. Who can stay where it began is no wall: between two of those beside a door others would be squeezed out backwards.
            /// </summary>
            public bool IsLikeAWall(Vector3 direction)
            {
                return IsDriven || IsAtWall(direction, MaxSlant, CanStay);
            }

            /// <summary>What is true for one is true for all that touch each other.</summary>
            /// <returns>Whether that changed anything.</returns>
            public bool JoinThrong(Body other)
            {
                bool isInThrong = Touching + other.Touching > 2;
                bool isShoved = IsShoved || other.IsShoved;
                bool isChanged = IsShoved != isShoved || other.IsShoved != isShoved || IsInThrong != isInThrong || other.IsInThrong != isInThrong;
                IsShoved = other.IsShoved = isShoved;
                IsInThrong = other.IsInThrong = isInThrong;
                return isChanged;
            }

            public void Move(Vector3 by)
            {
                if (by == Vector3.zero || IsDriven)
                {
                    return;
                }

                Way += by;
                Moves++;

                for (int i = 0; i < wallCount; i++)
                {
                    Way += walls[i].normal * Mathf.Max(0f, -walls[i].GetDistanceToPoint(Way));
                }
            }
        }

        public static void Solve(List<CharacterMover> movers, float deltaTime)
        {
            pairCount = 0;
            farthestKnown = -1f;
            areOthersWalls = true;
            CharacterMover.LookAgain();
            SetOrder(movers);

            bool isSolved = TrySolve(movers, deltaTime, out bool isAnyMoved) || TrySolveLoosely(movers, deltaTime);

            foreach (CharacterMover mover in movers)
            {
                mover.RememberProgress(deltaTime / RestTime);
            }

            if (!isSolved)
            {
                while (SendBack(movers, deltaTime))
                {
                }
            }

            if (isAnyMoved)
            {
                Rest(movers, deltaTime);
                LetGo(movers, deltaTime);
            }

            foreach (CharacterMover mover in movers)
            {
                mover.RememberStep();
                mover.ForgetContactsOutOfReach();
            }

            for (int i = 0; i < pairCount; i++)
            {
                ref readonly Pair pair = ref pairs[i];

                if (IsTouching(pair, RestSpeed * deltaTime))
                {
                    pair.A.AddContact(pair.B, pair.Normal);
                    pair.B.AddContact(pair.A, -pair.Normal);

                    // With one that is driven nobody pushes, whatever the rules say.
                    bool isOneDriven = pair.A.Contact.IsDriven || pair.B.Contact.IsDriven;

                    if (pair.RuleOfA != CharacterContact.Push || isOneDriven)
                    {
                        pair.A.Contact.AddStopper(pair.B.Contact, pair.Normal);
                    }

                    if (pair.RuleOfB != CharacterContact.Push || isOneDriven)
                    {
                        pair.B.Contact.AddStopper(pair.A.Contact, -pair.Normal);
                    }
                }
            }

            foreach (CharacterMover mover in movers)
            {
                // However little it is, a phase has met someone.
                bool isChanged = isAnyMoved ? mover.Contact.Moves > 0 || mover.Contact.IsStuck : mover.Contact.Blocked > 0f;

                if (isChanged && !mover.Contact.IsGone && !mover.Contact.IsDriven)
                {
                    mover.EndContact(deltaTime);
                }
            }
        }

        /// <summary>Keeps nothing of characters that may be destroyed.</summary>
        public static void Forget()
        {
            usedPairs = Mathf.Max(usedPairs, pairCount);
            Array.Clear(pairs, 0, usedPairs);
            Array.Clear(sortedPairs, 0, Mathf.Min(usedPairs, sortedPairs.Length));
            pairCount = usedPairs = 0;
        }

        /// <summary>Between two walls those in a row may have to step aside instead of standing firm.</summary>
        private static bool TrySolveLoosely(List<CharacterMover> movers, float deltaTime)
        {
            areOthersWalls = false;

            foreach (CharacterMover mover in movers)
            {
                mover.Contact.ForgetOthersAsWalls();
            }

            return TrySolve(movers, deltaTime, out _);
        }

        private static bool TrySolve(List<CharacterMover> movers, float deltaTime, out bool isAnyMoved)
        {
            isAnyMoved = false;
            int passes = 0;

            // Again after each time, because the world may have stopped someone, and because there may be others where they went.
            for (int round = 0; round < MaxRounds && passes < MaxPasses; round++)
            {
                FindPairs(movers);

                if (!SolvePairs(deltaTime, ref passes))
                {
                    bool isStopped = false;

                    foreach (CharacterMover mover in movers)
                    {
                        if (mover.Contact.MustFollow)
                        {
                            isAnyMoved |= mover.FollowContact(out bool isStoppedHere);
                            isStopped |= isStoppedHere;
                        }
                    }

                    // Where the world has stopped that, they are looked at again.
                    if (!isStopped)
                    {
                        return true;
                    }

                    isAnyMoved = true;
                    continue;
                }

                isAnyMoved = true;

                foreach (CharacterMover mover in movers)
                {
                    if (mover.Contact.Moves > 0)
                    {
                        mover.FollowContact(out _);
                    }
                }
            }

            return false;
        }

        private static bool isOrderingReady;

        /// <summary>See <see cref="Prepare"/>. A list of characters needs one for that.</summary>
        internal static void PrepareOrdering(CharacterMover mover)
        {
            if (!isOrderingReady)
            {
                var scratch = new List<CharacterMover>(2) { mover, mover };
                scratch.Sort(ByPlace);
                isOrderingReady = true;
            }
        }

        /// <summary>By their places, so that it does not matter who was created first. That counts only for those between which <see cref="CompareAll"/> finds no difference.</summary>
        private static void SetOrder(List<CharacterMover> movers)
        {
            movers.Sort(ByPlace);

            for (int i = 0; i < movers.Count; i++)
            {
                movers[i].Contact.Index = i;
            }
        }

        /// <summary>For so many, before they are there, and not when they all come together.</summary>
        internal static void MakeRoom(int count)
        {
            if (places.Length < count)
            {
                places = new float[count];
                firstPairs = new int[count];
                starts = new Vector3[count];
            }

            if (met.Length < count * count)
            {
                met = new bool[count * count];
            }

            int most = Mathf.Min(count * (count - 1) / 2, MaxPairsAhead);

            if (pairs.Length < most)
            {
                pairs = new Pair[most];
                GrowOrder();
            }
        }

        private static void GrowOrder()
        {
            pairKeys = new long[pairs.Length];
            pairOrder = new int[pairs.Length];
            sortedPairs = new Pair[pairs.Length];
            nextPairs = new int[2 * pairs.Length];
        }

        internal static int ComparePlaces(CharacterMover a, Vector3 placeOfA, CharacterMover b, Vector3 placeOfB)
        {
            int order = GetPlace(placeOfA).CompareTo(GetPlace(placeOfB));
            order = order == 0 ? Compare(placeOfA, placeOfB) : order;
            return order == 0 ? CompareAll(a, b) : order;
        }

        /// <summary>For those at exactly the same place.</summary>
        private static int CompareAll(CharacterMover a, CharacterMover b)
        {
            int order = Compare(a.Velocity, b.Velocity);
            order = order == 0 ? Compare(a.MoveInput, b.MoveInput) : order;
            order = order == 0 ? Compare(a.DesiredUp, b.DesiredUp) : order;
            order = order == 0 ? a.Motor.Radius.CompareTo(b.Motor.Radius) : order;
            order = order == 0 ? a.Motor.Height.CompareTo(b.Motor.Height) : order;
            order = order == 0 ? Compare(a.Up, b.Up) : order;
            order = order == 0 ? Compare(a.Rotation * Vector3.forward, b.Rotation * Vector3.forward) : order;
            order = order == 0 ? a.MoveSpeed.CompareTo(b.MoveSpeed) : order;
            order = order == 0 ? Compare(a.Gravity, b.Gravity) : order;
            order = order == 0 ? a.IsDriven.CompareTo(b.IsDriven) : order;
            order = order == 0 ? a.Frozen.CompareTo(b.Frozen) : order;
            order = order == 0 ? a.TieBreaker.CompareTo(b.TieBreaker) : order;
            return order == 0 ? a.Number.CompareTo(b.Number) : order;
        }

        private static int Compare(Vector3 a, Vector3 b)
        {
            int order = a.x.CompareTo(b.x);
            order = order == 0 ? a.y.CompareTo(b.y) : order;
            return order == 0 ? a.z.CompareTo(b.z) : order;
        }

        /// <summary>Along a direction in which those in a row or in a grid have different places.</summary>
        private static float GetPlace(Vector3 position)
        {
            return Vector3.Dot(position, new Vector3(0.6124f, 0.3571f, 0.7053f));
        }

        /// <summary>
        /// The first time that anything is sorted, or that one touches another in the air, .NET creates what it needs for that. So it does not in the
        /// middle of the game.
        /// </summary>
        internal static void Prepare()
        {
            pairKeys[0] = 1;
            pairKeys[1] = 0;
            Array.Sort(pairKeys, pairOrder, 0, 2);

            // Made up, of nobody who is there.
            var motor = new KinematicMotor(Physics.defaultPhysicsScene, 0.4f, 1.8f, Vector3.zero);
            var simulation = MovementSimulation.PrepareAirContact(motor);
            motor.AddContact(null, Vector3.right);
            new Body().PrepareAirContact(simulation, motor.Contacts);
        }

        /// <summary>By who touches first, then by their order.</summary>
        private static void SortPairs()
        {
            if (pairKeys.Length < pairs.Length)
            {
                GrowOrder();
            }

            usedPairs = Mathf.Max(usedPairs, pairCount);
            bool isSorted = true;

            for (int i = 0; i < pairCount; i++)
            {
                ref readonly Pair pair = ref pairs[i];
                pairKeys[i] = ((long)pair.Touch << 32) | ((long)pair.A.Contact.Index << 16) | (long)pair.B.Contact.Index;
                pairOrder[i] = i;
                isSorted &= i == 0 || pairKeys[i - 1] < pairKeys[i];
            }

            if (isSorted)
            {
                return;
            }

            Array.Sort(pairKeys, pairOrder, 0, pairCount);

            for (int i = 0; i < pairCount; i++)
            {
                sortedPairs[i] = pairs[pairOrder[i]];
            }

            (pairs, sortedPairs) = (sortedPairs, pairs);
        }

        /// <summary>
        /// Those that hardly get on or turn back stay where the tick began. When somebody else has gone there, that one stays as well if
        /// it hardly gets on either. Otherwise both go.
        /// </summary>
        private static void Rest(List<CharacterMover> movers, float deltaTime)
        {
            float limit = RestSpeed * deltaTime;

            foreach (CharacterMover mover in movers)
            {
                mover.Contact.Touching = 0;
                mover.Contact.IsInThrong = mover.Contact.IsShoved = false;
            }

            for (int i = 0; i < pairCount; i++)
            {
                ref Pair pair = ref pairs[i];

                // Also when they touched before, or have pushed each other and are still close. Else one that bounces off the others
                // would be on its own each time.
                pair.IsTouching = pair.IsInTheWay && (IsTouching(pair, pair.HasPushed ? RestTooSpeed * deltaTime : limit) || pair.Room > -limit);

                if (pair.IsTouching)
                {
                    pair.A.Contact.Touching++;
                    pair.B.Contact.Touching++;
                    pair.A.Contact.IsShoved |= pair.RuleOfB == CharacterContact.Push && pair.B.Contact.WalksTo(pair.Normal);
                    pair.B.Contact.IsShoved |= pair.RuleOfA == CharacterContact.Push && pair.A.Contact.WalksTo(-pair.Normal);
                }
            }

            bool isChanged = true;

            while (isChanged)
            {
                isChanged = false;

                for (int i = 0; i < pairCount; i++)
                {
                    ref readonly Pair pair = ref pairs[i];

                    if (pair.IsTouching)
                    {
                        isChanged |= pair.A.Contact.JoinThrong(pair.B.Contact);
                    }
                }
            }

            foreach (CharacterMover mover in movers)
            {
                mover.Contact.IsAtRest = mover.Contact.IsInThrong && mover.CanRest(limit);
            }

            isChanged = true;

            while (isChanged)
            {
                isChanged = false;

                for (int i = 0; i < pairCount; i++)
                {
                    ref readonly Pair pair = ref pairs[i];

                    if (IsPlaceTaken(pair) && (pair.A.Contact.IsAtRest ? pair.B : pair.A).CanRestToo(RestTooSpeed * deltaTime))
                    {
                        pair.A.Contact.IsAtRest = pair.B.Contact.IsAtRest = isChanged = true;
                    }
                }
            }

            isChanged = true;

            while (isChanged)
            {
                isChanged = false;

                for (int i = 0; i < pairCount; i++)
                {
                    ref readonly Pair pair = ref pairs[i];

                    if (IsPlaceTaken(pair))
                    {
                        pair.A.Contact.IsAtRest = pair.B.Contact.IsAtRest = false;
                        isChanged = true;
                    }
                }
            }

            foreach (CharacterMover mover in movers)
            {
                if (mover.Contact.IsAtRest)
                {
                    mover.GoBack();
                }
            }
        }

        /// <summary>
        /// Whoever is held back though its way is free goes on, for whatever reason it was held. Straight on, or along those that it
        /// touches when that still takes it ahead. A throng may be stuck, but nobody stands before an open way.
        /// </summary>
        private static void LetGo(List<CharacterMover> movers, float deltaTime)
        {
            float limit = RestSpeed * deltaTime;
            bool isAnyHeld = false;
            bool isListed = false;

            foreach (CharacterMover mover in movers)
            {
                mover.Contact.IsHeldBack = mover.IsHeldBack && mover.Contact.OwnWay.magnitude >= limit;
                isAnyHeld |= mover.Contact.IsHeldBack;
            }

            if (!isAnyHeld)
            {
                return;
            }

            // In a throng nearly all of them have somebody right ahead.
            for (int i = 0; i < pairCount; i++)
            {
                ref readonly Pair pair = ref pairs[i];
                Body a = pair.A.Contact;
                Body b = pair.B.Contact;

                if (pair.IsInTheWay)
                {
                    a.IsHeldBack = a.IsHeldBack && !IsRightAhead(pair, pair.A, a.OwnWay, a.OwnWay - b.Way, 1f);
                    b.IsHeldBack = b.IsHeldBack && !IsRightAhead(pair, pair.B, b.OwnWay, a.Way - b.OwnWay, -1f);
                }
            }

            for (int i = 0; i < movers.Count; i++)
            {
                CharacterMover mover = movers[i];
                Body body = mover.Contact;

                if (!body.IsHeldBack)
                {
                    continue;
                }

                if (!isListed)
                {
                    ListPairs(movers.Count);
                    isListed = true;
                }

                // Between a wall and somebody else there may be no way along that one, but still one up to it.
                if (!TryGo(mover, i, TryFindWay(mover, i, limit, deltaTime, out Vector3 way), way))
                {
                    TryGo(mover, i, TryFindWayStraightOn(mover, i, limit, deltaTime, out way), way);
                }
            }
        }

        private static bool TryGo(CharacterMover mover, int index, bool isFound, Vector3 way)
        {
            if (!isFound)
            {
                return false;
            }

            Vector3 selfMove = mover.Contact.SelfMove;

            if (mover.TryGo(way) && IsFree(mover, index))
            {
                return true;
            }

            mover.GoBack();
            mover.Contact.SelfMove = selfMove;
            return false;
        }

        /// <summary>Whether the other one of the two alone leaves it too little of its own way.</summary>
        /// <param name="between">How much farther A goes than B then.</param>
        private static bool IsRightAhead(in Pair pair, CharacterMover mover, Vector3 ownWay, Vector3 between, float side)
        {
            Vector3 offset = GetOffset(pair, between);
            float distance = offset.magnitude;
            float missing = pair.Distance - distance;

            if (missing <= MaxLeft || distance <= Tolerance || distance > GetOffset(pair, Vector3.zero).magnitude)
            {
                return false;
            }

            Vector3 back = Vector3.ProjectOnPlane(offset * (side * missing / distance), mover.Motor.Up);
            return !IsFarEnough(ownWay + back, ownWay);
        }

        /// <summary>For each character the pairs that it is in.</summary>
        private static void ListPairs(int count)
        {
            if (nextPairs.Length < 2 * pairs.Length)
            {
                nextPairs = new int[2 * pairs.Length];
            }

            for (int i = 0; i < count; i++)
            {
                firstPairs[i] = -1;
            }

            for (int i = 0; i < pairCount; i++)
            {
                Add(2 * i, pairs[i].A.Contact.Index);
                Add(2 * i + 1, pairs[i].B.Contact.Index);
            }

            static void Add(int entry, int index)
            {
                nextPairs[entry] = firstPairs[index];
                firstPairs[index] = entry;
            }
        }

        private static bool TryFindWay(CharacterMover mover, int index, float limit, float deltaTime, out Vector3 way)
        {
            Body body = mover.Contact;
            Vector3 stay = body.Way;
            Vector3 ahead = Vector3.ClampMagnitude(body.OwnWay, mover.Motor.Radius);
            way = ahead;

            for (int pass = 0; pass < MaxSlides; pass++)
            {
                body.Way = way;
                Vector3 back = GetWayOut(mover, index, deltaTime);
                body.Way = stay;

                if (back == Vector3.zero)
                {
                    return way.magnitude >= limit;
                }

                way += Vector3.ProjectOnPlane(back, mover.Motor.Up);

                if (!IsFarEnough(way, ahead))
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>Its own way as far as nobody is in it.</summary>
        private static bool TryFindWayStraightOn(CharacterMover mover, int index, float limit, float deltaTime, out Vector3 way)
        {
            Body body = mover.Contact;
            Vector3 stay = body.Way;
            Vector3 ahead = Vector3.ClampMagnitude(body.OwnWay, mover.Motor.Radius);
            float share = 0f;

            for (float step = 0.5f; step > MinStep; step *= 0.5f)
            {
                body.Way = ahead * (share + step);
                share += GetWayOut(mover, index, deltaTime) == Vector3.zero ? step : 0f;
            }

            body.Way = stay;
            way = ahead * share;
            return way.magnitude >= limit && IsFarEnough(way, ahead);
        }

        private static bool IsFarEnough(Vector3 way, Vector3 ownWay)
        {
            float length = ownWay.magnitude;
            return Vector3.Dot(way, ownWay) >= Mathf.Min(MinShareAhead * length, MinAhead) * length;
        }

        private static bool IsFree(CharacterMover mover, int index)
        {
            return GetWayOut(mover, index, 0f) == Vector3.zero;
        }

        /// <summary>Out of the one that it would be in the farthest, where all are now, or zero.</summary>
        /// <param name="deltaTime">Zero when nobody is to be asked any more.</param>
        private static Vector3 GetWayOut(CharacterMover mover, int index, float deltaTime)
        {
            float most = MaxLeft;
            Vector3 wayOut = Vector3.zero;

            for (int entry = firstPairs[index]; entry >= 0; entry = nextPairs[entry])
            {
                ref Pair pair = ref pairs[entry / 2];

                if (pair.IsOver || (pair.IsMet && !pair.IsInTheWay))
                {
                    continue;
                }

                Vector3 offset = GetOffset(pair, pair.A.Contact.Way - pair.B.Contact.Way);
                float distance = offset.magnitude;

                // Who stands in it from before does not keep it there.
                if (pair.Distance - distance <= most || distance > GetOffset(pair, Vector3.zero).magnitude)
                {
                    continue;
                }

                if (!pair.IsMet && deltaTime > 0f)
                {
                    TryMeet(ref pair, deltaTime);

                    if (pair.IsOver || (pair.IsMet && !pair.IsInTheWay))
                    {
                        continue;
                    }
                }

                most = pair.Distance - distance;
                Vector3 normal = distance > Tolerance ? offset / distance : Spines.GetSideways(pair.A.Motor.Up, pair.B.Motor.Up);
                wayOut = (ReferenceEquals(pair.A, mover) ? normal : -normal) * most;
            }

            return wayOut;
        }

        /// <summary>One of them rests, and the other one has gone where it would be then.</summary>
        private static bool IsPlaceTaken(in Pair pair)
        {
            Body a = pair.A.Contact;
            Body b = pair.B.Contact;

            // Where the tick began there is room for both.
            if (a.IsAtRest == b.IsAtRest || pair.IsOver || (pair.IsMet && !pair.IsInTheWay))
            {
                return false;
            }

            float apart = GetOffset(pair, a.IsAtRest ? -b.Way : a.Way).magnitude;
            return apart < pair.Distance - MaxLeft && apart < GetOffset(pair, a.Way - b.Way).magnitude - Tolerance;
        }

        /// <summary>
        /// Where no way was found for everyone, those that were not moved by anything but themselves and others stay where the
        /// tick began. There was room for them. Who cannot stay either has been crushed.
        /// </summary>
        private static bool SendBack(List<CharacterMover> movers, float deltaTime)
        {
            bool isAnySent = false;
            FindPairs(movers);

            foreach (CharacterMover mover in movers)
            {
                mover.Contact.IsStuck = false;
            }

            for (int i = 0; i < pairCount; i++)
            {
                ref Pair pair = ref pairs[i];

                if (!pair.IsMet && !pair.IsOver)
                {
                    TryMeet(ref pair, deltaTime);
                }

                if (pair.IsInTheWay && GetMissing(pair) > 1.5f * Gap && !AreBothDriven(pair))
                {
                    bool isSent = pair.A.TryGoBack() | pair.B.TryGoBack();
                    isAnySent |= isSent;
                    pair.A.Contact.IsStuck |= !isSent;
                    pair.B.Contact.IsStuck |= !isSent;
                }
            }

            return isAnySent;
        }

        /// <summary>Keeps those that have met already.</summary>
        private static void FindPairs(List<CharacterMover> movers)
        {
            int kept = 0;
            int count = movers.Count;
            float farthest = 0f;

            for (int i = 0; i < count; i++)
            {
                farthest = Mathf.Max(farthest, movers[i].Contact.Way.magnitude);
            }

            if (farthest <= farthestKnown)
            {
                for (int i = 0; i < pairCount; i++)
                {
                    pairs[i].Checked = -1;
                }

                return;
            }

            farthestKnown = farthest;
            Array.Clear(met, 0, count * count);

            for (int i = 0; i < pairCount; i++)
            {
                if (pairs[i].IsMet)
                {
                    met[pairs[i].A.Contact.Index * count + pairs[i].B.Contact.Index] = true;
                    pairs[i].Checked = -1;
                    pairs[kept++] = pairs[i];
                }
            }

            pairCount = kept;
            float widest = 0f;
            float highest = 0f;
            Vector3 up = count > 0 ? movers[0].Motor.Up : Vector3.zero;
            bool isOneUp = true;

            for (int i = 0; i < count; i++)
            {
                CharacterMover mover = movers[i];
                isOneUp &= mover.Motor.Up.Equals(up);
                starts[i] = mover.Contact.Start;
                widest = Mathf.Max(widest, mover.Motor.Radius);
                highest = Mathf.Max(highest, mover.Motor.Height);
                places[i] = GetPlace(mover.Contact.Start);
            }

            // Nobody reaches farther than this. A little more, for the rounding far from the origin.
            float farthestReach = 2f * widest + Gap + 4f * farthest;
            float limit = farthestReach + highest;
            limit = 1.01f * Mathf.Sqrt(farthestReach * farthestReach + limit * limit);

            for (int i = 0; i < count; i++)
            {
                CharacterMover a = movers[i];
                Vector3 start = starts[i];

                for (int k = i + 1; k < count && places[k] - places[i] < limit; k++)
                {
                    Vector3 apart = start - starts[k];
                    float square = apart.sqrMagnitude;

                    if (square > limit * limit)
                    {
                        continue;
                    }

                    // The same as below, for the widest of them.
                    if (isOneUp)
                    {
                        float height = Vector3.Dot(apart, up);

                        if (square - height * height >= farthestReach * farthestReach)
                        {
                            continue;
                        }
                    }

                    CharacterMover b = movers[k];
                    float distance = a.Motor.Radius + b.Motor.Radius + Gap;

                    // Twice, because others may push them on.
                    float reach = distance + 4f * farthest;
                    float reachAlong = 0.5f * (a.Motor.Height + b.Motor.Height) + reach;

                    // First what rules out most of them.
                    if (square < reach * reach + reachAlong * reachAlong && IsNear(a, b, apart, reach, reachAlong)
                        && !met[i * count + k] && a.IsInSameWorld(b))
                    {
                        bool goAlong = a.Contact.Carrier is not null && ReferenceEquals(a.Contact.Carrier, b.Contact.Carrier);
                        Vector3 carry = goAlong ? a.Contact.WayOfCarrier - b.Contact.WayOfCarrier : Vector3.zero;
                        float? spine = GetSpine(a.Motor, b.Motor);
                        Vector3 turn = goAlong && spine.HasValue && a.Contact.TurnOfCarrier == b.Contact.TurnOfCarrier
                            && Spines.AreParallel(a.Contact.TurnOfCarrier.normalized, a.Motor.Up) ? a.Contact.TurnOfCarrier : Vector3.zero;

                        if (pairCount == pairs.Length)
                        {
                            Array.Resize(ref pairs, 2 * pairCount);
                        }

                        pairs[pairCount++] = new Pair { A = a, B = b, Distance = distance, Spine = spine, Checked = -1, Carry = carry, Turn = turn };
                    }
                }
            }
        }

        private static bool IsNear(CharacterMover a, CharacterMover b, Vector3 apart, float reach, float reachAlong)
        {
            if (!Spines.AreParallel(a.Motor.Up, b.Motor.Up))
            {
                return apart.sqrMagnitude < reachAlong * reachAlong;
            }

            float height = Vector3.Dot(apart, a.Motor.Up);
            return apart.sqrMagnitude - height * height < reach * reach && Mathf.Abs(height) < reachAlong;
        }

        /// <summary>True when somebody has to go somewhere else.</summary>
        private static bool SolvePairs(float deltaTime, ref int passes)
        {
            bool isAnyMoved = false;
            int lastFair = 0;
            int idle = 0;
            float leastMissing = float.PositiveInfinity;

            // Who touches first is stopped first, and then may not get to the others at all.
            for (int i = 0; i < pairCount; i++)
            {
                ref Pair pair = ref pairs[i];

                if (!pair.IsMet)
                {
                    float way = GetWay(pair).magnitude;
                    pair.Touch = 0;

                    if (way >= TouchStep)
                    {
                        bool isTouched = TryTouch(pair, out float share, out _, out _);
                        pair.Touch = (int)((isTouched ? share * way : way) / TouchStep);

                        // Until one of the two is moved there is nothing else to find out.
                        pair.Checked = isTouched ? -1 : pair.A.Contact.Moves + pair.B.Contact.Moves;
                    }
                }
            }

            SortPairs();

            for (int pass = 0; pass < MaxPassesPerRound; pass++, passes++)
            {
                bool isMoved = false;
                bool doPushesIdle = idle >= MaxIdlePasses;
                float mostMissing = 0f;

                for (int i = 0; i < pairCount; i++)
                {
                    ref Pair pair = ref pairs[i];
                    int moves = pair.A.Contact.Moves + pair.B.Contact.Moves;

                    if (pair.Checked == moves)
                    {
                        continue;
                    }

                    if (!pair.IsMet && !pair.IsOver)
                    {
                        pair.Checked = moves;
                        TryMeet(ref pair, deltaTime);

                        // Off a head, where there may be somebody that has been looked at already.
                        isMoved |= pair.A.Contact.Moves + pair.B.Contact.Moves != moves;

                        if (!pair.IsMet)
                        {
                            continue;
                        }

                        pair.Checked = -1;
                        moves = pair.A.Contact.Moves + pair.B.Contact.Moves;
                    }

                    float missing = GetMissing(pair);

                    if (pair.IsInTheWay && missing > Tolerance && !AreBothDriven(pair))
                    {
                        Vector3 wayOfA = pair.A.Contact.Way;
                        Vector3 wayOfB = pair.B.Contact.Way;
                        bool isPush = pair.RuleOfA == CharacterContact.Push || pair.RuleOfB == CharacterContact.Push;
                        mostMissing = isPush ? Mathf.Max(mostMissing, missing) : mostMissing;
                        bool isFair = pass - lastFair < MaxFairPasses && pass < MaxPassesPerRound / 2 && !(isPush && doPushesIdle);
                        lastFair = GiveWay(pair, isFair, out float left) ? pass : lastFair;
                        pair.HasPushed = true;

                        // A wall may have taken one of them farther than that.
                        isMoved |= missing - left > MaxLeft || (pair.A.Contact.Way - wayOfA).magnitude > MaxLeft || (pair.B.Contact.Way - wayOfB).magnitude > MaxLeft;
                    }
                    else
                    {
                        pair.Checked = moves;
                    }
                }

                if (!isMoved)
                {
                    break;
                }

                if (!doPushesIdle)
                {
                    idle = mostMissing > MaxLeft && mostMissing > (1f - MinGain) * leastMissing ? idle + 1 : 0;
                    leastMissing = Mathf.Min(leastMissing, mostMissing);
                }

                isAnyMoved = true;
            }

            return isAnyMoved;
        }

        /// <summary>Neither of them can give way here. Their places come from elsewhere, where they are told apart.</summary>
        private static bool AreBothDriven(in Pair pair)
        {
            return pair.A.Contact.IsDriven && pair.B.Contact.IsDriven;
        }

        /// <summary>Whether what is missing besides their walks was missing already when the tick began, as nothing else has brought them closer.</summary>
        private static bool IsFromBefore(in Pair pair)
        {
            Body a = pair.A.Contact;
            Body b = pair.B.Contact;
            float carried = Mathf.Max(0f, Vector3.Dot(b.WayOfCarrier - a.WayOfCarrier + pair.Carry, pair.Normal));
            return pair.Room < Gap && carried + a.GetDrivenAgainst(pair.Normal) + b.GetDrivenAgainst(-pair.Normal) < Tolerance;
        }

        private static bool IsTouching(in Pair pair, float limit)
        {
            return pair.IsInTheWay && GetMissing(pair) > -limit;
        }

        private static float GetMissing(in Pair pair)
        {
            return pair.Room - Vector3.Dot(GetWay(pair), pair.Normal);
        }

        /// <summary>How much more A moves than B, besides what a platform does that carries both.</summary>
        private static Vector3 GetWay(in Pair pair)
        {
            return pair.A.Contact.Way - pair.B.Contact.Way - pair.Carry;
        }

        /// <summary>From where the two first touch, if they do, they may only go along each other.</summary>
        private static void TryMeet(ref Pair pair, float deltaTime)
        {
            if (!TryTouch(pair, out float share, out pair.Normal, out float free))
            {
                return;
            }

            float approach = -Vector3.Dot(GetWay(pair), pair.Normal);
            pair.Room = share == 0f ? Mathf.Min(-free, SeparationSpeed * deltaTime) : -share * approach;

            if (GetMissing(pair) <= Tolerance || share == 0f && pair.Turn != Vector3.zero && IsApartOnTheTurn(pair))
            {
                return;
            }

            pair.IsMet = true;
            if (!pair.A.HasContactRule && !pair.B.HasContactRule)
            {
                pair.RuleOfA = pair.A.CanMeet(pair.B) && pair.B.SeesLayerOf(pair.A) ? CharacterContact.Block : CharacterContact.Pass;
                pair.RuleOfB = CharacterContact.Block;
            }
            else
            {
                pair.RuleOfA = pair.A.GetContactRule(pair.B);
                pair.RuleOfB = pair.B.GetContactRule(pair.A);

                // The rules may have changed that.
                if (!pair.A.CanMeet(pair.B) || !pair.B.CanMeet(pair.A))
                {
                    pair.RuleOfA = CharacterContact.Pass;
                }
            }

            if (pair.IsInTheWay)
            {
                SlipOffHead(pair, deltaTime);
            }
        }

        /// <param name="free">How far they are from each other there. Less than zero when they start in each other.</param>
        private static bool TryTouch(in Pair pair, out float share, out Vector3 normal, out float free)
        {
            Vector3 way = GetWay(pair);
            share = free = 0f;
            normal = Vector3.zero;

            // The distance to something convex is a convex function of the share, so this never gets past the first touch.
            for (int i = 0; i < MaxApproaches; i++)
            {
                Vector3 offset = GetOffset(pair, pair.Carry + way * share);
                float distance = offset.magnitude;
                normal = distance > Tolerance ? offset / distance : Spines.GetSideways(pair.A.Motor.Up, pair.B.Motor.Up);
                free = distance - pair.Distance;
                float approach = -Vector3.Dot(way, normal);

                if (free <= Tolerance)
                {
                    return true;
                }

                if (approach <= 0f)
                {
                    return false;
                }

                share += free / approach;

                if (share >= 1f)
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether two that touch at first never come closer while the platform turns them round each other. Their walks look straight on
        /// the plane where they touch, but the turn bends them away from it.
        /// </summary>
        private static bool IsApartOnTheTurn(in Pair pair)
        {
            float angle = pair.Turn.magnitude;
            Vector3 axis = pair.Turn / angle;
            Vector3 apart = pair.A.Contact.Start - pair.B.Contact.Start;
            Vector3 whole = pair.A.Contact.Way - pair.B.Contact.Way;
            Vector3 rest = whole - (Quaternion.AngleAxis(angle, axis) * apart - apart);
            int slices = Mathf.CeilToInt(Mathf.Max(angle / TurnSlice, rest.magnitude / CurveStep));

            for (int i = 0; i <= slices; i++)
            {
                float share = (float)i / slices;
                Vector3 way = Quaternion.AngleAxis(angle * share, axis) * apart - apart + rest * share;

                if (GetOffset(pair, way).magnitude < pair.Distance - Tolerance)
                {
                    return false;
                }
            }

            return true;
        }

        private static float? GetSpine(KinematicMotor a, KinematicMotor b)
        {
            return Spines.AreParallel(a.Up, b.Up) ? 0.5f * (a.Height + b.Height) - a.Radius - b.Radius : null;
        }

        /// <summary>From the spine of B to that of A, after A has gone so much more than B.</summary>
        private static Vector3 GetOffset(in Pair pair, Vector3 way)
        {
            Vector3 apart = pair.A.Contact.Start - pair.B.Contact.Start + way;

            if (!pair.Spine.HasValue)
            {
                return Spines.GetOffset(apart, pair.A.Motor.HalfSpine, pair.B.Motor.HalfSpine);
            }

            float spine = pair.Spine.Value;
            Vector3 up = pair.A.Motor.Up;
            return apart - up * Mathf.Clamp(Vector3.Dot(apart, up), -spine, spine);
        }

        /// <summary>The one that has the other one below, as seen with its own head up.</summary>
        private static void SlipOffHead(in Pair pair, float deltaTime)
        {
            bool isAOnTop = Vector3.Dot(pair.Normal, pair.A.Motor.Up) >= MaxBalance;

            if (!isAOnTop && Vector3.Dot(-pair.Normal, pair.B.Motor.Up) < MaxBalance)
            {
                return;
            }

            CharacterMover upper = isAOnTop ? pair.A : pair.B;
            Vector3 aside = Vector3.ProjectOnPlane(isAOnTop ? pair.Normal : -pair.Normal, upper.Motor.Up);
            aside = aside.magnitude > Tolerance ? aside.normalized : Spines.GetSideways(upper.Motor.Up, (isAOnTop ? pair.B : pair.A).Motor.Up);
            upper.Contact.Move(aside * (SlipSpeed * deltaTime));
        }

        /// <summary>
        /// Who walks beside a wall need not have touched it, so it does not know it. Stepping back from someone who stands still may take
        /// it into that wall. It looks once in a tick.
        /// </summary>
        private static void FindWall(CharacterMover mover, Vector3 back)
        {
            Body body = mover.Contact;

            if (!body.HasLooked && !body.IsAtWall(back))
            {
                body.HasLooked = true;

                if (mover.FindWall(back, out Vector3 normal, out float distance))
                {
                    body.AddWall(normal, body.WayInWorld + back * distance, false);
                }
            }

            body.MustFollow |= body.IsAtWall(back);
        }

        /// <summary>
        /// Who walks into the other one steps back first, each by its share. What then remains comes from platforms, walls and
        /// others that push, and goes to the one that is moved towards the other. In a throng that may go round in circles, so after
        /// a while it is only a matter of who moves easily.
        /// </summary>
        /// <param name="left">What is left of what is missing, as nobody is to give it.</param>
        /// <returns>Whether one of them gave back some of its walk.</returns>
        private static bool GiveWay(in Pair pair, bool isFair, out float left)
        {
            Body a = pair.A.Contact;
            Body b = pair.B.Contact;
            float missing = GetMissing(pair);

            bool isOneWalkingBlock = !a.IsDriven && !b.IsDriven && a.DoesWalk != b.DoesWalk && (a.DoesWalk ? pair.RuleOfA : pair.RuleOfB) == CharacterContact.Block;

            if (isOneWalkingBlock)
            {
                FindWall(a.DoesWalk ? pair.A : pair.B, a.DoesWalk ? pair.Normal : -pair.Normal);
            }

            bool isAtWallA = a.IsAtWall(pair.Normal);
            bool isAtWallB = b.IsAtWall(-pair.Normal);
            Vector3 backA = pair.Normal;
            Vector3 backB = -pair.Normal;

            // Who is at a wall can still go back along it.
            bool canGiveBackA = isAtWallA && pair.RuleOfA == CharacterContact.Block && a.TryGetWayBack(pair.Normal, out backA);
            bool canGiveBackB = isAtWallB && pair.RuleOfB == CharacterContact.Block && b.TryGetWayBack(-pair.Normal, out backB);
            bool isWalkBackA = isAtWallA && pair.RuleOfA == CharacterContact.Block && !canGiveBackA && a.TryGetWalkBack(pair.Normal, out backA);
            bool isWalkBackB = isAtWallB && pair.RuleOfB == CharacterContact.Block && !canGiveBackB && b.TryGetWalkBack(-pair.Normal, out backB);
            canGiveBackA |= isWalkBackA;
            canGiveBackB |= isWalkBackB;

            if (canGiveBackA)
            {
                a.StopWalkAtWalls();
            }

            if (canGiveBackB)
            {
                b.StopWalkAtWalls();
            }

            // What one that is driven goes is no walk that it could give back.
            float walkOfA = a.IsDriven ? 0f : canGiveBackA ? a.GetWalkAgainst(backA) : Mathf.Max(0f, -Vector3.Dot(a.SelfMove, pair.Normal));
            float walkOfB = b.IsDriven ? 0f : canGiveBackB ? b.GetWalkAgainst(backB) : Mathf.Max(0f, Vector3.Dot(b.SelfMove, pair.Normal));
            float scale = walkOfA + walkOfB > missing ? missing / (walkOfA + walkOfB) : 1f;
            walkOfA *= scale;
            walkOfB *= scale;

            float rest = missing - walkOfA - walkOfB;
            float movedA = Mathf.Max(0f, -Vector3.Dot(a.Way, pair.Normal) - walkOfA);
            float movedB = Mathf.Max(0f, Vector3.Dot(b.Way, pair.Normal) - walkOfB);
            float restOfA = movedA + movedB > 0f ? rest * movedA / (movedA + movedB) : 0.5f * rest;

            // They were a little too close when the tick began. That is up to the one that walks. Otherwise it would move the other
            // one bit by bit.
            bool isLeft = a.DoesWalk != b.DoesWalk && IsFromBefore(pair);
            bool isUpToA = isLeft && a.DoesWalk && pair.RuleOfA == CharacterContact.Block;
            bool isUpToB = isLeft && b.DoesWalk && pair.RuleOfB == CharacterContact.Block;

            // The one that walks is at a wall: back along it, or nowhere, past its start. The other one has not brought them closer.
            // Less than the gap, they still do not touch.
            left = isOneWalkingBlock && (isUpToA && isAtWallA || isUpToB && isAtWallB) && rest < Gap ? rest : 0f;
            missing -= left;
            rest -= left;
            restOfA = isUpToA ? rest : isUpToB ? 0f : restOfA;

            float alongA = canGiveBackA ? isUpToA && !isWalkBackA ? walkOfA + rest : walkOfA : 0f;
            float alongB = canGiveBackB ? isUpToB && !isWalkBackB ? walkOfB + rest : walkOfB : 0f;

            // One that is driven goes its way, and the other one gives all of it, along its walls where it can.
            // Back along its walk only as far as it walked: the rest goes along the normal.
            alongA = b.IsDriven && canGiveBackA && !isWalkBackA ? missing : alongA;
            alongB = a.IsDriven && canGiveBackB && !isWalkBackB ? missing : alongB;
            bool isHeldA = a.IsDriven || !b.IsDriven && (isAtWallA || a.IsFarEnough(pair.Normal));
            bool isHeldB = b.IsDriven || !a.IsDriven && (isAtWallB || b.IsFarEnough(-pair.Normal));
            float shareOfA = walkOfA + restOfA;
            float shareOfB = missing - shareOfA;

            // In a throng where everyone pushes, who cannot get on stands its ground. Otherwise it would never come to rest.
            bool doBothPush = pair.RuleOfA == pair.RuleOfB;
            // With one that is driven nobody pushes: the other one gives way, whatever the rules say.
            bool isAnyDriven = a.IsDriven || b.IsDriven;
            bool canPushB = pair.RuleOfA == CharacterContact.Push && !(doBothPush && b.IsHeldUp) && !isHeldB && !isAnyDriven;
            bool canPushA = pair.RuleOfB == CharacterContact.Push && !(doBothPush && a.IsHeldUp) && !isHeldA && !isAnyDriven;
            Vector3 pushOfA = canPushB ? a.GetPush(b, -pair.Normal, shareOfA) : Vector3.zero;
            Vector3 pushOfB = canPushA ? b.GetPush(a, pair.Normal, shareOfB) : Vector3.zero;
            float pushedB = -Vector3.Dot(pushOfA, pair.Normal);
            float pushedA = Vector3.Dot(pushOfB, pair.Normal);
            float backOfA = shareOfA - pushedB + pushedA;
            Vector3 asideOfA = Vector3.zero;
            Vector3 asideOfB = Vector3.zero;

            if (!isFair)
            {
                backOfA = missing * a.Ease / (a.Ease + b.Ease);
            }
            else if (isHeldA == isHeldB)
            {
                a.Push(b, pushOfA);
                b.Push(a, pushOfB);
                asideOfA = pushOfB - pair.Normal * pushedA;
                asideOfB = pushOfA + pair.Normal * pushedB;
            }

            if (isHeldA != isHeldB)
            {
                backOfA = isHeldA ? alongA : missing - alongB;
            }

            float backOfB = missing - backOfA;
            alongA = Mathf.Min(alongA, backOfA);
            alongB = Mathf.Min(alongB, backOfB);
            a.Move(backA * alongA + pair.Normal * (backOfA - alongA) + asideOfA);
            b.Move(backB * alongB - pair.Normal * (backOfB - alongB) + asideOfB);

            // Not where that one has gone back along the wall instead.
            if (isHeldA && !isHeldB && areOthersWalls && a.IsLikeAWall(pair.Normal) && (!canGiveBackA || backOfB > Tolerance))
            {
                b.AddWall(-pair.Normal, true);
            }

            if (isHeldB && !isHeldA && areOthersWalls && b.IsLikeAWall(-pair.Normal) && (!canGiveBackB || backOfA > Tolerance))
            {
                a.AddWall(pair.Normal, true);
            }

            walkOfA = Mathf.Min(walkOfA, backOfA);
            walkOfB = Mathf.Min(walkOfB, backOfB);
            a.StepBack(pair.Normal, backA, walkOfA);
            b.StepBack(-pair.Normal, backB, walkOfB);

            // Who pushes is not in the way of the other one: it steps back as soon as that one cannot go on.
            if (backOfB <= 0f && pushedA <= 0f)
            {
                a.Hold(pair.Normal);
            }

            if (backOfA <= 0f && pushedB <= 0f)
            {
                b.Hold(-pair.Normal);
            }

            return walkOfA + walkOfB > Tolerance;
        }
    }
}
