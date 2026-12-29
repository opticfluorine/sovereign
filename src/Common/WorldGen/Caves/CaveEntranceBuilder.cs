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
using Sovereign.WorldGen.Biomes;
using Sovereign.WorldGen.Noise;
using Sovereign.WorldGen.Terrain;

namespace Sovereign.WorldGen.Caves;

/// <summary>
///     Places hillside cave entrances: one carved tube per entrance, walked from a
///     qualifying hillside face downhill into the rock with a seeded meander and a
///     steady descent, ending inside a cavern of the shallowest level when the path
///     happens on one and blind otherwise. Tubes are carved independently of the
///     per-level open mask so they cross Z freely; the assembler carves both.
/// </summary>
public sealed class CaveEntranceBuilder
{
    /// <summary>
    ///     Surface drop in blocks, measured over <see cref="FaceStepCells" /> cells on one
    ///     axis, that qualifies a cell as a hillside face. Measured on the shipped default
    ///     profile at 2048: 14,101 cells qualify after the biome and water filters, with
    ///     a median 2-3 block drop over the next 6 cells downhill (a 1:2 to 1:3 slope).
    /// </summary>
    private const int FaceDropBlocks = 4;

    /// <summary>
    ///     Half-length in cells of the surface difference that measures a hillside face.
    /// </summary>
    private const int FaceStepCells = 4;

    /// <summary>
    ///     Minimum Chebyshev distance in cells between two entrance sites, so two
    ///     entrances do not share one hillside.
    /// </summary>
    private const int MinEntranceSpacing = 48;

    /// <summary>
    ///     Depth in blocks of the entrance floor below the surface at the face cell:
    ///     the player walks in under a two-block lip, not down a shaft.
    /// </summary>
    private const int EntranceFloorDepth = 2;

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
    ///     Maximum steps of the descent phase, so a tube from any qualifying face has
    ///     budget left to run on the level plane afterward. A slow tube (one block per
    ///     three cells) from the highest qualifying face needs roughly this many steps
    ///     to reach the shallowest level's floor.
    /// </summary>
    private const int MaxDescentSteps = 150;

    /// <summary>
    ///     Steps a tube may run on the level plane after its descent ends, hunting for a
    ///     cavern contact. Sized so the expected run crosses an open cell at the shipped
    ///     porosity (0.28): a 30-cell run misses a 28%-open plane with probability
    ///     0.72^30 &lt; 2%.
    /// </summary>
    private const int MaxPlaneRunSteps = 32;

    /// <summary>
    ///     Wavelength in cells of the ceiling-height profile along the tube's arc.
    /// </summary>
    private const float CeilingWavelength = 12f;

    /// <summary>
    ///     Octaves of the ceiling-height profile.
    /// </summary>
    private const int CeilingOctaves = 2;

    /// <summary>
    ///     Probability that a step keeps the current heading rather than turning.
    /// </summary>
    private const int StraightStepsOutOf16 = 11;

    /// <summary>
    ///     Maximum heading change per step, in 45-degree increments.
    /// </summary>
    private const int MaxTurnEighths = 1;

    /// <summary>
    ///     Bank exclusion radius in cells around rivers, lakes, banks, and ocean, matching
    ///     <see cref="CaveLevelGenerator" />'s water exclusion.
    /// </summary>
    private const int WaterBankRadius = 4;

    /// <summary>
    ///     Radius in cells of the blind-end pocket.
    /// </summary>
    private const int PocketRadius = 1;

    /// <summary>
    ///     Roof thickness in blocks the tube reaches at depth: every interior stretch
    ///     keeps at least this much rock between the ceiling and the surface.
    /// </summary>
    private const int RoofMinBlocks = 2;

    /// <summary>
    ///     Cells of travel per block of roof gained on the entrance ramp: the tube is
    ///     open at the face and reaches the full roof depth after this many cells times
    ///     <see cref="RoofMinBlocks" />.
    /// </summary>
    private const int RoofRampCells = 4;

    /// <summary>
    ///     Neighborhood radius in cells the plane run scores when seeking porous rock.
    /// </summary>
    private const int SeekRadius = 6;

