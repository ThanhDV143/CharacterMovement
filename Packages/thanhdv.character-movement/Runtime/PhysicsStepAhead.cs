using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Knows whether a physics step still comes for what is moved in the current FixedUpdate. After a <c>WaitForFixedUpdate</c> or in an
    /// <c>OnTriggerEnter</c> Unity has made its own: what was left to it then would only be moved after the next tick has begun. It runs after
    /// whatever the game ticks from, also from a script that is told to run last.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(int.MaxValue)]
    internal sealed class PhysicsStepAhead : MonoBehaviour
    {
        private static PhysicsStepAhead instance;
        private static float lastFixedUpdate = -1f;

        /// <summary>From the start of the game on, as the first platform or character of all may come after the physics step.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Prepare()
        {
            if (instance == null)
            {
                GameObject go = new("CharacterMover.PhysicsStepAhead") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                instance = go.AddComponent<PhysicsStepAhead>();
            }
        }

        /// <summary>Where the game makes the physics steps itself, only the game knows. Then it is taken to make one.</summary>
        internal static bool IsToCome(PhysicsScene world)
        {
            return Time.inFixedTimeStep && !(IsMadeByUnity(world) && Time.fixedTime.Equals(lastFixedUpdate));
        }

        internal static bool IsMadeByUnity(PhysicsScene world)
        {
            return Physics.simulationMode == SimulationMode.FixedUpdate && world == Physics.defaultPhysicsScene;
        }

        private void OnEnable()
        {
            lastFixedUpdate = -1f;
        }

        private void FixedUpdate()
        {
            lastFixedUpdate = Time.fixedTime;
        }
    }
}
