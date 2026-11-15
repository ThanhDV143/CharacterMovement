using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    public class HarnessTests : PhysicsSceneTestBase
    {
        private static readonly Vector3 ProbeHalfExtents = Vector3.one * 0.1f;
        private readonly Collider[] hits = new Collider[4];

        private int CountAt(PhysicsScene scene, Vector3 point)
        {
            return scene.OverlapBox(point, ProbeHalfExtents, hits, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        [Test]
        public void Box_IsVisibleInLocalScene_AndInvisibleInDefaultScene()
        {
            CreateBox(Vector3.zero, Vector3.one);

            Assert.AreEqual(1, CountAt(PhysicsScene, Vector3.zero), "local scene must HIT");
            Assert.AreEqual(0, CountAt(Physics.defaultPhysicsScene, Vector3.zero), "default scene must MISS");
        }

        [Test]
        public void MovedBox_IsQueriedAtNewPosition_AfterSyncTransforms()
        {
            BoxCollider box = CreateBox(Vector3.zero, Vector3.one);
            Vector3 newPos = new(5f, 0f, 0f);

            box.transform.position = newPos;
            Physics.SyncTransforms();

            Assert.AreEqual(1, CountAt(PhysicsScene, newPos), "new position must HIT");
            Assert.AreEqual(0, CountAt(PhysicsScene, Vector3.zero), "old position must MISS");
        }
    }
}
