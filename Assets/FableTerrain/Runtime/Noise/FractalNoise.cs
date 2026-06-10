using System;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Settings for fractal Brownian motion built on 3D Perlin noise.
    /// Plain struct so it can later move into a Burst job or be uploaded to a compute shader.
    /// </summary>
    [Serializable]
    public struct FractalNoiseSettings
    {
        public int seed;
        [Tooltip("Base frequency in cycles per world unit. 0.01 = features ~100 units wide.")]
        public float frequency;
        [Range(1, 10)] public int octaves;
        [Tooltip("Frequency multiplier per octave.")]
        public float lacunarity;
        [Tooltip("Amplitude multiplier per octave.")]
        [Range(0f, 1f)] public float gain;
        [Tooltip("Output range is roughly [-amplitude, +amplitude].")]
        public float amplitude;

        public static FractalNoiseSettings Default => new FractalNoiseSettings
        {
            seed = 1337,
            frequency = 0.02f,
            octaves = 4,
            lacunarity = 2f,
            gain = 0.5f,
            amplitude = 10f,
        };
    }

    public static class FractalNoise
    {
        /// <summary>
        /// Fractal 3D Perlin noise, normalized so the result stays within
        /// roughly [-amplitude, +amplitude] regardless of octave count.
        /// </summary>
        public static float Sample(in FractalNoiseSettings s, float3 p)
        {
            // Deterministic per-seed domain offset so different seeds give different terrain.
            var rng = new Unity.Mathematics.Random((uint)math.max(1, s.seed));
            float3 offset = rng.NextFloat3(-10000f, 10000f);

            float sum = 0f;
            float amp = 1f;
            float totalAmp = 0f;
            float freq = s.frequency;

            for (int i = 0; i < s.octaves; i++)
            {
                sum += noise.cnoise(p * freq + offset) * amp;
                totalAmp += amp;
                amp *= s.gain;
                freq *= s.lacunarity;
                // Decorrelate octaves so features do not stack on the same lattice.
                offset += new float3(31.41f, 47.85f, 12.79f);
            }

            return totalAmp > 0f ? (sum / totalAmp) * s.amplitude : 0f;
        }
    }
}
