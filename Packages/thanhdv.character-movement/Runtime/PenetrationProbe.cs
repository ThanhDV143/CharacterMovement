using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// The capsule that Physics.ComputePenetration needs. One for all motors in the same physics scene: from Unity 6 on two colliders in
    /// different ones never overlap. It goes with the scene that it is in. Beside it a box, a sphere and a capsule that stand in for
    /// colliders whose center Unity would work out from a transform that is somewhere else.
    /// </summary>
    internal static class PenetrationProbe
    {
        private static readonly List<Entry> Entries = new();

        // Nearly always the one that is asked for.
        private static PhysicsScene lastWorld;
        private static CapsuleCollider lastCapsule;
        private static Entry last;

        private readonly struct Entry
        {
            public readonly PhysicsScene World;
            public readonly CapsuleCollider Capsule;
            public readonly BoxCollider Box;
            public readonly SphereCollider Sphere;
            public readonly CapsuleCollider OtherCapsule;

            public Entry(PhysicsScene world, CapsuleCollider capsule)
            {
                World = world;
                Capsule = capsule;
                Box = Add<BoxCollider>(capsule);
                Sphere = Add<SphereCollider>(capsule);
                OtherCapsule = Add<CapsuleCollider>(capsule);
            }
        }

        /// <summary>Has it ready, so that it is not created in the middle of a tick. Nothing can be put into a scene that is still loading.</summary>
        public static void Prepare(PhysicsScene world, Component other)
        {
            if (world == Physics.defaultPhysicsScene || other.gameObject.scene.isLoaded)
            {
                Get(world, other);
            }
        }

        /// <summary>Disabled, so that no query sees it.</summary>
        /// <param name="other">Anything in that physics scene.</param>
        public static CapsuleCollider Get(PhysicsScene world, Component other)
        {
            return lastWorld == world && lastCapsule != null ? lastCapsule : FindOrCreate(world, other);
        }

        /// <summary>
        /// A collider of the same shape, for a question about it at that pose. It is the collider itself unless that has its center
        /// somewhere else and is on a body: Unity works the center out from the transform, and how that is turned while it is drawn
        /// between two ticks shows in the last digits. To be put away right after the question.
        /// </summary>
        public static Collider GetSame(PhysicsScene world, Collider other, out Vector3 position, out Quaternion rotation)
        {
            bool isPlain = KinematicMotor.GetPhysicsPose(other, out position, out rotation, out Vector3 scale);

            if (!isPlain)
            {
                return other;
            }

            switch (other)
            {
                case BoxCollider box when !box.center.Equals(Vector3.zero):
                {
                    Get(world, other);
                    BoxCollider same = last.Box;
                    same.size = Vector3.Scale(box.size, scale);
                    position += rotation * Vector3.Scale(box.center, scale);
                    same.enabled = true;
                    return same;
                }
                case SphereCollider sphere when !sphere.center.Equals(Vector3.zero):
                {
                    Get(world, other);
                    SphereCollider same = last.Sphere;
                    same.radius = sphere.radius * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));
                    position += rotation * Vector3.Scale(sphere.center, scale);
                    same.enabled = true;
                    return same;
                }
                case CapsuleCollider capsule when !capsule.center.Equals(Vector3.zero):
                {
                    Get(world, other);
                    CapsuleCollider same = last.OtherCapsule;
                    int along = capsule.direction;
                    same.direction = along;
                    same.radius = capsule.radius * Mathf.Max(scale[(along + 1) % 3], scale[(along + 2) % 3]);
                    same.height = capsule.height * scale[along];
                    position += rotation * Vector3.Scale(capsule.center, scale);
                    same.enabled = true;
                    return same;
                }
                default:
                    return other;
            }
        }

        public static void PutAway(Collider other, Collider same)
        {
            if (!ReferenceEquals(other, same))
            {
                same.enabled = false;
            }
        }

        private static T Add<T>(Component to) where T : Collider
        {
            T collider = to.gameObject.AddComponent<T>();
            collider.enabled = false;
            return collider;
        }

        private static CapsuleCollider FindOrCreate(PhysicsScene world, Component other)
        {
            // Those of scenes that are gone, also of the last time in play mode. Another scene may get the same handle.
            int index = -1;

            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (Entries[i].Capsule == null)
                {
                    Entries.RemoveAt(i);
                    index--;
                }
                else if (Entries[i].World == world)
                {
                    index = i;
                }
            }

            if (index < 0)
            {
                index = Entries.Count;
                Entries.Add(new Entry(world, Create(world, other.gameObject.scene)));
            }

            lastWorld = world;
            last = Entries[index];
            return lastCapsule = Entries[index].Capsule;
        }

        private static CapsuleCollider Create(PhysicsScene world, Scene scene)
        {
            // Not HideAndDontSave: that would outlive play mode and leak one probe per domain reload.
            GameObject go = new("CharacterMover.PenetrationProbe") { hideFlags = HideFlags.HideInHierarchy };

            if (world == Physics.defaultPhysicsScene)
            {
                Object.DontDestroyOnLoad(go);
            }
            else
            {
                SceneManager.MoveGameObjectToScene(go, scene);
            }

            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.enabled = false;
            return capsule;
        }
    }
}
