using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Moves a kinematic rigidbody so that characters ride along: lifts, turntables, ships. Say where it goes with
    /// <see cref="MoveTo"/> from any script, or let it follow a <see cref="Source"/> that an animation moves. Nothing else
    /// may move the rigidbody while it is on its way.
    /// <para>Below another platform in the hierarchy it is mounted on the nearest one: it moves along with that.</para>
    /// <para>Disabled it goes nowhere by itself, but stays solid and stays on its mount. With its GameObject switched off it stays where it
    /// was after its last tick and goes along with its mount. Switched on it starts from where its Transform is by then, at rest.</para>
    /// <para>While it is on, it sets the center of mass and the inertia of its body, and gives back what was there afterwards.</para>
    /// <para>Of several platforms in exactly the same place a character stands on one, and stays with it as long as that bears it. Which
    /// one it comes down on is told by where they are, how they move in that tick and their shape. Only for those alike in all of that it is
    /// the order in which they were created. Meshes that cannot be read, see Read/Write in their import settings, count as alike when
    /// they have the same size and the same number of corners.</para>
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class MovingPlatform : MonoBehaviour
    {
        /// <summary>How far the straight pieces of a rider's way may lie inside the arc it describes.</summary>
        private const float ArcTolerance = 2e-3f;

        /// <summary>How far anything on it may move by turning before that counts. Only for rounding errors.</summary>
        private const float TurnTolerance = 1e-4f;

        /// <summary>For each number of a position, in proportion to how far from the origin it is.</summary>
        private const float PositionTolerance = 5e-7f;

        /// <summary>For each number of a quaternion.</summary>
        private const float RotationTolerance = 5e-7f;

        // One path for every power of two. Only filled and used within the move of one character.
        private static readonly Vector3[][] Paths = { new Vector3[1], new Vector3[2], new Vector3[4], new Vector3[8], new Vector3[16], new Vector3[32], new Vector3[64] };
        private static readonly List<MovingPlatform> Teleported = new(64);
        /// <summary>For one search at a time. With room for more parts than a platform has, as some may be switched on only later.</summary>
        private static readonly List<Collider> Found = new(4096);
        private static readonly List<Rigidbody> Below = new(64);
        private static readonly List<Pose> PlacesBelow = new(64);
        private static bool isAnyMoved;
        private static bool isAnyShapeLost = true;

        [Tooltip("Optional, else a script calls MoveTo. The platform follows this object, for example one without a mesh that an Animator moves in mode Animate Physics. "
            + "Put it below the mount if it shall move along with that.")]
        [SerializeField] private Transform source;

        private Rigidbody body;
        private MovingPlatform mount;

        /// <summary>False from when it is switched on or gets another parent until <see cref="Settle"/>.</summary>
        private bool isMountKnown;
        private Pose placeOnMount;
        private Pose target;
        private bool hasTarget;
        private Pose start;
        private Pose end;

        /// <summary>Until it ticks again, it may have been moved by hand, however little.</summary>
        private bool isEndKnown;
        private Quaternion turned;
        private float angle;
        private float extent;
        private int tick = -1;
        /// <summary>From when it has worked out where it goes in this tick until all have moved. Only then the way counts, or it would be the one of the tick before.</summary>
        private bool hasTickPose;
        private bool leavesRiders;

        /// <summary>The time of the physics step that shall make the last move.</summary>
        private float givenToPhysicsAt = -1f;

        /// <summary>
        /// Where the transform stands whenever Unity works out from it where the colliders are within the body. Always at the same
        /// place, otherwise their rounding errors would depend on how often it was drawn, and a tick played again would end elsewhere.
        /// </summary>
        private Pose shape;
        private bool isShapeKnown;

        /// <summary>The transform was written elsewhere since.</summary>
        private bool isShapeLost;

        /// <summary>Unity has made some of its colliders since, wherever the transform stood then.</summary>
        private bool isAnyPartNew;

        /// <summary>It has moved and is not drawn there yet.</summary>
        private bool isDrawnElsewhere;

        /// <summary>The physics step moves its Transform there, or has done so. Until then it is drawn on the way.</summary>
        private bool isOnItsWay;

        /// <summary>Its Transform was written in this tick, its body not yet.</summary>
        private bool isBodyDue;

        /// <summary>The physics step has moved the body since: it is not quite where it would be if that had been written.</summary>
        private bool isLeftToPhysics;

        /// <summary>The lowest platform that it moves as one with in this tick, or itself. Between two ticks always itself.</summary>
        private MovingPlatform frame;

        /// <inheritdoc cref="frame"/>
        internal MovingPlatform Frame => frame;

        /// <summary>The platform follows this object. Goes before <see cref="MoveTo"/>. For a lasting teleport, move the source as well.</summary>
        public Transform Source
        {
            get => source;
            set => source = value;
        }

        /// <summary>One for each frame that moves in the current tick, while characters move. Empty at any other time.</summary>
        internal static readonly List<MovingPlatform> OnTheirWay = new();

        internal bool Moves => !AreSame(start, end);

        /// <summary>Put somewhere since the last tick: what stood on it does not go along.</summary>
        internal bool LeavesRiders => leavesRiders;

        internal PhysicsScene World { get; private set; }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            frame = this;
            OfBodies[body] = this;
            MakeRoomForAncestors();
            MovementRunner.Add(this);

            // A copy of one that is in the game brings its own along.
            (TryGetComponent(out PlatformObject whole) ? whole : gameObject.AddComponent<PlatformObject>()).Platform = this;
        }

        private void OnEnable()
        {
            hasTarget = false;
            leavesRiders = true;
            isAnyMoved = true;
            givenToPhysicsAt = -1f;

            if (HasPlace)
            {
                // Only its component was off. What is mounted on it has gone on as well.
                start = end;
                SetBody(end);
            }
            else
            {
                Begin();
            }

            KeepCenter(body);
            ForgetShape();

            if (!MovementRunner.IsBusy)
            {
                HasAnyPartChanged();
            }
        }

        private void OnDisable()
        {
            ReleaseCenter(body);
        }

        /// <summary>Its object is on again, whether it is itself or not. It may have been moved meanwhile, as objects from a pool are.</summary>
        internal void Begin()
        {
            isMountKnown = false;
            isEndKnown = false;
            isDrawnElsewhere = false;
            isAnyMoved = true;
            givenToPhysicsAt = -1f;

            // Until it is known where it stands. The smoothing would leave it behind while its mount is drawn on.
            body.interpolation = RigidbodyInterpolation.None;
            ForgetShape();
        }

        /// <summary>
        /// PhysX keeps where the center of mass is and works out the rest from it. Unity changes it with every collider, and forgets it
        /// while the object is inactive, so the place of the body would change in the last digits. It means nothing for a kinematic one.
        /// </summary>
        internal static void KeepCenter(Rigidbody body)
        {
            // Not yet: Unity 6 works it out once more after the object has been enabled.
            Centers.Add(body);
        }

        /// <summary>For whoever lets the body fall now. What the game had set is there again.</summary>
        internal static void ReleaseCenter(Rigidbody body)
        {
            Centers.Remove(body);

            if (!Masses.Remove(body, out Mass mass))
            {
                return;
            }

            if (mass.IsCenterAutomatic)
            {
                body.automaticCenterOfMass = true;
            }
            else
            {
                body.centerOfMass = Vector3.one;
                body.centerOfMass = mass.Center;
            }

            if (mass.IsTensorAutomatic)
            {
                body.automaticInertiaTensor = true;
            }
            else
            {
                body.inertiaTensor = mass.Tensor;
                body.inertiaTensorRotation = mass.TensorRotation;
            }
        }

        private struct Mass
        {
            public bool IsCenterAutomatic;
            public bool IsTensorAutomatic;
            public Vector3 Center;
            public Vector3 Tensor;
            public Quaternion TensorRotation;
        }

        private static readonly Dictionary<Rigidbody, Mass> Masses = new(64);

        private void ForgetShape()
        {
            isShapeKnown = false;
            isAnyPartNew = true;
            isAnyShapeLost = true;
        }

        private void OnDestroy()
        {
            // Also when its body is gone already: the key is the object, not what Unity makes of it.
            if (body is not null)
            {
                OfBodies.Remove(body);
            }

            MovementRunner.Remove(this);
        }

        private void OnTransformParentChanged()
        {
            if (body is null)
            {
                return;
            }

            body.interpolation = RigidbodyInterpolation.None;
            isMountKnown = false;
            isAnyMoved = true;
            MakeRoomForAncestors();
            ForgetShape();
        }

        /// <summary>
        /// Goes there within the next tick, and takes its riders along. Call it once per tick, from a FixedUpdate in any order.
        /// The last call counts. The pose is relative to the mount if there is one, otherwise in world space. A turn takes the
        /// short way round.
        /// </summary>
        public void MoveTo(Vector3 position, Quaternion rotation)
        {
            target = new Pose(position, rotation);
            hasTarget = true;
        }

        /// <summary>Where it is after the last tick. Its Transform is drawn between two ticks, and is left alone by ticks that are not drawn.</summary>
        public Vector3 Position => GetToldPose().position;

        /// <inheritdoc cref="Position"/>
        public Quaternion Rotation => GetToldPose().rotation;

        private Pose GetToldPose()
        {
            // Its body still stands where its Transform is until it has found its place on the mount.
            bool isOnMount = body is not null && gameObject.activeInHierarchy && (isMountKnown || GetMountOf(transform) == null);
            return isOnMount ? GetPose(out _) : GetPresentPose();
        }

        /// <summary>
        /// Only needed after two changes that nothing shows: a collider that was switched off and on again before the next tick, and a mesh that
        /// was changed in place. Without it a tick that is played again may differ in the last digits.
        /// </summary>
        public void RefreshColliders()
        {
            MeshContent.Forget();
            LoseShape();
        }

        private void LoseShape()
        {
            isShapeLost = isAnyPartNew = isAnyShapeLost = true;
        }

        /// <summary>
        /// Finds where it stands on its mount, the first time after it was switched on or got another parent. Who was not moved by that stays
        /// where it is. Else that is where its Transform stands seen from the one of the mount, put onto where the mount is: the mount may be drawn
        /// elsewhere. From then on the place counts, not the Transform.
        /// </summary>
        private void Settle()
        {
            if (isMountKnown)
            {
                return;
            }

            FindMount();
            isMountKnown = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            if (mount == null)
            {
                return;
            }

            Pose below = mount.GetSettledPose();

            placeOnMount = GetPlaceOn(mount, transform);
            start = end = Put(placeOnMount, below);
            isEndKnown = true;
            givenToPhysicsAt = -1f;
            SetBody(end);
            isDrawnElsewhere = true;
        }

        private Pose GetSettledPose()
        {
            if (body is not null && gameObject.activeInHierarchy)
            {
                Settle();
            }

            return GetPresentPose();
        }

        /// <summary>One that is off, or has never been on, is an object like any other: it goes along with what it is below of.</summary>
        private Pose GetPresentPose()
        {
            if (body is not null && !gameObject.activeInHierarchy && HasPlace)
            {
                return mount == null ? end : Put(placeOnMount, mount.GetPresentPose());
            }

            return body is null || !isMountKnown || !gameObject.activeInHierarchy ? GetPoseOf(transform) : GetPose(out _);
        }

        /// <summary>It is where the last tick has brought it to, on the same mount, whatever is drawn. Otherwise it is where its Transform is.</summary>
        private bool HasPlace => isEndKnown && isMountKnown && mount == GetMountOf(transform);

        /// <summary>
        /// From when it is off nothing is written to it any more, and it is wherever its Transform is. So that gets its place on the mount as it
        /// goes off, whatever was drawn last or written by the game since.
        /// </summary>
        internal void HandBack()
        {
            // What is below it before that, as it moves along with this one.
            GetComponentsInChildren(true, PlatformsOff);
            GetComponentsInChildren(true, CharactersOff);

            foreach (CharacterMover mover in CharactersOff)
            {
                mover.HandBack();
            }

            for (int i = PlatformsOff.Count - 1; i >= 0; i--)
            {
                PlatformsOff[i].HandBackAlone();
            }
        }

        private void HandBackAlone()
        {
            if (HasPlace)
            {
                PutBelow(transform, mount, mount == null ? end : placeOnMount);
            }

            // Who is below it may be on again before it is.
            isMountKnown = false;
            isEndKnown = false;
            hasTickPose = false;
        }

        private static readonly List<MovingPlatform> PlatformsOff = new(64);
        private static readonly List<CharacterMover> CharactersOff = new(64);

        private static void PutBelow(Transform of, MovingPlatform below, Pose place)
        {
            Pose at = below == null ? place : Put(place, new Pose(below.transform.position, below.transform.rotation));
            of.SetPositionAndRotation(at.position, at.rotation);
        }

        /// <summary>For a character, which has no place on a mount.</summary>
        internal static void HandBack(Transform of, Pose real)
        {
            MovingPlatform below = GetMountOf(of);
            PutBelow(of, below, below == null ? real : GetRelative(below.GetPresentPose(), real));
        }

        /// <summary>By the poses between the two alone.</summary>
        private static Pose GetPlaceOn(MovingPlatform below, Transform of)
        {
            Pose place = Pose.identity;

            for (Transform on = of; on != below.transform; on = on.parent)
            {
                place = on == of ? new Pose(on.localPosition, on.localRotation)
                    : new Pose(on.localPosition + (on.localRotation * Vector3.Scale(on.localScale, place.position)), on.localRotation * place.rotation);
            }

            place.position = Vector3.Scale(below.transform.lossyScale, place.position);
            return place;
        }

        private static Pose Put(Pose place, Pose below)
        {
            return new Pose(below.position + (below.rotation * place.position), below.rotation * place.rotation);
        }

        /// <summary>Where an object of the game is that is about to begin: with the platform that it is below of, which may be drawn elsewhere.</summary>
        internal static Pose GetPoseOf(Transform of)
        {
            MovingPlatform below = GetMountOf(of);

            if (below == null)
            {
                return new Pose(of.position, of.rotation);
            }

            return Put(GetPlaceOn(below, of), below.GetPresentPose());
        }

        /// <summary>
        /// Gets another parent, or none, and stays where it is after the last tick, with who stands on it. What <see cref="MoveTo"/> was told
        /// stays the same place in the world. Transform.SetParent goes by what is drawn instead, which may lie behind.
        /// </summary>
        public void SetParent(Transform parent)
        {
            MovementRunner.ThrowIfBusy();
            CheckAwake();

            if (!gameObject.activeInHierarchy || (parent != null && !parent.gameObject.activeInHierarchy))
            {
                // Off until it stands there, as it may go off or on by this: then all below it is told where it is by its Transform.
                bool isOn = gameObject.activeSelf;
                gameObject.SetActive(false);
                Pose here = GetPresentPose();
                transform.SetParent(parent, true);
                MovingPlatform below = GetMountOf(transform);
                PutBelow(transform, below, below == null ? here : GetRelative(below.GetSettledPose(), here));
                gameObject.SetActive(isOn);
                return;
            }

            SyncMoved();
            Settle();
            GetComponentsInChildren(Teleported);
            GetComponentsInChildren(Characters);

            foreach (MovingPlatform platform in Teleported)
            {
                platform.Settle();
                platform.start = platform.end = platform.GetPose(out _);
                platform.isEndKnown = true;
                platform.givenToPhysicsAt = -1f;
            }

            Pose goal = mount == null ? target : Put(target, mount.GetSettledPose());
            transform.SetParent(parent, true);

            // The bodies went to where they are drawn. They come back below.
            Physics.SyncTransforms();
            FindMount();
            isMountKnown = true;

            if (mount != null)
            {
                Pose below = mount.GetSettledPose();
                placeOnMount = GetRelative(below, end);
                goal = GetRelative(below, goal);
            }

            if (hasTarget)
            {
                target = goal;
            }

            foreach (MovingPlatform platform in Teleported)
            {
                // Unity tells those below it as well that a parent has changed. They stay on the mount that they had.
                platform.isMountKnown = true;
                platform.isDrawnElsewhere = true;
                platform.WriteBody();
            }

            foreach (CharacterMover mover in Characters)
            {
                if (mover.IsThere)
                {
                    mover.WriteBody();
                }
            }
        }

        /// <summary>Is there at once, without riders. The pose is relative like the one of <see cref="MoveTo"/>. What is mounted on it goes along.</summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            CheckAwake();

            if (!gameObject.activeInHierarchy)
            {
                PutBelow(transform, GetMountOf(transform), new Pose(position, rotation.normalized));
                return;
            }

            SyncMoved();
            FindMount();
            isMountKnown = true;
            hasTarget = false;
            placeOnMount = new Pose(position, rotation.normalized);
            end = placeOnMount;

            if (mount != null)
            {
                end = Put(placeOnMount, mount.GetSettledPose());
            }

            GetComponentsInChildren(Teleported);

            // Where the others stand on it, before it goes.
            foreach (MovingPlatform platform in Teleported)
            {
                platform.Settle();
            }

            foreach (MovingPlatform platform in Teleported)
            {
                platform.end = platform == this ? end : Put(platform.placeOnMount, platform.mount.end);
                platform.start = platform.end;
                platform.isEndKnown = true;
                platform.leavesRiders = true;
                platform.givenToPhysicsAt = -1f;
                platform.ForgetShape();
            }

            // Otherwise the bodies are still drawn sliding over from the old place until the next tick.
            ShowTree();
        }

        /// <summary>All that the next tick depends on, besides where it is told to go. Between two ticks.</summary>
        public PlatformState CaptureState()
        {
            CheckAwake();
            MovementRunner.ThrowIfBusy();

            if (!gameObject.activeInHierarchy)
            {
                MovingPlatform parent = GetMountOf(transform);
                Pose here = GetPresentPose();
                Pose offset = parent == null ? Pose.identity : GetPlaceOn(parent, transform);
                return new PlatformState
                {
                    Position = here.position,
                    Rotation = here.rotation,
                    HasMount = parent != null,
                    PositionOnMount = offset.position,
                    RotationOnMount = offset.rotation,
                    LeavesRiders = true,
                    ShapePosition = here.position,
                    ShapeRotation = here.rotation,
                };
            }

            SyncMoved();
            Settle();
            Pose pose = GetPose(out bool isWaiting);

            // So that the next tick begins with the same, whatever the body makes of it until then.
            if (!isWaiting)
            {
                end = pose;
                isEndKnown = true;
            }

            bool hasMount = mount != null;
            Pose at = isShapeKnown ? shape : pose;
            return new PlatformState
            {
                Position = pose.position,
                Rotation = pose.rotation,
                HasMount = hasMount,
                PositionOnMount = hasMount ? placeOnMount.position : Vector3.zero,
                RotationOnMount = hasMount ? placeOnMount.rotation : Quaternion.identity,
                HasTarget = hasTarget,
                TargetPosition = hasTarget ? target.position : Vector3.zero,
                TargetRotation = hasTarget ? target.rotation : Quaternion.identity,
                LeavesRiders = leavesRiders,
                ShapePosition = at.position,
                ShapeRotation = at.rotation,
            };
        }

        /// <summary>
        /// Goes on from there as if nothing had happened since. The collider and the Transform are there at once. What is mounted on it has a
        /// state of its own, to put back in any order. See <see cref="MovementRunner"/> for how to play several ticks.
        /// When the GameObject is inactive, restore its placement only and leave it inactive. Enabling it drops pending motion.
        /// </summary>
        /// <exception cref="ArgumentException">A value is not possible. Nothing has changed.</exception>
        public void RestoreState(in PlatformState state)
        {
            MovementRunner.ThrowIfBusy();
            CheckAwake();
            state.Check();

            if (!gameObject.activeInHierarchy)
            {
                Pose place = state.HasMount ? new Pose(state.PositionOnMount, StateValue.GetRotation(state.RotationOnMount, nameof(state.RotationOnMount)))
                    : new Pose(state.Position, StateValue.GetRotation(state.Rotation, nameof(state.Rotation)));
                PutBelow(transform, state.HasMount ? GetMountOf(transform) : null, place);
                return;
            }

            // What has been written to a transform before that would go over the body later.
            Physics.SyncTransforms();
            FindMount();
            isMountKnown = state.HasMount;
            placeOnMount = state.HasMount ? new Pose(state.PositionOnMount, StateValue.GetRotation(state.RotationOnMount, nameof(state.RotationOnMount))) : default;
            hasTarget = state.HasTarget;
            target = state.HasTarget ? new Pose(state.TargetPosition, StateValue.GetRotation(state.TargetRotation, nameof(state.TargetRotation))) : default;
            leavesRiders = state.LeavesRiders;
            start = end = new Pose(state.Position, StateValue.GetRotation(state.Rotation, nameof(state.Rotation)));
            isEndKnown = true;
            frame = this;
            givenToPhysicsAt = -1f;

            body.interpolation = RigidbodyInterpolation.Interpolate;
            Pose at = new(state.ShapePosition, StateValue.GetRotation(state.ShapeRotation, nameof(state.ShapeRotation)));
            shape = at;
            isShapeKnown = true;

            // Whatever the ticks that are dropped now have done to its colliders.
            LoseShape();
            ShowTree();
        }

        /// <summary>
        /// Puts the Transforms where the bodies are, also of what is below it: that has gone along with the one of this. So it does not matter in
        /// which order the states are put back, and what the game does next finds all of it in its place.
        /// </summary>
        private void ShowTree()
        {
            GetComponentsInChildren(Teleported);
            GetComponentsInChildren(Characters);

            foreach (MovingPlatform platform in Teleported)
            {
                // Who has just been switched on is still wherever its Transform is.
                if (platform.isEndKnown)
                {
                    platform.WriteTransform();
                }
            }

            foreach (CharacterMover mover in Characters)
            {
                if (mover.IsThere)
                {
                    mover.WriteTransform();
                }
            }

            // Otherwise what is written to the Transforms here would go over the bodies later, when these have gone on in ticks that are not drawn.
            Physics.SyncTransforms();

            foreach (MovingPlatform platform in Teleported)
            {
                if (platform.isEndKnown)
                {
                    platform.WriteBody();
                }
            }

            foreach (CharacterMover mover in Characters)
            {
                if (mover.IsThere)
                {
                    mover.WriteBody();
                }
            }
        }

        private static readonly List<CharacterMover> Characters = new(64);

        private void CheckAwake()
        {
            if (body is null)
            {
                throw new InvalidOperationException($"{name} is not awake yet. A MovingPlatform can be put somewhere once its object is active.");
            }
        }

        internal PhysicsScene FindWorld()
        {
            return World = gameObject.scene.GetPhysicsScene();
        }

        /// <summary>
        /// Where it is. A body tells a pose a little differently than it was written, and while it waits for the physics step it
        /// still tells where the last tick began. Only when something else has moved it, what it tells counts.
        /// </summary>
        private Pose GetPose(out bool isWaiting)
        {
            // After it has been moved by its transform, the rotation may be longer than one by more than what counts as the same.
            Pose told = new(body.position, body.rotation.normalized);

            if (isEndKnown && IsClose(told, end))
            {
                isWaiting = false;
                return end;
            }

            // Where Unity does not make the physics steps itself, there may be none for long.
            bool isStepSure = PhysicsStepAhead.IsMadeByUnity(gameObject.scene.GetPhysicsScene());
            isWaiting = givenToPhysicsAt >= 0f && (!isStepSure || Time.fixedTime.Equals(givenToPhysicsAt)) && IsClose(told, start);
            return isWaiting ? end : told;
        }

        /// <summary>Each platform by its body, from when it is awake until it is destroyed. Asking Unity for it takes several times as long.</summary>
        private static readonly Dictionary<Rigidbody, MovingPlatform> OfBodies = new(64, new ByReference());

        private sealed class ByReference : IEqualityComparer<Rigidbody>
        {
            public bool Equals(Rigidbody a, Rigidbody b) => ReferenceEquals(a, b);
            public int GetHashCode(Rigidbody body) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(body);
        }

        /// <summary>The platform on the object of this body. The body must be there.</summary>
        internal static bool TryFind(Rigidbody body, out MovingPlatform platform)
        {
            // One that is not awake yet is only known to Unity.
            return OfBodies.TryGetValue(body, out platform) || body.TryGetComponent(out platform);
        }

        /// <summary>The platform that a collider belongs to, or null.</summary>
        internal static MovingPlatform Find(Collider collider)
        {
            Rigidbody body = collider == null ? null : collider.attachedRigidbody;
            return body != null && TryFind(body, out MovingPlatform platform) ? platform : null;
        }

        /// <summary>The same for all colliders that move as one in this tick. Null for what has no rigidbody.</summary>
        internal static Component GetFrame(Collider collider)
        {
            MovingPlatform platform = Find(collider);
            return platform != null ? platform.frame : collider == null ? null : collider.attachedRigidbody;
        }

        /// <summary>
        /// Whose a part is: of a platform, or of a body of the game. Null for what has none. Not <see cref="GetFrame"/>: two platforms on one
        /// mount go the same way, but the one is not the other.
        /// </summary>
        internal static Component GetOwner(Collider part)
        {
            Rigidbody body = part == null ? null : part.attachedRigidbody;
            return body == null ? null : TryFind(body, out MovingPlatform platform) ? platform : body;
        }

        /// <summary>The same for a part that may be switched off by now, as its body does not know it any more. Null for one that is destroyed.</summary>
        internal static Component GetOwnerOfPart(Collider part)
        {
            Component owner = GetOwner(part);

            if (owner != null || part == null)
            {
                return owner;
            }

            Rigidbody body = part.GetComponentInParent<Rigidbody>(true);
            return body == null ? null : TryFind(body, out MovingPlatform platform) ? platform : body;
        }

        /// <summary>Whoever enabled a platform or changed its parent may have moved the transform as well. Before the first one ticks.</summary>
        internal static void BeginTick(List<MovingPlatform> platforms, PhysicsScene world)
        {
            SyncMoved();

            // Before anything looks for them: the turns of the characters do.
            foreach (MovingPlatform platform in platforms)
            {
                if (platform.World == world && platform.gameObject.activeInHierarchy)
                {
                    platform.Settle();
                    platform.TakeBack();
                    platform.hasTickPose = false;
                }
            }

            FindChanged(platforms, world);

            if (isAnyShapeLost)
            {
                FindShapes(platforms, world);
            }
        }

        /// <summary>
        /// The physics step leaves a body a last digit beside the pose that it was given, and a state that is put back writes that pose. So it is
        /// written here as well, or all that touches the platform would come out different when it is played again. Not where the game has put it.
        /// </summary>
        private void TakeBack()
        {
            if (!isLeftToPhysics)
            {
                return;
            }

            isLeftToPhysics = false;

            if (isEndKnown && AreSame(GetPose(out _), end))
            {
                SetBody(end);
            }
        }

        /// <summary>
        /// Unity works out where a part is within its body when that part is switched on or gets another size, from where the transform stands then,
        /// and nobody tells of it. In the last digits it would hang on what was drawn last. So each platform is looked at.
        /// </summary>
        private static void FindChanged(List<MovingPlatform> platforms, PhysicsScene world)
        {
            foreach (MovingPlatform platform in platforms)
            {
                // Also when all of it is worked out again anyway: a part that is off in this tick may be on in the next one.
                if (platform.World == world && platform.gameObject.activeInHierarchy && platform.HasAnyPartChanged())
                {
                    platform.LoseShape();
                }
            }
        }

        /// <summary>What a part has been like. Its layer, its material and whether it is a trigger do not matter here.</summary>
        private struct PartLook
        {
            public Collider Part;
            public bool IsOn;
            public Vector3 Center;
            public Vector3 Size;
            public Mesh Mesh;

            public PartLook(Collider part)
            {
                Part = part;
                IsOn = part.enabled && part.gameObject.activeInHierarchy;
                Center = Size = Vector3.zero;
                Mesh = null;

                switch (part)
                {
                    case BoxCollider box:
                        Center = box.center;
                        Size = box.size;
                        break;
                    case MeshCollider mesh:
                        Mesh = mesh.sharedMesh;
                        Size.x = mesh.convex ? 1f : 0f;
                        break;
                    case CapsuleCollider capsule:
                        Center = capsule.center;
                        Size = new Vector3(capsule.radius, capsule.height, capsule.direction);
                        break;
                    case SphereCollider sphere:
                        Center = sphere.center;
                        Size.x = sphere.radius;
                        break;
                }
            }

            public readonly bool IsLike(in PartLook other)
            {
                return IsOn == other.IsOn && Center.Equals(other.Center) && Size.Equals(other.Size) && ReferenceEquals(Mesh, other.Mesh);
            }
        }

        /// <summary>An object between a part and the platform, or the one of the part.</summary>
        private struct NodeLook
        {
            public Transform Node;
            public Transform Parent;
            public Vector3 Place;
            public Quaternion Rotation;
            public Vector3 Scale;

            public NodeLook(Transform node)
            {
                Node = node;
                Parent = node.parent;
                node.GetLocalPositionAndRotation(out Place, out Rotation);
                Scale = node.localScale;
            }

            public readonly bool IsLike(in NodeLook other)
            {
                return ReferenceEquals(Parent, other.Parent) && Place.Equals(other.Place) && Rotation.Equals(other.Rotation) && Scale.Equals(other.Scale);
            }
        }

        private static readonly HashSet<Transform> Nodes = new(4096);

        /// <summary>All that is below it, also what belongs to others that are mounted on it.</summary>
        private readonly List<Collider> allParts = new(8);
        private readonly List<PartLook> partLooks = new(8);
        private readonly List<NodeLook> nodeLooks = new(8);
        private Vector3 scaleLook;
        private struct AncestorLook
        {
            public Transform Node;
            public Vector3 Scale;
            public Quaternion Turn;
        }

        private readonly List<AncestorLook> shapeAncestors = new(4);

        private void MakeRoomForAncestors()
        {
            int depth = 0;

            for (Transform node = transform.parent; node != null; node = node.parent)
            {
                depth++;
            }

            if (depth > shapeAncestors.Capacity)
            {
                shapeAncestors.Capacity = depth;
            }
        }

        private bool HasScaleAboveChanged()
        {
            Transform node = transform.parent;
            int count = 0;
            bool changed = false;
            bool aTurnBelowChanged = false;

            while (node != null)
            {
                var look = new AncestorLook { Node = node, Scale = node.localScale, Turn = node.localRotation };
                changed |= aTurnBelowChanged && (look.Scale.x != look.Scale.y || look.Scale.y != look.Scale.z);

                if (count == shapeAncestors.Count)
                {
                    shapeAncestors.Add(look);
                    changed = true;
                }
                else
                {
                    AncestorLook previous = shapeAncestors[count];
                    changed |= !ReferenceEquals(previous.Node, node) || !previous.Scale.Equals(look.Scale);
                    aTurnBelowChanged |= !previous.Turn.Equals(look.Turn);
                    shapeAncestors[count] = look;
                }

                count++;
                node = node.parent;
            }

            if (count < shapeAncestors.Count)
            {
                shapeAncestors.RemoveRange(count, shapeAncestors.Count - count);
                changed = true;
            }

            return changed;
        }

        private bool HasAnyPartChanged()
        {
            Vector3 scale = transform.localScale;
            bool isChanged = HasScaleAboveChanged() | !scale.Equals(scaleLook);
            scaleLook = scale;
            GetComponentsInChildren(true, Found);
            bool isTreeSame = Found.Count == allParts.Count;

            for (int i = 0; i < Found.Count && isTreeSame; i++)
            {
                isTreeSame = ReferenceEquals(Found[i], allParts[i]);
            }

            if (!isTreeSame)
            {
                FindParts();
                return true;
            }

            for (int i = 0; i < partLooks.Count; i++)
            {
                PartLook look = new(partLooks[i].Part);

                if (!look.IsLike(partLooks[i]))
                {
                    partLooks[i] = look;
                    isChanged = true;
                }
            }

            for (int i = 0; i < nodeLooks.Count; i++)
            {
                NodeLook look = new(nodeLooks[i].Node);

                if (!ReferenceEquals(look.Parent, nodeLooks[i].Parent))
                {
                    FindParts();
                    return true;
                }

                if (!look.IsLike(nodeLooks[i]))
                {
                    nodeLooks[i] = look;
                    isChanged = true;
                }
            }

            return isChanged;
        }

        private void FindParts()
        {
            allParts.Clear();
            partLooks.Clear();
            nodeLooks.Clear();
            Nodes.Clear();

            foreach (Collider part in Found)
            {
                allParts.Add(part);

                if (!ReferenceEquals(GetOwnerOfPart(part), this))
                {
                    continue;
                }

                partLooks.Add(new PartLook(part));

                for (Transform node = part.transform; node != transform && Nodes.Add(node); node = node.parent)
                {
                    nodeLooks.Add(new NodeLook(node));
                }
            }
        }

        private static void SyncMoved()
        {
            if (isAnyMoved)
            {
                isAnyMoved = false;
                Physics.SyncTransforms();
            }

            foreach (Rigidbody body in Centers)
            {
                if (body != null)
                {
                    Masses[body] = new Mass
                    {
                        IsCenterAutomatic = body.automaticCenterOfMass,
                        IsTensorAutomatic = body.automaticInertiaTensor,
                        Center = body.centerOfMass,
                        Tensor = body.inertiaTensor,
                        TensorRotation = body.inertiaTensorRotation,
                    };
                    body.automaticCenterOfMass = false;
                    body.automaticInertiaTensor = false;

                    // Something else first: Unity 6 compares with what it was told last, not with what it has worked out since.
                    body.centerOfMass = Vector3.one;
                    body.centerOfMass = Vector3.zero;
                    body.inertiaTensorRotation = Quaternion.Euler(0f, 90f, 0f);
                    body.inertiaTensorRotation = Quaternion.identity;
                }
            }

            Centers.Clear();
        }

        private static readonly List<Rigidbody> Centers = new(64);

        /// <summary>
        /// Has Unity work out again where the parts of a platform are within its body, with the transform where it stood the first time.
        /// Only for those that have colliders on children, and only after their transform was written.
        /// </summary>
        private static void FindShapes(List<MovingPlatform> platforms, PhysicsScene world)
        {
            bool isAnyHere = false;
            isAnyShapeLost = false;

            foreach (MovingPlatform platform in platforms)
            {
                platform.isShaping = platform.isTreeLost = platform.isTreeShaped = false;
            }

            foreach (MovingPlatform platform in platforms)
            {
                // Whoever is switched off gets its colliders anew later.
                if (!platform.gameObject.activeInHierarchy || (!platform.isShapeLost && platform.isShapeKnown))
                {
                    continue;
                }

                if (platform.World != world)
                {
                    isAnyShapeLost = true;
                    continue;
                }

                MovingPlatform lowest = platform.GetLowest();

                if (!lowest.isTreeLost)
                {
                    lowest.isTreeLost = true;
                    lowest.isTreeShaped = lowest.CanBeShaped();
                    isAnyHere |= lowest.isTreeShaped;
                }
            }

            if (isAnyHere)
            {
                // What has been written to a transform since, so that the bodies tell it.
                Physics.SyncTransforms();
            }

            foreach (MovingPlatform platform in platforms)
            {
                if (platform.World != world || !platform.gameObject.activeInHierarchy || platform.GetLowest() is not { isTreeLost: true } lowest)
                {
                    continue;
                }

                if (!platform.isShapeKnown)
                {
                    platform.shape = platform.GetPose(out _);
                    platform.isShapeKnown = true;
                }

                platform.isShapeLost = platform.isAnyPartNew = false;
                platform.isShaping = lowest.isTreeShaped;

                if (platform.isShaping)
                {
                    platform.toldBefore = platform.GetPose(out _);
                }
            }

            if (!isAnyHere)
            {
                return;
            }

            // What is below a platform goes along with its transform, also what has a body of its own.
            Below.Clear();
            PlacesBelow.Clear();

            foreach (MovingPlatform platform in platforms)
            {
                if (platform.isTreeShaped)
                {
                    platform.GetComponentsInChildren(Bodies);

                    foreach (Rigidbody other in Bodies)
                    {
                        Below.Add(other);
                        PlacesBelow.Add(new Pose(other.position, other.rotation));
                    }
                }
            }

            // First all of it twice as large: Unity takes no notice of what changes a shape by very little, and would keep some of what was
            // there before.
            foreach (MovingPlatform platform in platforms)
            {
                if (platform.isShaping)
                {
                    platform.scaleBefore = platform.transform.localScale;
                    platform.transform.localScale = 2f * platform.scaleBefore;
                }
            }

            WriteShapes(platforms);

            foreach (MovingPlatform platform in platforms)
            {
                if (platform.isShaping)
                {
                    platform.transform.localScale = platform.scaleBefore;
                }
            }

            WriteShapes(platforms);

            for (int i = 0; i < Below.Count; i++)
            {
                Below[i].rotation = PlacesBelow[i].rotation;
                Below[i].position = PlacesBelow[i].position;
            }

            foreach (MovingPlatform platform in platforms)
            {
                if (platform.isShaping)
                {
                    // A body tells a pose a little differently each time it is written.
                    Pose told = new(platform.body.position, platform.body.rotation.normalized);
                    platform.end = platform.isEndKnown && IsClose(told, platform.end) ? platform.end : platform.toldBefore;
                    platform.isEndKnown = true;
                    platform.SetBody(platform.end);
                    platform.body.interpolation = RigidbodyInterpolation.Interpolate;
                    platform.isDrawnElsewhere = true;
                }
            }

            Below.Clear();
        }

        private static readonly List<Rigidbody> Bodies = new(64);
        private bool isTreeLost;
        private bool isTreeShaped;
        private bool isShaping;
        private bool isShapeWritten;
        private Pose toldBefore;
        private Vector3 scaleBefore;

        /// <summary>The one that all the others here are mounted on, or itself.</summary>
        private MovingPlatform GetLowest()
        {
            MovingPlatform lowest = this;

            while (GetMountOf(lowest.transform) is { } below && below != null)
            {
                lowest = below;
            }

            return lowest;
        }

