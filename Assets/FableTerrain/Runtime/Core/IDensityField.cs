using Unity.Mathematics;

namespace FableTerrain
{
    /// <summary>
    /// A scalar density field sampled in world space.
    /// Convention: density &gt; 0 is solid, density &lt; 0 is air, the surface is at density == 0.
    /// </summary>
    public interface IDensityField
    {
        float Sample(float3 worldPos);
    }
}
