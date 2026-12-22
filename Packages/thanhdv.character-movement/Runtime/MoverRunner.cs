using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// With a FixedUpdate of their own, other scripts or a physics step could run while some have moved and others have not. Late,
    /// so that what scripts say in their FixedUpdate counts at once.
    /// </summary>
    [DefaultExecutionOrder(500)]
    internal sealed class MoverRunner : MonoBehaviour
    {
        private void FixedUpdate()
        {
            if (MovementRunner.AutoSimulate)
            {
                MovementRunner.Step(Time.fixedDeltaTime);
            }
        }
    }
}
