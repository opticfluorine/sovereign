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
using Sovereign.WorldGen;
using Sovereign.WorldGen.Biomes;
using Sovereign.WorldGen.Hydrology;
using Sovereign.WorldGen.Layout;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Shares one full-scale plan generated from the shipped <c>threelands.json</c>
///     profile across the region-scale tests.
/// </summary>
[CollectionDefinition(nameof(FullScaleCollection))]
public sealed class FullScaleCollection : ICollectionFixture<FullScaleFixture>;

/// <summary>
///     Generates the full-scale plan once. Opt-in: tagged <see cref="TestCategory.FullScale" />
///     so the default run excludes it.
/// </summary>
public sealed class FullScaleFixture : IDisposable
{
    /// <summary>
    ///     Seed of the full-scale plan. Chosen once; changing it is a baseline change.
    /// </summary>
    public const ulong Seed = 12345;

    /// <summary>
    ///     Footprint side of the region-scale plan. The shipped profile is 2048; a 2048
    ///     plan peaks near 7 GB resident because every pipeline stage allocates
    ///     footprint-sized intermediate fields. Quarter-scale keeps the shipped terrain
    ///     and biome parameters exercised while bounding peak memory to a small host.
    /// </summary>
    public const int Footprint = 1024;

    /// <summary>
    ///     The retained full-scale plan.
    /// </summary>
    public RetainedPlan Plan { get; }

    public FullScaleFixture()
    {
        var profile = new ProfileLoader(ShippedProfileDirectory()).Load("threelands");
        profile.Width = Footprint;
        profile.Height = Footprint;
        Plan = RetainedPlan.Run(profile, "threelands", Seed);
    }

    /// <summary>
    ///     Directory of the shipped profiles as copied to the test output.
    /// </summary>
    /// <returns>Absolute path.</returns>
    public static string ShippedProfileDirectory()
    {
        return Path.Combine(AppContext.BaseDirectory, "Data", "Worldgen");
    }

    public void Dispose()
    {
        Plan.Dispose();
    }
}

/// <summary>
///     Region-scale verification of the shipped profile parameters at a quarter-scale
///     footprint. The global preview downsamples several cells per pixel, so features the
///     size of a segment (coastlines, rivers, beaches, cave mouths) vanish in it. These
///     tests assert them directly on the plan data and on committed segment blocks.
/// </summary>
[Trait(TestCategory.Name, TestCategory.FullScale)]
[Collection(nameof(FullScaleCollection))]
public class TestRegionScale
{
    private const string Air = SegmentView.Air;

    public TestRegionScale(FullScaleFixture fixture)
    {
        Plan = fixture.Plan;
    }

    private RetainedPlan Plan { get; }

    /// <summary>
    ///     Every significant layout anchor has a significant land mass within the match
    ///     radius. The profile specifies three continents; the generator must place
    ///     them. A warning in the report means the layout was not honored.
    /// </summary>
    [Fact]
    public void Layout_EverySignificantAnchorMatchesAMass()
    {
        var report = Plan.Plan.Statistics.Layout;
        Assert.NotNull(report);

        var anchors = Plan.Plan.Profile.Layout!.Anchors;
        Assert.NotNull(anchors);
        var significant = anchors.Where(a => a.Weight >= LayoutValidator.SignificantWeight).ToList();
        Assert.True(significant.Count >= 3, "threelands must specify at least three significant anchors.");

        var unmatched = report.Anchors
            .Where(a => a.Weight >= LayoutValidator.SignificantWeight && !a.Matched)
            .Select(a => $"#{a.Index + 1} ({a.X:F2}, {a.Y:F2})")
            .ToList();
        Assert.True(unmatched.Count == 0,
            $"Layout not honored: {unmatched.Count} of {significant.Count} anchors matched no land mass " +
            $"(report: {report.MassCount} masses, {string.Join("; ", report.Warnings)}). Unmatched: {string.Join(", ", unmatched)}");
        Assert.Empty(report.Warnings);
    }

