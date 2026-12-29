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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Sovereign.EngineCore.Components.Types;
using Sovereign.ServerCore.Systems.ServerChat;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Output;

namespace Sovereign.ServerCore.Systems.WorldGeneration;

/// <summary>
///     Runs world generation plan jobs against the single job slot. Profile loading and
///     validation happen synchronously on the caller; the pipeline runs on a background task.
///     A failed job always returns the slot to Idle.
/// </summary>
public sealed class WorldGenPlanJobRunner
{
    /// <summary>
    ///     Name of the profile used when none is specified.
    /// </summary>
    private const string DefaultProfileName = "default";

    private readonly WorldGenStateManager stateManager;
    private readonly WorldGenerationServices services;
    private readonly IWorldGenPipeline pipeline;
    private readonly ProfileLoader profileLoader;
    private readonly ProfileValidator profileValidator;
    private readonly WorldGenTemplateResolver templateResolver;
    private readonly WorldGenScratch scratch;
    private readonly ServerChatInternalController chat;
    private readonly ILogger<WorldGenPlanJobRunner> logger;

    /// <summary>
    ///     Guards the synchronous phase of job startup so that two plans cannot race for the
    ///     job slot.
    /// </summary>
    private readonly object jobLock = new();

    public WorldGenPlanJobRunner(WorldGenStateManager stateManager, WorldGenerationServices services,
        IWorldGenPipeline pipeline, ProfileLoader profileLoader, ProfileValidator profileValidator,
        WorldGenTemplateResolver templateResolver, WorldGenScratch scratch,
        ServerChatInternalController chat, ILogger<WorldGenPlanJobRunner> logger)
    {
        this.stateManager = stateManager;
        this.services = services;
        this.pipeline = pipeline;
        this.profileLoader = profileLoader;
        this.profileValidator = profileValidator;
        this.templateResolver = templateResolver;
        this.scratch = scratch;
        this.chat = chat;
        this.logger = logger;
    }

    /// <summary>
    ///     Begins a world generation plan job. The job slot must be Idle; profile issues are
    ///     reported synchronously, and the pipeline runs on a background task.
    /// </summary>
    /// <param name="seed">World generation seed.</param>
    /// <param name="profileName">Profile name, or null for the default profile.</param>
    /// <param name="origin">Origin of the generated world region, or null for the default origin.</param>
    /// <param name="senderEntityId">Entity to reply to.</param>
    public void BeginPlan(ulong seed, string? profileName, GridPosition? origin, ulong senderEntityId)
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

            var name = profileName ?? DefaultProfileName;
            var message = $"Loading profile \"{name}\"";
            stateManager.BeginJob(WorldGenerationJobStatus.Planning, message);

            WorldGenProfile profile;
            try
            {
                profile = profileLoader.Load(name);
            }
            catch (ProfileLoadException e)
            {
                stateManager.EndJob("Profile load failed");
                chat.SendSystemMessage($"Worldgen plan failed: {e.Message}", senderEntityId);
                return;
            }

            if (!ValidateProfile(profile, senderEntityId)) return;

            // Template resolution happens synchronously on the caller against the live
            // template entity set, before any background work starts.
            WorldGenResolvedTemplates resolvedTemplates;
            try
            {
                resolvedTemplates = templateResolver.Resolve(profile, name);
            }
            catch (WorldGenTemplateResolutionException e)
            {
                stateManager.EndJob("Template resolution failed");
                chat.SendSystemMessage($"Worldgen plan failed: {e.Message}", senderEntityId);
                return;
            }

            var originX = origin?.X ?? 0;
            var originY = origin?.Y ?? 0;
            var previewPath = scratch.ResolvePreviewPath(seed);
            var stagingDirectory = scratch.CreateSessionDirectory(seed);

            stateManager.SetJobStatus(WorldGenerationJobStatus.Planning, "Starting generation");
            chat.SendSystemMessage(
                $"World generation started: seed {seed}, profile \"{name}\", origin ({originX}, {originY}).",
                senderEntityId);

