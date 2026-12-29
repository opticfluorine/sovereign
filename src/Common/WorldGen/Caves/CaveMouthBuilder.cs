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
using System.Collections.Generic;
using Sovereign.WorldGen.Biomes;
using Sovereign.WorldGen.Noise;
using Sovereign.WorldGen.Terrain;

namespace Sovereign.WorldGen.Caves;

/// <summary>
///     Places surface mouths on the shallowest cave level: a 2x2 open shaft from the
///     surface down to the level, with interior spiral stairs cut into the shaft wall.
///     All steps rise exactly one block per cell.
/// </summary>
public sealed class CaveMouthBuilder
{
    /// <summary>
    ///     Grid spacing of the jittered site scan, in blocks.
    /// </summary>
    private const int SiteGridSpacing = 64;

    /// <summary>
    ///     Maximum seeded jitter of a site off its grid point, in blocks.
    /// </summary>
    private const int SiteJitter = 16;

    /// <summary>
    ///     Headroom in blocks carved above each mouth step.
    /// </summary>
    private const int MouthHeadroom = 2;

    /// <summary>
    ///     Builds the surface mouths on the shallowest level.
    /// </summary>
    /// <param name="levels">Per-level carved maps, ordered from top to bottom.</param>
    /// <param name="terrain">Terrain map with heights and water flags populated.</param>
    /// <param name="biomes">Classified biome map, or null when biomes are not configured.</param>
    /// <param name="options">Cave generation options.</param>
    /// <param name="seed">Sub-seed for mouth placement.</param>
    /// <returns>Placed mouths.</returns>
    public List<CaveMouth> BuildMouths(IReadOnlyList<CaveLevelMap> levels, TerrainMap terrain,
        BiomeMap? biomes, CaveOptions options, ulong seed)
    {
        var mouths = new List<CaveMouth>();
        if (options.SurfaceMouths <= 0 || levels.Count == 0) return mouths;

        var level = levels[0];
        var state = seed;

        foreach (var (x, y) in SiteScan(terrain.Width, terrain.Height, ref state))
        {
            if (mouths.Count >= options.SurfaceMouths) break;
            if (!IsValidMouthSite(level, terrain, biomes, options, x, y)) continue;

            var mouth = BuildMouth(levels[0], terrain, x, y);
            mouths.Add(mouth);
        }

        return mouths;
    }

    /// <summary>
    ///     Determines whether the site admits a surface mouth.
    /// </summary>
    /// <param name="level">Shallowest cave level map.</param>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="biomes">Classified biome map, or null when biomes are not configured.</param>
    /// <param name="options">Cave generation options.</param>
    /// <param name="x">Site X coordinate.</param>
    /// <param name="y">Site Y coordinate.</param>
    /// <returns>true if the site is valid, false otherwise.</returns>
    private static bool IsValidMouthSite(CaveLevelMap level, TerrainMap terrain,
        BiomeMap? biomes, CaveOptions options, int x, int y)
    {
        if (x + 1 >= terrain.Width || y + 1 >= terrain.Height) return false;
        if (terrain.IsOcean[x, y]) return false;
        if (SlopeOf(terrain, x, y) > 1) return false;
        if (HasWaterWithin(terrain, x, y, options.MouthMinLandDistance)) return false;
        if (biomes is not null
            && (biomes.Biome[x, y] is BiomeId.Beach or BiomeId.Snowcap
                || biomes.Biome[x + 1, y] is BiomeId.Beach or BiomeId.Snowcap
                || biomes.Biome[x, y + 1] is BiomeId.Beach or BiomeId.Snowcap
                || biomes.Biome[x + 1, y + 1] is BiomeId.Beach or BiomeId.Snowcap))
        {
            return false;
        }

        var floorZ = level.FloorZ[x, y];
        var surfaceZ = terrain.Heights[x, y];
        return surfaceZ - floorZ <= options.MaxMouthDepthZ;
    }

