using System;
using Unity.Collections;
using UnityEngine;

namespace ThanhDV.CharacterMovement
{
    /// <summary>
    /// Tells two meshes apart whose size and number of vertices are the same. Only asked for two colliders in exactly the same place, and worked out
    /// once for each mesh then.
    /// </summary>
    internal static class MeshContent
    {
        private const ulong Basis = 14695981039346656037UL;
        private const ulong Prime = 1099511628211UL;

        // The last ones that were asked for. When there are more, the oldest is worked out again.
        private static readonly int[] Meshes = new int[64];
        private static readonly ulong[] Keys = new ulong[64];
        private static int count;

        /// <summary>The first time, .NET and Unity create what they need for that. So it does not in the middle of the game.</summary>
        internal static void Prepare()
        {
            Mesh mesh = new() { hideFlags = HideFlags.HideAndDontSave, vertices = new Vector3[3], triangles = new int[3] };
            GetKey(mesh);
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.triangles = new int[3];
            Forget();
            GetKey(mesh);
            Forget();
            UnityEngine.Object.DestroyImmediate(mesh);
        }

        /// <summary>A mesh may have been changed in place.</summary>
        internal static void Forget()
        {
            count = 0;
        }

        /// <summary>Zero for the same content, and for those that cannot be read.</summary>
        internal static int Compare(Mesh a, Mesh b)
        {
            if (a == b || a == null || b == null)
            {
                return 0;
            }

            return !a.isReadable || !b.isReadable ? a.isReadable.CompareTo(b.isReadable) : GetKey(a).CompareTo(GetKey(b));
        }

        private static ulong GetKey(Mesh mesh)
        {
            int id = mesh.GetInstanceID();

            for (int i = 0; i < Mathf.Min(count, Meshes.Length); i++)
            {
                if (Meshes[i] == id)
                {
                    return Keys[i];
                }
            }

            int free = count++ % Meshes.Length;
            count = count == 2 * Meshes.Length ? Meshes.Length : count;
            Meshes[free] = id;
            Keys[free] = FindKey(mesh);
            return Keys[free];
        }

        private static ulong FindKey(Mesh mesh)
        {
            ulong key = Basis;
            using Mesh.MeshDataArray all = Mesh.AcquireReadOnlyMeshData(mesh);
            Mesh.MeshData data = all[0];
            using NativeArray<Vector3> vertices = new(data.vertexCount, Allocator.Temp);
            data.GetVertices(vertices);

            foreach (Vector3 vertex in vertices)
            {
                Add(ref key, BitConverter.SingleToInt32Bits(vertex.x));
                Add(ref key, BitConverter.SingleToInt32Bits(vertex.y));
                Add(ref key, BitConverter.SingleToInt32Bits(vertex.z));
            }

            Add(ref key, (int)data.indexFormat);

            if (data.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16)
            {
                foreach (ushort index in data.GetIndexData<ushort>())
                {
                    Add(ref key, index);
                }
            }
            else
            {
                foreach (int index in data.GetIndexData<int>())
                {
                    Add(ref key, index);
                }
            }

            for (int i = 0; i < data.subMeshCount; i++)
            {
                UnityEngine.Rendering.SubMeshDescriptor part = data.GetSubMesh(i);
                Add(ref key, part.indexStart);
                Add(ref key, part.indexCount);
                Add(ref key, part.baseVertex);
                Add(ref key, (int)part.topology);
            }

            return key;
        }

        private static void Add(ref ulong key, int value)
        {
            key = unchecked((key ^ (uint)value) * Prime);
        }
    }
}
