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

using System;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Biomes;
using Sovereign.WorldGen.Noise;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Tests for per-biome terracing in <see cref="TerrainShapeStage" />.
/// </summary>
public class TestBiomeTerracing
{
    /// <summary>
    ///     Root seed of the shared synthetic world.
    /// </summary>
    private const ulong Seed = 12345UL;

    /// <summary>
    ///     Builds the shared biome profile with every definition set to the given terrace step.
    /// </summary>
    /// <param name="step">Terrace step in blocks.</param>
    /// <returns>Profile.</returns>
    private static WorldGenProfile Profile(int step)
    {
        var profile = TestProfiles.CreateSmall128Biomes();
        foreach (var definition in profile.Biomes!.Definitions.Values)
        {
            definition.TerraceStep = step;
        }

        return profile;
    }

    /// <summary>
    ///     Shapes the shared synthetic world, optionally supplying the pre-sampled climate fields
    ///     that enable terracing.
    /// </summary>
    /// <param name="profile">Profile.</param>
    /// <param name="withClimate">Whether to supply the climate fields.</param>
    /// <returns>Shaped terrain map.</returns>
    private static TerrainMap Shape(WorldGenProfile profile, bool withClimate)
    {
        var fields = new TerrainFieldStack().Sample(profile.Width, profile.Height,
            SeedDerivation.DeriveSubSeed(Seed, "TerrainFields"), profile.Terrain);
        var continentalness = new ContinentalnessStage().Apply(fields, profile.Width,
            profile.Height, profile.Terrain);
        var climate = withClimate
            ? BiomeStage.SampleClimate(profile.Width, profile.Height,
                SeedDerivation.DeriveSubSeed(Seed, "Biomes"), null)
            : null;
        return new TerrainShapeStage().Apply(fields, continentalness, profile,
            SeedDerivation.DeriveSubSeed(Seed, "TerrainShape"), null, null, default, climate).Map;
    }

    /// <summary>
    ///     Computes the maximum cardinal slope of a cell.
    /// </summary>
    /// <param name="map">Terrain map.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <returns>Maximum absolute height difference to the in-bounds cardinal neighbors.</returns>
    private static int CardinalSlope(TerrainMap map, int x, int y)
    {
        var h = map.Heights[x, y];
        var max = 0;
        if (x > 0) max = Math.Max(max, Math.Abs(h - map.Heights[x - 1, y]));
        if (y > 0) max = Math.Max(max, Math.Abs(h - map.Heights[x, y - 1]));
        if (x < map.Width - 1) max = Math.Max(max, Math.Abs(h - map.Heights[x + 1, y]));
        if (y < map.Height - 1) max = Math.Max(max, Math.Abs(h - map.Heights[x, y + 1]));
        return max;
    }

    [Fact]
    public void Terrace_QuantizesAllLandHeightsToStep()
    {
        var profile = Profile(4);
        var terraced = Shape(profile, true);
        var baseline = Shape(Profile(0), false);

        var land = 0;
        var changed = 0;
        var cliffs = 0;
        var stepPairs = 0;
        for (var y = 0; y < terraced.Height; ++y)
        {
            for (var x = 0; x < terraced.Width; ++x)
            {
                if (terraced.IsOcean[x, y]) continue;

                ++land;
                var relative = terraced.Heights[x, y] - profile.SeaLevelZ;
                Assert.True(relative >= 0, $"Land cell ({x},{y}) sits below sea level.");
                Assert.True(relative % 4 == 0 || terraced.Heights[x, y] == profile.SurfaceMaxZ,
                    $"Land cell ({x},{y}) height {terraced.Heights[x, y]} is off the terrace grid.");
                if (terraced.Heights[x, y] != baseline.Heights[x, y]) ++changed;
                if (terraced.IsCliff[x, y]) ++cliffs;
                if (x + 1 < terraced.Width && !terraced.IsOcean[x + 1, y]
                    && Math.Abs(terraced.Heights[x + 1, y] - terraced.Heights[x, y]) == 4)
                {
                    ++stepPairs;
                }
            }
        }

        Assert.True(land > 0, "The synthetic world has no land.");
        Assert.True(changed > 0, "Terraces changed no heights.");
        Assert.True(stepPairs > 0, "No 4-block terrace faces were produced.");
        Assert.True(cliffs > 0, "No cliff cells were tagged after terracing.");
        for (var y = 0; y < terraced.Height; ++y)
        {
            for (var x = 0; x < terraced.Width; ++x)
            {
                if (terraced.IsCliff[x, y])
                    Assert.True(CardinalSlope(terraced, x, y) >= 2,
                        $"Cliff cell ({x},{y}) has no slope of two or more.");
            }
        }
    }

    [Fact]
    public void Terrace_ZeroStepLeavesHeightsUnchanged()
    {
        var baseline = Shape(Profile(0), false);
        var withClimate = Shape(Profile(0), true);

        Assert.Equal(baseline.Heights, withClimate.Heights);
    }

    [Fact]
    public void Terrace_WithoutClimate_IsSkipped()
    {
        var baseline = Shape(Profile(0), false);
        var stepped = Shape(Profile(4), false);

        Assert.Equal(baseline.Heights, stepped.Heights);
    }
}
