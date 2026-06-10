using System;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// 3D terrain density with a vertical bias band:
    ///   density(p) = bias(y) + shapeNoise3D(p)
    /// where bias runs from +verticalBias below floorHeight (guaranteed solid)
    /// to -verticalBias above ceilingHeight (guaranteed air). Inside the band the
    /// 3D noise dominates, producing overhangs, arches and caves. A low-frequency
    /// 2D height noise shifts the whole band per column so the landscape gets
    /// large-scale mountains and valleys instead of features all at one altitude.
    /// </summary>
    [Serializable]
    public class TerrainDensitySettings
    {
        [Header("Vertical band")]
        [Tooltip("Below this height (after height offset) the world is guaranteed solid.")]
        public float floorHeight = -20f;
        [Tooltip("Above this height (after height offset) the world is guaranteed air.")]
        public float ceilingHeight = 100f;
        [Range(0.5f, 5f)]
        [Tooltip("How hard altitude pushes toward solid/air. Higher = flatter, fewer overhangs; lower = more floating islands.")]
        public float verticalBias = 1.4f;

        [Header("3D shape noise (caves, overhangs)")]
        public FractalNoiseSettings shapeNoise = new FractalNoiseSettings
        {
            seed = 1337,
            frequency = 0.012f,
            octaves = 5,
            lacunarity = 2f,
            gain = 0.5f,
            amplitude = 1f,
        };

        [Header("2D height variation (mountains, valleys)")]
        [Tooltip("Shifts the whole band up/down per column. Set amplitude to 0 for a flat band.")]
        public FractalNoiseSettings heightNoise = new FractalNoiseSettings
        {
            seed = 777,
            frequency = 0.002f,
            octaves = 4,
            lacunarity = 2f,
            gain = 0.5f,
            amplitude = 40f,
        };
    }

    /// <summary>
    /// Burst-compatible value-type mirror of <see cref="TerrainDensitySettings"/>.
    /// This is what jobs (and later, compute shader constants) consume.
    /// </summary>
    public struct TerrainDensityData
    {
        public float FloorHeight;
        public float CeilingHeight;
        public float VerticalBias;
        public FractalNoiseSettings Shape;
        public FractalNoiseSettings Height;

        public static TerrainDensityData From(TerrainDensitySettings s) => new TerrainDensityData
        {
            FloorHeight = s.floorHeight,
            CeilingHeight = s.ceilingHeight,
            VerticalBias = s.verticalBias,
            Shape = s.shapeNoise,
            Height = s.heightNoise,
        };

        float BiasAt(float y)
        {
            float band = math.max(1e-3f, CeilingHeight - FloorHeight);
            float t = math.saturate((y - FloorHeight) / band);
            return VerticalBias * (1f - 2f * t);
        }

        public float Sample(float3 p)
        {
            float heightOffset = Height.amplitude != 0f
                ? FractalNoise.Sample(Height, new float3(p.x, 0f, p.z))
                : 0f;
            return BiasAt(p.y - heightOffset) + FractalNoise.Sample(Shape, p);
        }

        /// <summary>
        /// Conservative density bounds over a vertical slab. The bias is monotone
        /// decreasing in y and both noises are bounded by their amplitudes, so a
        /// node whose [min,max] excludes the iso level is provably all-air or
        /// all-solid and never needs sampling.
        /// </summary>
        public void DensityRange(float minY, float maxY, out float min, out float max)
        {
            float h = math.abs(Height.amplitude);
            max = BiasAt(minY - h) + Shape.amplitude;
            min = BiasAt(maxY + h) - Shape.amplitude;
        }
    }

    public sealed class TerrainDensityField : IDensityField
    {
        public TerrainDensitySettings Settings;

        public TerrainDensityField(TerrainDensitySettings settings)
        {
            Settings = settings;
        }

        public float Sample(float3 p) => TerrainDensityData.From(Settings).Sample(p);
    }
}