    /// <summary>
    ///     Every biome reachable through the Whittaker table or a terrain override
    ///     appears somewhere in the plan: no biome is dead configuration.
    /// </summary>
    [Fact]
    public void Biomes_EveryConfiguredBiomeIsReachable()
    {
        var profile = Plan.Plan.Profile;
        var options = profile.Biomes!;
        var expected = new HashSet<BiomeId>();
        foreach (var name in new[] { options.Table.Cold.Dry, options.Table.Cold.Temperate, options.Table.Cold.Wet,
                     options.Table.Mild.Dry, options.Table.Mild.Temperate, options.Table.Mild.Wet,
                     options.Table.Hot.Dry, options.Table.Hot.Temperate, options.Table.Hot.Wet })
        {
            expected.Add(Enum.Parse<BiomeId>(name));
        }

        if (options.Swamp is not null) expected.Add(BiomeId.Swamp);
        expected.Add(BiomeId.Beach);
        expected.Add(BiomeId.Alpine);
        expected.Add(BiomeId.Snowcap);

        var present = Plan.Plan.Statistics.BiomePercentages!.Keys.ToHashSet();
        var missing = expected.Where(b => !present.Contains(b)).Select(b => b.ToString()).ToList();
        Assert.True(missing.Count == 0,
            $"Configured biomes never produced at full scale: {string.Join(", ", missing)}. " +
            $"Present: {string.Join(", ", present)}");
    }

    /// <summary>
    ///     Every extracted river drains cardinally into wet water: each 4-connected river
    ///     component has a cell 4-adjacent to a non-river wet sink cell (a lake, or an
    ///     ocean cell whose floor lies below sea level). An ocean-class cell at or above
    ///     sea level is dry shelf — no water is placed in it — and a corner-only contact
    ///     with water is not a connection. A river that ends inland or against dry shelf is
    ///     an outlet a player would see blocked by a sand block.
    /// </summary>
    [Fact]
    public void Rivers_EveryRiverComponentDrainsToWater()
    {
        var map = Plan.Plan.Terrain;
        var seaLevel = Plan.Plan.Profile.SeaLevelZ;
        var (width, height) = (map.Width, map.Height);
        var seen = new bool[width, height];
        var deadEnds = new List<string>();
        var components = 0;

        for (var y0 = 0; y0 < height; ++y0)
        {
            for (var x0 = 0; x0 < width; ++x0)
            {
                if (!map.IsRiver[x0, y0] || seen[x0, y0]) continue;

                ++components;
                var queue = new Queue<(int X, int Y)>();
                queue.Enqueue((x0, y0));
                seen[x0, y0] = true;
                var touchesWater = false;
                var cells = 0;
                while (queue.Count > 0)
                {
                    var (x, y) = queue.Dequeue();
                    ++cells;
                    // Never stop the traversal early: a component that touches water
                    // must still be fully consumed, or its unvisited cells will later
                    // seed spurious "dead-end" components.
                    for (var d = 0; d < 4; ++d)
                    {
                        var nx = x + FlowRouter.DirectionDx[d];
                        var ny = y + FlowRouter.DirectionDy[d];
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        if (!map.IsRiver[nx, ny])
                        {
                            if (map.IsLake[nx, ny]
                                || (map.IsOcean[nx, ny] && map.Heights[nx, ny] < seaLevel))
                            {
                                touchesWater = true;
                            }

                            continue;
                        }

                        if (!seen[nx, ny])
                        {
                            seen[nx, ny] = true;
                            queue.Enqueue((nx, ny));
                        }
                    }
                }

                if (!touchesWater)
                {
                    deadEnds.Add($"river component of {cells} cells starting at ({x0},{y0})");
                }
            }
        }

        Assert.True(components > 0, "No rivers extracted.");
        Assert.True(deadEnds.Count == 0,
            $"{deadEnds.Count} of {components} river components never reach wet water " +
            $"cardinally: {string.Join("; ", deadEnds.Take(5))}");
    }

    /// <summary>
    ///     Every beach cell is land in the sea-level band with a cardinal ocean
    ///     neighbor: the contract of <c>TerrainShapeStage.MarkBeaches</c>.
    /// </summary>
    [Fact]
    public void Beaches_AreCoastalLandAtSeaLevel()
    {
        var map = Plan.Plan.Terrain;
        var profile = Plan.Plan.Profile;
        var offenders = new List<string>();
        var beaches = 0;

        for (var y = 0; y < map.Height; ++y)
        {
            for (var x = 0; x < map.Width; ++x)
            {
                if (!map.IsBeach[x, y]) continue;
                ++beaches;
                var h = map.Heights[x, y];
                if (map.IsOcean[x, y] || map.IsLake[x, y] || map.IsRiver[x, y])
                {
                    offenders.Add($"beach at ({x},{y}) is water");
                    continue;
                }

                if (h < profile.SeaLevelZ - 1 || h > profile.SeaLevelZ + 1)
                {
                    offenders.Add($"beach at ({x},{y}) at z={h} outside sea level {profile.SeaLevelZ} band");
                    continue;
                }

                var coastal = x > 0 && map.IsOcean[x - 1, y]
                              || x < map.Width - 1 && map.IsOcean[x + 1, y]
                              || y > 0 && map.IsOcean[x, y - 1]
                              || y < map.Height - 1 && map.IsOcean[x, y + 1];
                if (!coastal) offenders.Add($"beach at ({x},{y}) has no cardinal ocean neighbor");
            }
        }

        Assert.True(beaches > 0, "No beaches produced.");
        Assert.True(offenders.Count == 0,
            $"{offenders.Count} of {beaches} beach cells violate the coastal contract: {string.Join("; ", offenders.Take(5))}");
    }

