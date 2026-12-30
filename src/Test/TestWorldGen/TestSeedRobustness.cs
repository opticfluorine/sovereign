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
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Per-seed summary of one robustness plan: the numbers the assertions need, and
///     nothing else, so that the heavy plan maps can be released as soon as the plan
///     completes.
/// </summary>
public sealed record SeedSummary(ulong Seed, int Width, int Height, int LandCells,
    int RiverCount, IReadOnlyDictionary<BiomeId, double> BiomePercentages, int OutOfBoundsHeights)
{
    /// <summary>
    ///     Land fraction of the footprint.
    /// </summary>
    public double LandFraction => LandCells / (double)(Width * Height);
}

/// <summary>
///     Shares the eight robustness plans across the seed-robustness tests, so each seed
///     is generated exactly once per test run regardless of how many tests read it.
/// </summary>
[CollectionDefinition(nameof(SeedRobustnessCollection))]
public sealed class SeedRobustnessCollection : ICollectionFixture<SeedRobustnessFixture>;

/// <summary>
///     Generates the robustness plans serially in construction order and keeps only
///     their summaries. Plans are generated one at a time and released before the next
///     begins to bound peak memory on small hosts.
/// </summary>
public sealed class SeedRobustnessFixture
{
    /// <summary>
    ///     Seeds sampled. Small, fixed, and inclusive of the golden seed.
    /// </summary>
    public static readonly ulong[] Seeds = { 1, 2, 3, 5, 7, 11, 42, 12345 };

    private const int Footprint = 512;

    /// <summary>
    ///     One summary per sampled seed, in <see cref="Seeds" /> order.
    /// </summary>
    public IReadOnlyList<SeedSummary> Summaries { get; }

    public SeedRobustnessFixture()
    {
        var profile = LoadProfile();
        var list = new List<SeedSummary>(Seeds.Length);
        foreach (var seed in Seeds)
        {
            list.Add(PlanAndSummarize(profile, seed));
        }

        Summaries = list;
    }

    /// <summary>
    ///     Loads the shipped default profile rescaled to the robustness footprint. The
    ///     layout is dropped so that the contract tested here is the terrain and biome
    ///     section alone; layout honoring is tested at native scale. The river minimum
    ///     length is rescaled with the footprint: the shipped 64 blocks is calibrated for
    ///     2048, and at 512 a quarter-scale drainage network yields headwater paths of at
    ///     most 60 to 270 cells, so the shipped value would discard every river on a
    ///     low-land seed.
    /// </summary>
    private static WorldGenProfile LoadProfile()
    {
        var profile = new ProfileLoader(FullScaleFixture.ShippedProfileDirectory()).Load("default");
        profile.Width = Footprint;
        profile.Height = Footprint;
        profile.Layout = null;
        profile.Preview = new PreviewOptions { MaxDimension = PreviewOptions.MinMaxDimension };
        if (profile.Rivers is { } rivers)
        {
            rivers.MinLength = Math.Max(8, rivers.MinLength * Footprint / 2048);
        }

        return profile;
    }

    /// <summary>
    ///     Runs one plan, reduces it to a summary, and releases the plan before returning.
    /// </summary>
    private static SeedSummary PlanAndSummarize(WorldGenProfile profile, ulong seed)
    {
        var staging = Path.Combine(Path.GetTempPath(), "worldgen-seed-robustness",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var plan = new WorldGenPipeline().Plan(profile, "default", seed, 0, 0,
                Path.Combine(staging, "preview.png"), staging,
                TestResolvedTemplates.ForProfile(profile), null);

            var outOfBounds = 0;
            var map = plan.Terrain;
            for (var y = 0; y < map.Height; ++y)
            {
                for (var x = 0; x < map.Width; ++x)
                {
                    var h = map.Heights[x, y];
                    if (h < profile.RockFloorZ + 8 || h > profile.SurfaceMaxZ) ++outOfBounds;
                }
            }

            return new SeedSummary(seed, plan.Statistics.Width, plan.Statistics.Height,
                plan.Statistics.LandCells, plan.Statistics.RiverCount,
                plan.Statistics.BiomePercentages!, outOfBounds);
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }
}

/// <summary>
///     Cross-seed robustness of the shipped parameters at a mid-size footprint. The
///     128x128 unit profile retunes every threshold for its size, so it cannot detect
///     a shipped parameter that only works for some seeds. Reads the shared
///     <see cref="SeedRobustnessFixture" />.
/// </summary>
[Trait(TestCategory.Name, TestCategory.FullScale)]
[Collection(nameof(SeedRobustnessCollection))]
public class TestSeedRobustness
{
    private readonly IReadOnlyList<SeedSummary> summaries;

