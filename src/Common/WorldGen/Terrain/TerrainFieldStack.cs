// Sovereign Engine
// Copyright (c) 2026 opticfluorine
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System.Threading.Tasks;
using Sovereign.WorldGen.Layout;
using Sovereign.WorldGen.Noise;

namespace Sovereign.WorldGen.Terrain;

/// <summary>
///     Sampled terrain noise fields over the plan footprint.
/// </summary>
public sealed class TerrainFields
{
    /// <summary>
    ///     Continentalness normalized to [0, 1] over the observed field range.
    /// </summary>
    public required float[,] Continentalness { get; init; }

    /// <summary>
    ///     Ridged noise used for mountain crests, in [0, 1].
    /// </summary>
    public required float[,] MountainRidge { get; init; }

    /// <summary>
    ///     High-frequency roughness, in [0, 1].
    /// </summary>
    public required float[,] Roughness { get; init; }
}

/// <summary>
///     Samples the terrain noise fields (continentalness, mountain ridges, roughness)
///     over the plan footprint.
/// </summary>
public sealed class TerrainFieldStack
{
    /// <summary>
    ///     Mountain ridge wavelength as a fraction of the larger footprint dimension.
    /// </summary>
    private const float RidgeWavelengthFactor = 1f / 6f;

    /// <summary>
    ///     Roughness wavelength in blocks.
    /// </summary>
    private const float RoughnessWavelength = 48f;

    /// <summary>
    ///     Number of octaves in the mountain ridge fBm.
    /// </summary>
    private const int RidgeOctaves = 4;

    /// <summary>
    ///     Number of octaves in the roughness fBm.
    /// </summary>
    private const int RoughnessOctaves = 3;

    private const float MaxSuppressionExcess = 2f;

    /// <summary>
    ///     Fraction of the ocean threshold at which the contrast stretch re-anchors it;
    ///     the land band above the threshold is spread across the remainder of [0, 1].
    ///     Calibrated so that the tuned constants keep a continental land fraction at the
    ///     reference footprint.
    /// </summary>
    private const float StretchAnchorScale = 0.85f;

    /// <summary>
    ///     Fraction of the footprint (per axis) that is a guaranteed open-ocean margin:
    ///     cells inside this distance of the border have their continentalness scaled by at
    ///     most the border scale, which sits below the deep-ocean threshold, so no land can
    ///     meet the footprint edge and the edge cutoff never slices a landmass into a
    ///     straight border.
    /// </summary>
    private const float EdgeMarginFraction = 0.045f;

    /// <summary>
    ///     Fraction of the footprint over which the continentalness scale ramps back from
    ///     the border scale to its unmasked value outside the guaranteed margin. Wide enough
    ///     that the coast inside the ramp is decided by the noise field crossing a slowly
    ///     varying threshold, not by a distance iso-contour.
    /// </summary>
    private const float EdgeBandFraction = 0.20f;

    /// <summary>
    ///     Maximum value of the border scale as a fraction of the deep-ocean threshold.
    ///     Scaling by this factor leaves every margin cell below the deep-ocean threshold,
    ///     so the margin is ocean by construction while keeping the seabed's natural relief
    ///     (the scale is multiplicative, not a fixed floor).
    /// </summary>
    private const float EdgeBorderScaleFactor = 0.85f;

    /// <summary>
    ///     Peak variation of the guaranteed ocean margin in footprint fractions. The margin
    ///     boundary follows noise so the coast that forms along it is irregular instead of
    ///     parallel to the footprint border.
    /// </summary>
    private const float EdgeWobbleAmplitude = 0.10f;

    /// <summary>
    ///     Wavelength of the margin wobble noise as a fraction of the larger footprint
    ///     dimension. With <see cref="EdgeWobbleOctaves" /> octaves the wobble puts bays and
    ///     headlands into the margin boundary at continent scale, so the coast that forms
    ///     along it cannot read as a straight cutoff parallel to the footprint border.
    /// </summary>
    private const float EdgeWobbleWavelengthFactor = 0.35f;

    /// <summary>
    ///     Number of octaves in the margin wobble noise.
    /// </summary>
    private const int EdgeWobbleOctaves = 3;

    /// <summary>
    ///     Floor on the wobbled margin so a negative wobble lobe never shrinks the
    ///     guaranteed ocean band to nothing.
    /// </summary>
    private const float EdgeMinMarginFraction = 0.02f;

