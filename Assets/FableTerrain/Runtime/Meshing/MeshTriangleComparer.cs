using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Order-independent triangle comparison between two meshes, used to check
    /// CPU vs GPU mesher parity. Triangle order is nondeterministic on the GPU
    /// (parallel counter reservation) and float results differ slightly
    /// (fast-math vs GPU FMA contraction), so triangles are matched greedily by
    /// centroid within a tolerance, with area and facing as sanity filters.
    /// Near-iso density divergence can flip local topology, so callers assert a
    /// matched fraction (e.g. >= 0.995) rather than exact equality.
    /// </summary>
    public static class MeshTriangleComparer
    {
        public struct Result
        {
            public int TrianglesA;
            public int TrianglesB;
            public int Matched;
            public float MaxMatchedCentroidError;
            public float SurfaceAreaA;
            public float SurfaceAreaB;

            public float MatchedFraction => TrianglesA == 0 ? 1f : (float)Matched / TrianglesA;
            public float SurfaceAreaRelativeError =>
                SurfaceAreaA <= 0f ? 0f : math.abs(SurfaceAreaA - SurfaceAreaB) / SurfaceAreaA;

            public override string ToString() =>
                $"trisA={TrianglesA} trisB={TrianglesB} matched={Matched} ({MatchedFraction:P2}) " +
                $"maxCentroidErr={MaxMatchedCentroidError:G3} areaErr={SurfaceAreaRelativeError:P2}";
        }

        struct Tri
        {
            public float3 Centroid;
            public float Area;
            public float3 Normal; // geometric, from winding
            public bool Claimed;
        }

        public static Result Compare(Mesh a, Mesh b, float centroidTolerance)
        {
            var trisA = ExtractTriangles(a);
            var trisB = ExtractTriangles(b);

            var result = new Result
            {
                TrianglesA = trisA.Count,
                TrianglesB = trisB.Count,
            };
            foreach (var t in trisA) result.SurfaceAreaA += t.Area;
            foreach (var t in trisB) result.SurfaceAreaB += t.Area;

            // Sort B by centroid.x so each A triangle only scans a small window.
            trisB.Sort((x, y) => x.Centroid.x.CompareTo(y.Centroid.x));

            foreach (var triA in trisA)
            {
                int lo = LowerBound(trisB, triA.Centroid.x - centroidTolerance);
                int best = -1;
                float bestDist = centroidTolerance;

                for (int i = lo; i < trisB.Count && trisB[i].Centroid.x <= triA.Centroid.x + centroidTolerance; i++)
                {
                    if (trisB[i].Claimed)
                        continue;
                    float dist = math.distance(triA.Centroid, trisB[i].Centroid);
                    if (dist > bestDist)
                        continue;
                    float maxArea = math.max(triA.Area, trisB[i].Area);
                    if (maxArea > 1e-12f)
                    {
                        if (math.abs(triA.Area - trisB[i].Area) > 0.1f * maxArea)
                            continue;
                        if (math.dot(triA.Normal, trisB[i].Normal) < 0.9f)
                            continue;
                    }
                    best = i;
                    bestDist = dist;
                }

                if (best >= 0)
                {
                    var claimed = trisB[best];
                    claimed.Claimed = true;
                    trisB[best] = claimed;
                    result.Matched++;
                    result.MaxMatchedCentroidError = math.max(result.MaxMatchedCentroidError, bestDist);
                }
            }

            return result;
        }

        static List<Tri> ExtractTriangles(Mesh mesh)
        {
            var list = new List<Tri>();
            if (mesh == null)
                return list;

            var vertices = mesh.vertices;
            var indices = mesh.triangles;
            for (int i = 0; i < indices.Length; i += 3)
            {
                float3 p0 = vertices[indices[i]];
                float3 p1 = vertices[indices[i + 1]];
                float3 p2 = vertices[indices[i + 2]];
                float3 cross = math.cross(p1 - p0, p2 - p0);
                float len = math.length(cross);
                list.Add(new Tri
                {
                    Centroid = (p0 + p1 + p2) / 3f,
                    Area = 0.5f * len,
                    Normal = len > 1e-12f ? cross / len : float3.zero,
                });
            }
            return list;
        }

        static int LowerBound(List<Tri> sorted, float x)
        {
            int lo = 0, hi = sorted.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid].Centroid.x < x)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo;
        }
    }
}
