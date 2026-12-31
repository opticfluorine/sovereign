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

using System.Collections.Generic;
using System.Threading;
using Sovereign.WorldGen.Terrain;

namespace Sovereign.WorldGen.Hydrology;

/// <summary>
///     Fills small closed depressions in the terrain surface to their spill height so that
///     pits below a configured cell count do not survive as dry basins.
/// </summary>
public static class PitFill
{
    /// <summary>
    ///     Raises every closed land depression of at most <paramref name="maxCells" /> cells to
    ///     its spill height. Depressions are defined as in lake extraction: 4-connected land
    ///     cells with sill minus height of at least one; a component that touches the ocean in
    ///     any of the eight directions is not closed and is left alone. Filling only raises
    ///     cells and leaves them flat at the spill height.
    /// </summary>
    /// <param name="map">Terrain map; heights are updated in place.</param>
    /// <param name="maxCells">Largest depression to fill, in cells; zero or less fills nothing.</param>
    /// <param name="cancellationToken">Token observed between rows.</param>
    /// <returns>Number of depressions filled.</returns>
    public static int Fill(TerrainMap map, int maxCells, CancellationToken cancellationToken = default)
    {
        if (maxCells <= 0) return 0;

        var width = map.Width;
        var height = map.Height;
        var heights = map.Heights;
        var sills = (int[,])heights.Clone();
        DepressionFill.Fill(sills, useEpsilon: false, cancellationToken);

        var component = new int[width, height];
        var sizes = new List<int> { 0 };
        var touchesOcean = new List<bool> { false };
        var componentCount = 0;
        var queue = new Queue<(int X, int Y)>();
        for (var y = 0; y < height; ++y)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < width; ++x)
            {
                if (component[x, y] != 0) continue;
                if (map.IsOcean[x, y]) continue;
                if (sills[x, y] - heights[x, y] < 1) continue;

                ++componentCount;
                sizes.Add(0);
                touchesOcean.Add(false);
                queue.Clear();
                queue.Enqueue((x, y));
                component[x, y] = componentCount;
                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();
                    ++sizes[componentCount];
                    for (var dy = -1; dy <= 1; ++dy)
                    {
                        for (var dx = -1; dx <= 1; ++dx)
                        {
                            if (dx == 0 && dy == 0) continue;
                            var nx = cx + dx;
                            var ny = cy + dy;
                            if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                            if (map.IsOcean[nx, ny])
                            {
                                touchesOcean[componentCount] = true;
                                continue;
                            }

                            if (dx != 0 && dy != 0) continue;
                            if (component[nx, ny] != 0) continue;
                            if (sills[nx, ny] - heights[nx, ny] < 1) continue;
                            component[nx, ny] = componentCount;
                            queue.Enqueue((nx, ny));
                        }
                    }
                }
            }
        }

        var filled = 0;
        for (var c = 1; c <= componentCount; ++c)
        {
            if (sizes[c] <= maxCells && !touchesOcean[c]) ++filled;
        }

        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var c = component[x, y];
                if (c == 0 || sizes[c] > maxCells || touchesOcean[c]) continue;
                heights[x, y] = sills[x, y];
            }
        }

        return filled;
    }
}
