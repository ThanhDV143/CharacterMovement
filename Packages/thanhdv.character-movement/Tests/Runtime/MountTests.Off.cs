using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>What is switched off, or has never been on, is an object of the game like any other. And what else the game does in between.</summary>
    public partial class MountTests
    {
        private static Vector3 GetPosition(Transform of)
        {
            return of.TryGetComponent(out MovingPlatform platform) ? platform.Position : of.GetComponent<CharacterMover>().Position;
        }

        /// <summary>Something that goes its own way for some ticks on a mount that goes and turns as well. Its height above the mount is four.</summary>
        private void Go(MovingPlatform mount, Transform one, int ticks, bool isDrawn)
        {
            bool isMounted = one.GetComponentsInParent<MovingPlatform>(true).Length > (one.TryGetComponent(out MovingPlatform platform) ? 1 : 0);

            for (int i = 0; i < ticks; i++)
            {
                gone += 0.1f;
                mount.MoveTo(new(gone, -4f, 0f), Quaternion.Euler(0f, 30f * gone, 0f));

                if (platform != null)
                {
                    platform.MoveTo(new(0f, isMounted ? 4f : 0f, gone), Quaternion.identity);
                }
                else
                {
                    one.GetComponent<CharacterMover>().AddImpulse(Vector3.forward * 2f);
                }

                Step(isDrawn);
            }
        }

        /// <summary>On an object without a platform, which may be on the mount.</summary>
        private Transform CreateHeld(MovingPlatform mount, bool isCharacter, bool isMounted, out Transform holder)
        {
            holder = Create("Holder", isMounted ? mount.transform : null, Vector3.zero).transform;
            holder.gameObject.SetActive(true);
            Vector3 at = isMounted ? 4f * Vector3.up : Vector3.zero;
            return isCharacter ? CreateMover(at, holder).transform : CreatePlatform(at, holder).transform;
        }

        [Test]
        public void SetParent_TakesAlongWhatIsMountedOnTheMovedOne([Values] bool hasNewMount)
        {
            MovingPlatform mount = CreatePlatform(new(0f, -2f, 0f));
            MovingPlatform other = CreatePlatform(new(10f, -2f, 0f));
            MovingPlatform deck = CreatePlatform(Vector3.up, mount.transform);
            MovingPlatform top = CreatePlatform(Vector3.up, deck.transform);
            CharacterMover rider = CreateMover(new(0f, 0.02f, 0f));
            Step();
            Step();
            mount.MoveTo(new(1f, -2f, 0f), Quaternion.identity);
            deck.MoveTo(new(0f, 1f, 1f), Quaternion.identity);
            top.MoveTo(new(0f, 1f, 0.5f), Quaternion.identity);
            Step(false);
            Vector3 stood = rider.Position;
            deck.SetParent(hasNewMount ? other.transform : null);
            Step(false);
            AssertSame(new(1f, -1f, 1f), deck.Position, "deck");
            AssertSame(new(1f, 0f, 1.5f), top.Position, "what is mounted on it");
            Assert.Less((rider.Position - stood).magnitude, 1e-3f, "who stands on that");
        }

        [Test]
        public void PlatformThatHasNeverBeenOn_IsAnObjectLikeAnyOther([Values] bool isSource)
        {
            MovingPlatform never = CreatePlatform(new(3f, 0f, 0f), null, false);
            MovingPlatform deck = CreatePlatform(Vector3.zero);
            Step();

            if (isSource)
            {
                deck.Source = never.transform;
                Step();
                AssertSame(new(3f, 0f, 0f), deck.Position, "where the source is");
                return;
            }

            deck.SetParent(never.transform);
            never.gameObject.SetActive(true);
            Step();
            AssertSame(Vector3.zero, deck.Position, "on the new mount");
            never.MoveTo(new(4f, 0f, 0f), Quaternion.identity);
            Step();
            AssertSame(Vector3.right, deck.Position, "gone along");
        }

        /// <summary>Unity works out where the collider is from the scale of all that is above, and nobody tells of it.</summary>
        [Test]
        public void ScaleOfAParentWithoutAPlatform_IsNoticed([Values] bool isUniform)
        {
            Transform holder = Create("Holder", null, Vector3.zero).transform;
            holder.gameObject.SetActive(true);
            MovingPlatform deck = CreatePlatform(Vector3.zero, holder);
            BoxCollider box = deck.GetComponent<BoxCollider>();
            Step();

            for (int i = 1; i <= 15; i++)
            {
                deck.MoveTo(new(0.1f * i, 0f, 0f), Quaternion.Euler(15f * i, 25f * i, 10f * i));
                Step(false);
                holder.localScale = isUniform ? (1f + (0.05f * i)) * Vector3.one : new(1f + (0.05f * i), 1f, 1f + (0.03f * i));
                Step(false);
                Bounds bounds = box.bounds;
                deck.RefreshColliders();
                Step(false);
                Assert.IsTrue(bounds.min.Equals(box.bounds.min) && bounds.max.Equals(box.bounds.max), $"tick {i}: {bounds.min:R} and {box.bounds.min:R}");
            }
        }

        /// <summary>The turn comes before the platforms go. How they went in the tick before must not decide which of them holds the character.</summary>
        [Test]
        public void TurnAboveTwoPlatforms_PlaysTheSameAgain([Values(0.01f, 0.04f)] float height)
        {
            MovingPlatform one = CreatePlatform(0.12f * Vector3.right);
            MovingPlatform two = CreatePlatform(0.12f * Vector3.left);
            two.GetComponent<BoxCollider>().size = new(8f, 0.3f, 6f);
            CharacterMover rider = CreateMover(4f * Vector3.up);
            Step();
            one.MoveTo(Vector3.zero, Quaternion.identity);
            two.MoveTo(Vector3.zero, Quaternion.identity);
            Step();
            rider.Teleport(height * Vector3.up);
            PlatformState first = one.CaptureState();
            PlatformState second = two.CaptureState();
            CharacterState state = rider.CaptureState();

            (Vector3, Vector3, bool, Vector3) Play()
            {
                one.MoveTo(0.12f * Vector3.left, Quaternion.identity);
                two.MoveTo(0.12f * Vector3.right, Quaternion.identity);
                rider.DesiredUp = new Vector3(0.05f, 1f, 0f).normalized;
                Step();
                Assert.AreEqual(TurnResult.Turned, rider.LastTurn, "setup");
                (Vector3 at, Vector3 velocity, bool isOnOne) = (rider.Position, rider.PlatformVelocity, rider.SupportPlatform == one);
                Step();
                return (at, velocity, isOnOne, rider.Position);
            }

            (Vector3, Vector3, bool, Vector3) plain = Play();
            one.RestoreState(first);
            two.RestoreState(second);
            rider.RestoreState(state);
            Assert.AreEqual(plain, Play());
        }

        /// <summary>As large as each other, with as many corners and the top in one place. Only one of them has a corner where the other has none.</summary>
        [Test]
        public void TwoMeshesInOnePlace_DoNotGoByWhichWasMadeFirst([Values] IndexFormat format)
        {
            Mesh Make(bool isFirst)
            {
                Mesh mesh = new() { indexFormat = format };
                mesh.vertices = new Vector3[]
                {
                    new(-4f, 0f, -4f), new(-4f, 0f, 4f), new(4f, 0f, 4f), new(4f, 0f, -4f), new(6f, isFirst ? 1f : 0f, 4f), new(6f, isFirst ? 0f : 1f, -4f),
                };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 3, 2, 4, 3, 4, 5 };
                mesh.RecalculateBounds();
                return mesh;
            }

            float Play(params int[] order)
            {
                MovingPlatform[] decks = new MovingPlatform[2];
                Mesh[] meshes = { Make(true), Make(false) };

                foreach (int i in order)
                {
                    GameObject go = Create("Deck", null, Vector3.zero);
                    go.AddComponent<MeshCollider>().sharedMesh = meshes[i];
                    decks[i] = go.AddComponent<MovingPlatform>();
                    go.SetActive(true);
                }

                CharacterMover rider = CreateMover(new(0f, 0.01f, 1f));

                for (int i = 0; i < 5; i++)
                {
                    Step();
                }

                decks[0].MoveTo(0.12f * Vector3.left, Quaternion.identity);
                decks[1].MoveTo(0.12f * Vector3.right, Quaternion.identity);
                Step();
                float x = rider.Position.x;
                created.ForEach(Object.DestroyImmediate);
                created.Clear();
                System.Array.ForEach(meshes, Object.DestroyImmediate);
                return x;
            }

            float one = Play(0, 1);
            Assert.AreEqual(one, Play(1, 0));
            Assert.AreEqual(0.12f, Mathf.Abs(one), 0.01f, "setup: carried by neither");
        }

        [Test]
        public void CharacterThatIsOff_IsLeftWhereTheGamePutIt([Values("parent", "state", "teleport")] string what)
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero, CreatePlatform(4f * Vector3.down).transform);
            deck.SetParent(deck.transform.parent);
            CharacterMover rider = CreateMover(0.01f * Vector3.up, deck.transform);
            Step();
            Step();
            rider.enabled = false;
            Vector3 there = new(9f, 1f, 2f);
            rider.transform.localPosition = there;
            Physics.SyncTransforms();

            switch (what)
            {
                case "parent": deck.SetParent(null); break;
                case "state": deck.RestoreState(deck.CaptureState()); break;
                default: deck.Teleport(deck.transform.localPosition, deck.transform.localRotation); break;
            }

            AssertSame(there, rider.transform.localPosition, "Transform");
            AssertSame(rider.transform.position, rider.GetComponent<Rigidbody>().position, "body");
        }

        /// <summary>The collider that the state goes with is found again, also when another platform lies in the same place by now.</summary>
        [Test]
        public void State_WithThePlatformOnly_FindsWhatItStoodOn()
        {
            MovingPlatform own = CreatePlatform(Vector3.zero);
            MovingPlatform other = CreatePlatform(Vector3.zero);
            other.GetComponent<BoxCollider>().size = new(5f, 0.3f, 5f);
            other.GetComponent<BoxCollider>().enabled = false;
            CharacterMover rider = CreateMover(0.01f * Vector3.up);

            for (int i = 0; i < 5; i++)
            {
                Step();
            }

            CharacterState state = rider.CaptureState();
            other.GetComponent<BoxCollider>().enabled = true;
            Physics.SyncTransforms();
            rider.RestoreState(state, null, own);
            Assert.AreSame(own.GetComponent<Collider>(), rider.Support);
            Assert.AreSame(own, rider.SupportPlatform);
        }

        /// <summary>In between it stands on its mount, wherever that is drawn, and when it is on again as well.</summary>
        [Test]
        public void DeckThatIsOff_GoesAlongWithItsMount([Values(1, 3)] int drawnEach, [Values] bool isComponentFirst)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, mount.transform);
            Step();
            Go(mount, deck.transform, 3, false);
            Vector3 place = Quaternion.Inverse(mount.Rotation) * (deck.Position - mount.Position);

            if (isComponentFirst)
            {
                deck.enabled = false;
                mount.MoveTo(mount.Position + (0.1f * Vector3.right), mount.Rotation);
                Step(false);
            }

            deck.gameObject.SetActive(false);
            deck.enabled = true;

            for (int i = 1; i <= 6; i++)
            {
                mount.MoveTo(mount.Position + (0.1f * Vector3.right), mount.Rotation * Quaternion.Euler(0f, 5f, 0f));
                Step(i % drawnEach == 0);
                AssertSame(mount.Position + (mount.Rotation * place), deck.Position, $"off, tick {i}");
            }

            AssertSame(place, deck.transform.localPosition, "its Transform");
            deck.gameObject.SetActive(true);
            AssertSame(mount.Position + (mount.Rotation * place), deck.Position, "on again");
            Step();
            AssertSame(mount.Position + (mount.Rotation * place), deck.Position, "a tick later");
        }

        [Test]
        public void StateOfADeckThatIsOff_IsItsPlaceOnTheMount([Values] bool isMountFirst)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, mount.transform);
            Step();
            deck.gameObject.SetActive(false);
            Go(mount, deck.transform, 5, false);
            Vector3 at = deck.Position;
            PlatformState below = mount.CaptureState();
            PlatformState above = deck.CaptureState();
            Go(mount, deck.transform, 3, false);
            deck.transform.localPosition = 7f * Vector3.up;

            if (isMountFirst)
            {
                mount.RestoreState(below);
            }

            deck.RestoreState(above);

            if (!isMountFirst)
            {
                mount.RestoreState(below);
            }

            deck.gameObject.SetActive(true);
            AssertSame(at, deck.Position, "on again");
            Step();
            AssertSame(at, deck.Position, "a tick later");
        }

        /// <summary>It has gone on in ticks that were not drawn. Its Transform still stands where it was before them.</summary>
        [Test]
        public void SwitchedOffAndOn_IsWhereItWas([Values] bool isCharacter, [Values] bool isMounted, [Values] bool isWholeObject)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            Transform one = CreateHeld(mount, isCharacter, isMounted, out _);
            Step();
            Go(mount, one, 5, false);
            Vector3 at = GetPosition(one);

            if (isWholeObject)
            {
                one.gameObject.SetActive(false);
                one.gameObject.SetActive(true);
            }
            else
            {
                Behaviour component = isCharacter ? one.GetComponent<CharacterMover>() : one.GetComponent<MovingPlatform>();
                component.enabled = false;
                component.enabled = true;
            }

            AssertSame(at, GetPosition(one), "on again");
        }

        /// <summary>As when a network game goes back to what the server says and plays its ticks again before anything is drawn.</summary>
        [Test]
        public void SwitchedOffAndOn_AfterStatesWerePutBack_IsWhereItWas([Values] bool isCharacter, [Values] bool isMounted)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            Transform one = CreateHeld(mount, isCharacter, isMounted, out _);
            Step();

            for (int i = 0; i < 4; i++)
            {
                PutBack(mount, one);
                Go(mount, one, 1, false);
            }

            Vector3 at = GetPosition(one);
            one.gameObject.SetActive(false);
            one.gameObject.SetActive(true);
            AssertSame(at, GetPosition(one), "on again");
        }

        /// <summary>In the middle of a tick, by a rule. It has gone its way of that tick by then, whether its state was put back before or not.</summary>
        [Test]
        public void SwitchedOffByARule_IsWhereItIsThen([Values] bool isCharacter, [Values] bool isMounted, [Values] bool isPutBack)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            Transform one = CreateHeld(mount, isCharacter, isMounted, out _);
            CreateMover(new(30f, 0f, 0f)).MoveInput = Vector3.right;
            CharacterMover other = CreateMover(new(31f, 0f, 0f));
            bool isDue = false;
            Vector3 at = default;

            other.ContactRule = _ =>
            {
                if (isDue)
                {
                    isDue = false;
                    at = GetPosition(one);
                    one.gameObject.SetActive(false);
                }

                return CharacterContact.Block;
            };

            Go(mount, one, 30, true);

            if (isPutBack)
            {
                PutBack(mount, one);
            }

            Vector3 before = GetPosition(one);
            isDue = true;
            Go(mount, one, 1, true);
            Assert.IsFalse(isDue, "setup: nobody has met");
            Assert.Greater((at - before).magnitude, 1e-2f, "setup: it has not moved yet");

            // Seen from the mount, which goes on alone.
            Vector3 onMount = mount.transform.InverseTransformPoint(one.position);
            AssertSame(isMounted ? Quaternion.Inverse(mount.Rotation) * (at - mount.Position) : at, isMounted ? onMount : one.position, "off");
        }

        private static void PutBack(MovingPlatform mount, Transform one)
        {
            mount.RestoreState(mount.CaptureState());

            if (one.TryGetComponent(out CharacterMover mover))
            {
                mover.RestoreState(mover.CaptureState(), mover.Support, mover.SupportPlatform);
            }
            else
            {
                MovingPlatform platform = one.GetComponent<MovingPlatform>();
                platform.RestoreState(platform.CaptureState());
            }
        }

        /// <summary>Into a pool, say. From when it is off it is wherever the game puts it.</summary>
        [Test]
        public void SwitchedOffAndPutAway_StaysThere([Values] bool isCharacter, [Values] bool isMounted, [Values] bool isComponentFirst)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            Transform one = CreateHeld(mount, isCharacter, isMounted, out _);
            Step();
            Go(mount, one, 3, false);
            Vector3 there = new(3f, 50f, 7f);
            Behaviour component = isCharacter ? one.GetComponent<CharacterMover>() : one.GetComponent<MovingPlatform>();
            component.enabled = !isComponentFirst;

            one.gameObject.SetActive(false);
            one.localPosition = there;
            mount.MoveTo(mount.Position + Vector3.right, mount.Rotation);
            Step();
            AssertSame(there, one.localPosition, "still off");
            one.gameObject.SetActive(true);
            component.enabled = true;
            AssertSame(one.position, GetPosition(one), "on again");
        }

        /// <summary>As long as it is on, its Transform tells nothing. So what the game has written there is lost.</summary>
        [Test]
        public void WrittenWhileItIsOn_ThenSwitchedOff_IsWhereItWas([Values] bool isCharacter, [Values] bool isMounted, [Values] bool isHolder)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            Transform one = CreateHeld(mount, isCharacter, isMounted, out Transform holder);
            Step();
            Go(mount, one, 3, false);
            Vector3 at = GetPosition(one);
            Vector3 place = Quaternion.Inverse(mount.Rotation) * (at - mount.Position);
            (isHolder ? holder : one).localPosition = new(3f, 50f, 7f);
            one.gameObject.SetActive(false);
            AssertSame(isMounted ? place : at, isMounted ? mount.transform.InverseTransformPoint(one.position) : one.position, "off");
        }

        /// <summary>In the middle of a tick, by a rule. What is below the mount goes off with it, and goes the way of that tick once.</summary>
        [Test]
        public void MountSwitchedOffByARule_TakesWhatIsBelowItAlongOnce([Values] bool hasDeck, [Values] bool isTurning)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, mount.transform);
            CharacterMover rider = CreateMover(0.01f * Vector3.up, hasDeck ? deck.transform : mount.transform);
            CreateMover(new(30f, 0f, 0f)).MoveInput = Vector3.right;
            CharacterMover other = CreateMover(new(31f, 0f, 0f));
            Vector3[] at = null;
            bool isDue = false;

            other.ContactRule = _ =>
            {
                if (isDue)
                {
                    isDue = false;
                    at = new[] { mount.Position, deck.Position, rider.Position };
                    mount.gameObject.SetActive(false);
                }

                return CharacterContact.Block;
            };

            for (int i = 0; i < 30; i++)
            {
                Step();
            }

            isDue = true;
            mount.MoveTo(new(0.5f, -4f, 0f), Quaternion.Euler(0f, isTurning ? 10f : 0f, 0f));
            Step();
            Assert.IsFalse(isDue, "setup: nobody has met");
            Assert.AreEqual(0.5f, at[0].x, 1e-3f, "setup: it has not moved yet");
            AssertSame(at[0], mount.transform.position, "mount");
            AssertSame(at[1], deck.transform.position, "deck");
            AssertSame(at[2], rider.transform.position, "rider");
        }

        /// <summary>The tick has begun with it, but the place is a new one, and the end of the old way is not.</summary>
        [Test]
        public void SwitchedOffAndOnByARule_StaysWhereItWasPut([Values] bool isMounted, [Values] bool isDrawn)
        {
            MovingPlatform mount = CreatePlatform(8f * Vector3.down);
            MovingPlatform deck = CreatePlatform(isMounted ? 8f * Vector3.up : Vector3.zero, isMounted ? mount.transform : null);
            CharacterMover rider = CreateMover(0.01f * Vector3.up);
            CreateMover(new(30f, 0f, 0f)).MoveInput = Vector3.right;
            CharacterMover other = CreateMover(new(31f, 0f, 0f));
            Vector3 put = new(4f, 3f, -4f);
            bool isDue = false;

            other.ContactRule = _ =>
            {
                if (isDue)
                {
                    isDue = false;
                    deck.gameObject.SetActive(false);
                    deck.transform.SetPositionAndRotation(put, Quaternion.identity);
                    deck.gameObject.SetActive(true);
                }

                return CharacterContact.Block;
            };

            for (int i = 0; i < 30; i++)
            {
                Step();
            }

            isDue = true;
            deck.MoveTo(new(0.12f, isMounted ? 8f : 0f, 0f), Quaternion.identity);
            Step(isDrawn);
            Assert.IsFalse(isDue, "setup: nobody has met");
            AssertSame(put, deck.Position, "after the tick");
            AssertSame(put, deck.transform.position, "drawn");
            Vector3 stood = rider.Position;
            Step();
            AssertSame(put, deck.Position, "one tick later");
            Assert.Less(Vector3.ProjectOnPlane(rider.Position - stood, Vector3.up).magnitude, 0.13f, "who stood on it is not taken there");
        }

        /// <summary>On in between it stands at its place in the world, while its mount is still drawn behind.</summary>
        [Test]
        public void SwitchedOffAndOnAndOff_StaysAtItsPlaceOnTheMount([Values] bool isDeck)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, mount.transform);
            CharacterMover rider = CreateMover(new(1f, 0.01f, 1f), deck.transform);
            GameObject one = isDeck ? deck.gameObject : rider.gameObject;
            Step();
            mount.MoveTo(new(0.5f, -4f, 0f), Quaternion.Euler(0f, 10f, 0f));
            Step(false);
            Vector3 place = Quaternion.Inverse(mount.Rotation) * (rider.Position - mount.Position);

            for (int i = 0; i < 2; i++)
            {
                one.SetActive(false);
                AssertSame(place, mount.transform.InverseTransformPoint(rider.transform.position), $"off for the {i + 1}. time");
                one.SetActive(true);
            }
        }

        /// <summary>A pool may keep all that it holds below an object that is off. The platform goes off, or on again, by its new parent alone.</summary>
        [Test]
        public void SetParent_IntoOrOutOfAPoolThatIsOff_LeavesItWhereItIs([Values] bool isInto, [Values] bool isPoolOnMount)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            GameObject pool = Create("Pool", isPoolOnMount ? mount.transform : null, 5f * Vector3.forward);
            MovingPlatform deck = CreatePlatform(8f * Vector3.up, mount.transform);
            CharacterMover rider = CreateMover(0.005f * Vector3.up, deck.transform);
            Step();

            if (!isInto)
            {
                pool.SetActive(true);
                deck.SetParent(pool.transform);
                Step();
                pool.SetActive(false);
            }

            mount.MoveTo(new(2f, -4f, 0f), Quaternion.Euler(0f, 90f, 0f));
            Step(false);
            Vector3 deckAt = deck.Position;
            Vector3 riderAt = isInto || isPoolOnMount ? deck.Position + (0.005f * Vector3.up) : rider.Position;
            deck.SetParent(isInto ? pool.transform : null);
            Assert.AreEqual(!isInto, deck.gameObject.activeInHierarchy, "setup");
            AssertSame(deckAt, deck.Position, "after it");
            pool.SetActive(true);
            AssertSame(deckAt, deck.Position, "on");
            AssertSame(riderAt, rider.Position, "who stands on it");
            Step();
            AssertSame(deckAt, deck.Position, "a tick later");
            AssertSame(deckAt, deck.transform.position, "drawn");
        }

        [Test]
        public void SetParent_OfAPlatformThatIsOff_LeavesItWhereItIs([Values] bool hasNewMount)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            MovingPlatform other = CreatePlatform(new(10f, -4f, 0f));
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, mount.transform);
            Step();
            mount.MoveTo(new(2f, -4f, 0f), Quaternion.Euler(0f, 90f, 0f));
            other.MoveTo(new(13f, -4f, 0f), Quaternion.Euler(0f, 45f, 0f));
            Step(false);
            Vector3 at = deck.Position;
            deck.gameObject.SetActive(false);
            deck.SetParent(hasNewMount ? other.transform : null);
            AssertSame(at, deck.Position, "off");
            deck.gameObject.SetActive(true);
            AssertSame(at, deck.Position, "on again");
            Step();
            AssertSame(at, deck.transform.position, "drawn");
        }

        /// <summary>
        /// All that a game may do between two ticks, in random order. Then something goes off, by a rule in the middle of a tick as well: it has to
        /// be where it was, seen from what it is still below of, off, on again and off again.
        /// </summary>
        [UnityTest]
        public IEnumerator SwitchedOffAfterAnything_IsWhereItWas([Values(0, 1, 2, 3)] int part)
        {
            float capture = Time.captureDeltaTime;
            Time.captureDeltaTime = 0.0071f;
            Driver driver = Create("Driver", null, Vector3.zero).AddComponent<Driver>();
            driver.gameObject.SetActive(true);
            int checks = 0;

            for (int seed = 100 * part; seed < (100 * part) + 50; seed++)
            {
                System.Random random = new(seed);
                bool isTurning = random.Next(3) > 0;
                MovingPlatform mount = CreatePlatform(Vector3.zero);
                MovingPlatform other = CreatePlatform(new(0f, 0f, 40f));
                Transform holder = Create("Holder", mount.transform, 4f * Vector3.up).transform;
                holder.gameObject.SetActive(true);
                MovingPlatform deck = CreatePlatform(Vector3.zero, holder);
                CharacterMover rider = CreateMover(new(1f, 0.01f, 1f), random.Next(3) switch { 0 => mount.transform, 1 => holder, _ => deck.transform });
                CharacterMover one = CreateMover(new(30f, 0f, 0f));
                CharacterMover two = CreateMover(new(30.85f, 0f, 0f));
                (PlatformState, PlatformState, CharacterState)? saved = null;
                string log = $"seed {seed}:";
                int ticks = 0;

                void Tick(bool isLast)
                {
                    log += isLast ? " drawn" : " undrawn";
                    ticks++;
                    mount.MoveTo(0.25f * ticks * Vector3.right, Quaternion.Euler(0f, isTurning ? 10f * ticks : 0f, 0f));

                    if (random.Next(3) > 0)
                    {
                        deck.MoveTo(new(0f, 4f, 0.2f * ticks), Quaternion.Euler(0f, isTurning ? 7f * ticks : 0f, 0f));
                    }

                    if (random.Next(3) == 0)
                    {
                        rider.AddImpulse(3f * Vector3.forward);
                    }

                    Step(isLast);
                }

                Tick(true);

                for (int left = random.Next(8); left > 0; left--)
                {
                    switch (random.Next(8))
                    {
                        case 0: case 1: Tick(false); break;
                        case 2: Tick(true); break;
                        case 3:
                            if (random.Next(2) == 0)
                            {
                                log += " frame";
                                yield return null;
                            }
                            else
                            {
                                log += " physics";
                                yield return new WaitForFixedUpdate();
                            }

                            break;
                        case 4:
                        {
                            bool isDone = false;
                            int before = random.Next(3);
                            driver.Tick = () =>
                            {
                                if (!isDone)
                                {
                                    log += " [";

                                    for (int i = 0; i < before; i++)
                                    {
                                        Tick(false);
                                    }

                                    Tick(true);
                                    log += "]";
                                }

                                isDone = true;
                            };

                            while (!isDone)
                            {
                                yield return null;
                            }

                            driver.Tick = null;
                            break;
                        }
                        case 5: log += " Teleport"; mount.Teleport(mount.Position + Vector3.forward, mount.Rotation); break;
                        case 6:
                        {
                            Transform to = random.Next(3) switch { 0 => null, 1 => other.transform, _ => holder };
                            log += $" SetParent {(to == null ? "none" : to.name)}";
                            saved = null;
                            deck.SetParent(to);
                            break;
                        }
                        default:
                            if (saved is var (first, second, third))
                            {
                                log += " restore";
                                mount.RestoreState(first);
                                deck.RestoreState(second);
                                rider.RestoreState(third);
                                saved = null;
                            }
                            else
                            {
                                log += " save";
                                saved = (mount.CaptureState(), deck.CaptureState(), rider.CaptureState());
                            }

                            break;
                    }
                }

                Transform[] all = { mount.transform, deck.transform, rider.transform };
                Transform gone = random.Next(4) switch { 0 => all[0], 1 => all[1], 2 => all[2], _ => holder };
                MovingPlatform above = gone.parent == null ? null : gone.parent.GetComponentInParent<MovingPlatform>();
                Vector3[] at = new Vector3[3];
                bool[] isGone = new bool[3];

                Vector3 GetPlace(Vector3 position, bool isDrawn)
                {
                    return above == null ? position : isDrawn ? above.transform.InverseTransformPoint(position)
                        : Quaternion.Inverse(above.Rotation) * (position - above.Position);
                }

                void SwitchOff()
                {
                    for (int i = 0; i < 3; i++)
                    {
                        isGone[i] = all[i].IsChildOf(gone);
                        at[i] = GetPlace(GetPosition(all[i]), false);
                    }

                    if (gone.TryGetComponent(out MovingPlatform platform) && random.Next(3) == 0)
                    {
                        log += " component first";
                        platform.enabled = false;
                    }

                    gone.gameObject.SetActive(false);
                }

                if (random.Next(4) == 0)
                {
                    bool isDue = true;
                    log += " by a rule:";

                    two.ContactRule = _ =>
                    {
                        if (isDue)
                        {
                            isDue = false;
                            SwitchOff();
                        }

                        return CharacterContact.Block;
                    };

                    one.Teleport(new(30f, 0f, 0f));
                    two.Teleport(new(30.81f, 0f, 0f));
                    one.AddImpulse(5f * Vector3.right);
                    Tick(random.Next(2) == 0);
                    Assert.IsFalse(isDue, "setup: nobody has met");

                }
                else
                {
                    SwitchOff();
                }

                for (int time = 1; time <= 2; time++)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (isGone[i])
                        {
                            checks++;
                            Assert.Less((GetPlace(all[i].position, true) - at[i]).magnitude, 2e-3f, $"{log}, {gone.name} off for the {time}. time: {i}");
                        }
                    }

                    gone.gameObject.SetActive(true);

                    for (int i = 0; i < 3; i++)
                    {
                        Assert.IsTrue(!isGone[i] || (GetPlace(GetPosition(all[i]), false) - at[i]).magnitude < 2e-3f, $"{log}, {gone.name} on again: {i}");
                    }

                    gone.gameObject.SetActive(false);
                }

                foreach (Component left in new Component[] { rider, deck, holder, mount, other, one, two })
                {
                    if (left != null)
                    {
                        Object.DestroyImmediate(left.gameObject);
                    }
                }
            }

            Time.captureDeltaTime = capture;
            Assert.Greater(checks, 100, "setup");
        }

        /// <summary>What the game writes counts for the tick after it, or for none. Either way that tick goes on from there, and it is off where that one ends.</summary>
        [Test]
        public void WrittenBetweenTwoTicks_ThenSwitchedOff_IsWhereTheLastOneEnds([Values] bool isCharacter, [Values] bool isMounted, [Values] bool isHolder)
        {
            MovingPlatform mount = CreatePlatform(4f * Vector3.down);
            Transform one = CreateHeld(mount, isCharacter, isMounted, out Transform holder);
            Step();
            Go(mount, one, 2, false);
            (isHolder ? holder : one).localPosition += 5f * Vector3.right;
            Go(mount, one, 2, false);
            Vector3 at = GetPosition(one);
            Vector3 place = Quaternion.Inverse(mount.Rotation) * (at - mount.Position);
            one.gameObject.SetActive(false);
            AssertSame(isMounted ? place : at, isMounted ? mount.transform.InverseTransformPoint(one.position) : one.position, "off");
            one.gameObject.SetActive(true);
            AssertSame(at, GetPosition(one), "on again");
        }

        /// <summary>
        /// Everything slides on in FixedUpdate. In between Unity draws it behind, and what is below another body beside its place. Before the tick,
        /// after it and in a frame, whoever is switched off and on again is where the last tick has brought it to, with what is on it.
        /// </summary>
        [UnityTest]
        public IEnumerator SwitchedOffAndOn_WhileDrawnSliding_IsWhereItWas([Values("deck", "top", "rider", "character")] string what, [Values("before", "after", "frame")] string when)
        {
            Application.targetFrameRate = FramesPerSecond;
            MovingPlatform mount = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, mount.transform);
            MovingPlatform top = CreatePlatform(4f * Vector3.up, deck.transform);
            CharacterMover rider = CreateMover(new(1f, 0.01f, 1f), deck.transform);
            CharacterMover alone = CreateMover(30f * Vector3.right);
            alone.IsDriven = true;
            Transform one = what switch { "deck" => deck.transform, "top" => top.transform, "rider" => rider.transform, _ => alone.transform };
            int ticks = 0;
            bool isDone = false;
            Vector3[] before = null;
            Vector3[] now = null;

            Vector3[] Look() => new[] { deck.Position, top.Position, rider.Position, alone.Position };

            void Toggle()
            {
                before = Look();
                one.gameObject.SetActive(false);
                one.gameObject.SetActive(true);
                now = Look();
                isDone = true;
            }

            GameObject go = Create("Driver", null, Vector3.zero);
            go.AddComponent<Driver>().Tick = () =>
            {
                if (isDone)
                {
                    return;
                }

                if (ticks == 9)
                {
                    if (when == "before")
                    {
                        Toggle();
                    }

                    return;
                }

                ticks++;

                // The last one at rest: it is still drawn sliding from the one before.
                float way = 0.12f * Mathf.Min(ticks, 8);
                mount.MoveTo(way * Vector3.right, Quaternion.Euler(0f, 15f * way, 0f));
                deck.MoveTo(new(0f, 4f, 0.5f * way), Quaternion.Euler(0f, 10f * way, 0f));
                top.MoveTo(new(-0.5f * way, 4f, 0f), Quaternion.identity);
                alone.MoveTo(new(30f, 0f, way), new Vector3(0.1f * way, 1f, 0f).normalized);
                Step();

                if (when == "after" && ticks == 9)
                {
                    Toggle();
                }
            };
            go.SetActive(true);

            for (int i = 0; i < 400 && !isDone; i++)
            {
                yield return null;

                if (when == "frame" && ticks == 8)
                {
                    Toggle();
                }
            }

            Assert.IsTrue(isDone, "setup");

            for (int i = 0; i < now.Length; i++)
            {
                AssertSame(before[i], now[i], new[] { "deck", "top", "rider", "character" }[i]);
            }
        }

        /// <summary>After a <c>WaitForFixedUpdate</c> the physics step has been made. What is moved then does not wait for the next one.</summary>
        [UnityTest]
        public IEnumerator TickAfterThePhysicsStep_ThenOneInFixedUpdate_GoOnFromEachOther()
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero);
            CharacterMover rider = CreateMover(new(0f, 0.01f, 0f));
            bool isDone = false;
            Step();
            yield return new WaitForFixedUpdate();
            deck.MoveTo(new(0f, 0f, 0.5f), Quaternion.identity);
            Step();
            GameObject go = Create("Driver", null, Vector3.zero);
            go.AddComponent<Driver>().Tick = () =>
            {
                if (!isDone)
                {
                    Step();
                }

                isDone = true;
            };
            go.SetActive(true);

            while (!isDone)
            {
                yield return null;
            }

            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0.5f, deck.Position.z, 1e-4f, "deck");
            Assert.AreEqual(0.5f, rider.Position.z, 1e-4f, "rider");
            Assert.AreEqual(0.5f, deck.transform.position.z, 1e-4f, "drawn");
        }

        /// <summary>A level that is loaded piece by piece may make its first lift then, and play a tick to bring it to where it begins.</summary>
        [UnityTest]
        public IEnumerator FirstOfAll_AfterThePhysicsStep_StandsAtTheEndOfItsTick([Values] bool isCharacter)
        {
            yield return new WaitForFixedUpdate();

            // As if nothing had been there since the game was started.
            foreach (MoverRunner runner in Object.FindObjectsByType<MoverRunner>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Object.DestroyImmediate(runner.gameObject);
            }

            Transform first = isCharacter ? CreateMover(Vector3.zero).transform : CreatePlatform(Vector3.zero).transform;

            if (isCharacter)
            {
                first.GetComponent<CharacterMover>().MoveInput = Vector3.right;
            }
            else
            {
                first.GetComponent<MovingPlatform>().MoveTo(0.5f * Vector3.right, Quaternion.identity);
            }

            Step();
            Vector3 at = GetPosition(first);
            Assert.Greater(at.x, 1e-3f, "setup: it has not moved");
            AssertSame(at, first.position, "drawn");
            AssertSame(at, first.GetComponent<Rigidbody>().position, "body");
        }

        /// <summary>Runs after everything that a game may be told to run last.</summary>
        [DefaultExecutionOrder(int.MaxValue - 1)]
        private sealed class LateDriver : MonoBehaviour
        {
            public System.Action Tick { get; set; }

            private void FixedUpdate() => Tick();
        }

        [UnityTest]
        public IEnumerator TickLateInFixedUpdate_IsStillLeftToThePhysicsStep()
        {
            MovingPlatform deck = CreatePlatform(Vector3.zero);
            float drawn = -1f;
            Step();
            yield return new WaitForFixedUpdate();
            GameObject go = Create("Driver", null, Vector3.zero);
            go.AddComponent<LateDriver>().Tick = () =>
            {
                if (drawn < 0f)
                {
                    deck.MoveTo(Vector3.forward, Quaternion.identity);
                    Step();
                    drawn = deck.transform.position.z;
                }
            };
            go.SetActive(true);

            while (drawn < 0f)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.AreEqual(0f, drawn, 1e-4f, "drawn before the physics step");
            Assert.AreEqual(1f, deck.Position.z, 1e-4f, "after it");
        }

        /// <summary>Where the game makes the physics steps itself, one after a <c>WaitForFixedUpdate</c> comes after the tick there.</summary>
        [UnityTest]
        public IEnumerator TickAfterWaitForFixedUpdate_IsLeftToThePhysicsStepOfTheGame()
        {
            SimulationMode mode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            MovingPlatform deck = CreatePlatform(Vector3.zero);
            CharacterMover rider = CreateMover(new(0f, 0.01f, 0f));
            Rigidbody body = deck.GetComponent<Rigidbody>();

            try
            {
                Step();

                for (int i = 1; i <= 3; i++)
                {
                    yield return new WaitForFixedUpdate();
                    deck.MoveTo(0.1f * i * Vector3.forward, Quaternion.identity);
                    Step();
                    float before = body.position.z;
                    Physics.Simulate(DeltaTime);
                    Assert.AreEqual(0.1f * (i - 1), before, 1e-4f, "before the physics step");
                    Assert.AreEqual(0.1f * i, body.position.z, 1e-4f, "after it");
                    Assert.AreEqual(0.1f * i, rider.Position.z, 1e-4f, "rider");
                }
            }
            finally
            {
                Physics.simulationMode = mode;
            }
        }

        /// <summary>The object stays on, so what is mounted on it goes on as well.</summary>
        [Test]
        public void ComponentThatIsOffAndOn_LeavesWhatIsMountedOnItAlone([Values] bool isMounted)
        {
            MovingPlatform mount = CreatePlatform(Vector3.zero);
            MovingPlatform deck = CreatePlatform(4f * Vector3.up, isMounted ? mount.transform : null);
            MovingPlatform top = CreatePlatform(4f * Vector3.up, deck.transform);
            Step();

            for (int i = 1; i <= 5; i++)
            {
                mount.MoveTo(new(0.1f * i, 0f, 0f), Quaternion.identity);
                deck.MoveTo(new(0f, 4f, 0.1f * i), Quaternion.Euler(0f, 3f * i, 0f));
                top.MoveTo(new(-0.1f * i, 4f, 0f), Quaternion.identity);
                Step(false);
            }

            Vector3 deckAt = deck.Position;
            Vector3 topAt = top.Position;
            deck.enabled = false;
            deck.enabled = true;
            Physics.SyncTransforms();
            AssertSame(deckAt, deck.Position, "deck");
            AssertSame(topAt, top.Position, "what is mounted on it");
            Step(false);
            AssertSame(deckAt, deck.Position, "deck, a tick later");
            AssertSame(topAt, top.Position, "what is mounted on it, a tick later");
        }
    }
}
