using System;
using System.Collections;
using NUnit.Framework;
using ThanhDV.CharacterMovement;
using ThanhDV.CharacterMovement.Tests.Game;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>The parts of the demo that show what a game does with a network.</summary>
public class NetworkExampleTests : GameTestBase
{
    [DefaultExecutionOrder(1000)]
    private sealed class Watcher : MonoBehaviour
    {
        public Action Frame;
        private void LateUpdate() => Frame?.Invoke();
    }

    [TearDown]
    public void ReleaseFrames()
    {
        Time.captureFramerate = 0;
    }

    /// <summary>
    /// The character is where the server says at once. What is drawn goes on from where it was: from one picture to the next it goes as
    /// far as the character would have gone and a share of the mistake, and no more.
    /// </summary>
    [UnityTest]
    public IEnumerator ACorrection_IsNotSeenAsAJump([Values("stands", "walks", "on a turning deck", "several", "turned", "turn refused")] string way, [Values(37, 144)] int frames)
    {
        Time.timeScale = 1f;
        Time.captureFramerate = frames;
        CreateFloor();
        CharacterMover mover = CreateMover(Vector3.zero);
        MovingPlatform deck = null;

        if (way == "on a turning deck")
        {
            deck = CreateBox(new(0f, 1f, 0f), new(12f, 1f, 12f)).gameObject.AddComponent<MovingPlatform>();
            mover.Teleport(Origin + new Vector3(3f, 1.5f, 0f));
        }
        else if (way == "turn refused")
        {
            CreateBox(new(Radius + 0.55f, 2f, 0f), new(1f, 4f, 20f));
            CreateBox(new(-Radius - 0.55f, 2f, 0f), new(1f, 4f, 20f));
        }

        GameObject child = new("Smoothed");
        child.transform.SetParent(mover.transform, false);
        DemoSmoothing smoothing = child.AddComponent<DemoSmoothing>();
        Vector3 tilted = new Vector3(0.5f, 1f, 0f).normalized;
        Vector3 mistake = Vector3.forward * (way == "several" ? 0.25f : 0.5f);
        float tilt = way == "turned" ? Vector3.Angle(Vector3.up, tilted) : 0f;
        Vector3 last = Vector3.zero;
        Quaternion lastTurn = Quaternion.identity;
        Quaternion lastDeck = Quaternion.identity;
        float greatest = 0f, greatestTurn = 0f;
        int current = 0;

        Track(new GameObject("Watcher")).AddComponent<Watcher>().Frame = () =>
        {
            Vector3 place = child.transform.position;
            Quaternion turned = deck == null ? Quaternion.identity : deck.transform.rotation * Quaternion.Inverse(lastDeck);

            // After it has come to rest, or walks evenly.
            if (current > 15)
            {
                Vector3 axis = deck == null ? Vector3.zero : deck.transform.position;
                Vector3 step = place - (axis + turned * (last - axis));
                greatest = Mathf.Max(greatest, way == "walks" ? Mathf.Abs(step.z) : step.magnitude);
                greatestTurn = Mathf.Max(greatestTurn, Quaternion.Angle(lastTurn, child.transform.rotation));
            }

            last = place;
            lastTurn = child.transform.rotation;
            lastDeck = deck == null ? Quaternion.identity : deck.transform.rotation;
        };

        yield return Run(90, tick =>
        {
            current = tick;
            mover.MoveInput = way == "walks" ? Vector3.right : Vector3.zero;
            mover.DesiredUp = way == "turn refused" || (way == "turned" && tick <= 20) ? tilted : Vector3.up;

            if (deck != null)
            {
                deck.MoveTo(Origin + Vector3.up, Quaternion.Euler(0f, tick * 1.2f, 0f));
            }

            if (tick != 20 && !(way == "several" && tick is 23 or 26 or 29))
            {
                return;
            }

            Assert.AreEqual(way == "turned" ? tilt : 0f, Vector3.Angle(Vector3.up, mover.Up), 0.1f, "setup");
            CharacterState state = mover.CaptureState();
            Vector3 before = mover.Position;
            state.Simulation.Motor.Position += mistake;

            if (way == "turned")
            {
                state.Simulation.Motor.Up = Vector3.up;
                state.Rotation = Quaternion.identity;
            }

            // As if the server had told. Where the center is told, the feet are somewhere else once it stands upright.
            smoothing.BeginCorrection();
            mover.RestoreState(state, mover.Support);
            smoothing.EndCorrection();
            mistake = way == "turned" ? mover.Position - before : mistake;
            AssertAreEqual(mistake, mover.Position - before, 1e-4f, "is there at once");
        });

        float left = Vector3.Distance(child.transform.position, mover.transform.position);
        float share = 1f - Mathf.Exp(-1f / frames / 0.1f);

        // While the mistakes come faster than they go away, they add up.
        float whole = mistake.magnitude * (way == "several" ? 3f : 1f);
        TestContext.WriteLine($"greatest step {greatest * 1000f:F1} mm of {whole * 1000f:F0}, turn {greatestTurn:F2} of {tilt:F1} deg, left {left * 1000f:F2} mm, share {share:F3}");
        Assert.Less(greatest, whole * share + 6e-3f);
        Assert.Greater(greatest, 0.3f * mistake.magnitude * share, "is seen at all");
        Assert.Less(greatestTurn, tilt * share + 0.5f);
        Assert.Less(left, 2e-3f, "is there in the end");
        Assert.Less(Quaternion.Angle(child.transform.rotation, mover.transform.rotation), 0.1f);
        Assert.AreEqual(way == "turn refused" ? TurnResult.Blocked : TurnResult.Unchanged, mover.LastTurn);
    }

