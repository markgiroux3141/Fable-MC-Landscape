using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FableTerrain
{
    /// <summary>
    /// Reusable CPU-side mesh data. Kept separate from UnityEngine.Mesh so
    /// generation can run off the main thread later.
    /// </summary>
    public sealed class MeshBuffers
    {
        public readonly List<Vector3> Vertices = new List<Vector3>(4096);
        public readonly List<Vector3> Normals = new List<Vector3>(4096);
        public readonly List<int> Indices = new List<int>(8192);

        public int TriangleCount => Indices.Count / 3;

        public void Clear()
        {
            Vertices.Clear();
            Normals.Clear();
            Indices.Clear();
        }

        public void Apply(Mesh mesh)
        {
            mesh.Clear();
            mesh.indexFormat = Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(Vertices);
            mesh.SetNormals(Normals);
            mesh.SetTriangles(Indices, 0, false);
            mesh.RecalculateBounds();
        }
    }
}
