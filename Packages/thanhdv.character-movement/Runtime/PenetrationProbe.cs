using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// The capsule that Physics.ComputePenetration needs. One for all motors in the same physics scene: from Unity 6 on two colliders in
    /// different ones never overlap. It goes with the scene that it is in.
    /// </summary>
    internal static class PenetrationProbe
    {
        private static readonly List<Entry> Entries = new();

        // Nearly always the one that is asked for.
        private static PhysicsScene lastWorld;
        private static CapsuleCollider lastCapsule;

        private readonly struct Entry
        {
            public readonly PhysicsScene World;
            public readonly CapsuleCollider Capsule;

            public Entry(PhysicsScene world, CapsuleCollider capsule)
            {
                World = world;
                Capsule = capsule;
            }
        }

        /// <summary>Disabled, so that no query sees it.</summary>
        /// <param name="other">Anything in that physics scene.</param>
        public static CapsuleCollider Get(PhysicsScene world, Component other)
        {
            return lastWorld == world && lastCapsule != null ? lastCapsule : FindOrCreate(world, other);
        }

        private static CapsuleCollider FindOrCreate(PhysicsScene world, Component other)
        {
            // Those of scenes that are gone, also of the last time in play mode. Another scene may get the same handle.
            Entries.RemoveAll(entry => entry.Capsule == null);
            int index = Entries.FindIndex(entry => entry.World == world);

            if (index < 0)
            {
                index = Entries.Count;
                Entries.Add(new Entry(world, Create(world, other.gameObject.scene)));
            }

            lastWorld = world;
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
