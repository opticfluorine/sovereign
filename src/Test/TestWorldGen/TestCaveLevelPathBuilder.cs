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
using Sovereign.WorldGen;
using Sovereign.WorldGen.Caves;
using Sovereign.WorldGen.Noise;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Tests for the wandering level path builder: the descent schedule, the ceiling band,
///     the start and end cells, the spacing of starts, and the per-pair limit.
/// </summary>
public class TestCaveLevelPathBuilder
{
    /// <summary>
    ///     Synthetic map size used by the tests.
    /// </summary>
    private const int MapSize = 256;

    [Fact]
    public void BuildPaths_DescendsFromTheUpperFloorIntoTheLowerLevel()
    {
        var levels = DryLevels();
        var paths = BuildPaths(levels, pathsPerPair: 2);

        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            Assert.True(path.ReachesLowerLevel,
                "An open lower level should always be reached from an open upper level.");
            Assert.Equal(path.UpperLevel + 1, path.LowerLevel);
            Assert.Equal(levels[path.UpperLevel].FloorZ[path.StartX, path.StartY],
                path.StartFloorZ);
            Assert.True(levels[path.UpperLevel].Open[path.StartX, path.StartY],
                "A path must start in an open cell of the upper level.");

            var last = path.Cells[^1];
            Assert.True(levels[path.LowerLevel].Open[last.X, last.Y],
                "A reaching path must end in an open cell of the lower level.");
            Assert.True(last.FloorZ <= levels[path.LowerLevel].FloorZ[last.X, last.Y],
                $"A reaching path must bottom out on the lower level's local floor, got " +
                $"{last.FloorZ} against floor {levels[path.LowerLevel].FloorZ[last.X, last.Y]}.");
        }
    }

    [Fact]
    public void BuildPaths_CellsStepOneCellAndStepAtMostOneBlock()
    {
        var levels = DryLevels();
        var paths = BuildPaths(levels, pathsPerPair: 1);

        Assert.NotEmpty(paths);
        foreach (var path in paths)
        {
            for (var i = 0; i < path.Cells.Count; ++i)
            {
                var cell = path.Cells[i];
                Assert.InRange(cell.Height, CaveEntranceTube.MinHeight, CaveEntranceTube.MaxHeight);
                if (i == 0) continue;

                var previous = path.Cells[i - 1];
                Assert.True(Math.Max(Math.Abs(cell.X - previous.X),
                        Math.Abs(cell.Y - previous.Y)) == 1,
                    "Consecutive path cells must be neighbors.");
                Assert.True(Math.Abs(cell.FloorZ - previous.FloorZ) <= 1,
                    $"Path floor stepped {previous.FloorZ} -> {cell.FloorZ} at step {i}.");
            }
        }
    }

    [Fact]
    public void BuildPaths_StartSitesAreSpacedApart()
    {
        var levels = DryLevels();
        var paths = BuildPaths(levels, pathsPerPair: 3);

        for (var i = 0; i < paths.Count; ++i)
        {
            for (var j = i + 1; j < paths.Count; ++j)
            {
                var distance = Math.Max(Math.Abs(paths[i].StartX - paths[j].StartX),
                    Math.Abs(paths[i].StartY - paths[j].StartY));
                Assert.True(distance >= 16,
                    $"Paths {i} and {j} start only {distance} cells apart.");
            }
        }
    }

    [Fact]
    public void BuildPaths_RespectsPerPairLimit()
    {
        var levels = DryLevels();
        var paths = BuildPaths(levels, pathsPerPair: 2);

        Assert.Equal(2, paths.Count);
    }

    [Fact]
    public void BuildPaths_ZeroPerPair_ProducesNone()
    {
        var levels = DryLevels();
        var paths = BuildPaths(levels, pathsPerPair: 0);

        Assert.Empty(paths);
    }

    /// <summary>
    ///     Creates two dry levels with a 16-block base gap and open cells over the whole
    ///     map.
    /// </summary>
    /// <returns>Level maps.</returns>
    private static List<CaveLevelMap> DryLevels()
    {
        return new List<CaveLevelMap>
        {
            MakeOpenLevel(-16),
            MakeOpenLevel(-32)
        };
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
            Worley = new byte[MapSize, MapSize],
            WaterExcluded = new bool[MapSize, MapSize]
        };
    }

    /// <summary>
    ///     Builds paths between the two dry levels.
    /// </summary>
    /// <param name="levels">Level maps.</param>
    /// <param name="pathsPerPair">Configured paths per level pair.</param>
    /// <returns>Placed paths.</returns>
    private static List<CaveLevelPath> BuildPaths(List<CaveLevelMap> levels, int pathsPerPair)
    {
        var options = new CaveOptions { PathsPerLevelPair = pathsPerPair };
        return new CaveLevelPathBuilder().Build(levels, options,
            SeedDerivation.DeriveSubSeed(42UL, "Caves.LevelPaths"));
    }
}
