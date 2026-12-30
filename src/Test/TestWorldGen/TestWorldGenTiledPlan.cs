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
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sovereign.EngineCore.Events;
using Sovereign.EngineCore.Events.Details;
using Sovereign.EngineCore.Systems.WorldManagement;
using Sovereign.ServerCore.Configuration;
using Sovereign.ServerCore.Systems.ServerChat;
using Sovereign.ServerCore.Systems.WorldGeneration;
using Sovereign.WorldGen;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Tests for the tiled plan flow: /worldgen plan --world-size, the tile add/list/remove
///     commands, coverage and overlap validation, and tiled commit/replace.
/// </summary>
public class TestWorldGenTiledPlan
{
    /// <summary>
    ///     Sender entity ID used in tests.
    /// </summary>
    private const ulong SenderEntityId = 0x2345;

    [Fact]
    public void Plan_WorldSize_StagesTiledPlanShell()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("plan 5 --world-size 4096,2048", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        var tiled = fixture.Services.StagedTiledPlan;
        Assert.NotNull(tiled);
        Assert.Equal((ulong)5, tiled!.Seed);
        Assert.Equal(4096, tiled.WorldWidth);
        Assert.Equal(2048, tiled.WorldHeight);
        Assert.Equal(0, tiled.WorldOriginX);
        Assert.Equal(0, tiled.WorldOriginY);
        Assert.False(tiled.EdgeMarginOnSeams);
        Assert.Empty(tiled.TilesSnapshot());
        Assert.Contains(SentMessages(fixture.Sender),
            m => m.Contains("Tiled plan started", StringComparison.Ordinal));
    }

    [Fact]
    public void Plan_WorldSizeWithOriginAndSeamMargin_CarriesPlacement()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("plan 5 --world-size 4096,2048 --at 1000,-500 --seam-margin",
            SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        var tiled = fixture.Services.StagedTiledPlan;
        Assert.NotNull(tiled);
        Assert.Equal(1000, tiled!.WorldOriginX);
        Assert.Equal(-500, tiled.WorldOriginY);
        Assert.True(tiled.EdgeMarginOnSeams);
    }

    [Fact]
    public void Plan_WorldSizeWithProfile_ReportsUsage()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("plan 5 --profile default --world-size 4096,2048", SenderEntityId);

