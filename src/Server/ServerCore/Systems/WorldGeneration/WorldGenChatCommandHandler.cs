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
using System.Globalization;
using System.Linq;
using Sovereign.EngineCore.Components.Types;
using Sovereign.EngineCore.Events;
using Sovereign.ServerCore.Systems.ServerChat;

namespace Sovereign.ServerCore.Systems.WorldGeneration;

/// <summary>
///     Handles the /worldgen chat command on behalf of the admin chat processor.
/// </summary>
public sealed class WorldGenChatCommandHandler
{
    /// <summary>
    ///     Subcommand to request a new world generation plan.
    /// </summary>
    private const string PlanSubcommand = "plan";

    /// <summary>
    ///     Subcommand to report the current job status.
    /// </summary>
    private const string StatusSubcommand = "status";

    /// <summary>
    ///     Subcommand to manage tiles of the staged tiled plan.
    /// </summary>
    private const string TileSubcommand = "tile";

    /// <summary>
    ///     Tile action adding a tile to the staged tiled plan.
    /// </summary>
    private const string TileAddAction = "add";

    /// <summary>
    ///     Tile action listing the tiles of the staged tiled plan.
    /// </summary>
    private const string TileListAction = "list";

    /// <summary>
    ///     Tile action removing a tile from the staged tiled plan.
    /// </summary>
    private const string TileRemoveAction = "remove";

    /// <summary>
    ///     Subcommand to preview the pending plan.
    /// </summary>
    private const string PreviewSubcommand = "preview";

    /// <summary>
    ///     Subcommand to commit the pending plan.
    /// </summary>
    private const string CommitSubcommand = "commit";

    /// <summary>
    ///     Subcommand to replace the current world with a new plan.
    /// </summary>
    private const string ReplaceSubcommand = "replace";

    /// <summary>
    ///     Subcommand to abort the current job.
    /// </summary>
    private const string AbortSubcommand = "abort";

    /// <summary>
    ///     Option specifying the world generation profile name.
    /// </summary>
    private const string ProfileOption = "--profile";

    /// <summary>
    ///     Option specifying the world region origin.
    /// </summary>
    private const string AtOption = "--at";

    /// <summary>
    ///     Option specifying the tiled world extent, or the tiled plan form of plan.
    /// </summary>
    private const string WorldSizeOption = "--world-size";

    /// <summary>
    ///     Option enabling the edge margin at every tile's own edges.
    /// </summary>
    private const string SeamMarginOption = "--seam-margin";

    /// <summary>
    ///     Option forcing a commit despite subscribed players.
    /// </summary>
    private const string ForceOption = "--force";

    /// <summary>
    ///     Usage summary for the plan subcommand.
    /// </summary>
    private const string PlanUsage =
        "Usage: /worldgen plan <seed> [--profile <name>] [--at <x>,<y>] | " +
        "/worldgen plan <seed> --world-size <w>,<h> [--at <x>,<y>] [--seam-margin]";

    /// <summary>
    ///     Usage summary for the tile subcommand.
    /// </summary>
    private const string TileUsage =
        "Usage: /worldgen tile add [--profile <name>] --at <x>,<y> | /worldgen tile list | " +
        "/worldgen tile remove --at <x>,<y>";

    /// <summary>
    ///     Usage summary for the commit subcommand.
    /// </summary>
    private const string CommitUsage = "Usage: /worldgen commit [seed] [--force]";

    /// <summary>
    ///     Usage summary for the replace subcommand.
    /// </summary>
    private const string ReplaceUsage = "Usage: /worldgen replace <stagedSeed> <oldSeed> [--force]";

    /// <summary>
    ///     Usage summary shown when the subcommand cannot be recognized.
    /// </summary>
    private const string GeneralUsage = "Usage: /worldgen <plan|tile|status|preview|commit|replace|abort>";

    private readonly WorldGenerationController controller;
    private readonly WorldGenerationServices services;
    private readonly ServerChatInternalController internalController;
    private readonly IEventSender eventSender;

