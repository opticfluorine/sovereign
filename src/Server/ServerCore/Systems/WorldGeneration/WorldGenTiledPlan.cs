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
using Sovereign.WorldGen;

namespace Sovereign.ServerCore.Systems.WorldGeneration;

/// <summary>
///     One planned tile of a staged tiled world.
/// </summary>
public sealed class WorldGenStagedTile
{
    /// <summary>
    ///     World X coordinate of the tile's origin relative to the tiled world's origin.
    /// </summary>
    public required int OriginX { get; init; }

    /// <summary>
    ///     World Y coordinate of the tile's origin relative to the tiled world's origin.
    /// </summary>
    public required int OriginY { get; init; }

    /// <summary>
    ///     Tile footprint width in blocks.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    ///     Tile footprint height in blocks.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    ///     Name of the profile used to plan the tile.
    /// </summary>
    public required string ProfileName { get; init; }

    /// <summary>
    ///     Completed plan of the tile.
    /// </summary>
    public required WorldGenPlan Plan { get; init; }
}

/// <summary>
///     Staged tiled world: a seed, world extents, optional seam margin, and the set of
///     planned tiles. Tiles are disjoint by construction; overlapping adds are refused by
///     the plan runner except at an identical origin, which replaces the placed tile.
/// </summary>
public sealed class WorldGenTiledPlan
{
    /// <summary>
    ///     Guards the tile list; tiles are added from the plan job task and read from the
    ///     chat/system path.
    /// </summary>
    private readonly object tileLock = new();

    /// <summary>
    ///     Placed tiles, in placement order.
    /// </summary>
    private readonly List<WorldGenStagedTile> tiles = new();

    /// <summary>
    ///     Root seed shared by every tile of the world.
    /// </summary>
    public required ulong Seed { get; init; }

    /// <summary>
    ///     World X coordinate of the tiled world's origin in world space.
    /// </summary>
    public required int WorldOriginX { get; init; }

    /// <summary>
    ///     World Y coordinate of the tiled world's origin in world space.
    /// </summary>
    public required int WorldOriginY { get; init; }

    /// <summary>
    ///     World extent along X in blocks.
    /// </summary>
    public required int WorldWidth { get; init; }

    /// <summary>
    ///     World extent along Y in blocks.
    /// </summary>
    public required int WorldHeight { get; init; }

    /// <summary>
    ///     Whether the edge margin is applied at every tile's own edges, interior seams
    ///     included.
    /// </summary>
    public required bool EdgeMarginOnSeams { get; init; }

    /// <summary>
    ///     Returns a snapshot of the placed tiles.
    /// </summary>
    /// <returns>Placed tiles in placement order.</returns>
    public IReadOnlyList<WorldGenStagedTile> TilesSnapshot()
    {
        lock (tileLock)
        {
            return new List<WorldGenStagedTile>(tiles);
        }
    }

    /// <summary>
    ///     Returns the placed tile at the given relative origin, if any.
    /// </summary>
    /// <param name="originX">Relative X origin.</param>
    /// <param name="originY">Relative Y origin.</param>
    /// <returns>The tile, or null.</returns>
    public WorldGenStagedTile? FindAt(int originX, int originY)
    {
        lock (tileLock)
        {
            return tiles.FirstOrDefault(t => t.OriginX == originX && t.OriginY == originY);
        }
    }

    /// <summary>
    ///     Inserts a tile, replacing any tile already placed at the same relative origin.
    /// </summary>
    /// <param name="tile">Tile to insert.</param>
    /// <returns>The replaced tile, or null.</returns>
    public WorldGenStagedTile? Upsert(WorldGenStagedTile tile)
    {
        lock (tileLock)
        {
            var index = tiles.FindIndex(t => t.OriginX == tile.OriginX && t.OriginY == tile.OriginY);
            if (index < 0)
            {
                tiles.Add(tile);
                return null;
            }

            var replaced = tiles[index];
            tiles[index] = tile;
            return replaced;
        }
    }

    /// <summary>
    ///     Removes the tile at the given relative origin.
    /// </summary>
    /// <param name="originX">Relative X origin.</param>
    /// <param name="originY">Relative Y origin.</param>
    /// <param name="removed">The removed tile, when the method returns true.</param>
    /// <returns>true when a tile was removed, false otherwise.</returns>
    public bool Remove(int originX, int originY, out WorldGenStagedTile? removed)
    {
        lock (tileLock)
        {
            var index = tiles.FindIndex(t => t.OriginX == originX && t.OriginY == originY);
            if (index < 0)
            {
                removed = null;
                return false;
            }

            removed = tiles[index];
            tiles.RemoveAt(index);
            return true;
        }
    }

