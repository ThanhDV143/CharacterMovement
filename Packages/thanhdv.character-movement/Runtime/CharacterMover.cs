using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Runs the simulation on a GameObject, once per fixed tick. The rigidbody interpolates between ticks, so put
    /// visuals and facing on a child object: writing to this transform breaks the interpolation.
    /// <para>Below a parent that is scaled more along one axis than along another, the collider changes its shape when the object
    /// turns to another <see cref="Up"/>. That is not supported.</para>
    /// <para>Its Awake comes before that of other scripts, and what it is asked before tells that it stands still where its object is.
    /// What moves it does not work before, as on an instance of an inactive prefab. Takes over the rigidbody and does not restore it.</para>
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public sealed class CharacterMover : MonoBehaviour
    {
        private const float MinShift = 1e-5f;
        private const float MaxMissedShift = 2e-4f;
        private const float MaxMissedCarry = 1e-3f;
        private const float TimeTolerance = 1e-4f;

        /// <summary>Cosine. Who steers farther away from where it wanted to go may turn back.</summary>
        private const float SameInput = 0.9f;

        [Tooltip("In m/s\u00B2, in world space.")]
        [SerializeField] private Vector3 gravity = new(0f, -20f, 0f);
        [SerializeField] private KinematicMotorSettings motorSettings = new();
        [SerializeField] private LocomotionSettings locomotionSettings = new();

        private Rigidbody body;
        private CapsuleCollider capsule;

        // The capsule as it was created. Where its center is after a change of height depends on nothing but that height.
        private float firstHeight;
        private Vector3 firstCenter;
        private Vector3 firstCenterInBody;
        private Vector3 spineInBody;
        private float scaleAlong;
        private Vector3 centerInBody;
        private Vector3 centerOffset;
        private Quaternion rotation;

        /// <summary>What the body tells until the physics step.</summary>
        private Quaternion rotationBefore;
        private bool hasTurned;

        /// <summary>From when it is on until its Transform has got its place as it went off.</summary>
        private bool hasPlace;

        private KinematicMotor motor;
        private MovementSimulation simulation;
        private float jumpTimeLeft;
        private float airTime;
        private bool isFrozen;
        private bool isDriven;
        private Vector3 drivenPosition;
        private Vector3 drivenVelocity;
        private bool canJump = true;
        private bool hasMistake;
        private MovingPlatform carrier;

        /// <summary>The same, also while that stands still.</summary>
        private MovingPlatform ridden;

        /// <summary>What it stood on when that was no platform.</summary>
        private Collider stillGround;
        private bool wasInTheAir;

        /// <summary>
        /// What it stood on, when that was gone before it moved. It may come down in that tick already, which is told then. Its velocity
        /// stays as if it had stood all the time: how fast that ground was is not known any more.
        /// </summary>
        private Collider lostGround;

        /// <summary>So slowly that the ground still held it.</summary>
        private bool wasRising;
        private bool keptGround;

        // Where it stood when the tick began, there on its platform at the end of it.
        private Vector3 takeoff;

        // Until the next tick is over.
        private bool isPutThere;
        private bool wasPutThere;

        private Collider contactSupport;
        private Vector3 contactNormal;
        private Vector3 lastStep;
        private Vector3 progress;
        private Vector3 inputOfLastStep;

        /// <summary>Its last step was in the tick before this one.</summary>
        private bool hasJustStepped;
        private static int count;

        private GameObject ownObject;
        private int seenIn;
        private bool isSolid;
        private int layer;
        private static int look;

        /// <summary>World-space move direction. Kept until changed.</summary>
        public Vector3 MoveInput { get; set; }

        /// <inheritdoc cref="MovementInput.Speed"/>
        [field: SerializeField, Tooltip("In m/s, along the ground.")] public float MoveSpeed { get; set; } = 4f;

        /// <summary>
        /// In seconds. A call of <see cref="Jump"/> that comes earlier than the ground by no more than this, or later than its end,
        /// still works. Zero switches that off.
        /// </summary>
        [field: SerializeField, Min(0f), Tooltip("In seconds. How much too early or too late a jump may be asked for. Zero switches that off.")] public float JumpTolerance { get; set; } = 0.1f;

        /// <summary>
        /// Kept until changed. While false, calls of <see cref="Jump"/> are lost, and so is one from before that has not worked yet.
        /// </summary>
        public bool CanJump
        {
            get => canJump;
            set
            {
                canJump = value;
                jumpTimeLeft = value ? jumpTimeLeft : 0f;
            }
        }

        /// <summary>
        /// Kept until changed. While true, the character stays where it is, also in the air: it neither walks nor falls nor jumps,
        /// and impulses, accelerations and calls of <see cref="Jump"/> and <see cref="MovePhase"/> are lost. Its platform and other
        /// characters still move it, and the time of its phase goes on. Afterwards it is at rest.
        /// </summary>
        public bool Frozen
        {
            get => isFrozen;
            set
            {
                isFrozen = value;
                jumpTimeLeft = value ? 0f : jumpTimeLeft;
            }
        }

        /// <summary>
        /// Kept until changed. While true, its place comes from elsewhere, as from another computer or a replay: it goes where
        /// <see cref="MoveTo"/> puts it and stays there until the next call. It neither walks nor falls nor jumps, makes no queries,
        /// and nobody moves it or stands on it. Who it meets gives way to it as to a wall that moves, unless one of the two passes the
        /// other, see <see cref="ContactRule"/>. Impulses, accelerations, jumps and phases are lost meanwhile. A change drops all
        /// motion. Set it before the first tick of a character whose place comes from elsewhere.
        /// </summary>
        /// <exception cref="InvalidOperationException">Within a tick, see <see cref="MovementRunner"/>.</exception>
        public bool IsDriven
        {
            get => isDriven;
            set
            {
                MovementRunner.ThrowIfBusy();

                if (value != isDriven)
                {
                    isDriven = value;

                    // Before Awake there is nothing to drop yet.
                    if (motor != null)
                    {
                        Teleport(Position);
                    }
                }
            }
        }

        /// <inheritdoc cref="MovementSimulation.Gravity"/>
        public Vector3 Gravity
        {
            get => simulation == null ? gravity : simulation.Gravity;
            set
            {
                if (simulation == null)
                {
                    gravity = value;
                }
                else
                {
                    simulation.Gravity = value;
                }
            }
        }

        /// <summary>
        /// Where the head shall point, in world space. Kept until changed. The object turns there at the start of the next tick, at
        /// once, or stays as it is and tries again in every tick while there is no room, see <see cref="LastTurn"/>. Turn it little
        /// by little for a smooth look. What is no direction is ignored.
        /// </summary>
        public Vector3 DesiredUp { get; set; }

        /// <inheritdoc cref="MovementSimulation.Up"/>
        public Vector3 Up => simulation == null ? motorSettings.Up.normalized : simulation.Up;

        /// <summary>What became of <see cref="DesiredUp"/> in the last tick.</summary>
        public TurnResult LastTurn { get; private set; }

        public Vector3 Velocity => isDriven ? drivenVelocity : simulation == null ? Vector3.zero : simulation.SelfVelocity;

        /// <summary>
        /// What the character does by itself: walks, dashes, falls. For its animation, since <see cref="Velocity"/> is as seen from the
        /// ground below. Who stands against a wall on a belt has a velocity against the belt, but does not walk.
        /// </summary>
        public Vector3 OwnVelocity => isDriven ? drivenVelocity : simulation == null ? Vector3.zero : simulation.Own;

        public bool IsGrounded => !isDriven && simulation != null && simulation.IsGrounded;

        /// <summary>Where the object's pivot is at the end of the last tick. It is drawn a little behind that.</summary>
        public Vector3 Position => simulation == null ? transform.position : simulation.Position - centerOffset;

        /// <summary>The same for how the object is turned. It only follows <see cref="Up"/>.</summary>
        public Quaternion Rotation => simulation == null ? transform.rotation : rotation;

        /// <summary>The layers it collides with: what a game's own look around should take for solid too.</summary>
        public LayerMask CollisionMask => motorSettings.CollisionMask;

        /// <inheritdoc cref="MovementSimulation.Support"/>
        public Collider Support => isDriven ? null : simulation?.Support;

        /// <summary>
        /// The platform that <see cref="Support"/> was part of when the last tick was over, or null. Also when that part is destroyed by now.
        /// </summary>
        public MovingPlatform SupportPlatform => isDriven || simulation?.Platform == null ? null : simulation.Platform;

        /// <inheritdoc cref="MovementSimulation.ActivePhaseId"/>
        public int ActivePhaseId => simulation == null ? 0 : simulation.ActivePhaseId;

        /// <inheritdoc cref="MovementSimulation.ActivePhase"/>
        public VelocityPhase ActivePhase => simulation == null ? default : simulation.ActivePhase;

        /// <inheritdoc cref="MovementSimulation.LastPhaseEnd"/>
        public PhaseEnd LastPhaseEnd => simulation == null ? default : simulation.LastPhaseEnd;

        public MovementResult LastResult { get; private set; }

        /// <inheritdoc cref="MovementSimulation.Contacts"/>
        public ReadOnlySpan<MovementContact> Contacts => simulation == null ? default : simulation.Contacts;

        /// <summary>
        /// Velocity of the platform that the character stood on when the last tick began, where it stood. Zero once it has left that.
        /// While it stands there this is not part of <see cref="Velocity"/>. Who jumps or walks off takes it along, unless Keep Platform
        /// Velocity is switched off in the Inspector, and then it is.
        /// </summary>
        public Vector3 PlatformVelocity { get; private set; }

        /// <summary>How fast that platform turned around up, in degrees per second. For visuals that shall turn along.</summary>
        public float PlatformTurnSpeed { get; private set; }

        /// <summary>
        /// What this character does to another one in its way. Asked once per tick for everyone it meets, and before that once for
        /// everyone close by when one of them is to turn to another <see cref="Up"/>, and when it is to grow, see
        /// <see cref="TrySetHeight"/>. The other one is asked as well: they pass each
        /// other as soon as one of them says so, and one that blocks can still be pushed. Without an answer it blocks. It passes
        /// whoever is not in its collision mask, where
        /// <see cref="Physics.IgnoreCollision(Collider, Collider)"/> is set for the two capsules, and where one of these is disabled
        /// or a trigger.
        /// <para>Only to answer, not to deal damage or the like: in the end others may keep the two from touching. One that is
        /// teleported or disabled here is out of the way at once. Do not change the level here: the characters have seen it already
        /// and may heed that from the next tick on only.</para>
        /// </summary>
        public Func<CharacterMover, CharacterContact> ContactRule { get; set; }

        /// <summary>
        /// Tells apart two characters at exactly the same place that are alike in all else, as on a shared spawn point: it decides who
        /// goes to which side. When both have the same number, the one that was created first comes first. Only for games that create
        /// their characters again, maybe in another order, and need the same result: give each one the same number as before.
        /// </summary>
        public int TieBreaker { get; set; }

        internal Rigidbody Body => body;
        internal int CapsuleId { get; private set; }
        internal KinematicMotor Motor => motor;
        internal CharacterContacts.Body Contact { get; } = new();

        /// <summary>In the order in which they were created.</summary>
        internal int Number { get; private set; }

        private MovementSimulation Awoken => simulation ?? throw new InvalidOperationException($"{name} is not awake yet. A CharacterMover can be moved once its object is active.");

        /// <summary>In the editor, when it is added to an object. A capsule that has been set already stays.</summary>
        private void Reset()
        {
            CapsuleCollider added = GetComponent<CapsuleCollider>();

            if (added.radius == 0.5f && added.height == 1f && added.center == Vector3.zero)
            {
                added.radius = 0.4f;
                added.height = 1.8f;
                added.center = new Vector3(0f, 0.9f, 0f);
            }
        }

        /// <summary>What makes it impossible to move, or null.</summary>
        private string FindMistake(float radius, float height)
        {
            if (capsule.direction != 1)
            {
                return "needs a capsule along the Y axis. Set the Direction of the Capsule Collider to Y-Axis.";
            }

            if (!(radius > 0f) || float.IsInfinity(radius) || float.IsInfinity(height) || float.IsNaN(height) || transform.lossyScale.y == 0f)
            {
                return "needs a capsule with a radius and a height. Check the Capsule Collider and the scale of the object and its parents.";
            }

            return KinematicMotor.IsDirection(motorSettings.Up) ? null : "needs a direction for Up. Check it below Motor Settings.";
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            ownObject = gameObject;
            capsule = GetComponent<CapsuleCollider>();
            CapsuleId = capsule.GetInstanceID();

            Vector3 scale = transform.lossyScale;
            float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float height = Mathf.Max(capsule.height * Mathf.Abs(scale.y), 2f * radius);
            string mistake = FindMistake(radius, height);

            if (mistake != null)
            {
                Debug.LogError($"The CharacterMover of {name} is switched off: it {mistake}", this);
                hasMistake = true;

                // So that what else is asked of it does not fail as well.
                radius = 0.4f;
                height = 1.8f;
                motorSettings.Up = KinematicMotor.IsDirection(motorSettings.Up) ? motorSettings.Up : Vector3.up;
            }

            Number = count++;
            scaleAlong = scale.y == 0f ? 1f : scale.y;
            firstHeight = height;
            firstCenter = capsule.center;
            firstCenterInBody = centerInBody = Quaternion.Inverse(transform.rotation) * transform.TransformVector(capsule.center);
            spineInBody = Quaternion.Inverse(transform.rotation) * transform.TransformVector(Vector3.up);

            motor = new KinematicMotor(gameObject.scene.GetPhysicsScene(), radius, height, transform.position, motorSettings)
            {
                OwnCollider = capsule,
                LeavesMoversAside = true,
            };
            simulation = new MovementSimulation(motor, gravity, locomotionSettings);
            DesiredUp = KinematicMotor.IsDirection(DesiredUp) ? DesiredUp : motor.Up;
            enabled &= !hasMistake;
        }

        /// <summary>Makes the collider as high as the motor is.</summary>
        private void FollowHeight()
        {
            float raise = 0.5f * (motor.Height - firstHeight) / scaleAlong;
            capsule.height = motor.Height / Mathf.Abs(scaleAlong);
            capsule.center = firstCenter + Vector3.up * raise;
            centerInBody = firstCenterInBody + spineInBody * raise;
            centerOffset = rotation * centerInBody;
        }

        /// <summary>
        /// While disabled, the object may have been moved and pushes keep arriving. Start clean. Unity also disables and enables what is
        /// put into another scene, which may have physics of its own.
        /// </summary>
        private void OnEnable()
        {
            if (hasMistake)
            {
                enabled = false;
                return;
            }

            motor.World = gameObject.scene.GetPhysicsScene();
            MovingPlatform.KeepCenter(body);

            PenetrationProbe.Prepare(motor.World, capsule);
            Pose at = MovingPlatform.GetPoseOf(transform);
            Teleport(at.position, default, at.rotation);
            hasPlace = true;
            MovementRunner.Add(this);
        }

        private void OnDisable()
        {
            MovementRunner.Remove(this);
            MovingPlatform.ReleaseCenter(body);
            Contact.IsGone = true;
            simulation.Stop(PhaseEndReason.Disabled);

            HandBack();
        }

        /// <summary>
        /// From when it is off nothing is written to it any more, and it is wherever its Transform is. So that gets its place as it goes off, whatever
        /// was drawn last or written by the game since.
        /// </summary>
        internal void HandBack()
        {
            if (simulation != null && hasPlace)
            {
                hasPlace = false;
                MovingPlatform.HandBack(transform, new Pose(Position, rotation));
            }
        }

        /// <summary>False as well once it has been destroyed.</summary>
        internal bool IsThere => this != null && isActiveAndEnabled;
        internal bool WantsToTurn => motor.IsOtherUp(DesiredUp);

        internal bool BeginTurn()
        {
            LastTurn = TurnResult.Unchanged;
            return WantsToTurn;
        }

        internal void Turn()
        {
            if (isDriven)
            {
                // About its pivot, which goes on from there.
                Vector3 pivot = Position;
                rotationBefore = rotation;
                motor.Teleport(motor.Position, DesiredUp);
                Align(rotation);
                motor.Position = pivot + centerOffset;
                hasTurned = true;
                LastTurn = TurnResult.Turned;
                return;
            }

            LastTurn = simulation.Turn(DesiredUp);

            if (LastTurn == TurnResult.Turned)
            {
                rotationBefore = rotation;
                Align(rotation);
                hasTurned = true;
            }
        }

        /// <summary>The body follows the capsule, by the shortest way.</summary>
        private void Align(Quaternion from)
        {
            rotation = (Spines.GetTurn(from * Vector3.up, motor.Up) * from).normalized;
            centerOffset = rotation * centerInBody;
        }

        /// <summary>Moves as if there were no other characters.</summary>
        internal void Tick(float deltaTime)
        {
            if (isDriven)
            {
                TickDriven(deltaTime);
                return;
            }

            airTime = simulation.IsGrounded ? 0f : airTime + deltaTime;
            MovementInput input = new()
            {
                Move = MoveInput,
                Speed = MoveSpeed,
                Frozen = isFrozen,
                Jump = jumpTimeLeft > 0f,
                JumpsLate = JumpTolerance > 0f && airTime < JumpTolerance + TimeTolerance,
            };

            keptGround = simulation.KeepsGround;
            MovingPlatform platform = keptGround ? simulation.FindPlatform() : null;
            stillGround = keptGround && platform == null ? simulation.Support : null;
            input.IsGroundPut = platform != null && platform.LeavesRiders;

            // Else it takes it nowhere, as if it were gone.
            input.IsGroundGone = platform != null && !input.IsGroundPut && !simulation.IsBorneBy(platform);
            platform = input.IsGroundPut || input.IsGroundGone ? null : platform;
            Vector3[] carry = null;
            Vector3 carried = Vector3.zero;
            Vector3 turn = Vector3.zero;

            if (platform != null)
            {
                carry = platform.GetCarry(motor.LowerCenter, out carried, out turn);
            }

            PlatformVelocity = carried / deltaTime;
            PlatformTurnSpeed = carry == null ? 0f : platform.GetTurnAround(motor.Up) / deltaTime;
            carrier = carry == null ? null : platform;
            ridden = platform == null ? null : platform;
            takeoff = carry == null ? Vector3.zero : motor.LowerCenter + carried;

            input.IsOnPlatform = platform != null;
            input.IsOnStillGround = stillGround is not null;
            input.GroundVelocity = PlatformVelocity;
            input.IsPutThere = isPutThere;
            input.KeepsGiven = locomotionSettings.KeepPlatformVelocity;

            Vector3 start = simulation.Position;
            wasInTheAir = simulation.Support is null;
            wasRising = !wasInTheAir && !simulation.IsGrounded;
            Collider stoodOn = simulation.Support;
            bool isPushedDown = isPutThere && simulation.IsPushedDown(deltaTime);
            MovementResult result = simulation.Simulate(deltaTime, input, carry, turn);

            // Who has just been put there comes to rest on what is below.
            wasInTheAir &= !isPutThere || (isPushedDown && simulation.GroundBefore is null);
            lostGround = !isPutThere && simulation.HasLostGround ? stoodOn : null;
            wasPutThere = isPutThere && !wasInTheAir;
            isPutThere = false;
            LastResult = result;
            jumpTimeLeft = result.Jumped ? 0f : jumpTimeLeft - deltaTime;
            airTime = result.Jumped ? float.PositiveInfinity : airTime;
            // On the ground its walk goes up and down the slope, as its way does.
            Vector3 selfMove = simulation.VelocityAmongOthers * deltaTime;
            float rise = Vector3.Dot(motor.Up, result.SupportNormal);
            bool hasGround = IsOnGround && result.Support != null && rise > 0f;

            if (hasGround)
            {
                selfMove -= motor.Up * (Vector3.Dot(selfMove, result.SupportNormal) / rise);
            }

            Contact.Begin(start, simulation.Position, selfMove, motor.Up, carry == null && !motor.HasLostPlace);

            Contact.Given = simulation.Given;
            Contact.OwnVelocity = simulation.Own;

            // Who is held back by something does not go along with the others on it.
            bool isHeldBack = false;

            if (carry != null)
            {
                Vector3 missed = carried - motor.WayOfCarry;
                isHeldBack = Vector3.ProjectOnPlane(missed, motor.Up).magnitude > MaxMissedCarry;
            }

            Contact.Carrier = carry == null || isHeldBack ? null : platform.Frame;
            Contact.WayOfCarrier = isHeldBack ? motor.WayOfCarry : carried;
            Contact.TurnOfCarrier = Contact.Carrier == null ? Vector3.zero : turn;

            if (simulation.IsPhaseDriving)
            {
                Vector3 ground = hasGround ? result.SupportNormal : IsOnGround ? motor.Up : Vector3.zero;
                Contact.BeginPhase(simulation.SideVelocity * deltaTime, simulation.FullVelocity * deltaTime, simulation.PhaseIntent, ground);
            }

            contactSupport = result.Support;
            contactNormal = result.SupportNormal;
        }

        /// <summary>Straight to where it has been put.</summary>
        private void TickDriven(float deltaTime)
        {
            Vector3 start = motor.Position;
            motor.ForgetContacts();
            motor.Position = drivenPosition + centerOffset;
            Vector3 way = motor.Position - start;
            drivenVelocity = way / deltaTime;
            PlatformVelocity = Vector3.zero;
            PlatformTurnSpeed = 0f;
            LastResult = new MovementResult { ActualDisplacement = way };
            Contact.Begin(start, motor.Position, way, motor.Up, false, true);
            Contact.Given = drivenVelocity;
            Contact.OwnVelocity = Vector3.zero;

            // Nothing carries it, also where something did before.
            Contact.Carrier = null;
            Contact.WayOfCarrier = Contact.TurnOfCarrier = Vector3.zero;
        }

        /// <summary>And led by it, after its own move.</summary>
        private bool IsOnGround => simulation.IsGrounded && motor.KeepsGround;

        internal bool IsInSameWorld(CharacterMover other)
        {
            return motor.IsInSameWorld(other.motor);
        }

        private bool IsSolid => capsule.enabled && !capsule.isTrigger;

        internal bool CanTouch(CharacterMover other)
        {
            return IsSolid && other.IsSolid && motor.Sees(other.gameObject.layer) && !Physics.GetIgnoreCollision(capsule, other.capsule);
        }

        internal bool SeesLayerOf(CharacterMover other)
        {
            other.Look();
            return motor.Sees(other.layer);
        }

        /// <summary>Only a rule can change that while the characters meet, so it is not read again for each of those around.</summary>
        private void Look()
        {
            if (seenIn != look)
            {
                seenIn = look;
                isSolid = IsSolid;
                layer = ownObject.layer;
            }
        }

        /// <summary>From here on what others see of the characters is read anew.</summary>
        internal static void LookAgain()
        {
            look++;
        }

        internal bool CanMeet(CharacterMover other)
        {
            if (Contact.IsGone || other.Contact.IsGone)
            {
                return false;
            }

            Look();
            other.Look();
            return isSolid && other.isSolid && SeesLayerOf(other) && !Physics.GetIgnoreCollision(capsule, other.capsule);
        }

        internal CharacterContact GetContactRule(CharacterMover other)
        {
            return CanMeet(other) ? AskRule(other) : CharacterContact.Pass;
        }

        internal bool HasContactRule => ContactRule != null;

        internal CharacterContact AskRule(CharacterMover other)
        {
            if (ContactRule == null)
            {
                return CharacterContact.Block;
            }

            CharacterContact answer = ContactRule(other);
            LookAgain();
            return answer;
        }

        /// <summary>Goes where the others leave room for it, as far as the world lets it.</summary>
        /// <param name="isStopped">Whether the world has not let it get all the way.</param>
        /// <returns>False when that is where it is.</returns>
        internal bool FollowContact(out bool isStopped)
        {
            Vector3 left = Contact.Way - Contact.WayInWorld;
            isStopped = false;

            if (Contact.IsGone || left.magnitude < MinShift)
            {
                return false;
            }

            contactSupport = motor.Shift(left, simulation.SelfVelocity, out contactNormal);
            Vector3 missing = Contact.Start + Contact.Way - motor.Position;

            // Up and down it follows the ground. Only what somebody has pushed that way can be missing.
            float pushed = Vector3.Dot(left, motor.Up);
            missing = Vector3.ProjectOnPlane(missing, motor.Up)
                + motor.Up * Mathf.Clamp(Vector3.Dot(missing, motor.Up), Mathf.Min(0f, pushed), Mathf.Max(0f, pushed));

            Contact.Way = Contact.WayInWorld = motor.Position - Contact.Start;

            if (missing.magnitude > MaxMissedShift)
            {
                Contact.AddWall(-missing.normalized);
                isStopped = true;
            }

            return true;
        }

        /// <summary>See <see cref="KinematicMotor.FindWall"/>.</summary>
        internal bool FindWall(Vector3 direction, out Vector3 normal, out float distance)
        {
            return motor.FindWall(direction, out normal, out distance);
        }

        internal void AddContact(CharacterMover other, Vector3 normal)
        {
            motor.AddContact(other.capsule, normal);
        }

        /// <summary>False when it is there already, or when it cannot stay there.</summary>
        internal bool TryGoBack()
        {
            if (!Contact.CanStay || Contact.Way == Vector3.zero)
            {
                return false;
            }

            GoBack();
            Contact.Stop();
            return true;
        }

        /// <summary>To where it was when the tick began. It keeps its velocity.</summary>
        internal void GoBack()
        {
            contactSupport = motor.GoBack(Contact.Start, out contactNormal);
            Contact.Way = Contact.WayInWorld = Vector3.zero;
            Contact.Moves++;
        }

        /// <summary>
        /// Others have left it less than so much of its way, and it would turn back though it still wants to go the same way. Also when it
        /// gets ahead, if that only takes back its last step: at a door that is blocked one would go to and fro for good. Where they push
        /// each other one of the two is enough.
        /// </summary>
        internal bool CanRest(float limit)
        {
            bool isBack = IsTurningBack();
            bool isSlow = Contact.Way.magnitude < limit || (progress.magnitude < limit && (isBack || !Contact.GetsAhead));
            return CanStayInThrong() && Contact.Moves > 0 && (Contact.IsShoved ? isBack || isSlow : isBack && isSlow);
        }

        /// <summary>It has gone where another one rests, but has hardly got on lately either.</summary>
        internal bool CanRestToo(float limit)
        {
            return CanStayInThrong() && Contact.IsShoved && progress.magnitude < limit;
        }

        /// <summary>It stands where the tick began, though it would walk. Who was just pushed back stands for one tick before it goes on.</summary>
        internal bool IsHeldBack => Contact.Moves > 0 && !Contact.HasPhase && !Contact.IsStuck && Contact.Way.magnitude < MinShift && CanStayInThrong()
            && !(hasJustStepped && Vector3.Dot(Contact.OwnWay, lastStep) < 0f);

        /// <summary>From where the tick began. It walks on as fast as it gets on.</summary>
        /// <returns>False when it has lost its ground there.</returns>
        internal bool TryGo(Vector3 way)
        {
            Contact.Way = way;
            Contact.Moves++;
            FollowContact(out _);
            Contact.SelfMove = Contact.Way;
            return contactSupport != null;
        }

        private bool CanStayInThrong()
        {
            return !Contact.IsGone && Contact.CanStay && contactSupport != null && Contact.DoesWalk;
        }

        private bool IsTurningBack()
        {
            return Vector3.Dot(Contact.Way, lastStep) < 0f && Vector3.Dot(MoveInput.normalized, inputOfLastStep.normalized) > SameInput;
        }

        /// <summary>How far it would have got per tick lately, also while it rested.</summary>
        internal void RememberProgress(float share)
        {
            if (!Contact.IsGone)
            {
                progress = Vector3.Lerp(progress, Contact.Way, share);
            }
        }

        internal void ForgetContactsOutOfReach()
        {
            // Others are all it meets, and they are told anew.
            if (!isDriven)
            {
                motor.ForgetContactsOutOfReach();
            }
        }

        internal void RememberStep()
        {
            // A rule may have teleported it, then what it did before no longer counts.
            if (Contact.IsGone)
            {
                return;
            }

            hasJustStepped = Contact.CanStay && Contact.Way.magnitude > MinShift;

            if (!Contact.CanStay)
            {
                lastStep = Vector3.zero;
            }
            else if (Contact.Way.magnitude > MinShift)
            {
                lastStep = Contact.Way;
                inputOfLastStep = MoveInput;
            }
        }

        internal void EndContact(float deltaTime)
        {
            MovementResult result = LastResult;
            result.ActualDisplacement = Contact.WayInWorld;
            result.Crushed |= Contact.IsStuck;

            // With their heads apart, as on a planet, two that meet on the ground would lift each other off it.
            bool isHeldDown = IsOnGround && contactSupport != null;
            Vector3 left = GetVelocity(Contact.SelfMove);

            // On the ground hardly any of it is left a tick later, and whoever waits in a throng gets on sooner with it.
            if (!Contact.HasPhase && !isHeldDown)
            {
                left = Contact.StopAtOthers(left, motor.Contacts, deltaTime);
            }

            simulation.EndContact(left, contactSupport, contactNormal, ref result);

            if (Contact.HasPhase)
            {
                simulation.EndContactOfPhase(StopAtWalls(Contact.SideMove), StopAtWalls(Contact.FullMove), Contact.Blocked / deltaTime, ref result);
            }

            LastResult = result;

            Vector3 GetVelocity(Vector3 move)
            {
                Vector3 velocity = move / deltaTime;
                return isHeldDown ? Vector3.ProjectOnPlane(velocity, motor.Up) : velocity;
            }

            // The others may have turned it into a wall, also into one that it has slid along before.
            Vector3 StopAtWalls(Vector3 move)
            {
                Vector3 velocity = GetVelocity(move);
                return Contact.StopCount > 0 ? motor.StopAtWalls(velocity, simulation.VelocityAmongOthers, Contact.Stops, Contact.StopCount) : velocity;
            }
        }

        internal void EndTick(float deltaTime)
        {
            if (isDriven)
            {
                return;
            }

            // Before the phase ends: that takes over what they have left.
            if (!Contact.IsGone)
            {
                Contact.StopGiven(simulation, simulation.Support is not null, motor.Contacts, deltaTime);
            }

            if (simulation.IsInTickOfPhase)
            {
                MovementResult result = LastResult;
                simulation.EndTick(ref result);
                LastResult = result;
            }

            // A rule for contacts may have teleported it since.
            if (!Contact.IsGone)
            {
                ChangeGround(deltaTime);
            }
        }

        private void ChangeGround(float deltaTime)
        {
            MovementResult result = LastResult;
            Collider support = simulation.Support;
            Collider ground = support is not null ? support : simulation.GroundBetween;

            // Who goes on along the same ground has not come down. A phase that does not keep the ground finds none below on a platform that
            // sinks, and may come to stand on another part of it.
            bool isOnOther = lostGround is not null && ground is not null && (simulation.IsGroundElsewhere || (!ReferenceEquals(ground, lostGround)
                && (keptGround || !simulation.IsOfOwner(ground))));

            // A phase that does not keep the ground takes platforms for walls, also in its last tick.
            bool isAlong = ridden is not null && support is not null && ReferenceEquals(MovingPlatform.GetFrame(support), ridden.Frame);

            if (keptGround && isAlong && carrier is not null && !wasRising)
            {
                simulation.GoAlong(carrier.GetVelocity(takeoff, deltaTime), deltaTime);
            }
            else if (keptGround && !wasInTheAir && !wasRising && !wasPutThere && !isOnOther && ridden is null && support is not null
                && (ReferenceEquals(support, stillGround) || MovingPlatform.Find(support) == null))
            {
                simulation.StayOnStillGround(ref result);
            }
            else if (keptGround && (!isAlong || wasRising))
            {
                simulation.ChangeGround(carrier is null ? null : carrier.GetVelocity(takeoff, deltaTime), locomotionSettings.KeepPlatformVelocity, wasInTheAir || wasRising || isOnOther, wasPutThere, deltaTime, ref result);
            }

            // Only now: a platform that rises may have caught up with who still rises, more slowly than that.
            if (!isFrozen && (wasInTheAir || wasRising || isOnOther))
            {
                simulation.EndFall(simulation.GetVelocityOfGround(ground, deltaTime), wasInTheAir ? Vector3.zero : PlatformVelocity, deltaTime, ref result);
            }

            simulation.RememberOwner(stillGround);
            LastResult = result;
        }

        /// <param name="isGivenToPhysics">The physics step moves it there, so that it is drawn sliding from the start of the tick.</param>
        internal void CommitPose(bool isLast, bool isGivenToPhysics)
        {
            if (isGivenToPhysics)
            {
                body.MovePosition(Position);

                if (hasTurned)
                {
                    body.MoveRotation(rotation);
                }
            }
            else if (isLast)
            {
                // The body after that, when all Transforms are written.
                WriteTransform();
            }
            else
            {
                body.position = Position;

                if (hasTurned)
                {
                    body.rotation = rotation;
                }
            }

            hasTurned = false;
        }

        /// <summary>After the platform that it is below of in the hierarchy was put somewhere else.</summary>
        internal void WriteTransform()
        {
            if (simulation != null)
            {
                body.interpolation = RigidbodyInterpolation.None;
                transform.SetPositionAndRotation(Position, rotation);
            }
        }

        internal void WriteBody()
        {
            if (simulation != null)
            {
                body.position = Position;
                body.rotation = rotation;
                body.interpolation = RigidbodyInterpolation.Interpolate;
            }
        }

        /// <summary>Otherwise the body is still drawn sliding over from the old place until the next tick.</summary>
        private void Place(Vector3 position)
        {
            body.interpolation = RigidbodyInterpolation.None;
            transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
            body.position = position;
            body.rotation = rotation;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }

        /// <summary>Jumps in the next tick if grounded then. See <see cref="JumpTolerance"/>.</summary>
        public void Jump()
        {
            jumpTimeLeft = canJump && !isFrozen && !isDriven ? JumpTolerance + TimeTolerance : 0f;
        }

        /// <inheritdoc cref="MovementSimulation.AddAcceleration"/>
        public void AddAcceleration(Vector3 acceleration)
        {
            if (!isFrozen && !isDriven)
            {
                Awoken.AddAcceleration(acceleration);
            }
        }

        /// <inheritdoc cref="MovementSimulation.AddImpulse"/>
        public void AddImpulse(Vector3 velocityChange)
        {
            if (!isFrozen && !isDriven)
            {
                Awoken.AddImpulse(velocityChange);
            }
        }

        /// <inheritdoc cref="MovementSimulation.TryBeginPhase"/>
        /// <remarks>False while it is driven, see <see cref="IsDriven"/>.</remarks>
        public bool TryBeginPhase(in VelocityPhase phase, uint kind, out int id)
        {
            if (isDriven)
            {
                id = 0;
                return false;
            }

            return Awoken.TryBeginPhase(phase, kind, out id);
        }

        /// <inheritdoc cref="MovementSimulation.UpdatePhase"/>
        public bool UpdatePhase(int id, Vector3 direction, float speed)
        {
            return Awoken.UpdatePhase(id, direction, speed);
        }

        /// <inheritdoc cref="MovementSimulation.MovePhase"/>
        public bool MovePhase(int id, Vector3 displacement)
        {
            return Awoken.MovePhase(id, displacement);
        }

        /// <inheritdoc cref="MovementSimulation.TryCancelPhase"/>
        public bool TryCancelPhase(uint kind)
        {
            return Awoken.TryCancelPhase(kind);
        }

        /// <inheritdoc cref="MovementSimulation.EndPhase(int)"/>
        public bool EndPhase(int id)
        {
            return Awoken.EndPhase(id);
        }

        /// <inheritdoc cref="MovementSimulation.TrySetHeight"/>
        /// <remarks>
        /// Changes the collider as well. Other characters are in the way unless one of the two passes the other, see
        /// <see cref="ContactRule"/>. Not for use in such a rule. One that is driven grows without looking for room.
        /// </remarks>
        public bool TrySetHeight(float height)
        {
            _ = Awoken;

            if (isDriven)
            {
                MovementRunner.ThrowIfBusy();
                motor.SetHeight(height);
                FollowHeight();
                return true;
            }

            bool isSet;
            motor.BeginInTheWay();

            try
            {
                if (height > motor.Height && !float.IsInfinity(height))
                {
                    CharacterTurns.FindInTheWay(this, height);
                }

                isSet = simulation.TrySetHeight(height);
            }
            finally
            {
                motor.EndInTheWay();
            }

            if (isSet)
            {
                FollowHeight();
            }

            return isSet;
        }

        /// <summary>
        /// Where a driven character's pivot goes in the next tick, and where its head points then, see <see cref="IsDriven"/>. It goes
        /// straight there and pushes who is in the way. Kept until changed. For a jump that pushes nobody, use <see cref="Teleport"/>.
        /// </summary>
        /// <param name="up">It turns there at the start of the tick, without looking for room. None, or one of no length, keeps the old one.</param>
        /// <exception cref="InvalidOperationException">When it is not driven, or within a tick, see <see cref="MovementRunner"/>.</exception>
        public void MoveTo(Vector3 position, Vector3 up = default)
        {
            MovementRunner.ThrowIfBusy();

            if (!isDriven)
            {
                throw new InvalidOperationException("Only a driven character is moved to a place. Set IsDriven first.");
            }

            if (float.IsNaN(position.sqrMagnitude) || float.IsInfinity(position.sqrMagnitude))
            {
                throw new ArgumentException("Position must be finite.", nameof(position));
            }

            drivenPosition = position;
            DesiredUp = KinematicMotor.IsDirection(up) ? up : DesiredUp;
        }

        /// <summary>Moves the object's pivot without collision or interpolation and drops all motion.</summary>
        /// <param name="up">Also turns it, without looking for room. None, or one of no length, keeps the old one.</param>
        public void Teleport(Vector3 position, Vector3 up = default)
        {
            _ = Awoken;
            Physics.SyncTransforms();

            // It is drawn between two ticks. What the game has written there counts all the same.
            Teleport(position, up, IsClose(body.rotation, rotation) || IsClose(body.rotation, rotationBefore) ? rotation : transform.rotation);
        }

        private static bool IsClose(Quaternion a, Quaternion b)
        {
            float sign = Mathf.Sign(Quaternion.Dot(a, b));
            return Mathf.Abs(a.x - sign * b.x) < 1e-5f && Mathf.Abs(a.y - sign * b.y) < 1e-5f && Mathf.Abs(a.z - sign * b.z) < 1e-5f && Mathf.Abs(a.w - sign * b.w) < 1e-5f;
        }

        private void Teleport(Vector3 position, Vector3 up, Quaternion from)
        {
            Awoken.Teleport(position, up);
            drivenPosition = position;
            drivenVelocity = Vector3.zero;
            isPutThere = true;
            DesiredUp = KinematicMotor.IsDirection(up) ? motor.Up : DesiredUp;
            Align(from);
            rotationBefore = rotation;
            hasTurned = false;
            motor.Position = position + centerOffset;
            Contact.IsGone = true;
            lastStep = progress = Vector3.zero;
            hasJustStepped = false;
            jumpTimeLeft = 0f;
            airTime = float.PositiveInfinity;
            LastResult = default;
            PlatformVelocity = Vector3.zero;
            PlatformTurnSpeed = 0f;
            Place(position);
        }

        /// <inheritdoc cref="MovementSimulation.CaptureState"/>
        public CharacterState CaptureState()
        {
            MovementRunner.ThrowIfBusy();
            return new CharacterState
            {
                Simulation = Awoken.CaptureState(),
                Rotation = rotation,
                MoveInput = MoveInput,
                MoveSpeed = MoveSpeed,
                CanJump = canJump,
                Frozen = isFrozen,
                DesiredUp = DesiredUp,
                Driven = isDriven,
                DrivenPosition = drivenPosition,
                DrivenVelocity = drivenVelocity,
                JumpTimeLeft = jumpTimeLeft,
                AirTime = airTime,
                IsPutThere = isPutThere,
                LastStep = lastStep,
                Progress = progress,
                InputOfLastStep = inputOfLastStep,
                HasJustStepped = hasJustStepped,
                ActualDisplacement = LastResult.ActualDisplacement,
                ResolvedVelocity = LastResult.ResolvedVelocity,
                SupportNormal = LastResult.SupportNormal,
                IntentBlocked = LastResult.IntentBlocked,
                Jumped = LastResult.Jumped,
                Landed = LastResult.Landed,
                LandingSpeed = LastResult.LandingSpeed,
                Wedged = LastResult.Wedged,
                Crushed = LastResult.Crushed,
                LastTurn = LastTurn,
                PlatformVelocity = PlatformVelocity,
                PlatformTurnSpeed = PlatformTurnSpeed,
            };
        }

        /// <inheritdoc cref="MovementSimulation.RestoreState"/>
        /// <remarks>
        /// The collider and the Transform are there at once. See <see cref="MovementRunner"/> for how to play
        /// several. Not while disabled: enabling it drops all motion.
        /// </remarks>
        public void RestoreState(in CharacterState state, Collider support = null, MovingPlatform platform = null)
        {
            MovementRunner.ThrowIfBusy();
            _ = Awoken;
            state.Check(motor.Radius);

            // What has been written to a transform before that would go over the body later.
            Physics.SyncTransforms();
            MovementRunner.FindAllBodies();
            simulation.RestoreState(state.Simulation, support, platform);
            rotation = StateValue.GetRotation(state.Rotation, nameof(state.Rotation));
            hasTurned = false;
            FollowHeight();
            MoveInput = state.MoveInput;
            MoveSpeed = state.MoveSpeed;
            canJump = state.CanJump;
            isFrozen = state.Frozen;
            DesiredUp = state.DesiredUp;
            isDriven = state.Driven;
            drivenPosition = state.DrivenPosition;
            drivenVelocity = state.DrivenVelocity;
            jumpTimeLeft = state.JumpTimeLeft;
            airTime = state.AirTime;
            isPutThere = state.IsPutThere;
            lastStep = state.LastStep;
            progress = state.Progress;
            inputOfLastStep = state.InputOfLastStep;
            hasJustStepped = state.HasJustStepped;
            LastResult = new MovementResult
            {
                ActualDisplacement = state.ActualDisplacement,
                ResolvedVelocity = state.ResolvedVelocity,
                IntentBlocked = state.IntentBlocked,
                Support = simulation.Support,
                SupportNormal = simulation.Support is null ? state.SupportNormal : simulation.SupportNormal,
                Jumped = state.Jumped,
                Landed = state.Landed,
                LandingSpeed = state.LandingSpeed,
                Wedged = state.Wedged,
                Crushed = state.Crushed,
            };
            LastTurn = state.LastTurn;
            PlatformVelocity = state.PlatformVelocity;
            PlatformTurnSpeed = state.PlatformTurnSpeed;
            rotationBefore = rotation;
            WriteTransform();

            // Otherwise what is written there would go over the body later, when that has gone on in ticks that are not drawn.
            Physics.SyncTransforms();
            WriteBody();
        }

        /// <inheritdoc cref="MovementSimulation.RestoreContacts"/>
        public void RestoreContacts(ReadOnlySpan<MovementContact> contacts)
        {
            MovementRunner.ThrowIfBusy();
            Awoken.RestoreContacts(contacts);
        }
    }
}