        Assert.StartsWith("Usage:", SingleMessage(fixture.Sender));
    }

    [Fact]
    public void Plan_SeamMarginWithoutWorldSize_Refused()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("plan 5 --seam-margin", SenderEntityId);

        Assert.Contains("--seam-margin requires --world-size", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_BadWorldSize_ReportsUsage()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("plan 5 --world-size 4096", SenderEntityId);
        Assert.StartsWith("Usage:", SingleMessage(fixture.Sender));

        fixture.Sender.Reset();
        fixture.Handler.Handle("plan 5 --world-size 0,2048", SenderEntityId);
        Assert.StartsWith("Usage:", SingleMessage(fixture.Sender));
    }

    [Fact]
    public void TileAdd_WithoutTiledPlan_Refused()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("tile add --profile default --at 0,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Contains("no tiled plan is staged", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TileAdd_BadArgs_ReportsUsage()
    {
        var fixture = CreateFixture();

        fixture.Handler.Handle("tile", SenderEntityId);
        Assert.StartsWith("Usage:", SingleMessage(fixture.Sender));

        fixture.Sender.Reset();
        fixture.Handler.Handle("tile add --profile default", SenderEntityId);
        Assert.StartsWith("Usage:", SingleMessage(fixture.Sender));

        fixture.Sender.Reset();
        fixture.Handler.Handle("tile bogus", SenderEntityId);
        Assert.StartsWith("Usage:", SingleMessage(fixture.Sender));
    }

    [Fact]
    public void TileAdd_PlansTileWithPlacement()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("tile add --profile default --at 0,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        WaitUntil(() => fixture.Services.StagedTiledPlan!.TilesSnapshot().Count == 1,
            "tile planning");

        var tiled = fixture.Services.StagedTiledPlan!;
        var tile = Assert.Single(tiled.TilesSnapshot());
        Assert.Equal(0, tile.OriginX);
        Assert.Equal(0, tile.OriginY);
        Assert.Equal("default", tile.ProfileName);
        Assert.Equal(2048, tile.Width);
        Assert.Equal(2048, tile.Height);
        Assert.NotNull(tile.Plan.Placement);
        Assert.Equal(0, tile.Plan.Placement!.Value.OriginX);
        Assert.Equal(4096, tile.Plan.Placement.Value.WorldWidth);
        Assert.Equal(2048, tile.Plan.Placement.Value.WorldHeight);
        Assert.Contains(SentMessages(fixture.Sender),
            m => m.Contains("Tile (0, 0) of world 4096x2048 planned", StringComparison.Ordinal));
    }

    [Fact]
    public void TileAdd_SecondTileAtRightHalf_HasOffsetPlacement()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("tile add --profile default --at 2048,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        WaitUntil(() => fixture.Services.StagedTiledPlan!.TilesSnapshot().Count == 1,
            "tile planning");

        var tile = fixture.Services.StagedTiledPlan!.TilesSnapshot()[0];
        Assert.Equal(2048, tile.OriginX);
        Assert.NotNull(tile.Plan.Placement);
        Assert.Equal(2048, tile.Plan.Placement!.Value.OriginX);
        Assert.Equal(4096, tile.Plan.Placement.Value.WorldWidth);
    }

    [Fact]
    public void TileAdd_TileWorldOrigin_OffsetsPlacementOrigin()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048, originX: 100, originY: 200);

        fixture.Handler.Handle("tile add --profile default --at 2048,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        WaitUntil(() => fixture.Services.StagedTiledPlan!.TilesSnapshot().Count == 1,
            "tile planning");

        var tile = fixture.Services.StagedTiledPlan!.TilesSnapshot()[0];
        Assert.Equal(2048, tile.OriginX);
        Assert.NotNull(tile.Plan.Placement);
        Assert.Equal(2148, tile.Plan.Placement!.Value.OriginX);
        Assert.Equal(200, tile.Plan.Placement.Value.OriginY);
        Assert.Equal(100, tile.Plan.Placement.Value.WorldOriginX);
        Assert.Equal(200, tile.Plan.Placement.Value.WorldOriginY);
    }

    [Fact]
    public void TileAdd_OutsideWorld_Refused()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("tile add --profile default --at 2048,1024", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Contains("does not fit world 4096x2048", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
        Assert.Empty(fixture.Services.StagedTiledPlan!.TilesSnapshot());
    }

    [Fact]
    public void TileAdd_NegativeOrigin_Refused()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("tile add --profile default --at -1,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Contains("does not fit world 4096x2048", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TileAdd_PartialOverlap_Refused()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);

        fixture.Handler.Handle("tile add --profile default --at 1024,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        var message = SingleMessage(fixture.Sender);
        Assert.Contains("Tile add refused", message, StringComparison.Ordinal);
        Assert.Contains("overlaps placed tile at (0, 0)", message, StringComparison.Ordinal);
        Assert.Contains("over (1024,0)-(2047,2047)", message, StringComparison.Ordinal);
        Assert.Contains("tile remove --at 0,0", message, StringComparison.Ordinal);
        Assert.Single(fixture.Services.StagedTiledPlan!.TilesSnapshot());
    }

    [Fact]
    public void TileAdd_ContainedInPlacedTile_Refused()
    {
        // A placed 1024x1024 tile at (1024,0) and a 2048x2048 add at (0,0): the new tile
        // fully contains the placed one, origins differ, so the add is refused.
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        var tiled = fixture.Services.StagedTiledPlan!;
        tiled.Upsert(BuildPlan(fixture, 7, "default", 1024, 0, 1024, 1024));

        fixture.Handler.Handle("tile add --profile default --at 0,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        var message = SingleMessage(fixture.Sender);
        Assert.Contains("overlaps placed tile at (1024, 0)", message, StringComparison.Ordinal);
        Assert.Contains("over (1024,0)-(2047,1023)", message, StringComparison.Ordinal);
        Assert.Single(fixture.Services.StagedTiledPlan!.TilesSnapshot());
    }

    [Fact]
    public void TileAdd_SameOrigin_ReplacesPlacedTile()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0, "default");

        fixture.Handler.Handle("tile add --profile threelands --at 0,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        WaitUntil(() => fixture.Services.StagedTiledPlan!.TilesSnapshot()
                .SingleOrDefault()?.ProfileName == "threelands",
            "tile replacement");

        var tile = Assert.Single(fixture.Services.StagedTiledPlan!.TilesSnapshot());
        Assert.Equal("threelands", tile.ProfileName);
    }

    [Fact]
    public void TileRemove_DropsTileAndReportsRemaining()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);

        fixture.Handler.Handle("tile remove --at 0,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Empty(fixture.Services.StagedTiledPlan!.TilesSnapshot());
        Assert.Contains("Removed tile (0, 0)", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TileRemove_MissingTile_ReportsNoTile()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("tile remove --at 0,0", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Contains("No staged tile at (0, 0)", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TileList_CompleteWorld_ReportsCoverage()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);
        AddTile(fixture, 2048, 0);
        fixture.Sender.Reset();

        fixture.Handler.Handle("tile list", SenderEntityId);

        var message = SingleMessage(fixture.Sender);
        Assert.Contains("Tiled plan: seed 7, world 4096x2048", message, StringComparison.Ordinal);
        Assert.Contains("(0, 0) default 2048x2048", message, StringComparison.Ordinal);
        Assert.Contains("(2048, 0) default 2048x2048", message, StringComparison.Ordinal);
        Assert.Contains("Coverage: 100.0% of world — complete.", message, StringComparison.Ordinal);
    }

    [Fact]
    public void TileList_PartialCoverage_ReportsUncoveredRects()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);
        fixture.Sender.Reset();

        fixture.Handler.Handle("tile list", SenderEntityId);

        Assert.Contains("Coverage: 50.0% of world — 1 uncovered rect(s).",
            SingleMessage(fixture.Sender), StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_TiledPlan_ListsTilePreviews()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);
        fixture.Sender.Reset();

        fixture.Handler.Handle("preview", SenderEntityId);

        var message = SingleMessage(fixture.Sender);
        Assert.Contains("Tiled plan previews (seed 7):", message, StringComparison.Ordinal);
        Assert.Contains("(0, 0) default:", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Commit_UncoveredWorld_Refused()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);
        fixture.Sender.Reset();

        fixture.Handler.Handle("commit", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        var message = SingleMessage(fixture.Sender);
        Assert.Contains("Commit refused", message, StringComparison.Ordinal);
        Assert.Contains("cover 50.0% of world 4096x2048", message, StringComparison.Ordinal);
        Assert.Contains("(2048,0)-(4095,2047)", message, StringComparison.Ordinal);
        Assert.Empty(fixture.Writer.Requests);
    }

    [Fact]
    public void Commit_NoTiles_Refused()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("commit", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Contains("staged tiled plan has no tiles", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Commit_WrongSeed_ReportsMismatch()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);

        fixture.Handler.Handle("commit 8", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);

        Assert.Contains("No staged plan with seed 8", SingleMessage(fixture.Sender),
            StringComparison.Ordinal);
    }

    [Fact]
    public async System.Threading.Tasks.Task Commit_CompleteWorld_WritesTilesAndOneRegistryEntry()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);
        AddTile(fixture, 2048, 0);
        fixture.Sender.Reset();

        fixture.Handler.Handle("commit 7", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        await WaitUntilAsync(() => fixture.Registry.Worlds.Count == 1
                                   && fixture.Services.JobStatus == WorldGenerationJobStatus.Idle,
            "tiled commit completion");

        Assert.Equal(2, fixture.Writer.Requests.Count);
        var world = Assert.Single(fixture.Registry.Worlds);
        Assert.Equal((ulong)7, world.Seed);
        Assert.Equal("default", world.Profile);
        Assert.Equal(0, world.OriginX);
        Assert.Equal(0, world.OriginY);
        Assert.Equal(4096, world.Width);
        Assert.Equal(2048, world.Height);
        Assert.NotNull(world.Tiles);
        Assert.Equal(2, world.Tiles!.Count);
        Assert.Equal((0, 0), (world.Tiles[0].OriginX, world.Tiles[0].OriginY));
        Assert.Equal((2048, 0), (world.Tiles[1].OriginX, world.Tiles[1].OriginY));
        Assert.Null(fixture.Services.StagedTiledPlan);
        var reply = LastMessage(fixture.Sender);
        Assert.Contains("World generation committed: seed 7", reply, StringComparison.Ordinal);
        Assert.Contains("2 tile(s)", reply, StringComparison.Ordinal);
        Assert.Contains("24 segments written", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async System.Threading.Tasks.Task Commit_MixedProfiles_RecordsMixedProfileAndTiles()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0, "threelands");
        AddTile(fixture, 2048, 0, "default");
        fixture.Sender.Reset();

        fixture.Handler.Handle("commit", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        await WaitUntilAsync(() => fixture.Registry.Worlds.Count == 1
                                   && fixture.Services.JobStatus == WorldGenerationJobStatus.Idle,
            "tiled commit completion");

        var world = Assert.Single(fixture.Registry.Worlds);
        Assert.Equal(WorldGenRegistryEntry.MixedTiledProfile, world.Profile);
        Assert.Equal("threelands", world.Tiles![0].Profile);
        Assert.Equal("default", world.Tiles![1].Profile);
    }

    [Fact]
    public async System.Threading.Tasks.Task Replace_TiledPlan_ReplacesRegisteredWorld()
    {
        var fixture = CreateFixture();
        StageTiled(fixture, 7, 4096, 2048);
        AddTile(fixture, 0, 0);
        AddTile(fixture, 2048, 0);
        fixture.Registry.Seed(new WorldGenRegistryEntry
        {
            Seed = 99,
            Profile = "default",
            OriginX = 0,
            OriginY = 0,
            Width = 4096,
            Height = 2048,
            MinSegmentZ = -2,
            MaxSegmentZ = 0,
            CommittedAtUtc = DateTime.UtcNow
        });
        fixture.Sender.Reset();

        fixture.Handler.Handle("replace 7 99", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        await WaitUntilAsync(() => fixture.Registry.Worlds.Count == 2
                                   && fixture.Services.JobStatus == WorldGenerationJobStatus.Idle,
            "tiled replace completion");

        Assert.Equal((ulong)99, fixture.Writer.Requests[0].ReplaceWorld?.Seed);
        Assert.Null(fixture.Writer.Requests[1].ReplaceWorld);
    }

    [Fact]
    public void UncoveredRectangles_ComplexGap_ReturnsRectangles()
    {
        var tiled = new WorldGenTiledPlan
        {
            Seed = 1,
            WorldOriginX = 0,
            WorldOriginY = 0,
            WorldWidth = 512,
            WorldHeight = 256,
            EdgeMarginOnSeams = false
        };
        // Cover the left half only, at 128x128 tiles: two tiles stacked at x=0.
        tiled.Upsert(Tile(0, 0, 128, 128));
        tiled.Upsert(Tile(0, 128, 128, 128));

        var rects = tiled.UncoveredRectangles();

        var rect = Assert.Single(rects);
        Assert.Equal((128, 0, 384, 256), rect);
    }

    /// <summary>
    ///     Creates a tiled-plan fixture with real runners and stub pipeline/writer.
    /// </summary>
    /// <returns>Fixture.</returns>
    private static TiledFixture CreateFixture()
    {
        var sender = new FakeEventSender();
        var jobSender = new FakeEventSender();
        var scratch = new WorldGenScratch(Options.Create(new WorldGenOptions()));
        var stateManager = new WorldGenStateManager(NullLogger<WorldGenStateManager>.Instance);
        var services = new WorldGenerationServices(stateManager);
        var loader = new ProfileLoader(Path.Combine(AppContext.BaseDirectory, "Data", "Worldgen"));
        var planRunner = new WorldGenPlanJobRunner(stateManager, services,
            new StubWorldGenPipeline(), loader, new ProfileValidator(),
            new WorldGenTemplateResolver(TestTemplateIndexers.CreateDefault()), scratch,
            new ServerChatInternalController(sender), NullLogger<WorldGenPlanJobRunner>.Instance);
        var registry = new FakeWorldGenRegistryStore();
        var writer = new FakeWorldGenCommitWriter();
        var commitRunner = new WorldGenCommitRunner(stateManager, services, scratch, registry,
            writer, new FakeSegmentSubscriptionProbe(), new WorldManagementController(), sender,
            new ServerChatInternalController(sender), Options.Create(new WorldGenOptions()),
            NullLogger<WorldGenCommitRunner>.Instance);
        var system = WorldGenFixture.BuildSystem(stateManager, planRunner, commitRunner, scratch);
        var handler = new WorldGenChatCommandHandler(new WorldGenerationController(), services,
            new ServerChatInternalController(sender), jobSender);
        return new TiledFixture(handler, sender, jobSender, system, services, registry, writer);
    }

    /// <summary>
    ///     Stages a tiled plan shell through the command handler.
    /// </summary>
    /// <param name="fixture">Fixture.</param>
    /// <param name="seed">Seed.</param>
    /// <param name="width">World width.</param>
    /// <param name="height">World height.</param>
    /// <param name="originX">World origin X.</param>
    /// <param name="originY">World origin Y.</param>
    private static void StageTiled(TiledFixture fixture, ulong seed, int width, int height,
        int originX = 0, int originY = 0)
    {
        var at = originX != 0 || originY != 0 ? $" --at {originX},{originY}" : "";
        fixture.Handler.Handle($"plan {seed} --world-size {width},{height}{at}", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        fixture.Sender.Reset();
    }

    /// <summary>
    ///     Adds a tile through the command handler and waits for it to be planned.
    /// </summary>
    /// <param name="fixture">Fixture.</param>
    /// <param name="x">Tile origin X relative to the world origin.</param>
    /// <param name="y">Tile origin Y relative to the world origin.</param>
    /// <param name="profileName">Tile profile.</param>
    private static void AddTile(TiledFixture fixture, int x, int y, string profileName = "default")
    {
        var before = fixture.Services.StagedTiledPlan!.TilesSnapshot()
            .SingleOrDefault(t => t.OriginX == x && t.OriginY == y);
        fixture.Handler.Handle($"tile add --profile {profileName} --at {x},{y}", SenderEntityId);
        WorldGenFixture.Pump(fixture.System, fixture.JobSender);
        WaitUntil(() => fixture.Services.StagedTiledPlan!.TilesSnapshot().Any(
                t => t.OriginX == x && t.OriginY == y
                     && (before is null || !ReferenceEquals(t, before))),
            $"tile ({x},{y}) planning");
        fixture.Sender.Reset();
    }

    /// <summary>
    ///     Builds a minimal staged tile directly (for overlap tests that need custom sizes).
    /// </summary>
    /// <param name="fixture">Fixture.</param>
    /// <param name="seed">Seed.</param>
    /// <param name="profileName">Profile name.</param>
    /// <param name="originX">World origin X.</param>
    /// <param name="originY">World origin Y.</param>
    /// <param name="width">Tile width.</param>
    /// <param name="height">Tile height.</param>
    /// <returns>Staged tile.</returns>
    private static WorldGenStagedTile BuildPlan(TiledFixture fixture, ulong seed,
        string profileName, int originX, int originY, int width, int height)
    {
        var staging = Path.Combine(Path.GetTempPath(), $"worldgen-tiled-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        return new WorldGenStagedTile
        {
            OriginX = originX,
            OriginY = originY,
            Width = width,
            Height = height,
            ProfileName = profileName,
            Plan = new WorldGenPlan
            {
                Seed = seed,
                ProfileName = profileName,
                Profile = TestProfiles.CreateSmall128(),
                OriginX = originX,
                OriginY = originY,
                ResolvedTemplates = TestResolvedTemplates.ForProfile(TestProfiles.CreateSmall128()),
                StagingDirectory = staging,
                Terrain = new Sovereign.WorldGen.Terrain.TerrainMap
                {
                    Width = 1,
                    Height = 1,
                    Heights = new int[1, 1],
                    IsOcean = new bool[1, 1],
                    IsCliff = new bool[1, 1],
                    IsBeach = new bool[1, 1],
                    IsRiver = new bool[1, 1],
                    RiverWidth = new int[1, 1],
                    IsBank = new bool[1, 1],
                    IsLake = new bool[1, 1],
                    LakeSurfaceZ = new int[1, 1]
                },
                Statistics = new Sovereign.WorldGen.Output.PlanStatistics
                {
                    Width = 1,
                    Height = 1,
                    LandCells = 1,
                    WaterCells = 0,
                    RiverCount = 0,
                    LakeCount = 0,
                    LongestStraightRiverRun = 0,
                    TerrainMs = 0,
                    HydrologyMs = 0,
                    BiomesMs = 0,
                    PreviewMs = 0,
                    TotalMs = 0
                },
                PreviewPath = Path.Combine(staging, "preview.png")
            }
        };
    }

    /// <summary>
    ///     Creates a minimal staged tile for geometry tests.
    /// </summary>
    /// <param name="x">Origin X.</param>
    /// <param name="y">Origin Y.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <returns>Staged tile.</returns>
    private static WorldGenStagedTile Tile(int x, int y, int width, int height)
    {
        var staging = Path.Combine(Path.GetTempPath(), $"worldgen-tiled-geo-{Guid.NewGuid():N}");
        return new WorldGenStagedTile
        {
            OriginX = x,
            OriginY = y,
            Width = width,
            Height = height,
            ProfileName = "default",
            Plan = new WorldGenPlan
            {
                Seed = 1,
                ProfileName = "default",
                Profile = TestProfiles.CreateSmall128(),
                OriginX = x,
                OriginY = y,
                ResolvedTemplates = TestResolvedTemplates.ForProfile(TestProfiles.CreateSmall128()),
                StagingDirectory = staging,
                Terrain = new Sovereign.WorldGen.Terrain.TerrainMap
                {
                    Width = 1,
                    Height = 1,
                    Heights = new int[1, 1],
                    IsOcean = new bool[1, 1],
                    IsCliff = new bool[1, 1],
                    IsBeach = new bool[1, 1],
                    IsRiver = new bool[1, 1],
                    RiverWidth = new int[1, 1],
                    IsBank = new bool[1, 1],
                    IsLake = new bool[1, 1],
                    LakeSurfaceZ = new int[1, 1]
                },
                Statistics = new Sovereign.WorldGen.Output.PlanStatistics
                {
                    Width = 1,
                    Height = 1,
                    LandCells = 1,
                    WaterCells = 0,
                    RiverCount = 0,
                    LakeCount = 0,
                    LongestStraightRiverRun = 0,
                    TerrainMs = 0,
                    HydrologyMs = 0,
                    BiomesMs = 0,
                    PreviewMs = 0,
                    TotalMs = 0
                },
                PreviewPath = Path.Combine(staging, "preview.png")
            }
        };
    }

    /// <summary>
    ///     Waits until the condition holds or a timeout elapses.
    /// </summary>
    /// <param name="condition">Condition.</param>
    /// <param name="what">Description for the timeout message.</param>
    private static void WaitUntil(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            Thread.Sleep(10);
        }

        Assert.Fail($"Timed out waiting for {what}.");
    }

    /// <summary>
    ///     Waits asynchronously until the condition holds or a timeout elapses.
    /// </summary>
    /// <param name="condition">Condition.</param>
    /// <param name="what">Description for the timeout message.</param>
    /// <returns>Task that completes when the condition holds.</returns>
    private static async System.Threading.Tasks.Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            await System.Threading.Tasks.Task.Delay(10);
        }

        Assert.Fail($"Timed out waiting for {what}.");
    }

    /// <summary>
    ///     Extracts system chat messages sent through the sender.
    /// </summary>
    /// <param name="sender">Recording sender.</param>
    /// <returns>Messages.</returns>
    private static List<string> SentMessages(FakeEventSender sender)
    {
        var messages = new List<string>();
        foreach (var ev in sender.SentEvents)
        {
            if (ev.EventDetails is SystemChatEventDetails details)
            {
                messages.Add(details.Message);
            }
        }

        return messages;
    }

    /// <summary>
    ///     Gets the single system chat message sent through the sender.
    /// </summary>
    /// <param name="sender">Recording sender.</param>
    /// <returns>Message text.</returns>
    private static string SingleMessage(FakeEventSender sender)
    {
        var ev = Assert.Single(sender.SentEvents);
        var details = Assert.IsType<SystemChatEventDetails>(ev.EventDetails);
        Assert.Equal(SenderEntityId, details.TargetEntityId);
        return details.Message;
    }

    /// <summary>
    ///     Gets the last system chat message sent through the sender.
    /// </summary>
    /// <param name="sender">Recording sender.</param>
    /// <returns>Message text.</returns>
    private static string LastMessage(FakeEventSender sender)
    {
        var messages = SentMessages(sender);
        Assert.NotEmpty(messages);
        return messages[^1];
    }

    /// <summary>
    ///     Tiled plan test fixture.
    /// </summary>
    /// <param name="Handler">Command handler.</param>
    /// <param name="Sender">Chat recording sender.</param>
    /// <param name="JobSender">Controller event recording sender.</param>
    /// <param name="System">World generation system.</param>
    /// <param name="Services">World generation services.</param>
    /// <param name="Registry">Registry store fake.</param>
    /// <param name="Writer">Commit writer fake.</param>
    private sealed record TiledFixture(WorldGenChatCommandHandler Handler, FakeEventSender Sender,
        FakeEventSender JobSender, WorldGenerationSystem System, WorldGenerationServices Services,
        FakeWorldGenRegistryStore Registry, FakeWorldGenCommitWriter Writer);
}
