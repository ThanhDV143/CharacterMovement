using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Runs the simulation on a GameObject, once per fixed tick. The rigidbody interpolates between ticks, so put
    /// visuals and facing on a child object: writing to this transform breaks the interpolation.
    /// <para>Usable from Awake on, so not on an inactive prefab instance. Takes over the rigidbody and does not restore it.</para>
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public sealed class CharacterMover : MonoBehaviour
    {
        private const float MinShift = 1e-5f;
        private const float MaxMissedShift = 2e-4f;
        private const float TimeTolerance = 1e-4f;

        /// <summary>Cosine. Who steers farther away from where it wanted to go may turn back.</summary>
        private const float SameInput = 0.9f;

        [SerializeField] private KinematicMotorSettings motorSettings = new();
        [SerializeField] private LocomotionSettings locomotionSettings = new();
        [SerializeField] private Vector3 gravity = new(0f, -20f, 0f);

        private Rigidbody body;
        private CapsuleCollider capsule;
        private Vector3 centerOffset;
        private KinematicMotor motor;
        private MovementSimulation simulation;
        private float jumpTimeLeft;
        private float airTime;
        private Collider contactSupport;
        private Vector3 contactNormal;
        private Vector3 lastStep;
        private Vector3 progress;
        private Vector3 inputOfLastStep;

        /// <summary>World-space move direction. Kept until changed.</summary>
        public Vector3 MoveInput { get; set; }

        /// <inheritdoc cref="MovementInput.Speed"/>
        [field: SerializeField] public float MoveSpeed { get; set; } = 4f;

        /// <summary>
        /// In seconds. A call of <see cref="Jump"/> that comes earlier than the ground by no more than this, or later than its end,
        /// still works. Zero switches that off.
        /// </summary>
        [field: SerializeField, Min(0f)] public float JumpTolerance { get; set; } = 0.1f;

        public Vector3 Velocity => simulation.SelfVelocity;
        public bool IsGrounded => simulation.IsGrounded;
        public VelocityPhase ActivePhase => simulation.ActivePhase;
        public MovementResult LastResult { get; private set; }

        /// <summary>
        /// Velocity of the platform that the character stood on when the last tick began, where it stood. Not part of
        /// <see cref="Velocity"/>: to keep it in a jump, add it as an impulse after the tick in which <see cref="MovementResult.Jumped"/> is set.
        /// Zero once it has left the platform, so also in a jump that comes late, see <see cref="JumpTolerance"/>.
        /// </summary>
        public Vector3 PlatformVelocity { get; private set; }

        /// <summary>How fast that platform turned around up, in degrees per second. For visuals that shall turn along.</summary>
        public float PlatformTurnSpeed { get; private set; }

        /// <summary>
        /// What this character does to another one in its way. Asked once per tick for everyone it meets, and the other one is
        /// asked as well: they pass each other as soon as one of them says so, and one that blocks can still be pushed. Without an
        /// answer it blocks. It passes whoever is not in its collision mask, where
        /// <see cref="Physics.IgnoreCollision(Collider, Collider)"/> is set for the two capsules, and where one of these is disabled
        /// or a trigger.
        /// <para>Only to answer, not to deal damage or the like: in the end others may keep the two from touching. One that is
        /// teleported or disabled here is out of the way at once.</para>
        /// </summary>
        public Func<CharacterMover, CharacterContact> ContactRule { get; set; }

        internal Rigidbody Body => body;
        internal KinematicMotor Motor => motor;
        internal CharacterContacts.Body Contact { get; } = new();

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            capsule = GetComponent<CapsuleCollider>();

            if (capsule.direction != 1)
            {
                Debug.LogError("CharacterMover needs a capsule along the Y axis.", this);
            }

            Vector3 scale = transform.lossyScale;
            float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float height = Mathf.Max(capsule.height * Mathf.Abs(scale.y), 2f * radius);
            centerOffset = transform.TransformVector(capsule.center);

            motor = new KinematicMotor(gameObject.scene.GetPhysicsScene(), radius, height, transform.position + centerOffset, motorSettings)
            {
                OwnCollider = capsule,
                LeavesMoversAside = true,
            };
            simulation = new MovementSimulation(motor, gravity, locomotionSettings);
        }

        /// <summary>While disabled, the object may have been moved and pushes keep arriving. Start clean.</summary>
        private void OnEnable()
        {
            Teleport(transform.position);
            MoverRunner.Add(this);
        }

        private void OnDisable()
        {
            MoverRunner.Remove(this);
            Contact.IsGone = true;
        }

        /// <summary>Moves as if there were no other characters.</summary>
        internal void Tick()
        {
            airTime = simulation.IsGrounded ? 0f : airTime + Time.fixedDeltaTime;
            MovementInput input = new()
            {
                Move = MoveInput,
                Speed = MoveSpeed,
                Jump = jumpTimeLeft > 0f,
                JumpsLate = JumpTolerance > 0f && airTime < JumpTolerance + TimeTolerance,
            };

            MovingPlatform platform = MovingPlatform.Find(simulation.Support);
            Vector3[] carry = null;
            Vector3 carried = Vector3.zero;
            float turn = 0f;

            if (platform != null)
            {
                carry = platform.GetCarry(motor.LowerCenter, motor.Up, out carried, out turn);
            }

            PlatformVelocity = carried / Time.fixedDeltaTime;
            PlatformTurnSpeed = turn / Time.fixedDeltaTime;
            Vector3 start = simulation.Position;
            LastResult = simulation.Simulate(Time.fixedDeltaTime, input, carry, turn);
            jumpTimeLeft = LastResult.Jumped ? 0f : jumpTimeLeft - Time.fixedDeltaTime;
            airTime = LastResult.Jumped ? float.PositiveInfinity : airTime;
            Contact.Begin(start, simulation.Position, simulation.SelfVelocity * Time.fixedDeltaTime, motor.Up, carry == null && !motor.HasMetPlatform);
            contactSupport = LastResult.Support;
            contactNormal = LastResult.SupportNormal;
        }

        internal bool IsInSameWorld(CharacterMover other)
        {
            return motor.IsInSameWorld(other.motor);
        }

        private bool IsSolid => capsule.enabled && !capsule.isTrigger;

        internal bool CanMeet(CharacterMover other)
        {
            return !Contact.IsGone && !other.Contact.IsGone && IsSolid && other.IsSolid && motor.Sees(other.gameObject.layer)
                && !Physics.GetIgnoreCollision(capsule, other.capsule);
        }

        internal CharacterContact GetContactRule(CharacterMover other)
        {
            if (!CanMeet(other))
            {
                return CharacterContact.Pass;
            }

            return ContactRule == null ? CharacterContact.Block : ContactRule(other);
        }

        /// <summary>Goes where the others leave room for it, as far as the world lets it.</summary>
        internal void FollowContact()
        {
            Vector3 left = Contact.Way - Contact.WayInWorld;

            if (Contact.IsGone || left.magnitude < MinShift)
            {
                return;
            }

            contactSupport = motor.Shift(left, simulation.SelfVelocity, out contactNormal);
            Vector3 missing = Vector3.ProjectOnPlane(Contact.Start + Contact.Way - motor.Position, motor.Up);
            Contact.Way = Contact.WayInWorld = motor.Position - Contact.Start;

            if (missing.magnitude > MaxMissedShift)
            {
                Contact.AddWall(-missing.normalized);
            }
        }

        /// <summary>False when it is there already, or when it cannot stay there.</summary>
        internal bool TryGoBack()
        {
            if (!Contact.CanStay || Contact.Way == Vector3.zero)
            {
                return false;
            }

            GoBack();
            Contact.SelfMove = Vector3.zero;
            return true;
        }

        /// <summary>To where it was when the tick began. It keeps its velocity.</summary>
        internal void GoBack()
        {
            motor.Position = Contact.Start;
            contactSupport = motor.FindSupportHere(out contactNormal);
            Contact.Way = Contact.WayInWorld = Vector3.zero;
            Contact.Moves++;
        }

        /// <summary>Others have left it less than so much of its way, and it would turn back though it still wants to go the same way.</summary>
        internal bool CanRest(float limit)
        {
            return !Contact.IsGone && Contact.CanStay && Contact.Moves > 0 && contactSupport != null && (Contact.Way.magnitude < limit || (progress.magnitude < limit && !Contact.GetsAhead))
                && Contact.DoesWalk && (Contact.IsShoved || IsTurningBack());
        }

        private bool IsTurningBack()
        {
            return Vector3.Dot(Contact.Way, lastStep) < 0f && Vector3.Dot(MoveInput.normalized, inputOfLastStep.normalized) > SameInput;
        }

        /// <summary>How far it would have got per tick lately, also while it rested.</summary>
        internal void RememberProgress(float share)
        {
            progress = Vector3.Lerp(progress, Contact.Way, share);
        }

        internal void RememberStep()
        {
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
            simulation.EndContact(Contact.SelfMove / deltaTime, contactSupport, contactNormal, ref result);
            LastResult = result;
        }

        internal void CommitPose()
        {
            body.MovePosition(simulation.Position - centerOffset);
        }

        /// <summary>Jumps in the next tick if grounded then. See <see cref="JumpTolerance"/>.</summary>
        public void Jump()
        {
            jumpTimeLeft = JumpTolerance + TimeTolerance;
        }

        /// <inheritdoc cref="MovementSimulation.AddAcceleration"/>
        public void AddAcceleration(Vector3 acceleration)
        {
            simulation.AddAcceleration(acceleration);
        }

        /// <inheritdoc cref="MovementSimulation.AddImpulse"/>
        public void AddImpulse(Vector3 velocityChange)
        {
            simulation.AddImpulse(velocityChange);
        }

        /// <inheritdoc cref="MovementSimulation.BeginPhase"/>
        public void BeginPhase(VelocityPhase phase)
        {
            simulation.BeginPhase(phase);
        }

        /// <summary>Moves the object's pivot without collision or interpolation and drops all motion.</summary>
        public void Teleport(Vector3 position)
        {
            simulation.Teleport(position + centerOffset);
            Contact.IsGone = true;
            lastStep = progress = Vector3.zero;
            jumpTimeLeft = 0f;
            airTime = float.PositiveInfinity;
            LastResult = default;
            PlatformVelocity = Vector3.zero;
            PlatformTurnSpeed = 0f;

            // Otherwise the body is still drawn sliding over from the old place until the next tick.
            body.interpolation = RigidbodyInterpolation.None;
            transform.position = position;
            body.position = position;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }
    }
}
