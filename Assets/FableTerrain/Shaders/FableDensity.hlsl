#ifndef FABLE_DENSITY_INCLUDED
#define FABLE_DENSITY_INCLUDED

#include "FableNoise.hlsl"

// Mirrors TerrainDensityData (Runtime/Core/TerrainDensityField.cs). All values
// are set from GpuDensityParams; the per-seed domain offsets are precomputed on
// the CPU so the shader never needs Unity.Mathematics.Random.
float _FloorHeight;
float _CeilingHeight;
float _VerticalBias;

float3 _ShapeOffset;
float _ShapeFrequency;
int _ShapeOctaves;
float _ShapeLacunarity;
float _ShapeGain;
float _ShapeAmplitude;

float3 _HeightOffset;
float _HeightFrequency;
int _HeightOctaves;
float _HeightLacunarity;
float _HeightGain;
float _HeightAmplitude;

// TerrainDensityData.BiasAt
float FableBiasAt(float y)
{
    float band = max(1e-3, _CeilingHeight - _FloorHeight);
    float t = saturate((y - _FloorHeight) / band);
    return _VerticalBias * (1.0 - 2.0 * t);
}

// TerrainDensityData.Sample: density(p) = bias(y - heightNoise2D(x,z)) + shapeNoise3D(p)
float FableSampleDensity(float3 p)
{
    float heightOffset = _HeightAmplitude != 0.0
        ? FableFractalNoise(float3(p.x, 0.0, p.z), _HeightOffset, _HeightFrequency,
                            _HeightOctaves, _HeightLacunarity, _HeightGain, _HeightAmplitude)
        : 0.0;
    return FableBiasAt(p.y - heightOffset)
        + FableFractalNoise(p, _ShapeOffset, _ShapeFrequency,
                            _ShapeOctaves, _ShapeLacunarity, _ShapeGain, _ShapeAmplitude);
}

#endif // FABLE_DENSITY_INCLUDED
