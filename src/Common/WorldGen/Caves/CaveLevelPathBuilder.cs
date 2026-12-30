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
using Sovereign.WorldGen.Noise;

namespace Sovereign.WorldGen.Caves;

/// <summary>
///     Places the wandering paths that connect adjacent cave levels: one carved tube per
///     path, walked from an open cell of the upper level's floor with the same seeded
///     meander, steady one-block descent, and 2-4 block ceilings as a hillside cave
///     entrance, ending on the floor of an open cell of the lower level when the path
///     happens on one and blind otherwise. Paths are carved independently of the per-level
///     open mask so they cross Z freely; the assembler carves both.
/// </summary>
public sealed class CaveLevelPathBuilder
{
    /// <summary>
    ///     Minimum Chebyshev distance in cells between two path starts, so two paths do not
    ///     leave the same room.
    /// </summary>
    private const int MinPathSpacing = 16;

    /// <summary>
    ///     Cells between floor descents: the floor drops one block every
    ///     <c>[MinDescentRun, MaxDescentRun]</c> cells along the path.
    /// </summary>
    private const int MinDescentRun = 2;

    /// <summary>
    ///     See <see cref="MinDescentRun" />.
    /// </summary>
    private const int MaxDescentRun = 3;

    /// <summary>
    ///     Maximum steps of the descent phase for one level gap: a slow path (one block per
    ///     three cells) needs roughly this many steps for the 16-20 block gap between
    ///     adjacent levels, leaving a little budget in hand.
    /// </summary>
    private const int MaxDescentSteps = 96;

    /// <summary>
    ///     Neighborhood radius in cells the plane run scores when seeking porous rock. Larger
    ///     than the entrance tube's: the lower levels are sparser and fragmented, so nearby
    ///     open cells may lie outside a small window.
    /// </summary>
    private const int PathSeekRadius = 16;

    /// <summary>
    ///     Steps a path may run on the lower level's floor plane after its descent ends,
    ///     hunting for a cavern contact. Sized for the sparse, fragmented lower levels: the
    ///     open mask is broken into isolated pockets separated by long solid stretches, so
    ///     the hunt may have to walk a hundred cells or more to find one.
    /// </summary>
    private const int MaxPlaneRunSteps = 192;

    /// <summary>
    ///     Builds the wandering paths: for each adjacent level pair, starts at open cells of
    ///     the upper level in seeded shuffle order and walks a tube down to the lower level.
    /// </summary>
    /// <param name="levels">Per-level carved maps, ordered from top to bottom.</param>
    /// <param name="options">Cave generation options.</param>
    /// <param name="seed">Sub-seed for path placement.</param>
    /// <returns>Placed paths, in placement order.</returns>
    public List<CaveLevelPath> Build(IReadOnlyList<CaveLevelMap> levels, CaveOptions options,
        ulong seed)
    {
        var paths = new List<CaveLevelPath>();
        if (options.PathsPerLevelPair <= 0) return paths;

        // Path starts seen on every level, used for the spacing check.
        var starts = new List<(int X, int Y)>();

        for (var upper = 0; upper + 1 < levels.Count; ++upper)
        {
            var upperMap = levels[upper];
            var lowerMap = levels[upper + 1];
            var pairSeed = SeedDerivation.DeriveSubSeed(seed, $"Pair{upper}");

            var state = SeedDerivation.DeriveSubSeed(pairSeed, "Sites");
            var sites = OpenSites(upperMap);
            if (sites.Count == 0) continue;
            Shuffle(sites, ref state);

            var noise = new SeededNoise(SeedDerivation.DeriveSubSeed(pairSeed, "Ceiling"));
            var placed = 0;
            foreach (var (x, y) in sites)
            {
                if (placed >= options.PathsPerLevelPair) break;
                if (starts.Any(p => Math.Max(Math.Abs(p.X - x), Math.Abs(p.Y - y))
                                    < MinPathSpacing))
                {
                    continue;
                }

                var heading = (int)(SeedDerivation.Next(ref state)
                                    % (ulong)CaveTubeWalk.Headings.Length);
                var path = WalkPath(upper, x, y, heading, upperMap, lowerMap, noise,
                    SeedDerivation.DeriveSubSeed(pairSeed, $"Path{placed}"));
                if (path.Cells.Count < MinDescentRun) continue;

                paths.Add(path);
                starts.Add((x, y));
                ++placed;
            }
        }

        return paths;
    }

