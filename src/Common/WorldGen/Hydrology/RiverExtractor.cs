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
using System.Linq;
using System.Threading;
using Sovereign.WorldGen.Terrain;

namespace Sovereign.WorldGen.Hydrology;

/// <summary>
///     Counts of extracted hydrology features.
/// </summary>
public sealed class RiverExtractionResult
{
    /// <summary>
    ///     Number of extracted rivers.
    /// </summary>
    public required int RiverCount { get; init; }

    /// <summary>
    ///     Number of extracted lakes.
    /// </summary>
    public required int LakeCount { get; init; }

    /// <summary>
    ///     Longest maximal run of constant step direction over the extracted rivers, in
    ///     cells, measured after straight-run trimming.
    /// </summary>
    public required int LongestStraightRiverRun { get; init; }
}

/// <summary>
///     Extracts lakes from the filled routing surface and rivers from the flow routing,
///     grading river widths and marking banks.
/// </summary>
public sealed class RiverExtractor
{
    /// <summary>
    ///     Flow accumulation, in draining cells, at which a land cell carries a river.
    ///     Chosen to yield a sane river density at the reference footprint.
    /// </summary>
    private const int RiverThreshold = 64;

    /// <summary>
    ///     Accumulation multiple below which rivers are one block wide.
    /// </summary>
    private const int WidthGrade1Multiple = 8;

    /// <summary>
    ///     Accumulation multiple below which rivers are two blocks wide.
    /// </summary>
    private const int WidthGrade2Multiple = 32;

    /// <summary>
    ///     Fill depth in blocks at which a depression becomes a lake.
    /// </summary>
    private const int LakeDepthThreshold = 3;

    private readonly ulong seed;

    /// <summary>
    ///     Creates a river extractor.
    /// </summary>
    /// <param name="seed">Sub-seed used to order rivers of equal length.</param>
    public RiverExtractor(ulong seed)
    {
        this.seed = seed;
    }

    /// <summary>
    ///     Extracts lakes and rivers onto the terrain map.
    /// </summary>
    /// <param name="map">Terrain map to update.</param>
    /// <param name="filledHeights">Epsilon-filled routing surface indexed [x, y].</param>
    /// <param name="sillHeights">Sill-filled surface indexed [x, y]; depressions are raised
    /// exactly to their sill level, which is the water plane of a lake.</param>
    /// <param name="routing">Flow routing over the filled surface.</param>
    /// <param name="profile">World generation profile.</param>
    /// <param name="cancellationToken">Token observed between extraction phases.</param>
    /// <returns>Extraction counts.</returns>
    public RiverExtractionResult Extract(TerrainMap map, int[,] filledHeights, int[,] sillHeights,
        FlowRouting routing, WorldGenProfile profile, CancellationToken cancellationToken = default)
    {
        var lakeCount = ExtractLakes(map, sillHeights, profile);
        cancellationToken.ThrowIfCancellationRequested();
        if (profile.Rivers is not { } rivers)
        {
            return new RiverExtractionResult
            {
                RiverCount = 0,
                LakeCount = lakeCount,
                LongestStraightRiverRun = 0
            };
        }

        var (riverCount, longestStraightRun) = ExtractRivers(map, routing, profile, rivers);
        MarkBanks(map, profile.Width, profile.Height);
        return new RiverExtractionResult
        {
            RiverCount = riverCount,
            LakeCount = lakeCount,
            LongestStraightRiverRun = longestStraightRun
        };
    }