    public WorldGenChatCommandHandler(WorldGenerationController controller,
        WorldGenerationServices services, ServerChatInternalController internalController,
        IEventSender eventSender)
    {
        this.controller = controller;
        this.services = services;
        this.internalController = internalController;
        this.eventSender = eventSender;
    }

    /// <summary>
    ///     Handles a /worldgen chat command.
    /// </summary>
    /// <param name="message">Remaining message following the command invocation.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    public void Handle(string message, ulong senderEntityId)
    {
        var args = message.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (args.Length == 0)
        {
            SendUsage(GeneralUsage, senderEntityId);
            return;
        }

        switch (args[0].ToLowerInvariant())
        {
            case PlanSubcommand:
                OnPlan(args, senderEntityId);
                break;

            case TileSubcommand:
                OnTile(args, senderEntityId);
                break;

            case StatusSubcommand:
                OnStatus(senderEntityId);
                break;

            case PreviewSubcommand:
                OnPreview(senderEntityId);
                break;

            case CommitSubcommand:
                OnCommit(args, senderEntityId);
                break;

            case ReplaceSubcommand:
                OnReplace(args, senderEntityId);
                break;

            case AbortSubcommand:
                OnAbort(senderEntityId);
                break;

            default:
                SendUsage(GeneralUsage, senderEntityId);
                break;
        }
    }

    /// <summary>
    ///     Handles the plan subcommand.
    /// </summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnPlan(string[] args, ulong senderEntityId)
    {
        if (args.Length < 2 || !TryParseSeed(args[1], out var seed))
        {
            SendUsage(PlanUsage, senderEntityId);
            return;
        }

        string? profileName = null;
        GridPosition? origin = null;
        int? worldWidth = null;
        int? worldHeight = null;
        var seamMargin = false;
        var i = 2;
        while (i < args.Length)
        {
            switch (args[i])
            {
                case ProfileOption when i + 1 < args.Length:
                    profileName = args[i + 1];
                    i += 2;
                    break;

                case AtOption when i + 1 < args.Length && TryParsePoint(args[i + 1], out var x, out var y):
                    origin = new GridPosition { X = x, Y = y };
                    i += 2;
                    break;

                case WorldSizeOption when i + 1 < args.Length
                                          && TryParseSize(args[i + 1], out var w, out var h):
                    worldWidth = w;
                    worldHeight = h;
                    i += 2;
                    break;

                case SeamMarginOption:
                    seamMargin = true;
                    ++i;
                    break;

                default:
                    SendUsage(PlanUsage, senderEntityId);
                    return;
            }
        }

        if (worldWidth is not null)
        {
            if (profileName is not null)
            {
                SendUsage(PlanUsage, senderEntityId);
                return;
            }

            controller.PlanTiled(eventSender, seed, worldWidth.Value, worldHeight!.Value, origin,
                seamMargin, senderEntityId);
            return;
        }

        if (seamMargin)
        {
            internalController.SendSystemMessage("--seam-margin requires --world-size.",
                senderEntityId);
            return;
        }

        controller.Plan(eventSender, seed, profileName, origin, senderEntityId);
    }

    /// <summary>
    ///     Handles the tile subcommand.
    /// </summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnTile(string[] args, ulong senderEntityId)
    {
        if (args.Length < 2)
        {
            SendUsage(TileUsage, senderEntityId);
            return;
        }

        switch (args[1].ToLowerInvariant())
        {
            case TileAddAction:
                OnTileAdd(args, senderEntityId);
                break;

            case TileListAction:
                OnTileList(senderEntityId);
                break;

            case TileRemoveAction:
                OnTileRemove(args, senderEntityId);
                break;

            default:
                SendUsage(TileUsage, senderEntityId);
                break;
        }
    }

    /// <summary>
    ///     Handles the tile add action: plans one tile at a relative origin.
    /// </summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnTileAdd(string[] args, ulong senderEntityId)
    {
        string? profileName = null;
        int? x = null;
        int? y = null;
        var i = 2;
        while (i < args.Length)
        {
            switch (args[i])
            {
                case ProfileOption when i + 1 < args.Length:
                    profileName = args[i + 1];
                    i += 2;
                    break;

                case AtOption when i + 1 < args.Length && TryParsePoint(args[i + 1], out var px, out var py):
                    x = px;
                    y = py;
                    i += 2;
                    break;

                default:
                    SendUsage(TileUsage, senderEntityId);
                    return;
            }
        }

        if (x is null || y is null)
        {
            SendUsage(TileUsage, senderEntityId);
            return;
        }

        controller.TileAdd(eventSender, profileName, x.Value, y.Value, senderEntityId);
    }

