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

using Sovereign.WorldGen;

namespace Sovereign.ServerCore.Systems.WorldGeneration;

/// <summary>
///     Provides a public API for accessing world generation job state and staged plans.
///     Exactly one staged plan exists at a time: either a single-tile plan or a tiled
///     plan under construction; staging one clears the other.
/// </summary>
public class WorldGenerationServices
{
    private readonly WorldGenStateManager stateManager;

    /// <summary>
    ///     Guards the staged plan references.
    /// </summary>
    private readonly object stagedLock = new();

    private WorldGenPlan? lastCompletedPlan;
    private WorldGenTiledPlan? stagedTiledPlan;

    public WorldGenerationServices(WorldGenStateManager stateManager)
    {
        this.stateManager = stateManager;
    }

    /// <summary>
    ///     Gets the status of the single world generation job slot.
    /// </summary>
    public WorldGenerationJobStatus JobStatus => stateManager.JobStatus;

    /// <summary>
    ///     Gets the last human-readable status message reported for the job slot.
    /// </summary>
    public string? LastStatusMessage => stateManager.LastStatusMessage;

    /// <summary>
    ///     Gets the last single-tile plan completed in this server session, or null if none
    ///     has completed or a tiled plan is staged.
    /// </summary>
    public WorldGenPlan? LastCompletedPlan
    {
        get
        {
            lock (stagedLock)
            {
                return lastCompletedPlan;
            }
        }
    }

    /// <summary>
    ///     Gets the staged tiled plan under construction, or null when none is staged.
    /// </summary>
    public WorldGenTiledPlan? StagedTiledPlan
    {
        get
        {
            lock (stagedLock)
            {
                return stagedTiledPlan;
            }
        }
    }

    /// <summary>
    ///     Records a completed single-tile plan for later re-reporting, clearing any staged
    ///     tiled plan.
    /// </summary>
    /// <param name="plan">Completed plan.</param>
    public void RecordCompletedPlan(WorldGenPlan plan)
    {
        lock (stagedLock)
        {
            lastCompletedPlan = plan;
            stagedTiledPlan = null;
        }
    }

    /// <summary>
    ///     Stages a new tiled plan, clearing any staged single-tile plan.
    /// </summary>
    /// <param name="plan">Tiled plan to stage.</param>
    public void StageTiledPlan(WorldGenTiledPlan plan)
    {
        lock (stagedLock)
        {
            stagedTiledPlan = plan;
            lastCompletedPlan = null;
        }
    }

    /// <summary>
    ///     Records a completed tile into its staged tiled plan, replacing any tile already
    ///     placed at the same origin.
    /// </summary>
    /// <param name="plan">Staged tiled plan.</param>
    /// <param name="tile">Completed tile.</param>
    /// <returns>The replaced tile, or null when the tile is new.</returns>
    public WorldGenStagedTile? RecordCompletedTile(WorldGenTiledPlan plan, WorldGenStagedTile tile)
    {
        return plan.Upsert(tile);
    }

    /// <summary>
    ///     Clears the staged tiled plan once it has been committed.
    /// </summary>
    public void ClearStagedTiledPlan()
    {
        lock (stagedLock)
        {
            stagedTiledPlan = null;
        }
    }
}
