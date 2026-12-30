using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using ThanhDV.CharacterMovement;
using ThanhDV.CharacterMovement.Tests.Game;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>The scripts of the demo are what a game writes. This assembly and theirs only see what the package makes public.</summary>
public class ExampleTests : GameTestBase
{
    private CharacterMover CreatePlayer(Vector3 at)
    {
        CharacterMover mover = CreateMover(at);
        mover.gameObject.AddComponent<DemoStatus>();
        return mover;
    }

    private CharacterMover CreatePlayer<T>(Vector3 at, out T move) where T : Component
    {
        CharacterMover mover = CreatePlayer(at);
        move = mover.gameObject.AddComponent<T>();
        return mover;
    }

    /// <param name="bob">How high the animation goes up in between.</param>
    private static AnimationClip CreateClip(float bob)
    {
        AnimationClip clip = new();
        Keyframe[] height = Enumerable.Range(0, 13).Select(i => new Keyframe(0.05f * i, bob * Mathf.Sin(i * Mathf.PI / 12f))).ToArray();
        clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0f, 0.6f, 0f));
        clip.SetCurve("", typeof(Transform), "localPosition.y", new AnimationCurve(height));
        clip.SetCurve("", typeof(Transform), "localPosition.z", AnimationCurve.EaseInOut(0f, 0f, 0.6f, 1.2f));
        return clip;
    }

    [TearDown]
    public void ReleaseFrames()
    {
        Time.captureFramerate = 0;
    }

#if UNITY_2023_1_OR_NEWER
    private const AnimatorUpdateMode WithPhysics = AnimatorUpdateMode.Fixed;
#else
    private const AnimatorUpdateMode WithPhysics = AnimatorUpdateMode.AnimatePhysics;