    /// <summary>
    ///     Handles the tile remove action.
    /// </summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnTileRemove(string[] args, ulong senderEntityId)
    {
        int? x = null;
        int? y = null;
        var i = 2;
        while (i < args.Length)
        {
            if (args[i] == AtOption && i + 1 < args.Length
                && TryParsePoint(args[i + 1], out var px, out var py))
            {
                x = px;
                y = py;
                i += 2;
            }
            else
            {
                SendUsage(TileUsage, senderEntityId);
                return;
            }
        }

        if (x is null || y is null)
        {
            SendUsage(TileUsage, senderEntityId);
            return;
        }

        controller.TileRemove(eventSender, x.Value, y.Value, senderEntityId);
    }

    /// <summary>
    ///     Handles the tile list action, reporting placed tiles and world coverage.
    /// </summary>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnTileList(ulong senderEntityId)
    {
        var tiled = services.StagedTiledPlan;
        if (tiled is null)
        {
            internalController.SendSystemMessage(
                "No tiled plan is staged; start one with /worldgen plan <seed> --world-size <w>,<h>.",
                senderEntityId);
            return;
        }

        var lines = new List<string>
        {
            $"Tiled plan: seed {tiled.Seed}, world {tiled.WorldWidth}x{tiled.WorldHeight} at " +
            $"({tiled.WorldOriginX}, {tiled.WorldOriginY})" +
            (tiled.EdgeMarginOnSeams ? ", seam margin on" : "") + "."
        };
        var tiles = tiled.TilesSnapshot().OrderBy(t => t.OriginY).ThenBy(t => t.OriginX);
        foreach (var tile in tiles)
        {
            var total = (long)tile.Plan.Statistics.Width * tile.Plan.Statistics.Height;
            var landPct = total > 0 ? 100.0 * tile.Plan.Statistics.LandCells / total : 0.0;
            lines.Add($"({tile.OriginX}, {tile.OriginY}) {tile.ProfileName} " +
                $"{tile.Width}x{tile.Height} — {landPct:F1}% land");
        }

        var uncovered = tiled.UncoveredRectangles();
        var coveragePct = 100.0 * tiled.CoverageFraction();
        lines.Add(uncovered.Count == 0
            ? $"Coverage: {coveragePct:F1}% of world — complete."
            : $"Coverage: {coveragePct:F1}% of world — {uncovered.Count} uncovered rect(s).");

        internalController.SendSystemMessage(string.Join("\n", lines), senderEntityId);
    }

    /// <summary>
    ///     Handles the status subcommand.
    /// </summary>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnStatus(ulong senderEntityId)
    {
        var message = services.LastStatusMessage is null
            ? $"World generation status: {services.JobStatus}."
            : $"World generation status: {services.JobStatus} ({services.LastStatusMessage}).";
        internalController.SendSystemMessage(message, senderEntityId);
    }

    /// <summary>
    ///     Handles the preview subcommand by re-reporting the last completed plan's preview.
    /// </summary>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnPreview(ulong senderEntityId)
    {
        var tiled = services.StagedTiledPlan;
        if (tiled is not null)
        {
            var tiles = tiled.TilesSnapshot();
            if (tiles.Count == 0)
            {
                internalController.SendSystemMessage(
                    $"No tiles have been planned for tiled plan seed {tiled.Seed} yet.",
                    senderEntityId);
                return;
            }

            var lines = new List<string> { $"Tiled plan previews (seed {tiled.Seed}):" };
            foreach (var tile in tiles.OrderBy(t => t.OriginY).ThenBy(t => t.OriginX))
            {
                lines.Add($"({tile.OriginX}, {tile.OriginY}) {tile.ProfileName}: " +
                    tile.Plan.PreviewPath);
            }

            internalController.SendSystemMessage(string.Join("\n", lines), senderEntityId);
            return;
        }

        var plan = services.LastCompletedPlan;
        internalController.SendSystemMessage(plan is null
            ? "No world generation plan has completed this server session."
            : $"Last plan preview (seed {plan.Seed}): {plan.PreviewPath}", senderEntityId);
    }

