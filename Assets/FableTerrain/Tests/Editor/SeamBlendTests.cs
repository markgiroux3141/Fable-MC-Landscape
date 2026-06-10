using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;

namespace FableTerrain.Tests
{
    public class SeamBlendTests
    {
        const int Res = 4; // 7 samples per axis padded

        static int Idx(int x, int y, int z)
        {
            int n = Res + 3;
            return x + n * (y + n * z);
        }

        static NativeArray<float> MakeGrid()
        {
            int n = Res + 3;
            var grid = new NativeArray<float>(n * n * n, Allocator.TempJob);
            // Distinct, deterministic values everywhere.
            for (int z = 0; z < n; z++)
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        grid[Idx(x, y, z)] = x * 1.7f + y * 0.31f + z * 5.3f + (x * y * z) * 0.011f;
            return grid;
        }

        static void Run(NativeArray<float> grid, int mask)
        {
            new SeamBlendJob { Density = grid, Resolution = Res, SeamMask = mask }
                .Schedule().Complete();
        }

        [Test]
        public void BlendsOddSamplesOnMaskedFaceOnly()
        {
            var original = MakeGrid();
            var grid = MakeGrid();
            Run(grid, 1 << 0); // -X face: padded x == 1

            try
            {
                int n = Res + 3;
                for (int z = 0; z < n; z++)
                {
                    for (int y = 0; y < n; y++)
                    {
                        for (int x = 0; x < n; x++)
                        {
                            float actual = grid[Idx(x, y, z)];
                            // Everything off the -X face must be untouched.
                            bool onFace = x == 1 &&
                                          y >= 1 && y <= Res + 1 &&
                                          z >= 1 && z <= Res + 1;
                            if (!onFace)
                            {
                                Assert.AreEqual(original[Idx(x, y, z)], actual, 0f,
                                    $"Sample off the masked face changed at ({x},{y},{z}).");
                                continue;
                            }

                            int u = y - 1, v = z - 1;
                            bool oddU = (u & 1) == 1, oddV = (v & 1) == 1;
                            float expected;
                            if (oddU && oddV)
                                expected = 0.25f * (original[Idx(1, y - 1, z - 1)] + original[Idx(1, y + 1, z - 1)] +
                                                    original[Idx(1, y - 1, z + 1)] + original[Idx(1, y + 1, z + 1)]);
                            else if (oddU)
                                expected = 0.5f * (original[Idx(1, y - 1, z)] + original[Idx(1, y + 1, z)]);
                            else if (oddV)
                                expected = 0.5f * (original[Idx(1, y, z - 1)] + original[Idx(1, y, z + 1)]);
                            else
                                expected = original[Idx(x, y, z)]; // even-even: untouched

                            Assert.AreEqual(expected, actual, 1e-5f,
                                $"Wrong blended value at face sample ({x},{y},{z}).");
                        }
                    }
                }
            }
            finally
            {
                original.Dispose();
                grid.Dispose();
            }
        }

        [Test]
        public void ZeroMask_ChangesNothing()
        {
            var original = MakeGrid();
            var grid = MakeGrid();
            Run(grid, 0);

            try
            {
                for (int i = 0; i < grid.Length; i++)
                    Assert.AreEqual(original[i], grid[i], 0f);
            }
            finally
            {
                original.Dispose();
                grid.Dispose();
            }
        }

        [Test]
        public void BlendedFace_MatchesCoarseInterpolationExactly()
        {
            // The even face samples are the coarse samples; after blending, every
            // odd sample must be the exact bilinear interpolation of them - that
            // equality is what closes the cracks.
            var grid = MakeGrid();
            Run(grid, 1 << 3); // +Y face: padded y == Res + 1

            try
            {
                int a = Res + 1;
                for (int v = 0; v <= Res; v += 2)
                {
                    for (int u = 0; u <= Res - 2; u += 2)
                    {
                        // Along u between two coarse samples: midpoint must be their average.
                        float left = grid[Idx(u + 1, a, v + 1)];
                        float midpoint = grid[Idx(u + 2, a, v + 1)];
                        float right = grid[Idx(u + 3, a, v + 1)];
                        Assert.AreEqual(0.5f * (left + right), midpoint, 1e-5f);
                    }
                }
            }
            finally
            {
                grid.Dispose();
            }
        }
    }
}