#endif

    [UnityTest]
    public IEnumerator Attack_GoesAsFarAsItsAnimation([Values("flat", "slope", "steps")] string ground, [Values(0f, 0.03f)] float bob,
        [Values(AnimatorUpdateMode.Normal, WithPhysics)] AnimatorUpdateMode mode, [Values(20, 37, 144)] int frames)
    {
        Time.timeScale = 1f;
        CreateFloor();

        if (ground == "slope")
        {
            CreateBox(Quaternion.Euler(0f, 0f, 30f) * new Vector3(5f, -0.5f, 0f), new(20f, 1f, 10f), Quaternion.Euler(0f, 0f, 30f));
        }
        else if (ground == "steps")
        {
            CreateBox(new(5.5f, 0.1f, 0f), new(10f, 0.2f, 10f));
            CreateBox(new(5.8f, 0.2f, 0f), new(10f, 0.4f, 10f));
        }

        CharacterMover mover = CreatePlayer(ground == "slope" ? new(0f, 0.1f, 0f) : Vector3.zero);
        GameObject visual = new("Visual");
        visual.transform.SetParent(mover.transform, false);
        visual.AddComponent<Animator>().updateMode = mode;
        DemoAttack attack = visual.AddComponent<DemoAttack>();
        attack.Clip = CreateClip(bob);
        Time.captureFramerate = frames;
        yield return Run(10);

        Vector3 start = GetPlace(mover);
        Assert.IsTrue(attack.Begin(Vector3.right));
        int airborne = 0;
        int ticks = 0;
        yield return Run(50, null, _ =>
        {
            airborne += mover.IsGrounded ? 0 : 1;
            ticks += mover.ActivePhaseId != 0 ? 1 : 0;
        });
        Vector3 way = Vector3.ProjectOnPlane(GetPlace(mover) - start, Vector3.up);
        TestContext.WriteLine($"way {way.x * 1000f:F2} mm, airborne {airborne}, ticks {ticks}");
        AssertAreEqual(Vector3.right * 1.2f, way, bob > 0f ? 0.01f : 2e-3f, "way");
        Assert.AreEqual(PhaseEndReason.Canceled, mover.LastPhaseEnd.Reason, "is over");
        Assert.Zero(airborne, "ticks off the ground");
        Assert.AreEqual(Vector3.zero, mover.Velocity);
    }

    [UnityTest]
    public IEnumerator Attack_IsBrokenOffByAStunOnly()
    {
        CreateFloor();
        CharacterMover mover = CreatePlayer(Vector3.zero);
        GameObject visual = new("Visual");
        visual.transform.SetParent(mover.transform, false);
        visual.AddComponent<Animator>();
        DemoAttack attack = visual.AddComponent<DemoAttack>();
        attack.Clip = CreateClip(0f);
        DemoStatus status = mover.GetComponent<DemoStatus>();
        Time.timeScale = 1f;
        yield return Run(5);
        Assert.IsTrue(attack.Begin(Vector3.right));
        yield return Run(15);
        Assert.Greater(GetPlace(mover).x, 0.2f);
        Assert.IsFalse(status.KnockBack(Vector3.left * 5f));
        Assert.IsFalse(attack.Begin(Vector3.left), "nor by another attack");
        yield return Run(2);
        float place = GetPlace(mover).x;
        Assert.Greater(mover.Velocity.x, 1f, "goes on");
        status.Stun(1f);
        yield return Run(20);
        Assert.AreEqual(place, GetPlace(mover).x, 0.1f);
        Assert.AreEqual(0f, mover.Velocity.magnitude, 1e-3f);
    }

    /// <summary>Without the script nobody would end the phase.</summary>
    [UnityTest]
    public IEnumerator Phase_EndsWithItsScript([Values("attack", "climb")] string move)
    {
        CreateFloor();
        CreateBox(new(5f + Radius + 0.1f, 0.5f, 0f), new(10f, 1f, 10f));
        CharacterMover mover = CreatePlayer(Vector3.zero, out DemoClimb climb);
        GameObject visual = new("Visual");
        visual.transform.SetParent(mover.transform, false);
        visual.AddComponent<Animator>();
        DemoAttack attack = visual.AddComponent<DemoAttack>();
        attack.Clip = CreateClip(0f);
        yield return Run(2);
        Assert.IsTrue(move == "attack" ? attack.Begin(Vector3.left) : climb.Begin(Vector3.right));
        yield return Run(8);
        Assert.AreNotEqual(0, mover.ActivePhaseId, "setup");

        if (move == "attack")
        {
            visual.SetActive(false);
        }
        else
        {
            climb.enabled = false;
        }

        Assert.AreEqual(0, mover.ActivePhaseId);
        yield return Run(30);
        Assert.IsTrue(mover.IsGrounded);
    }

    [UnityTest]
    public IEnumerator Climb_EndsOnTop([Values(50, 100)] int rate, [Values(0.5f, 1f, 1.5f)] float height, [Values(0.02f, 0.3f)] float gap)
    {
        Time.fixedDeltaTime = 1f / rate;
        CreateFloor();
        CreateBox(new(5f + Radius + gap, 0.5f * height, 0f), new(10f, height, 10f));
        CharacterMover mover = CreatePlayer(Vector3.zero, out DemoClimb climb);
        yield return Run(2);
        Assert.IsTrue(climb.Begin(Vector3.right));
        yield return Run(rate, null, tick =>
        {
            Vector3 place = GetPlace(mover);

            if (climb.IsClimbing)
            {
                Assert.AreEqual(0f, place.z, 1e-3f);
                Assert.Zero(mover.Contacts.Length, $"tick {tick}: the path is free");
            }
        });
        Assert.IsFalse(climb.IsClimbing);
        Assert.IsNull(climb.StoppedBy);
        Assert.IsTrue(mover.IsGrounded);
        AssertAreEqual(new(gap + 2f * Radius, height, 0f), GetPlace(mover), 0.01f, "end");
    }

    [UnityTest]
    public IEnumerator Climb_StopsBelowALowCeiling([Values(50, 100)] int rate)
    {
        Time.fixedDeltaTime = 1f / rate;
        CreateFloor();
        BoxCollider box = CreateBox(new(5f + Radius + 0.1f, 0.5f, 0f), new(10f, 1f, 10f));
        BoxCollider ceiling = CreateBox(new(0f, 3.25f, 0f), new(30f, 1f, 10f));
        CharacterMover mover = CreatePlayer(Vector3.zero, out DemoClimb climb);
        CapsuleCollider capsule = mover.GetComponent<CapsuleCollider>();
        float deepest = 0f;
        float highest = 0f;
        yield return Run(2);
        Assert.IsTrue(climb.Begin(Vector3.right));
        yield return Run(rate, null, _ =>
        {
            highest = Mathf.Max(highest, GetPlace(mover).y);

            foreach (BoxCollider other in new[] { box, ceiling })
            {
                Vector3 position = mover.GetComponent<Rigidbody>().position;
                deepest = Physics.ComputePenetration(capsule, position, Quaternion.identity, other, other.transform.position, Quaternion.identity, out Vector3 _, out float depth)
                    ? Mathf.Max(deepest, depth) : deepest;
            }
        });
        Assert.AreEqual(ceiling, climb.StoppedBy);
        Assert.AreEqual(2.75f - Height, highest, 0.01f, "got up to the ceiling");
        Assert.Less(deepest, 2e-3f, "overlap");
        Assert.IsFalse(climb.IsClimbing);
        Assert.IsTrue(mover.IsGrounded);
        Assert.AreEqual(0f, GetPlace(mover).y, 0.01f, "fell back");
    }

    /// <summary>Along x, beside the character at z. The other one is how far that is away from it.</summary>
    private Func<Vector3, float> CreateWall(string wall)
    {
        const float first = Radius + 0.01f;

        switch (wall)
        {
            case "flat":
                CreateBox(new(0f, 10f, first + 0.5f), new(40f, 20f, 1f));
                return place => first - Radius - place.z;
            case "bulging":
                CapsuleCollider round = CreateBox(new(0f, 10f, first + 5f), Vector3.one).gameObject.AddComponent<CapsuleCollider>();
                Object.DestroyImmediate(round.GetComponent<BoxCollider>());
                round.radius = 5f;
                round.height = 40f;
                return place => new Vector2(place.x, place.z - first - 5f).magnitude - 5f - Radius;
            case "hollow":
                for (int i = 0; i < 72; i++)
                {
                    Quaternion turn = Quaternion.Euler(0f, i * 5f, 0f);
                    CreateBox(new Vector3(0f, 10f, first - 5f) + turn * Vector3.forward * 5.5f, new(0.6f, 20f, 1f), turn);
                }

                return place => 5f - Radius - new Vector2(place.x, place.z - first + 5f).magnitude;
            case "bent":
                // Upright, then from x = 2 leaning as the next one: the gap stays, the middle has to go farther away.
                CreateBox(new(-18f, 10f, first + 0.5f), new(40f, 20f, 1f));
                Func<Vector3, float> getLeaningGap = CreateLeaningWall(first, 22f);
                return place => place.x < 2f ? first - Radius - place.z : getLeaningGap(place);
            default:
                return CreateLeaningWall(first, 0f);
        }
    }

    private Func<Vector3, float> CreateLeaningWall(float first, float x)
    {
        Quaternion lean = Quaternion.Euler(-10f, 0f, 0f);
        Vector3 back = lean * Vector3.forward;
        Vector3 middle = new(0f, 5f + 0.5f * Height, 0f);
        float spine = (0.5f * Height - Radius) * Mathf.Abs(back.y);
        CreateBox(middle + back * (first + spine + 0.5f) + Vector3.right * x, new(40f, 40f, 1f), lean);
        return place => first - Radius - Vector3.Dot(place + Vector3.up * (0.5f * Height) - middle, back);
    }

    [UnityTest]
    public IEnumerator WallRun_FollowsTheWall([Values("flat", "bulging", "hollow", "leaning", "bent")] string wall, [Values(50, 100)] int rate)
    {
        Time.fixedDeltaTime = 1f / rate;
        Func<Vector3, float> getGap = CreateWall(wall);
        CharacterMover mover = CreatePlayer(Vector3.up * 5f, out DemoWallRun run);
        mover.Gravity = Vector3.zero;
        float way = 0f;
        float gap = 0f;
        float nearest = float.PositiveInfinity;
        float height = 0f;
        float inward = float.NegativeInfinity;
        int touched = 0;
        Vector3 last = default;
        int ticks = 0;
        yield return Run(rate + 20, tick =>
        {
            if (!run.IsRunning && ticks == 0 && run.Begin(Vector3.right))
            {
                last = GetPlace(mover);
                height = last.y;
            }

            if (tick < 5 && !run.IsRunning)
            {
                mover.AddAcceleration(Vector3.forward * 50f);
            }
        }, tick =>
        {
            if (!run.IsRunning && (ticks == 0 || mover.LastPhaseEnd.Reason != PhaseEndReason.Elapsed || ticks == rate))
            {
                return;
            }

            ticks++;
            Vector3 step = GetPlace(mover) - last;
            inward = Mathf.Max(inward, -Vector3.Dot(step, GetAway(getGap, last)) / step.magnitude);
            way += step.magnitude;
            touched += mover.Contacts.ToArray().Length > 0 ? 1 : 0;
            Assert.IsFalse(IsInWall(mover), $"tick {tick}");
            last = GetPlace(mover);
            gap = Mathf.Max(gap, getGap(last));
            nearest = Mathf.Min(nearest, getGap(last));
            Assert.AreEqual(height, last.y, 2e-3f, $"tick {tick}");
        });
        TestContext.WriteLine($"way {way:F3} m in {ticks} ticks, gap {gap * 1000f:F1} mm, height {(last.y - height) * 1000f:F1} mm, inward {Mathf.Asin(inward) * Mathf.Rad2Deg:F3} deg, touched {touched} ticks");
        Assert.AreEqual(PhaseEndReason.Elapsed, mover.LastPhaseEnd.Reason);
        Assert.AreEqual(rate, ticks);
        Assert.GreaterOrEqual(way, 7.9f);
        Assert.LessOrEqual(gap, 0.015f);

        // Never into a flat wall, not even where it stops it. Round one, no more than the wall turns in a tick: going straight in a tick, it must turn half that much to keep away.
        if (wall != "hollow")
        {
            // At the bend the faces meet where the gap is zero: 5 mm away, the leaning one is a tenth of a millimetre farther.
            if (wall != "bent")
            {
                Assert.LessOrEqual(inward, wall == "bulging" ? 8f / rate / (5f + Radius) : 1e-5f);
            }

            Assert.AreEqual(0, touched);
        }

        // The hollow one is made of boxes, with corners up to 5 mm farther out. Into them it is not, see above.
        Assert.Greater(nearest, wall == "hollow" ? -7e-3f : -2e-3f);
    }

    /// <summary>More than half a millimetre into anything but itself.</summary>
    private static bool IsInWall(CharacterMover mover)
    {
        Vector3 feet = mover.GetComponent<Rigidbody>().position;
        return Physics.OverlapCapsule(feet + Vector3.up * Radius, feet + Vector3.up * (Height - Radius), Radius - 5e-4f)
            .Any(c => c.gameObject != mover.gameObject);
    }

    /// <summary>Straight away from the wall.</summary>
    private static Vector3 GetAway(Func<Vector3, float> getGap, Vector3 place)
    {
        const float delta = 1e-3f;
        Vector3 away = default;

        for (int i = 0; i < 3; i++)
        {
            Vector3 aside = default;
            aside[i] = delta;
            away[i] = getGap(place + aside) - getGap(place - aside);
        }

        return away.normalized;
    }

    /// <summary>Where the wall ends, and where another one stands across.</summary>
    [UnityTest]
    public IEnumerator WallRun_EndsWithTheWall([Values] bool isAcross, [Values(50, 100)] int rate)
    {
        Time.fixedDeltaTime = 1f / rate;
        const float end = 4f;
        CreateBox(new(isAcross ? 0f : end - 20f, 10f, Radius + 0.01f + 0.5f), new(40f, 20f, 1f));
        BoxCollider across = isAcross ? CreateBox(new(end + Radius + 0.5f, 10f, 0f), new(1f, 20f, 10f)) : null;
        CharacterMover mover = CreatePlayer(Vector3.up * 5f, out DemoWallRun run);
        mover.Gravity = Vector3.zero;
        int reached = 0;
        int ended = 0;
        yield return Run(rate, tick =>
        {
            if (!run.IsRunning && mover.LastPhaseEnd.Id == 0)
            {
                run.Begin(Vector3.right);
            }

            if (tick < 5 && !run.IsRunning)
            {
                mover.AddAcceleration(Vector3.forward * 50f);
            }

            // The script runs after this one.
            ended = ended == 0 && mover.LastPhaseEnd.Id != 0 ? tick : ended;
        }, tick =>
        {
            bool isThere = isAcross ? mover.Contacts.ToArray().Any(c => c.Collider == across) : GetPlace(mover).x > end + 0.05f;
            reached = reached == 0 && isThere ? tick : reached;
        });
        TestContext.WriteLine($"reached in tick {reached}, ended before tick {ended}");
        Assert.Greater(reached, 0);
        Assert.AreEqual(PhaseEndReason.Canceled, mover.LastPhaseEnd.Reason);
        Assert.That(ended - 1, Is.InRange(reached, reached + 1));
    }

    [UnityTest]
    public IEnumerator WallRun_JumpsOff([Values(false, true)] bool hasGravity)
    {
        CreateWall("flat");
        CharacterMover mover = CreatePlayer(Vector3.up * 5f, out DemoWallRun run);
        Vector3 gravity = mover.Gravity;
        mover.Gravity = Vector3.zero;
        mover.MoveSpeed = 8f;
        bool hasJumped = false;
        yield return Run(40, tick =>
        {
            if (tick < 5 && !run.IsRunning)
            {
                mover.AddAcceleration(Vector3.forward * 50f);
            }

            if (tick > 5)
            {
                mover.MoveInput = Vector3.right;
            }

            if (!run.IsRunning && !hasJumped)
            {
                run.Begin(Vector3.right);
            }
            else if (tick == 30)
            {
                mover.Gravity = hasGravity ? gravity : Vector3.zero;
                hasJumped = run.JumpOff();
                Assert.IsTrue(hasJumped);
            }
        }, tick =>
        {
            if (tick == 30)
            {
                // Besides what steering brakes in this tick.
                Vector3 expected = new(8f, 6f - (hasGravity ? 20f * Time.fixedDeltaTime : 0f), -4f);
                TestContext.WriteLine($"{mover.Velocity:F3}");
                AssertAreEqual(expected, mover.Velocity, 0.1f, "velocity");
            }
        });
        Assert.Less(GetPlace(mover).z, -0.3f, "is away from the wall");
    }

    [UnityTest]
    public IEnumerator Crouch_GetsUpWhenThereIsRoom()
    {
        CreateFloor();
        CreateBox(new(3f, 2.2f, 0f), new(2f, 2f, 10f));
        CharacterMover mover = CreatePlayer(Vector3.zero, out DemoCrouch crouch);
        crouch.enabled = true;
        bool wasBelow = false;
        yield return Run(120, tick =>
        {
            mover.MoveInput = Vector3.right;
            crouch.IsWanted = GetPlace(mover).x < 2.5f;
        }, tick =>
        {
            float x = GetPlace(mover).x;

            if (x is > 2.6f and < 4f)
            {
                wasBelow = true;
                Assert.IsTrue(crouch.IsLow, "cannot get up below it");
            }

            Assert.AreEqual(0.005f, GetPlace(mover).y, 1e-3f, $"tick {tick}");
        });
        Assert.IsTrue(wasBelow);
        Assert.IsFalse(crouch.IsLow);
    }
}
