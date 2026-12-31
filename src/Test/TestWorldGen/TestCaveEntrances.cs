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
using System.IO;
using Sovereign.WorldGen;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Shares one region-scale plan with hillside cave entrances across the entrance
///     contract tests. The shipped profile's <c>surfaceEntrances</c> is overridden to
///     three so the contract is never checked vacuously; the plan is otherwise the
///     same quarter-scale threelands run as the region tier. The shipped profile is
///     terraced, so this fixture places cliff mouths; the slope-mouth branch lives in
///     <see cref="TestCaveEntrancesSlope" />.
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
///     tubes neither pierce water nor end under one. The contract itself is shared with
///     <see cref="TestCaveEntrancesSlope" />; this class runs it on the terraced fixture.
/// </summary>
[Trait(TestCategory.Name, TestCategory.FullScale)]
[Collection(nameof(EntranceCollection))]
public class TestCaveEntrances
{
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
        CaveEntranceContract.AssertTubeColumnsCarved(Plan);
    }

    /// <summary>
    ///     The mouth is a walk-in opening in a face, not a pit. This terraced fixture must
    ///     place at least one cliff mouth (terrace riser) so the cliff branch of the contract
    ///     is exercised; the slope branch is exercised by <see cref="TestCaveEntrancesSlope" />.
    /// </summary>
    [Fact]
    public void Mouths_AreWalkInsInAFace()
    {
        var (slope, cliff) = CaveEntranceContract.AssertWalkInFaces(Plan);
        Assert.True(cliff > 0,
            $"The terraced fixture placed no cliff mouth ({slope} slope, 0 cliff): the cliff branch under test is vacuous.");
        Assert.Equal(Plan.Plan.Caves!.Entrances.Count, slope + cliff);
    }

    /// <summary>
    ///     No tube cell sits under or beside surface water: every tube cell is
    ///     water-clear per the level's water exclusion, and the walk cannot enter a
    ///     water-excluded cell, so any violation is an assembler leak.
    /// </summary>
    [Fact]
    public void Tubes_StayClearOfSurfaceWater()
    {
        CaveEntranceContract.AssertTubesClearOfSurfaceWater(Plan);
    }

    /// <summary>
    ///     Tube stats are reported for the shallowest level only.
    /// </summary>
    [Fact]
    public void Stats_ReportEntranceCounts()
    {
        CaveEntranceContract.AssertStatsReportEntrances(Plan);
    }
}
