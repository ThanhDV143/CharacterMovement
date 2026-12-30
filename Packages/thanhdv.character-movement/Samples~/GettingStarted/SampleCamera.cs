using UnityEngine;

/// <summary>Looks at the character from always the same side, above it. It does not turn with it.</summary>
public sealed class SampleCamera : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private Vector3 offset = new(0f, 5f, -8f);

    private void LateUpdate()
    {
        transform.position = target.position + offset;
        transform.LookAt(target.position + Vector3.up);
    }
}
