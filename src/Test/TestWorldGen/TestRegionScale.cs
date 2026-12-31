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
    ///     Surface mouths enabled on the region plan. The shipped profile sets
    ///     <c>surfaceMouths</c> to 0, so the mouth contract would be checked vacuously;
    ///     the fixture turns two mouths on (the entrance fixture overrides its entrance
    ///     count the same way) so the mouth contract stays covered at region scale.
    /// </summary>
    public const int MouthCount = 2;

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
        profile.Caves!.SurfaceMouths = MouthCount;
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
    ///     Every cave mouth is a 2x2 spiral staircase down to the shallowest cave level,
    ///     asserted on committed segment blocks: each stair column carries the step-Z ladder
    ///     its spiral position prescribes (base + i + 1, then every 4 blocks up to the
    ///     surface), each step's headroom above it is carved air, its tread stays solid
    ///     wherever the cavern opening does not already carve that block, the shaft bottoms
    ///     out on a solid floor, and the top step sits flush with the surface under open
    ///     sky. Fails loudly when no mouth was placed so the invariant is never checked
    ///     vacuously. The mouth count comes from the fixture override, so the contract stays
    ///     covered even when the shipped profile disables mouths.
    /// </summary>
    [Fact]
    public void CaveMouths_AreSpiralStairsOpenToTheSky()
    {
        var plan = Plan.Plan;
        var caves = plan.Caves;
        Assert.NotNull(caves);
        Assert.NotEmpty(caves!.MouthList);

        var level = caves.Levels[0];
        var offenders = new List<string>();

        foreach (var mouth in caves.MouthList)
        {
            var columns = new (int X, int Y)[]
            {
                (mouth.X, mouth.Y), (mouth.X + 1, mouth.Y),
                (mouth.X, mouth.Y + 1), (mouth.X + 1, mouth.Y + 1)
            };

            Assert.True(mouth.Columns.Count > 0,
                $"Mouth at ({mouth.X},{mouth.Y}) has no stair columns (legacy full shaft).");
            Assert.True(mouth.Columns.Count == mouth.Columns.Select(c => (c.X, c.Y)).Distinct().Count(),
                $"Mouth at ({mouth.X},{mouth.Y}) lists a stair column twice.");

            for (var i = 0; i < columns.Length; ++i)
            {
                var (cx, cy) = columns[i];
                var expectedSteps = new List<int>();
                for (var z = mouth.FloorZ + i + 1; z <= mouth.SurfaceZ; z += 4) expectedSteps.Add(z);

                var column = mouth.Columns.SingleOrDefault(c => c.X == cx && c.Y == cy);
                if (expectedSteps.Count == 0)
                {
                    if (column is not null)
                    {
                        offenders.Add($"mouth ({mouth.X},{mouth.Y}): unexpected column ({cx},{cy})");
                    }
                    continue;
                }

                if (column is null)
                {
                    offenders.Add($"mouth ({mouth.X},{mouth.Y}): no stair column at ({cx},{cy})");
                    continue;
                }

                if (!expectedSteps.SequenceEqual(column.StepZs))
                {
                    offenders.Add(
                        $"mouth ({mouth.X},{mouth.Y}) column ({cx},{cy}) steps " +
                        $"[{string.Join(",", column.StepZs)}] != [{string.Join(",", expectedSteps)}]");
                }

                foreach (var stepZ in column.StepZs)
                {
                    for (var z = stepZ + 1; z <= stepZ + mouth.Headroom; ++z)
                    {
                        var block = BlockAt(cx, cy, z);
                        if (block != Air)
                        {
                            offenders.Add(
                                $"mouth ({mouth.X},{mouth.Y}) column ({cx},{cy}) step z={stepZ}: " +
                                $"headroom z={z} is {block}");
                        }
                    }

                    // Below the cavern opening band the step's tread must be solid; inside
                    // the band the level's own carve legitimately opens it.
                    var insideCavernOpening = stepZ <= level.FloorZ[cx, cy] + level.CarveHeight[cx, cy];
                    if (!insideCavernOpening && BlockAt(cx, cy, stepZ) == Air)
                    {
                        offenders.Add(
                            $"mouth ({mouth.X},{mouth.Y}) column ({cx},{cy}) step z={stepZ}: tread is air");
                    }
                }
            }

            // The mouth bottoms out on the shallowest level: its forced-open 2x2 band is
            // air over a solid cavern floor.
            foreach (var (cx, cy) in columns)
            {
                for (var z = mouth.FloorZ + 1; z <= mouth.FloorZ + mouth.Headroom; ++z)
                {
                    var block = BlockAt(cx, cy, z);
                    if (block != Air)
                    {
                        offenders.Add(
                            $"mouth ({mouth.X},{mouth.Y}): cavern opening ({cx},{cy}) z={z} is {block}");
                    }
                }

                if (BlockAt(cx, cy, mouth.FloorZ) == Air)
                {
                    offenders.Add(
                        $"mouth ({mouth.X},{mouth.Y}): floor at ({cx},{cy}) z={mouth.FloorZ} is air");
                }
            }

            // The top step is flush with the surface and open to the sky.
            var topZ = mouth.Columns.SelectMany(c => c.StepZs).DefaultIfEmpty(int.MinValue).Max();
            if (topZ != mouth.SurfaceZ)
            {
                offenders.Add($"mouth ({mouth.X},{mouth.Y}): top step z={topZ} != SurfaceZ {mouth.SurfaceZ}");
                continue;
            }

            var top = mouth.Columns.First(c => c.StepZs.Contains(topZ));
            for (var z = topZ + 1; z <= topZ + mouth.Headroom; ++z)
            {
                var block = BlockAt(top.X, top.Y, z);
                if (block != Air)
                {
                    offenders.Add(
                        $"mouth ({mouth.X},{mouth.Y}): sky above top step ({top.X},{top.Y}) z={z} is {block}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} cave mouth contract violations: {string.Join("; ", offenders.Take(8))}");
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
                    : map.IsRiver[x, y] ? h + 2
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
