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
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Shares one retained 128x128 biome-and-cave plan across the segment-scale tests,
///     which otherwise each pay for a full pipeline run plus segment decoding.
/// </summary>
[CollectionDefinition(nameof(SegmentPlanCollection))]
public sealed class SegmentPlanCollection : ICollectionFixture<SegmentPlanFixture>;

/// <summary>
///     Fixture that generates the segment-scale plan once and retains its staging
///     directory until the collection is torn down.
/// </summary>
public sealed class SegmentPlanFixture : IDisposable
{
    /// <summary>
    ///     Seed of the segment-scale plan.
    /// </summary>
    public const ulong Seed = 12345;

    /// <summary>
    ///     The retained segment-scale plan.
    /// </summary>
    public RetainedPlan Plan { get; }

    /// <summary>
    ///     Generates the segment-scale plan with a cave level shallow enough for the
    ///     mouth site rule to admit sites, so that the mouth and carve contracts are
    ///     exercised rather than checked vacuously.
    /// </summary>
    public SegmentPlanFixture()
    {
        var profile = TestProfiles.CreateSmall128Biomes();
        profile.CaveLevels = new List<CaveLevel> { new() { FloorZ = -12, Headroom = 2 } };
        profile.Caves = new CaveOptions { ShaftsPerLevelPair = 2, SurfaceMouths = 2 };
        Plan = RetainedPlan.Run(profile, "segment128", Seed);
    }

    public void Dispose()
    {
        Plan.Dispose();
    }
}