    /// <summary>
    ///     Samples all terrain fields for the given footprint.
    /// </summary>
    /// <param name="width">Footprint width in blocks.</param>
    /// <param name="height">Footprint height in blocks.</param>
    /// <param name="seed">Sub-seed for field sampling.</param>
    /// <param name="terrain">Terrain generation options.</param>
    /// <param name="layout">Resolved layout fields whose mask is combined into
    /// continentalness, or null for the unmasked path.</param>
    /// <returns>Sampled fields.</returns>
    public TerrainFields Sample(int width, int height, ulong seed, TerrainOptions terrain,
        LayoutFields? layout = null)
    {
        var continentalness = new float[width, height];
        var ridge = new float[width, height];
        var roughness = new float[width, height];

        var maxDimension = System.Math.Max(width, height);
        var continentalnessWavelength = terrain.ContinentalnessWavelengthFactor * maxDimension;
        var ridgeWavelength = RidgeWavelengthFactor * maxDimension;

        var baseNoise = new SeededNoise(seed);
        var warpNoise = new SeededNoise(SeedDerivation.DeriveSubSeed(seed, "TerrainFieldStack.Warp"));
        var ridgeNoise = new SeededNoise(SeedDerivation.DeriveSubSeed(seed, "TerrainFieldStack.Ridge"));
        var roughnessNoise = new SeededNoise(SeedDerivation.DeriveSubSeed(seed, "TerrainFieldStack.Roughness"));

        System.Threading.Tasks.Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; ++x)
            {
                continentalness[x, y] = baseNoise.DomainWarpedFbm(x, y, continentalnessWavelength,
                    terrain.ContinentalnessOctaves, terrain.WarpAmplitudeInner,
                    terrain.WarpAmplitudeOuter);
                ridge[x, y] = ridgeNoise.Ridged(x, y, ridgeWavelength, RidgeOctaves);
                roughness[x, y] = RoughnessOf(roughnessNoise, x, y);
            }
        });

        NormalizeAndStretch(continentalness, width, height, terrain);
        if (layout is { Mask: { } mask })
        {
            ApplyMask(continentalness, mask, layout.Strength, width, height);
        }

        ApplyEdgeFalloff(continentalness, warpNoise, width, height, maxDimension,
            terrain.Thresholds.Ocean);

        return new TerrainFields
        {
            Continentalness = continentalness,
            MountainRidge = ridge,
            Roughness = roughness
        };
    }

    /// <summary>
    ///     Samples the roughness field value at a cell.
    /// </summary>
    /// <param name="noise">Roughness noise source.</param>
    /// <param name="x">X coordinate in blocks.</param>
    /// <param name="y">Y coordinate in blocks.</param>
    /// <returns>Roughness in [0, 1].</returns>
    private static float RoughnessOf(SeededNoise noise, int x, int y)
    {
        var value = noise.Fbm(x, y, RoughnessWavelength, RoughnessOctaves);
        return System.MathF.Abs(value);
    }

    /// <summary>
    ///     Normalizes the continentalness field to [0, 1] over its observed range and applies
    ///     a contrast stretch around the land band so that mid-range differences translate
    ///     into coastline variety instead of concentric bands.
    /// </summary>
    /// <param name="continentalness">Continentalness field, updated in place.</param>
    /// <param name="width">Field width.</param>
    /// <param name="height">Field height.</param>
    /// <param name="terrain">Terrain generation options.</param>
    private static void NormalizeAndStretch(float[,] continentalness, int width, int height,
        TerrainOptions terrain)
    {
        var min = float.MaxValue;
        var max = float.MinValue;
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var value = continentalness[x, y];
                if (value < min) min = value;
                if (value > max) max = value;
            }
        }

        var range = System.MathF.Max(max - min, 1e-6f);
        var oceanThreshold = terrain.Thresholds.Ocean;

        System.Threading.Tasks.Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; ++x)
            {
                var normalized = (continentalness[x, y] - min) / range;
                continentalness[x, y] = ContrastStretch(normalized, oceanThreshold);
            }
        });
    }

    /// <summary>
    ///     Combines the layout mask into the normalized continentalness field additively, so
    ///     that band thresholds keep their meaning and strength interpolates between no
    ///     layout and mask-dominant. Above strength 1 the seed's own continentalness is
    ///     suppressed outside anchors and pulled toward the layout target inside anchors,
    ///     letting an explicit layout dominate a seed's pre-existing landmass instead of
    ///     merging with it.
    /// </summary>
    /// <param name="continentalness">Normalized continentalness field, updated in place.</param>
    /// <param name="mask">Zero-centered layout mask in [0, 1]; 0.5 is neutral.</param>
    /// <param name="strength">Layout strength in [0, 3].</param>
    /// <param name="width">Field width.</param>
    /// <param name="height">Field height.</param>
    private static void ApplyMask(float[,] continentalness, float[,] mask, float strength,
        int width, int height)
    {
        var additive = System.MathF.Min(strength, 1f);
        var excess = System.MathF.Min(System.MathF.Max(strength - 1f, 0f), MaxSuppressionExcess)
                     / MaxSuppressionExcess;

        System.Threading.Tasks.Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; ++x)
            {
                var maskValue = mask[x, y];
                var value = continentalness[x, y] + additive * (maskValue - 0.5f);
                if (excess > 0f)
                {
                    // Anchor influence is 1 at the core of a full-weight anchor and 0 on
                    // unanchored cells. Unanchored cells are suppressed toward the ocean,
                    // while anchored cells are blended toward the layout target.
                    var influence = System.Math.Clamp(2f * (maskValue - 0.5f), 0f, 1f);
                    value *= 1f - excess * (1f - influence);
                    value += (maskValue - value) * (excess * influence);
                }

                continentalness[x, y] = System.Math.Clamp(value, 0f, 1f);
            }
        });
    }

    /// <summary>
    ///     Applies the edge falloff so that the footprint border is always open ocean. The
    ///     falloff is applied after the layout mask so that no anchor can put land near the
    ///     map border regardless of strength. Continentalness is scaled by a distance ramp
    ///     that is multiplicative rather than compressive, so the seabed keeps its natural
    ///     relief instead of flattening into a trench along the border.
    /// </summary>
    /// <param name="continentalness">Continentalness field, updated in place.</param>
    /// <param name="warpNoise">Noise source for the margin wobble.</param>
    /// <param name="width">Field width.</param>
    /// <param name="height">Field height.</param>
    /// <param name="maxDimension">Larger footprint dimension.</param>
    /// <param name="oceanThreshold">Deep-ocean band threshold; the border scale is derived
    ///     from it so the margin is always classified as ocean.</param>
    private static void ApplyEdgeFalloff(float[,] continentalness, SeededNoise warpNoise,
        int width, int height, int maxDimension, float oceanThreshold)
    {
        var wobbleWavelength = EdgeWobbleWavelengthFactor * maxDimension;
        var borderScale = EdgeBorderScaleFactor * oceanThreshold;

        System.Threading.Tasks.Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; ++x)
            {
                var scale = EdgeScale(warpNoise, x, y, width, height, wobbleWavelength, borderScale);
                continentalness[x, y] *= scale;
            }
        });
    }

    /// <summary>
    ///     Applies a monotone smoothstep remap that spreads the land band above the ocean
    ///     threshold across more of [0, 1]. Below the threshold the ocean range is compressed
    ///     toward zero; above it, the range is re-anchored at
    ///     <see cref="StretchAnchorScale" /> times the threshold and eased with smoothstep so
    ///     the remap stays deterministic and C1-continuous.
    /// </summary>
    /// <param name="value">Normalized continentalness in [0, 1].</param>
    /// <param name="oceanThreshold">Ocean band threshold in (0, 1).</param>
    /// <returns>Contrast-stretched value in [0, 1].</returns>
    internal static float ContrastStretch(float value, float oceanThreshold)
    {
        var anchor = StretchAnchorScale * oceanThreshold;
        if (value < oceanThreshold)
        {
            return anchor * SmoothStep(value / oceanThreshold);
        }

        var t = (value - oceanThreshold) / (1f - oceanThreshold);
        return anchor + (1f - anchor) * SmoothStep(t);
    }

    /// <summary>
    ///     Computes the smoothstep easing of a value in [0, 1].
    /// </summary>
    /// <param name="t">Value in [0, 1].</param>
    /// <returns>Eased value in [0, 1].</returns>
    private static float SmoothStep(float t)
    {
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    ///     Computes the continentalness edge scale at a cell. Cells within a noise-wobbled
    ///     guaranteed margin of the border are scaled to at most the border scale, which sits
    ///     below the deep-ocean threshold; beyond the margin the scale eases back to one over
    ///     the band width so the coast itself stays terrain-driven and irregular.
    /// </summary>
    /// <param name="warpNoise">Noise source for the margin wobble.</param>
    /// <param name="x">X coordinate in blocks.</param>
    /// <param name="y">Y coordinate in blocks.</param>
    /// <param name="width">Footprint width.</param>
    /// <param name="height">Footprint height.</param>
    /// <param name="wobbleWavelength">Wavelength of the margin wobble in blocks.</param>
    /// <param name="borderScale">Scale applied at the border and throughout the guaranteed
    ///     margin.</param>
    /// <returns>Scale factor in [borderScale, 1].</returns>
    private static float EdgeScale(SeededNoise warpNoise, int x, int y, int width, int height,
        float wobbleWavelength, float borderScale)
    {
        var distanceX = System.Math.Min(x, width - 1 - x) / (float)width;
        var distanceY = System.Math.Min(y, height - 1 - y) / (float)height;
        var distance = System.Math.Min(distanceX, distanceY);

        var wobble = warpNoise.Fbm(x, y, wobbleWavelength, EdgeWobbleOctaves);
        var margin = System.MathF.Max(EdgeMinMarginFraction,
            EdgeMarginFraction + EdgeWobbleAmplitude * wobble);

        var t = System.Math.Clamp((distance - margin) / EdgeBandFraction, 0f, 1f);
        return borderScale + (1f - borderScale) * (t * t * (3f - 2f * t));
    }
}
