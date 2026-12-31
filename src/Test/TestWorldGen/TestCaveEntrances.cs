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
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Shares one region-scale plan with hillside cave entrances across the entrance
///     contract tests. The shipped profile's <c>surfaceEntrances</c> is overridden to
///     three so the contract is never checked vacuously; the plan is otherwise the
///     same quarter-scale threelands run as the region tier.
/// </summary>
[CollectionDefinition(nameof(EntranceCollection))]
public sealed class EntranceCollection : ICollectionFixture<EntranceFixture>;

public sealed class EntranceFixture : IDisposable
{
    public const int EntranceCount = 3;

    public EntranceFixture()
    {
        var profile = new ProfileLoader(FullScaleFixture.ShippedProfileDirectory())
            .Load("threelands");
        profile.Width = FullScaleFixture.Footprint;
        profile.Height = FullScaleFixture.Footprint;
        profile.Caves!.SurfaceEntrances = EntranceCount;
        Plan = RetainedPlan.Run(profile, "threelands", FullScaleFixture.Seed);
    }

    public RetainedPlan Plan { get; }

    public void Dispose()
    {
        Plan.Dispose();
    }
}

/// <summary>
///     Region-scale contract for hillside cave entrance tubes, asserted on committed
///     segment blocks: every tube cell's column is carved air over a solid floor, the
///     mouth is an opening in a hillside face (solid lip uphill, walk-in entrance), and
///     tubes neither pierce water nor end under one.
/// </summary>
[Trait(TestCategory.Name, TestCategory.FullScale)]
[Collection(nameof(EntranceCollection))]
public class TestCaveEntrances
{
    private const string Air = SegmentView.Air;

    public TestCaveEntrances(EntranceFixture fixture)
    {
        Plan = fixture.Plan;
    }

    private RetainedPlan Plan { get; }

    /// <summary>
    ///     Every tube cell column is air over <c>[FloorZ+1, FloorZ+Height]</c> in the
    ///     committed blocks, with a solid floor block beneath.
    /// </summary>
    [Fact]
    public void Tubes_CarveAirColumnsWithSolidFloors()
    {
        var caves = Plan.Plan.Caves!;
        Assert.NotEmpty(caves.Entrances);
        var offenders = new List<string>();
        foreach (var tube in caves.Entrances)
        {
            foreach (var cell in tube.Cells)
            {
                for (var z = cell.FloorZ + 1; z <= cell.FloorZ + cell.Height; ++z)
                {
                    var block = BlockAt(cell.X, cell.Y, z);
                    if (block != Air)
                    {
                        offenders.Add($"({cell.X},{cell.Y}) z={z}: {BlockName(block)}");
                    }
                }

                var floor = BlockAt(cell.X, cell.Y, cell.FloorZ);
                if (floor == Air)
                {
                    offenders.Add($"({cell.X},{cell.Y}) floor z={cell.FloorZ}: air");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} tube cells not carved as specified: {string.Join("; ", offenders.Take(8))}");
    }

    /// <summary>
    ///     The mouth is a walk-in opening in a face, not a pit. The entrance column is air
    ///     from its floor through the opening. A slope mouth is cut through the surface
    ///     with a solid uphill lip; a cliff mouth (terrace riser) is a covered doorway:
    ///     the block above the opening stays solid and the shelf the mouth faces sits
    ///     exactly at the mouth floor.
    /// </summary>
    [Fact]
    public void Mouths_AreWalkInsInAFace()
    {
        var caves = Plan.Plan.Caves!;
        var terrain = Plan.Plan.Terrain;
        Assert.NotEmpty(caves.Entrances);
        var offenders = new List<string>();
        foreach (var tube in caves.Entrances)
        {
            var entrance = tube.Cells[0];
            var top = entrance.FloorZ + entrance.Height;
            for (var z = entrance.FloorZ + 1; z <= top; ++z)
            {
                if (BlockAt(entrance.X, entrance.Y, z) != Air)
                {
                    offenders.Add($"tube ({tube.EntranceX},{tube.EntranceY}): " +
                                  $"entrance column blocked at z={z}");
                }
            }

            var surfaceZ = terrain.Heights[entrance.X, entrance.Y];
            var (ax, ay) = (entrance.X + tube.HeadingX, entrance.Y + tube.HeadingY);
            if (top >= surfaceZ)
            {
                // Slope mouth: the mouth is open through the surface and the cell one step
                // uphill of the entrance (opposite the heading) is a solid lip.
                var (lx, ly) = (tube.EntranceX - tube.HeadingX, tube.EntranceY - tube.HeadingY);
                if (BlockAt(lx, ly, terrain.Heights[lx, ly]) == Air)
                {
                    offenders.Add($"tube ({tube.EntranceX},{tube.EntranceY}): " +
                                  $"lip ({lx},{ly}) open to the sky");
                }
            }
            else
            {
                // Cliff mouth: a covered doorway under a lintel, facing a lower shelf whose
                // surface is the mouth floor (no step) at least four blocks below.
                if (BlockAt(entrance.X, entrance.Y, top + 1) == Air)
                {
                    offenders.Add($"tube ({tube.EntranceX},{tube.EntranceY}): " +
                                  $"cliff mouth lintel z={top + 1} open");
                }

                if (terrain.Heights[ax, ay] != entrance.FloorZ)
                {
                    offenders.Add($"tube ({tube.EntranceX},{tube.EntranceY}): " +
                                  $"cliff mouth faces ({ax},{ay}) at z={terrain.Heights[ax, ay]}, " +
                                  $"not its floor {entrance.FloorZ}");
                }

                if (surfaceZ - terrain.Heights[ax, ay] < 4)
                {
                    offenders.Add($"tube ({tube.EntranceX},{tube.EntranceY}): " +
                                  $"cliff face too low ({surfaceZ} -> {terrain.Heights[ax, ay]})");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} mouths not walk-in faces: {string.Join("; ", offenders.Take(8))}");
    }

    /// <summary>
    ///     No tube cell sits under or beside surface water: every tube cell is
    ///     water-clear per the level's water exclusion, and the walk cannot enter a
    ///     water-excluded cell, so any violation is an assembler leak.
    /// </summary>
    [Fact]
    public void Tubes_StayClearOfSurfaceWater()
    {
        var caves = Plan.Plan.Caves!;
        var level = caves.Levels[0];
        var offenders = new List<string>();
        foreach (var tube in caves.Entrances)
        {
            foreach (var cell in tube.Cells)
            {
                if (level.WaterExcluded[cell.X, cell.Y])
                {
                    offenders.Add($"({cell.X},{cell.Y}) in the water exclusion");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            $"{offenders.Count} tube cells sit in the water exclusion: {string.Join("; ", offenders.Take(8))}");
    }

    /// <summary>
    ///     Tube stats are reported for the shallowest level only.
    /// </summary>
    [Fact]
    public void Stats_ReportEntranceCounts()
    {
        var caves = Plan.Plan.Caves!;
        var stats = Plan.Plan.Statistics.Caves!;
        Assert.Equal(caves.Entrances.Count, stats.Levels[0].EntranceCount);
        Assert.Equal(caves.Entrances.Count(e => e.ReachesCavern),
            stats.Levels[0].EntrancesReachingCavern);
        Assert.All(stats.Levels.Skip(1),
            l => Assert.Equal(0, l.EntranceCount));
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
    ///     Renders a block name for a failure message.
    /// </summary>
    private static string BlockName(string block)
    {
        return block == Air ? "air" : block;
    }
}
