using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests
{
    /// <summary>Platforms and their riders as components, in the physics scene that Unity simulates.</summary>
    public class MovingPlatformTests
    {
        private static readonly Vector3 Origin = new(300f, 0f, -300f);
        private readonly List<GameObject> created = new();
        private PlayableGraph graph;

        [DefaultExecutionOrder(-1000)]
        private sealed class EarlyDriver : Driver
        {
        }

        [DefaultExecutionOrder(1000)]
        private sealed class LateDriver : Driver
        {
        }

        private class Driver : MonoBehaviour
        {
            public Action Tick;
            public Action Frame;
            private void FixedUpdate() => Tick?.Invoke();
            private void LateUpdate() => Frame?.Invoke();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            // What was read would be a little less each time in Unity 6.
            Time.fixedDeltaTime = 0.02f;

            if (graph.IsValid())
            {
                graph.Destroy();
            }

            foreach (GameObject go in created)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            created.Clear();
        }

        /// <summary>A floor whose top is at the height of the place.</summary>
        private MovingPlatform CreatePlatform(Vector3 at, Vector3 size, Transform parent = null)
        {
            GameObject go = new("Platform");
            created.Add(go);
            go.transform.SetParent(parent, false);
            go.transform.position = Origin + at;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.center = Vector3.down * size.y * 0.5f;
            return go.AddComponent<MovingPlatform>();
        }

        private CharacterMover CreateMover(Vector3 at)
        {
            GameObject go = new("Mover");
            created.Add(go);
            go.SetActive(false);
            go.transform.position = Origin + at;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.center = new(0f, 0.9f, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            Physics.SyncTransforms();
            return mover;
        }

        private T CreateDriver<T>() where T : Driver
        {
            GameObject go = new("Driver");
            created.Add(go);
            return go.AddComponent<T>();
        }

        private static IEnumerator WaitTicks(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static Vector3 GetPlace(Rigidbody platform, Rigidbody rider)
        {
            return Quaternion.Inverse(platform.rotation) * (rider.position - platform.position);
        }

        private static Vector3 GetDrawnPlace(Transform platform, Transform rider)
        {
            return Quaternion.Inverse(platform.rotation) * (rider.position - platform.position);
        }

        /// <summary>
        /// Between two ticks both are drawn on a straight way, while the platform turns. So the rider is drawn a little inside of its arc.
        /// </summary>
        /// <param name="from">How the platform was turned before the last tick.</param>
        /// <param name="to">And after it.</param>
        private static Vector3 GetPlaceToDraw(Vector3 place, Quaternion from, Quaternion to)
        {
            float share = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
            Vector3 way = Vector3.Lerp(from * place, to * place, share);
            return Quaternion.Inverse(Quaternion.Slerp(from, to, share)) * way;
        }

        /// <summary>Watches a rider that stands still on its platform, in every tick and in every frame.</summary>
        private IEnumerator AssertStaysInPlace(MovingPlatform platform, CharacterMover mover, int ticks, float tolerance, Action<int> tick)
        {
            Rigidbody below = platform.GetComponent<Rigidbody>();
            Rigidbody body = mover.GetComponent<Rigidbody>();
            yield return WaitTicks(3);
            Vector3 place = GetPlace(below, body);
            float drift = 0f, drawnDrift = 0f;
            int count = 0, frames = 0, airborne = 0;
            Quaternion from = default;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () =>
            {
                from = below.rotation;
                drift = Mathf.Max(drift, Vector3.Distance(place, GetPlace(below, body)));
                airborne += mover.IsGrounded ? 0 : 1;
                tick(++count);
            };
            driver.Frame = () =>
            {
                if (count > 0)
                {
                    Vector3 expected = GetPlaceToDraw(place, from, below.rotation);
                    drawnDrift = Mathf.Max(drawnDrift, Vector3.Distance(expected, GetDrawnPlace(platform.transform, mover.transform)));
                    frames++;
                }
            };

            while (count < ticks)
            {
                yield return null;
            }

            driver.Tick = driver.Frame = null;
            TestContext.WriteLine($"drift {drift * 1000f:F3} mm, drawn {drawnDrift * 1000f:F3} mm in {frames} frames");
            Assert.Zero(airborne, "ticks off the ground");
            Assert.Less(drift, tolerance, "place on the platform");
            Assert.Greater(frames, 0, "setup");
            Assert.Less(drawnDrift, tolerance, "drawn place on the platform");
            Assert.Less(mover.Velocity.magnitude, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Rider_StaysInPlace([Values("along", "lift", "turn", "all")] string way, [Values(30, 50, 120)] int rate)
        {
            Time.fixedDeltaTime = 1f / rate;
            Time.timeScale = 10f;
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            CharacterMover mover = CreateMover(new(3f, 0f, 0f));
            bool isAll = way == "all";
            float turn = way == "turn" || isAll ? 90f : 0f;

            yield return AssertStaysInPlace(platform, mover, 10 * rate, 1e-3f, tick =>
            {
                float time = (float)tick / rate;
                Vector3 moved = Vector3.zero;
                moved.x = way == "along" || isAll ? 10f * time : 0f;
                moved.y = way == "lift" || isAll ? 1.5f - Mathf.Abs(3f * Mathf.Repeat(time, 1f) - 1.5f) : 0f;
                platform.MoveTo(Origin + moved, Quaternion.Euler(0f, turn * time, 0f));
            });

            Assert.AreEqual(turn, mover.PlatformTurnSpeed, 0.1f);

            if (way == "along")
            {
                TestAssert.AreEqual(Vector3.right * 10f, mover.PlatformVelocity, "platform velocity", 0.01f);
            }
        }

        /// <summary>Rounding is coarse there, and must not add up.</summary>
        [UnityTest]
        public IEnumerator Rider_StaysInPlace_FarFromTheOrigin()
        {
            Time.timeScale = 10f;
            Vector3 far = new(3000f, 0f, -3000f);
            MovingPlatform platform = CreatePlatform(far - Origin, new(12f, 1f, 12f));
            CharacterMover mover = CreateMover(far - Origin + Vector3.right * 3f);

            yield return AssertStaysInPlace(platform, mover, 500, 1e-3f, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                platform.MoveTo(far + Vector3.right * (7f * time), Quaternion.Euler(0f, 70f * time, 0f));
            });
        }

        /// <summary>The place where the round bottom touches stays, however the platform leans.</summary>
        [UnityTest]
        public IEnumerator Rider_StaysInPlace_OnARockingPlatform()
        {
            Time.timeScale = 10f;
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            CharacterMover mover = CreateMover(new(3f, 0f, 1f));
            Rigidbody body = mover.GetComponent<Rigidbody>();
            Vector3 place = default;
            float drift = 0f;
            int count = 0, airborne = 0;
            yield return WaitTicks(3);
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () =>
            {
                Vector3 now = Quaternion.Inverse(platform.GetComponent<Rigidbody>().rotation) * (body.position + Vector3.up * 0.4f - Origin);
                place = count == 0 ? now : place;
                drift = Mathf.Max(drift, Vector3.Distance(place, now));
                airborne += mover.IsGrounded ? 0 : 1;
                float time = ++count * Time.fixedDeltaTime;
                platform.MoveTo(Origin, Quaternion.Euler(12f * Mathf.Sin(time * 1.3f), 0f, 15f * Mathf.Sin(time * 2f)));
            };

            while (count < 500)
            {
                yield return null;
            }

            driver.Tick = null;
            TestContext.WriteLine($"drift {drift * 1000f:F3} mm");
            Assert.Zero(airborne, "ticks off the ground");
            Assert.Less(drift, 5e-3f);
        }

        [UnityTest]
        public IEnumerator Rider_StaysInPlace_WhoeverMovesThePlatform([Values("early", "late", "animator", "legacy")] string kind, [Values(30, 50, 120)] int rate)
        {
            Time.fixedDeltaTime = 1f / rate;
            Time.timeScale = 3f;
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            CharacterMover mover = CreateMover(new(3f, 0f, 0f));
            float time = 0f;

            if (kind == "early" || kind == "late")
            {
                Driver driver = kind == "early" ? CreateDriver<EarlyDriver>() : CreateDriver<LateDriver>();
                driver.Tick = () =>
                {
                    time += Time.fixedDeltaTime;
                    platform.MoveTo(Origin + Vector3.right * (5f * time), Quaternion.Euler(0f, 60f * time, 0f));
                };
            }
            else
            {
                GameObject source = new("Source");
                created.Add(source);
                source.transform.position = Origin;
                Animate(source, kind == "legacy");
                platform.Source = source.transform;
            }

            Vector3 from = mover.transform.position;
            Quaternion before = Quaternion.identity;
            yield return AssertStaysInPlace(platform, mover, 2 * rate, 1e-3f, _ => before = platform.CaptureState().Rotation);
            Assert.Greater(Vector3.Distance(from, mover.transform.position), 5f);

            // 5 m and 60 degrees per second, however unevenly they are played.
            Rigidbody body = platform.GetComponent<Rigidbody>();
            float way = body.position.x - Origin.x;
            Assert.Greater(way, 5f);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 12f * way, 0f), body.rotation), 0.1f, "turned as far as it has moved");
            Quaternion turned = platform.CaptureState().Rotation * Quaternion.Inverse(before);
            Assert.AreEqual(2f * Mathf.Atan(turned.y / turned.w) * Mathf.Rad2Deg * rate, mover.PlatformTurnSpeed, 0.05f);

            // Unity 6 plays an Animation unevenly, now and then by many degrees in one tick.
            if (kind != "legacy")
            {
                Assert.AreEqual(60f, mover.PlatformTurnSpeed, 0.5f);
            }
        }

#if UNITY_2023_1_OR_NEWER
        private const AnimatorUpdateMode WithPhysics = AnimatorUpdateMode.Fixed;
#else
        private const AnimatorUpdateMode WithPhysics = AnimatorUpdateMode.AnimatePhysics;
#endif

        private void Animate(GameObject source, bool isLegacy)
        {
            AnimationClip clip = new() { legacy = isLegacy };
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0f, Origin.x, 10f, Origin.x + 50f));
            clip.SetCurve("", typeof(Transform), "localPosition.y", AnimationCurve.Constant(0f, 10f, 0f));
            clip.SetCurve("", typeof(Transform), "localPosition.z", AnimationCurve.Constant(0f, 10f, Origin.z));
            clip.SetCurve("", typeof(Transform), "localEulerAngles.y", AnimationCurve.Linear(0f, 0f, 10f, 600f));

            if (isLegacy)
            {
                Animation animation = source.AddComponent<Animation>();
                animation.animatePhysics = true;
                animation.cullingType = AnimationCullingType.AlwaysAnimate;
                animation.AddClip(clip, "move");
                animation.Play("move");
                return;
            }

            Animator animator = source.AddComponent<Animator>();
            animator.updateMode = WithPhysics;
            AnimationPlayableUtilities.PlayClip(animator, clip, out graph);
        }

        /// <summary>The upper platform starts before or after the lower one, and stands on it or moves there.</summary>
        [UnityTest]
        public IEnumerator Rider_StaysInPlace_OnAPlatformOnAPlatform([Values] bool isDriven, [Values] bool lowerIsLast)
        {
            Time.timeScale = 5f;
            MovingPlatform lower = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            MovingPlatform upper = CreatePlatform(new(3f, 0.3f, 0f), new(3f, 0.3f, 3f), lower.transform);

            if (lowerIsLast)
            {
                lower.enabled = false;
                lower.enabled = true;
            }

            CharacterMover mover = CreateMover(new(3.5f, 0.3f, 0f));
            Rigidbody below = lower.GetComponent<Rigidbody>();
            Rigidbody above = upper.GetComponent<Rigidbody>();
            float apart = 0f;

            yield return AssertStaysInPlace(upper, mover, 500, 2e-3f, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                Vector3 expected = isDriven && tick > 1 ? new Vector3(3f, 0.3f, Mathf.Sin(time - Time.fixedDeltaTime)) : new Vector3(3f, 0.3f, 0f);
                apart = Mathf.Max(apart, Vector3.Distance(expected, GetPlace(below, above)));
                lower.MoveTo(Origin + Vector3.right * (10f * time), Quaternion.Euler(0f, 45f * time, 0f));

                if (isDriven)
                {
                    upper.MoveTo(new(3f, 0.3f, Mathf.Sin(time)), Quaternion.Euler(0f, 30f * time, 0f));
                }
            });

            Assert.Less(apart, 1e-3f, "place of the upper platform on the lower one");
        }

        /// <summary>Walls on the lower platform move along with whoever stands on the upper one.</summary>
        [UnityTest]
        public IEnumerator WallsOfTheLowerPlatform_MoveAlong([Values(1f, -1f)] float direction)
        {
            MovingPlatform lower = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            BoxCollider front = lower.gameObject.AddComponent<BoxCollider>();
            BoxCollider back = lower.gameObject.AddComponent<BoxCollider>();
            front.size = back.size = new(0.1f, 3f, 4f);
            front.center = new(0.5f, 1.5f, 0f);
            back.center = new(-0.5f, 1.5f, 0f);
            MovingPlatform upper = CreatePlatform(new(0f, 0.1f, 0f), new(0.8f, 0.1f, 3f), lower.transform);
            CharacterMover mover = CreateMover(new(0f, 0.1f, 0f));
            int crushed = 0;

            yield return AssertStaysInPlace(upper, mover, 50, 1e-3f, tick =>
            {
                crushed += mover.LastResult.Crushed ? 1 : 0;
                lower.MoveTo(Origin + Vector3.right * (direction * 30f * tick * Time.fixedDeltaTime), Quaternion.identity);
            });

            Assert.Zero(crushed);
        }

        /// <summary>The upper platform slides along on the lower one, so walls of that one stop its rider.</summary>
        [UnityTest]
        public IEnumerator WallOfTheLowerPlatform_StopsTheRider_OfAnUpperOneThatSlides([Values(2f, 25f)] float speed)
        {
            MovingPlatform lower = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            BoxCollider wall = lower.gameObject.AddComponent<BoxCollider>();
            wall.size = new(0.1f, 3f, 4f);
            wall.center = new(1f, 1.5f, 0f);
            MovingPlatform upper = CreatePlatform(new(0f, 0.1f, 0f), new(8f, 0.1f, 3f), lower.transform);
            CharacterMover mover = CreateMover(new(0f, 0.1f, 0f));
            yield return WaitTicks(3);
            float moved = 0f;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () =>
            {
                moved = Mathf.Min(moved + speed * Time.fixedDeltaTime, 3f);
                upper.MoveTo(new(moved, 0.1f, 0f), Quaternion.identity);
            };
            yield return WaitTicks(Mathf.CeilToInt(3f / (speed * Time.fixedDeltaTime)) + 2);

            // 0.95 m less the radius and the skin.
            Assert.AreEqual(0.545f, mover.GetComponent<Rigidbody>().position.x - Origin.x, 2e-3f);
            Assert.IsTrue(mover.IsGrounded);
        }

        [UnityTest]
        public IEnumerator DisabledPlatform_StaysOnItsMount()
        {
            MovingPlatform lower = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            MovingPlatform upper = CreatePlatform(new(3f, 0.2f, 0f), new(3f, 0.2f, 3f), lower.transform);
            CharacterMover mover = CreateMover(new(3f, 0.2f, 0f));
            upper.enabled = false;

            yield return AssertStaysInPlace(upper, mover, 50, 1e-3f, tick =>
            {
                upper.MoveTo(Vector3.up * 5f, Quaternion.identity);
                lower.MoveTo(Origin + Vector3.right * (10f * tick * Time.fixedDeltaTime), Quaternion.identity);
            });

            Assert.Less(Vector3.Distance(new(3f, 0.2f, 0f), GetPlace(lower.GetComponent<Rigidbody>(), upper.GetComponent<Rigidbody>())), 1e-3f);
        }

        [UnityTest]
        public IEnumerator Source_OfAMountedPlatform_MovesWithTheMount_OnlyBelowIt([Values] bool isBelow)
        {
            MovingPlatform lower = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            MovingPlatform upper = CreatePlatform(new(1f, 0.2f, 0f), new(3f, 0.2f, 3f), lower.transform);
            GameObject source = new("Source");
            created.Add(source);
            source.transform.position = Origin + new Vector3(2f, 0.2f, 0f);
            source.transform.SetParent(isBelow ? lower.transform : null, true);
            upper.Source = source.transform;
            int count = 0;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () => lower.MoveTo(Origin + Vector3.right * (5f * Mathf.Min(++count, 10) * Time.fixedDeltaTime), Quaternion.identity);

            yield return WaitTicks(8);
            float x = upper.GetComponent<Rigidbody>().position.x - Origin.x;
            Assert.AreEqual(isBelow ? 2f + 5f * count * Time.fixedDeltaTime : 2f, x, 1e-3f);
            yield return WaitTicks(10);
            TestAssert.AreEqual(source.transform.position, upper.GetComponent<Rigidbody>().position, "where the source is", 1e-3f);
        }

        [UnityTest]
        public IEnumerator MountedPlatform_ChangesItsMount_WithTheObjectInBetween()
        {
            MovingPlatform a = CreatePlatform(Vector3.zero, new(4f, 1f, 4f));
            MovingPlatform b = CreatePlatform(new(10f, 0f, 0f), new(4f, 1f, 4f));
            GameObject group = new("Group");
            created.Add(group);
            group.transform.SetParent(a.transform, false);
            MovingPlatform upper = CreatePlatform(new(0f, 0.3f, 0f), new(1f, 0.3f, 1f), group.transform);
            yield return WaitTicks(3);

            group.transform.SetParent(b.transform, true);
            a.MoveTo(Origin + Vector3.right * 0.2f, Quaternion.identity);
            yield return WaitTicks(1);
            Assert.AreEqual(0f, upper.GetComponent<Rigidbody>().position.x - Origin.x, 1e-3f);

            b.MoveTo(Origin + Vector3.right * 10.3f, Quaternion.identity);
            yield return WaitTicks(1);
            Assert.AreEqual(0.3f, upper.GetComponent<Rigidbody>().position.x - Origin.x, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Seam_BetweenPlatformsThatMoveAlike_IsCrossed()
        {
            MovingPlatform left = CreatePlatform(new(-3f, 0f, 0f), new(6f, 1f, 6f));
            MovingPlatform right = CreatePlatform(new(3f, 0f, 0f), new(6f, 1f, 6f));
            CharacterMover mover = CreateMover(new(-2f, 0f, 0f));
            Rigidbody body = mover.GetComponent<Rigidbody>();
            yield return WaitTicks(3);
            Collider support = null;
            int count = 0, changes = 0, airborne = 0;
            float slowest = float.MaxValue, fastest = 0f, last = 0f;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () =>
            {
                float walked = body.position.x - Origin.x - 5f * count * Time.fixedDeltaTime;

                if (count > 10)
                {
                    slowest = Mathf.Min(slowest, (walked - last) / Time.fixedDeltaTime);
                    fastest = Mathf.Max(fastest, (walked - last) / Time.fixedDeltaTime);
                }

                last = walked;
                airborne += mover.IsGrounded ? 0 : 1;
                changes += support != null && mover.LastResult.Support != support ? 1 : 0;
                support = mover.LastResult.Support;
                count++;
                Vector3 moved = Vector3.right * (5f * count * Time.fixedDeltaTime);
                left.MoveTo(Origin + new Vector3(-3f, 0f, 0f) + moved, Quaternion.identity);
                right.MoveTo(Origin + new Vector3(3f, 0f, 0f) + moved, Quaternion.identity);
                mover.MoveInput = Vector3.right;
            };

            while (count < 60)
            {
                yield return null;
            }

            driver.Tick = null;
            Assert.AreSame(right.GetComponent<Collider>(), support);
            Assert.AreEqual(1, changes);
            Assert.Zero(airborne);
            Assert.AreEqual(4f, slowest, 0.02f);
            Assert.AreEqual(4f, fastest, 0.02f);
        }

        [UnityTest]
        public IEnumerator Teleport_LeavesTheRider([Values] bool isMounted, [Values] bool goesOn)
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(6f, 1f, 6f));
            MovingPlatform carrier = isMounted ? CreatePlatform(new(0f, 0.2f, 0f), new(2f, 0.2f, 2f), platform.transform) : platform;
            CharacterMover mover = CreateMover(isMounted ? new(0f, 0.2f, 0f) : Vector3.zero);
            yield return WaitTicks(3);
            Assert.IsTrue(mover.IsGrounded, "setup");
            Vector3 place = mover.transform.position;

            platform.MoveTo(Origin + Vector3.right, Quaternion.identity);
            platform.Teleport(Origin + Vector3.right * 50f, Quaternion.Euler(0f, 90f, 0f));

            if (goesOn)
            {
                platform.MoveTo(Origin + new Vector3(50f, 0f, 0.2f), Quaternion.Euler(0f, 95f, 0f));
                yield return WaitTicks(3);
                Vector3 pulled = mover.GetComponent<Rigidbody>().position - place;
                Assert.Less(new Vector2(pulled.x, pulled.z).magnitude, 1e-3f);
                Assert.IsFalse(mover.IsGrounded);
                yield break;
            }

            yield return null;
            TestAssert.AreEqual(Origin + new Vector3(50f, isMounted ? 0.2f : 0f, 0f), carrier.transform.position, "drawn platform", 1e-3f);
            yield return WaitTicks(5);

            TestAssert.AreEqual(Origin + new Vector3(50f, isMounted ? 0.2f : 0f, 0f), carrier.GetComponent<Rigidbody>().position, "platform", 1e-3f);
            Assert.IsFalse(mover.IsGrounded);
            Vector3 moved = mover.transform.position - place;
            Assert.Less(new Vector2(moved.x, moved.z).magnitude, 1e-3f);
            Assert.Less(moved.y, 0f);
        }

        [UnityTest]
        public IEnumerator PlatformThatIsGone_LetsTheRiderGoOn([Values("disabled", "inactive", "destroyed")] string way)
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(6f, 1f, 6f));
            CharacterMover mover = CreateMover(Vector3.zero);
            float time = 0f;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () =>
            {
                time += Time.fixedDeltaTime;
                platform.MoveTo(Origin + Vector3.right * time, Quaternion.identity);
            };
            yield return WaitTicks(10);
            Assert.IsTrue(mover.IsGrounded, "setup");
            driver.Tick = null;

            switch (way)
            {
                case "disabled": platform.enabled = false; break;
                case "inactive": platform.gameObject.SetActive(false); break;
                default: Object.DestroyImmediate(platform.gameObject); break;
            }

            yield return WaitTicks(1);
            float x = mover.GetComponent<Rigidbody>().position.x;
            yield return WaitTicks(5);

            Assert.AreEqual(way == "disabled", mover.IsGrounded);

            // A platform that is only no platform any more is ground that stands still.
            float way5 = way == "disabled" ? 0f : 5f * Time.fixedDeltaTime;
            Assert.AreEqual(x + way5, mover.GetComponent<Rigidbody>().position.x, 1e-4f);
            Assert.AreEqual(Vector3.zero, mover.PlatformVelocity);
        }

        [UnityTest]
        public IEnumerator JumpFromAPlatform_KeepsItsVelocity_UnlessThatIsSwitchedOff([Values] bool isKept)
        {
            MovingPlatform platform = CreatePlatform(Vector3.zero, new(40f, 1f, 6f));
            CharacterMover mover = CreateMover(Vector3.zero);
            JsonUtility.FromJsonOverwrite($"{{\"locomotionSettings\":{{\"KeepPlatformVelocity\":{(isKept ? "true" : "false")}}}}}", mover);
            int count = 0;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () => platform.MoveTo(Origin + Vector3.right * (5f * ++count * Time.fixedDeltaTime), Quaternion.identity);
            yield return WaitTicks(10);
            mover.Jump();
            yield return WaitTicks(1);
            Assert.IsTrue(mover.LastResult.Jumped);
            yield return WaitTicks(1);
            Assert.IsFalse(mover.IsGrounded);
            Assert.AreEqual(isKept ? 5f : 0f, mover.Velocity.x, 1e-3f);
        }

        [UnityTest]
        public IEnumerator MovingPlatforms_MakeNoGarbage()
        {
            MovingPlatform lower = CreatePlatform(Vector3.zero, new(12f, 1f, 12f));
            MovingPlatform upper = CreatePlatform(new(3f, 0.3f, 0f), new(3f, 0.3f, 3f), lower.transform);
            CreateMover(new(3.5f, 0.3f, 0f));
            CreateMover(new(-3f, 0f, 0f)).MoveInput = Vector3.forward * 0.1f;
            float time = 0f;
            Driver driver = CreateDriver<EarlyDriver>();
            driver.Tick = () =>
            {
                time += Time.fixedDeltaTime;
                lower.MoveTo(Origin + Vector3.right * time, Quaternion.Euler(0f, 500f * time, 0f));
                upper.MoveTo(new(3f, 0.3f, Mathf.Sin(time)), Quaternion.Euler(0f, -50f * time, 0f));
            };
            yield return WaitTicks(20);
            MonoBehaviour runner = (MonoBehaviour)Object.FindObjectOfType(typeof(MoverRunner));
            System.Reflection.MethodInfo method = typeof(MoverRunner).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Action tick = (Action)method.CreateDelegate(typeof(Action), runner);
            tick();

            Assert.That(() =>
            {
                driver.Tick();
                tick();
            }, new NUnit.Framework.Constraints.NotConstraint(new AllocatingGCMemoryConstraint()));
        }
    }
}
