using System.Collections.Generic;
using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>
/// The player of another computer, where that one decides where it is. Here it does what another character of this scene does, as
/// late as over a network, and some messages get lost. The game chooses what it is for others: solid, then it is in their way and
/// pushes them, with or without taking along who stands on it, or only to be seen, then they go through it.
/// </summary>
[RequireComponent(typeof(MovingPlatform))]
public sealed class DemoRemotePlayer : MonoBehaviour
{
    private const int TicksPerMessage = 3;
    private const int MessagesPerLoss = 10;

    [field: SerializeField] public CharacterMover Source { get; set; }
    [field: SerializeField] public Vector3 Offset { get; set; }
    [field: SerializeField] public bool IsSolid { get; set; } = true;
    [field: SerializeField] public bool CarriesRiders { get; set; }

    [Tooltip("In seconds. Long enough that a lost message is not missed.")]
    [SerializeField] private float delay = 0.2f;

    [Tooltip("In metres. What goes farther from one message to the next has not walked there.")]
    [SerializeField] private float maxStep = 2f;

    private readonly List<(int tick, Vector3 position, Quaternion rotation)> messages = new();
    private MovingPlatform platform;
    private int tick;

    private void Start()
    {
        platform = GetComponent<MovingPlatform>();
        platform.CarriesRiders = CarriesRiders;

        foreach (Collider solid in GetComponentsInChildren<Collider>())
        {
            solid.enabled = IsSolid;
        }
    }

    private void FixedUpdate()
    {
        tick++;

        if (tick % TicksPerMessage == 1 && tick / TicksPerMessage % MessagesPerLoss != MessagesPerLoss - 1)
        {
            messages.Add((tick, Source.Position + Offset, Source.Rotation));
        }

        // Between the last one that is old enough and the next.
        float shown = tick - delay / Time.fixedDeltaTime;
        bool isFirst = false;

        while (messages.Count > 1 && messages[1].tick <= shown)
        {
            isFirst |= (messages[1].position - messages[0].position).magnitude > maxStep;
            messages.RemoveAt(0);
        }

        if (messages.Count == 0)
        {
            return;
        }

        (int from, Vector3 position, Quaternion rotation) = messages[0];

        if (isFirst)
        {
            platform.Teleport(position, rotation);
        }

        if (messages.Count > 1 && (messages[1].position - position).magnitude <= maxStep)
        {
            float share = Mathf.Clamp01((shown - from) / (messages[1].tick - from));
            position = Vector3.Lerp(position, messages[1].position, share);
            rotation = Quaternion.Slerp(rotation, messages[1].rotation, share);
        }

        platform.MoveTo(position, rotation);
    }
}
