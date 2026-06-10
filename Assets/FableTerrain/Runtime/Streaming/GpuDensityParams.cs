using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// CPU-side mirror of the density-model uniforms in FableDensity.hlsl.
    /// Precomputes the per-seed domain offsets exactly as
    /// <see cref="FractalNoise.Sample"/> does (Unity.Mathematics.Random), so the
    /// shader never needs a Random port. Rebuild whenever the density settings
    /// change (same place <see cref="TerrainDensityData"/> is rebuilt).
    /// </summary>
    public struct GpuDensityParams
    {
        public float FloorHeight;
        public float CeilingHeight;
        public float VerticalBias;
        public NoiseParams Shape;
        public NoiseParams Height;

        public struct NoiseParams
        {
            public float3 Offset;
            public float Frequency;
            public int Octaves;
            public float Lacunarity;
            public float Gain;
            public float Amplitude;

            public static NoiseParams From(in FractalNoiseSettings s)
            {
                // Must match FractalNoise.Sample's seed-to-offset derivation.
                var rng = new Unity.Mathematics.Random((uint)math.max(1, s.seed));
                return new NoiseParams
                {
                    Offset = rng.NextFloat3(-10000f, 10000f),
                    Frequency = s.frequency,
                    Octaves = s.octaves,
                    Lacunarity = s.lacunarity,
                    Gain = s.gain,
                    Amplitude = s.amplitude,
                };
            }
        }

        public static GpuDensityParams From(in TerrainDensityData data) => new GpuDensityParams
        {
            FloorHeight = data.FloorHeight,
            CeilingHeight = data.CeilingHeight,
            VerticalBias = data.VerticalBias,
            Shape = NoiseParams.From(data.Shape),
            Height = NoiseParams.From(data.Height),
        };

        public void Apply(ComputeShader shader)
        {
            shader.SetFloat("_FloorHeight", FloorHeight);
            shader.SetFloat("_CeilingHeight", CeilingHeight);
            shader.SetFloat("_VerticalBias", VerticalBias);

            shader.SetVector("_ShapeOffset", new Vector4(Shape.Offset.x, Shape.Offset.y, Shape.Offset.z, 0f));
            shader.SetFloat("_ShapeFrequency", Shape.Frequency);
            shader.SetInt("_ShapeOctaves", Shape.Octaves);
            shader.SetFloat("_ShapeLacunarity", Shape.Lacunarity);
            shader.SetFloat("_ShapeGain", Shape.Gain);
            shader.SetFloat("_ShapeAmplitude", Shape.Amplitude);

            shader.SetVector("_HeightOffset", new Vector4(Height.Offset.x, Height.Offset.y, Height.Offset.z, 0f));
            shader.SetFloat("_HeightFrequency", Height.Frequency);
            shader.SetInt("_HeightOctaves", Height.Octaves);
            shader.SetFloat("_HeightLacunarity", Height.Lacunarity);
            shader.SetFloat("_HeightGain", Height.Gain);
            shader.SetFloat("_HeightAmplitude", Height.Amplitude);
        }
    }
}