    /// <summary>
    ///     Marks lakes: connected depressions deep enough to hold water. The water plane sits
    ///     at the sill height of the depression. A lake must be a closed basin: ocean cells are
    ///     never part of a lake component and a component that touches the ocean (in any of the
    ///     eight directions) is not a lake, because the sea is a fixed water plane at sea level
    ///     and a basin that opens onto it drains to it instead of standing at the basin's sill.
    ///     A component smaller than <see cref="LakeOptions.MinCells" /> cells is left dry.
    /// </summary>
    /// <param name="map">Terrain map to update.</param>
    /// <param name="sillHeights">Sill-filled surface.</param>
    /// <param name="profile">World generation profile.</param>
    /// <returns>Number of lakes.</returns>
    private static int ExtractLakes(TerrainMap map, int[,] sillHeights, WorldGenProfile profile)
    {
        var width = profile.Width;
        var height = profile.Height;
        var minCells = profile.Lakes?.MinCells ?? 0;
        var component = new int[width, height];
        var componentSizes = new List<int> { 0 };
        var deepComponents = new HashSet<int>();
        var oceanAdjacentComponents = new HashSet<int>();
        var landLakes = new HashSet<int>();
        var componentCount = 0;

        var queue = new Queue<(int X, int Y)>();
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                if (component[x, y] != 0) continue;
                if (map.IsOcean[x, y]) continue;
                if (sillHeights[x, y] - map.Heights[x, y] < 1) continue;

                ++componentCount;
                componentSizes.Add(0);
                queue.Clear();
                queue.Enqueue((x, y));
                component[x, y] = componentCount;
                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();
                    ++componentSizes[componentCount];
                    if (sillHeights[cx, cy] - map.Heights[cx, cy] >= LakeDepthThreshold)
                    {
                        deepComponents.Add(componentCount);
                    }

                    EnqueueNeighbor(queue, component, sillHeights, map, cx - 1, cy, componentCount);
                    EnqueueNeighbor(queue, component, sillHeights, map, cx + 1, cy, componentCount);
                    EnqueueNeighbor(queue, component, sillHeights, map, cx, cy - 1, componentCount);
                    EnqueueNeighbor(queue, component, sillHeights, map, cx, cy + 1, componentCount);
                }
            }
        }

        // A basin that touches the sea is not closed: drop the whole component.
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var c = component[x, y];
                if (c == 0 || oceanAdjacentComponents.Contains(c)) continue;
                if (TouchesOcean(map, x, y)) oceanAdjacentComponents.Add(c);
            }
        }

        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var c = component[x, y];
                if (c == 0 || !deepComponents.Contains(c)) continue;
                if (oceanAdjacentComponents.Contains(c)) continue;
                if (componentSizes[c] < minCells) continue;

                map.IsLake[x, y] = true;
                // A lake cell is water, not beach, for the same reason as river cells.
                map.IsBeach[x, y] = false;
                map.LakeSurfaceZ[x, y] = sillHeights[x, y];
                landLakes.Add(c);
            }
        }

        return landLakes.Count;
    }

    /// <summary>
    ///     Determines whether a cell is adjacent (in any of the eight directions) to an ocean
    ///     cell.
    /// </summary>
    /// <param name="map">Terrain map to inspect.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <returns>true if an ocean neighbor exists, false otherwise.</returns>
    private static bool TouchesOcean(TerrainMap map, int x, int y)
    {
        var width = map.Width;
        var height = map.Height;
        for (var dy = -1; dy <= 1; ++dy)
        {
            for (var dx = -1; dx <= 1; ++dx)
            {
                if (dx == 0 && dy == 0) continue;
                var nx = x + dx;
                var ny = y + dy;
                if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                if (map.IsOcean[nx, ny]) return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Enqueues one 4-neighbor for depression flood fill if it belongs to the depression.
    /// </summary>
    /// <param name="queue">Breadth-first queue.</param>
    /// <param name="component">Component indices.</param>
    /// <param name="sillHeights">Sill-filled surface.</param>
    /// <param name="map">Terrain map.</param>
    /// <param name="x">Neighbor X coordinate.</param>
    /// <param name="y">Neighbor Y coordinate.</param>
    /// <param name="componentCount">Current component index.</param>
    private static void EnqueueNeighbor(Queue<(int X, int Y)> queue, int[,] component,
        int[,] sillHeights, TerrainMap map, int x, int y, int componentCount)
    {
        var width = component.GetLength(0);
        var height = component.GetLength(1);
        if (x < 0 || x >= width || y < 0 || y >= height) return;
        if (map.IsOcean[x, y]) return;
        if (component[x, y] != 0) return;
        if (sillHeights[x, y] - map.Heights[x, y] < 1) return;

        component[x, y] = componentCount;
        queue.Enqueue((x, y));
    }

    /// <summary>
    ///     Extracts rivers: maximal downstream paths of cells whose accumulation reaches the
    ///     river threshold, starting at cells with no above-threshold upstream. Traces that
    ///     share cells are collapsed to one representative channel (tributaries that merge
    ///     with a main stem otherwise spend the budget on duplicates). Channels are then
    ///     selected up to the profile maximum count: first the longest channel of every
    ///     map tile is guaranteed a slot so no watershed can monopolize the budget, then
    ///     remaining slots go to the longest channels overall. Selected channels are
    ///     trimmed of overlong straight runs; rivers left shorter than the minimum length
    ///     by trimming drop out entirely.
    /// </summary>
    /// <param name="map">Terrain map to update.</param>
    /// <param name="routing">Flow routing over the filled surface.</param>
    /// <param name="profile">World generation profile.</param>
    /// <param name="rivers">River generation options.</param>
    /// <returns>The number of extracted rivers and the longest remaining straight run
    /// in cells.</returns>
    private (int RiverCount, int LongestStraightRun) ExtractRivers(TerrainMap map,
        FlowRouting routing, WorldGenProfile profile, RiverOptions rivers)
    {
        var width = profile.Width;
        var height = profile.Height;
        var seaLevel = profile.SeaLevelZ;
        var paths = new List<List<(int X, int Y)>>();

        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                if (map.IsOcean[x, y] || map.IsLake[x, y]) continue;
                if (routing.Accumulation[x, y] < RiverThreshold) continue;
                if (HasUpstreamRiver(map, routing, x, y, width, height, seaLevel)) continue;

                var path = TracePath(map, routing, x, y, width, seaLevel);
                if (path is null) continue;
                if (path.Count < rivers.MinLength) continue;

                paths.Add(path);
            }
        }

        var channels = CollapseToChannels(paths, width);
        var selected = SelectChannels(channels, rivers.MaxCount, width);

        var trimmed = new HashSet<int>();
        foreach (var path in selected)
        {
            TrimStraightRuns(path, profile.Terrain.MaxStraightRiverRun, trimmed, width);
        }

        var survivors = new List<List<(int X, int Y)>>();
        var longestStraightRun = 0;
        foreach (var path in selected)
        {
            var retained = RetainedCells(path, trimmed, width);
            if (retained.Count < rivers.MinLength) continue;

            survivors.Add(retained);
            longestStraightRun = Math.Max(longestStraightRun, LongestStraightRun(retained));
        }

        foreach (var path in survivors)
        {
            MarkRiver(map, routing, path, profile);
        }

        WidenRivers(map, routing, survivors, profile);

        return (survivors.Count, longestStraightRun);
    }

    /// <summary>
    ///     Widens each river channel to its graded width. The traced path is the channel
    ///     centreline (one cell wide); the <see cref="TerrainMap.RiverWidth" /> graded from
    ///     flow accumulation is stamped across the flow direction: a graded width of two
    ///     adds the cell on the left of the flow, three adds both sides. Widened cells are
    ///     carved to the channel floor so the water column reads flat across the channel.
    ///
    ///     A side cell on an axial step is only stamped when its own flow receiver is a river
    ///     or water cell and that receiver is at least as wide: the widened cell must
    ///     genuinely drain into the channel, and the width gradient must stay non-decreasing
    ///     downstream. A diagonal step is widened one cell wider than an axial one (its two
    ///     step corners, <c>min(width, 2)</c>) and those corners are stamped unconditionally:
    ///     they are what keeps the channel cardinal-connected, and a corner's own receiver
    ///     rarely leads into the channel.
    /// </summary>
    /// <param name="map">Terrain map to update.</param>
    /// <param name="routing">Flow routing over the filled surface, giving the downstream
    /// direction of each centreline cell.</param>
    /// <param name="paths">Extracted channel centrelines.</param>
    /// <param name="profile">World generation profile.</param>
    private static void WidenRivers(TerrainMap map, FlowRouting routing,
        List<List<(int X, int Y)>> paths, WorldGenProfile profile)
    {
        var width = profile.Width;
        var height = profile.Height;
        var minFloor = profile.RockFloorZ + 8;
        var seaLevel = profile.SeaLevelZ;

        bool Stamp(int wx, int wy, int floorHeight, int riverWidth, bool requireDrain = true)
        {
            if (wx < 0 || wy < 0 || wx >= width || wy >= height) return false;
            if (map.IsRiver[wx, wy]) return true;
            if (IsWetSink(map, wx, wy, seaLevel)) return false;
            if (requireDrain)
            {
                var recv = routing.Receiver[wx, wy];
                if (recv < 0) return false;
                var frx = recv % width; var fry = recv / width;
                if (!(map.IsRiver[frx, fry] || IsWetSink(map, frx, fry, seaLevel))) return false;
                if (map.IsRiver[frx, fry] && map.RiverWidth[frx, fry] < riverWidth) return false;
            }
            map.IsRiver[wx, wy] = true;
            map.IsBeach[wx, wy] = false;
            map.RiverWidth[wx, wy] = riverWidth;
            map.Heights[wx, wy] = Math.Max(floorHeight, minFloor);
            return true;
        }

        foreach (var path in paths)
        {
            foreach (var (x, y) in path)
            {
                var riverWidth = map.RiverWidth[x, y];

                var receiver = routing.Receiver[x, y];
                if (receiver < 0) continue;
                var dx = receiver % width - x;
                var dy = receiver / width - y;
                if (dx == 0 && dy == 0) continue;

                // Perpendicular to the flow step: left of flow is (-dy, dx). On an axial
                // step that gives the single side cell directly beside the centreline. On
                // a diagonal step the side cells are the two step corners, (x+dx, y) and
                // (x, y+dy): a diagonal step is widened one cell wider than an axial one,
                // and its corners are stamped unconditionally: they are what keeps the
                // channel cardinal-connected, and a corner's own receiver rarely leads
                // into the channel.
                if (dx != 0 && dy != 0)
                {
                    var leftX = dx * dy > 0 ? x : x + dx;
                    var leftY = dx * dy > 0 ? y + dy : y;
                    var rightX = dx * dy > 0 ? x + dx : x;
                    var rightY = dx * dy > 0 ? y : y + dy;
                    var bridged = Stamp(leftX, leftY, map.Heights[x, y], riverWidth, requireDrain: false);
                    if (riverWidth >= 2 || !bridged)
                    {
                        // The left corner of a diagonal step is the bridge that keeps the
                        // channel cardinal-connected; when it is water (a river running
                        // along a shoreline) the corner cannot be stamped, so fall back to
                        // the other corner.
                        Stamp(rightX, rightY, map.Heights[x, y], riverWidth, requireDrain: false);
                    }
                }
                else
                {
                    if (riverWidth <= 1) continue;
                    var px = -Math.Sign(dy);
                    var py = Math.Sign(dx);
                    Stamp(x + px, y + py, map.Heights[x, y], riverWidth);
                    if (riverWidth >= 3)
                    {
                        Stamp(x - px, y - py, map.Heights[x, y], riverWidth);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Collapses traced paths to one representative channel per merged channel. Paths
    ///     sharing any cell belong to the same channel (a tributary and its main stem); the
    ///     longest path of each group represents it, ties broken by source hash for
    ///     determinism.
    /// </summary>
    /// <param name="paths">Traced paths.</param>
    /// <param name="width">Footprint width.</param>
    /// <returns>One representative path per channel, ordered by descending length.</returns>
    private List<List<(int X, int Y)>> CollapseToChannels(
        List<List<(int X, int Y)>> paths, int width)
    {
        var cellOwners = new Dictionary<int, List<int>>();
        for (var i = 0; i < paths.Count; ++i)
        {
            foreach (var (x, y) in paths[i])
            {
                var key = y * width + x;
                if (!cellOwners.TryGetValue(key, out var owners))
                {
                    owners = new List<int>();
                    cellOwners[key] = owners;
                }

                owners.Add(i);
            }
        }

        var parent = new int[paths.Count];
        for (var i = 0; i < parent.Length; ++i) parent[i] = i;

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        foreach (var owners in cellOwners.Values)
        {
            for (var j = 1; j < owners.Count; ++j)
            {
                var a = Find(owners[0]);
                var b = Find(owners[j]);
                if (a != b) parent[b] = a;
            }
        }

        var channels = paths
            .Select((path, index) => (Path: path, Index: index))
            .GroupBy(pair => Find(pair.Index))
            .Select(group => group
                .OrderByDescending(pair => pair.Path.Count)
                .ThenBy(pair => HashKey(pair.Path[0]))
                .First().Path)
            .OrderByDescending(p => p.Count)
            .ThenBy(p => HashKey(p[0]))
            .ToList();
        return channels;
    }

    /// <summary>
    ///     Selects channels for carving within the maximum count. The longest channel of
    ///     every map tile is guaranteed a slot first so no watershed can monopolize the
    ///     budget; remaining slots go to the longest channels overall. Ties are broken by
    ///     source hash for determinism.
    /// </summary>
    /// <param name="channels">Channel representatives, ordered by descending length.</param>
    /// <param name="maxCount">Maximum number of channels to select.</param>
    /// <param name="width">Footprint width.</param>
    /// <returns>The selected channels.</returns>
    private List<List<(int X, int Y)>> SelectChannels(
        List<List<(int X, int Y)>> channels, int maxCount, int width)
    {
        if (maxCount == 0 || channels.Count == 0) return new List<List<(int X, int Y)>>();
        if (channels.Count <= maxCount) return channels;

        const int TileSize = 256;
        Func<List<(int X, int Y)>, int> tileOf = path => path[0].Item1 / TileSize
            + width / TileSize * (path[0].Item2 / TileSize);
        var tileSlots = new Dictionary<int, List<List<(int X, int Y)>>>();
        foreach (var channel in channels)
        {
            var tile = tileOf(channel);
            if (!tileSlots.TryGetValue(tile, out var list))
            {
                list = new List<List<(int X, int Y)>>();
                tileSlots[tile] = list;
            }

            list.Add(channel);
        }

        var selected = tileSlots.Values
            .Where(list => list.Count > 0)
            .Select(list => list[0])
            .OrderByDescending(p => p.Count)
            .ThenBy(p => HashKey(p[0]))
            .Take(maxCount)
            .ToList();

        if (selected.Count < maxCount)
        {
            var chosen = new HashSet<List<(int X, int Y)>>(selected);
            foreach (var channel in channels)
            {
                if (selected.Count >= maxCount) break;
                if (chosen.Contains(channel)) continue;
                selected.Add(channel);
                chosen.Add(channel);
            }
        }

        return selected;
    }

    /// <summary>
    ///     Removes the interior cells of every maximal run of constant step direction longer
    ///     than the maximum straight run, keeping the run endpoints.
    /// </summary>
    /// <param name="path">River path to trim.</param>
    /// <param name="maxRun">Maximum allowed straight run in cells.</param>
    /// <param name="trimmed">Flat indices of trimmed cells, updated in place.</param>
    /// <param name="width">Footprint width.</param>
    private static void TrimStraightRuns(List<(int X, int Y)> path, int maxRun,
        HashSet<int> trimmed, int width)
    {
        if (path.Count < 2) return;

        var runStartStep = 0;
        var runDirection = StepDirection(path[0], path[1]);
        for (var step = 1; step <= path.Count - 1; ++step)
        {
            var direction = step < path.Count - 1 ? StepDirection(path[step], path[step + 1]) : -1;
            if (direction == runDirection) continue;

            // The run covers steps runStartStep..step-1, i.e. cells runStartStep..step.
            var runCells = step - runStartStep + 1;
            if (runCells > maxRun)
            {
                for (var cell = runStartStep + 1; cell < step; ++cell)
                {
                    trimmed.Add(path[cell].Y * width + path[cell].X);
                }
            }

            runStartStep = step;
            runDirection = direction;
        }
    }

    /// <summary>
    ///     Filters the cells of a path that were removed by straight-run trimming.
    /// </summary>
    /// <param name="path">River path.</param>
    /// <param name="trimmed">Flat indices of trimmed cells.</param>
    /// <param name="width">Footprint width.</param>
    /// <returns>The retained cells, in path order.</returns>
    private static List<(int X, int Y)> RetainedCells(List<(int X, int Y)> path,
        HashSet<int> trimmed, int width)
    {
        var retained = new List<(int X, int Y)>(path.Count);
        foreach (var (x, y) in path)
        {
            if (!trimmed.Contains(y * width + x)) retained.Add((x, y));
        }

        return retained;
    }

    /// <summary>
    ///     Computes the longest maximal run of constant step direction over a path, in cells,
    ///     using the same definition as straight-run trimming.
    /// </summary>
    /// <param name="path">Path to measure.</param>
    /// <returns>Longest straight run in cells.</returns>
    private static int LongestStraightRun(List<(int X, int Y)> path)
    {
        if (path.Count == 0) return 0;

        var longest = 1;
        var runCells = 1;
        var previousDirection = -1;
        for (var i = 1; i < path.Count; ++i)
        {
            var direction = StepDirection(path[i - 1], path[i]);
            if (direction >= 0)
            {
                runCells = direction == previousDirection ? runCells + 1 : 2;
                longest = Math.Max(longest, runCells);
            }
            else
            {
                runCells = 1;
            }

            previousDirection = direction;
        }

        return longest;
    }

    /// <summary>
    ///     Determines the D8 direction of the step between two cells.
    /// </summary>
    /// <param name="from">Step origin.</param>
    /// <param name="to">Step destination.</param>
    /// <returns>Direction index, or -1 if the cells are not adjacent.</returns>
    private static int StepDirection((int X, int Y) from, (int X, int Y) to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        for (var direction = 0; direction < 8; ++direction)
        {
            if (FlowRouter.DirectionDx[direction] == dx && FlowRouter.DirectionDy[direction] == dy)
            {
                return direction;
            }
        }

        return -1;
    }

    /// <summary>
    ///     Determines whether any upstream neighbor of a cell already carries the river,
    ///     meaning the cell is not a river source.
    /// </summary>
    /// <param name="map">Terrain map.</param>
    /// <param name="routing">Flow routing.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <param name="width">Footprint width.</param>
    /// <param name="height">Footprint height.</param>
    /// <returns>true if the cell has an upstream river cell, false otherwise.</returns>
    private static bool HasUpstreamRiver(TerrainMap map, FlowRouting routing,
        int x, int y, int width, int height, int seaLevel)
    {
        for (var direction = 0; direction < 8; ++direction)
        {
            var nx = x + FlowRouter.DirectionDx[direction];
            var ny = y + FlowRouter.DirectionDy[direction];
            if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;

            var receiver = routing.Receiver[nx, ny];
            if (receiver < 0) continue;
            if (receiver == y * width + x && routing.Accumulation[nx, ny] >= RiverThreshold
                && !IsWetOcean(map, nx, ny, seaLevel))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a cell is ocean that actually holds water: an ocean-class cell
    ///     whose floor lies below sea level. An ocean-class cell at or above sea level is dry
    ///     shelf — no water is placed in it — so a river crosses it like land.
    /// </summary>
    /// <param name="map">Terrain map to inspect.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <param name="seaLevel">Sea level Z.</param>
    /// <returns>true if the cell is a wet ocean cell, false otherwise.</returns>
    private static bool IsWetOcean(TerrainMap map, int x, int y, int seaLevel)
    {
        return map.IsOcean[x, y] && map.Heights[x, y] < seaLevel;
    }

    /// <summary>
    ///     Determines whether a cell holds sink water: a lake, or a wet ocean cell. Dry
    ///     ocean-class shelf is not a sink: only water terminates a river.
    /// </summary>
    /// <param name="map">Terrain map to inspect.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <param name="seaLevel">Sea level Z.</param>
    /// <returns>true if the cell holds sink water, false otherwise.</returns>
    private static bool IsWetSink(TerrainMap map, int x, int y, int seaLevel)
    {
        return map.IsLake[x, y] || IsWetOcean(map, x, y, seaLevel);
    }

    /// <summary>
    ///     Traces the downstream river path from a source cell until the flow reaches wet
    ///     water (a lake, or an ocean cell whose floor lies below sea level) or leaves the
    ///     footprint. Dry ocean-class shelf is crossed like land: only water terminates a
    ///     river. Lakes are termini: a river that drains into a lake must not continue
    ///     through it and out the far side.
    /// </summary>
    /// <param name="map">Terrain map.</param>
    /// <param name="routing">Flow routing.</param>
    /// <param name="x">Source X coordinate.</param>
    /// <param name="y">Source Y coordinate.</param>
    /// <param name="width">Footprint width.</param>
    /// <param name="seaLevel">Sea level Z.</param>
    /// <returns>The traced path, or null if the path leaves the footprint without reaching water.</returns>
    private static List<(int X, int Y)>? TracePath(TerrainMap map, FlowRouting routing,
        int x, int y, int width, int seaLevel)
    {
        var path = new List<(int X, int Y)> { (x, y) };
        var cx = x;
        var cy = y;
        while (true)
        {
            var receiver = routing.Receiver[cx, cy];
            if (receiver < 0) return null;

            var rx = receiver % width;
            var ry = receiver / width;
            if (IsWetSink(map, rx, ry, seaLevel)) return path;

            if (routing.Accumulation[rx, ry] < RiverThreshold) return null;

            path.Add((rx, ry));
            cx = rx;
            cy = ry;
        }
    }

    /// <summary>
    ///     Marks a river path on the terrain map, grading widths and carving the channel.
    /// </summary>
    /// <param name="map">Terrain map to update.</param>
    /// <param name="routing">Flow routing over the filled surface.</param>
    /// <param name="path">River path from source to water.</param>
    /// <param name="profile">World generation profile.</param>
    private static void MarkRiver(TerrainMap map, FlowRouting routing, List<(int X, int Y)> path,
        WorldGenProfile profile)
    {
        var minFloor = profile.RockFloorZ + 8;
        foreach (var (x, y) in path)
        {
            map.IsRiver[x, y] = true;
            // A river channel is no longer a beach: the beach band was marked before
            // extraction, and leaving the flag set makes assemblers and renderers that
            // key on IsBeach treat a water column as dry sand.
            map.IsBeach[x, y] = false;
            map.RiverWidth[x, y] = WidthOf(map.RiverWidth[x, y], routing.Accumulation[x, y]);
            map.Heights[x, y] = Math.Max(map.Heights[x, y] - 2, minFloor);
        }
    }

    /// <summary>
    ///     Computes the graded width of a river cell from its flow accumulation.
    /// </summary>
    /// <param name="current">Currently assigned width.</param>
    /// <param name="accumulation">Flow accumulation of the cell.</param>
    /// <returns>Graded width in blocks.</returns>
    private static int WidthOf(int current, int accumulation)
    {
        var width = accumulation switch
        {
            >= RiverThreshold * WidthGrade2Multiple => 3,
            >= RiverThreshold * WidthGrade1Multiple => 2,
            _ => 1
        };
        return Math.Max(current, width);
    }

    /// <summary>
    ///     Marks banks: land cells adjacent to a river cell that do not themselves carry a river.
    /// </summary>
    /// <param name="map">Terrain map to update.</param>
    /// <param name="width">Footprint width.</param>
    /// <param name="height">Footprint height.</param>
    private static void MarkBanks(TerrainMap map, int width, int height)
    {
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                if (!map.IsRiver[x, y]) continue;

                for (var direction = 0; direction < 8; ++direction)
                {
                    var nx = x + FlowRouter.DirectionDx[direction];
                    var ny = y + FlowRouter.DirectionDy[direction];
                    if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                    if (map.IsRiver[nx, ny] || map.IsOcean[nx, ny]) continue;

                    map.IsBank[nx, ny] = true;
                }
            }
        }
    }

    /// <summary>
    ///     Computes a deterministic ordering key for a river path by its source cell.
    /// </summary>
    /// <param name="source">Source cell of the path.</param>
    /// <returns>Ordering key.</returns>
    private ulong HashKey((int X, int Y) source)
    {
        return Noise.SeedDerivation.SplitMix64(
            seed ^ ((ulong)(uint)source.X << 32 | (uint)source.Y));
    }
}
