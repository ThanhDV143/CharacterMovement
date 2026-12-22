using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ThanhDV.CharacterMovement.Tests.Game
{
    /// <summary>For tests that use the package as a game does: this assembly does not see what is internal.</summary>
    public abstract class GameTestBase
    {
        protected const float Radius = 0.4f;
        protected const float Height = 1.8f;
        protected const uint Any = uint.MaxValue;
        protected static readonly Vector3 Origin = new(-60f, 0f, 60f);
        private readonly List<GameObject> created = new();
        private float fixedDeltaTime;

        [DefaultExecutionOrder(-1000)]
        private sealed class Driver : MonoBehaviour
        {
            public Action Tick;
            private void FixedUpdate() => Tick?.Invoke();
        }

        [SetUp]
        public void KeepTime()
        {
            fixedDeltaTime = Time.fixedDeltaTime;
            Time.timeScale = 10f;
        }

        [TearDown]
        public void CleanUp()
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = fixedDeltaTime;
            created.Where(go => go != null).ToList().ForEach(Object.DestroyImmediate);
            created.Clear();
        }

        protected GameObject Track(GameObject go)
        {
            created.Add(go);
            return go;
        }

        protected BoxCollider CreateBox(Vector3 center, Vector3 size, Quaternion? rotation = null, Transform parent = null)
        {
            GameObject go = Track(new GameObject("Box"));
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(Origin + center, rotation ?? Quaternion.identity);
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            Physics.SyncTransforms();
            return box;
        }

        protected BoxCollider CreateFloor()
        {
            return CreateBox(Vector3.down * 0.5f, new(200f, 1f, 200f));
        }

        /// <param name="at">Of its feet.</param>
        protected CharacterMover CreateMover(Vector3 at)
        {
            GameObject go = Track(new GameObject("Mover"));
            go.SetActive(false);
            go.transform.position = Origin + at;
            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = Height;
            capsule.radius = Radius;
            capsule.center = new(0f, 0.5f * Height, 0f);
            CharacterMover mover = go.AddComponent<CharacterMover>();
            go.SetActive(true);
            Physics.SyncTransforms();
            return mover;
        }

        protected static Vector3 GetPlace(CharacterMover mover)
        {
            return mover.GetComponent<Rigidbody>().position - Origin;
        }

        protected static int BeginPhase(CharacterMover mover, in VelocityPhase phase)
        {
            Assert.IsTrue(mover.TryBeginPhase(phase, Any, out int id));
            return id;
        }

        /// <summary>At this speed until it is replaced.</summary>
        protected static int Drive(CharacterMover mover, Vector3 velocity, GravityMode gravityMode = GravityMode.Apply)
        {
            return BeginPhase(mover, new VelocityPhase(velocity, velocity.magnitude, float.PositiveInfinity, 0f, gravityMode, EntryVelocity.Keep, false, Any));
        }

        /// <param name="tick">Called before each tick with its number, from 1.</param>
        /// <param name="after">The same after it.</param>
        protected IEnumerator Run(int ticks, Action<int> tick = null, Action<int> after = null)
        {
            Driver driver = Track(new GameObject("Driver")).AddComponent<Driver>();
            yield return new WaitForFixedUpdate();
            int count = 0;
            driver.Tick = () => tick?.Invoke(++count);

            if (tick == null)
            {
                driver.Tick = () => count++;
            }

            while (count < ticks)
            {
                int before = count;
                yield return new WaitForFixedUpdate();

                if (count > before)
                {
                    after?.Invoke(count);
                }
            }

            Object.DestroyImmediate(driver.gameObject);
        }

        protected static void AssertAreEqual(Vector3 expected, Vector3 actual, float tolerance, string message)
        {
            Assert.LessOrEqual(Vector3.Distance(expected, actual), tolerance, $"{message}: {actual:F5} instead of {expected:F5}");
        }
    }
}