    /// <summary>
    ///     Computes the fraction of the world rectangle covered by placed tiles.
    /// </summary>
    /// <returns>Coverage in [0, 1]; overlapping tiles may push the raw sum past one.</returns>
    public double CoverageFraction()
    {
        var snapshot = TilesSnapshot();
        long covered = 0;
        foreach (var tile in snapshot)
        {
            covered += (long)tile.Width * tile.Height;
        }

        var total = (long)WorldWidth * WorldHeight;
        return total <= 0 ? 0 : Math.Min(1.0, (double)covered / total);
    }

    /// <summary>
    ///     Determines whether any two placed tiles overlap.
    /// </summary>
    /// <returns>true when an overlap exists (should not happen through the command path).</returns>
    public bool HasOverlap()
    {
        var snapshot = TilesSnapshot();
        for (var i = 0; i < snapshot.Count; ++i)
        {
            for (var j = i + 1; j < snapshot.Count; ++j)
            {
                if (Overlaps(snapshot[i], snapshot[j])) return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Computes the uncovered region of the world rectangle as maximal rectangles,
    ///     in coordinates relative to the tiled world's origin.
    /// </summary>
    /// <returns>Uncovered rectangles, ordered by Y then X.</returns>
    public IReadOnlyList<(int X, int Y, int Width, int Height)> UncoveredRectangles()
    {
        var snapshot = TilesSnapshot();
        var xEdges = new SortedSet<int> { 0, WorldWidth };
        var yEdges = new SortedSet<int> { 0, WorldHeight };
        foreach (var tile in snapshot)
        {
            xEdges.Add(Math.Clamp(tile.OriginX, 0, WorldWidth));
            xEdges.Add(Math.Clamp(tile.OriginX + tile.Width, 0, WorldWidth));
            yEdges.Add(Math.Clamp(tile.OriginY, 0, WorldHeight));
            yEdges.Add(Math.Clamp(tile.OriginY + tile.Height, 0, WorldHeight));
        }

        var xs = xEdges.ToArray();
        var ys = yEdges.ToArray();
        var nx = xs.Length - 1;
        var ny = ys.Length - 1;

        // Every cell between consecutive tile edges is either fully covered or fully
        // uncovered, because tile boundaries are all on the same edge grid.
        var uncovered = new bool[nx, ny];
        for (var i = 0; i < nx; ++i)
        {
            for (var j = 0; j < ny; ++j)
            {
                uncovered[i, j] = !snapshot.Any(t =>
                    xs[i] >= t.OriginX && xs[i] < t.OriginX + t.Width
                    && ys[j] >= t.OriginY && ys[j] < t.OriginY + t.Height);
            }
        }

        // Merge uncovered cells into maximal rectangles: horizontal runs per row band,
        // then vertical continuation while the run span is identical.
        var result = new List<(int X, int Y, int Width, int Height)>();
        var open = new Dictionary<(int X0, int X1), int>();
        for (var j = 0; j < ny; ++j)
        {
            var runs = new List<(int X0, int X1)>();
            var i = 0;
            while (i < nx)
            {
                if (!uncovered[i, j])
                {
                    ++i;
                    continue;
                }

                var start = i;
                while (i < nx && uncovered[i, j]) ++i;
                runs.Add((start, i));
            }

            var next = new Dictionary<(int X0, int X1), int>();
            foreach (var run in runs)
            {
                next[run] = open.TryGetValue(run, out var startY) ? startY : ys[j];
            }

            foreach (var (run, startY) in open)
            {
                if (next.ContainsKey(run)) continue;
                result.Add((xs[run.X0], startY, xs[run.X1] - xs[run.X0], ys[j] - startY));
            }

            open = next;
        }

        foreach (var (run, startY) in open)
        {
            result.Add((xs[run.X0], startY, xs[run.X1] - xs[run.X0], WorldHeight - startY));
        }

        result.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        return result;
    }

    /// <summary>
    ///     Determines whether two tiles' footprints intersect.
    /// </summary>
    /// <param name="a">First tile.</param>
    /// <param name="b">Second tile.</param>
    /// <returns>true when the tiles overlap by at least one cell.</returns>
    public static bool Overlaps(WorldGenStagedTile a, WorldGenStagedTile b)
    {
        return a.OriginX < b.OriginX + b.Width && b.OriginX < a.OriginX + a.Width
            && a.OriginY < b.OriginY + b.Height && b.OriginY < a.OriginY + a.Height;
    }
}