    /// <summary>
    ///     Walks one path from an open cell of the upper level: heading meanders by seeded
    ///     45-degree turns biased to continue straight, the floor drops one block every few
    ///     cells, and the ceiling height follows the shared one-dimensional fBm over the
    ///     arc length. The walk ends when a cell stands on the floor of an open cell of the
    ///     lower level; failing that, the path skims the lower level's floor field, greedy
    ///     toward porous rock, hunting for one, and the descent cap and the plane-run budget
    ///     ending before that leave a blind end.
    /// </summary>
    /// <param name="upper">Upper level index.</param>
    /// <param name="x">Start cell X coordinate, open on the upper level.</param>
    /// <param name="y">Start cell Y coordinate, open on the upper level.</param>
    /// <param name="heading">Initial heading index.</param>
    /// <param name="upperMap">Upper level's carved map.</param>
    /// <param name="lowerMap">Lower level's carved map.</param>
    /// <param name="noise">Ceiling-profile noise, shared across paths.</param>
    /// <param name="seed">Sub-seed of this path's meander.</param>
    /// <returns>The walked path.</returns>
    private CaveLevelPath WalkPath(int upper, int x, int y, int heading,
        CaveLevelMap upperMap, CaveLevelMap lowerMap, SeededNoise noise, ulong seed)
    {
        var width = upperMap.Width;
        var height = upperMap.Height;
        var initialHeading = heading;
        var startFloorZ = upperMap.FloorZ[x, y];
        var floorZ = startFloorZ;
        var cells = new List<CaveTubeCell>();
        var visited = new HashSet<(int X, int Y)> { (x, y) };
        var rng = seed;
        var reaches = false;
        var (cx, cy) = (x, y);
        var run = MinDescentRun + (int)(SeedDerivation.Next(ref rng)
                                        % (ulong)(MaxDescentRun - MinDescentRun + 1));
        var atFloor = false;

        // Descent phase: meander down through the rock between the two levels. One
        // descent budget per step: the floor falls at most one block per cell. The
        // descent aims at the lower level's local floor field, not a fixed plane, so a
        // path lands on the cavern floor of the region it is in.
        for (var step = 0; step < MaxDescentSteps; ++step)
        {
            cells.Add(new CaveTubeCell
            {
                X = cx,
                Y = cy,
                FloorZ = floorZ,
                Height = CaveTubeWalk.CeilingHeight(noise, step)
            });

            if (StandsOnCavern(cells[^1], lowerMap))
            {
                reaches = true;
                break;
            }

            if (floorZ <= lowerMap.FloorZ[cx, cy])
            {
                atFloor = true;
                break;
            }

            var pickStraight = (int)(SeedDerivation.Next(ref rng) % 16)
                               < CaveTubeWalk.StraightStepsOutOf16;
            var bestTurn = 0;
            var found = false;
            foreach (var turn in CaveTubeWalk.TurnOrder(pickStraight, ref rng))
            {
                var candidate = (heading + turn + CaveTubeWalk.Headings.Length)
                                % CaveTubeWalk.Headings.Length;
                var tx = cx + CaveTubeWalk.Headings[candidate].Dx;
                var ty = cy + CaveTubeWalk.Headings[candidate].Dy;
                if (tx < 1 || ty < 1 || tx >= width - 1 || ty >= height - 1) continue;
                if (upperMap.WaterExcluded[tx, ty] || lowerMap.WaterExcluded[tx, ty]) continue;
                if (visited.Contains((tx, ty))) continue;

                bestTurn = turn;
                found = true;
                break;
            }

            if (!found) break;
            heading = (heading + bestTurn + CaveTubeWalk.Headings.Length)
                      % CaveTubeWalk.Headings.Length;
            var (dx, dy) = CaveTubeWalk.Headings[heading];
            var (nx, ny) = (cx + dx, cy + dy);

            visited.Add((nx, ny));
            if (--run <= 0)
            {
                --floorZ;
                run = MinDescentRun + (int)(SeedDerivation.Next(ref rng)
                                            % (ulong)(MaxDescentRun - MinDescentRun + 1));
            }

            (cx, cy) = (nx, ny);
        }

        // Plane phase: the path has reached the lower level's local floor and skims along
        // the floor field, hunting for an open cavern cell. The run is greedy on the lower
        // level's open mask: among the unvisited turn candidates it prefers the heading
        // with the most open cells in the neighborhood. The floor follows the field, one
        // block at most per cell, so the tunnel keeps to the cavern floor even where the
        // field rises and falls under it. Full ceiling height so the air column overlaps
        // the cavern band.
        if (atFloor)
        {
            for (var step = 0; step < MaxPlaneRunSteps; ++step)
            {
                heading = CaveTubeWalk.SeekHeading(heading, cx, cy, visited, lowerMap,
                    PathSeekRadius, ref rng);

                var (dx, dy) = CaveTubeWalk.Headings[heading];
                var (nx, ny) = (cx + dx, cy + dy);
                if (nx < 1 || ny < 1 || nx >= width - 1 || ny >= height - 1) break;
                if (visited.Contains((nx, ny))) break;
                if (upperMap.WaterExcluded[nx, ny] || lowerMap.WaterExcluded[nx, ny]) break;

                floorZ = Math.Clamp(lowerMap.FloorZ[nx, ny], floorZ - 1, floorZ + 1);
                cells.Add(new CaveTubeCell
                {
                    X = nx,
                    Y = ny,
                    FloorZ = floorZ,
                    Height = CaveEntranceTube.MaxHeight
                });
                visited.Add((nx, ny));

                if (StandsOnCavern(cells[^1], lowerMap))
                {
                    reaches = true;
                    break;
                }

                (cx, cy) = (nx, ny);
            }
        }

        if (!reaches && cells.Count > 0)
        {
            CaveTubeWalk.CarvePocket(cells);
        }

        return new CaveLevelPath
        {
            UpperLevel = upper,
            LowerLevel = upper + 1,
            StartX = x,
            StartY = y,
            StartFloorZ = startFloorZ,
            HeadingX = CaveTubeWalk.Headings[initialHeading].Dx,
            HeadingY = CaveTubeWalk.Headings[initialHeading].Dy,
            Cells = cells,
            ReachesLowerLevel = reaches
        };
    }