    /// <summary>
    ///     Every cave mouth is open to the sky in the committed segments, with a solid
    ///     floor beneath it. Fails loudly when no mouth was placed so the invariant is
    ///     never checked vacuously.
    /// </summary>
    [Fact]
    public void CaveMouths_AreOpenToTheSkyWithSolidFloor()
    {
        var plan = Plan.Plan;
        var caves = plan.Caves;
        Assert.NotNull(caves);
        Assert.NotEmpty(caves!.MouthList);

        foreach (var mouth in caves.MouthList)
        {
            for (var my = mouth.Y; my <= mouth.Y + 1; ++my)
            {
                for (var mx = mouth.X; mx <= mouth.X + 1; ++mx)
                {
                    var h = plan.Terrain.Heights[mx, my];
                    for (var z = mouth.FloorZ + 1; z <= h; ++z)
                    {
                        var block = BlockAt(mx, my, z);
                        Assert.True(block == Air,
                            $"Mouth column ({mx},{my}) z={z} should be open, got {block}");
                    }

                    Assert.NotEqual(Air, BlockAt(mx, my, mouth.FloorZ));
                }
            }
        }
    }

    /// <summary>
    ///     Reads one committed block by world position.
    /// </summary>
    private string BlockAt(int x, int y, int z)
    {
        var plan = Plan.Plan;
        var wx = plan.OriginX + x;
        var wy = plan.OriginY + y;
        return Plan.Segment(wx >> 5, wy >> 5, z >> 5)[wx, wy, z];
    }

    /// <summary>
    ///     Segment contract on a deterministic sample of committed segments: columns
    ///     solid to the surface unless carved, water never resting on air. The full
    ///     footprint is too large to decode in a reasonable test budget; a stride
    ///     sample covers every region of the world.
    /// </summary>
    [Fact]
    public void Segments_SampledColumnsHonorContract()
    {
        var plan = Plan.Plan;
        var profile = plan.Profile;
        var map = plan.Terrain;
        var offenders = new List<string>();
        var checkedColumns = 0;

        const int stride = 37; // coprime with segment length, so samples land across segments
        for (var y = 0; y < profile.Height; y += stride)
        {
            for (var x = 0; x < profile.Width; x += stride)
            {
                ++checkedColumns;
                var h = map.Heights[x, y];
                var flagged = map.IsOcean[x, y] || map.IsLake[x, y] || map.IsRiver[x, y];
                var top = map.IsOcean[x, y] ? profile.SeaLevelZ
                    : map.IsLake[x, y] ? map.LakeSurfaceZ[x, y]
                    : map.IsRiver[x, y]
                        ? map.WaterfallSurfaceZ is { } fallSurface &&
                          fallSurface[x, y] != TerrainMap.NoWaterfallSurfaceZ
                            ? fallSurface[x, y]
                            : h + 2
                        : h;

                for (var z = profile.BedrockZ + 1; z <= h; ++z)
                {
                    if (BlockAt(x, y, z) != Air) continue;
                    if (SegmentView.IsCarved(plan.Caves, x, y, z)) continue;
                    offenders.Add($"air at ({x},{y},{z}) below surface h={h} without a carve");
                }

                for (var z = h + 1; z <= profile.SurfaceMaxZ; ++z)
                {
                    var expected = flagged && z <= top ? "Water" : Air;
                    if (BlockAt(x, y, z) != expected)
                    {
                        offenders.Add($"({x},{y},{z}): expected {expected} (h={h} top={top})");
                    }
                }
            }
        }

        Assert.True(checkedColumns > 100, $"Only {checkedColumns} columns sampled.");
        Assert.True(offenders.Count == 0,
            $"{offenders.Count} sampled column violations: {string.Join("; ", offenders.Take(5))}");
    }
}
