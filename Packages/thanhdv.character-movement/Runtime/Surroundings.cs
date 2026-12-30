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

        /// <summary>A face that is so nearly upright is no bank. The physics may round where the steepest slope begins.</summary>
        private const float LeanTolerance = 5e-3f;

        /// <summary>How far a face may be from where it is thought to be.</summary>
        private const float FaceTolerance = 2e-3f;

        /// <summary>From so little behind a face it may still be seen, and from more the farther away: its direction may be off as well.</summary>
        private const float SeenTolerance = 0.02f;

        private static readonly Area[] Areas = CreateAreas();

        /// <summary>Where there is more, each one looks around by itself, so that nothing has to grow.</summary>
        private static readonly Collider[] Found = new Collider[2048];

        // Of all areas, one after the other.
        private const int MaxColliders = 4096;
        private static readonly Collider[] Colliders = new Collider[MaxColliders];
        private static readonly Bounds[] BoundsOfColliders = new Bounds[MaxColliders];
        private static readonly Leaning[] AllLeaning = new Leaning[MaxColliders];
        private static int colliderCount;
        private static List<CharacterMover> movers;
        private static int areaCount;

        /// <summary>Another number for every tick. What is known of the world in one does not hold in the next.</summary>
        public static int Age { get; private set; }

        internal sealed class Area
        {
            public int Mask;
            public Bounds Bounds;
            public int First;
            public int Count;

            // Those that may have a face that leans, for one direction up.
            private int leaningCount;
            private Vector3 leaningUp;

            /// <summary>False where there are too few characters for it, or too much else.</summary>
            public bool IsShared;

            public Collider GetCollider(int index)
            {
                return Colliders[First + index];
            }

            public ref readonly Bounds GetBounds(int index)
            {
                return ref BoundsOfColliders[First + index];
            }

            public void Clear()
            {
                First = colliderCount;
                Count = 0;
                Bounds = default;
                leaningUp = Vector3.zero;
            }

            public bool Contains(in Bounds bounds)
            {
                Vector3 min = Bounds.min;
                Vector3 max = Bounds.max;
                Vector3 low = bounds.min;
                Vector3 high = bounds.max;
                return low.x >= min.x && low.y >= min.y && low.z >= min.z && high.x <= max.x && high.y <= max.y && high.z <= max.z;
            }

            /// <summary>Whether any face within these bounds may lean, neither level nor upright.</summary>
            /// <param name="from">Only faces that are turned towards this place count.</param>
            public bool MayLean(in Bounds bounds, Vector3 from, Vector3 up, float mostUpward)
            {
                if (!leaningUp.Equals(up))
                {
                    FindLeaning(up);
                }

                for (int i = 0; i < leaningCount; i++)
                {
                    ref Leaning other = ref AllLeaning[First + i];

                    if (bounds.Intersects(GetBounds(other.Index)) && (other.Box is null || other.HasLeaningFace(GetBounds(other.Index), from, up, mostUpward)))
                    {
                        return true;
                    }
                }

                return false;
            }

            private void FindLeaning(Vector3 up)
            {
                leaningUp = up;
                leaningCount = 0;

                for (int i = 0; i < Count; i++)
                {
                    BoxCollider box = GetCollider(i) as BoxCollider;

                    if (box is not null ? IsUpright(box, GetBounds(i), up) : IsLevel(i, up))
                    {
                        continue;
                    }

                    AllLeaning[First + leaningCount++] = new Leaning { Index = i, Box = box };
                }
            }

            /// <summary>When the face that a ray from above meets is level, all others are level or upright.</summary>
            private static bool IsUpright(BoxCollider box, in Bounds bounds, Vector3 up)
            {
                Vector3 extents = bounds.extents;
                float above = Mathf.Abs(up.x) * extents.x + Mathf.Abs(up.y) * extents.y + Mathf.Abs(up.z) * extents.z + 1f;
                return box.Raycast(new Ray(bounds.center + above * up, -up), out RaycastHit hit, above) && Vector3.Cross(hit.normal, up).magnitude < LeanTolerance;
            }

            /// <summary>A floor made of a mesh without any height.</summary>
            private bool IsLevel(int index, Vector3 up)
            {
                return up.Equals(Vector3.up) && GetCollider(index) is MeshCollider && GetBounds(index).size.y <= 0f;
            }
        }

        /// <summary>
        /// Something that may have a face that leans. Of a box all six are known, but only from its transform. The physics may still have
        /// it as it was, or somewhat else below parents that are scaled, so that is only used where rays meet the same.
        /// </summary>
        private struct Leaning
        {
            public int Index;

            /// <summary>Null when it is something else.</summary>
            public BoxCollider Box;
            private Quaternion rotation;
            private Vector3 center;
            private Vector3 half;
            private bool isOnBody;
            private bool isChecked;
            private bool isSame;

            /// <summary>One that leads up, but less than that, and that is seen from there.</summary>
            public bool HasLeaningFace(in Bounds bounds, Vector3 from, Vector3 up, float mostUpward)
            {
                if (!isChecked)
                {
                    isChecked = true;
                    FindPlace();

                    // Where two of its axes lead, how large it is along these, and its bounds: there is only one such box.
                    isSame = HasSameBounds(bounds) && HasSameFace(Vector3.right, half.x) && HasSameFace(Vector3.up, half.y);
                }

                if (!isSame)
                {
                    return true;
                }

                Vector3 way = from - center;
                float behind = SeenTolerance + LeanTolerance * way.magnitude;

                for (int axis = 0; axis < 3; axis++)
                {
                    Vector3 normal = Vector3.zero;
                    normal[axis] = 1f;
                    normal = rotation * normal;
                    float upward = Vector3.Dot(normal, up);
                    float ahead = upward < 0f ? -Vector3.Dot(way, normal) : Vector3.Dot(way, normal);

                    // Where one on a body is in the course of the tick, only that knows.
                    if (Mathf.Abs(upward) > LeanTolerance && Mathf.Abs(upward) < mostUpward + LeanTolerance && (isOnBody || ahead > half[axis] - behind))
                    {
                        return true;
                    }
                }

                return false;
            }

            private void FindPlace()
            {
                isOnBody = Box.attachedRigidbody != null;
                KinematicMotor.GetPhysicsPose(Box, out Vector3 position, out rotation, out Vector3 scale);
                center = position + rotation * Vector3.Scale(Box.center, scale);
                Vector3 size = Vector3.Scale(Box.size, scale);
                half = 0.5f * new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            }

            /// <summary>
            /// A ray meets what the physics has. The nearest point would not do, that goes by the transform. The larger the box, the less its
            /// direction may be off, so that also its far end is where it is thought to be. However small it is, what two axes are off
            /// together may not make a face that leans look like one that does not.
            /// </summary>
            private readonly bool HasSameFace(Vector3 axis, float distance)
            {
                Vector3 normal = rotation * axis;

                if (!Box.Raycast(new Ray(center + (distance + 1f) * normal, -normal), out RaycastHit hit, 2f))
                {
                    return false;
                }

                float off = (hit.normal - normal).magnitude;
                return Mathf.Abs(hit.distance - 1f) < FaceTolerance && off * half.magnitude < FaceTolerance && off < 0.5f * LeanTolerance;
            }

            private readonly bool HasSameBounds(in Bounds bounds)
            {
                Vector3 x = rotation * new Vector3(half.x, 0f, 0f);
                Vector3 y = rotation * new Vector3(0f, half.y, 0f);
                Vector3 z = rotation * new Vector3(0f, 0f, half.z);
                Vector3 extents = new(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
                return (bounds.center - center).magnitude < FaceTolerance && (bounds.extents - extents).magnitude < FaceTolerance;
            }
        }

        private static Area[] CreateAreas()
        {
            Area[] areas = new Area[MaxAreas];

            for (int i = 0; i < areas.Length; i++)
            {
                areas[i] = new Area();
            }

            return areas;
        }

        /// <summary>All of its room is made as soon as anything of it is used. So that is not in the first tick.</summary>
        public static void Prepare()
        {
            Array.Clear(Found, 0, Found.Length);
        }

        public static void Begin(List<CharacterMover> all)
        {
            movers = all;
            areaCount = colliderCount = 0;
            Age++;
        }

        /// <summary>From here on the world may change.</summary>
        public static void Forget()
        {
            End();
            Age++;
        }

        public static void End()
        {
            movers = null;

            // Keeps nothing of a scene that may be unloaded.
            for (int i = 0; i < areaCount; i++)
            {
                Areas[i].Clear();
            }

            Array.Clear(Colliders, 0, colliderCount);
            Array.Clear(AllLeaning, 0, colliderCount);
            areaCount = colliderCount = 0;
        }

        /// <summary>All that is within these bounds, and more than that. No characters. Null when it is better to look there alone.</summary>
        /// <param name="around">How much farther it reaches at least when it is made for them.</param>
        public static Area Find(PhysicsScene world, int mask, in Bounds bounds, float around)
        {
            if (movers == null)
            {
                return null;
            }

            for (int i = 0; i < areaCount; i++)
            {
                Area known = Areas[i];

                if (known.Mask == mask && known.Contains(bounds))
                {
                    return known.IsShared ? known : null;
                }
            }

            if (areaCount == MaxAreas)
            {
                return null;
            }

            Area area = Areas[areaCount++];
            area.Clear();
            area.Mask = mask;
            area.IsShared = TryFit(bounds, out area.Bounds);

            if (!area.IsShared)
            {
                return null;
            }

            area.Bounds.Expand(2f * around);
            area.IsShared = TryFill(area, world);
            return area.IsShared ? area : null;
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

        private static bool TryFill(Area area, PhysicsScene world)
        {
            int count = world.OverlapBox(area.Bounds.center, area.Bounds.extents, Found, Quaternion.identity, area.Mask, QueryTriggerInteraction.Ignore);

            // A full buffer may have dropped one.
            bool isAll = count < Found.Length;

            for (int i = 0; i < count && isAll; i++)
            {
                Collider other = Found[i];

                if (MovementRunner.IsCapsuleOfMover(other.GetInstanceID()))
                {
                    continue;
                }

                if (colliderCount == MaxColliders)
                {
                    isAll = false;
                    break;
                }

                Colliders[colliderCount] = other;
                BoundsOfColliders[colliderCount++] = other.bounds;
                area.Count++;
            }

            Array.Clear(Found, 0, count);

            if (!isAll)
            {
                Array.Clear(Colliders, area.First, area.Count);
                colliderCount = area.First;
                area.Count = 0;
            }

            return isAll;
        }
    }
}
