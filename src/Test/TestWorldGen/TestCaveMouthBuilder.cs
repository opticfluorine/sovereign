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

using System.Collections.Generic;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Biomes;
using Sovereign.WorldGen.Caves;
using Sovereign.WorldGen.Noise;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Tests for the surface mouth builder.
/// </summary>
public class TestCaveMouthBuilder
{
    /// <summary>
    ///     Synthetic map size used by the tests.
    /// </summary>
    private const int MapSize = 256;

    [Fact]
    public void BuildMouths_ValidSiteProducesOpeningWithStairs()
    {
        var levels = DryLevels();
        var terrain = FlatMouthTerrain();
        var biomes = GrasslandBiomes();

        var options = new CaveOptions { SurfaceMouths = 1 };
        var mouths = new CaveMouthBuilder().BuildMouths(levels, terrain, biomes, options,
            SeedDerivation.DeriveSubSeed(42UL, "Caves.Mouths"));

        var mouth = Assert.Single(mouths);
        Assert.Equal(-4, mouth.SurfaceZ);
        Assert.InRange(mouth.FloorZ, -18, -14);

        // The 2x2 opening is forced open on the shallowest level.
        foreach (var (x, y) in new[] { (mouth.X, mouth.Y), (mouth.X + 1, mouth.Y),
                     (mouth.X, mouth.Y + 1), (mouth.X + 1, mouth.Y + 1) })
        {
            Assert.True(levels[0].Open[x, y], $"Mouth column ({x},{y}) should be open.");
        }

        // Interior stairs ascend one block per step to the surface.
        var allSteps = new List<int>();
        foreach (var column in mouth.Columns)
        {
            for (var i = 1; i < column.StepZs.Count; ++i)
            {
                Assert.Equal(4, column.StepZs[i] - column.StepZs[i - 1]);
            }

            allSteps.AddRange(column.StepZs);
        }

        allSteps.Sort();
        Assert.Equal(mouth.SurfaceZ - mouth.FloorZ, allSteps.Count);
        for (var i = 0; i < allSteps.Count; ++i)
        {
            Assert.Equal(mouth.FloorZ + i + 1, allSteps[i]);
        }
    }

    [Fact]
    public void BuildMouths_WaterNearby_SiteIsRejected()
    {
        var levels = DryLevels();
        var terrain = FlatMouthTerrain();
        var biomes = GrasslandBiomes();

        // A river row through every jittered scan site: any site is within the exclusion
        // radius of its own river row.
        foreach (var (sx, sy) in ScanSites())
        {
            for (var dx = -16; dx <= 16; ++dx)
            {
                var x = sx + dx;
                if (x < 0 || x >= MapSize) continue;
                terrain.IsRiver[x, sy] = true;
            }
        }

        var options = new CaveOptions { SurfaceMouths = 1 };
        var mouths = new CaveMouthBuilder().BuildMouths(levels, terrain, biomes, options,
            SeedDerivation.DeriveSubSeed(42UL, "Caves.Mouths"));

        Assert.Empty(mouths);
    }

    [Fact]
    public void BuildMouths_BeachBiome_SiteIsRejected()
    {
        var levels = DryLevels();
        var terrain = FlatMouthTerrain();
        var biomes = GrasslandBiomes();
        foreach (var (sx, sy) in ScanSites())
        {
            biomes.Biome[sx, sy] = BiomeId.Beach;
            biomes.Biome[sx + 1, sy] = BiomeId.Beach;
            biomes.Biome[sx, sy + 1] = BiomeId.Beach;
            biomes.Biome[sx + 1, sy + 1] = BiomeId.Beach;
        }

        var options = new CaveOptions { SurfaceMouths = 1 };
        var mouths = new CaveMouthBuilder().BuildMouths(levels, terrain, biomes, options,
            SeedDerivation.DeriveSubSeed(42UL, "Caves.Mouths"));

        Assert.Empty(mouths);
    }

    /// <summary>
    ///     Creates two dry levels with a 16-block base gap and open cells over the whole
    ///     map, standing in for post-repair level maps.
    /// </summary>
    /// <returns>Level maps.</returns>
    private static List<CaveLevelMap> DryLevels()
    {
        var levels = new List<CaveLevelMap>
        {
            MakeOpenLevel(-16),
            MakeOpenLevel(-32)
        };
        return levels;
    }

    /// <summary>
    ///     Creates a fully open level map with a constant floor.
    /// </summary>
    /// <param name="baseFloorZ">Base floor Z.</param>
    /// <returns>Level map.</returns>
    private static CaveLevelMap MakeOpenLevel(int baseFloorZ)
    {
        var open = new bool[MapSize, MapSize];
        var floorZ = new int[MapSize, MapSize];
        var carveHeight = new byte[MapSize, MapSize];
        var worley = new byte[MapSize, MapSize];
        var waterExcluded = new bool[MapSize, MapSize];
        for (var y = 1; y < MapSize - 1; ++y)
        {
            for (var x = 1; x < MapSize - 1; ++x)
            {
                open[x, y] = true;
                floorZ[x, y] = baseFloorZ;
                carveHeight[x, y] = 2;
            }
        }

        return new CaveLevelMap
        {
            Width = MapSize,
            Height = MapSize,
            BaseFloorZ = baseFloorZ,
            Headroom = 2,
            Open = open,
            FloorZ = floorZ,
            CarveHeight = carveHeight,
            Worley = worley,
            WaterExcluded = waterExcluded
        };
    }

    /// <summary>
    ///     Creates flat terrain at height -4: low enough for a mouth within the 12-block
    ///     depth limit above a floor of -16, with slope zero and no water.
    /// </summary>
    /// <returns>Terrain map.</returns>
    private static TerrainMap FlatMouthTerrain()
    {
        var terrain = TestTerrainMaps.Create(MapSize, MapSize);
        for (var y = 0; y < MapSize; ++y)
        {
            for (var x = 0; x < MapSize; ++x)
            {
                terrain.Heights[x, y] = -4;
            }
        }

        return terrain;
    }

    /// <summary>
    ///     Creates a biome map that classifies every cell as grassland.
    /// </summary>
    /// <returns>Biome map.</returns>
    private static BiomeMap GrasslandBiomes()
    {
        var biomes = new BiomeId[MapSize, MapSize];
        for (var y = 0; y < MapSize; ++y)
        {
            for (var x = 0; x < MapSize; ++x)
            {
                biomes[x, y] = BiomeId.Grassland;
            }
        }

        return new BiomeMap { Width = MapSize, Height = MapSize, Biome = biomes };
    }

    /// <summary>
    ///     Replays the jittered mouth site scan to expose the site coordinates to tests.
    /// </summary>
    /// <returns>Site coordinates in scan order.</returns>
    private static List<(int X, int Y)> ScanSites()
    {
        var state = SeedDerivation.DeriveSubSeed(42UL, "Caves.Mouths");
        var sites = new List<(int X, int Y)>();
        for (var gy = 0; gy * 64 < MapSize; ++gy)
        {
            for (var gx = 0; gx * 64 < MapSize; ++gx)
            {
                var jx = (int)(SeedDerivation.Next(ref state) % 33) - 16;
                var jy = (int)(SeedDerivation.Next(ref state) % 33) - 16;
                sites.Add((
                    System.Math.Clamp(gx * 64 + jx, 1, MapSize - 2),
                    System.Math.Clamp(gy * 64 + jy, 1, MapSize - 2)));
            }
        }

        return sites;
    }
}
