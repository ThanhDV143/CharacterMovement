using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    // Turning the capsule to another up, and making it lower or higher.
    internal sealed partial class KinematicMotor
    {
        /// <summary>The way is looked at in slices no wider than this, in radians.</summary>
        private const float TurnSlice = 5f * Mathf.Deg2Rad;

        /// <summary>Square of the difference, in radians, up to which two directions are the same. Only for rounding errors.</summary>
        private const float MinTurn = 7.6e-9f;

        /// <summary>Kept free on the whole way. Only for rounding errors.</summary>
        private const float TurnMargin = 1e-4f;

        /// <summary>What is in the way when a part is looked at as closely as this, really is.</summary>
        private const float FinestTurn = 2e-4f;

        /// <summary>For both fixed points together. A query whose buffer was too small is repeated, and counts once.</summary>
        private const int MaxTurnQueries = 512;

        private int turnQueries;

        /// <summary>
        /// Characters that one neither turns nor grows into. They are not found by queries, see <see cref="LeavesMoversAside"/>. All share
        /// the list, and those of the one that began last are at the end.
        /// </summary>
        private static readonly List<KinematicMotor> InTheWay = new(64);

        private int firstInTheWay = int.MaxValue;

        /// <summary>Before they come together, so that none of the lists grows then.</summary>
        internal static void MakeRoomInTheWay(int count)
        {
            if (InTheWay.Capacity < count)
            {
                InTheWay.Capacity = count;
            }
        }

        internal void BeginInTheWay()
        {
            firstInTheWay = InTheWay.Count;
        }

        internal void AddInTheWay(KinematicMotor other)
        {
            InTheWay.Add(other);
        }

        internal void EndInTheWay()
        {
            InTheWay.RemoveRange(firstInTheWay, InTheWay.Count - firstInTheWay);
            firstInTheWay = int.MaxValue;
        }

        /// <summary>From the center to the upper end of the line in the middle of the capsule.</summary>
        internal Vector3 HalfSpine => capOffset;

        /// <summary>
        /// On the ground about the center of the round bottom, which stays where it is. Otherwise about the center of the capsule.
        /// Where one does not fit, the other one is tried.
        /// </summary>
        internal TurnResult Turn(Vector3 up, bool isGrounded)
        {
            if (!IsOtherUp(up))
            {
                return TurnResult.Unchanged;
            }

            up = up.normalized;
            Vector3 axis = Spines.GetTurnAxis(Up, up, out float angle);
            turnQueries = 0;
            float feet = Radius - Height * 0.5f;
            ForgetPlace();

            return TryTurnAbout(isGrounded ? feet : 0f, up, axis, angle) || TryTurnAbout(isGrounded ? 0f : feet, up, axis, angle)
                ? TurnResult.Turned
                : TurnResult.Blocked;
        }

        /// <summary>The center of the round bottom stays where it is. False when there is no room, then nothing has changed.</summary>
        internal bool TrySetHeight(float height)
        {
            CheckHeight(height);
            turnQueries = 0;

            // Only what is added on top.
            if (height > Height && !IsFree(LowerCenter, Up, Height - 2f * Radius, height - 2f * Radius, 0f))
            {
                return false;
            }

            SetHeight(height);
            return true;
        }

        /// <summary>The same without looking for room.</summary>
        internal void SetHeight(float height)
        {
            CheckHeight(height);
            Position += Up * (0.5f * (height - Height));
            Height = height;
            SetUp(Up);
            ForgetPlace();
        }

        private void CheckHeight(float height)
        {
            if (!(height >= 2f * Radius) || float.IsInfinity(height))
            {
                throw new ArgumentOutOfRangeException(nameof(height), "Height must be finite and at least 2*radius.");
            }
        }

        internal bool IsOtherUp(Vector3 up)
        {
            return IsDirection(up) && (up.normalized - Up).sqrMagnitude > MinTurn;
        }

        /// <summary>False for what has no length or is not finite.</summary>
        internal static bool IsDirection(Vector3 up)
        {
            return up.normalized.sqrMagnitude > 0.5f;
        }

        /// <param name="offset">Where on the axis of the capsule the fixed point is, from its center.</param>
        private bool TryTurnAbout(float offset, Vector3 up, Vector3 axis, float angle)
        {
            Vector3 pivot = Position + Up * offset;
            float half = Height * 0.5f - Radius;
            int slices = Mathf.Max(1, Mathf.CeilToInt(angle / TurnSlice - 1e-3f));

            // The end first: most of what is in the way is in the way there as well.
            if (half > MinMove && !IsFree(pivot, up, -half - offset, half - offset, 0f))
            {
                return false;
            }

            for (int i = 0; half > MinMove && i < slices; i++)
            {
                if (!IsTurnClear(pivot, axis, -half - offset, half - offset, angle * i / slices, angle / slices))
                {
                    return false;
                }
            }

            Position = pivot - up * offset;
            SetUp(up);
            return true;
        }

        /// <summary>
        /// Looks at a part of the capsule, from low to high along its axis as seen from the fixed point, during a part of the turn.
        /// PhysX cannot turn a shape along its way. So one that holds still in the middle of it and is thick enough for all of it
        /// has to be free, or else both halves of the part.
        /// </summary>
        private bool IsTurnClear(Vector3 pivot, Vector3 axis, float low, float high, float start, float width)
        {
            float far = Mathf.Max(Mathf.Abs(low), Mathf.Abs(high));
            float near = low * high < 0f ? 0f : Mathf.Min(Mathf.Abs(low), Mathf.Abs(high));
            float chord = 2f * Mathf.Sin(width * 0.25f);
            float growth = far * chord;
            Vector3 up = Quaternion.AngleAxis((start + width * 0.5f) * Mathf.Rad2Deg, axis) * Up;

            // What is added around the near end also reaches past it, where nothing moves. So it begins that much later.
            float inset = low * high < 0f ? 0f : Mathf.Sqrt(Mathf.Max(0f, growth * (growth - near * chord)));
            bool isAbove = high > -low;

            if (IsFree(pivot, up, isAbove ? low + inset : low, isAbove ? high : high - inset, growth))
            {
                return true;
            }

            if (growth < FinestTurn)
            {
                return false;
            }

            // Near the fixed point little moves, so there the shape need not be as thick.
            if (near < far * 0.49f)
            {
                float middle = low * high < 0f ? 0f : (low + high) * 0.5f;
                return IsTurnClear(pivot, axis, low, middle, start, width) && IsTurnClear(pivot, axis, middle, high, start, width);
            }

            return IsTurnClear(pivot, axis, low, high, start, width * 0.5f) && IsTurnClear(pivot, axis, low, high, start + width * 0.5f, width * 0.5f);
        }

        private bool IsFree(Vector3 pivot, Vector3 up, float low, float high, float growth)
        {
            if (turnQueries++ >= MaxTurnQueries)
            {
                return false;
            }

            int count = Overlap(pivot + up * low, pivot + up * high, Radius + growth + TurnMargin);

            for (int i = 0; i < count; i++)
            {
                if (!IsIgnored(overlaps[i]))
                {
                    return false;
                }
            }

            for (int i = firstInTheWay; i < InTheWay.Count; i++)
            {
                KinematicMotor other = InTheWay[i];
                Vector3 apart = pivot + up * (0.5f * (low + high)) - other.Position;
                float distance = Radius + growth + TurnMargin + other.Radius;

                if (Spines.GetOffset(apart, up * (0.5f * (high - low)), other.HalfSpine).sqrMagnitude < distance * distance)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
