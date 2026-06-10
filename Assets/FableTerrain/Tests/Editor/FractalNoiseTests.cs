using NUnit.Framework;
using Unity.Mathematics;

namespace FableTerrain.Tests
{
    public class FractalNoiseTests
    {
        [Test]
        public void SameSeed_IsDeterministic()
        {
            var s = FractalNoiseSettings.Default;
            var p = new float3(12.3f, -45.6f, 78.9f);
            Assert.AreEqual(FractalNoise.Sample(s, p), FractalNoise.Sample(s, p));
        }

        [Test]
        public void DifferentSeeds_GiveDifferentFields()
        {
            var a = FractalNoiseSettings.Default;
            var b = FractalNoiseSettings.Default;
            b.seed = 9001;

            var p = new float3(12.3f, -45.6f, 78.9f);
            Assert.AreNotEqual(FractalNoise.Sample(a, p), FractalNoise.Sample(b, p));
        }

        [Test]
        public void Output_StaysWithinAmplitude()
        {
            var s = FractalNoiseSettings.Default;
            s.amplitude = 10f;

            var rng = new Random(123);
            for (int i = 0; i < 1000; i++)
            {
                float3 p = rng.NextFloat3(-500f, 500f);
                float v = FractalNoise.Sample(s, p);
                Assert.LessOrEqual(math.abs(v), s.amplitude * 1.05f,
                    $"Sample at {p} = {v} exceeded amplitude bound.");
            }
        }

        [Test]
        public void Field_IsContinuous()
        {
            var s = FractalNoiseSettings.Default;
            var rng = new Random(456);
            const float eps = 0.001f;

            for (int i = 0; i < 200; i++)
            {
                float3 p = rng.NextFloat3(-100f, 100f);
                float a = FractalNoise.Sample(s, p);
                float b = FractalNoise.Sample(s, p + new float3(eps, 0f, 0f));
                Assert.Less(math.abs(a - b), 0.5f, "Tiny position change should give tiny value change.");
            }
        }

        [Test]
        public void Output_ActuallyVaries()
        {
            var s = FractalNoiseSettings.Default;
            float min = float.MaxValue, max = float.MinValue;
            var rng = new Random(789);
            for (int i = 0; i < 500; i++)
            {
                float v = FractalNoise.Sample(s, rng.NextFloat3(-500f, 500f));
                min = math.min(min, v);
                max = math.max(max, v);
            }
            Assert.Greater(max - min, s.amplitude * 0.3f, "Noise should produce a meaningful value range.");
        }
    }
}
