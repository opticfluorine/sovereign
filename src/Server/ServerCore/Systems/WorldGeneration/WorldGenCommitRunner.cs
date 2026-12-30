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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sovereign.EngineCore.Components.Types;
using Sovereign.EngineCore.Events;
using Sovereign.EngineCore.Systems.WorldManagement;
using Sovereign.ServerCore.Configuration;
using Sovereign.ServerCore.Systems.ServerChat;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Output;

namespace Sovereign.ServerCore.Systems.WorldGeneration;

/// <summary>
///     Runs world generation commit and replace jobs against the single job slot. Cheap
///     validation and the player interlock run synchronously on the caller; the batched
///     database writes run on a background task. A failed job always returns the slot to
///     Idle, and re-running an interrupted commit is safe by construction.
/// </summary>
public sealed class WorldGenCommitRunner
{
    private readonly WorldGenStateManager stateManager;
    private readonly WorldGenerationServices services;
    private readonly WorldGenScratch scratch;
    private readonly IWorldGenWorldRegistryStore registryStore;
    private readonly IWorldGenCommitWriter writer;
    private readonly ISegmentSubscriptionProbe subscriptionProbe;
    private readonly WorldManagementController worldController;
    private readonly IEventSender eventSender;
    private readonly ServerChatInternalController chat;
    private readonly WorldGenOptions options;
    private readonly ILogger<WorldGenCommitRunner> logger;

    private readonly object jobLock = new();

    public WorldGenCommitRunner(WorldGenStateManager stateManager, WorldGenerationServices services,
        WorldGenScratch scratch, IWorldGenWorldRegistryStore registryStore,
        IWorldGenCommitWriter writer, ISegmentSubscriptionProbe subscriptionProbe,
        WorldManagementController worldController, IEventSender eventSender,
        ServerChatInternalController chat, IOptions<WorldGenOptions> options,
        ILogger<WorldGenCommitRunner> logger)
    {
        this.stateManager = stateManager;
        this.services = services;
        this.scratch = scratch;
        this.registryStore = registryStore;
        this.writer = writer;
        this.subscriptionProbe = subscriptionProbe;
        this.worldController = worldController;
        this.eventSender = eventSender;
        this.chat = chat;
        this.options = options.Value;
        this.logger = logger;
    }

    /// <summary>
    ///     Begins committing the staged plan.
    /// </summary>
    /// <param name="seed">Expected seed of the staged plan, or null to skip the check.</param>
    /// <param name="force">Whether to proceed despite subscribed players.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    public void BeginCommit(ulong? seed, bool force, ulong senderEntityId)
    {
        var tiled = services.StagedTiledPlan;
        if (tiled is not null)
        {
            BeginTiledCommit(tiled, seed, force, senderEntityId);
            return;
        }

        var (plan, contained) = FindStagedPlan(seed, senderEntityId);
        if (plan is null) return;

        if (contained is not null)
        {
            Refuse(senderEntityId,
                $"Commit refused: the footprint fully contains registered world {contained.Seed} " +
                $"at ({contained.OriginX}, {contained.OriginY}). Use /worldgen replace {plan.Seed} " +
                $"{contained.Seed} instead.");
            return;
        }

        BeginWrite(plan, null, force, senderEntityId, "commit");
    }

    /// <summary>
    ///     Begins committing the staged plan, replacing a registered world.
    /// </summary>
    /// <param name="stagedSeed">Expected seed of the staged plan.</param>
    /// <param name="oldSeed">Seed of the registered world to replace.</param>
    /// <param name="force">Whether to proceed despite subscribed players.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    public void BeginReplace(ulong stagedSeed, ulong oldSeed, bool force, ulong senderEntityId)
    {
        var tiled = services.StagedTiledPlan;
        if (tiled is not null)
        {
            BeginTiledReplace(tiled, stagedSeed, oldSeed, force, senderEntityId);
            return;
        }

        var plan = services.LastCompletedPlan;
        if (plan is null || !Directory.Exists(plan.StagingDirectory))
        {
            Refuse(senderEntityId, "No staged world generation plan to commit; use /worldgen plan first.");
            return;
        }

        if (plan.Seed != stagedSeed)
        {
            Refuse(senderEntityId,
                $"No staged plan with seed {stagedSeed}; the staged plan has seed {plan.Seed}.");
            return;
        }

        var old = registryStore.LoadWorlds().FirstOrDefault(entry => entry.Seed == oldSeed);
        if (old is null)
        {
            Refuse(senderEntityId, $"No registered world with seed {oldSeed}.");
            return;
        }

        var relation = WorldGenWorldRegistry.Classify(old, plan.OriginX, plan.OriginY,
            plan.Profile.Width, plan.Profile.Height);
        if (relation != WorldGenFootprintRelation.Contains)
        {
            Refuse(senderEntityId,
                $"Replace refused: the staged footprint does not fully contain registered " +
                $"world {oldSeed} at ({old.OriginX}, {old.OriginY}).");
            return;
        }

        BeginWrite(plan, old, force, senderEntityId, "replace");
    }

