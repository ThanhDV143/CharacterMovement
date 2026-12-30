using System;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    // What was in the way in the last move.
    internal sealed partial class KinematicMotor
    {
        internal const int MaxContacts = 8;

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

        internal void PlaceContacts()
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
                else if (IsStillAt(contact, contactPlaces[i], out Contact found))
                {
                    AddContact(found);
                }
            }

            placedContacts = contactCount;
        }

        /// <summary>
        /// Not just whether the collider is near: the same one may be the floor. Nor does anything else there count, as it did not stop
        /// the character, unless the same face goes on in it.
        /// </summary>
        private bool IsStillAt(in MovementContact contact, Vector3 place, out Contact found)
        {
            if (!FindContactWith(contact, place, Position, out found, out float distance))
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

            return FindContactWith(contact, place, Position + aside, out found, out _)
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

        /// <param name="place">Where the character has met it.</param>
        private bool FindContactWith(in MovementContact contact, Vector3 place, Vector3 position, out Contact found, out float distance)
        {
            Vector3? face = contact.HasPoint ? contact.Point : null;
            bool isFound = Look(contact, face, position, out found, out distance, out Contact other, out float distanceToOther);

            // Past the end of the one that was met only its edge is left, while the face may go on in another one.
            if (other.Collider == null || (isFound && Dot(found.Normal, contact.Normal) >= Dot(other.Normal, contact.Normal) - PlaneTolerance))
            {
                return isFound;
            }

            if (face == null)
            {
                if (!Look(contact, null, place, out Contact met, out _, out _, out _) || Dot(met.Normal, contact.Normal) < SameContact)
                {
                    return isFound;
                }

                Look(contact, met.Point, position, out _, out _, out other, out distanceToOther);
            }

            if (other.Collider != null)
            {
                found = other;
                distance = distanceToOther;
                return true;
            }

            return isFound;
        }

        /// <summary>What the character is at there, on the side of the contact.</summary>
        /// <param name="face">A point on the face that was met, if it is known.</param>
        /// <param name="other">In the way as well, turned the same way and in the plane of that face.</param>
        private bool Look(in MovementContact contact, Vector3? face, Vector3 position, out Contact found, out float distance, out Contact other, out float distanceToOther)
        {
            // From a little farther off, because a cast tells nothing of a mesh that it touches from the start.
            Vector3 direction = -contact.Normal;
            position += contact.Normal * Skin;
            int count = Cast(position, direction, Skin + ContactReach);
            found = other = default;
            distance = distanceToOther = 0f;

            for (int i = 0; i < count; i++)
            {
                if (!TryGetContact(hits[i], position, direction, Skin + ContactReach, out Contact candidate))
                {
                    continue;
                }

                if (candidate.Collider == contact.Collider)
                {
                    found = candidate;
                    distance = hits[i].distance - Skin;
                }
                else if (Dot(candidate.Normal, contact.Normal) >= SameContact
                    && (face == null || Mathf.Abs(Dot(candidate.Point - face.Value, contact.Normal)) <= ContactMargin)
                    && (other.Collider == null || hits[i].distance - Skin < distanceToOther))
                {
                    other = candidate;
                    distanceToOther = hits[i].distance - Skin;
                }
            }

            return found.Collider != null;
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
