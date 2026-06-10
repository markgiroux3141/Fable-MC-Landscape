using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace FableTerrain
{
    /// <summary>
    /// Vertex layout written by CSMarch and consumed directly by
    /// Mesh.SetVertexBufferData (Position + Normal interleaved, 24 bytes).
    /// </summary>
    public struct GpuVertex
    {
        public float3 Position;
        public float3 Normal;
    }

    /// <summary>
    /// GPU backend of the node mesh build: dispatches the three
    /// TerrainNodeBuild.compute kernels (density fill, seam blend, marching
    /// cubes) and reads results back asynchronously, several nodes in flight.
    ///
    /// Each in-flight build owns one pooled buffer slot and walks
    /// Free -> WaitingCount -> WaitingVertices -> Free. The triangle count is
    /// unknown until the counter readback lands, so the vertex readback (stage
    /// two) fetches exactly the bytes written. The CPU-side analytic cull and
    /// the (node, seamMask) build-identity contract are unchanged; completion
    /// routing back into TerrainChunk happens in the manager's callback.
    /// </summary>
    public sealed class GpuNodeMeshScheduler : IDisposable
    {
        public enum BeginResult
        {
            Started,
            CulledEmpty,
            NoFreeSlot,
        }

        /// <param name="mesh">Finished mesh, or null when the node is empty.</param>
        /// <param name="needsCpuFallback">True on readback error or vertex-buffer overflow:
        /// the caller should rebuild this request on the CPU path.</param>
        public delegate void BuildCompleted(in BuildRequest request, Mesh mesh, bool needsCpuFallback, float latencyMs);

        public static bool IsSupported =>
            SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback;

        const int VertexStride = 24; // sizeof(GpuVertex)

        enum SlotState { Free, WaitingCount, WaitingVertices }

        sealed class Slot
        {
            public ComputeBuffer Density;
            public ComputeBuffer Vertices;
            public ComputeBuffer Counter;
            public SlotState State;
            public BuildRequest Request;
            public AsyncGPUReadbackRequest CountRequest;
            public AsyncGPUReadbackRequest VertexRequest;
            public float DispatchTime;
        }

        public readonly int VoxelsPerNode;
        public readonly int MaxVertices;

        readonly ComputeShader _shader;
        readonly int _fillKernel;
        readonly int _seamKernel;
        readonly int _marchKernel;
        readonly Slot[] _slots;
        readonly ComputeBuffer _triTable;
        readonly NativeArray<int> _indexRamp; // 0..MaxVertices-1, shared by every mesh
        readonly uint[] _counterReset = new uint[2];

        int _freeCount;

        public int InFlightCount => _slots.Length - _freeCount;
        public bool HasFreeSlot => _freeCount > 0;

        public GpuNodeMeshScheduler(ComputeShader shader, int maxInFlight, int maxTrianglesPerNode, int voxelsPerNode)
        {
            _shader = shader;
            VoxelsPerNode = voxelsPerNode;
            _fillKernel = shader.FindKernel("CSFillDensity");
            _seamKernel = shader.FindKernel("CSSeamBlend");
            _marchKernel = shader.FindKernel("CSMarch");

            int samplesPerAxis = voxelsPerNode + 3;
            int densitySamples = samplesPerAxis * samplesPerAxis * samplesPerAxis;
            int maxTriangles = Mathf.Min(maxTrianglesPerNode, 5 * voxelsPerNode * voxelsPerNode * voxelsPerNode);
            MaxVertices = maxTriangles * 3;

            // TriTable is read-only and identical for every build: upload once.
            var managedTables = MarchingCubesNativeTables.Create(Allocator.Temp);
            _triTable = new ComputeBuffer(managedTables.TriTable.Length, sizeof(int));
            _triTable.SetData(managedTables.TriTable);
            managedTables.Dispose();

            _indexRamp = new NativeArray<int>(MaxVertices, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < MaxVertices; i++)
                _indexRamp[i] = i;

            _slots = new Slot[Mathf.Max(1, maxInFlight)];
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = new Slot
                {
                    Density = new ComputeBuffer(densitySamples, sizeof(float)),
                    Vertices = new ComputeBuffer(MaxVertices, VertexStride),
                    Counter = new ComputeBuffer(2, sizeof(uint)),
                    State = SlotState.Free,
                };
            }
            _freeCount = _slots.Length;
        }

        public void Dispose()
        {
            // A pending readback into a released buffer is the one unsafe
            // teardown path; flush them all first.
            AsyncGPUReadback.WaitAllRequests();
            foreach (var slot in _slots)
            {
                slot.Density?.Release();
                slot.Vertices?.Release();
                slot.Counter?.Release();
                slot.State = SlotState.Free;
            }
            _triTable.Release();
            if (_indexRamp.IsCreated) _indexRamp.Dispose();
            _freeCount = _slots.Length;
        }

        /// <summary>
        /// Dispatches one node build. The analytic cull runs first on the CPU
        /// (same rule as the Burst path), so culled nodes never touch the GPU.
        /// </summary>
        public BeginResult TryBegin(in BuildRequest request, in GpuDensityParams field,
            in TerrainDensityData cpuField, float iso)
        {
            if (NodeMeshBuilder.IsProvablyEmpty(cpuField, request.Node, VoxelsPerNode, iso))
                return BeginResult.CulledEmpty;

            Slot slot = null;
            foreach (var s in _slots)
            {
                if (s.State == SlotState.Free)
                {
                    slot = s;
                    break;
                }
            }
            if (slot == null)
                return BeginResult.NoFreeSlot;

            DispatchKernels(slot.Density, slot.Vertices, slot.Counter, field, request.Node, iso, request.SeamMask);

            slot.Request = request;
            slot.DispatchTime = Time.realtimeSinceStartup;
            slot.CountRequest = AsyncGPUReadback.Request(slot.Counter);
            slot.State = SlotState.WaitingCount;
            _freeCount--;
            return BeginResult.Started;
        }

        /// <summary>
        /// Advances all in-flight builds; call once per frame. Every readback
        /// that reports done is consumed immediately (readback data is only
        /// guaranteed for the frame it completes in), so the per-frame finalize
        /// cost is bounded by the slot count, not by a time budget.
        /// </summary>
        public void Poll(BuildCompleted onCompleted)
        {
            foreach (var slot in _slots)
            {
                if (slot.State == SlotState.WaitingCount && slot.CountRequest.done)
                    AdvanceCountReadback(slot, onCompleted);

                if (slot.State == SlotState.WaitingVertices && slot.VertexRequest.done)
                    FinalizeVertexReadback(slot, onCompleted);
            }
        }

        void AdvanceCountReadback(Slot slot, BuildCompleted onCompleted)
        {
            if (slot.CountRequest.hasError)
            {
                Complete(slot, onCompleted, null, needsCpuFallback: true);
                return;
            }

            var counts = slot.CountRequest.GetData<uint>();
            uint written = counts[0];
            uint wanted = counts[1];

            if (wanted > written)
            {
                // Vertex buffer overflowed: triangles were dropped on the GPU.
                // Fall back to the CPU so the terrain never silently loses geometry.
                Complete(slot, onCompleted, null, needsCpuFallback: true);
                return;
            }
            if (written == 0)
            {
                Complete(slot, onCompleted, null, needsCpuFallback: false);
                return;
            }

            slot.VertexRequest = AsyncGPUReadback.Request(slot.Vertices, (int)written * VertexStride, 0);
            slot.State = SlotState.WaitingVertices;
        }

        void FinalizeVertexReadback(Slot slot, BuildCompleted onCompleted)
        {
            if (slot.VertexRequest.hasError)
            {
                Complete(slot, onCompleted, null, needsCpuFallback: true);
                return;
            }

            var vertices = slot.VertexRequest.GetData<GpuVertex>();
            Mesh mesh = CreateMesh(vertices, vertices.Length, slot.Request.Node);
            Complete(slot, onCompleted, mesh, needsCpuFallback: false);
        }

        void Complete(Slot slot, BuildCompleted onCompleted, Mesh mesh, bool needsCpuFallback)
        {
            float latencyMs = (Time.realtimeSinceStartup - slot.DispatchTime) * 1000f;
            var request = slot.Request;
            slot.Request = default;
            slot.State = SlotState.Free;
            _freeCount++;
            onCompleted(request, mesh, needsCpuFallback, latencyMs);
        }

        /// <summary>
        /// Synchronous build for EditMode tests and the parity checker — same
        /// kernels and finalize path as the async pipeline, completed with a
        /// blocking readback. Returns null for empty nodes.
        /// </summary>
        public Mesh BuildImmediate(in GpuDensityParams field, in TerrainDensityData cpuField,
            OctreeNode node, float iso, int seamMask, out bool overflowed)
        {
            overflowed = false;
            if (NodeMeshBuilder.IsProvablyEmpty(cpuField, node, VoxelsPerNode, iso))
                return null;

            var slot = _slots[0];
            if (slot.State != SlotState.Free)
                throw new InvalidOperationException("BuildImmediate requires an idle scheduler.");

            DispatchKernels(slot.Density, slot.Vertices, slot.Counter, field, node, iso, seamMask);

            var countReq = AsyncGPUReadback.Request(slot.Counter);
            countReq.WaitForCompletion();
            if (countReq.hasError)
                throw new InvalidOperationException("GPU counter readback failed.");

            var counts = countReq.GetData<uint>();
            uint written = counts[0];
            overflowed = counts[1] > written;
            if (written == 0)
                return null;

            var vertexReq = AsyncGPUReadback.Request(slot.Vertices, (int)written * VertexStride, 0);
            vertexReq.WaitForCompletion();
            if (vertexReq.hasError)
                throw new InvalidOperationException("GPU vertex readback failed.");

            var vertices = vertexReq.GetData<GpuVertex>();
            return CreateMesh(vertices, vertices.Length, node);
        }

        void DispatchKernels(ComputeBuffer density, ComputeBuffer vertices, ComputeBuffer counter,
            in GpuDensityParams field, OctreeNode node, float iso, int seamMask)
        {
            int resolution = VoxelsPerNode;
            int samplesPerAxis = resolution + 3;
            int totalSamples = samplesPerAxis * samplesPerAxis * samplesPerAxis;
            float voxelSize = node.Size / resolution;
            float half = node.Size * 0.5f;
            Vector3 origin = node.Center - new Vector3(half, half, half);

            _counterReset[0] = 0;
            _counterReset[1] = 0;
            counter.SetData(_counterReset);

            field.Apply(_shader);
            _shader.SetVector("_Origin", origin);
            _shader.SetFloat("_VoxelSize", voxelSize);
            _shader.SetVector("_VertexOffset", new Vector3(-half, -half, -half));
            _shader.SetFloat("_Iso", iso);
            _shader.SetInt("_Resolution", resolution);
            _shader.SetInt("_SamplesPerAxis", samplesPerAxis);
            _shader.SetInt("_SeamMask", seamMask);
            _shader.SetInt("_MaxVertices", MaxVertices);

            _shader.SetBuffer(_fillKernel, "_Density", density);
            _shader.Dispatch(_fillKernel, (totalSamples + 63) / 64, 1, 1);

            if (seamMask != 0)
            {
                _shader.SetBuffer(_seamKernel, "_Density", density);
                int faceGroups = (resolution + 1 + 7) / 8;
                _shader.Dispatch(_seamKernel, faceGroups, faceGroups, 6);
            }

            _shader.SetBuffer(_marchKernel, "_Density", density);
            _shader.SetBuffer(_marchKernel, "_Vertices", vertices);
            _shader.SetBuffer(_marchKernel, "_Counter", counter);
            _shader.SetBuffer(_marchKernel, "_TriTable", _triTable);
            int cellGroups = (resolution + 3) / 4;
            _shader.Dispatch(_marchKernel, cellGroups, cellGroups, cellGroups);
        }

        Mesh CreateMesh(NativeArray<GpuVertex> vertices, int count, OctreeNode node)
        {
            var mesh = new Mesh { name = $"Node d{node.Depth} {node.Center} (GPU)" };
            mesh.SetVertexBufferParams(count,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3));
            mesh.SetVertexBufferData(vertices, 0, 0, count, 0,
                MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);

            mesh.SetIndexBufferParams(count, IndexFormat.UInt32);
            mesh.SetIndexBufferData(_indexRamp, 0, 0, count,
                MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count, MeshTopology.Triangles),
                MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);

            // Vertices span [-half, +half] by construction; skip RecalculateBounds
            // over the readback data.
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * node.Size);
            return mesh;
        }
    }
}
