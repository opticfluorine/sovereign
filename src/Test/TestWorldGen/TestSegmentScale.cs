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
using System.IO;
using System.Linq;
using Sovereign.EngineCore.Network;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Biomes;
using Sovereign.WorldGen.Decorations;
using Sovereign.WorldGen.Output;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Segment-scale verification: decodes the committed segment blobs of a generated
///     plan and checks the per-block column contract a player standing in the world
///     would observe. These invariants are invisible in a global preview, where each
///     pixel averages many cells.
/// </summary>
[Collection(nameof(SegmentPlanCollection))]
public class TestSegmentScale
{
    private const string Air = SegmentView.Air;

    public TestSegmentScale(SegmentPlanFixture fixture)
    {
        Plan = fixture.Plan;
    }

    private RetainedPlan Plan { get; }

    /// <summary>
    ///     Every land or water column's surface block carries the mapped surface material,
    ///     and the blocks beneath it down to the subsurface depth carry the mapped
    ///     subsurface material wherever they were not carved by a cave.
    /// </summary>
    [Fact]
    public void SurfaceAndSubsurfaceBlocks_MatchMaterialAssignment()
    {
        var plan = Plan.Plan;
        var profile = plan.Profile;
        var map = plan.Terrain;
        var materials = plan.Materials!;
        var checkedColumns = 0L;

        ForEachColumn((x, y, column) =>
        {
            var h = map.Heights[x, y];
            var surface = materials.SurfaceTemplate[x, y];
            var sub = materials.SubSurfaceTemplate[x, y];
            var depth = materials.SubSurfaceDepth[x, y];

            // The surface block may legitimately be removed by a cave mouth; otherwise
            // it must carry the assigned surface material.
            var surfaceBlock = column[h];
            if (surfaceBlock != Air)
            {
                Assert.True(surface == surfaceBlock,
                    $"Surface at ({x},{y}) z={h}: expected {surface}, got {surfaceBlock}");
            }

            for (var z = h - 1; z > h - depth && z > profile.BedrockZ; --z)
            {
                var block = column[z];
                if (block == Air) continue;
                Assert.True(sub == block,
                    $"Subsurface at ({x},{y}) z={z}: expected {sub}, got {block}");
            }

            Assert.Equal(profile.BedrockTemplate, column[profile.BedrockZ]);
            ++checkedColumns;
        });

        Assert.True(checkedColumns > 0);
    }