#if UNITY_6000_0_OR_NEWER
        private const bool IsWorkedOutAlways = false;
#else
        private const bool IsWorkedOutAlways = true;
#endif

        /// <summary>
        /// Whether there is anything to work out. In Unity 6 a collider on the object of its own body stays as it was made.
        /// A body of the game would go wherever the transform goes, so then all stays as it is.
        /// </summary>
        private bool CanBeShaped()
        {
            GetComponentsInChildren(Bodies);

            foreach (Rigidbody other in Bodies)
            {
                if (!other.TryGetComponent(out MovingPlatform _) && !other.TryGetComponent(out CharacterMover _))
                {
                    return false;
                }
            }

            GetComponentsInChildren(Found);

            foreach (Collider part in Found)
            {
                Rigidbody whole = part.attachedRigidbody;

                if (whole != null && TryFind(whole, out MovingPlatform platform) && (IsWorkedOutAlways || platform.isAnyPartNew || whole.transform != part.transform))
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteShapes(List<MovingPlatform> platforms)
        {
            foreach (MovingPlatform platform in platforms)
            {
                platform.isShapeWritten = false;
            }

            foreach (MovingPlatform platform in platforms)
            {
                if (platform.isShaping)
                {
                    platform.WriteShape();
                }
            }

            Physics.SyncTransforms();
        }

        private void WriteShape()
        {
            if (isShapeWritten)
            {
                return;
            }

            isShapeWritten = true;

            // From the lowest one upwards: where one stands is worked out from where its mount does.
            MovingPlatform below = GetMountOf(transform);

            if (below != null)
            {
                below.WriteShape();
            }

            body.interpolation = RigidbodyInterpolation.None;
            transform.SetPositionAndRotation(shape.position, shape.rotation);
        }

        /// <summary>For so many that move at once.</summary>
        internal static void MakeRoom(int count)
        {
            OnTheirWay.Capacity = Mathf.Max(OnTheirWay.Capacity, count);
            KinematicMotor.MakeRoomComingBy(count);
        }

        /// <summary>From here on the platforms stand at the start of their way again, until the physics step moves them.</summary>
        internal static void EndTick()
        {
            OnTheirWay.Clear();
        }

        /// <summary>Works out this tick's move and shows the end of it to queries, which is where characters expect a platform.</summary>
        internal void Tick(int current)
        {
            if (tick == current)
            {
                return;
            }

            tick = current;

            if (!gameObject.activeInHierarchy)
            {
                return;
            }

            Settle();
            Pose before = end;
            bool wasKnown = isEndKnown;
            start = end = GetPose(out bool isWaiting);
            hasTickPose = true;
            isEndKnown = true;
            frame = this;

            // Where something else has put it, too. What the body tells is not quite where it is until that is written to it, and a state
            // that is put back writes it.
            if (isWaiting || !wasKnown || !AreSame(start, before))
            {
                SetBody(start);
            }

            if (mount != null)
            {
                mount.Tick(current);
            }

            // Where it goes, seen from the mount if there is one.
            Pose place = mount != null ? placeOnMount : start;

            if (enabled && source != null)
            {
                place = GetPlaceOfSource(current);
            }
            else if (enabled && hasTarget)
            {
                place = target;
            }

            hasTarget = false;

            if (mount == null)
            {
                end = place;
            }
            else
            {
                frame = AreSame(place, placeOnMount) ? mount.frame : this;
                placeOnMount = place;

                if (frame == this || mount.Moves)
                {
                    end = Put(place, mount.end);
                }
            }

            if (Moves)
            {
                extent = frame == this ? GetExtent() : 0f;
                SetBody(end);
                turned = end.rotation * Quaternion.Inverse(start.rotation);

                // Half a turn may be told both ways round, and must not go by the sign of the numbers.
                if (turned.w < 0f || (turned.w == 0f && KinematicMotor.Compare(new Vector3(turned.x, turned.y, turned.z), Vector3.zero) < 0))
                {
                    turned = new Quaternion(-turned.x, -turned.y, -turned.z, -turned.w);
                }

                angle = 2f * Mathf.Atan2(new Vector3(turned.x, turned.y, turned.z).magnitude, turned.w);

                if (frame == this)
                {
                    OnTheirWay.Add(this);
                }
            }
        }

        /// <summary>
        /// Relative to the mount if there is one. Below a platform it goes by the poses between the two: that one may not be drawn yet where
        /// it is.
        /// </summary>
        private Pose GetPlaceOfSource(int current)
        {
            MovingPlatform below = source.GetComponentInParent<MovingPlatform>(true);

            // One whose component is off still goes along with its mount. One that is off as a whole is an object like any other.
            while (below != null && (below.body is null || !below.gameObject.activeInHierarchy))
            {
                below = GetMountOf(below.transform);
            }

            Pose place;

            if (below == null || below == this || below.transform.IsChildOf(transform))
            {
                place = new Pose(source.position, source.rotation);
                return mount == null ? place : GetRelative(source.IsChildOf(mount.transform) ? mount.start : mount.end, place);
            }

            place = GetPlaceOn(below, source);

            if (below == mount)
            {
                return place;
            }

            below.Tick(current);
            place = Put(place, below.end);
            return mount == null ? place : GetRelative(mount.end, place);
        }

        /// <param name="isGivenToPhysics">The physics step makes the same move. It needs a start and an end to interpolate.</param>
        internal void CommitPose(bool isLast, bool isGivenToPhysics)
        {
            // One that a rule has switched off and on again meanwhile starts anew where it is now.
            if (!hasTickPose || !gameObject.activeInHierarchy)
            {
                return;
            }

            if (isGivenToPhysics)
            {
                bool wasShaped = isDrawnElsewhere;
                isDrawnElsewhere = false;
                isOnItsWay = Moves || wasShaped || mount != null;

                if (Moves)
                {
                    SetBody(start);
                    body.MovePosition(end.position);
                    body.MoveRotation(end.rotation);
                    givenToPhysicsAt = Time.fixedTime;
                    isLeftToPhysics = true;
                }
                else if (wasShaped)
                {
                    // Its transform stands elsewhere.
                    body.MoveRotation(end.rotation);
                    body.MovePosition(end.position);
                    isLeftToPhysics = true;
                }

                return;
            }

            // The body is there already. Drawing the mount takes this one along, also when it has not moved.
            isDrawnElsewhere |= Moves || isOnItsWay || (mount != null && mount.Moves);
            isOnItsWay = false;

            if (isLast)
            {
                Draw();
            }
        }

        /// <summary>The characters have made of its move what they do.</summary>
        internal void EndMove()
        {
            leavesRiders = false;
            hasTickPose = false;

            // Between two ticks each one is by itself, whatever it went along with in the last one.
            frame = this;
        }

        /// <summary>Otherwise it is still drawn sliding over from the old place until the next tick.</summary>
        private void Draw()
        {
            if (!isDrawnElsewhere || !gameObject.activeInHierarchy)
            {
                return;
            }

            isDrawnElsewhere = false;

            if (mount != null)
            {
                mount.Draw();
            }

            WriteTransform();
            isBodyDue = true;
        }

        /// <summary>When the Transforms of all are written.</summary>
        internal void WriteDrawnBody()
        {
            if (isBodyDue)
            {
                isBodyDue = false;
                if (gameObject.activeInHierarchy)
                {
                    WriteBody();
                }
            }
        }

        private void WriteTransform()
        {
            isDrawnElsewhere = isOnItsWay = false;
            body.interpolation = RigidbodyInterpolation.None;
            transform.SetPositionAndRotation(end.position, end.rotation);
            isShapeLost |= !AreSame(end, shape) || mount != null;
            isAnyShapeLost |= isShapeLost;
        }

        private void WriteBody()
        {
            SetBody(end);
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }

        /// <summary>The position last. Otherwise the turn about the center of mass changes it a little, depending on how it was turned before.</summary>
        private void SetBody(Pose pose)
        {
            body.rotation = pose.rotation;
            body.position = pose.position;
        }

        /// <summary>The way of a point on the platform during this tick, in pieces, or null when it stands still.</summary>
        /// <param name="turn">See <see cref="Turn"/>.</param>
        internal Vector3[] GetCarry(Vector3 point, out Vector3 whole, out Vector3 turn)
        {
            whole = turn = Vector3.zero;

            if (!Moves || leavesRiders)
            {
                return null;
            }

            Vector3 arm = point - start.position;
            turn = Turn;
            Vector3[] path = Paths[GetPathIndex(point)];

            for (int i = 0; i < path.Length; i++)
            {
                float share = (i + 1f) / path.Length;
                Vector3 next = (end.position - start.position) * share + (Quaternion.Slerp(Quaternion.identity, turned, share) * arm - arm);
                path[i] = next - whole;
                whole = next;
            }

            return path;
        }

        /// <summary>How fast a point on the platform is at the end of this tick.</summary>
        internal Vector3 GetVelocity(Vector3 point, float deltaTime)
        {
            // What only goes along with its mount turns about that.
            MovingPlatform whole = frame == null ? this : frame;

            if (!whole.Moves)
            {
                return Vector3.zero;
            }

            return (whole.end.position - whole.start.position + Vector3.Cross(whole.Turn * Mathf.Deg2Rad, point - whole.end.position)) / deltaTime;
        }

        /// <summary>How far it turns during this tick: the axis, as long as the angle in degrees. Only while it <see cref="Moves"/>.</summary>
        internal Vector3 Turn
        {
            get
            {
                Vector3 axis = new(turned.x, turned.y, turned.z);
                float length = axis.magnitude;
                return length > 0f ? axis * (angle * Mathf.Rad2Deg / length) : Vector3.zero;
            }
        }

        /// <summary>How far it turns around <paramref name="up"/> during this tick, in degrees.</summary>
        internal float GetTurnAround(Vector3 up)
        {
            return 2f * Mathf.Atan2(Vector3.Dot(new Vector3(turned.x, turned.y, turned.z), up), turned.w) * Mathf.Rad2Deg;
        }

        /// <summary>How far from its position there may be something solid, also on what is mounted on it. Before any of that moves.</summary>
        private float GetExtent()
        {
            float farthest = 0f;
            GetComponentsInChildren(Found);

            foreach (Collider solid in Found)
            {
                // A disabled one has its bounds at the origin.
                if (!solid.enabled)
                {
                    continue;
                }

                KinematicMotor.GetPhysicsPose(solid, out Vector3 position, out Quaternion rotation, out Vector3 scale);
                Vector3 center;
                float half;

                switch (solid)
                {
                    case BoxCollider box:
                        center = box.center;
                        half = 0.5f * Vector3.Scale(box.size, scale).magnitude;
                        break;
                    case SphereCollider sphere:
                        center = sphere.center;
                        half = sphere.radius * scale.magnitude;
                        break;
                    case CapsuleCollider capsule:
                        center = capsule.center;
                        half = Mathf.Max(capsule.radius, 0.5f * capsule.height) * scale.magnitude;
                        break;
                    case MeshCollider { sharedMesh: not null } mesh:
                        Bounds own = mesh.sharedMesh.bounds;
                        center = own.center;
                        half = Vector3.Scale(own.extents, scale).magnitude;
                        break;
                    default:
                        Bounds bounds = solid.bounds;
                        center = Quaternion.Inverse(rotation) * (bounds.center - position);
                        scale = Vector3.one;
                        half = bounds.extents.magnitude;
                        break;
                }

                farthest = Mathf.Max(farthest, (position + rotation * Vector3.Scale(center, scale) - start.position).magnitude + half);
            }

            return farthest;
        }

        /// <summary>Whether there may be anything of it so near to a point, at the end of its way.</summary>
        internal bool IsWithin(Vector3 point, float distance)
        {
            return (point - end.position).magnitude <= extent + distance;
        }

        /// <summary>Whether it goes straight without turning, so that everything on it goes the same way.</summary>
        internal bool GoesStraight => angle * extent < TurnTolerance;

        /// <summary>In how many pieces the way past a point has to be cut, so that it follows the arc.</summary>
        internal int GetPieceCount(Vector3 point)
        {
            return Paths[GetPathIndex(point)].Length;
        }

        /// <summary>
        /// Where a point is next to the platform after a <paramref name="share"/> of its way, as a place next to where it stands at
        /// the end.
        /// </summary>
        internal Vector3 ToEnd(Vector3 point, float share)
        {
            Vector3 position = Vector3.Lerp(start.position, end.position, share);
            return end.position + Quaternion.Slerp(Quaternion.identity, turned, 1f - share) * (point - position);
        }

        /// <summary>The same before it has started.</summary>
        internal Vector3 ToEnd(Vector3 point)
        {
            return end.position + turned * (point - start.position);
        }

        /// <summary>The other way round of <see cref="ToEnd(Vector3, float)"/>.</summary>
        internal Vector3 FromEnd(Vector3 place, float share)
        {
            Vector3 position = Vector3.Lerp(start.position, end.position, share);
            return position + Quaternion.Inverse(Quaternion.Slerp(Quaternion.identity, turned, 1f - share)) * (place - end.position);
        }

        private int GetPathIndex(Vector3 point)
        {
            float count = angle * Mathf.Sqrt((point - start.position).magnitude / (8f * ArcTolerance));
            return Mathf.Clamp(Mathf.CeilToInt(Mathf.Log(Mathf.Max(count, 1f), 2f)), 0, Paths.Length - 1);
        }

        internal static MovingPlatform GetMountOf(Transform of)
        {
            Transform parent = of.parent;
            return parent == null ? null : parent.GetComponentInParent<MovingPlatform>(true);
        }

        private void FindMount()
        {
            mount = GetMountOf(transform);
        }

        /// <summary>But for what a body makes of it.</summary>
        private static bool IsClose(Pose a, Pose b)
        {
            float tolerance = PositionTolerance * (1f + Mathf.Abs(b.position.x) + Mathf.Abs(b.position.y) + Mathf.Abs(b.position.z));
            Quaternion p = a.rotation;
            Quaternion q = b.rotation;
            float sign = Mathf.Sign(Quaternion.Dot(p, q));
            return Mathf.Abs(a.position.x - b.position.x) < tolerance && Mathf.Abs(a.position.y - b.position.y) < tolerance && Mathf.Abs(a.position.z - b.position.z) < tolerance
                && Mathf.Abs(p.x - sign * q.x) < RotationTolerance && Mathf.Abs(p.y - sign * q.y) < RotationTolerance
                && Mathf.Abs(p.z - sign * q.z) < RotationTolerance && Mathf.Abs(p.w - sign * q.w) < RotationTolerance;
        }

        /// <summary>An order that depends only on where they are and where they go.</summary>
        internal int CompareTo(MovingPlatform other)
        {
            Pose here = hasTickPose ? end : GetPose(out _);
            Pose there = other.hasTickPose ? other.end : other.GetPose(out _);
            int order = Compare(here, there);
            return order == 0 && hasTickPose && other.hasTickPose ? Compare(start, other.start) : order;
        }

        /// <summary>The same for two that both move in this tick by themselves.</summary>
        internal int CompareOnTheirWay(MovingPlatform other)
        {
            int order = CompareTo(other);
            order = order != 0 ? order : extent.CompareTo(other.extent);
            return order != 0 ? order : GetInstanceID().CompareTo(other.GetInstanceID());
        }

        private static int Compare(Pose a, Pose b)
        {
            int order = KinematicMotor.Compare(a.position, b.position);

            // Not by the numbers of the rotation: two of those mean the same.
            order = order != 0 ? order : KinematicMotor.Compare(a.rotation * Vector3.right, b.rotation * Vector3.right);
            return order != 0 ? order : KinematicMotor.Compare(a.rotation * Vector3.up, b.rotation * Vector3.up);
        }

        /// <summary>Not with operators: those call small turns equal.</summary>
        private static bool AreSame(Pose a, Pose b)
        {
            return a.position.Equals(b.position) && a.rotation.Equals(b.rotation);
        }

        private static Pose GetRelative(Pose below, Pose pose)
        {
            Quaternion inverse = Quaternion.Inverse(below.rotation);
            return new Pose(inverse * (pose.position - below.position), inverse * pose.rotation);
        }
    }
}
