using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    internal sealed partial class KinematicMotor
    {
        /// <summary>All that the next move depends on, besides the world around.</summary>
        public MotorState CaptureState()
        {
            return new MotorState { Position = Position, Up = Up, Height = Height, CarryRest = carryRest, KeepsGround = KeepsGround };
        }

        /// <summary>Goes on from there as if nothing had happened since. Nothing in between is checked, and there are no contacts then.</summary>
        /// <exception cref="ArgumentException">A value is not possible. Nothing has changed.</exception>
        public void RestoreState(in MotorState state)
        {
            MovementRunner.ThrowIfBusy();
            state.Check(Radius);
            Position = state.Position;
            Height = state.Height;
            SetUp(StateValue.GetDirection(state.Up, nameof(state.Up)));
            carryRest = state.CarryRest;
            KeepsGround = state.KeepsGround;
            ForgetPlace();
            ForgetContacts();
        }

        internal void RestoreContacts(ReadOnlySpan<MovementContact> restored)
        {
            if (restored.Length > contacts.Length)
            {
                throw new ArgumentException($"There are never more than {contacts.Length}.", nameof(restored));
            }

            restored.CopyTo(contacts);
            contactCount = restored.Length;
            placedContacts = 0;
            PlaceContacts();
        }
    }
}
