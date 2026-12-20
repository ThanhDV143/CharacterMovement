using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Moves every platform and every character in one go. With a FixedUpdate of their own, other scripts or a physics step
    /// could run while some have moved and others have not. Late, so that what scripts say in their FixedUpdate counts at once.
    /// </summary>
    [DefaultExecutionOrder(500)]
    internal sealed class MoverRunner : MonoBehaviour
    {
        private static readonly List<MovingPlatform> Platforms = new();
        private static readonly List<CharacterMover> Movers = new();

        /// <summary>Those that take part in this tick. What scripts add or remove meanwhile counts from the next one on.</summary>
        private static readonly List<CharacterMover> Moving = new();
        private static readonly HashSet<Rigidbody> Bodies = new();
        private static MoverRunner instance;

        private int tick;

        public static void Add(MovingPlatform platform)
        {
            CreateInstance();
            Platforms.Add(platform);
        }

        public static void Add(CharacterMover mover)
        {
            CreateInstance();
            Movers.Add(mover);
        }

        public static void Remove(MovingPlatform platform)
        {
            Platforms.Remove(platform);
        }

        public static void Remove(CharacterMover mover)
        {
            Movers.Remove(mover);
        }

        /// <summary>All that there are now, also those that take part from the next tick on only.</summary>
        public static void GetMovers(List<CharacterMover> movers)
        {
            movers.Clear();
            movers.AddRange(Movers);
        }

        public static bool IsMover(Rigidbody body)
        {
            return Bodies.Contains(body);
        }

        /// <summary>From here on <see cref="IsMover"/> knows these and no others.</summary>
        public static void FindBodies(List<CharacterMover> movers)
        {
            Bodies.Clear();

            foreach (CharacterMover mover in movers)
            {
                Bodies.Add(mover.Body);
            }
        }

        private static void CreateInstance()
        {
            if (instance == null)
            {
                GameObject go = new("CharacterMover.Runner") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                instance = go.AddComponent<MoverRunner>();
            }
        }

        private void FixedUpdate()
        {
            tick++;
            MovingPlatform.BeginTick();
            Moving.Clear();
            Moving.AddRange(Movers);
            FindBodies(Moving);

            // While everything still stands where it has been seen last.
            CharacterTurns.Solve(Moving);

            foreach (MovingPlatform platform in Platforms)
            {
                platform.Tick(tick);
            }

            foreach (CharacterMover mover in Moving)
            {
                if (mover.IsThere)
                {
                    mover.Tick();
                }
            }

            CharacterContacts.Solve(Moving, Time.fixedDeltaTime);

            foreach (CharacterMover mover in Moving)
            {
                if (mover.IsThere)
                {
                    mover.EndTick();
                    mover.CommitPose();
                }
            }

            foreach (MovingPlatform platform in Platforms)
            {
                platform.CommitPose();
            }

            MovingPlatform.EndTick();
        }
    }
}
