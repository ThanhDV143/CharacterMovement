using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests
{
    public abstract class PhysicsSceneTestBase
    {
        private static int sceneCounter;

        protected Scene Scene { get; private set; }
        protected PhysicsScene PhysicsScene { get; private set; }

        [SetUp]
        public void CreatePhysicsScene()
        {
            Scene = SceneManager.CreateScene($"PhysicsFixture_{sceneCounter++}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            PhysicsScene = Scene.GetPhysicsScene();
        }

        [UnityTearDown]
        public IEnumerator UnloadPhysicsScene()
        {
            if (Scene.IsValid())
            {
                yield return SceneManager.UnloadSceneAsync(Scene);
            }
        }

        /// <summary>
        /// What a game may add as wind: it pulls the velocity towards its own and never slows a character that is faster. One that
        /// stands holds still while the speed of the wind times the response stays below GroundDeceleration.
        /// </summary>
        protected static Vector3 GetWindAcceleration(Vector3 velocity, Vector3 wind, float response, float deltaTime)
        {
            Vector3 direction = wind.normalized;
            float missing = Mathf.Max(0f, wind.magnitude - Vector3.Dot(velocity, direction));
            return direction * (missing * (1f - Mathf.Exp(-response * deltaTime)) / deltaTime);
        }

        protected BoxCollider CreateBox(Vector3 center, Vector3 size, Quaternion? rotation = null)
        {
            GameObject go = new("Box");
            SceneManager.MoveGameObjectToScene(go, Scene);
            go.transform.SetPositionAndRotation(center, rotation ?? Quaternion.identity);

            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;

            Physics.SyncTransforms();
            return box;
        }
    }
}