    /// <summary>
    ///     Every column is solid from bedrock to its surface height, except where the cave
    ///     map carved it. A hole in the seafloor is a violation: the terrain map says the
    ///     surface is at height h, so nothing at or below h may be air without a carve.
    /// </summary>
    [Fact]
    public void ColumnsAreSolidToSurface_UnlessCarvedByCaves()
    {
        var plan = Plan.Plan;
        var profile = plan.Profile;
        var map = plan.Terrain;
        var offenders = new List<string>();
        var checkedCells = 0L;

        ForEachColumn((x, y, column) =>
        {
            var h = map.Heights[x, y];
            for (var z = profile.BedrockZ + 1; z <= h; ++z)
            {
                ++checkedCells;
                if (column[z] != Air) continue;
                if (SegmentView.IsCarved(plan.Caves, x, y, z)) continue;
                offenders.Add($"air at ({x},{y},{z}) below surface h={h} with no carve " +
                              $"(ocean={map.IsOcean[x, y]} lake={map.IsLake[x, y]} river={map.IsRiver[x, y]})");
            }
        });

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} unexplained air cells below the surface, e.g. " +
            string.Join("; ", offenders.Take(5)));
        Assert.True(checkedCells > 0);
    }

    /// <summary>
    ///     Every water-flagged column is water from just above its floor up to its water
    ///     surface, and air above that. Nothing else.
    /// </summary>
    [Fact]
    public void WaterColumns_AreFilledToSurfaceAndCapped()
    {
        var plan = Plan.Plan;
        var map = plan.Terrain;
        var profile = plan.Profile;
        var waterColumns = 0;

        ForEachColumn((x, y, column) =>
        {
            var flagged = map.IsOcean[x, y] || map.IsLake[x, y] || map.IsRiver[x, y];
            var top = WaterTop(plan, x, y);
            var h = map.Heights[x, y];

            for (var z = h + 1; z <= profile.SurfaceMaxZ; ++z)
            {
                var expected = flagged && z <= top ? "Water" : Air;
                Assert.True(expected == column[z],
                    $"({x},{y}) z={z}: expected {expected}, got {column[z]} " +
                    $"(ocean={map.IsOcean[x, y]} lake={map.IsLake[x, y]} river={map.IsRiver[x, y]} h={h} top={top})");
            }

            for (var z = h; z > profile.BedrockZ; --z)
            {
                Assert.NotEqual("Water", column[z]);
            }

            if (flagged) ++waterColumns;
        });

        Assert.True(waterColumns > 100, $"Only {waterColumns} water columns checked.");
    }

    /// <summary>
    ///     No water block sits directly on air anywhere in the committed segments. This
    ///     is the suspended-water invariant; it covers cave cells beneath lakes that the
    ///     generator failed to exclude.
    /// </summary>
    [Fact]
    public void NoWaterBlock_RestsOnAir()
    {
        var plan = Plan.Plan;
        var profile = plan.Profile;
        var offenders = new List<string>();

        ForEachColumn((x, y, column) =>
        {
            for (var z = profile.BedrockZ + 1; z <= profile.SurfaceMaxZ; ++z)
            {
                if (column[z] != "Water") continue;
                if (column[z - 1] == Air)
                {
                    offenders.Add($"water at ({x},{y},{z}) over air (h={plan.Terrain.Heights[x, y]})");
                }
            }
        });

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} water-on-air cells, e.g. {string.Join("; ", offenders.Take(5))}");
    }

    /// <summary>
    ///     Water surface Z of a column: sea level for ocean, the lake surface for lakes,
    ///     the waterfall surface where the column is part of a waterfall rectangle, two
    ///     blocks above the carved river floor otherwise, and the surface height (no water)
    ///     otherwise. Matches the assembler's <c>WaterTopZ</c>.
    /// </summary>
    private static int WaterTop(WorldGenPlan plan, int x, int y)
    {
        var map = plan.Terrain;
        if (map.IsOcean[x, y]) return plan.Profile.SeaLevelZ;
        if (map.IsLake[x, y]) return map.LakeSurfaceZ[x, y];
        if (map.IsRiver[x, y] && map.WaterfallSurfaceZ is { } falls &&
            falls[x, y] != TerrainMap.NoWaterfallSurfaceZ)
            return falls[x, y];
        if (map.IsRiver[x, y]) return map.Heights[x, y] + 2;
        return map.Heights[x, y];
    }

    /// <summary>
    ///     Reads a footprint column's committed blocks by absolute Z, spanning segment
    ///     boundaries. Z values outside the profile range read as air.
    /// </summary>
    private Column ReadColumn(int x, int y)
    {
        var plan = Plan.Plan;
        var profile = plan.Profile;
        var wx = plan.OriginX + x;
        var wy = plan.OriginY + y;
        var blocks = new string[profile.SurfaceMaxZ - profile.BedrockZ + 1];
        Array.Fill(blocks, Air);
        var (minSz, maxSz) = (profile.BedrockZ >> 5, profile.SurfaceMaxZ >> 5);
        for (var sz = minSz; sz <= maxSz; ++sz)
        {
            var segment = Plan.Segment(wx >> 5, wy >> 5, sz);
            for (var dz = 0; dz < 32; ++dz)
            {
                var z = sz * 32 + dz;
                if (z < profile.BedrockZ || z > profile.SurfaceMaxZ) continue;
                blocks[z - profile.BedrockZ] = segment[wx, wy, z];
            }
        }

        return new Column(blocks, profile.BedrockZ);
    }

    /// <summary>
    ///     A footprint column of committed blocks indexed by absolute Z.
    /// </summary>
    private readonly struct Column
    {
        private readonly string[] blocks;
        private readonly int baseZ;

        public Column(string[] blocks, int baseZ)
        {
            this.blocks = blocks;
            this.baseZ = baseZ;
        }

        public string this[int z] => blocks[z - baseZ];
    }

    /// <summary>
    ///     Invokes the callback for every footprint column.
    /// </summary>
    private void ForEachColumn(Action<int, int, Column> body)
    {
        var plan = Plan.Plan;
        for (var y = 0; y < plan.Profile.Height; ++y)
        {
            for (var x = 0; x < plan.Profile.Width; ++x)
            {
                body(x, y, ReadColumn(x, y));
            }
        }
    }

    /// <summary>
    ///     Placed decorations satisfy the contract: sitting on the surface top, outside
    ///     water and cliffs, in a biome whose pool declares the template, and at least
    ///     the template's minimum spacing from every other placement of that template.
    /// </summary>
    [Fact]
    public void Decorations_RespectSpacingSurfaceAndBiomePool()
    {
        var plan = Plan.Plan;
        var map = plan.Terrain;
        var biomes = plan.Biomes!;
        var options = plan.Profile.Biomes!;
        var decorations = plan.Decorations!;

        var rows = MessageConfig.DeserializeMsgPack<List<StagedDecoration>>(
            File.ReadAllBytes(Path.Combine(Plan.StagingDirectory, "decorations.bin")))!;
        Assert.Equal(decorations.Count, rows.Count);

        foreach (var placement in decorations)
        {
            var (x, y) = (placement.X, placement.Y);
            Assert.Equal(map.Heights[x, y] + 1, placement.Z);
            Assert.False(map.IsOcean[x, y]);
            Assert.False(map.IsLake[x, y]);
            Assert.False(map.IsRiver[x, y]);
            Assert.False(map.IsCliff[x, y]);
            Assert.Equal(biomes.Biome[x, y], placement.Biome);

            var definition = options.Definitions[placement.Biome.ToString()];
            var declared = definition.Decorations!.FirstOrDefault(d => d.Template == placement.TemplateName);
            Assert.NotNull(declared);

            // Slope limit: max height difference to the 4-neighbors.
            var slope = 0;
            if (x > 0) slope = Math.Max(slope, Math.Abs(map.Heights[x - 1, y] - map.Heights[x, y]));
            if (y > 0) slope = Math.Max(slope, Math.Abs(map.Heights[x, y - 1] - map.Heights[x, y]));
            if (x < map.Width - 1) slope = Math.Max(slope, Math.Abs(map.Heights[x + 1, y] - map.Heights[x, y]));
            if (y < map.Height - 1) slope = Math.Max(slope, Math.Abs(map.Heights[x, y + 1] - map.Heights[x, y]));
            Assert.True(slope <= declared!.MaxSlope,
                $"{placement.TemplateName} at ({x},{y}) slope {slope} exceeds max {declared.MaxSlope}");
        }

        // Chebyshev minimum spacing per template, using a sweep over Y so the check is
        // O(n log n) rather than quadratic.
        foreach (var group in decorations.GroupBy(d => d.TemplateName))
        {
            var minSpacing = options.Definitions.Values
                .SelectMany(d => d.Decorations ?? new List<DecorationOptions>())
                .First(d => d.Template == group.Key).MinSpacing;
            var sorted = group.OrderBy(p => p.Y).ThenBy(p => p.X).ToList();
            for (var i = 0; i < sorted.Count; ++i)
            {
                for (var j = i + 1; j < sorted.Count; ++j)
                {
                    var a = sorted[i];
                    var b = sorted[j];
                    if (b.Y - a.Y >= minSpacing) break;
                    var chebyshev = Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
                    Assert.True(chebyshev >= minSpacing,
                        $"{group.Key} at ({a.X},{a.Y}) and ({b.X},{b.Y}) violate min spacing {minSpacing}");
                }
            }
        }
    }
}
