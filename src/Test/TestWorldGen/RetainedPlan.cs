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
using Sovereign.WorldGen;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Category trait of tests that generate a full shipped-scale world (thousands of
///     segment blobs, tens of seconds). Excluded from the default run; include with
///     <c>dotnet test --filter Category=FullScale</c>.
/// </summary>
public static class TestCategory
{
    /// <summary>
    ///     Trait name.
    /// </summary>
    public const string Name = "Category";

    /// <summary>
    ///     Full-scale, opt-in tier.
    /// </summary>
    public const string FullScale = "FullScale";
}

/// <summary>
///     A completed plan whose staging directory is retained for the lifetime of the
///     fixture, so that tests can decode the committed segment blobs. Shared across the
///     tests of one class via xunit collection fixtures.
/// </summary>
public sealed class RetainedPlan : IDisposable
{
    private RetainedPlan(WorldGenPlan plan, string stagingDirectory,
        WorldGenResolvedTemplates templates)
    {
        Plan = plan;
        StagingDirectory = stagingDirectory;
        Templates = templates;
    }

    /// <summary>
    ///     The completed plan.
    /// </summary>
    public WorldGenPlan Plan { get; }

    /// <summary>
    ///     Staging directory holding the committed segment blobs and staged decorations.
    /// </summary>
    public string StagingDirectory { get; }

    /// <summary>
    ///     Resolved templates of the plan, for decoding segment palettes.
    /// </summary>
    public WorldGenResolvedTemplates Templates { get; }

    /// <summary>
    ///     Decoded segments by world index, so repeated column reads do not re-parse blobs.
    /// </summary>
    private readonly Dictionary<(int, int, int), SegmentView> cache = new();

    /// <summary>
    ///     Decodes one committed segment by world segment index, caching the result.
    /// </summary>
    /// <param name="segmentX">World segment X index.</param>
    /// <param name="segmentY">World segment Y index.</param>
    /// <param name="segmentZ">World segment Z index.</param>
    /// <returns>Decoded segment.</returns>
    public SegmentView Segment(int segmentX, int segmentY, int segmentZ)
    {
        var key = (segmentX, segmentY, segmentZ);
        if (!cache.TryGetValue(key, out var view))
        {
            view = SegmentView.Read(StagingDirectory, segmentX, segmentY, segmentZ, Templates);
            cache[key] = view;
        }

        return view;
    }

    /// <summary>
    ///     Runs a plan and retains its staging directory.
    /// </summary>
    /// <param name="profile">Profile to run.</param>
    /// <param name="profileName">Profile name.</param>
    /// <param name="seed">World seed.</param>
    /// <param name="originX">World X of the footprint origin.</param>
    /// <param name="originY">World Y of the footprint origin.</param>
    /// <returns>Retained plan.</returns>
    public static RetainedPlan Run(WorldGenProfile profile, string profileName, ulong seed,
        int originX = 0, int originY = 0)
    {
        var staging = Path.Combine(Path.GetTempPath(), "worldgen-retained",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var templates = TestResolvedTemplates.ForProfile(profile);
        var preview = Path.Combine(staging, "preview.png");
        var plan = new WorldGenPipeline().Plan(profile, profileName, seed, originX, originY,
            preview, staging, templates, null);
        return new RetainedPlan(plan, staging, templates);
    }

    public void Dispose()
    {
        if (Directory.Exists(StagingDirectory))
        {
            Directory.Delete(StagingDirectory, true);
        }
    }
}
