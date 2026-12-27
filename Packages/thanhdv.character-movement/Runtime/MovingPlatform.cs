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
    /// <para>Disabled it goes nowhere by itself, but stays solid and stays on its mount.</para>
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
        private static readonly List<MovingPlatform> Teleported = new();
        private static readonly List<Collider> Solid = new();
        private static bool isAnyMoved;

        [Tooltip("Optional, else a script calls MoveTo. The platform follows this object, for example one without a mesh that an Animator moves in mode Animate Physics. "
            + "Put it below the mount if it shall move along with that.")]
        [SerializeField] private Transform source;

        private Rigidbody body;
        private MovingPlatform mount;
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
        private bool leavesRiders;

        /// <summary>The time of the physics step that shall make the last move.</summary>
        private float givenToPhysicsAt = -1f;

        /// <summary>It has moved and is not drawn there yet.</summary>
        private bool isDrawnElsewhere;

        /// <summary>The lowest platform that it moves as one with in this tick, or itself.</summary>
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
            MovementRunner.Add(this);
        }

        private void OnEnable()
        {
            // It may have been moved meanwhile, as objects from a pool are.
            hasTarget = false;
            isMountKnown = false;
            leavesRiders = true;
            isAnyMoved = true;
            isEndKnown = false;
            givenToPhysicsAt = -1f;
        }

        private void OnDestroy()
        {
            MovementRunner.Remove(this);
        }

        private void OnTransformParentChanged()
        {
            isMountKnown = false;
            isAnyMoved = true;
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

        /// <summary>Is there at once, without riders. The pose is relative like the one of <see cref="MoveTo"/>.</summary>
        public void Teleport(Vector3 position, Quaternion rotation)
        {
            CheckAwake();
            hasTarget = false;
            isMountKnown = false;
            FindMount();

            if (mount != null)
            {
                position = mount.body.position + mount.body.rotation * position;
                rotation = mount.body.rotation * rotation;
            }

            // Otherwise the bodies are still drawn sliding over from the old place until the next tick.
            GetComponentsInChildren(Teleported);

            foreach (MovingPlatform platform in Teleported)
            {
                platform.body.interpolation = RigidbodyInterpolation.None;
                platform.leavesRiders = true;
                platform.givenToPhysicsAt = -1f;
            }

            transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();

            foreach (MovingPlatform platform in Teleported)
            {
                // Unity 6 leaves a body where it is when its transform has moved by very little.
                platform.SetBody(new Pose(platform.transform.position, platform.transform.rotation));
                platform.body.interpolation = RigidbodyInterpolation.Interpolate;

                // However near that is to where it was.
                platform.isEndKnown = false;
            }
        }

        /// <summary>All that the next tick depends on, besides where it is told to go. Between two ticks.</summary>
        public PlatformState CaptureState()
        {
            CheckAwake();
            MovementRunner.ThrowIfBusy();
            Pose pose = GetPose(out _);
            bool hasMount = isMountKnown && mount != null;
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
            };
        }

        /// <summary>
        /// Goes on from there as if nothing had happened since. What is mounted on it does not come along, restore that after it. The
        /// collider is there at once. It is drawn there after the next tick: see <see cref="MovementRunner"/> for how to play several.
        /// Not while disabled: enabling it drops what it was told.
        /// </summary>
        /// <exception cref="ArgumentException">A value is not possible. Nothing has changed.</exception>
        public void RestoreState(in PlatformState state)
        {
            MovementRunner.ThrowIfBusy();
            CheckAwake();
            state.Check();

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
            SetBody(end);
            givenToPhysicsAt = -1f;
            isDrawnElsewhere = true;
        }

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
            Pose told = new(body.position, body.rotation);

            if (isEndKnown && IsClose(told, end))
            {
                isWaiting = false;
                return end;
            }

            // Where Unity does not make the physics steps itself, there may be none for long.
            bool isStepSure = Physics.simulationMode == SimulationMode.FixedUpdate && gameObject.scene.GetPhysicsScene() == Physics.defaultPhysicsScene;
            isWaiting = givenToPhysicsAt >= 0f && (!isStepSure || Time.fixedTime.Equals(givenToPhysicsAt)) && IsClose(told, start);
            return isWaiting ? end : told;
        }

        /// <summary>The platform that a collider belongs to, or null.</summary>
        internal static MovingPlatform Find(Collider collider)
        {
            Rigidbody body = collider == null ? null : collider.attachedRigidbody;
            return body != null && body.TryGetComponent(out MovingPlatform platform) ? platform : null;
        }

        /// <summary>The same for all colliders that move as one in this tick. Null for what has no rigidbody.</summary>
        internal static Component GetFrame(Collider collider)
        {
            MovingPlatform platform = Find(collider);
            return platform != null ? platform.frame : collider == null ? null : collider.attachedRigidbody;
        }

        /// <summary>Whoever enabled a platform or changed its parent may have moved the transform as well. Before the first one ticks.</summary>
        internal static void BeginTick()
        {
            if (isAnyMoved)
            {
                isAnyMoved = false;
                Physics.SyncTransforms();
            }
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

            if (!isMountKnown)
            {
                FindMount();
            }

            start = end = GetPose(out bool isWaiting);
            isEndKnown = true;
            frame = this;

            if (isWaiting)
            {
                SetBody(start);
            }

            if (mount != null)
            {
                mount.Tick(current);
                placeOnMount = isMountKnown ? placeOnMount : GetRelative(mount.start, start);
            }

            isMountKnown = true;

            if (!gameObject.activeInHierarchy)
            {
                return;
            }

            // Where it goes, seen from the mount if there is one.
            Pose place = mount != null ? placeOnMount : start;

            if (enabled && source != null)
            {
                place = new Pose(source.position, source.rotation);

                if (mount != null)
                {
                    place = GetRelative(source.IsChildOf(mount.transform) ? mount.start : mount.end, place);
                }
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
                    end = new Pose(mount.end.position + mount.end.rotation * place.position, mount.end.rotation * place.rotation);
                }
            }

            if (Moves)
            {
                extent = frame == this ? GetExtent() : 0f;
                SetBody(end);
                turned = end.rotation * Quaternion.Inverse(start.rotation);

                if (turned.w < 0f)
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

        /// <param name="isGivenToPhysics">The physics step makes the same move. It needs a start and an end to interpolate.</param>
        internal void CommitPose(bool isLast, bool isGivenToPhysics)
        {
            leavesRiders = false;

            if (isGivenToPhysics)
            {
                isDrawnElsewhere = false;

                if (Moves)
                {
                    SetBody(start);
                    body.MovePosition(end.position);
                    body.MoveRotation(end.rotation);
                    givenToPhysicsAt = Time.fixedTime;
                }

                return;
            }

            // The body is there already. Drawing the mount takes this one along, also when it has not moved.
            isDrawnElsewhere |= Moves || (mount != null && mount.Moves);

            if (isLast)
            {
                Draw();
            }
        }

        /// <summary>Otherwise it is still drawn sliding over from the old place until the next tick.</summary>
        private void Draw()
        {
            if (!isDrawnElsewhere)
            {
                return;
            }

            isDrawnElsewhere = false;

            if (mount != null)
            {
                mount.Draw();
            }

            body.interpolation = RigidbodyInterpolation.None;
            transform.SetPositionAndRotation(end.position, end.rotation);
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
            GetComponentsInChildren(Solid);

            foreach (Collider solid in Solid)
            {
                // A disabled one has its bounds at the origin.
                if (!solid.enabled)
                {
                    continue;
                }

                Bounds bounds = solid.bounds;
                farthest = Mathf.Max(farthest, (bounds.center - start.position).magnitude + bounds.extents.magnitude);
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

        private void FindMount()
        {
            mount = transform.parent == null ? null : transform.parent.GetComponentInParent<MovingPlatform>(true);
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
