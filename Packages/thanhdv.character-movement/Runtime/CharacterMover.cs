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
        [SerializeField] private KinematicMotorSettings motorSettings = new();
        [SerializeField] private LocomotionSettings locomotionSettings = new();
        [SerializeField] private Vector3 gravity = new(0f, -20f, 0f);

        private Rigidbody body;
        private Vector3 centerOffset;
        private Vector3 tickStart;
        private MovementSimulation simulation;
        private bool jumpRequested;

        /// <summary>World-space move direction. Kept until changed.</summary>
        public Vector3 MoveInput { get; set; }
        public bool SprintInput { get; set; }

        public Vector3 Velocity => simulation.SelfVelocity;
        public bool IsGrounded => simulation.IsGrounded;
        public VelocityPhase ActivePhase => simulation.ActivePhase;
        public MovementResult LastResult { get; private set; }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            CapsuleCollider capsule = GetComponent<CapsuleCollider>();

            if (capsule.direction != 1)
            {
                Debug.LogError("CharacterMover needs a capsule along the Y axis.", this);
            }

            Vector3 scale = transform.lossyScale;
            float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float height = Mathf.Max(capsule.height * Mathf.Abs(scale.y), 2f * radius);
            centerOffset = transform.TransformVector(capsule.center);

            KinematicMotor motor = new(gameObject.scene.GetPhysicsScene(), radius, height, transform.position + centerOffset, motorSettings)
            {
                OwnCollider = capsule,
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
        }

        /// <summary>Moves, and shows the result to queries at once, so that the next character does not walk into it.</summary>
        internal void Tick()
        {
            MovementInput input = new() { Move = MoveInput, Sprint = SprintInput, Jump = jumpRequested };
            jumpRequested = false;

            LastResult = simulation.Simulate(Time.fixedDeltaTime, input);

            tickStart = body.position;
            body.position = simulation.Position - centerOffset;
        }

        /// <summary>Hands the same move to the physics step, which needs a start and an end to interpolate.</summary>
        internal void CommitPose()
        {
            body.position = tickStart;
            body.MovePosition(simulation.Position - centerOffset);
        }

        /// <summary>Jumps in the next tick if grounded then.</summary>
        public void Jump()
        {
            jumpRequested = true;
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
            jumpRequested = false;
            LastResult = default;

            // Otherwise the body is still drawn sliding over from the old place until the next tick.
            body.interpolation = RigidbodyInterpolation.None;
            transform.position = position;
            body.position = position;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }
    }
}
