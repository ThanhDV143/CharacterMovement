using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ThanhDV.CharacterMovement.Tests.Game
{
    /// <summary>What the character tells about what was in its way.</summary>
    public class ContactsTests : GameTestBase
    {
        private static string Describe(CharacterMover mover)
        {
            return $"{mover.Contacts.Length} contacts: " + string.Join(", ", mover.Contacts.ToArray().Select(c => $"{c.Collider.name} {c.Collider.GetInstanceID()} {c.Normal:F4}"));
        }

        /// <summary>These and no others, each once.</summary>
        private static void AssertContacts(CharacterMover mover, string message, float degrees, params (Collider Collider, Vector3 Normal)[] expected)
        {
            MovementContact[] contacts = mover.Contacts.ToArray();

            foreach ((Collider collider, Vector3 normal) in expected)
            {
                Assert.AreEqual(1, contacts.Count(c => c.Collider == collider && Vector3.Angle(c.Normal, normal) <= degrees),
                    $"{message}, {collider.name} {collider.GetInstanceID()} with {normal:F4}: {Describe(mover)}");
            }

            Assert.AreEqual(expected.Length, contacts.Length, $"{message}: {Describe(mover)}");
        }

        [UnityTest]
        public IEnumerator Corner_IsTwoContacts([Values(false, true)] bool walks, [Values(0f, 90f, 210f)] float yaw)
        {
            CreateFloor();
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            BoxCollider right = CreateBox(turn * new Vector3(2f, 1.5f, 0f), new(1f, 3f, 10f), turn);
            BoxCollider front = CreateBox(turn * new Vector3(0f, 1.5f, 2f), new(10f, 3f, 1f), turn);
            CharacterMover mover = CreateMover(Vector3.zero);
            Vector3 way = turn * new Vector3(1f, 0f, 1f).normalized;

            yield return Run(60, tick =>
            {
                if (tick == 1 && walks)
                {
                    mover.MoveInput = way;
                }
                else if (tick == 1)
                {
                    Drive(mover, way * 8f);
                }
            }, tick =>
            {
                if (tick < 5)
                {
                    AssertContacts(mover, $"tick {tick}", 0f);
                }
                else if (tick > 40)
                {
                    AssertContacts(mover, $"tick {tick}", 1f, (right, turn * Vector3.left), (front, turn * Vector3.back));
                }
            });
        }

        [UnityTest]
        public IEnumerator Ceiling_IsToldInTheTickThatMeetsIt()
        {
            CreateFloor();
            BoxCollider ceiling = CreateBox(new(0f, 2.8f, 0f), new(10f, 1f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);
            int told = 0;
            yield return Run(60, tick =>
            {
                if (tick == 5)
                {
                    mover.Jump();
                }
            }, tick =>
            {
                if (mover.Contacts.Length > 0)
                {
                    told++;
                    AssertContacts(mover, $"tick {tick}", 1f, (ceiling, Vector3.down));
                    Assert.AreEqual(Height + 0.5f, GetPlace(mover).y + Height, 0.02f, "head");
                }
            });
            Assert.AreEqual(1, told, "ticks");
        }

        [UnityTest]
        public IEnumerator WhatItWalksOn_IsNone([Values("flat", "slope", "stairs", "down the stairs", "jumps", "moving", "turning")] string ground)
        {
            Transform floor = CreateFloor().transform;
            float speed = 4f;
            MovingPlatform platform = null;

            if (ground == "slope")
            {
                CreateBox(Quaternion.Euler(0f, 0f, 30f) * new Vector3(5f, -0.5f, 0f), new(20f, 1f, 10f), Quaternion.Euler(0f, 0f, 30f));
            }
            else if (ground.Contains("stairs"))
            {
                for (int i = 1; i < 20; i++)
                {
                    CreateBox(new(0.8f + 0.3f * i + 5f, 0.1f * i, 0f), new(10f, 0.2f * i, 6f));
                }
            }
            else if (ground is "moving" or "turning")
            {
                floor.gameObject.SetActive(false);
                platform = CreateFloor().gameObject.AddComponent<MovingPlatform>();
            }

            CharacterMover mover = CreateMover(ground == "down the stairs" ? new(8f, 3.8f, 0f) : Vector3.zero);
            yield return Run(80, tick =>
            {
                mover.MoveSpeed = speed;
                mover.MoveInput = tick < 10 ? Vector3.zero : ground == "down the stairs" ? Vector3.left : Vector3.right;

                if (ground == "jumps" && tick % 10 == 0)
                {
                    mover.Jump();
                }

                if (platform != null)
                {
                    float time = tick * Time.fixedDeltaTime;
                    platform.MoveTo(Origin + new Vector3(0f, -0.5f, ground == "moving" ? 5f * time : 0f), Quaternion.Euler(0f, ground == "moving" ? 0f : 90f * time, 0f));
                }
            }, tick => Assert.Zero(mover.Contacts.Length, $"tick {tick} at {GetPlace(mover):F3}, {Describe(mover)}"));
            Assert.Greater(Mathf.Abs(GetPlace(mover).x - (ground == "down the stairs" ? 8f : 0f)), 2f, "has walked");
        }

        /// <summary>With its real normal, although it counts as an upright wall.</summary>
        [UnityTest]
        public IEnumerator SteepSlope_IsToldAsItIs([Values(60f, 75f, 90f, 110f)] float angle)
        {
            CreateFloor();
            Quaternion turn = Quaternion.Euler(0f, 0f, angle);
            BoxCollider slope = CreateBox(new Vector3(2f, 0f, 0f) + turn * new Vector3(0f, -0.5f, 0f), new(10f, 1f, 10f), turn);
            CharacterMover mover = CreateMover(Vector3.zero);
            int told = 0;
            yield return Run(60, tick =>
            {
                if (tick == 1)
                {
                    Drive(mover, Vector3.right * 5f);
                }
            }, tick =>
            {
                if (tick > 40)
                {
                    told++;
                    AssertContacts(mover, $"tick {tick}", 1f, (slope, turn * Vector3.up));
                }
            });
            Assert.AreEqual(20, told);
        }

        /// <summary>A wall that is mounted on what carries the character.</summary>
        [UnityTest]
        public IEnumerator WallOnAPlatform([Values("ahead", "back", "up", "turns", "rolls", "pitches")] string way)
        {
            MovingPlatform deck = CreateBox(new(0f, -0.5f, 0f), new(20f, 1f, 20f)).gameObject.AddComponent<MovingPlatform>();
            BoxCollider wall = CreateBox(new(2f, 1.5f, 0f), new(1f, 3f, 10f), null, deck.transform);
            wall.transform.position = Origin + new Vector3(2f, 1.5f, 0f);
            Physics.SyncTransforms();
            CharacterMover mover = CreateMover(Vector3.zero);
            yield return Run(100, tick =>
            {
                float time = tick * Time.fixedDeltaTime;
                float angle = 10f * Mathf.Sin(time * 2f);
                Quaternion turn = way switch
                {
                    "turns" => Quaternion.Euler(0f, 60f * time, 0f),
                    "rolls" => Quaternion.Euler(0f, 0f, angle),
                    "pitches" => Quaternion.Euler(angle, 0f, 0f),
                    _ => Quaternion.identity,
                };
                Vector3 to = way switch { "ahead" => Vector3.right * 5f, "back" => Vector3.left * 5f, "up" => Vector3.up * 2f, _ => Vector3.zero };
                deck.MoveTo(Origin + to * time + turn * new Vector3(0f, -0.5f, 0f), turn);
                mover.MoveSpeed = 4f;
                mover.MoveInput = turn * Vector3.right;
            }, tick =>
            {
                if (tick > 40)
                {
                    Quaternion turn = deck.GetComponent<Rigidbody>().rotation;
                    AssertContacts(mover, $"tick {tick}", 1f, (wall, turn * Vector3.left));
                }
            });
        }

        [UnityTest]
        public IEnumerator Door_IsToldWhileItPushes([Values(false, true)] bool walks)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            MovingPlatform wall = CreateBox(new(-2f, 1.5f, 0f), new(0.2f, 3f, 10f)).gameObject.AddComponent<MovingPlatform>();
            mover.MoveInput = walks ? Vector3.left : Vector3.zero;
            yield return Run(150, tick => wall.MoveTo(Origin + new Vector3(-2f + Mathf.Min(0.04f * tick, 3.6f), 1.5f, 0f), Quaternion.identity), tick =>
            {
                if (tick is > 45 and <= 90 || (walks && tick > 90))
                {
                    AssertContacts(mover, $"tick {tick}", 1f, (wall.GetComponent<Collider>(), Vector3.right));
                }
                else if (tick > 90)
                {
                    AssertContacts(mover, $"tick {tick}", 1f);
                }
            });
        }

        /// <summary>
        /// The character dashes at a post, and within the same tick a wall pushes it aside, so that it gets past. The way that led
        /// into the post was looked at first, and given up.
        /// </summary>
        [UnityTest]
        public IEnumerator WayThatWasGivenUp_LeavesNothing()
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            BoxCollider post = CreateBox(new(0.9f, 1.5f, 0f), new(0.2f, 3f, 0.2f));
            MovingPlatform wall = CreateBox(new(0f, 1.5f, -0.55f), new(10f, 3f, 0.2f)).gameObject.AddComponent<MovingPlatform>();
            yield return Run(6, tick =>
            {
                if (tick == 5)
                {
                    Drive(mover, Vector3.right * 50f);
                    wall.MoveTo(Origin + new Vector3(0f, 1.5f, 0.05f), Quaternion.identity);
                }
            }, tick =>
            {
                if (tick == 5)
                {
                    Assert.Greater(GetPlace(mover).x, 0.95f, "gets past");
                    Assert.IsFalse(mover.Contacts.ToArray().Any(c => c.Collider == post), Describe(mover));
                    AssertContacts(mover, "pushed", 1f, (wall.GetComponent<Collider>(), Vector3.forward));
                }
            });
        }

        /// <summary>In the tick in which it gets there. Where a wall has gone to meanwhile, the point is as well.</summary>
        [UnityTest]
        public IEnumerator Point_IsWhereItWasTouched([Values("wall", "platform", "ball", "character")] string what)
        {
            CreateFloor();
            CharacterMover mover = CreateMover(Vector3.zero);
            Collider other = what == "character" ? CreateMover(Vector3.right * 2f).GetComponent<Collider>() : CreateBox(new(2.5f, 1.5f, 0f), new(1f, 3f, 10f));
            MovingPlatform platform = what == "platform" ? other.gameObject.AddComponent<MovingPlatform>() : null;

            if (what == "ball")
            {
                other.enabled = false;
                SphereCollider ball = other.gameObject.AddComponent<SphereCollider>();
                ball.radius = 0.5f;
                ball.transform.position = Origin + new Vector3(2f, 1f, 0f);
                other = ball;
                Physics.SyncTransforms();
            }

            int met = 0;
            yield return Run(30, tick =>
            {
                if (tick == 1)
                {
                    Drive(mover, Vector3.right * 5f);
                }

                if (platform != null)
                {
                    platform.MoveTo(Origin + new Vector3(2.5f - 0.03f * tick, 1.5f, 0f), Quaternion.identity);
                }
            }, tick =>
            {
                if (mover.Contacts.Length == 0 || met++ > 0)
                {
                    return;
                }

                MovementContact contact = mover.Contacts[0];
                Assert.AreEqual(other, contact.Collider);
                Assert.AreEqual(what != "character", contact.HasPoint, $"tick {tick}");

                if (contact.HasPoint)
                {
                    Vector3 point = contact.Point - Origin;
                    float surface = what == "ball" ? 1.5f : what == "platform" ? 2f - 0.03f * tick : 2f;
                    Assert.AreEqual(surface, point.x, 2e-3f, "x");
                    Assert.That(point.y, what == "ball" ? Is.EqualTo(1f).Within(0.01f) : Is.InRange(0f, Height), "y");
                    Assert.AreEqual(0f, point.z, 2e-3f, "z");
                }
            });
            Assert.Greater(met, 0);
        }

        /// <summary>One mesh in place of these boxes, as levels often have it.</summary>
        private Collider Merge(params BoxCollider[] boxes)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh mesh = new();
            mesh.CombineMeshes(boxes.Select(box => new CombineInstance
            {
                mesh = cube.GetComponent<MeshFilter>().sharedMesh,
                transform = Matrix4x4.TRS(box.transform.position - Origin, box.transform.rotation, box.size),
            }).ToArray());
            UnityEngine.Object.DestroyImmediate(cube);
            GameObject go = Track(new GameObject("Mesh"));
            go.transform.position = Origin;
            MeshCollider collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;

            foreach (BoxCollider box in boxes)
            {
                box.gameObject.SetActive(false);
            }

            Physics.SyncTransforms();
            return collider;
        }

        /// <summary>Behind the other one there is a wall that it would have reached, had it been alone.</summary>
        [UnityTest]
        public IEnumerator WallBehindAnother_IsNotTold([Values] bool isReversed, [Values(0.9f, 1.2f)] float apart, [Values] bool isOneMesh)
        {
            BoxCollider floor = CreateFloor();
            CharacterMover second = isReversed ? CreateMover(new(apart, 0f, 0f)) : null;
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = second != null ? second : CreateMover(new(apart, 0f, 0f));
            BoxCollider wall = CreateBox(new(apart + Radius + 0.05f + 0.5f, 1.5f, 0f), new(1f, 3f, 10f));
            other.Frozen = true;

            if (isOneMesh)
            {
                Merge(floor, wall);
            }

            yield return Run(10, tick =>
            {
                if (tick == 5)
                {
                    Drive(mover, Vector3.right * 80f);
                }
            }, tick =>
            {
                if (tick >= 5)
                {
                    AssertContacts(mover, $"tick {tick}", 2f, (other.GetComponent<Collider>(), Vector3.left));
                    AssertContacts(other, $"tick {tick}", 2f, (mover.GetComponent<Collider>(), Vector3.right));
                }
            });
        }

        /// <summary>The other one stops it on its way along z, before the wall begins that it would have grazed farther on.</summary>
        [UnityTest]
        public IEnumerator WallFartherAlong_IsNotTold([Values] bool isReversed, [Values] bool isBlocked, [Values] bool isOneMesh, [Values] bool hasNeighbour)
        {
            Vector3 place = new(0.00455f, 20f, 0.851f);
            CharacterMover second = isReversed ? CreateMover(place) : null;
            CharacterMover mover = CreateMover(Vector3.up * 20f);
            CharacterMover other = second != null ? second : CreateMover(place);
            BoxCollider box = CreateBox(new(0.425f + 0.5f, 21f, 0.15f + 5f), new(1f, 6f, 10f));
            Collider wall = isOneMesh ? Merge(box, CreateBox(new(0f, 19.495f, 0f), new(20f, 1f, 20f))) : box;
            mover.ContactRule = _ => isBlocked ? CharacterContact.Block : CharacterContact.Pass;
            mover.Frozen = other.Frozen = true;

            if (hasNeighbour)
            {
                // Hardly farther off than the skin, and not touched on the way.
                CreateBox(new(0.426f + 0.5f, 21f, 0.09f - 5f), new(1f, 6f, 10f));
            }

            yield return Run(5, tick =>
            {
                if (tick == 5)
                {
                    mover.Frozen = false;
                    Drive(mover, new Vector3(0.026f, 0f, 0.22f) / Time.fixedDeltaTime, GravityMode.Ignore);
                }
            }, tick =>
            {
                if (tick == 5 && isBlocked)
                {
                    Assert.Less(GetPlace(mover).z, 0.1f, "setup");
                    AssertContacts(mover, "blocked", 2f, (other.GetComponent<Collider>(), Vector3.back));
                }
                else if (tick == 5)
                {
                    AssertContacts(mover, "alone", 2f, (wall, Vector3.left));
                }
            });
        }

        /// <summary>It stands at a wall and presses on, and another one moves it along that. The wall may fall back a little on the way.</summary>
        [UnityTest]
        public IEnumerator Wall_IsStillTold_WhenAnotherMovesItAlong([Values] bool isReversed, [Values] bool isOneMesh, [Values(0f, 35f, 45f)] float slope, [Values(0f, 1f, 2.5f)] float yaw, [Values(90f, 75f)] float steepness)
        {
            Quaternion tilt = Quaternion.Euler(0f, 0f, slope);
            BoxCollider floor = CreateBox(tilt * Vector3.down * 0.5f + Vector3.down * (Radius / Mathf.Cos(slope * Mathf.Deg2Rad) - Radius), new(20f, 1f, 200f), tilt);
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, steepness - 90f);
            BoxCollider box = CreateBox(Vector3.up * Radius + turn * Vector3.right * (Radius + 0.005f + 0.5f), new(1f, 6f, 20f), turn);
            Collider wall = isOneMesh ? Merge(floor, box) : box;
            CharacterMover second = isReversed ? CreateMover(Vector3.back * 1.2f) : null;
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = second != null ? second : CreateMover(Vector3.back * 1.2f);
            other.ContactRule = _ => CharacterContact.Push;
            yield return Run(25, tick =>
            {
                if (tick == 1)
                {
                    Drive(mover, Vector3.right * 2f);
                    Drive(other, Vector3.forward * 5f);
                }
            }, tick =>
            {
                if (tick > 10)
                {
                    AssertContacts(mover, $"tick {tick}", 2f, (wall, turn * Vector3.left), (other.GetComponent<Collider>(), Vector3.ProjectOnPlane(GetPlace(mover) - GetPlace(other), Vector3.up).normalized));
                }
            });
            Assert.Greater(GetPlace(mover).z, 1f, "setup: is moved along");
        }

        /// <summary>It presses up against a ceiling that rises on the way along which another one moves it.</summary>
        [UnityTest]
        public IEnumerator CeilingThatItIsMovedAwayFrom_IsNotTold([Values] bool isReversed, [Values] bool isPushed)
        {
            Quaternion turn = Quaternion.Euler(-10f, 0f, 0f);
            BoxCollider ceiling = CreateBox(Vector3.up * (20f + Height - Radius) + turn * Vector3.up * (Radius + 0.01f + 0.5f), new(10f, 1f, 10f), turn);
            Vector3 behind = new(0f, 19.5f, -0.82f);
            CharacterMover second = isReversed ? CreateMover(behind) : null;
            CharacterMover mover = CreateMover(Vector3.up * 20f);
            CharacterMover other = second != null ? second : CreateMover(behind);
            other.ContactRule = _ => isPushed ? CharacterContact.Push : CharacterContact.Pass;
            mover.Frozen = other.Frozen = true;
            yield return Run(12, tick =>
            {
                if (tick == 2)
                {
                    mover.Frozen = other.Frozen = false;
                    Drive(mover, Vector3.up * 2f, GravityMode.Ignore);
                    Drive(other, Vector3.forward * 2.5f, GravityMode.Ignore);
                }
            }, tick =>
            {
                if (tick > 5 && isPushed)
                {
                    AssertContacts(mover, $"tick {tick}", 2f, (other.GetComponent<Collider>(), Vector3.forward));
                }
                else if (tick > 5)
                {
                    AssertContacts(mover, $"tick {tick}", 2f, (ceiling, turn * Vector3.down));
                }
            });
        }

        [UnityTest]
        public IEnumerator Characters_TellOfEachOther([Values] CharacterContact rule, [Values] bool isReversed, [Values(4f, 18f)] float speed, [Values] bool isFrozen)
        {
            CreateFloor();
            CharacterMover second = isReversed ? CreateMover(new(2f, 0f, 0f)) : null;
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = second != null ? second : CreateMover(new(2f, 0f, 0f));
            mover.ContactRule = _ => rule;
            other.Frozen = isFrozen;
            int met = 0;
            float closest = float.PositiveInfinity;

            yield return Run(60, tick =>
            {
                if (tick == 5)
                {
                    Drive(mover, Vector3.right * speed);
                }
            }, tick =>
            {
                closest = Mathf.Min(closest, GetPlace(other).x - GetPlace(mover).x);

                // From the tick on in which they meet, without a gap.
                if (mover.Contacts.Length == 0 && other.Contacts.Length == 0)
                {
                    Assert.IsTrue(rule == CharacterContact.Pass || (met == 0 && closest > 2f * Radius + 2e-3f), $"tick {tick}, {closest:F4} apart");
                    return;
                }

                met++;
                AssertContacts(mover, $"tick {tick}", 2f, (other.GetComponent<Collider>(), Vector3.left));
                AssertContacts(other, $"tick {tick}", 2f, (mover.GetComponent<Collider>(), Vector3.right));
            });

            if (rule == CharacterContact.Pass)
            {
                Assert.Zero(met, "ticks");
            }
            else
            {
                Assert.Greater(met, speed > 4f ? 45 : 25, "ticks");
            }
        }

        /// <summary>The wall is told by the one that is pushed into it, although it is the other one that moves it there.</summary>
        [UnityTest]
        public IEnumerator PushedAgainstAWall_IsToldOfBoth([Values] bool isReversed)
        {
            CreateFloor();
            CharacterMover second = isReversed ? CreateMover(new(1f, 0f, 0f)) : null;
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = second != null ? second : CreateMover(new(1f, 0f, 0f));
            BoxCollider wall = CreateBox(new(1.93f, 1.5f, 0f), new(1f, 3f, 10f));
            mover.ContactRule = _ => CharacterContact.Push;
            yield return Run(10, tick =>
            {
                if (tick == 5)
                {
                    Drive(mover, Vector3.right * 18f);
                }
            }, tick =>
            {
                if (tick == 5)
                {
                    AssertContacts(mover, "the one that pushes", 2f, (other.GetComponent<Collider>(), Vector3.left));
                    AssertContacts(other, "the other one", 2f, (mover.GetComponent<Collider>(), Vector3.right), (wall, Vector3.left));
                }
            });
        }

        [UnityTest]
        public IEnumerator Standing_TellsNothing([Values] bool isFrozen)
        {
            CreateFloor();
            CreateBox(new(0.5f + Radius + 0.006f, 1.5f, 0f), new(1f, 3f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);
            CharacterMover other = CreateMover(new(-2f * Radius - 0.0015f, 0f, 0f));
            mover.Frozen = isFrozen;
            yield return Run(20, null, tick =>
            {
                AssertContacts(mover, $"tick {tick}", 0f);
                AssertContacts(other, $"tick {tick}", 0f);
            });
        }

        [UnityTest]
        public IEnumerator Contacts_AreGone_AfterTeleportAndDisabling([Values] bool isDisabled)
        {
            CreateFloor();
            BoxCollider wall = CreateBox(new(1f, 1.5f, 0f), new(1f, 3f, 10f));
            CharacterMover mover = CreateMover(Vector3.zero);
            yield return Run(10, tick => Drive(mover, Vector3.right * 5f));
            AssertContacts(mover, "before", 1f, (wall, Vector3.left));

            if (isDisabled)
            {
                mover.enabled = false;
            }
            else
            {
                mover.Teleport(Origin + Vector3.forward);
            }

            Assert.Zero(mover.Contacts.Length);
        }

        /// <summary>No more than eight, and nothing else goes wrong.</summary>
        [UnityTest]
        public IEnumerator Throng_DoesNotOverflow()
        {
            CreateFloor();
            CharacterMover middle = CreateMover(Vector3.zero);
            middle.Frozen = true;
            List<CharacterMover> others = new();

            for (int i = 0; i < 12; i++)
            {
                CharacterMover small = CreateMover(Quaternion.Euler(0f, 30f * i, 0f) * Vector3.forward * 1.5f);
                small.gameObject.SetActive(false);
                others.Add(small);
            }

            // Thin ones, so that more than six find room around the one in the middle.
            List<CharacterMover> thin = others.Select((other, i) =>
            {
                GameObject go = Track(new GameObject("Thin"));
                go.SetActive(false);
                go.transform.position = other.transform.position;
                CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
                capsule.height = Height;
                capsule.radius = 0.1f;
                capsule.center = new(0f, 0.5f * Height, 0f);
                CharacterMover mover = go.AddComponent<CharacterMover>();
                go.SetActive(true);
                return mover;
            }).ToList();
            Physics.SyncTransforms();
            int most = 0;
            yield return Run(60, tick => thin.ForEach(mover => mover.MoveInput = Origin - mover.transform.position), tick =>
            {
                most = Mathf.Max(most, middle.Contacts.Length);
                Collider[] told = middle.Contacts.ToArray().Select(c => c.Collider).ToArray();
                Assert.AreEqual(told.Length, told.Distinct().Count(), "each once");
            });
            Assert.AreEqual(8, most);
        }
    }
}