    /// <summary>
    ///     Builds one surface mouth and forces its 2x2 columns open on the shallowest level.
    /// </summary>
    /// <param name="level">Shallowest cave level map, updated in place.</param>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="x">Upper-left X coordinate of the 2x2 shaft.</param>
    /// <param name="y">Upper-left Y coordinate of the 2x2 shaft.</param>
    /// <returns>The mouth.</returns>
    private static CaveMouth BuildMouth(CaveLevelMap level, TerrainMap terrain, int x, int y)
    {
        var floorZ = level.FloorZ[x, y];
        // The mouth ceiling must clear the tallest of the four columns; the anchor's
        // own height leaves a lip of surface blocks on any higher neighbor.
        var surfaceZ = Math.Max(Math.Max(terrain.Heights[x, y], terrain.Heights[x + 1, y]),
            Math.Max(terrain.Heights[x, y + 1], terrain.Heights[x + 1, y + 1]));

        var columns = new List<CaveStairColumn>();
        var cells = new List<(int X, int Y)>();
        var index = 0;
        foreach (var (cx, cy) in new[]
                 {
                     (x, y), (x + 1, y), (x, y + 1), (x + 1, y + 1)
                 })
        {
            cells.Add((cx, cy));
            var stepZs = new List<int>();
            for (var z = floorZ + index + 1; z <= surfaceZ; z += 4)
            {
                stepZs.Add(z);
            }

            if (stepZs.Count > 0)
            {
                columns.Add(new CaveStairColumn
                {
                    X = cx,
                    Y = cy,
                    StepZs = stepZs
                });
            }

            ++index;
        }

        // The mouth bottoms out on the cave level: force the 2x2 columns open there.
        var touched = new List<(int X, int Y)>();
        foreach (var (cx, cy) in cells)
        {
            if (level.Open[cx, cy]) continue;
            level.Open[cx, cy] = true;
            level.CarveHeight[cx, cy] = (byte)Math.Max(level.Headroom, MouthHeadroom);
            touched.Add((cx, cy));
        }

        FloorSlopePass.Apply(touched, level.Open, level.FloorZ, level.Width, level.Height,
            level.BaseFloorZ, CaveLevelGenerator.MaxFloorDeviation);

        return new CaveMouth
        {
            X = x,
            Y = y,
            SurfaceZ = surfaceZ,
            FloorZ = floorZ,
            Headroom = MouthHeadroom,
            Columns = columns
        };
    }

    /// <summary>
    ///     Enumerates the jittered site scan grid in seeded shuffle order. Shuffling
    ///     distributes selected sites across the whole footprint instead of clustering
    ///     them at the scan origin; the shuffle is deterministic for a given state.
    /// </summary>
    /// <param name="width">Map width in blocks.</param>
    /// <param name="height">Map height in blocks.</param>
    /// <param name="state">Jitter stream state; advanced with each drawn jitter.</param>
    /// <returns>Site coordinates in visitation order.</returns>
    private static List<(int X, int Y)> SiteScan(int width, int height, ref ulong state)
    {
        var sites = new List<(int X, int Y)>();
        for (var gy = 0; gy * SiteGridSpacing < height; ++gy)
        {
            for (var gx = 0; gx * SiteGridSpacing < width; ++gx)
            {
                var jx = (int)(SeedDerivation.Next(ref state) % (2 * SiteJitter + 1)) - SiteJitter;
                var jy = (int)(SeedDerivation.Next(ref state) % (2 * SiteJitter + 1)) - SiteJitter;
                var x = Math.Clamp(gx * SiteGridSpacing + jx, 1, width - 2);
                var y = Math.Clamp(gy * SiteGridSpacing + jy, 1, height - 2);
                sites.Add((x, y));
            }
        }

        // Fisher-Yates shuffle on the same stream: deterministic, unbiased ordering.
        for (var i = sites.Count - 1; i > 0; --i)
        {
            var j = (int)(SeedDerivation.Next(ref state) % (ulong)(i + 1));
            (sites[i], sites[j]) = (sites[j], sites[i]);
        }

        return sites;
    }

    /// <summary>
    ///     Computes the surface slope of a column: the maximum height difference to its
    ///     in-bounds 4-neighbors.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="x">Column X coordinate.</param>
    /// <param name="y">Column Y coordinate.</param>
    /// <returns>Slope in blocks.</returns>
    private static int SlopeOf(TerrainMap terrain, int x, int y)
    {
        var h = terrain.Heights[x, y];
        var slope = 0;
        if (x > 0) slope = Math.Max(slope, Math.Abs(terrain.Heights[x - 1, y] - h));
        if (y > 0) slope = Math.Max(slope, Math.Abs(terrain.Heights[x, y - 1] - h));
        if (x < terrain.Width - 1) slope = Math.Max(slope, Math.Abs(terrain.Heights[x + 1, y] - h));
        if (y < terrain.Height - 1) slope = Math.Max(slope, Math.Abs(terrain.Heights[x, y + 1] - h));
        return slope;
    }

    /// <summary>
    ///     Determines whether any water, bank, river, or ocean cell lies within the given
    ///     Chebyshev distance of the site.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="x">Site X coordinate.</param>
    /// <param name="y">Site Y coordinate.</param>
    /// <param name="distance">Exclusion radius in cells.</param>
    /// <returns>true if water is within the radius, false otherwise.</returns>
    private static bool HasWaterWithin(TerrainMap terrain, int x, int y, int distance)
    {
        var minX = Math.Max(x - distance, 0);
        var minY = Math.Max(y - distance, 0);
        var maxX = Math.Min(x + distance, terrain.Width - 1);
        var maxY = Math.Min(y + distance, terrain.Height - 1);
        for (var cy = minY; cy <= maxY; ++cy)
        {
            for (var cx = minX; cx <= maxX; ++cx)
            {
                if (terrain.IsRiver[cx, cy] || terrain.IsLake[cx, cy] || terrain.IsBank[cx, cy]
                    || terrain.IsOcean[cx, cy])
                {
                    return true;
                }
            }
        }

        return false;
    }
}
