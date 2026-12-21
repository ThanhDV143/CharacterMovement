using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>Turns the characters to the up that they want, one after the other, so that none turns into another one.</summary>
    internal static class CharacterTurns
    {
        private static readonly List<CharacterMover> Others = new();

        // Who turns first does not depend on who was created first.
        private static readonly Comparison<CharacterMover> ByPlace = (a, b) => CharacterContacts.ComparePlaces(a, a.Motor.Position, b, b.Motor.Position);

        public static void Solve(List<CharacterMover> movers)
        {
            bool isAnyTurning = false;

            foreach (CharacterMover mover in movers)
            {
                isAnyTurning |= mover.BeginTurn();
            }

            if (!isAnyTurning)
            {
                return;
            }

            movers.Sort(ByPlace);

            // Who is driven turns as it is told, before the others look whether there is room.
            foreach (CharacterMover mover in movers)
            {
                if (mover.IsDriven && mover.WantsToTurn)
                {
                    mover.Turn();
                }
            }

            // All rules first. What they do, such as removing somebody, is done before anyone looks whether there is room.
            for (int i = 0; i < movers.Count; i++)
            {
                for (int k = i + 1; k < movers.Count; k++)
                {
                    CharacterMover a = movers[i];
                    CharacterMover b = movers[k];

                    if ((IsInReach(a, b) || IsInReach(b, a)) && (a.AskRule(b) == CharacterContact.Pass || (CanMeet(a, b) && b.AskRule(a) == CharacterContact.Pass)))
                    {
                        a.PassesInTurn.Add(b);
                        b.PassesInTurn.Add(a);
                    }
                }
            }

            foreach (CharacterMover mover in movers)
            {
                if (!mover.IsThere || !mover.WantsToTurn)
                {
                    continue;
                }

                List<KinematicMotor> inTheWay = mover.Motor.InTheWayOfTurns;

                foreach (CharacterMover other in movers)
                {
                    // Who has come close only now has not been asked, so it is in the way for this tick.
                    if (IsInReach(mover, other) && !mover.PassesInTurn.Contains(other))
                    {
                        inTheWay.Add(other.Motor);
                    }
                }

                mover.Turn();
                inTheWay.Clear();
            }
        }

        /// <summary>Tells the motor whom this one must not grow into.</summary>
        public static void FindInTheWay(CharacterMover mover, float height)
        {
            MovementRunner.GetMovers(Others);
            bool wasBusy = MovementRunner.IsBusy;
            MovementRunner.IsBusy = true;

            try
            {
                foreach (CharacterMover other in Others)
                {
                    float reach = height + other.Motor.Height;

                    if (mover != other && (mover.Motor.Position - other.Motor.Position).sqrMagnitude < reach * reach && CanMeet(mover, other)
                        && mover.AskRule(other) != CharacterContact.Pass && CanMeet(mover, other)
                        && other.AskRule(mover) != CharacterContact.Pass && CanMeet(mover, other))
                    {
                        mover.Motor.InTheWayOfTurns.Add(other.Motor);
                    }
                }
            }
            finally
            {
                MovementRunner.IsBusy = wasBusy;
            }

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

        private static bool CanMeet(CharacterMover a, CharacterMover b)
        {
            return a.IsThere && b.IsThere && a.IsInSameWorld(b) && a.CanTouch(b) && b.CanTouch(a);
        }
    }
}
