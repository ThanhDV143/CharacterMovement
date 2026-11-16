using NUnit.Framework;
using UnityEngine;

namespace ThanhDV.CharacterMovement.Tests
{
    public static class TestAssert
    {
        public const float Tolerance = 1e-4f;

        public static void AreEqual(Vector3 expected, Vector3 actual, string message, float tolerance = Tolerance)
        {
            float error = Vector3.Distance(expected, actual);
            Assert.LessOrEqual(error, tolerance, $"{message}\n  Expected: {expected:F5}\n  But was:  {actual:F5}");
        }
    }
}
