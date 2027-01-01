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
using System.Linq;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Hydrology;
using Sovereign.WorldGen.Noise;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Tests for <see cref="RiverExtractor" /> run over a realistic 128x128 pipeline surface:
///     every extracted river reaches water, width grading is monotonically non-decreasing
///     downstream, banks are adjacent to river cells, and a profile without river options
///     yields no river flags.
/// </summary>
public class TestRiverExtractor
{
    private const ulong Seed = 12345;

    [Fact]
    public void Extract_RiversReachWater()
    {
        var (map, _, routing, profile) = BuildSurface(TestProfiles.CreateSmall128());

        var result = new RiverExtractor(SeedDerivation.DeriveSubSeed(Seed, "RiverExtraction"))
            .Extract(map, FillSurface(map), SillSurface(map), routing, profile);

        Assert.True(result.RiverCount > 0, "The reference seed should produce rivers.");

        // Widened cells and diagonal step corners are stamped without a drainage check, so
        // the reach-water property is a property of the river's 4-connected component: every
        // river cell is cardinally connected (through river cells) to a cell whose receiver
        // is wet water. (Lakes are termini, so draining into a lake is valid; an ocean-class
        // cell at or above sea level is dry shelf with no water in it and is not a sink.)
        var seen = new bool[profile.Width, profile.Height];
        var stack = new Stack<(int X, int Y)>();
        for (var sy = 0; sy < profile.Height; ++sy)
        {
            for (var sx = 0; sx < profile.Width; ++sx)
            {
                if (!map.IsRiver[sx, sy] || seen[sx, sy]) continue;

                var reachesWater = false;
                seen[sx, sy] = true;
                stack.Push((sx, sy));
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    var receiver = routing.Receiver[x, y];
                    if (receiver >= 0)
                    {
                        var rx = receiver % profile.Width;
                        var ry = receiver / profile.Width;
                        if (map.IsLake[rx, ry]
                            || (map.IsOcean[rx, ry] && map.Heights[rx, ry] < profile.SeaLevelZ))
                        {
                            reachesWater = true;
                        }
                    }

                    for (var d = 0; d < 4; ++d)
                    {
                        var nx = x + FlowRouter.DirectionDx[d];
                        var ny = y + FlowRouter.DirectionDy[d];
                        if (nx < 0 || nx >= profile.Width || ny < 0 || ny >= profile.Height) continue;
                        if (!map.IsRiver[nx, ny] || seen[nx, ny]) continue;
                        seen[nx, ny] = true;
                        stack.Push((nx, ny));
                    }
                }

                Assert.True(reachesWater,
                    $"River component containing ({sx},{sy}) does not drain into the ocean or a lake.");
            }
        }
    }

    [Fact]
    public void Extract_RiverComponents_TouchWetSinkCardinally()
    {
        // Every river component must end cardinally adjacent to a wet sink cell: a lake, or
        // an ocean cell whose floor lies below sea level. An ocean-class cell at or above
        // sea level is dry shelf — no water is placed in it — so a component that ends
        // against one has not reached the sea, and a corner-only contact is not a
        // connection. Measured on the 128 baseline before this rule: 1 of 5 components
        // ended against dry shelf only.
        var (map, _, routing, profile) = BuildSurface(TestProfiles.CreateSmall128());

        new RiverExtractor(SeedDerivation.DeriveSubSeed(Seed, "RiverExtraction"))
            .Extract(map, FillSurface(map), SillSurface(map), routing, profile);

        var width = profile.Width;
        var height = profile.Height;
        var seaLevel = profile.SeaLevelZ;
        bool IsWetSink(int x, int y) => !map.IsRiver[x, y]
            && (map.IsLake[x, y] || (map.IsOcean[x, y] && map.Heights[x, y] < seaLevel));

        var seen = new bool[width, height];
        var stack = new Stack<(int X, int Y)>();
        var components = 0;
        var disconnected = 0;
        var firstOffenders = new List<string>();
        for (var sy = 0; sy < height; ++sy)
        {
            for (var sx = 0; sx < width; ++sx)
            {
                if (!map.IsRiver[sx, sy] || seen[sx, sy]) continue;

                ++components;
                var touches = false;
                seen[sx, sy] = true;
                stack.Push((sx, sy));
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    for (var d = 0; d < 4; ++d)
                    {
                        var nx = x + FlowRouter.DirectionDx[d];
                        var ny = y + FlowRouter.DirectionDy[d];
                        if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                        if (!map.IsRiver[nx, ny])
                        {
                            if (IsWetSink(nx, ny)) touches = true;
                            continue;
                        }

                        if (seen[nx, ny]) continue;
                        seen[nx, ny] = true;
                        stack.Push((nx, ny));
                    }
                }

                if (!touches)
                {
                    ++disconnected;
                    if (firstOffenders.Count < 5) firstOffenders.Add($"({sx},{sy})");
                }
            }
        }

        Assert.True(components > 0, "The reference seed should produce rivers.");
        Assert.True(disconnected == 0,
            $"{disconnected} of {components} river components do not touch a wet sink " +
            $"cardinally; first offenders: {string.Join(", ", firstOffenders)}");
    }

    [Fact]
    public void Extract_RiverCrossesDryShelf_ToReachWetWater()
    {
        // Ocean class includes shelf cells at or above sea level, where no water is placed.
        // A river whose receiver chain crosses such shelf must keep going: the dry shelf is
        // not a sink, so only the wet ocean beyond it terminates the channel. Before the
        // fix the tracer stopped at the first ocean-class cell and the channel ended
        // against a dry sand block at sea level.
        const int width = 384;
        const int height = 80;
        var path = new List<(int X, int Y)>();
        for (var x = 20; x < 379; ++x)
        {
            path.Add((x, 40 + (x % 2 == 0 ? 0 : 1)));
        }

        var (map, filled, sills, routing, profile, _) = BuildSynthetic(path, (380, 40));

        // The ocean band starts at x = 380. Make x = 380..381 dry shelf at sea level, leave
        // x >= 382 wet, and wire the shelf receivers so the flow continues east.
        var seaLevel = profile.SeaLevelZ;
        for (var y = 0; y < height; ++y)
        {
            map.Heights[380, y] = seaLevel;
            map.Heights[381, y] = seaLevel;
        }

        routing.Receiver[380, 40] = 40 * width + 381;
        routing.Receiver[381, 40] = 40 * width + 382;
        routing.Accumulation[380, 40] = 4096;
        routing.Accumulation[381, 40] = 4096;

        // Start the second extraction clean: the helper ran one extraction already.
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                map.IsRiver[x, y] = false;
                map.IsBank[x, y] = false;
                map.RiverWidth[x, y] = 0;
            }
        }

        var result = new RiverExtractor(Seed).Extract(map, filled, sills, routing, profile);

        Assert.Equal(1, result.RiverCount);
        Assert.True(map.IsRiver[20, 40], "River missing at its source.");
        Assert.True(map.IsRiver[380, 40], "River did not enter the dry shelf at (380,40).");
        Assert.True(map.IsRiver[381, 40], "River did not cross the dry shelf to (381,40).");

        // The channel now ends cardinally adjacent to the wet ocean cell (382,40).
        Assert.True(map.IsOcean[382, 40] && map.Heights[382, 40] < seaLevel,
            "(382,40) should be wet ocean.");
        Assert.True(map.IsRiver[381, 40],
            "(381,40) should be a river cell cardinally adjacent to the wet ocean.");
    }

    [Fact]
    public void Extract_RiverMask_IsCardinallyConnected()
    {
        // A diagonal step stamps its corner, so no two river cells touch only at a corner:
        // every diagonal river adjacency has a shared cardinal neighbour that is water.
        var (map, _, routing, profile) = BuildSurface(TestProfiles.CreateSmall128());

        new RiverExtractor(SeedDerivation.DeriveSubSeed(Seed, "RiverExtraction"))
            .Extract(map, FillSurface(map), SillSurface(map), routing, profile);

        var joins = 0;
        for (var y = 0; y < profile.Height - 1; ++y)
        {
            for (var x = 0; x < profile.Width - 1; ++x)
            {
                if (map.IsRiver[x, y] && map.IsRiver[x + 1, y + 1]
                    && !IsWater(map, x + 1, y) && !IsWater(map, x, y + 1))
                {
                    ++joins;
                }

                if (map.IsRiver[x + 1, y] && map.IsRiver[x, y + 1]
                    && !IsWater(map, x, y) && !IsWater(map, x + 1, y + 1))
                {
                    ++joins;
                }
            }
        }

        Assert.Equal(0, joins);
    }

    private static bool IsWater(TerrainMap map, int x, int y)
    {
        return map.IsRiver[x, y] || map.IsLake[x, y] || map.IsOcean[x, y];
    }

    [Fact]
    public void Extract_WidthGradingMonotoneDownstream()
    {
        var (map, _, routing, profile) = BuildSurface(TestProfiles.CreateSmall128());

        new RiverExtractor(SeedDerivation.DeriveSubSeed(Seed, "RiverExtraction"))
            .Extract(map, FillSurface(map), SillSurface(map), routing, profile);

        for (var y = 0; y < profile.Height; ++y)
        {
            for (var x = 0; x < profile.Width; ++x)
            {
                if (!map.IsRiver[x, y]) continue;

                var receiver = routing.Receiver[x, y];
                var rx = receiver % profile.Width;
                var ry = receiver / profile.Width;
                if (!map.IsRiver[rx, ry]) continue;

                Assert.True(map.RiverWidth[rx, ry] >= map.RiverWidth[x, y],
                    $"Width narrows downstream of ({x},{y}).");
            }
        }
    }

    [Fact]
    public void Extract_BanksAdjacentToRivers()
    {
        var (map, _, routing, profile) = BuildSurface(TestProfiles.CreateSmall128());

        new RiverExtractor(SeedDerivation.DeriveSubSeed(Seed, "RiverExtraction"))
            .Extract(map, FillSurface(map), SillSurface(map), routing, profile);

        for (var y = 0; y < profile.Height; ++y)
        {
            for (var x = 0; x < profile.Width; ++x)
            {
                if (!map.IsBank[x, y]) continue;

                Assert.False(map.IsRiver[x, y], "A cell cannot be both river and bank.");

                var adjacentRiver = false;
                for (var d = 0; d < 8; ++d)
                {
                    var nx = x + FlowRouter.DirectionDx[d];
                    var ny = y + FlowRouter.DirectionDy[d];
                    if (nx < 0 || nx >= profile.Width || ny < 0 || ny >= profile.Height) continue;
                    adjacentRiver |= map.IsRiver[nx, ny];
                }

                Assert.True(adjacentRiver, $"Bank cell ({x},{y}) has no adjacent river cell.");
            }
        }
    }

    [Fact]
    public void Extract_WithoutRiverOptions_YieldsNoRiverFlags()
    {
        var (map, _, routing, profile) = BuildSurface(TestProfiles.CreateSmall128WithoutRivers());

        var result = new RiverExtractor(SeedDerivation.DeriveSubSeed(Seed, "RiverExtraction"))
            .Extract(map, FillSurface(map), SillSurface(map), routing, profile);

        Assert.Equal(0, result.RiverCount);
        AssertRiverFlagsAbsent(map, profile.Width, profile.Height);
    }

    [Fact]
    public void Pipeline_WithoutRiverOptions_YieldsNoRiverFlags()
    {
        var profile = TestProfiles.CreateSmall128WithoutRivers();
        var plan = new WorldGenPipeline().Plan(profile, "test128", Seed, 0, 0,
            TempPreviewPath("norivers"), TempPreviewPath("norivers-stage"),
            TestResolvedTemplates.ForProfile(profile), null);

        AssertRiverFlagsAbsent(plan.Terrain, profile.Width, profile.Height);
        Assert.Equal(0, plan.Statistics.RiverCount);
    }

    [Fact]
    public void Extract_OverlongStraightRun_TrimsToEndpointsAndReportsRun()
    {
        // 300 east steps followed by an alternating northeast/southeast zigzag: the straight
        // run (300 cells) exceeds the 96-cell maximum and is trimmed to its endpoints, while
        // the zigzag is untouched. The river survives with 22 retained cells (>= minLength).
        var path = new List<(int X, int Y)>();
        for (var x = 0; x < 300; ++x) path.Add((x, 8));
        for (var i = 0; i < 20; ++i)
        {
            path.Add((300 + i, i % 2 == 0 ? 7 : 8));
        }

        var (map, filled, sills, routing, profile, result) =
            BuildSynthetic(path, (383, 8));

        Assert.Equal(1, result.RiverCount);
        Assert.Equal(2, result.LongestStraightRiverRun);

        Assert.False(map.IsRiver[1, 8]);
        Assert.False(map.IsRiver[298, 8]);
        Assert.True(map.IsRiver[0, 8]);
        Assert.True(map.IsRiver[299, 8]);
        foreach (var (x, y) in path.Skip(300))
        {
            Assert.True(map.IsRiver[x, y], $"Winding cell ({x},{y}) should remain river.");
        }

        // 22 retained centreline cells plus the 21 distinct diagonal step corners stamped by
        // the widening pass (20 diagonal steps, one shared corner cell).
        var riverCells = 0;
        for (var y = 0; y < profile.Height; ++y)
        {
            for (var x = 0; x < profile.Width; ++x)
            {
                if (map.IsRiver[x, y]) ++riverCells;
            }
        }

        Assert.Equal(43, riverCells);
    }

    [Fact]
    public void Extract_RiverLeftBelowMinLengthByTrimming_DropsOut()
    {
        // A 300-cell straight run trims to 2 cells, below the minimum length, so the
        // river drops out entirely.
        var path = new List<(int X, int Y)>();
        for (var x = 0; x < 300; ++x) path.Add((x, 8));

        var (map, filled, sills, routing, profile, result) =
            BuildSynthetic(path, (383, 8));

        Assert.Equal(0, result.RiverCount);
        Assert.Equal(0, result.LongestStraightRiverRun);
        AssertRiverFlagsAbsent(map, profile.Width, profile.Height);
    }

    [Fact]
    public void Extract_WindingRiver_IsUntouched()
    {
        // A fully winding river has no run longer than two cells and must keep every cell.
        var path = new List<(int X, int Y)> { (0, 8) };
        for (var i = 0; i < 30; ++i)
        {
            var (x, y) = path[^1];
            path.Add(i % 2 == 0 ? (x + 1, y - 1) : (x + 1, y + 1));
        }

        var (map, filled, sills, routing, profile, result) =
            BuildSynthetic(path, (383, 8));

        Assert.Equal(1, result.RiverCount);
        Assert.Equal(2, result.LongestStraightRiverRun);
        foreach (var (x, y) in path)
        {
            Assert.True(map.IsRiver[x, y], $"River cell ({x},{y}) was trimmed.");
        }
    }

    [Fact]
    public void Extract_KnownStraightRun_MetricMatchesFilterDefinition()
    {
        // Zigzag, a 50-cell north run (below the 96-cell maximum, so untrimmed), then
        // zigzag again: the metric must report the known 51-cell run (50 steps plus the
        // pivot cell).
        var path = new List<(int X, int Y)> { (100, 60) };
        for (var i = 0; i < 6; ++i)
        {
            var (x, y) = path[^1];
            path.Add(i % 2 == 0 ? (x + 1, y - 1) : (x + 1, y + 1));
        }

        var (zx, zy) = path[^1];
        for (var i = 1; i <= 50; ++i) path.Add((zx, zy - i));
        for (var i = 0; i < 6; ++i)
        {
            var (x, y) = path[^1];
            path.Add(i % 2 == 0 ? (x + 1, y + 1) : (x + 1, y - 1));
        }

        var (map, filled, sills, routing, profile, result) =
            BuildSynthetic(path, (383, 8));

        Assert.Equal(1, result.RiverCount);
        Assert.Equal(51, result.LongestStraightRiverRun);
        foreach (var (x, y) in path)
        {
            Assert.True(map.IsRiver[x, y], $"River cell ({x},{y}) was trimmed.");
        }
    }

    /// <summary>
    ///     Asserts that no river, width, or bank flags are set on the map.
    /// </summary>
    private static void AssertRiverFlagsAbsent(TerrainMap map, int width, int height)
    {
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                Assert.False(map.IsRiver[x, y]);
                Assert.Equal(0, map.RiverWidth[x, y]);
                Assert.False(map.IsBank[x, y]);
            }
        }
    }

    /// <summary>
    ///     Builds a shaped terrain surface with routing for extraction.
    /// </summary>
    private static (TerrainMap Map, int[,] Filled, FlowRouting Routing, WorldGenProfile Profile)
        BuildSurface(WorldGenProfile profile)
    {
        var fields = new TerrainFieldStack().Sample(profile.Width, profile.Height,
            SeedDerivation.DeriveSubSeed(Seed, "TerrainFields"), profile.Terrain);
        var continentalness = new ContinentalnessStage().Apply(fields, profile.Width,
            profile.Height, profile.Terrain);
        var shape = new TerrainShapeStage().Apply(fields, continentalness, profile,
            SeedDerivation.DeriveSubSeed(Seed, "TerrainShape"));
        var filled = FillSurface(shape.Map);
        var routing = new FlowRouter(SeedDerivation.DeriveSubSeed(Seed, "FlowRouting")).Route(filled);
        return (shape.Map, filled, routing, profile);
    }

    /// <summary>
    ///     Computes the epsilon-filled routing surface of a map.
    /// </summary>
    private static int[,] FillSurface(TerrainMap map)
    {
        return DepressionFill.BuildRoutingSurface(map.Heights);
    }

    /// <summary>
    ///     Computes the sill-filled surface of a map.
    /// </summary>
    private static int[,] SillSurface(TerrainMap map)
    {
        var sills = (int[,])map.Heights.Clone();
        DepressionFill.Fill(sills, useEpsilon: false);
        return sills;
    }

    /// <summary>
    ///     Builds a flat synthetic surface whose flow routing follows the given path into the
    ///     ocean cell at the given mouth, then extracts rivers over it.
    /// </summary>
    /// <param name="path">River path in downstream order.</param>
    /// <param name="mouth">Ocean cell that the last path cell drains into.</param>
    /// <returns>The map, fill surfaces, routing, profile, and extraction result.</returns>
    private static (TerrainMap Map, int[,] Filled, int[,] Sills, FlowRouting Routing,
        WorldGenProfile Profile, RiverExtractionResult Result) BuildSynthetic(
        IReadOnlyList<(int X, int Y)> path, (int X, int Y) mouth)
    {
        const int width = 384;
        const int height = 80;

        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };

        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                map.Heights[x, y] = 20;
            }
        }

        for (var x = 380; x < width; ++x)
        {
            for (var y = 0; y < height; ++y)
            {
                map.Heights[x, y] = 0;
                map.IsOcean[x, y] = true;
            }
        }

        var receiver = new int[width, height];
        var accumulation = new int[width, height];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                receiver[x, y] = -1;
                accumulation[x, y] = 1;
            }
        }

        foreach (var (x, y) in path)
        {
            receiver[x, y] = mouth.Y * width + mouth.X;
            accumulation[x, y] = 4096;
        }

        for (var i = 0; i < path.Count - 1; ++i)
        {
            var (x, y) = path[i];
            var next = path[i + 1];
            receiver[x, y] = next.Y * width + next.X;
        }

        var routing = new FlowRouting { Receiver = receiver, Accumulation = accumulation };
        var profile = new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>
            {
                new() { FromZ = -63, ToZ = -1, Template = "Basalt" }
            },
            Rivers = new RiverOptions { MaxCount = 8, MinLength = 16 }
        };

        var filled = (int[,])map.Heights.Clone();
        var sills = (int[,])map.Heights.Clone();
        var result = new RiverExtractor(Seed).Extract(map, filled, sills, routing, profile);
        return (map, filled, sills, routing, profile, result);
    }

    /// <summary>
    ///     Returns a temporary preview path.
    /// </summary>
    private static string TempPreviewPath(string tag)
    {
        return System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            $"worldgen-test-{tag}-{Guid.NewGuid():N}.png");
    }

    [Fact]
    public void Extract_RiverTerminatesAtLake_AndNeverCrossesIt()
    {
        // A winding river runs east into a lake and, in the raw flow graph, continues out the
        // lake's far side toward the ocean. Before the fix the tracer only treated ocean as
        // a terminus, so the river walked through the lake (cells flagged both lake and
        // river) and resumed on the far side. The lake must end the river. The path zigzags
        // so that straight-run trimming cannot drop it below the minimum length.
        const int width = 384;
        const int height = 80;
        var path = new List<(int X, int Y)>();
        for (var x = 20; x < 379; ++x)
        {
            var y = 40 + (x % 2 == 0 ? 0 : 1); // alternating rows: never a straight run
            path.Add((x, y));
        }

        var (map, filled, sills, routing, profile, _) = BuildSynthetic(path, (380, 40));

        // Mark the lake across the path's width on both zigzag rows, x 200..219, so the
        // receiver chain runs into lake cells rather than around them.
        for (var x = 200; x < 220; ++x)
        {
            map.IsLake[x, 40] = true;
            map.IsLake[x, 41] = true;
            map.LakeSurfaceZ[x, 40] = 20;
            map.LakeSurfaceZ[x, 41] = 20;
        }

        // Reset the first extraction's flags so the second run starts clean with the lake present.
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                map.IsRiver[x, y] = false;
                map.IsBank[x, y] = false;
                map.RiverWidth[x, y] = 0;
            }
        }

        var lakeResult = new RiverExtractor(Seed).Extract(map, filled, sills, routing, profile);

        Assert.Equal(1, lakeResult.RiverCount);
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                Assert.False(map.IsLake[x, y] && map.IsRiver[x, y],
                    $"Cell ({x},{y}) is both lake and river; rivers must terminate at lakes.");
            }
        }

        // The river stops at the lake's west shore and does not resume east of it.
        for (var x = 20; x < 200; ++x)
        {
            var y = 40 + (x % 2 == 0 ? 0 : 1);
            Assert.True(map.IsRiver[x, y], $"River missing west of the lake at ({x},{y}).");
        }

        for (var x = 220; x < 379; ++x)
        {
            var y = 40 + (x % 2 == 0 ? 0 : 1);
            Assert.False(map.IsRiver[x, y], $"River resumed east of the lake at ({x},{y}).");
        }
    }

    /// <summary>
    ///     Builds a flat synthetic surface whose flow routing follows each given path into
    ///     the ocean, then extracts rivers over it.
    /// </summary>
    /// <param name="paths">River paths in downstream order, one per channel.</param>
    /// <param name="mouth">Ocean cell that every path's last cell drains into.</param>
    /// <param name="maxCount">Profile maximum river count.</param>
    /// <param name="minLength">Profile minimum river length.</param>
    /// <param name="joinTarget">If set, the last path's last cell drains into this cell
    /// instead of the ocean mouth (a tributary joining a main stem).</param>
    /// <returns>The map and extraction result.</returns>
    private static (TerrainMap Map, RiverExtractionResult Result) BuildSyntheticMulti(
        IReadOnlyList<IReadOnlyList<(int X, int Y)>> paths, (int X, int Y) mouth,
        int maxCount = 8, int minLength = 16, (int X, int Y)? joinTarget = null,
        bool drainSides = false, int pathAccumulation = 4096)
    {
        const int width = 384;
        const int height = 80;

        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };

        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                map.Heights[x, y] = 20;
            }
        }

        for (var x = 380; x < width; ++x)
        {
            for (var y = 0; y < height; ++y)
            {
                map.Heights[x, y] = 0;
                map.IsOcean[x, y] = true;
            }
        }

        var receiver = new int[width, height];
        var accumulation = new int[width, height];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                receiver[x, y] = -1;
                accumulation[x, y] = 1;
            }
        }

        foreach (var path in paths)
        {
            foreach (var (x, y) in path)
            {
                receiver[x, y] = mouth.Y * width + mouth.X;
                accumulation[x, y] = pathAccumulation;
            }

            for (var i = 0; i < path.Count - 1; ++i)
            {
                var next = path[i + 1];
                receiver[path[i].X, path[i].Y] = next.Y * width + next.X;
            }
        }

        if (drainSides)
        {
            // Side cells adjacent to the channel drain into it, so the widening pass may
            // stamp them; cells that do not drain into river/water stay land.
            int[] ddx = { 1, -1, 0, 0 };
            int[] ddy = { 0, 0, 1, -1 };
            foreach (var path in paths)
            {
                foreach (var (x, y) in path)
                {
                    for (var d = 0; d < 4; ++d)
                    {
                        var nx = x + ddx[d];
                        var ny = y + ddy[d];
                        if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                        if (receiver[nx, ny] != -1) continue; // path cell or already wired
                        receiver[nx, ny] = y * width + x;
                    }
                }
            }
        }

        if (joinTarget is { } join)
        {
            var lastPath = paths[^1];
            var lastCell = lastPath[^1];
            receiver[lastCell.X, lastCell.Y] = join.Y * width + join.X;
        }

        var routing = new FlowRouting { Receiver = receiver, Accumulation = accumulation };
        var profile = new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>
            {
                new() { FromZ = -63, ToZ = -1, Template = "Basalt" }
            },
            Rivers = new RiverOptions { MaxCount = maxCount, MinLength = minLength }
        };

        var filled = (int[,])map.Heights.Clone();
        var sills = (int[,])map.Heights.Clone();
        var result = new RiverExtractor(Seed).Extract(map, filled, sills, routing, profile);
        return (map, result);
    }

    [Fact]
    public void Extract_TributaryAndMainStem_CollapseToOneChannel()
    {
        // A main stem with a tributary that merges into it: both traces share the tail
        // cells, so they are one channel and only one river is selected - not two
        // overlapping rivers spending the budget twice.
        var stem = new List<(int X, int Y)>();
        for (var x = 20; x < 200; ++x)
        {
            stem.Add((x, 40 + (x % 2 == 0 ? 0 : 1)));
        }

        var tributary = new List<(int X, int Y)>();
        for (var x = 60; x < 140; ++x)
        {
            tributary.Add((x, 20)); // straight approach row, joins the stem from the north
        }

        tributary.AddRange(new[] { (139, 21), (139, 22), (139, 23), (139, 24), (139, 25),
            (139, 26), (139, 27), (139, 28), (139, 29), (139, 30), (139, 31), (139, 32),
            (139, 33), (139, 34), (139, 35), (139, 36), (139, 37), (139, 38), (139, 39),
            (139, 41) });
        // The tributary's last cell (139,41) is 8-adjacent to the stem's (140,40) chain and
        // drains into it, so the two traces share downstream cells but no cell is written
        // by both paths' wiring loops.

        var (map, result) = BuildSyntheticMulti(new[] { stem, tributary }, (380, 40),
            joinTarget: (140, 40));

        Assert.Equal(1, result.RiverCount);

        var riverCells = 0;
        for (var y = 0; y < 80; ++y)
        {
            for (var x = 0; x < 384; ++x)
            {
                if (map.IsRiver[x, y]) ++riverCells;
            }
        }

        // One channel: the main stem (180 cells) beats the tributary (82 cells).
        Assert.True(riverCells >= stem.Count - 4,
            $"Expected roughly one stem-worth of river cells, found {riverCells}.");
    }

    [Fact]
    public void Extract_TileGuarantee_SelectsShortRiverInEmptyTile_OverLongerRiverInCrowdedTile()
    {
        // Four rivers in the same tile and one in another tile. The lone river keeps its
        // tile's guarantee even though every shared-tile river is longer; the crowded
        // tile fills the remaining budget with its longest.
        var crowded = new List<List<(int X, int Y)>>();
        for (var row = 0; row < 4; ++row)
        {
            var path = new List<(int X, int Y)>();
            for (var x = 20; x < 200; ++x)
            {
                path.Add((x, 8 + row * 4 + (x % 2 == 0 ? 0 : 1)));
            }

            crowded.Add(path);
        }

        var lone = new List<(int X, int Y)>();
        for (var x = 260; x < 300; ++x)
        {
            lone.Add((x, 40 + (x % 2 == 0 ? 0 : 1)));
        }

        var paths = new List<IReadOnlyList<(int X, int Y)>>(crowded) { lone };
        var (map, result) = BuildSyntheticMulti(paths, (380, 40), maxCount: 4);

        Assert.Equal(4, result.RiverCount);

        // The lone tile's river (row 40, east of x=256) must be among the four.
        var loneIsRiver = false;
        for (var x = 260; x < 300; ++x)
        {
            if (map.IsRiver[x, 40 + (x % 2 == 0 ? 0 : 1)])
            {
                loneIsRiver = true;
                break;
            }
        }

        Assert.True(loneIsRiver,
            "The only river in its tile was dropped although a tile slot was open.");
    }

    [Fact]
    public void Extract_GradedWidth_WidensChannelToGradedWidth()
    {
        // A straight east channel at accumulation 4096 grades to width 3. Both side cells
        // drain into the channel, so both are stamped and carved to the channel floor.
        var path = new List<(int X, int Y)>();
        for (var x = 20; x < 60; ++x) path.Add((x, 40));

        var (map, result) = BuildSyntheticMulti(new[] { path }, (380, 40), drainSides: true);

        Assert.Equal(1, result.RiverCount);
        foreach (var (x, _) in path)
        {
            Assert.True(map.IsRiver[x, 41], $"South side of ({x},40) not widened.");
            Assert.True(map.IsRiver[x, 39], $"North side of ({x},40) not widened.");
            Assert.Equal(3, map.RiverWidth[x, 41]);
            Assert.Equal(3, map.RiverWidth[x, 39]);
            Assert.Equal(map.Heights[x, 40], map.Heights[x, 41]);
            Assert.Equal(map.Heights[x, 40], map.Heights[x, 39]);
        }

        // No widening beyond the graded width: the next ring stays land.
        Assert.False(map.IsRiver[40, 42]);
        Assert.False(map.IsRiver[40, 38]);
    }

    [Fact]
    public void Extract_WidthTwo_StampsOneSide()
    {
        // Accumulation 1024 grades to width 2: one extra cell, never both sides.
        var path = new List<(int X, int Y)>();
        for (var x = 20; x < 60; ++x) path.Add((x, 40));

        var (map, _) = BuildSyntheticMulti(new[] { path }, (380, 40),
            drainSides: true, pathAccumulation: 1024);

        foreach (var (x, _) in path)
        {
            Assert.Equal(2, map.RiverWidth[x, 40]);
            var widened = map.IsRiver[x, 39] || map.IsRiver[x, 41];
            Assert.True(widened, $"No widened cell next to ({x},40).");
            Assert.False(map.IsRiver[x, 39] && map.IsRiver[x, 41],
                $"Both sides widened at width 2 near ({x},40).");
        }
    }

    [Fact]
    public void Extract_GradedWidth_DiagonalStepsWidenAtTheirCorners()
    {
        // A diagonal channel steps (x,y) -> (x+1,y+1): the cells beside the channel
        // are the two corner cells of each step. Both drain into the channel, so at
        // width 3 both corners are stamped and carved to the channel floor.
        var path = new List<(int X, int Y)>();
        for (var i = 0; i < 40; ++i) path.Add((20 + i, 20 + i));

        var (map, result) = BuildSyntheticMulti(new[] { path }, (380, 40), drainSides: true);

        Assert.Equal(1, result.RiverCount);
        for (var i = 0; i < path.Count - 1; ++i)
        {
            var (x, y) = path[i];
            Assert.Equal(3, map.RiverWidth[x, y]);
            Assert.True(map.IsRiver[x + 1, y], $"Corner ({x + 1},{y}) of diagonal step not widened.");
            Assert.True(map.IsRiver[x, y + 1], $"Corner ({x},{y + 1}) of diagonal step not widened.");
            Assert.Equal(3, map.RiverWidth[x + 1, y]);
            Assert.Equal(3, map.RiverWidth[x, y + 1]);
            Assert.Equal(map.Heights[x, y], map.Heights[x + 1, y]);
            Assert.Equal(map.Heights[x, y], map.Heights[x, y + 1]);
        }
    }

    [Fact]
    public void Extract_DiagonalWidthOne_StampsTheBridgeCorner()
    {
        // Accumulation 64 grades to width 1. A diagonal step still stamps one corner: the
        // corner is the cardinal bridge that keeps the channel connected (a diagonal step
        // is widened one cell wider than an axial one).
        var path = new List<(int X, int Y)>();
        for (var i = 0; i < 40; ++i) path.Add((20 + i, 20 + i));

        var (map, result) = BuildSyntheticMulti(new[] { path }, (380, 40),
            pathAccumulation: 64);

        Assert.Equal(1, result.RiverCount);
        for (var i = 0; i < path.Count - 1; ++i)
        {
            var (x, y) = path[i];
            Assert.Equal(1, map.RiverWidth[x, y]);
            var corners = (map.IsRiver[x + 1, y] ? 1 : 0) + (map.IsRiver[x, y + 1] ? 1 : 0);
            Assert.Equal(1, corners);
        }
    }

    [Fact]
    public void Extract_DiagonalWidthTwo_StampsBothCorners()
    {
        // Accumulation 1024 grades to width 2: a diagonal step is widened one cell wider
        // than an axial one (min(w, 2) corners), so both step corners are stamped.
        var path = new List<(int X, int Y)>();
        for (var i = 0; i < 40; ++i) path.Add((20 + i, 20 + i));

        var (map, result) = BuildSyntheticMulti(new[] { path }, (380, 40),
            pathAccumulation: 1024);

        Assert.Equal(1, result.RiverCount);
        for (var i = 0; i < path.Count - 1; ++i)
        {
            var (x, y) = path[i];
            Assert.Equal(2, map.RiverWidth[x, y]);
            Assert.True(map.IsRiver[x + 1, y], $"Corner ({x + 1},{y}) of diagonal step not widened.");
            Assert.True(map.IsRiver[x, y + 1], $"Corner ({x},{y + 1}) of diagonal step not widened.");
            Assert.Equal(2, map.RiverWidth[x + 1, y]);
            Assert.Equal(2, map.RiverWidth[x, y + 1]);
        }
    }

    [Fact]
    public void Extract_Widening_SkipsCellsThatDoNotDrainIntoTheChannel()
    {
        // Without side drainage the wide channel must stay one cell wide.
        var path = new List<(int X, int Y)>();
        for (var x = 20; x < 60; ++x) path.Add((x, 40));

        var (map, result) = BuildSyntheticMulti(new[] { path }, (380, 40));

        Assert.Equal(1, result.RiverCount);
        for (var x = 20; x < 60; ++x)
        {
            Assert.True(map.IsRiver[x, 40]);
            Assert.False(map.IsRiver[x, 39]);
            Assert.False(map.IsRiver[x, 41]);
        }
    }

    [Fact]
    public void ExtractLakes_ClosedBasin_BecomesLake()
    {
        // A deep pit in an otherwise flat surface is a closed basin: it becomes a lake at
        // its sill height.
        var (map, result) = ExtractLakes(40, 40, m =>
        {
            for (var y = 8; y < 13; ++y)
                for (var x = 8; x < 13; ++x)
                    m.Heights[x, y] = 14;
        });

        Assert.Equal(1, result.LakeCount);
        Assert.True(map.IsLake[10, 10]);
        Assert.Equal(20, map.LakeSurfaceZ[10, 10]);
    }

    [Fact]
    public void ExtractLakes_BasinTouchingOcean_IsNotLake()
    {
        // A sea occupies one side of a basin whose spill is 18 (an outlet channel to the
        // border); a shallow land fringe occupies the other side. The fringe is only one
        // block deep, so it would never be a lake on its own - the old component flood
        // walked through the ocean floor (six deep relative to the sill), declared the
        // component deep, and promoted the fringe to a lake at 18. The sea is not a lake
        // floor: the fringe must stay land.
        var (map, result) = ExtractLakes(40, 40, m =>
        {
            for (var y = 12; y < 25; ++y)
            {
                for (var x = 16; x < 22; ++x) m.Heights[x, y] = 17;
                for (var x = 22; x < 30; ++x)
                {
                    m.Heights[x, y] = 12;
                    m.IsOcean[x, y] = true;
                }
            }

            for (var x = 30; x < 40; ++x) m.Heights[x, 18] = 18;
        });

        Assert.Equal(0, result.LakeCount);
        for (var y = 12; y < 25; ++y)
            for (var x = 16; x < 30; ++x)
                Assert.False(map.IsLake[x, y], $"Cell ({x},{y}) was marked as a lake.");
    }

    [Fact]
    public void ExtractLakes_DeepLandBasinTouchingOcean_IsNotLake()
    {
        // Same basin, but the land part is three deep relative to the sill - deep enough to
        // pass the lake depth threshold on its own. It still opens onto the sea, so it is
        // not a lake: the touch test drops the component.
        var (map, result) = ExtractLakes(40, 40, m =>
        {
            for (var y = 12; y < 25; ++y)
            {
                for (var x = 16; x < 22; ++x) m.Heights[x, y] = 15;
                for (var x = 22; x < 30; ++x)
                {
                    m.Heights[x, y] = 12;
                    m.IsOcean[x, y] = true;
                }
            }

            for (var x = 30; x < 40; ++x) m.Heights[x, 18] = 18;
        });

        Assert.Equal(0, result.LakeCount);
        Assert.False(map.IsLake[18, 18]);
    }

    [Fact]
    public void ExtractLakes_BasinDiagonallyTouchingOcean_IsNotLake()
    {
        // A deep basin that meets a single ocean cell only at a corner still opens onto the
        // sea: the touch test is eight-directional.
        var (map, result) = ExtractLakes(40, 40, m =>
        {
            for (var y = 10; y < 14; ++y)
                for (var x = 10; x < 14; ++x)
                    m.Heights[x, y] = 15;
            m.Heights[14, 14] = 12;
            m.IsOcean[14, 14] = true;
        });

        Assert.Equal(0, result.LakeCount);
        Assert.False(map.IsLake[12, 12]);
    }

    [Fact]
    public void ExtractLakes_BasinSmallerThanMinimumCells_IsNotLake()
    {
        // A 5x5 basin (25 cells, six deep) is dropped at minCells 26 and kept at 25.
        var (small, smallResult) = ExtractLakes(40, 40, m =>
        {
            for (var y = 8; y < 13; ++y)
                for (var x = 8; x < 13; ++x)
                    m.Heights[x, y] = 14;
        }, minCells: 26);

        Assert.Equal(0, smallResult.LakeCount);
        Assert.False(small.IsLake[10, 10]);

        var (kept, keptResult) = ExtractLakes(40, 40, m =>
        {
            for (var y = 8; y < 13; ++y)
                for (var x = 8; x < 13; ++x)
                    m.Heights[x, y] = 14;
        }, minCells: 25);

        Assert.Equal(1, keptResult.LakeCount);
        Assert.True(kept.IsLake[10, 10]);
    }

    /// <summary>
    ///     Builds a flat synthetic map, applies the given carve, and runs lake extraction over
    ///     its sill surface (no river options, so extraction stops after lakes).
    /// </summary>
    /// <param name="width">Map width.</param>
    /// <param name="height">Map height.</param>
    /// <param name="carve">Carve applied to the flat surface of height 20.</param>
    /// <param name="minCells">Minimum lake cell count, or zero to leave lakes unconfigured.</param>
    /// <returns>The map and the extraction result.</returns>
    private static (TerrainMap Map, RiverExtractionResult Result) ExtractLakes(int width, int height,
        Action<TerrainMap> carve, int minCells = 0)
    {
        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                map.Heights[x, y] = 20;
        carve(map);

        var sills = (int[,])map.Heights.Clone();
        DepressionFill.Fill(sills, useEpsilon: false);
        var profile = new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>
            {
                new() { FromZ = -63, ToZ = -1, Template = "Basalt" }
            }
        };
        var routing = new FlowRouting
        {
            Receiver = new int[width, height],
            Accumulation = new int[width, height]
        };
        if (minCells > 0) profile.Lakes = new LakeOptions { MinCells = minCells };
        var result = new RiverExtractor(Seed).Extract(map, (int[,])sills.Clone(), sills, routing, profile);
        return (map, result);
    }

    [Fact]
    public void BuildWaterfalls_FormsRectangleAndCarvesLanding()
    {
        const int width = 32;
        const int height = 32;
        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                map.Heights[x, y] = 24;

        // High channel (bed 25, surface 27) above the step; its south-west lip cell (10,10)
        // drops east into the low channel and the diagonal lip cell (11,11) drops south.
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 11), (10, 12), (11, 12), (11, 13) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 25;
            map.RiverWidth[x, y] = 2;
        }

        // Low channel (bed 22, surface 24) below the step.
        foreach (var (x, y) in new[] { (11, 10), (11, 9), (12, 10), (12, 9), (11, 8), (12, 8) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 22;
            map.RiverWidth[x, y] = 2;
        }

        // Walls above the lower surface either side of the step.
        map.Heights[9, 11] = 27;
        map.Heights[12, 11] = 27;

        var profile = new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>()
        };
        var routing = new FlowRouting
        {
            Receiver = new int[width, height],
            Accumulation = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                routing.Receiver[x, y] = -1;

        RiverExtractor.BuildWaterfalls(map, routing, profile);

        // Rule 1: the two diagonal lip cells form one 2x2 rectangle carried from the lower
        // surface (24) to the upstream surface (27); blocks in that span are carved.
        Assert.NotNull(map.WaterfallSurfaceZ);
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 10), (11, 11) })
        {
            Assert.True(map.IsRiver[x, y], $"({x},{y}) should be river.");
            Assert.Equal(23, map.Heights[x, y]);
            Assert.Equal(27, map.WaterfallSurfaceZ![x, y]);
        }

        Assert.Equal(TerrainMap.NoWaterfallSurfaceZ, map.WaterfallSurfaceZ![10, 12]);
        Assert.Equal(25, map.Heights[10, 12]);

        // Rule 2: blocks in front of the landing are carved into river channel.
        Assert.True(map.IsRiver[10, 9]);
        Assert.Equal(22, map.Heights[10, 9]);
        Assert.True(map.IsRiver[9, 10]);
        Assert.Equal(22, map.Heights[9, 10]);

        // Walls above the lower surface and the existing low channel are left alone.
        Assert.False(map.IsRiver[9, 11]);
        Assert.Equal(27, map.Heights[9, 11]);
        Assert.False(map.IsRiver[12, 11]);
        Assert.Equal(27, map.Heights[12, 11]);
        Assert.Equal(22, map.Heights[11, 9]);
        Assert.False(map.IsRiver[13, 10]);
    }

    [Fact]
    public void BuildWaterfalls_RepeatsOverLipsExposedByLandingCarve()
    {
        const int width = 32;
        const int height = 32;
        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                map.Heights[x, y] = 24;

        // High channel: (10,10) drops east into the low channel at (11,10); (10,11) is its
        // upstream neighbour and (9,11) is one cell west of that.
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (9, 11) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 25;
            map.RiverWidth[x, y] = 1;
        }

        foreach (var (x, y) in new[] { (11, 10), (11, 9) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 22;
            map.RiverWidth[x, y] = 1;
        }

        var profile = new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>()
        };
        var routing = new FlowRouting
        {
            Receiver = new int[width, height],
            Accumulation = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                routing.Receiver[x, y] = -1;

        RiverExtractor.BuildWaterfalls(map, routing, profile);

        // First pass: (10,10) is the lip; its landing carve turns (9,10) and (10,9) into
        // low river. That exposes (9,11) as a lip in the second pass, which absorbs the
        // existing waterfall column (10,10) and grows the fall to the rectangle x 9..10,
        // y 10..11 — all four columns are waterfall columns.
        Assert.NotNull(map.WaterfallSurfaceZ);
        foreach (var (x, y) in new[] { (9, 10), (10, 10), (9, 11), (10, 11) })
        {
            Assert.True(map.IsRiver[x, y], $"({x},{y}) should be river.");
            Assert.Equal(27, map.WaterfallSurfaceZ![x, y]);
        }

        Assert.Equal(23, map.Heights[9, 10]);
        Assert.Equal(23, map.Heights[10, 10]);
        Assert.Equal(23, map.Heights[9, 11]);
        Assert.Equal(23, map.Heights[10, 11]);

        // The landing in front of the grown rectangle is carved into river channel.
        foreach (var (x, y) in new[] { (9, 9), (10, 9), (8, 10), (10, 12) })
        {
            Assert.True(map.IsRiver[x, y], $"landing ({x},{y}) should be river.");
            Assert.Equal(22, map.Heights[x, y]);
        }
    }

    [Fact]
    public void BuildWaterfalls_IncludesRiverLaneOverADryBankAndCarvesItsLanding()
    {
        const int width = 32;
        const int height = 32;
        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                map.Heights[x, y] = 24;

        // High channel two lanes wide (bed 25, surface 27): (10,10) drops north into the
        // low channel; (11,10) is beside it and its flow receiver is the dry bank (11,9)
        // three below its surface.
        foreach (var (x, y) in new[] { (10, 10), (11, 10) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 25;
            map.RiverWidth[x, y] = 2;
        }

        // Low channel (bed 22, surface 24) north of the lip.
        foreach (var (x, y) in new[] { (10, 9), (10, 8) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 22;
            map.RiverWidth[x, y] = 2;
        }

        var profile = new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>()
        };
        var routing = new FlowRouting
        {
            Receiver = new int[width, height],
            Accumulation = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                routing.Receiver[x, y] = -1;
        routing.Receiver[10, 10] = 9 * width + 10;
        routing.Receiver[11, 10] = 9 * width + 11;

        RiverExtractor.BuildWaterfalls(map, routing, profile);

        // Both lanes are waterfall columns: the fall rectangle is x 10..11, y 10 and both
        // columns run from the lower surface (24) to the upstream surface (27).
        Assert.NotNull(map.WaterfallSurfaceZ);
        foreach (var (x, y) in new[] { (10, 10), (11, 10) })
        {
            Assert.True(map.IsRiver[x, y], $"({x},{y}) should be river.");
            Assert.Equal(23, map.Heights[x, y]);
            Assert.Equal(27, map.WaterfallSurfaceZ![x, y]);
        }

        // The dry bank the second lane drains onto becomes its carved landing, joined to
        // the low channel.
        Assert.True(map.IsRiver[11, 9]);
        Assert.Equal(22, map.Heights[11, 9]);
        Assert.True(map.IsRiver[10, 9]);
        Assert.Equal(22, map.Heights[10, 9]);
    }

    [Fact]
    public void BuildWaterfalls_CarvesBackProtrudingShallowLip()
    {
        const int width = 32;
        const int height = 32;
        var map = MakeWaterfallMap(width, height, 24);
        // Drop of one with a diagonal lip pair: (10,10) and (11,11) touch only at the
        // corner (11,10). (10,10) protrudes over the lower river (10,9), so it is carved
        // back to the lower surface; the remaining lip cells (10,11) and (11,11) form a
        // straight step, which is left as ordinary river.
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 11) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 14;
            map.RiverWidth[x, y] = 2;
        }

        foreach (var (x, y) in new[] { (11, 10), (10, 9), (11, 9) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 13;
            map.RiverWidth[x, y] = 2;
        }

        var profile = MakeWaterfallProfile(width, height);
        var routing = MakeWaterfallRouting(width, height);
        RiverExtractor.BuildWaterfalls(map, routing, profile);

        Assert.Null(map.WaterfallSurfaceZ);
        Assert.Equal(13, map.Heights[10, 10]);
        Assert.Equal(13, map.Heights[11, 10]);
        Assert.Equal(14, map.Heights[10, 11]);
        Assert.Equal(14, map.Heights[11, 11]);
        Assert.Equal(13, map.Heights[10, 9]);
        Assert.Equal(13, map.Heights[11, 9]);
    }

    [Fact]
    public void BuildWaterfalls_LeavesStraightShallowStepAlone()
    {
        const int width = 32;
        const int height = 32;
        var map = MakeWaterfallMap(width, height, 24);
        // Straight drop of two: two adjoining lip columns whose bounding box is exactly
        // those two columns already; no rectangle fill is needed, so they stay river.
        foreach (var (x, y) in new[] { (4, 4), (5, 4) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 16;
            map.RiverWidth[x, y] = 2;
        }

        foreach (var (x, y) in new[] { (4, 3), (5, 3) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 14;
            map.RiverWidth[x, y] = 2;
        }

        var profile = MakeWaterfallProfile(width, height);
        var routing = MakeWaterfallRouting(width, height);
        RiverExtractor.BuildWaterfalls(map, routing, profile);

        Assert.True(map.WaterfallSurfaceZ is null ||
                    map.WaterfallSurfaceZ[4, 4] == TerrainMap.NoWaterfallSurfaceZ);
        Assert.Equal(16, map.Heights[4, 4]);
        Assert.Equal(16, map.Heights[5, 4]);
    }

    [Fact]
    public void BuildWaterfalls_KeepsLipWhoseLowerSurfaceIsZero()
    {
        const int width = 32;
        const int height = 32;
        var map = MakeWaterfallMap(width, height, 24);

        // High channel (bed 2, surface 4) above a low channel whose surface sits at Z = 0
        // (bed -2). The lip level 0 is a real water surface, not the "no lip" sentinel.
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 11) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = 2;
            map.RiverWidth[x, y] = 2;
        }

        foreach (var (x, y) in new[] { (11, 10), (11, 9), (12, 10), (12, 9) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = -2;
            map.RiverWidth[x, y] = 2;
        }

        var profile = MakeWaterfallProfile(width, height);
        var routing = MakeWaterfallRouting(width, height);
        RiverExtractor.BuildWaterfalls(map, routing, profile);

        Assert.NotNull(map.WaterfallSurfaceZ);
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 10), (11, 11) })
        {
            Assert.True(map.IsRiver[x, y], $"({x},{y}) should be river.");
            Assert.Equal(-1, map.Heights[x, y]);
            Assert.Equal(4, map.WaterfallSurfaceZ![x, y]);
        }

        Assert.Equal(TerrainMap.NoWaterfallSurfaceZ, map.WaterfallSurfaceZ![10, 12]);
    }

    [Fact]
    public void BuildWaterfalls_RecordsUpstreamSurfaceAtMinusOne()
    {
        const int width = 32;
        const int height = 32;
        var map = MakeWaterfallMap(width, height, 24);

        // High channel (bed -3, surface -1) drops three blocks into a low channel (bed -6,
        // surface -4). The upstream surface -1 is a real level, not the missing-waterfall
        // sentinel.
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 11) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = -3;
            map.RiverWidth[x, y] = 2;
        }

        foreach (var (x, y) in new[] { (11, 10), (11, 9), (12, 10), (12, 9) })
        {
            map.IsRiver[x, y] = true;
            map.Heights[x, y] = -6;
            map.RiverWidth[x, y] = 2;
        }

        var profile = MakeWaterfallProfile(width, height);
        var routing = MakeWaterfallRouting(width, height);
        RiverExtractor.BuildWaterfalls(map, routing, profile);

        Assert.NotNull(map.WaterfallSurfaceZ);
        foreach (var (x, y) in new[] { (10, 10), (10, 11), (11, 10), (11, 11) })
        {
            Assert.True(map.IsRiver[x, y], $"({x},{y}) should be river.");
            Assert.Equal(-5, map.Heights[x, y]);
            Assert.Equal(-1, map.WaterfallSurfaceZ![x, y]);
        }

        Assert.Equal(TerrainMap.NoWaterfallSurfaceZ, map.WaterfallSurfaceZ![10, 12]);
    }

    private static TerrainMap MakeWaterfallMap(int width, int height, int heightZ)
    {
        var map = new TerrainMap
        {
            Width = width,
            Height = height,
            Heights = new int[width, height],
            IsOcean = new bool[width, height],
            IsCliff = new bool[width, height],
            IsBeach = new bool[width, height],
            IsRiver = new bool[width, height],
            RiverWidth = new int[width, height],
            IsBank = new bool[width, height],
            IsLake = new bool[width, height],
            LakeSurfaceZ = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                map.Heights[x, y] = heightZ;
        return map;
    }

    private static WorldGenProfile MakeWaterfallProfile(int width, int height)
    {
        return new WorldGenProfile
        {
            Width = width,
            Height = height,
            SeaLevelZ = 12,
            SurfaceMaxZ = 28,
            RockFloorZ = -63,
            BedrockZ = -64,
            BedrockTemplate = "Bedrock",
            StoneBands = new List<StoneBand>()
        };
    }

    private static FlowRouting MakeWaterfallRouting(int width, int height)
    {
        var routing = new FlowRouting
        {
            Receiver = new int[width, height],
            Accumulation = new int[width, height]
        };
        for (var y = 0; y < height; ++y)
            for (var x = 0; x < width; ++x)
                routing.Receiver[x, y] = -1;
        return routing;
    }
}
