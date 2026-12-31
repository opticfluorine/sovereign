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
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Shares one un-terraced entrance plan across the slope-mouth contract tests.
///     Terracing removes walkable hillsides, so the terraced region fixture places cliff
///     mouths only; zeroing every terrace step restores the slope-face terrain and the
///     slope-mouth branch of the contract. A 256 footprint with three entrances measured
///     3/3 slope mouths in ~1 s, cheap enough for the default tier.
/// </summary>
[CollectionDefinition(nameof(SlopeEntranceCollection))]
public sealed class SlopeEntranceCollection : ICollectionFixture<SlopeEntranceFixture>;

public sealed class SlopeEntranceFixture : IDisposable
{
    public const int EntranceCount = 3;

    /// <summary>
    ///     Footprint side. Measured: the 128 synthetic profile places zero entrances
    ///     (every land cell sits inside the default 16-block mouth land distance), while
    ///     this 256 threelands footprint places all three.
    /// </summary>
    public const int Footprint = 256;

    public SlopeEntranceFixture()
    {
        var profile = new ProfileLoader(FullScaleFixture.ShippedProfileDirectory())
            .Load("threelands");
        profile.Width = Footprint;
        profile.Height = Footprint;
        foreach (var definition in profile.Biomes!.Definitions.Values)
        {
            definition.TerraceStep = 0;
        }

        profile.Caves!.SurfaceMouths = 0;
        profile.Caves.SurfaceEntrances = EntranceCount;
        Plan = RetainedPlan.Run(profile, "threelands", FullScaleFixture.Seed);
    }

    public RetainedPlan Plan { get; }

    public void Dispose()
    {
        Plan.Dispose();
    }
}

/// <summary>
///     Slope-mouth branch of the hillside cave entrance contract, in the default tier:
///     an un-terraced threelands plan whose entrances open on walkable hillside faces.
///     The terraced fixture in <see cref="TestCaveEntrances" /> covers the cliff-mouth
///     branch; both use <see cref="CaveEntranceContract" />.
/// </summary>
[Collection(nameof(SlopeEntranceCollection))]
public class TestCaveEntrancesSlope
{
    public TestCaveEntrancesSlope(SlopeEntranceFixture fixture)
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
    ///     The mouth is a walk-in opening in a face, not a pit. This un-terraced fixture
    ///     must place at least one slope mouth so the slope branch of the contract is
    ///     exercised; the cliff branch is exercised by <see cref="TestCaveEntrances" />.
    /// </summary>
    [Fact]
    public void Mouths_AreWalkInsInSlopeFaces()
    {
        var (slope, cliff) = CaveEntranceContract.AssertWalkInFaces(Plan);
        Assert.True(slope > 0,
            $"The un-terraced fixture placed no slope mouth ({cliff} cliff, 0 slope): the slope branch under test is vacuous.");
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