    /// <summary>
    ///     Handles the commit subcommand.
    /// </summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnCommit(string[] args, ulong senderEntityId)
    {
        ulong? seed = null;
        var force = false;

        var i = 1;
        while (i < args.Length)
        {
            if (args[i] == ForceOption)
            {
                force = true;
                ++i;
            }
            else if (i == 1 && TryParseSeed(args[i], out var parsedSeed))
            {
                seed = parsedSeed;
                ++i;
            }
            else
            {
                SendUsage(CommitUsage, senderEntityId);
                return;
            }
        }

        controller.Commit(eventSender, seed, force, senderEntityId);
    }

    /// <summary>
    ///     Handles the replace subcommand.
    /// </summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnReplace(string[] args, ulong senderEntityId)
    {
        var force = false;
        if (args.Length < 3 || !TryParseSeed(args[1], out var stagedSeed)
            || !TryParseSeed(args[2], out var oldSeed))
        {
            SendUsage(ReplaceUsage, senderEntityId);
            return;
        }

        for (var i = 3; i < args.Length; ++i)
        {
            if (args[i] != ForceOption)
            {
                SendUsage(ReplaceUsage, senderEntityId);
                return;
            }

            force = true;
        }

        controller.Replace(eventSender, stagedSeed, oldSeed, force, senderEntityId);
    }

    /// <summary>
    ///     Handles the abort subcommand.
    /// </summary>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void OnAbort(ulong senderEntityId)
    {
        if (services.JobStatus == WorldGenerationJobStatus.Idle)
        {
            internalController.SendSystemMessage(
                "No world generation job is running; it may have already completed.", senderEntityId);
            return;
        }

        controller.Abort(eventSender);
        internalController.SendSystemMessage(
            "Cancellation requested; the job will stop at its next checkpoint.", senderEntityId);
    }

    /// <summary>
    ///     Sends a usage summary to the sender.
    /// </summary>
    /// <param name="usage">Usage summary.</param>
    /// <param name="senderEntityId">Sender entity ID.</param>
    private void SendUsage(string usage, ulong senderEntityId)
    {
        internalController.SendSystemMessage(usage, senderEntityId);
    }

    /// <summary>
    ///     Tries to parse a world generation seed.
    /// </summary>
    /// <param name="arg">Seed argument.</param>
    /// <param name="seed">Parsed seed, or zero if the method returns false.</param>
    /// <returns>true if the seed was parsed, false otherwise.</returns>
    private static bool TryParseSeed(string arg, out ulong seed)
    {
        return ulong.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out seed);
    }

    /// <summary>
    ///     Tries to parse a comma-separated world size of two positive integers.
    /// </summary>
    /// <param name="arg">Size argument in "w,h" form.</param>
    /// <param name="width">Parsed width, or zero if the method returns false.</param>
    /// <param name="height">Parsed height, or zero if the method returns false.</param>
    /// <returns>true if the size was parsed, false otherwise.</returns>
    private static bool TryParseSize(string arg, out int width, out int height)
    {
        width = 0;
        height = 0;
        var parts = arg.Split(',');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out width)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out height)
            && width > 0 && height > 0;
    }

    /// <summary>
    ///     Tries to parse a comma-separated world region origin.
    /// </summary>
    /// <param name="arg">Origin argument in "x,y" form.</param>
    /// <param name="x">Parsed X coordinate, or zero if the method returns false.</param>
    /// <param name="y">Parsed Y coordinate, or zero if the method returns false.</param>
    /// <returns>true if the origin was parsed, false otherwise.</returns>
    private static bool TryParsePoint(string arg, out int x, out int y)
    {
        x = 0;
        y = 0;
        var parts = arg.Split(',');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
    }
}