    public TestSeedRobustness(SeedRobustnessFixture fixture)
    {
        summaries = fixture.Summaries;
    }

    /// <summary>
    ///     Every seed yields a world with both land and water in sane proportions, at
    ///     least one river, and heights within bounds. The thresholds are loose: the
    ///     point is to catch a seed that produces no land, an all-ocean world, or a
    ///     crashed hydrology, not to pin the exact fraction.
    /// </summary>
    [Fact]
    public void EverySeed_ProducesHabitableWorld()
    {
        var failures = new List<string>();
        foreach (var s in summaries)
        {
            if (s.LandFraction < 0.10 || s.LandFraction > 0.90)
            {
                failures.Add($"seed {s.Seed}: land fraction {s.LandFraction:P1} outside [10%, 90%]");
            }

            if (s.RiverCount == 0)
            {
                failures.Add($"seed {s.Seed}: no rivers extracted (land {s.LandFraction:P1})");
            }

            if (s.OutOfBoundsHeights > 0)
            {
                failures.Add($"seed {s.Seed}: {s.OutOfBoundsHeights} heights out of bounds");
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    /// <summary>
    ///     Every seed produces the biome variety the shipped table promises: the ocean,
    ///     shelf, beach, grassland, forest, and at least one of taiga, savanna, or
    ///     desert appear. A seed that collapses to one or two biomes indicates a climate
    ///     field normalization problem specific to that footprint.
    /// </summary>
    [Fact]
    public void EverySeed_ProducesBiomeVariety()
    {
        var required = new[]
        {
            BiomeId.Ocean, BiomeId.Shelf, BiomeId.Beach, BiomeId.Grassland, BiomeId.Forest
        };
        var optionalAnyOf = new[] { BiomeId.Taiga, BiomeId.Savanna, BiomeId.Desert };
        var failures = new List<string>();

        foreach (var s in summaries)
        {
            var present = s.BiomePercentages;
            var missing = required.Where(b => !present.ContainsKey(b)).Select(b => b.ToString()).ToList();
            if (missing.Count > 0)
            {
                failures.Add($"seed {s.Seed}: missing {string.Join(", ", missing)} " +
                             $"(present: {string.Join(", ", present.Keys)})");
            }

            if (!optionalAnyOf.Any(present.ContainsKey))
            {
                failures.Add($"seed {s.Seed}: none of {string.Join("/", optionalAnyOf)} present");
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    /// <summary>
    ///     Land fraction is stable across seeds: the standard deviation over the seed
    ///     sample stays under the baseline. A high variance means the continentalness
    ///     field normalization is sensitive to the seed in a way a player would notice
    ///     between worlds.
    ///
    ///     Baseline: the shipped <c>default.json</c> measures 7.5% at the 512 footprint
    ///     (fractions from 21% to 41%; the edge margin is footprint-relative, so the land
    ///     loss it costs at 2048 is proportionally the same here). The threshold sits above
    ///     that so the test trips on regression rather than on the known state; tightening
    ///     the threshold is a parameter-tuning task, not a test fix.
    /// </summary>
    [Fact]
    public void LandFraction_IsStableAcrossSeeds()
    {
        var fractions = summaries.Select(s => s.LandFraction).ToList();
        var mean = fractions.Average();
        var variance = fractions.Sum(f => (f - mean) * (f - mean)) / fractions.Count;
        var deviation = Math.Sqrt(variance);
        Assert.True(deviation < 0.12,
            $"Land fraction standard deviation {deviation:P1} over seeds [{string.Join(", ", SeedRobustnessFixture.Seeds)}] " +
            $"exceeds 12%; fractions: {string.Join(", ", fractions.Select(f => f.ToString("P1")))}");
    }
}
