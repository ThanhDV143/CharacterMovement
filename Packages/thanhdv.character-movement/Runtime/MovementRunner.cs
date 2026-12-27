using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Moves every <see cref="MovingPlatform"/> and every <see cref="CharacterMover"/> in one go, by itself once per FixedUpdate, or
    /// when the game says so.
    /// <para>To play ticks again: put the world back, platforms first and mounts before what is on them, then the characters, each
    /// with its RestoreState. Then for each tick give the same input as before and call <see cref="Step(PhysicsScene, float, bool)"/>.
    /// What <see cref="MovingPlatform.Source"/> follows does not go back, so use <see cref="MovingPlatform.MoveTo"/> instead.
    /// Objects that are enabled, disabled or get another parent lose their motion, so do that before restoring.</para>
    /// </summary>
    public static class MovementRunner
    {
        private static readonly List<MovingPlatform> Platforms = new();
        private static readonly List<CharacterMover> Movers = new();
        private static readonly List<PhysicsScene> Worlds = new();

        /// <summary>Those that take part in this tick. What scripts add or remove meanwhile counts from the next one on.</summary>
        private static readonly List<CharacterMover> Moving = new();
        private static readonly HashSet<Rigidbody> Bodies = new();
        private static readonly HashSet<int> Capsules = new();
        private static bool areBodiesOfAll;
        private static MoverRunner instance;
        private static int tick;

        /// <summary>
        /// True at first: everything moves once per FixedUpdate, late in it, so that what scripts say in theirs counts at once.
        /// While false nothing moves until <see cref="Step(float, bool)"/> is called.
        /// </summary>
        public static bool AutoSimulate { get; set; } = true;

        /// <summary>Characters move, or the rules between them are asked. Nothing may change them then.</summary>
        internal static bool IsBusy { get; set; }

        /// <summary>When entering play mode does not load the scripts again, what a game has set would stay.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            AutoSimulate = true;
            IsBusy = false;
        }

        /// <summary>One tick for everything, one physics scene after the other.</summary>
        /// <inheritdoc cref="Step(PhysicsScene, float, bool)"/>
        public static void Step(float deltaTime, bool isLast = true)
        {
            CheckStep(deltaTime);
            FindWorlds();

            for (int i = 0; i < Worlds.Count; i++)
            {
                StepWorld(Worlds[i], deltaTime, isLast);
            }
        }

        /// <summary>One tick for all that is in that physics scene.</summary>
        /// <param name="deltaTime">In seconds. For the same result, the same as when the tick was played first.</param>
        /// <param name="isLast">
        /// False when another tick follows before anything is drawn: all bodies stand at the end of it at once, but are not drawn there.
        /// The last one, when called from a FixedUpdate, is drawn sliding from its start to its end as usual. The physics step that
        /// follows moves the bodies then. Where Unity does not make that step, as in a physics scene of its own, the game has to, or
        /// passes false. Outside of a FixedUpdate all stands and is drawn at the end of the last one at once.
        /// </param>
        /// <exception cref="InvalidOperationException">Within another step, or within a <see cref="CharacterMover.ContactRule"/>.</exception>
        public static void Step(PhysicsScene scene, float deltaTime, bool isLast = true)
        {
            CheckStep(deltaTime);

            if (!scene.IsValid())
            {
                throw new ArgumentException("PhysicsScene is not valid.", nameof(scene));
            }

            FindWorlds();
            StepWorld(scene, deltaTime, isLast);
        }

        internal static void Add(MovingPlatform platform)
        {
            CreateInstance();
            Platforms.Add(platform);
        }

        internal static void Add(CharacterMover mover)
        {
            CreateInstance();
            Movers.Add(mover);
            areBodiesOfAll = false;
        }

        internal static void Remove(MovingPlatform platform)
        {
            Platforms.Remove(platform);
        }

        internal static void Remove(CharacterMover mover)
        {
            Movers.Remove(mover);
            areBodiesOfAll = false;
        }

        /// <summary>All that there are now, also those that take part from the next tick on only.</summary>
        internal static void GetMovers(List<CharacterMover> movers)
        {
            movers.Clear();
            movers.AddRange(Movers);
        }

        internal static bool IsMover(Rigidbody body)
        {
            return Bodies.Contains(body);
        }

        /// <summary>The same for the collider of that body, which takes no time to look up.</summary>
        internal static bool IsCapsuleOfMover(int id)
        {
            return Capsules.Contains(id);
        }

        /// <summary>From here on <see cref="IsMover"/> knows these and no others.</summary>
        internal static void FindBodies(List<CharacterMover> movers)
        {
            Bodies.Clear();
            Capsules.Clear();
            areBodiesOfAll = false;

            foreach (CharacterMover mover in movers)
            {
                Bodies.Add(mover.Body);
                Capsules.Add(mover.CapsuleId);
            }
        }

        /// <summary>The same for all that there are now.</summary>
        internal static void FindAllBodies()
        {
            if (!areBodiesOfAll)
            {
                FindBodies(Movers);
                areBodiesOfAll = true;
            }
        }

        internal static void ThrowIfBusy()
        {
            if (IsBusy)
            {
                throw new InvalidOperationException("Not while characters move, nor within a ContactRule.");
            }
        }

        private static void CheckStep(float deltaTime)
        {
            ThrowIfBusy();

            if (!(deltaTime > 0f) || float.IsInfinity(deltaTime))
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "Delta time must be positive and finite.");
            }
        }

        private static void CreateInstance()
        {
            if (instance == null)
            {
                GameObject go = new("CharacterMover.Runner") { hideFlags = HideFlags.HideInHierarchy };
                UnityEngine.Object.DontDestroyOnLoad(go);
                instance = go.AddComponent<MoverRunner>();
            }
        }

        private static void FindWorlds()
        {
            Worlds.Clear();

            foreach (CharacterMover mover in Movers)
            {
                AddWorld(mover.Motor.World);
            }

            foreach (MovingPlatform platform in Platforms)
            {
                AddWorld(platform.FindWorld());
            }
        }

        private static void AddWorld(PhysicsScene world)
        {
            for (int i = 0; i < Worlds.Count; i++)
            {
                if (Worlds[i] == world)
                {
                    return;
                }
            }

            Worlds.Add(world);
        }

        private static void StepWorld(PhysicsScene world, float deltaTime, bool isLast)
        {
            // Then a physics step follows, which needs a start and an end to interpolate.
            bool isGivenToPhysics = isLast && Time.inFixedTimeStep;
            IsBusy = true;

            try
            {
                tick++;
                MovingPlatform.BeginTick();
                Moving.Clear();

                foreach (CharacterMover mover in Movers)
                {
                    if (mover.Motor.World == world)
                    {
                        Moving.Add(mover);
                    }
                }

                if (Moving.Count == Movers.Count)
                {
                    FindAllBodies();
                }
                else
                {
                    FindBodies(Moving);
                }

                // While everything still stands where it has been seen last.
                CharacterTurns.Solve(Moving);

                foreach (MovingPlatform platform in Platforms)
                {
                    if (platform.World == world)
                    {
                        platform.Tick(tick);
                    }
                }

                Surroundings.Begin(Moving);

                foreach (CharacterMover mover in Moving)
                {
                    if (mover.IsThere)
                    {
                        mover.Tick(deltaTime);
                    }
                }

                Surroundings.End();

                CharacterContacts.Solve(Moving, deltaTime);

                // Before the characters, which may be below them in the hierarchy.
                foreach (MovingPlatform platform in Platforms)
                {
                    if (platform.World == world)
                    {
                        platform.CommitPose(isLast, isGivenToPhysics);
                    }
                }

                foreach (CharacterMover mover in Moving)
                {
                    if (mover.IsThere)
                    {
                        mover.EndTick(deltaTime);
                        mover.CommitPose(isLast, isGivenToPhysics);
                    }
                }
            }
            finally
            {
                Surroundings.End();
                CharacterContacts.Forget();
                MovingPlatform.EndTick();
                IsBusy = false;
            }
        }
    }
}
