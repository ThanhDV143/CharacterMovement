using ThanhDV.CharacterMovement;
using UnityEngine;

/// <summary>
/// What hinders a character just now. The library knows no such names nor how long they last: here they are a few timers that
/// say what the mover may do. Put it on every character that can be hit.
/// </summary>
[RequireComponent(typeof(CharacterMover))]
public sealed class DemoStatus : MonoBehaviour
{
    /// <summary>The kinds of request in this game. A phase says which of them may end it.</summary>
    public const uint Skill = 1;
    public const uint Hit = 2;
    public const uint Stunning = 4;

    private CharacterMover mover;
    private float stunned;
    private float rooted;
    private float slowed;
    private float frozen;

    public bool CanUseSkills => stunned <= 0f && rooted <= 0f && frozen <= 0f;

    private void Awake()
    {
        mover = GetComponent<CharacterMover>();
    }

    private void FixedUpdate()
    {
        stunned -= Time.fixedDeltaTime;
        rooted -= Time.fixedDeltaTime;
        slowed -= Time.fixedDeltaTime;
        frozen -= Time.fixedDeltaTime;
        Apply();
    }

    private void Apply()
    {
        mover.CanJump = stunned <= 0f && rooted <= 0f;
        mover.Frozen = frozen > 0f;
    }

    /// <summary>What is left of the way it wants to walk.</summary>
    public Vector3 Hinder(Vector3 move)
    {
        return stunned > 0f || rooted > 0f ? Vector3.zero : slowed > 0f ? move * 0.5f : move;
    }

    /// <summary>Breaks off what the character is doing, if that can be broken off by a hit. Otherwise it does nothing.</summary>
    /// <returns>Whether it was knocked back.</returns>
    public bool KnockBack(Vector3 velocity)
    {
        if (!mover.TryCancelPhase(Hit))
        {
            return false;
        }

        mover.AddImpulse(velocity);
        return true;
    }

    /// <summary>A phase that cannot be broken off goes on, and the rest of the time counts afterwards.</summary>
    public void Stun(float seconds)
    {
        mover.TryCancelPhase(Stunning);
        stunned = Mathf.Max(stunned, seconds);
        Apply();
    }

    public void Root(float seconds)
    {
        rooted = Mathf.Max(rooted, seconds);
        Apply();
    }

    public void Slow(float seconds)
    {
        slowed = Mathf.Max(slowed, seconds);
    }

    public void Freeze(float seconds)
    {
        frozen = Mathf.Max(frozen, seconds);
        Apply();
    }

    public void Clear()
    {
        stunned = rooted = slowed = frozen = 0f;
        Apply();
    }

    public override string ToString()
    {
        return Show("stunned", stunned) + Show("rooted", rooted) + Show("slowed", slowed) + Show("frozen", frozen);

        static string Show(string status, float left) => left > 0f ? $"{status} {left:F1}   " : "";
    }
}
