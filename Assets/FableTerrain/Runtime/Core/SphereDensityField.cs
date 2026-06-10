using Unity.Mathematics;

namespace FableTerrain
{
    /// <summary>
    /// Analytic sphere SDF. The ground truth for validating the mesher:
    /// every generated vertex must sit within one voxel of the radius,
    /// and every normal must point away from the center.
    /// </summary>
    public sealed class SphereDensityField : IDensityField
    {
        public float3 Center;
        public float Radius;

        public SphereDensityField(float3 center, float radius)
        {
            Center = center;
            Radius = radius;
        }

        public float Sample(float3 worldPos)
        {
            return Radius - math.distance(worldPos, Center);
        }
    }
}
