using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// What is around those that stand close together, looked up once for all of them. Only for as long as each goes its way through
    /// the world: nothing in it changes meanwhile.
    /// </summary>
    internal static class Surroundings
    {
        /// <summary>Who is no farther than this from the one that an area is made for along any axis is in it too.</summary>
        private const float Size = 8f;

        /// <summary>For those that need a little more than the one that it is made for.</summary>
        private const float Spare = 0.2f;

        /// <summary>For fewer, or for more square meters each, it takes less time when each one looks around by itself.</summary>
        private const int MinMovers = 4;
        private const float MaxSpace = 15f;
        private const int MaxAreas = 16;

        private static readonly Area[] Areas = new Area[MaxAreas];
        private static Collider[] found = new Collider[128];
        private static List<CharacterMover> movers;
        private static int areaCount;

        internal sealed class Area
        {
            public int Mask;
            public Bounds Bounds;
            public Collider[] Colliders = new Collider[64];
            public Bounds[] BoundsOfColliders = new Bounds[64];
            public int Count;

            /// <summary>False where there are too few for it.</summary>
            public bool IsShared;
        }

        public static void Begin(List<CharacterMover> all)
        {
            movers = all;
            areaCount = 0;
        }

        public static void End()
        {
            movers = null;

            // Keeps nothing of a scene that may be unloaded.
            for (int i = 0; i < areaCount; i++)
            {
                Array.Clear(Areas[i].Colliders, 0, Areas[i].Count);
            }

            areaCount = 0;
        }

        /// <summary>All that is within these bounds, and more than that. No characters. Null when it is better to look there alone.</summary>
        public static Area Find(PhysicsScene world, int mask, in Bounds bounds)
        {
            if (movers == null)
            {
                return null;
            }

            for (int i = 0; i < areaCount; i++)
            {
                Area known = Areas[i];

                if (known.Mask == mask && known.Bounds.Contains(bounds.min) && known.Bounds.Contains(bounds.max))
                {
                    return known.IsShared ? known : null;
                }
            }

            if (areaCount == MaxAreas)
            {
                return null;
            }

            Area area = Areas[areaCount++] ??= new Area();
            area.Mask = mask;
            area.Count = 0;
            area.IsShared = TryFit(bounds, out area.Bounds);

            if (!area.IsShared)
            {
                return null;
            }

            Fill(area, world);
            return area;
        }

        /// <summary>Just around all that are close by.</summary>
        private static bool TryFit(in Bounds bounds, out Bounds fitted)
        {
            Bounds close = new(bounds.center, 2f * Size * Vector3.one);
            fitted = bounds;
            int inside = 0;

            foreach (CharacterMover mover in movers)
            {
                Vector3 place = mover.Motor.Position;

                if (close.Contains(place))
                {
                    fitted.Encapsulate(new Bounds(place, bounds.size));
                    inside++;
                }
            }

            fitted.Expand(2f * Spare);
            Vector3 size = fitted.size;
            float space = size.x * size.y * size.z / Mathf.Min(size.x, Mathf.Min(size.y, size.z));
            return inside >= MinMovers && space < MaxSpace * inside;
        }

        private static void Fill(Area area, PhysicsScene world)
        {
            int count = world.OverlapBox(area.Bounds.center, area.Bounds.extents, found, Quaternion.identity, area.Mask, QueryTriggerInteraction.Ignore);

            // A full buffer may have dropped one.
            while (count == found.Length)
            {
                found = new Collider[2 * found.Length];
                count = world.OverlapBox(area.Bounds.center, area.Bounds.extents, found, Quaternion.identity, area.Mask, QueryTriggerInteraction.Ignore);
            }

            for (int i = 0; i < count; i++)
            {
                Collider other = found[i];

                if (MovementRunner.IsCapsuleOfMover(other.GetInstanceID()))
                {
                    continue;
                }

                if (area.Count == area.Colliders.Length)
                {
                    Array.Resize(ref area.Colliders, 2 * area.Count);
                    Array.Resize(ref area.BoundsOfColliders, 2 * area.Count);
                }

                area.Colliders[area.Count] = other;
                area.BoundsOfColliders[area.Count++] = other.bounds;
            }

            Array.Clear(found, 0, count);
        }
    }
}
