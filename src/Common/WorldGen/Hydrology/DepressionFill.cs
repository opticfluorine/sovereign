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
using System.Threading;
using Sovereign.WorldGen.Noise;

namespace Sovereign.WorldGen.Hydrology;

/// <summary>
///     Priority-flood fill (Barnes) of depressions in a height field so that every cell drains
///     to the border. Border heights are left unchanged, and fill only raises cells.
///     With epsilon enabled, every cell ends with a strictly descending drainage path to the
///     border; the epsilon increment varies per cell so that the flat surfaces left by the
///     fill do not carry a uniform drainage gradient whose steepest descents would run in
///     dead-straight lines for hundreds of cells. With epsilon disabled, depressions are
///     raised exactly to their sill level, which is the water plane of a lake.
/// </summary>
public static class DepressionFill
{
    /// <summary>
    ///     Fixed-point scale applied to terrain heights when building the routing surface.
    ///     The epsilon increment is 1-2 units per flood step; in block units that is 1-2
    ///     blocks per step, which accumulates over hundreds of steps into a ramp of hundreds
    ///     of blocks - far larger than the terrain's own relief - and turns the routing
    ///     surface into a distance-from-border cone. At 1024 units per block the increment
    ///     is 1/1024-2/1024 of a block: enough to drain flats, far too small to overrule
    ///     real slopes.
    /// </summary>
    public const int RoutingScale = 1024;

    /// <summary>
    ///     Builds the epsilon-filled routing surface for terrain heights given in blocks:
    ///     heights are scaled by <see cref="RoutingScale" /> so the epsilon increments are
    ///     sub-block, then filled. The returned heights are in routing units (1024 per
    ///     block), not blocks.
    /// </summary>
    /// <param name="heights">Terrain heights in blocks, indexed [x, y]; not modified.</param>
    /// <param name="cancellationToken">Token observed between heap pops.</param>
    /// <returns>The routing surface in routing units.</returns>
    public static int[,] BuildRoutingSurface(int[,] heights,
        CancellationToken cancellationToken = default)
    {
        var width = heights.GetLength(0);
        var height = heights.GetLength(1);
        var surface = new int[width, height];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                surface[x, y] = heights[x, y] * RoutingScale;
            }
        }

        Fill(surface, useEpsilon: true, cancellationToken);
        return surface;
    }

    /// <summary>
    ///     Fills depressions in the given height field in place so that every cell drains to the
    ///     border, with per-cell epsilon increments along the fill path for flat spills. The
    ///     epsilon lives only in the routing surface, never in the terrain map.
    /// </summary>
    /// <param name="heights">Height field indexed [x, y], updated in place.</param>
    /// <param name="cancellationToken">Token observed between heap pops.</param>
    public static void Fill(int[,] heights, CancellationToken cancellationToken = default)
    {
        Fill(heights, useEpsilon: true, cancellationToken);
    }

    /// <summary>
    ///     Fills depressions in the given height field in place, raising depressions exactly to
    ///     their sill level.
    /// </summary>
    /// <param name="heights">Height field indexed [x, y], updated in place.</param>
    /// <param name="useEpsilon">Whether to add epsilon increments along the fill path.</param>
    /// <param name="cancellationToken">Token observed between heap pops.</param>
    public static void Fill(int[,] heights, bool useEpsilon,
        CancellationToken cancellationToken = default)
    {
        var width = heights.GetLength(0);
        var height = heights.GetLength(1);
        var visited = new bool[width, height];
        var heap = new PriorityQueue<int, long>();

        var counter = 0;
        for (var x = 0; x < width; ++x)
        {
            counter = Push(heap, visited, heights, x, 0, counter);
            counter = Push(heap, visited, heights, x, height - 1, counter);
        }

        for (var y = 1; y < height - 1; ++y)
        {
            counter = Push(heap, visited, heights, 0, y, counter);
            counter = Push(heap, visited, heights, width - 1, y, counter);
        }

        while (heap.TryDequeue(out var flatIndex, out _))
        {
            // Check cancellation every 4096 pops: a large footprint floods most of the
            // map, so per-pop checks cost real time.
            if ((counter & 0xFFF) == 0) cancellationToken.ThrowIfCancellationRequested();

            var x = flatIndex % width;
            var y = flatIndex / width;
            var filled = heights[x, y];

            if (x > 0) counter = Flood(heap, visited, heights, x - 1, y, filled, useEpsilon, counter);
            if (x < width - 1) counter = Flood(heap, visited, heights, x + 1, y, filled, useEpsilon, counter);
            if (y > 0) counter = Flood(heap, visited, heights, x, y - 1, filled, useEpsilon, counter);
            if (y < height - 1) counter = Flood(heap, visited, heights, x, y + 1, filled, useEpsilon, counter);
        }
    }

    /// <summary>
    ///     Floods one neighbor of a popped cell, raising it to the spill level if needed.
    /// </summary>
    /// <param name="heap">Priority queue of discovered cells.</param>
    /// <param name="visited">Visited flags.</param>
    /// <param name="heights">Height field.</param>
    /// <param name="x">Neighbor X coordinate.</param>
    /// <param name="y">Neighbor Y coordinate.</param>
    /// <param name="filled">Filled height of the popped cell.</param>
    /// <param name="useEpsilon">Whether to add an epsilon increment over the popped cell.</param>
    /// <param name="counter">Insertion counter for deterministic heap ordering.</param>
    /// <returns>Updated insertion counter.</returns>
    private static int Flood(PriorityQueue<int, long> heap, bool[,] visited, int[,] heights,
        int x, int y, int filled, bool useEpsilon, int counter)
    {
        if (visited[x, y]) return counter;

        var spill = useEpsilon ? Math.Max(heights[x, y], filled + EpsilonOf(x, y))
            : Math.Max(heights[x, y], filled);
        heights[x, y] = spill;
        return Push(heap, visited, heights, x, y, counter);
    }

    /// <summary>
    ///     Computes the epsilon increment of a cell: 1 or 2, chosen by a deterministic hash of
    ///     the cell coordinates. The variation denies flat fills a uniform drainage gradient
    ///     whose steepest descents would otherwise produce dead-straight rivers of hundreds of
    ///     cells.
    /// </summary>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <returns>Epsilon increment in blocks.</returns>
    private static int EpsilonOf(int x, int y)
    {
        return 1 + (int)(SeedDerivation.SplitMix64((ulong)(uint)x << 32 | (uint)y) & 1);
    }

    /// <summary>
    ///     Pushes a cell onto the heap with a deterministic priority.
    /// </summary>
    /// <param name="heap">Priority queue of discovered cells.</param>
    /// <param name="visited">Visited flags.</param>
    /// <param name="heights">Height field.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <param name="counter">Insertion counter for deterministic heap ordering.</param>
    /// <returns>Updated insertion counter.</returns>
    private static int Push(PriorityQueue<int, long> heap, bool[,] visited, int[,] heights,
        int x, int y, int counter)
    {
        if (visited[x, y]) return counter;

        visited[x, y] = true;
        var width = heights.GetLength(0);
        heap.Enqueue(y * width + x, ((long)heights[x, y] << 32) | (uint)counter);
        return counter + 1;
    }
}
