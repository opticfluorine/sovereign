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
using Sovereign.WorldGen.Noise;

namespace Sovereign.WorldGen.Caves;

/// <summary>
///     Walk mechanics shared by the cave tubes: hillside entrance tubes and the wandering
///     paths between cave levels. Both meander with seeded 45-degree turns biased to
///     continue straight, carry a one-dimensional fBm ceiling profile over the arc length,
///     and end either on a cavern or in a blind pocket.
/// </summary>
internal static class CaveTubeWalk
{
    /// <summary>
    ///     Wavelength in cells of the ceiling-height profile along the tube's arc.
    /// </summary>
    public const float CeilingWavelength = 12f;

    /// <summary>
    ///     Octaves of the ceiling-height profile.
    /// </summary>
    public const int CeilingOctaves = 2;

    /// <summary>
    ///     Probability that a step keeps the current heading rather than turning, out of 16.
    /// </summary>
    public const int StraightStepsOutOf16 = 11;

    /// <summary>
    ///     Radius in cells of the blind-end pocket.
    /// </summary>
    public const int PocketRadius = 1;

    /// <summary>
    ///     Eight compass headings in clockwise order, starting east.
    /// </summary>
    public static readonly (int Dx, int Dy)[] Headings =
    {
        (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)
    };

    /// <summary>
    ///     Samples the ceiling height at a step along a tube: a one-dimensional fBm over
    ///     the arc length, mapped onto [2, 4] and rounded so the height changes in whole
    ///     blocks with smooth runs rather than per-cell jitter.
    /// </summary>
    /// <param name="noise">Ceiling-profile noise.</param>
    /// <param name="step">Step index along the tube.</param>
    /// <returns>Air height in blocks.</returns>
    public static int CeilingHeight(SeededNoise noise, int step)
    {
        var n = noise.Fbm(step, 0f, CeilingWavelength, CeilingOctaves);
        var t = Math.Clamp(n * 0.5f + 0.5f, 0f, 1f);
        return CaveEntranceTube.MinHeight
               + (int)MathF.Round(t * (CaveEntranceTube.MaxHeight - CaveEntranceTube.MinHeight));
    }

    /// <summary>
    ///     Draws the candidate turn order for one step: the seeded straight bias decides
    ///     whether straight comes first; the two side turns follow in seeded order. The
    ///     descent takes the first candidate that passes its own fit rules.
    /// </summary>
    /// <param name="pickStraight">Whether the straight candidate is tried first.</param>
    /// <param name="rng">Turn stream state.</param>
    /// <returns>Turn offsets in candidate order, always {0, -1, 1} as a set.</returns>
    public static IEnumerable<int> TurnOrder(bool pickStraight, ref ulong rng)
    {
        var firstSide = (int)(SeedDerivation.Next(ref rng) % 2) == 0 ? -1 : 1;
        var secondSide = -firstSide;
        return pickStraight
            ? new[] { 0, firstSide, secondSide }
            : new[] { firstSide, 0, secondSide };
    }

    /// <summary>
    ///     Chooses the plane-run heading: among the turn candidates whose next cell is
    ///     unvisited, the one with the most open cells within <see cref="SeekRadius" /> of
    ///     its target, ties broken by the seeded stream. Candidates whose target is
    ///     water-excluded are dropped; when all candidates are blocked, the current heading
    ///     stands and the caller's own break rules end the walk.
    /// </summary>
    /// <param name="heading">Current heading index.</param>
    /// <param name="cx">Current cell X coordinate.</param>
    /// <param name="cy">Current cell Y coordinate.</param>
    /// <param name="visited">Cells the walk has already carved.</param>
    /// <param name="level">Level map the walk is seeking a cavern on.</param>
    /// <param name="seekRadius">Neighborhood radius in cells scored per candidate.</param>
    /// <param name="rng">Tie-break stream state.</param>
    /// <returns>The chosen heading index.</returns>
    public static int SeekHeading(int heading, int cx, int cy,
        HashSet<(int X, int Y)> visited, CaveLevelMap level, int seekRadius, ref ulong rng)
    {
        var best = heading;
        var bestScore = -1;
        foreach (var turn in new[] { 0, -1, 1 })
        {
            var candidate = (heading + turn + Headings.Length) % Headings.Length;
            var nx = cx + Headings[candidate].Dx;
            var ny = cy + Headings[candidate].Dy;
            if (visited.Contains((nx, ny)) || level.WaterExcluded[nx, ny]) continue;

            var score = 0;
            for (var dy = -seekRadius; dy <= seekRadius; ++dy)
            {
                for (var dx = -seekRadius; dx <= seekRadius; ++dx)
                {
                    var sx = nx + dx;
                    var sy = ny + dy;
                    if (sx < 0 || sy < 0 || sx >= level.Width || sy >= level.Height) continue;
                    if (level.Open[sx, sy]) ++score;
                }
            }

            // Strictly better wins; a tie takes the seeded coin so near-equal scores do
            // not lock the walk into one compass direction across many tubes.
            if (score > bestScore
                || score == bestScore && (int)(SeedDerivation.Next(ref rng) % 2) == 0)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>
    ///     Extends a blind tube with a small pocket: extra cells beside the end cell at the
    ///     end floor, each with the maximum ceiling, so the tube ends in a room.
    /// </summary>
    /// <param name="cells">Tube cells, appended in place.</param>
    public static void CarvePocket(List<CaveTubeCell> cells)
    {
        var (ex, ey, ez) = (cells[^1].X, cells[^1].Y, cells[^1].FloorZ);
        var radius = PocketRadius;
        for (var dy = -radius; dy <= radius; ++dy)
        {
            for (var dx = -radius; dx <= radius; ++dx)
            {
                if (dx == 0 && dy == 0) continue;
                if (Math.Abs(dx) + Math.Abs(dy) > radius) continue;
                if (cells.Exists(c => c.X == ex + dx && c.Y == ey + dy)) continue;
                cells.Add(new CaveTubeCell
                {
                    X = ex + dx,
                    Y = ey + dy,
                    FloorZ = ez,
                    Height = CaveEntranceTube.MaxHeight
                });
            }
        }
    }
}