    /// <summary>
    ///     Determines whether a path cell's air column stands on an open cell of the level:
    ///     the path's floor is at or below the cavern's local floor and its air column
    ///     overlaps the cavern's carved band. Where the tunnel crosses open air of the
    ///     cavern above its floor it runs inside the cavern and is not yet home.
    /// </summary>
    /// <param name="cell">Path cell.</param>
    /// <param name="level">Level map.</param>
    /// <returns>true if the path has reached the level's floor.</returns>
    private static bool StandsOnCavern(CaveTubeCell cell, CaveLevelMap level)
    {
        if (!level.Open[cell.X, cell.Y]) return false;
        var lf = level.FloorZ[cell.X, cell.Y];
        return cell.FloorZ <= lf && lf + 1 <= cell.FloorZ + cell.Height;
    }

    /// <summary>
    ///     Enumerates every open cell of the upper level: the candidate path starts.
    /// </summary>
    /// <param name="level">Level map.</param>
    /// <returns>Open cell coordinates.</returns>
    private static List<(int X, int Y)> OpenSites(CaveLevelMap level)
    {
        var sites = new List<(int X, int Y)>();
        for (var y = 1; y < level.Height - 1; ++y)
        {
            for (var x = 1; x < level.Width - 1; ++x)
            {
                if (level.Open[x, y]) sites.Add((x, y));
            }
        }

        return sites;
    }

    /// <summary>
    ///     Fisher-Yates shuffle of the site list on the given stream: deterministic,
    ///     unbiased ordering.
    /// </summary>
    /// <param name="sites">Sites, shuffled in place.</param>
    /// <param name="state">Jitter stream state.</param>
    private static void Shuffle(List<(int X, int Y)> sites, ref ulong state)
    {
        for (var i = sites.Count - 1; i > 0; --i)
        {
            var j = (int)(SeedDerivation.Next(ref state) % (ulong)(i + 1));
            (sites[i], sites[j]) = (sites[j], sites[i]);
        }
    }
}
