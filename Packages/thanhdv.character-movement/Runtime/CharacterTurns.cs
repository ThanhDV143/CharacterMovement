using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>Turns the characters to the up that they want, one after the other, so that none turns into another one.</summary>
    internal static class CharacterTurns
    {
        private static readonly List<CharacterMover> Others = new();
        private static readonly List<CharacterMover> Near = new();
        private static readonly List<CharacterMover> Passed = new();

        /// <summary>For each two of them, by their order, whether they go through each other while they turn in this tick.</summary>
        private static bool[] passes = Array.Empty<bool>();

        // Who turns first does not depend on who was created first.
        private static readonly Comparison<CharacterMover> ByPlace = (a, b) => CharacterContacts.ComparePlaces(a, a.Motor.Position, b, b.Motor.Position);

        public static void Solve(List<CharacterMover> movers)
        {
            bool isAnyTurning = false;
            int count = movers.Count;

            foreach (CharacterMover mover in movers)
            {
                isAnyTurning |= mover.BeginTurn();
            }

            if (!isAnyTurning)
            {
                return;
            }

            movers.Sort(ByPlace);
            Array.Clear(passes, 0, count * count);

            // Who is driven turns as it is told, before the others look whether there is room.
            foreach (CharacterMover mover in movers)
            {
                if (mover.IsDriven && mover.WantsToTurn)
                {
                    mover.Turn();
                }
            }

            // All rules first. What they do, such as removing somebody, is done before anyone looks whether there is room.
            for (int i = 0; i < count; i++)
            {
                for (int k = i + 1; k < count; k++)
                {
                    CharacterMover a = movers[i];
                    CharacterMover b = movers[k];

                    if ((IsInReach(a, b) || IsInReach(b, a)) && (a.AskRule(b) == CharacterContact.Pass || (CanMeet(a, b) && b.AskRule(a) == CharacterContact.Pass)))
                    {
                        passes[i * count + k] = passes[k * count + i] = true;
                    }
                }
            }

            for (int i = 0; i < count; i++)
            {
                CharacterMover mover = movers[i];

                if (!mover.IsThere || !mover.WantsToTurn)
                {
                    continue;
                }

                mover.Motor.BeginInTheWay();

                for (int k = 0; k < count; k++)
                {
                    // Who has come close only now has not been asked, so it is in the way for this tick.
                    if (!passes[i * count + k] && IsInReach(mover, movers[k]))
                    {
                        mover.Motor.AddInTheWay(movers[k].Motor);
                    }
                }

                mover.Turn();
                mover.Motor.EndInTheWay();
            }
        }

        /// <summary>For so many, before they are there, and not when they all turn or grow.</summary>
        internal static void MakeRoom(int count)
        {
            KinematicMotor.MakeRoomInTheWay(count);
            Others.Capacity = Mathf.Max(Others.Capacity, count);
            Near.Capacity = Mathf.Max(Near.Capacity, count);
            Passed.Capacity = Mathf.Max(Passed.Capacity, count);

            if (passes.Length < count * count)
            {
                passes = new bool[count * count];
            }
        }

        /// <summary>Tells the motor whom this one must not grow into.</summary>
        public static void FindInTheWay(CharacterMover mover, float height)
        {
            MovementRunner.GetMovers(Others);
            Near.Clear();
            Passed.Clear();

            foreach (CharacterMover other in Others)
            {
                if (IsInReach(mover, other, height))
                {
                    Near.Add(other);
                }
            }

            Near.Sort(ByPlace);
            bool wasBusy = MovementRunner.IsBusy;
            MovementRunner.IsBusy = true;

            try
            {
                // All rules first, as for a turn.
                foreach (CharacterMover other in Near)
                {
                    // The rule may have sent it away before it is asked for it.
                    if (IsInReach(mover, other, height) && (mover.AskRule(other) == CharacterContact.Pass || (CanMeet(mover, other) && other.AskRule(mover) == CharacterContact.Pass)))
                    {
                        Passed.Add(other);
                    }
                }
            }
            finally
            {
                MovementRunner.IsBusy = wasBusy;
            }

            foreach (CharacterMover other in Others)
            {
                // Who has been put there only now has not been asked, so it is in the way.
                if (IsInReach(mover, other, height) && !Passed.Contains(other))
                {
                    mover.Motor.AddInTheWay(other.Motor);
                }
            }

            Near.Clear();
            Passed.Clear();

            // Only who has been asked. Whom a rule has disabled or enabled just now is an obstacle like any other.
            Others.RemoveAll(other => !other.IsThere);
            MovementRunner.FindBodies(Others);
            Others.Clear();
        }

        /// <summary>Whether the first one may meet the other one while it turns, about its feet or about its center.</summary>
        private static bool IsInReach(CharacterMover mover, CharacterMover other)
        {
            float reach = 1.5f * mover.Motor.Height + 0.5f * other.Motor.Height;
            return mover != other && mover.WantsToTurn && (mover.Motor.Position - other.Motor.Position).sqrMagnitude < reach * reach && CanMeet(mover, other);
        }

        /// <summary>Whether the first one may meet the other one when it grows to that height.</summary>
        private static bool IsInReach(CharacterMover mover, CharacterMover other, float height)
        {
            float reach = height + other.Motor.Height;
            return mover != other && (mover.Motor.Position - other.Motor.Position).sqrMagnitude < reach * reach && CanMeet(mover, other);
        }

        private static bool CanMeet(CharacterMover a, CharacterMover b)
        {
            return a.IsThere && b.IsThere && a.IsInSameWorld(b) && a.CanTouch(b) && b.CanTouch(a);
        }
    }
}
