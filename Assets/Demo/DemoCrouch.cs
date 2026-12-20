using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>Left Control: crouches as long as it is held, and then until there is room to get up.</summary>
[RequireComponent(typeof(CharacterMover))]
public sealed class DemoCrouch : MonoBehaviour
{
    [SerializeField] private Transform visual;
    [SerializeField] private float height = 1.8f;
    [SerializeField] private float lowHeight = 1f;

    private CharacterMover mover;
    private Vector3 visualScale;
    private Vector3 visualPlace;

    public bool IsWanted { get; set; }
    public bool IsLow { get; private set; }

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();

        if (visual != null)
        {
            visualScale = visual.localScale;
            visualPlace = visual.localPosition;
        }
    }

    private void Update()
    {
        IsWanted = Input.GetKey(KeyCode.LeftControl);
    }

    private void FixedUpdate()
    {
        if (IsWanted == IsLow || !mover.TrySetHeight(IsWanted ? lowHeight : height))
        {
            return;
        }

        IsLow = IsWanted;

        if (visual != null)
        {
            float share = IsLow ? lowHeight / height : 1f;
            visual.localScale = Vector3.Scale(visualScale, new(1f, share, 1f));
            visual.localPosition = visualPlace * share;
        }
    }
}