            var token = stateManager.JobCancellationToken;
            Task.Run(() => RunJob(seed, name, profile, originX, originY, previewPath,
                stagingDirectory, resolvedTemplates, senderEntityId, token));
        }
    }

    /// <summary>
    ///     Validates a profile, reporting each issue to the sender. Errors abort the job.
    /// </summary>
    /// <param name="profile">Profile to validate.</param>
    /// <param name="senderEntityId">Entity to reply to.</param>
    /// <returns>true if generation may proceed, false if the profile has errors.</returns>
    private bool ValidateProfile(WorldGenProfile profile, ulong senderEntityId)
    {
        var hasErrors = false;
        foreach (var issue in profileValidator.Validate(profile))
        {
            chat.SendSystemMessage($"Profile {issue.Severity.ToString().ToLowerInvariant()}: {issue.Message}",
                senderEntityId);
            hasErrors |= issue.Severity == ProfileValidationSeverity.Error;
        }

        if (!hasErrors) return true;

        stateManager.EndJob("Profile validation failed");
        chat.SendSystemMessage("Worldgen plan aborted: the profile has errors.", senderEntityId);
        return false;
    }

    /// <summary>
    ///     Runs the plan pipeline on a background task. Any failure is logged, returns the job
    ///     slot to Idle, and replies with a short error line; the slot is never left stuck.
    /// </summary>
    /// <param name="seed">World generation seed.</param>
    /// <param name="profileName">Profile name.</param>
    /// <param name="profile">Validated profile.</param>
    /// <param name="originX">World X coordinate of the footprint origin.</param>
    /// <param name="originY">World Y coordinate of the footprint origin.</param>
    /// <param name="previewPath">Path for the preview image.</param>
    /// <param name="stagingDirectory">Staging directory of the staged plan.</param>
    /// <param name="resolvedTemplates">Profile template names resolved against the live
    ///     template entity set.</param>
    /// <param name="senderEntityId">Entity to reply to.</param>
    /// <param name="token">Cancellation token of the job slot.</param>
    private void RunJob(ulong seed, string profileName, WorldGenProfile profile, int originX, int originY,
        string previewPath, string stagingDirectory,
        WorldGenResolvedTemplates resolvedTemplates, ulong senderEntityId,
        CancellationToken token)
    {
        try
        {
            var plan = pipeline.Plan(profile, profileName, seed, originX, originY, previewPath,
                stagingDirectory, resolvedTemplates,
                phase =>
                {
                    // Progress callbacks never overwrite a Cancelling slot so that an
                    // in-flight abort request stays visible in /worldgen status.
                    if (stateManager.JobStatus != WorldGenerationJobStatus.Cancelling)
                    {
                        stateManager.SetJobStatus(WorldGenerationJobStatus.Planning, phase);
                    }
                }, token);
            WritePlanManifest(plan);

            // Send the completion reply before recording the plan: waiters use the recorded
            // plan as the signal that the job finished, so all completion chat must already
            // be visible (and thread-safely recorded) when LastCompletedPlan becomes set.
            var reply = plan.Statistics.Format() + "\nPreview: " + plan.PreviewPath;
            foreach (var cavePreviewPath in plan.CavePreviewPaths)
            {
                reply += "\nPreview: " + cavePreviewPath;
            }

            chat.SendSystemMessage(reply, senderEntityId);
            stateManager.EndJob("Plan complete");
            services.RecordCompletedPlan(plan);
        }
        catch (OperationCanceledException)
        {
            var phase = stateManager.LastStatusMessage ?? "planning";
            scratch.DeleteSessionDirectory(stagingDirectory);
            logger.LogInformation("World generation plan aborted at {Phase} (seed {Seed}).",
                phase, seed);
            stateManager.EndJob($"Plan aborted at {phase}");
            chat.SendSystemMessage($"World generation plan aborted at {phase}.", senderEntityId);
        }
        catch (Exception e)
        {
            scratch.DeleteSessionDirectory(stagingDirectory);
            logger.LogError(e, "World generation plan failed (seed {Seed}).", seed);
            stateManager.EndJob($"Plan failed: {e.Message}");
            chat.SendSystemMessage($"World generation failed: {e.Message}", senderEntityId);
        }
    }

    /// <summary>
    ///     Writes the staged plan manifest (seed, profile, origin, dimensions, resolved
    ///     template IDs, and statistics) to the staging directory.
    /// </summary>
    /// <param name="plan">Completed plan to describe.</param>
    private static void WritePlanManifest(WorldGenPlan plan)
    {
        var manifest = new StagedPlanManifest
        {
            Seed = plan.Seed,
            ProfileName = plan.ProfileName,
            OriginX = plan.OriginX,
            OriginY = plan.OriginY,
            Width = plan.Profile.Width,
            Height = plan.Profile.Height,
            MinSegmentZ = SegmentAssembler.SegmentZRange(plan.Profile).MinSegmentZ,
            MaxSegmentZ = SegmentAssembler.SegmentZRange(plan.Profile).MaxSegmentZ,
            ResolvedTemplates = plan.ResolvedTemplates.IdsByName,
            Statistics = plan.Statistics.Format(),
            PreviewPath = plan.PreviewPath,
            CavePreviewPaths = plan.CavePreviewPaths,
            CaveEntrances = plan.Caves is null
                ? new List<StagedCaveEntrance>()
                : plan.Caves.Entrances.Select(e => new StagedCaveEntrance
                {
                    EntranceX = e.EntranceX,
                    EntranceY = e.EntranceY,
                    SurfaceZ = e.SurfaceZ,
                    HeadingX = e.HeadingX,
                    HeadingY = e.HeadingY,
                    ReachesCavern = e.ReachesCavern,
                    EndFloorZ = e.EndFloorZ,
                    Cells = e.Cells.Select(c => new StagedCaveEntranceCell
                    {
                        X = c.X,
                        Y = c.Y,
                        FloorZ = c.FloorZ,
                        Height = c.Height
                    }).ToList()
                }).ToList()
        };

        var path = Path.Combine(plan.StagingDirectory, "plan.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true
            }));
    }

    /// <summary>
    ///     Contents of a staged plan's plan.json manifest.
    /// </summary>
    private sealed class StagedPlanManifest
    {
        /// <summary>
        ///     Root seed of the staged plan.
        /// </summary>
        public ulong Seed { get; init; }

        /// <summary>
        ///     Name of the profile used to generate the plan.
        /// </summary>
        public string ProfileName { get; init; } = "";

        /// <summary>
        ///     World X coordinate of the footprint origin.
        /// </summary>
        public int OriginX { get; init; }

        /// <summary>
        ///     World Y coordinate of the footprint origin.
        /// </summary>
        public int OriginY { get; init; }

        /// <summary>
        ///     Width of the footprint in blocks.
        /// </summary>
        public int Width { get; init; }

        /// <summary>
        ///     Height of the footprint in blocks.
        /// </summary>
        public int Height { get; init; }

        /// <summary>
        ///     Lowest world segment Z index occupied by the plan.
        /// </summary>
        public int MinSegmentZ { get; init; }

        /// <summary>
        ///     Highest world segment Z index occupied by the plan.
        /// </summary>
        public int MaxSegmentZ { get; init; }

        /// <summary>
        ///     Resolved template entity IDs by template name.
        /// </summary>
        public IReadOnlyDictionary<string, ulong> ResolvedTemplates { get; init; }
            = new Dictionary<string, ulong>();

        /// <summary>
        ///     Formatted plan statistics.
        /// </summary>
        public string Statistics { get; init; } = "";

        /// <summary>
        ///     Absolute path of the rendered preview image.
        /// </summary>
        public string PreviewPath { get; init; } = "";

        /// <summary>
        ///     Absolute paths of the rendered cave preview images.
        /// </summary>
        public IReadOnlyList<string> CavePreviewPaths { get; init; } = new List<string>();

        /// <summary>
        ///     Hillside cave entrance tubes of the plan's cave map, for the entrance-run
        ///     preview renderer.
        /// </summary>
        public IReadOnlyList<StagedCaveEntrance> CaveEntrances { get; init; } = new List<StagedCaveEntrance>();
    }

    /// <summary>
    ///     One staged cave entrance tube.
    /// </summary>
    private sealed class StagedCaveEntrance
    {
        /// <summary>X coordinate of the entrance cell on the hillside face.</summary>
        public int EntranceX { get; init; }

        /// <summary>Y coordinate of the entrance cell on the hillside face.</summary>
        public int EntranceY { get; init; }

        /// <summary>Surface height at the entrance cell.</summary>
        public int SurfaceZ { get; init; }

        /// <summary>X component of the face heading.</summary>
        public int HeadingX { get; init; }

        /// <summary>Y component of the face heading.</summary>
        public int HeadingY { get; init; }

        /// <summary>Whether the tube ends inside an open cavern cell.</summary>
        public bool ReachesCavern { get; init; }

        /// <summary>Floor Z of the last tube cell.</summary>
        public int EndFloorZ { get; init; }

        /// <summary>Carved cells of the tube in walk order.</summary>
        public IReadOnlyList<StagedCaveEntranceCell> Cells { get; init; } = new List<StagedCaveEntranceCell>();
    }

    /// <summary>
    ///     One staged cave entrance tube cell.
    /// </summary>
    private sealed class StagedCaveEntranceCell
    {
        /// <summary>X coordinate of the column.</summary>
        public int X { get; init; }

        /// <summary>Y coordinate of the column.</summary>
        public int Y { get; init; }

        /// <summary>Floor Z of the carved cell.</summary>
        public int FloorZ { get; init; }

        /// <summary>Blocks of air carved above the floor.</summary>
        public int Height { get; init; }
    }
}
