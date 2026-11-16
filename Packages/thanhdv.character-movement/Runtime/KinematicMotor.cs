using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    public sealed class KinematicMotor
    {
        private readonly PhysicsScene physicsScene;

        public float Radius { get; }
        public float Height { get; }
        public Vector3 Position { get; private set; }

        public KinematicMotor(PhysicsScene physicsScene, float radius, float height, Vector3 position)
        {
            if (!physicsScene.IsValid())
            {
                throw new ArgumentException("PhysicsScene is not valid.", nameof(physicsScene));
            }

            if (radius <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(radius), "Radius must be positive.");
            }

            if (height < 2f * radius)
            {
                throw new ArgumentOutOfRangeException(nameof(height), "Height must be at least 2*radius.");
            }

            this.physicsScene = physicsScene;
            Radius = radius;
            Height = height;
            Position = position;
        }

        public MovementResult Move(in MovementRequest request, float deltaTime)
        {
            if (deltaTime <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be positive.");
            }

            Vector3 displacement = request.SelfVelocity * deltaTime;
            Position += displacement;

            return new MovementResult(displacement, request.SelfVelocity, false);
        }
    }
}