    /// <summary>
    ///     Begins committing the staged tiled plan.
    /// </summary>
    /// <param name="tiled">Staged tiled plan.</param>
    /// <param name="seed">Expected seed of the staged plan, or null to skip the check.</param>
    /// <param name="force">Whether to proceed despite subscribed players.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    private void BeginTiledCommit(WorldGenTiledPlan tiled, ulong? seed, bool force,
        ulong senderEntityId)
    {
        if (stateManager.JobStatus != WorldGenerationJobStatus.Idle)
        {
            chat.SendSystemMessage(
                "A world generation job is already running; use /worldgen status for progress.",
                senderEntityId);
            return;
        }

        if (seed is not null && seed != tiled.Seed)
        {
            Refuse(senderEntityId,
                $"No staged plan with seed {seed}; the staged plan has seed {tiled.Seed}.");
            return;
        }

        var (error, contained) = ClassifyStagedFootprint(tiled.WorldOriginX, tiled.WorldOriginY,
            tiled.WorldWidth, tiled.WorldHeight);
        if (error is not null)
        {
            Refuse(senderEntityId, error);
            return;
        }

        if (contained is not null)
        {
            Refuse(senderEntityId,
                $"Commit refused: the footprint fully contains registered world {contained.Seed} " +
                $"at ({contained.OriginX}, {contained.OriginY}). Use /worldgen replace {tiled.Seed} " +
                $"{contained.Seed} instead.");
            return;
        }

        BeginTiledWrite(tiled, null, force, senderEntityId, "commit");
    }

    /// <summary>
    ///     Begins committing the staged tiled plan, replacing a registered world whose
    ///     footprint it fully contains.
    /// </summary>
    /// <param name="tiled">Staged tiled plan.</param>
    /// <param name="stagedSeed">Expected seed of the staged plan.</param>
    /// <param name="oldSeed">Seed of the registered world to replace.</param>
    /// <param name="force">Whether to proceed despite subscribed players.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    private void BeginTiledReplace(WorldGenTiledPlan tiled, ulong stagedSeed, ulong oldSeed,
        bool force, ulong senderEntityId)
    {
        if (stateManager.JobStatus != WorldGenerationJobStatus.Idle)
        {
            chat.SendSystemMessage(
                "A world generation job is already running; use /worldgen status for progress.",
                senderEntityId);
            return;
        }

        if (tiled.Seed != stagedSeed)
        {
            Refuse(senderEntityId,
                $"No staged plan with seed {stagedSeed}; the staged plan has seed {tiled.Seed}.");
            return;
        }

        var old = registryStore.LoadWorlds().FirstOrDefault(entry => entry.Seed == oldSeed);
        if (old is null)
        {
            Refuse(senderEntityId, $"No registered world with seed {oldSeed}.");
            return;
        }

        var relation = WorldGenWorldRegistry.Classify(old, tiled.WorldOriginX, tiled.WorldOriginY,
            tiled.WorldWidth, tiled.WorldHeight);
        if (relation != WorldGenFootprintRelation.Contains)
        {
            Refuse(senderEntityId,
                $"Replace refused: the staged footprint does not fully contain registered " +
                $"world {oldSeed} at ({old.OriginX}, {old.OriginY}).");
            return;
        }

        BeginTiledWrite(tiled, old, force, senderEntityId, "replace");
    }

    /// <summary>
    ///     Classifies the staged world footprint against the registry: a straddling world is
    ///     refused outright; a contained registered world is returned so the caller can
    ///     demand an explicit replace.
    /// </summary>
    /// <param name="originX">World X coordinate of the footprint origin.</param>
    /// <param name="originY">World Y coordinate of the footprint origin.</param>
    /// <param name="width">Footprint width in blocks.</param>
    /// <param name="height">Footprint height in blocks.</param>
    /// <returns>Refusal message (if straddling) and the contained world (if any).</returns>
    private (string? Error, WorldGenRegistryEntry? Contained) ClassifyStagedFootprint(int originX,
        int originY, int width, int height)
    {
        foreach (var world in registryStore.LoadWorlds())
        {
            var relation = WorldGenWorldRegistry.Classify(world, originX, originY, width, height);
            switch (relation)
            {
                case WorldGenFootprintRelation.Straddles:
                    return ($"Commit refused: the footprint straddles registered world " +
                        $"{world.Seed} at ({world.OriginX}, {world.OriginY}).", null);
                case WorldGenFootprintRelation.Contains:
                    return (null, world);
            }
        }

        return (null, null);
    }

    /// <summary>
    ///     Validates the staged tiled plan: exact partition coverage, intact staging
    ///     directories, and the player interlock; then starts the background write.
    /// </summary>
    /// <param name="tiled">Staged tiled plan.</param>
    /// <param name="replacedWorld">Registered world to replace, or null.</param>
    /// <param name="force">Whether to proceed despite subscribed players.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    /// <param name="verb">Command verb for progress replies.</param>
    private void BeginTiledWrite(WorldGenTiledPlan tiled, WorldGenRegistryEntry? replacedWorld,
        bool force, ulong senderEntityId, string verb)
    {
        lock (jobLock)
        {
            if (stateManager.JobStatus != WorldGenerationJobStatus.Idle)
            {
                chat.SendSystemMessage(
                    "A world generation job is already running; use /worldgen status for progress.",
                    senderEntityId);
                return;
            }

            var tiles = tiled.TilesSnapshot();
            if (tiles.Count == 0)
            {
                Refuse(senderEntityId,
                    "Commit refused: the staged tiled plan has no tiles; add tiles with " +
                    "/worldgen tile add before committing.");
                return;
            }

            if (tiled.HasOverlap())
            {
                Refuse(senderEntityId, "Commit refused: staged tiles overlap.");
                return;
            }

            var uncovered = tiled.UncoveredRectangles();
            if (uncovered.Count > 0)
            {
                var shown = uncovered.Take(8)
                    .Select(r => $"({r.X},{r.Y})-({r.X + r.Width - 1},{r.Y + r.Height - 1})");
                var more = uncovered.Count > 8
                    ? $" and {uncovered.Count - 8} more"
                    : "";
                Refuse(senderEntityId,
                    $"Commit refused: staged tiles cover {100.0 * tiled.CoverageFraction():F1}% " +
                    $"of world {tiled.WorldWidth}x{tiled.WorldHeight}; uncovered (relative to " +
                    $"world origin): {string.Join(", ", shown)}{more}.");
                return;
            }

            foreach (var tile in tiles)
            {
                if (Directory.Exists(tile.Plan.StagingDirectory)) continue;

                Refuse(senderEntityId,
                    $"Commit refused: staged tile ({tile.OriginX}, {tile.OriginY}) is missing " +
                    "its staging directory; re-add the tile.");
                return;
            }

            // Player interlock across every tile footprint.
            var (subscriberCount, exampleSegment) = CountTiledFootprintSubscribers(tiles);
            if (subscriberCount > 0 && !force)
            {
                Refuse(senderEntityId,
                    $"Commit refused: {subscriberCount} player(s) are subscribed to segments " +
                    $"inside the footprint (example: segment ({exampleSegment.X}, " +
                    $"{exampleSegment.Y}, {exampleSegment.Z})). Use --force to proceed.");
                return;
            }

            var replaceNote = replacedWorld is not null
                ? $" Replacing world {replacedWorld.Seed}."
                : "";
            var forceNote = subscriberCount > 0
                ? $" {subscriberCount} subscribed player(s) inside the footprint were overridden."
                : "";
            stateManager.BeginJob(WorldGenerationJobStatus.Committing, "commit starting");
            chat.SendSystemMessage(
                $"World generation {verb} started: seed {tiled.Seed}, world {tiled.WorldWidth}x" +
                $"{tiled.WorldHeight} at ({tiled.WorldOriginX}, {tiled.WorldOriginY}), " +
                $"{tiles.Count} tile(s).{replaceNote}{forceNote}", senderEntityId);

            var token = stateManager.JobCancellationToken;
            Task.Run(() => RunTiledCommit(tiled, tiles, replacedWorld, senderEntityId, token));
        }
    }

    /// <summary>
    ///     Runs the tiled commit on a background task: writes each tile's staging directory in
    ///     turn, appends one registry record for the whole world, unloads segments, and
    ///     reports the combined statistics.
    /// </summary>
    /// <param name="tiled">Staged tiled plan.</param>
    /// <param name="tiles">Snapshot of the tiles to write.</param>
    /// <param name="replacedWorld">Registered world to replace, or null.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    /// <param name="token">Cancellation token of the job slot.</param>
    private void RunTiledCommit(WorldGenTiledPlan tiled, IReadOnlyList<WorldGenStagedTile> tiles,
        WorldGenRegistryEntry? replacedWorld, ulong senderEntityId, CancellationToken token)
    {
        try
        {
            var progressChat = new ProgressChat(stateManager, chat, senderEntityId);
            var segments = 0;
            var decorations = 0;
            var deleted = 0;
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < tiles.Count; ++i)
            {
                var index = i;
                var stats = writer.Execute(new WorldGenCommitRequest
                {
                    StagingDirectory = tiles[i].Plan.StagingDirectory,
                    BatchSize = options.CommitBatchSize,
                    ReplaceWorld = index == 0 ? replacedWorld : null,
                    Progress = (done, total) =>
                        progressChat.OnTileProgress(index, tiles.Count, done, total),
                    Phase = progressChat.OnPhase,
                    CancellationToken = token
                });
                segments += stats.SegmentsWritten;
                decorations += stats.DecorationsCreated;
                deleted += stats.DecorationsDeleted;
            }

            clock.Stop();

            var profiles = tiles.Select(t => t.ProfileName).Distinct().ToList();
            registryStore.AppendWorld(new WorldGenRegistryEntry
            {
                Seed = tiled.Seed,
                Profile = profiles.Count == 1
                    ? profiles[0]
                    : WorldGenRegistryEntry.MixedTiledProfile,
                OriginX = tiled.WorldOriginX,
                OriginY = tiled.WorldOriginY,
                Width = tiled.WorldWidth,
                Height = tiled.WorldHeight,
                MinSegmentZ = tiles.Min(t => SegmentAssembler.SegmentZRange(t.Plan.Profile).MinSegmentZ),
                MaxSegmentZ = tiles.Max(t => SegmentAssembler.SegmentZRange(t.Plan.Profile).MaxSegmentZ),
                CommittedAtUtc = DateTime.UtcNow,
                EdgeMarginOnSeams = tiled.EdgeMarginOnSeams,
                Tiles = tiles.Select(t => new WorldGenRegistryTile
                {
                    Profile = t.ProfileName,
                    OriginX = t.OriginX,
                    OriginY = t.OriginY,
                    Width = t.Width,
                    Height = t.Height
                }).ToList()
            });

            var segmentsToUnload = new List<GridPosition>();
            foreach (var tile in tiles)
            {
                segmentsToUnload.AddRange(FootprintSegments(tile.Plan));
            }

            worldController.UnloadWorldSegments(eventSender, segmentsToUnload);
            foreach (var tile in tiles)
            {
                scratch.DeleteSessionDirectory(tile.Plan.StagingDirectory);
            }

            services.ClearStagedTiledPlan();
            stateManager.EndJob("Commit complete");
            chat.SendSystemMessage(
                $"World generation committed: seed {tiled.Seed}; {tiles.Count} tile(s), " +
                $"{segments} segments written, {decorations} decorations created" +
                (deleted > 0 ? $", {deleted} replaced decorations deleted" : "") +
                $" in {clock.ElapsedMilliseconds / 1000.0:F1} s.", senderEntityId);
        }
        catch (OperationCanceledException)
        {
            var phase = stateManager.LastStatusMessage ?? "commit";
            logger.LogInformation("World generation commit aborted at {Phase} (seed {Seed}).",
                phase, tiled.Seed);
            stateManager.EndJob($"Commit aborted at {phase}");
            chat.SendSystemMessage(
                $"World generation commit aborted at {phase}; the batched writes are " +
                "idempotent, so re-run /worldgen commit to finish.", senderEntityId);
        }
        catch (Exception e)
        {
            logger.LogError(e, "World generation commit failed (seed {Seed}).", tiled.Seed);
            stateManager.EndJob($"Commit failed: {e.Message}");
            chat.SendSystemMessage($"World generation commit failed: {e.Message}", senderEntityId);
        }
    }

    /// <summary>
    ///     Counts the distinct players subscribed to any segment inside any tile footprint.
    /// </summary>
    /// <param name="tiles">Tiles to scan.</param>
    /// <returns>Distinct subscriber count and an example subscribed segment.</returns>
    private (int Count, GridPosition Example) CountTiledFootprintSubscribers(
        IReadOnlyList<WorldGenStagedTile> tiles)
    {
        var players = new HashSet<ulong>();
        var example = GridPosition.Zero;
        foreach (var tile in tiles)
        {
            var (minSegmentZ, maxSegmentZ) = SegmentAssembler.SegmentZRange(tile.Plan.Profile);
            foreach (var segment in FootprintSegments(tile.Plan.OriginX, tile.Plan.OriginY,
                         tile.Width, tile.Height, minSegmentZ, maxSegmentZ))
            {
                foreach (var player in subscriptionProbe.GetSubscribersForWorldSegment(segment))
                {
                    if (players.Add(player) && players.Count == 1) example = segment;
                }
            }
        }

        return (players.Count, example);
    }

    /// <summary>
    ///     Validates the staged plan, the registry, and the player interlock, then starts
    ///     the background write.
    /// </summary>
    /// <param name="plan">Staged plan to write.</param>
    /// <param name="replacedWorld">Registered world to replace, or null.</param>
    /// <param name="force">Whether to proceed despite subscribed players.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    /// <param name="verb">Command verb for progress replies.</param>
    private void BeginWrite(WorldGenPlan plan, WorldGenRegistryEntry? replacedWorld, bool force,
        ulong senderEntityId, string verb)
    {
        lock (jobLock)
        {
            if (stateManager.JobStatus != WorldGenerationJobStatus.Idle)
            {
                chat.SendSystemMessage(
                    "A world generation job is already running; use /worldgen status for progress.",
                    senderEntityId);
                return;
            }

            var width = plan.Profile.Width;
            var height = plan.Profile.Height;
            var (minSegmentZ, maxSegmentZ) = SegmentAssembler.SegmentZRange(plan.Profile);

            // Player interlock: refuse while any player is subscribed to a segment inside
            // the affected footprint, unless --force was given.
            var (subscriberCount, exampleSegment) = CountFootprintSubscribers(
                plan.OriginX, plan.OriginY, width, height, minSegmentZ, maxSegmentZ);
            if (subscriberCount > 0 && !force)
            {
                Refuse(senderEntityId,
                    $"Commit refused: {subscriberCount} player(s) are subscribed to segments " +
                    $"inside the footprint (example: segment ({exampleSegment.X}, " +
                    $"{exampleSegment.Y}, {exampleSegment.Z})). Use --force to proceed.");
                return;
            }

            var replaceNote = replacedWorld is not null
                ? $" Replacing world {replacedWorld.Seed}."
                : "";
            var forceNote = subscriberCount > 0
                ? $" {subscriberCount} subscribed player(s) inside the footprint were overridden."
                : "";
            stateManager.BeginJob(WorldGenerationJobStatus.Committing, "commit starting");
            chat.SendSystemMessage(
                $"World generation {verb} started: seed {plan.Seed}, footprint {width}x{height} " +
                $"at ({plan.OriginX}, {plan.OriginY}).{replaceNote}{forceNote}", senderEntityId);

            var token = stateManager.JobCancellationToken;
            Task.Run(() => RunCommit(plan, replacedWorld, senderEntityId, token));
        }
    }

    /// <summary>
    ///     Runs the commit on a background task: batched writes, registry append,
    ///     segment invalidation, and the final reply.
    /// </summary>
    /// <param name="plan">Staged plan to write.</param>
    /// <param name="replacedWorld">Registered world to replace, or null.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    private void RunCommit(WorldGenPlan plan, WorldGenRegistryEntry? replacedWorld,
        ulong senderEntityId, CancellationToken token)
    {
        try
        {
            var progressChat = new ProgressChat(stateManager, chat, senderEntityId);
            var stats = writer.Execute(new WorldGenCommitRequest
            {
                StagingDirectory = plan.StagingDirectory,
                BatchSize = options.CommitBatchSize,
                ReplaceWorld = replacedWorld,
                Progress = progressChat.OnBatchProgress,
                Phase = progressChat.OnPhase,
                CancellationToken = token
            });

            registryStore.AppendWorld(new WorldGenRegistryEntry
            {
                Seed = plan.Seed,
                Profile = plan.ProfileName,
                OriginX = plan.OriginX,
                OriginY = plan.OriginY,
                Width = plan.Profile.Width,
                Height = plan.Profile.Height,
                MinSegmentZ = SegmentAssembler.SegmentZRange(plan.Profile).MinSegmentZ,
                MaxSegmentZ = SegmentAssembler.SegmentZRange(plan.Profile).MaxSegmentZ,
                CommittedAtUtc = DateTime.UtcNow,
                Tiles = new[]
                {
                    new WorldGenRegistryTile
                    {
                        Profile = plan.ProfileName,
                        OriginX = 0,
                        OriginY = 0,
                        Width = plan.Profile.Width,
                        Height = plan.Profile.Height
                    }
                }
            });

            worldController.UnloadWorldSegments(eventSender, FootprintSegments(plan).ToList());
            scratch.DeleteSessionDirectory(plan.StagingDirectory);

            stateManager.EndJob("Commit complete");
            chat.SendSystemMessage(
                $"World generation committed: seed {plan.Seed}; {stats.SegmentsWritten} " +
                $"segments written, {stats.DecorationsCreated} decorations created" +
                (stats.DecorationsDeleted > 0
                    ? $", {stats.DecorationsDeleted} replaced decorations deleted"
                    : "") +
                $" in {stats.WallMs / 1000.0:F1} s.", senderEntityId);
        }
        catch (OperationCanceledException)
        {
            var phase = stateManager.LastStatusMessage ?? "commit";
            logger.LogInformation("World generation commit aborted at {Phase} (seed {Seed}).",
                phase, plan.Seed);
            stateManager.EndJob($"Commit aborted at {phase}");
            chat.SendSystemMessage(
                $"World generation commit aborted at {phase}; the batched writes are " +
                "idempotent, so re-run /worldgen commit to finish.", senderEntityId);
        }
        catch (Exception e)
        {
            logger.LogError(e, "World generation commit failed (seed {Seed}).", plan.Seed);
            stateManager.EndJob($"Commit failed: {e.Message}");
            chat.SendSystemMessage($"World generation commit failed: {e.Message}", senderEntityId);
        }
    }

    /// <summary>
    ///     Finds the staged plan to commit, rejecting the request when no intact staged
    ///     plan exists or the seed does not match.
    /// </summary>
    /// <param name="seed">Expected seed, or null to skip the check.</param>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    /// <returns>The staged plan, or null if the request was refused, and the contained
    ///     registered world requiring a replace, or null.</returns>
    private (WorldGenPlan? Plan, WorldGenRegistryEntry? Contained) FindStagedPlan(
        ulong? seed, ulong senderEntityId)
    {
        lock (jobLock)
        {
            if (stateManager.JobStatus != WorldGenerationJobStatus.Idle)
            {
                chat.SendSystemMessage(
                    "A world generation job is already running; use /worldgen status for progress.",
                    senderEntityId);
                return (Plan: (WorldGenPlan?)null, Contained: (WorldGenRegistryEntry?)null);
            }

            var staged = services.LastCompletedPlan;
            if (staged is null || !Directory.Exists(staged.StagingDirectory))
            {
                Refuse(senderEntityId,
                    "No staged world generation plan to commit; use /worldgen plan first.");
                return (Plan: (WorldGenPlan?)null, Contained: (WorldGenRegistryEntry?)null);
            }

            if (seed is not null && seed != staged.Seed)
            {
                Refuse(senderEntityId,
                    $"No staged plan with seed {seed}; the staged plan has seed {staged.Seed}.");
                return (Plan: (WorldGenPlan?)null, Contained: (WorldGenRegistryEntry?)null);
            }

            // Registry check: a straddling footprint is refused outright; a contained
            // registered world must be replaced explicitly.
            var width = staged.Profile.Width;
            var height = staged.Profile.Height;
            foreach (var world in registryStore.LoadWorlds())
            {
                var relation = WorldGenWorldRegistry.Classify(world, staged.OriginX,
                    staged.OriginY, width, height);
                switch (relation)
                {
                    case WorldGenFootprintRelation.Straddles:
                        Refuse(senderEntityId,
                            $"Commit refused: the footprint straddles registered world " +
                            $"{world.Seed} at ({world.OriginX}, {world.OriginY}).");
                        return (Plan: (WorldGenPlan?)null, Contained: (WorldGenRegistryEntry?)null);
                    case WorldGenFootprintRelation.Contains:
                        return (staged, world);
                }
            }

            return (staged, null);
        }
    }

    /// <summary>
    ///     Sends a refusal reply and resets the job slot to Idle.
    /// </summary>
    /// <param name="senderEntityId">Entity ID of the committing player.</param>
    /// <param name="message">Refusal reason.</param>
    private void Refuse(ulong senderEntityId, string message)
    {
        stateManager.EndJob("Commit refused");
        chat.SendSystemMessage(message, senderEntityId);
    }

    /// <summary>
    ///     Counts the distinct players subscribed to any segment inside the footprint.
    /// </summary>
    /// <param name="originX">World X coordinate of the footprint origin.</param>
    /// <param name="originY">World Y coordinate of the footprint origin.</param>
    /// <param name="width">Footprint width in blocks.</param>
    /// <param name="height">Footprint height in blocks.</param>
    /// <param name="minSegmentZ">Lowest footprint segment Z index.</param>
    /// <param name="maxSegmentZ">Highest footprint segment Z index.</param>
    /// <returns>Distinct subscriber count and an example subscribed segment.</returns>
    private (int Count, GridPosition Example) CountFootprintSubscribers(int originX, int originY,
        int width, int height, int minSegmentZ, int maxSegmentZ)
    {
        var players = new HashSet<ulong>();
        var example = GridPosition.Zero;
        foreach (var segment in FootprintSegments(originX, originY, width, height,
                     minSegmentZ, maxSegmentZ))
        {
            foreach (var player in subscriptionProbe.GetSubscribersForWorldSegment(segment))
            {
                if (players.Add(player) && players.Count == 1) example = segment;
            }
        }

        return (players.Count, example);
    }

    /// <summary>
    ///     Enumerates every world segment of a plan footprint.
    /// </summary>
    /// <param name="plan">Plan whose footprint to enumerate.</param>
    /// <returns>Segment indices.</returns>
    private static IEnumerable<GridPosition> FootprintSegments(WorldGenPlan plan)
    {
        var (minSegmentZ, maxSegmentZ) = SegmentAssembler.SegmentZRange(plan.Profile);
        return FootprintSegments(plan.OriginX, plan.OriginY, plan.Profile.Width,
            plan.Profile.Height, minSegmentZ, maxSegmentZ);
    }

    /// <summary>
    ///     Enumerates every world segment of a footprint box.
    /// </summary>
    /// <param name="originX">World X coordinate of the footprint origin.</param>
    /// <param name="originY">World Y coordinate of the footprint origin.</param>
    /// <param name="width">Footprint width in blocks.</param>
    /// <param name="height">Footprint height in blocks.</param>
    /// <param name="minSegmentZ">Lowest footprint segment Z index.</param>
    /// <param name="maxSegmentZ">Highest footprint segment Z index.</param>
    /// <returns>Segment indices in scan order.</returns>
    private static IEnumerable<GridPosition> FootprintSegments(int originX, int originY,
        int width, int height, int minSegmentZ, int maxSegmentZ)
    {
        for (var sz = minSegmentZ; sz <= maxSegmentZ; ++sz)
            for (var sy = originY >> 5; sy <= (originY + height - 1) >> 5; ++sy)
                for (var sx = originX >> 5; sx <= (originX + width - 1) >> 5; ++sx)
                {
                    yield return new GridPosition { X = sx, Y = sy, Z = sz };
                }
    }

    /// <summary>
    ///     Reports commit progress to the job status and, at the 25/50/75% milestones, to
    ///     chat. Status messages carry the current write phase.
    /// </summary>
    private sealed class ProgressChat
    {
        private readonly WorldGenStateManager stateManager;
        private readonly ServerChatInternalController chat;
        private readonly ulong senderEntityId;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private string phase = "starting";
        private int lastMilestone;

        public ProgressChat(WorldGenStateManager stateManager, ServerChatInternalController chat,
            ulong senderEntityId)
        {
            this.stateManager = stateManager;
            this.chat = chat;
            this.senderEntityId = senderEntityId;
        }

        /// <summary>
        ///     Called when the writer begins a new write phase.
        /// </summary>
        /// <param name="phase">Short phase label.</param>
        public void OnPhase(string phase)
        {
            this.phase = phase;
            // Do not stomp a settling slot: after a cancel request (or settlement) the job
            // must not be reported back as actively committing.
            if (stateManager.JobStatus is WorldGenerationJobStatus.Idle
                or WorldGenerationJobStatus.Cancelling) return;
            stateManager.SetJobStatus(WorldGenerationJobStatus.Committing, $"commit {phase}");
        }

        /// <summary>
        ///     Called after each committed batch of one tile in a tiled commit. Progress is
        ///     reported across the whole world (tile index combined with in-tile progress).
        /// </summary>
        /// <param name="tileIndex">Zero-based index of the tile being written.</param>
        /// <param name="tileCount">Total number of tiles.</param>
        /// <param name="completedBatches">Completed batches within the tile.</param>
        /// <param name="totalBatches">Total batches within the tile.</param>
        public void OnTileProgress(int tileIndex, int tileCount, int completedBatches,
            int totalBatches)
        {
            if (totalBatches <= 0 || tileCount <= 0) return;

            var status = stateManager.JobStatus;
            if (status is WorldGenerationJobStatus.Idle
                or WorldGenerationJobStatus.Cancelling) return;

            var tilePercent = completedBatches * 100 / totalBatches;
            var overall = (tileIndex * 100 + tilePercent) / tileCount;
            stateManager.SetJobStatus(WorldGenerationJobStatus.Committing,
                $"commit {overall}% ({phase})");
            var milestone = overall / 25;
            if (milestone > lastMilestone && overall < 100)
            {
                lastMilestone = milestone;
                chat.SendSystemMessage(
                    $"World generation commit {overall}% complete ({phase}) " +
                    $"({clock.ElapsedMilliseconds / 1000.0:F1} s).", senderEntityId);
            }
        }

        /// <summary>
        ///     Called after each committed batch.
        /// </summary>
        /// <param name="completedBatches">Completed batch count.</param>
        /// <param name="totalBatches">Total batch count.</param>
        public void OnBatchProgress(int completedBatches, int totalBatches)
        {
            if (totalBatches <= 0) return;

            // Same rule as OnPhase: never resurrect a settling slot.
            var status = stateManager.JobStatus;
            if (status is WorldGenerationJobStatus.Idle
                or WorldGenerationJobStatus.Cancelling) return;

            var percent = completedBatches * 100 / totalBatches;
            stateManager.SetJobStatus(WorldGenerationJobStatus.Committing,
                $"commit {percent}% ({phase})");
            var milestone = percent / 25;
            if (milestone > lastMilestone && percent < 100)
            {
                lastMilestone = milestone;
                chat.SendSystemMessage(
                    $"World generation commit {percent}% complete ({phase}) " +
                    $"({clock.ElapsedMilliseconds / 1000.0:F1} s).", senderEntityId);
            }
        }
    }
}