    /// <summary>
    ///     Eight compass headings in clockwise order, starting east.
    /// </summary>
    private static readonly (int Dx, int Dy)[] Headings =
    {
        (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)
    };

    /// <summary>
    ///     Builds the entrance tubes for the shallowest cave level.
    /// </summary>
    /// <param name="level">Shallowest level's carved map.</param>
    /// <param name="terrain">Terrain map with heights and water flags populated.</param>
    /// <param name="biomes">Classified biome map, or null when biomes are not configured.</param>
    /// <param name="options">Cave generation options.</param>
    /// <param name="seed">Sub-seed for entrance placement.</param>
    /// <returns>The placed entrance tubes, in placement order.</returns>
    public List<CaveEntranceTube> Build(CaveLevelMap level, TerrainMap terrain, BiomeMap? biomes,
        CaveOptions options, ulong seed)
    {
        var tubes = new List<CaveEntranceTube>();
        if (options.SurfaceEntrances <= 0) return tubes;

        var waterClear = BuildNearWaterMask(terrain);
        var noise = new SeededNoise(SeedDerivation.DeriveSubSeed(seed, "Ceiling"));

        // Enumerate every qualifying face cell, in seeded shuffle order. A full scan is
        // required because the face rule is selective: on the shipped default profile at
        // 2048, ~14k of 4M cells qualify, so a 64-block site grid samples ~3 faces and
        // would starve the placement.
        var state = SeedDerivation.DeriveSubSeed(seed, "Sites");
        var sites = FaceSites(terrain);
        Shuffle(sites, ref state);
        var placed = new List<(int X, int Y)>();

        foreach (var (x, y) in sites)
        {
            if (tubes.Count >= options.SurfaceEntrances) break;
            if (FaceDirection(terrain, x, y) is not { } heading) continue;
            var (faceDx, faceDy) = Headings[heading];
            if (!SiteClear(terrain, biomes, options, x, y, faceDx, faceDy)) continue;
            if (placed.Any(p => Math.Max(Math.Abs(p.X - x), Math.Abs(p.Y - y)) < MinEntranceSpacing))
            {
                continue;
            }

            var tube = WalkTube(x, y, heading, level, terrain, waterClear, noise,
                SeedDerivation.DeriveSubSeed(seed, $"Tube{tubes.Count}"));
            if (tube.Cells.Count < MinDescentRun) continue;
            tubes.Add(tube);
            placed.Add((x, y));
        }

        return tubes;
    }