    private DemoRemotePlayer CreateRemote(CharacterMover source, Vector3 offset, bool isSolid, bool carries)
    {
        GameObject go = Track(new GameObject("Remote"));
        go.SetActive(false);
        go.transform.position = source.transform.position + offset;
        CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
        capsule.height = Height;
        capsule.radius = Radius;
        capsule.center = new(0f, 0.5f * Height, 0f);
        DemoRemotePlayer remote = go.AddComponent<DemoRemotePlayer>();
        remote.Source = source;
        remote.Offset = offset;
        remote.IsSolid = isSolid;
        remote.CarriesRiders = carries;
        go.SetActive(true);
        Physics.SyncTransforms();
        return remote;
    }

    /// <summary>It walks evenly although messages are missing, and is for others what the game has chosen.</summary>
    [UnityTest]
    public IEnumerator ARemotePlayer_GoesWhereItsSourceWent([Values("solid", "carries", "seen")] string kind)
    {
        CreateFloor();
        CharacterMover source = CreateMover(new(0f, 0f, 20f));
        Vector3 offset = Vector3.back * 20f;
        DemoRemotePlayer remote = CreateRemote(source, offset, kind != "seen", kind == "carries");
        Rigidbody body = remote.GetComponent<Rigidbody>();
        CharacterMover onTheWay = CreateMover(new(3f, 0f, 0.1f));
        CharacterMover onTop = CreateMover(new(0f, Height + 0.005f, 0f));
        Vector3 last = default;
        float greatest = 0f, least = float.PositiveInfinity;
        float height = 0f;
        yield return Run(130, tick => source.MoveInput = tick > 20 ? Vector3.right : Vector3.zero, tick =>
        {
            float step = (body.position - last).magnitude;

            if (tick > 45)
            {
                greatest = Mathf.Max(greatest, step);
                least = Mathf.Min(least, step);
            }

            if (tick == 20)
            {
                height = GetPlace(onTop).y;
            }

            last = body.position;
        });
        TestContext.WriteLine($"steps {least * 1000f:F2} to {greatest * 1000f:F2} mm, in the way {GetPlace(onTheWay):F2}, on top {GetPlace(onTop):F2}, remote {body.position - Origin:F2}");
        float tickLength = Time.fixedDeltaTime;
        Assert.AreEqual(4f * tickLength, greatest, 1e-3f);
        Assert.AreEqual(4f * tickLength, least, 1e-3f);
        Assert.AreEqual((source.Position + offset).x - 0.8f, body.position.x, 4f * tickLength + 0.01f, "as late as it shall be");
        Assert.AreEqual(kind == "seen" ? 0f : Height, height, 0.02f);
        Assert.AreEqual(kind == "seen", Mathf.Abs(GetPlace(onTheWay).z - 0.1f) < 1e-3f, "goes through");
        Assert.AreEqual(kind == "carries", GetPlace(onTop).x > 5f, "takes along");
    }

    [UnityTest]
    public IEnumerator ARemotePlayer_WhoseSourceIsTeleported_DoesNotSlideOver()
    {
        CreateFloor();
        CharacterMover source = CreateMover(new(0f, 0f, 20f));
        DemoRemotePlayer remote = CreateRemote(source, Vector3.back * 20f, true, false);
        CharacterMover between = CreateMover(new(5f, 0f, 0f));
        yield return Run(40, tick =>
        {
            if (tick == 10)
            {
                source.Teleport(Origin + new Vector3(10f, 0f, 20f));
            }
        });
        AssertAreEqual(new(10f, 0f, 0f), remote.GetComponent<Rigidbody>().position - Origin, 0.02f, "is there");
        AssertAreEqual(new(5f, 0f, 0f), GetPlace(between), 0.02f, "was not pushed");
    }
}
