using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    // What was in the way in the last move.
    public sealed partial class KinematicMotor
    {
        private const int MaxContacts = 8;

        /// <summary>Cosine. One face is told once, however often the move meets it.</summary>
        private const float SameContact = 0.999f;

        /// <summary>Cosine. Along a bulging wall the normal turns a little.</summary>
        private const float SameSide = 0.9f;

        /// <summary>From the bare capsule. Moved along a wall, it may come to be a little farther off than the skin.</summary>
        private const float ContactReach = 2f * Skin;

        /// <summary>How far along a wall it is looked for past what hides it.</summary>
        private const float MaxAside = 2f * ContactReach;

        private readonly MovementContact[] contacts = new MovementContact[MaxContacts];
        private int contactCount;

        /// <summary>Where the character was after the move that has met it.</summary>
        private readonly Vector3[] contactPlaces = new Vector3[MaxContacts];
        private int placedContacts;

        /// <inheritdoc cref="MovementSimulation.Contacts"/>
        internal ReadOnlySpan<MovementContact> Contacts => new(contacts, 0, contactCount);

        internal void ForgetContacts()
        {
            contactCount = placedContacts = 0;
        }

        private void PlaceContacts()
        {
            for (; placedContacts < contactCount; placedContacts++)
            {
                contactPlaces[placedContacts] = Position;
            }
        }

        /// <summary>When others have held the character back or moved it aside, what it is not at any more, or never got to.</summary>
        internal void ForgetContactsOutOfReach()
        {
            int count = contactCount;
            contactCount = 0;

            for (int i = 0; i < count; i++)
            {
                MovementContact contact = contacts[i];

                if ((Position - contactPlaces[i]).sqrMagnitude <= Skin * Skin)
                {
                    AddContact(contact.Collider, contact.Normal, contact.Point, contact.HasPoint);
                }
                else if (IsStillAt(contact, out Contact found))
                {
                    AddContact(found);
                }
            }

            placedContacts = contactCount;
        }

        /// <summary>Not just whether the collider is near: the same one may be the floor. Nor does anything else there count, it did not stop the character.</summary>
        private bool IsStillAt(in MovementContact contact, out Contact found)
        {
            if (!FindContactWith(contact.Collider, Position, -contact.Normal, out found, out float distance))
            {
                return false;
            }

            if (IsSameSide(found.Normal, contact.Normal))
            {
                return true;
            }

            // A cast tells one face of a mesh only, here perhaps the slope it stands on. Farther along the wall and away from that
            // one, it is out of reach, and the wall is as far off as before. No farther than that takes, as the wall may bend.
            Vector3 away = Vector3.ProjectOnPlane(found.Normal, contact.Normal);
            float needed = ((ContactReach - distance) * Dot(found.Normal, contact.Normal) + ContactMargin) / away.magnitude;
            Vector3 aside = away.normalized * Mathf.Min(needed, MaxAside);

            return FindContactWith(contact.Collider, Position + aside, -contact.Normal, out found, out _)
                && IsSameSide(found.Normal, contact.Normal)
                && (IsInReach(found.Point) || GoesOnInReach(contact.Normal, aside, ref found));
        }

        /// <summary>A wall is touched as far aside as the look was taken, for a thin capsule out of reach. Does it go on to where the character is?</summary>
        private bool GoesOnInReach(Vector3 met, Vector3 aside, ref Contact found)
        {
            Vector3 origin = found.Point - Vector3.ProjectOnPlane(aside, found.Normal) + found.Normal * ContactMargin;

            if (!found.Collider.Raycast(new Ray(origin, -found.Normal), out RaycastHit hit, 2f * ContactMargin)
                || !IsSameSide(hit.normal, met)
                || !IsInReach(hit.point))
            {
                return false;
            }

            found.Normal = hit.normal;
            found.Point = hit.point;
            return true;
        }

        private bool IsSameSide(Vector3 normal, Vector3 met)
        {
            return Dot(normal, met) > SameSide && (!KeepsGround || !IsWalkable(normal));
        }

        private bool IsInReach(Vector3 point)
        {
            float side = 0.5f * Height - Radius;
            Vector3 way = point - Position;
            way -= Up * Mathf.Clamp(Dot(way, Up), -side, side);
            float farthest = Radius + ContactReach + ContactMargin;
            return way.sqrMagnitude <= farthest * farthest;
        }

        private bool FindContactWith(Collider collider, Vector3 position, Vector3 direction, out Contact found, out float distance)
        {
            int count = Cast(position, direction, ContactReach);

            for (int i = 0; i < count; i++)
            {
                if (hits[i].collider == collider && TryGetContact(hits[i], position, direction, ContactReach, out found))
                {
                    distance = hits[i].distance;
                    return true;
                }
            }

            found = default;
            distance = 0f;
            return false;
        }

        /// <param name="normal">As the surface really is, not as a wall that it counts as.</param>
        internal void AddContact(Collider collider, Vector3 normal, Vector3 point = default, bool hasPoint = false)
        {
            for (int i = 0; i < contactCount; i++)
            {
                if (ReferenceEquals(contacts[i].Collider, collider) && Dot(contacts[i].Normal, normal) >= SameContact)
                {
                    return;
                }
            }

            if (contactCount < contacts.Length)
            {
                contacts[contactCount++] = new MovementContact(collider, normal, point, hasPoint);
            }
        }

        /// <summary>What the character can stand on only carries it, unless it ignores that.</summary>
        private void AddContact(in Contact contact)
        {
            if (!KeepsGround || !IsWalkable(contact.Normal))
            {
                AddContact(contact.Collider, contact.Normal, contact.Point, contact.HasPoint);
            }
        }
    }
}