    /// <summary>
    ///     Enumerates every cell that passes the hillside-face geometry rule.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <returns>Face cell coordinates.</returns>
    private static List<(int X, int Y)> FaceSites(TerrainMap terrain)
    {
        var sites = new List<(int X, int Y)>();
        for (var y = FaceStepCells + 1; y < terrain.Height - FaceStepCells - 1; ++y)
        {
            for (var x = FaceStepCells + 1; x < terrain.Width - FaceStepCells - 1; ++x)
            {
                if (terrain.IsOcean[x, y]) continue;
                if (FaceDirection(terrain, x, y) is not null) sites.Add((x, y));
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

    /// <summary>
    ///     Walks one entrance tube from the face cell: heading meanders by seeded
    ///     45-degree turns biased to continue straight, the floor drops one block every
    ///     few cells, and the ceiling height follows a one-dimensional fBm over the arc
    ///     length. The walk stops at the first cell that is open on the level (cavern),
    ///     at the length cap, or when the next cell would violate the water rule or the
    ///     level floor; the last case and the cap end blind.
    /// </summary>
    /// <param name="x">Face cell X coordinate.</param>
    /// <param name="y">Face cell Y coordinate.</param>
    /// <param name="heading">Downhill heading as a heading index.</param>
    /// <param name="level">Shallowest level's carved map.</param>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="waterClear">Per-cell: true where no water lies within the bank radius.</param>
    /// <param name="noise">Ceiling-profile noise, shared across tubes.</param>
    /// <param name="seed">Sub-seed of this tube's meander.</param>
    /// <returns>The walked tube.</returns>
    private CaveEntranceTube WalkTube(int x, int y, int heading, CaveLevelMap level,
        TerrainMap terrain, bool[,] waterClear, SeededNoise noise, ulong seed)
    {
        var faceHeading = heading;
        var surfaceZ = terrain.Heights[x, y];
        var floorZ = surfaceZ - EntranceFloorDepth;
        var cells = new List<CaveEntranceCell>();
        var visited = new HashSet<(int X, int Y)> { (x, y) };
        var rng = seed;
        var reaches = false;
        var (cx, cy) = (x, y);
        var run = MinDescentRun + (int)(SeedDerivation.Next(ref rng) % (ulong)(MaxDescentRun - MinDescentRun + 1));
        var terminalFloor = level.BaseFloorZ - 1;

        // Descent phase: meander downhill to the terminal floor. One descent budget per
        // step: the floor falls at most one block per cell, whether the schedule says so
        // or the terrain pulls it. The ceiling is the fBm profile clamped to the space
        // the roof gradient leaves: open at the face (the walk-in lip), thickening with
        // travel. When no neighbor offers that space, the walk ends blind.
        for (var step = 0; step < MaxDescentSteps; ++step)
        {
            var surfaceHere = terrain.Heights[cx, cy];
            var roofBlocks = Math.Min(RoofMinBlocks, step / RoofRampCells);
            var maxCeiling = surfaceHere - roofBlocks - floorZ;
            if (maxCeiling < CaveEntranceTube.MinHeight) break;
            var height = Math.Clamp(CeilingHeight(noise, step),
                CaveEntranceTube.MinHeight, Math.Min(maxCeiling, CaveEntranceTube.MaxHeight));
            cells.Add(new CaveEntranceCell { X = cx, Y = cy, FloorZ = floorZ, Height = height });

            if (floorZ <= terminalFloor) break;

            // Choose the next cell among the turn candidates, seeded straight bias: the
            // first candidate that can host the tube without breaching wins. Hosting the
            // tube means the ceiling fits at MinHeight under the roof gradient, and the
            // floor falls at most one block to get there.
            var nextRoof = Math.Min(RoofMinBlocks, (step + 1) / RoofRampCells);
            var pickStraight = (int)(SeedDerivation.Next(ref rng) % 16) < StraightStepsOutOf16;
            var bestTurn = 0;
            var bestDrop = 0;
            var found = false;
            foreach (var turn in TurnOrder(pickStraight, ref rng))
            {
                var candidate = (heading + turn + Headings.Length) % Headings.Length;
                var tx = cx + Headings[candidate].Dx;
                var ty = cy + Headings[candidate].Dy;
                if (tx < 1 || ty < 1 || tx >= terrain.Width - 1 || ty >= terrain.Height - 1) continue;
                if (!waterClear[tx, ty] || level.WaterExcluded[tx, ty]) continue;
                if (visited.Contains((tx, ty))) continue;

                var fit = terrain.Heights[tx, ty] - nextRoof - CaveEntranceTube.MinHeight;
                if (fit > floorZ) fit = floorZ; // spare space: take it, no rise
                var drop = floorZ - fit;
                if (drop > 1) continue; // would need to fall more than one block this step

                bestTurn = turn;
                bestDrop = drop;
                found = true;
                break;
            }

            if (!found) break;
            floorZ -= bestDrop;
            if (bestDrop > 0)
            {
                run = MinDescentRun + (int)(SeedDerivation.Next(ref rng)
                    % (ulong)(MaxDescentRun - MinDescentRun + 1));
            }

            heading = (heading + bestTurn + Headings.Length) % Headings.Length;
            var (dx, dy) = Headings[heading];
            var (nx, ny) = (cx + dx, cy + dy);

            visited.Add((nx, ny));
            if (--run <= 0)
            {
                --floorZ;
                run = MinDescentRun + (int)(SeedDerivation.Next(ref rng) % (ulong)(MaxDescentRun - MinDescentRun + 1));
            }

            (cx, cy) = (nx, ny);
        }

        // Plane phase: the tube has reached base level and runs level, hunting for a
        // cavern the way an erosion tunnel meets base level. The run is greedy on the
        // level's open mask: among the unvisited turn candidates it prefers the heading
        // with the most open cells in the neighborhood, so the tunnel works toward
        // porous rock instead of wandering solid rock. Full ceiling height so the air
        // column overlaps the cavern's band.
        if (floorZ <= terminalFloor)
        {
            for (var step = 0; step < MaxPlaneRunSteps; ++step)
            {
                heading = SeekHeading(heading, cx, cy, visited, level, ref rng);

                var (dx, dy) = Headings[heading];
                var (nx, ny) = (cx + dx, cy + dy);
                if (nx < 1 || ny < 1 || nx >= terrain.Width - 1 || ny >= terrain.Height - 1) break;
                if (!waterClear[nx, ny] || level.WaterExcluded[nx, ny]) break;
                if (terrain.Heights[nx, ny] - CaveEntranceTube.MaxHeight - 1 < floorZ) break;

                cells.Add(new CaveEntranceCell
                {
                    X = nx,
                    Y = ny,
                    FloorZ = floorZ,
                    Height = CaveEntranceTube.MaxHeight
                });
                visited.Add((nx, ny));

                // Cavern contact with a solid tube floor: the tube's floor sits at or
                // below the cavern's local floor and its air overlaps the cavern's
                // carved band, so the join never floats over cavern air.
                var localFloor = level.FloorZ[nx, ny];
                if (level.Open[nx, ny]
                    && floorZ <= localFloor
                    && localFloor + 1 <= floorZ + CaveEntranceTube.MaxHeight)
                {
                    reaches = true;
                    break;
                }

                (cx, cy) = (nx, ny);
            }
        }

        // Join leveling: a tube cell that sits on an open cavern cell must not float
        // over cavern air. Clamp its floor to the cavern's local floor (down, never
        // up), so the tube's floor block merges into the cavern floor and the last
        // stretch of tunnel is a real descent into the room. Cells already at or below
        // the cavern floor need no clamp but do not end the walk — the contact cell can
        // sit below the cavern floor while the cells behind it still float.
        for (var i = 0; i < cells.Count; ++i)
        {
            var c = cells[i];
            var lf = level.FloorZ[c.X, c.Y];
            if (!level.Open[c.X, c.Y] || c.FloorZ > lf + level.CarveHeight[c.X, c.Y]
                || c.FloorZ <= lf) continue;
            // A tube cell whose air column overlaps the cavern's carve band, but whose
            // floor block lies inside that band, would float over cavern air: clamp the
            // floor to the cavern's local floor (down, never up), merging the tunnel
            // floor into the cavern floor. Cells far above the cavern band are left
            // alone: the tube there is a separate passage over the room.
            cells[i] = new CaveEntranceCell
            {
                X = c.X,
                Y = c.Y,
                FloorZ = lf,
                Height = CaveEntranceTube.MaxHeight
            };
        }

        if (!reaches && cells.Count > 0)
        {
            CarvePocket(cells);
        }

        return new CaveEntranceTube
        {
            EntranceX = x,
            EntranceY = y,
            SurfaceZ = surfaceZ,
            HeadingX = Headings[faceHeading].Dx,
            HeadingY = Headings[faceHeading].Dy,
            Cells = cells,
            ReachesCavern = reaches
        };
    }

    /// <summary>
    ///     Draws the candidate turn order for one step: the seeded straight bias decides
    ///     whether straight comes first; the two side turns follow in seeded order. The
    ///     descent takes the first candidate that passes its own fit rules.
    /// </summary>
    /// <param name="pickStraight">Whether the straight candidate is tried first.</param>
    /// <param name="rng">Turn stream state.</param>
    /// <returns>Turn offsets in candidate order, always {0, -1, 1} as a set.</returns>
    private static IEnumerable<int> TurnOrder(bool pickStraight, ref ulong rng)
    {
        var firstSide = (int)(SeedDerivation.Next(ref rng) % 2) == 0 ? -1 : 1;
        var secondSide = -firstSide;
        return pickStraight
            ? new[] { 0, firstSide, secondSide }
            : new[] { firstSide, 0, secondSide };
    }

    /// <summary>
    ///     Chooses the plane-run heading: among the turn candidates whose next cell is
    ///     unvisited, the one with the most open cells within <see cref="SeekRadius" />
    ///     of its target, ties broken by the seeded stream. Candidates whose target is
    ///     water-excluded are dropped; when all candidates are blocked, the current
    ///     heading stands and the caller's own break rules end the walk.
    /// </summary>
    /// <param name="heading">Current heading index.</param>
    /// <param name="cx">Current cell X coordinate.</param>
    /// <param name="cy">Current cell Y coordinate.</param>
    /// <param name="visited">Cells the walk has already carved.</param>
    /// <param name="level">Shallowest level's carved map.</param>
    /// <param name="rng">Tie-break stream state.</param>
    /// <returns>The chosen heading index.</returns>
    private static int SeekHeading(int heading, int cx, int cy,
        HashSet<(int X, int Y)> visited, CaveLevelMap level, ref ulong rng)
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
            for (var dy = -SeekRadius; dy <= SeekRadius; ++dy)
            {
                for (var dx = -SeekRadius; dx <= SeekRadius; ++dx)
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
    ///     Extends a blind tube with a small pocket: extra cells beside the end cell at
    ///     the end floor, each with the maximum ceiling, so the tube ends in a room.
    /// </summary>
    /// <param name="cells">Tube cells, appended in place.</param>
    private static void CarvePocket(List<CaveEntranceCell> cells)
    {
        var (ex, ey, ez) = (cells[^1].X, cells[^1].Y, cells[^1].FloorZ);
        var radius = PocketRadius;
        for (var dy = -radius; dy <= radius; ++dy)
        {
            for (var dx = -radius; dx <= radius; ++dx)
            {
                if (dx == 0 && dy == 0) continue;
                if (Math.Abs(dx) + Math.Abs(dy) > radius) continue;
                if (cells.Any(c => c.X == ex + dx && c.Y == ey + dy)) continue;
                cells.Add(new CaveEntranceCell
                {
                    X = ex + dx,
                    Y = ey + dy,
                    FloorZ = ez,
                    Height = CaveEntranceTube.MaxHeight
                });
            }
        }
    }

    /// <summary>
    ///     Samples the ceiling height at a step along the tube: a one-dimensional fBm over
    ///     the arc length, mapped onto [2, 4] and rounded so the height changes in whole
    ///     blocks with smooth runs rather than per-cell jitter.
    /// </summary>
    /// <param name="noise">Ceiling-profile noise.</param>
    /// <param name="step">Step index along the tube.</param>
    /// <returns>Air height in blocks.</returns>
    private static int CeilingHeight(SeededNoise noise, int step)
    {
        var n = noise.Fbm(step, 0f, CeilingWavelength, CeilingOctaves);
        var t = Math.Clamp(n * 0.5f + 0.5f, 0f, 1f);
        return CaveEntranceTube.MinHeight
               + (int)MathF.Round(t * (CaveEntranceTube.MaxHeight - CaveEntranceTube.MinHeight));
    }

    /// <summary>
    ///     Determines the downhill heading of a hillside face at the cell, or null when
    ///     the cell is not a face: the surface must fall at least <see cref="FaceDropBlocks" />
    ///     blocks over <see cref="FaceStepCells" /> cells on one axis, and must not step
    ///     more than one block per cell along that span, so the face is a slope a player
    ///     walks down rather than a cliff.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <returns>Downhill heading index, or null.</returns>
    private static int? FaceDirection(TerrainMap terrain, int x, int y)
    {
        var h = terrain.Heights;
        int? best = null;
        var bestDrop = FaceDropBlocks - 1;

        void Consider(int axisDx, int axisDy, int headingIndex)
        {
            // Walk the span from uphill to downhill; any single step larger than one
            // block is a cliff, not a face.
            var drop = h[x - axisDx * FaceStepCells, y - axisDy * FaceStepCells]
                       - h[x + axisDx * FaceStepCells, y + axisDy * FaceStepCells];
            if (drop <= bestDrop) return;
            for (var k = -FaceStepCells; k < FaceStepCells; ++k)
            {
                var step = h[x + axisDx * k, y + axisDy * k]
                           - h[x + axisDx * (k + 1), y + axisDy * (k + 1)];
                if (step > 1) return;
            }

            bestDrop = drop;
            best = headingIndex;
        }

        Consider(1, 0, 0);
        Consider(-1, 0, 4);
        Consider(0, 1, 2);
        Consider(0, -1, 6);
        return best;
    }

    /// <summary>
    ///     Determines whether the entrance site passes the non-geometric validity rules:
    ///     land, not beach or snowcap (also one cell uphill, where the face's lip sits),
    ///     and no water within the profile's mouth land distance.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="biomes">Classified biome map, or null.</param>
    /// <param name="options">Cave options.</param>
    /// <param name="x">Cell X coordinate.</param>
    /// <param name="y">Cell Y coordinate.</param>
    /// <param name="faceDx">Downhill face direction X.</param>
    /// <param name="faceDy">Downhill face direction Y.</param>
    /// <returns>true if the site is valid.</returns>
    private static bool SiteClear(TerrainMap terrain, BiomeMap? biomes, CaveOptions options,
        int x, int y, int faceDx, int faceDy)
    {
        if (terrain.IsOcean[x, y]) return false;
        if (HasWaterWithin(terrain, x, y, options.MouthMinLandDistance)) return false;
        // The uphill lip must be at least as high as the face cell: a dip behind the
        // face makes the carved mouth read as a pit in flat ground instead of an
        // opening in a hillside.
        if (terrain.Heights[x - faceDx, y - faceDy] < terrain.Heights[x, y]) return false;
        if (biomes is null) return true;
        return biomes.Biome[x, y] is not (BiomeId.Beach or BiomeId.Snowcap)
               && biomes.Biome[x - faceDx, y - faceDy] is not (BiomeId.Beach or BiomeId.Snowcap);
    }

    /// <summary>
    ///     Determines whether any water, bank, river, or ocean cell lies within the given
    ///     Chebyshev distance of the site.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <param name="x">Site X coordinate.</param>
    /// <param name="y">Site Y coordinate.</param>
    /// <param name="distance">Exclusion radius in cells.</param>
    /// <returns>true if water is within the radius.</returns>
    private static bool HasWaterWithin(TerrainMap terrain, int x, int y, int distance)
    {
        var minX = Math.Max(x - distance, 0);
        var minY = Math.Max(y - distance, 0);
        var maxX = Math.Min(x + distance, terrain.Width - 1);
        var maxY = Math.Min(y + distance, terrain.Height - 1);
        for (var cy = minY; cy <= maxY; ++cy)
        {
            for (var cx = minX; cx <= maxX; ++cx)
            {
                if (terrain.IsRiver[cx, cy] || terrain.IsLake[cx, cy] || terrain.IsBank[cx, cy]
                    || terrain.IsOcean[cx, cy])
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Builds the near-water mask: water cells dilated by the bank radius.
    /// </summary>
    /// <param name="terrain">Terrain map.</param>
    /// <returns>True where carving is water-clear.</returns>
    private static bool[,] BuildNearWaterMask(TerrainMap terrain)
    {
        var width = terrain.Width;
        var height = terrain.Height;
        var blocked = new bool[width, height];
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                blocked[x, y] = terrain.IsRiver[x, y] || terrain.IsLake[x, y]
                                || terrain.IsBank[x, y] || terrain.IsOcean[x, y];
            }
        }

        for (var pass = 0; pass < WaterBankRadius; ++pass)
        {
            var next = new bool[width, height];
            for (var y = 0; y < height; ++y)
            {
                for (var x = 0; x < width; ++x)
                {
                    next[x, y] = blocked[x, y]
                                 || x > 0 && blocked[x - 1, y]
                                 || x < width - 1 && blocked[x + 1, y]
                                 || y > 0 && blocked[x, y - 1]
                                 || y < height - 1 && blocked[x, y + 1];
                }
            }

            blocked = next;
        }

        // waterClear = not blocked.
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x) blocked[x, y] = !blocked[x, y];
        }

        return blocked;
    }
}
