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

namespace Sovereign.WorldGen.Caves;

/// <summary>
///     One column of a staircase mouth, with the floor Z of each step carved in that
///     column.
/// </summary>
public sealed class CaveStairColumn
{
    /// <summary>
    ///     X coordinate of the column.
    /// </summary>
    public required int X { get; init; }

    /// <summary>
    ///     Y coordinate of the column.
    /// </summary>
    public required int Y { get; init; }

    /// <summary>
    ///     Floor Z of each step in this column, in ascending walk order.
    /// </summary>
    public required IReadOnlyList<int> StepZs { get; init; }
}

/// <summary>
///     A wandering path connecting two adjacent cave levels: a meandering, descending
///     tunnel walked from an open cell of the upper level, in the manner of a hillside
///     cave entrance, ending either inside an open cell of the lower level or blind. The
///     path is a separate carve from the per-level open mask so it can cross Z freely;
///     the segment assembler carves both.
/// </summary>
public sealed class CaveLevelPath
{
    /// <summary>
    ///     Index of the upper level of the pair.
    /// </summary>
    public required int UpperLevel { get; init; }

    /// <summary>
    ///     Index of the lower level of the pair.
    /// </summary>
    public required int LowerLevel { get; init; }

    /// <summary>
    ///     X coordinate of the path's first cell, an open cell of the upper level.
    /// </summary>
    public required int StartX { get; init; }

    /// <summary>
    ///     Y coordinate of the path's first cell, an open cell of the upper level.
    /// </summary>
    public required int StartY { get; init; }

    /// <summary>
    ///     Floor Z of the path's first cell: the upper level's local floor there.
    /// </summary>
    public required int StartFloorZ { get; init; }

    /// <summary>
    ///     X component of the initial heading.
    /// </summary>
    public required int HeadingX { get; init; }

    /// <summary>
    ///     Y component of the initial heading.
    /// </summary>
    public required int HeadingY { get; init; }

    /// <summary>
    ///     Carved cells in walk order from the upper level's floor.
    /// </summary>
    public required IReadOnlyList<CaveTubeCell> Cells { get; init; }

    /// <summary>
    ///     Whether the path's last cell lies inside an open cell of the lower level: the
    ///     path connects the two levels. false when it ends blind.
    /// </summary>
    public required bool ReachesLowerLevel { get; init; }

    /// <summary>
    ///     Floor Z of the last cell.
    /// </summary>
    public int EndFloorZ => Cells.Count == 0 ? StartFloorZ : Cells[^1].FloorZ;
}

/// <summary>
///     A surface mouth: a 2x2 open shaft from the surface down to the shallowest cave
///     level, with interior spiral stairs cut into the shaft wall.
/// </summary>
public sealed class CaveMouth
{
    /// <summary>
    ///     X coordinate of the upper-left column of the 2x2 shaft.
    /// </summary>
    public required int X { get; init; }

    /// <summary>
    ///     Y coordinate of the upper-left column of the 2x2 shaft.
    /// </summary>
    public required int Y { get; init; }

    /// <summary>
    ///     Surface height at the mouth.
    /// </summary>
    public required int SurfaceZ { get; init; }

    /// <summary>
    ///     Floor Z at the bottom of the mouth, at the shallowest cave level's floor.
    /// </summary>
    public required int FloorZ { get; init; }

    /// <summary>
    ///     Headroom in blocks carved above each step and the cave floor.
    /// </summary>
    public required int Headroom { get; init; }

    /// <summary>
    ///     Stair step columns of the mouth, each with the Z of every step it carries.
    /// </summary>
    public required IReadOnlyList<CaveStairColumn> Columns { get; init; }
}

/// <summary>
///     One carved cell of a cave tube (a hillside entrance tube or a level path): the
///     floor Z and the air height above it in that column. A tube cell always has at
///     least <see cref="CaveEntranceTube.MinHeight" /> blocks of air so a player can walk
///     it.
/// </summary>
public sealed class CaveTubeCell
{
    /// <summary>
    ///     X coordinate of the column.
    /// </summary>
    public required int X { get; init; }

    /// <summary>
    ///     Y coordinate of the column.
    /// </summary>
    public required int Y { get; init; }

    /// <summary>
    ///     Floor Z of the carved cell: the highest solid block in the column.
    /// </summary>
    public required int FloorZ { get; init; }

    /// <summary>
    ///     Blocks of air carved above the floor, in [2, 4].
    /// </summary>
    public required int Height { get; init; }
}

/// <summary>
///     A cave entrance tube: a meandering, descending tunnel carved from a hillside
///     face into the rock, ending either inside a cavern of the shallowest level or in
///     a blind pocket. The tube is a separate carve from the per-level open mask so it
///     can cross Z freely; the segment assembler carves both.
/// </summary>
public sealed class CaveEntranceTube
{
    /// <summary>
    ///     Minimum air height of any tube cell, in blocks: the walkable clearance.
    /// </summary>
    public const int MinHeight = 2;

    /// <summary>
    ///     Maximum air height of any tube cell, in blocks.
    /// </summary>
    public const int MaxHeight = 4;

    /// <summary>
    ///     X coordinate of the entrance cell on the hillside face.
    /// </summary>
    public required int EntranceX { get; init; }

    /// <summary>
    ///     Y coordinate of the entrance cell on the hillside face.
    /// </summary>
    public required int EntranceY { get; init; }

    /// <summary>
    ///     Surface height at the entrance cell.
    /// </summary>
    public required int SurfaceZ { get; init; }

    /// <summary>
    ///     X component of the initial heading, in the downhill direction of the face.
    /// </summary>
    public required int HeadingX { get; init; }

    /// <summary>
    ///     Y component of the initial heading, in the downhill direction of the face.
    /// </summary>
    public required int HeadingY { get; init; }

    /// <summary>
    ///     Carved cells in walk order from the entrance.
    /// </summary>
    public required IReadOnlyList<CaveTubeCell> Cells { get; init; }

    /// <summary>
    ///     Whether the tube's last cell lies inside an open cell of the shallowest
    ///     cave level: the tube opens into a cavern. false when it ends blind.
    /// </summary>
    public required bool ReachesCavern { get; init; }

    /// <summary>
    ///     Floor Z of the last cell.
    /// </summary>
    public int EndFloorZ => Cells.Count == 0 ? SurfaceZ : Cells[^1].FloorZ;
}

/// <summary>
///     Per-level carved data of one cave level. All arrays are indexed <c>[x, y]</c> over
///     footprint-local coordinates; cells that are not open carry undefined floor data.
/// </summary>
public sealed class CaveLevelMap
{
    /// <summary>
    ///     Width of the map in blocks.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    ///     Height of the map in blocks.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    ///     Base floor Z of the level from the profile.
    /// </summary>
    public required int BaseFloorZ { get; init; }

    /// <summary>
    ///     Minimum vertical clearance of the level in blocks.
    /// </summary>
    public required int Headroom { get; init; }

    /// <summary>
    ///     Whether each cell is a carved walkable cell at the level's floor.
    /// </summary>
    public required bool[,] Open { get; init; }

    /// <summary>
    ///     Actual floor Z of each open cell: base floor plus the floor field.
    /// </summary>
    public required int[,] FloorZ { get; init; }

    /// <summary>
    ///     Air blocks above the floor of each open cell: the ceiling-height field value,
    ///     which varies per cell from the level's Headroom up to the generator's maximum
    ///     carve height.
    /// </summary>
    public required byte[,] CarveHeight { get; init; }

    /// <summary>
    ///     Quantized Worley F2-F1 field used for the porosity mask; retained for the cave
    ///     preview's corridor-versus-chamber shading.
    /// </summary>
    public required byte[,] Worley { get; init; }

    /// <summary>
    ///     Whether each cell was excluded by the water-proximity rule.
    /// </summary>
    public required bool[,] WaterExcluded { get; init; }
}

/// <summary>
///     Output cave map of a world generation plan. Cave carving is expressed as cave-air:
///     card 5's segment assembler converts cave cells to air blocks; caves never carry
///     block materials of their own except where the stage explicitly re-solidifies.
/// </summary>
public sealed class CaveMap
{
    /// <summary>
    ///     Width of the map in blocks.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    ///     Height of the map in blocks.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    ///     Per-level carved data, ordered from top to bottom as in the profile.
    /// </summary>
    public required IReadOnlyList<CaveLevelMap> Levels { get; init; }

    /// <summary>
    ///     Wandering paths between adjacent level pairs.
    /// </summary>
    public required IReadOnlyList<CaveLevelPath> LevelPaths { get; init; }

    /// <summary>
    ///     Surface mouths on the shallowest level.
    /// </summary>
    public required IReadOnlyList<CaveMouth> MouthList { get; init; }

    /// <summary>
    ///     Hillside entrance tubes carved from the surface into the shallowest level.
    ///     Empty when the profile places no entrances.
    /// </summary>
    public IReadOnlyList<CaveEntranceTube> Entrances { get; init; } = Array.Empty<CaveEntranceTube>();

    /// <summary>
    ///     Surface mouth columns: the 2x2 shaft columns of every placed mouth.
    /// </summary>
    public IReadOnlyList<(int X, int Y)> Mouths => mouths ??= BuildMouthColumns();

    /// <summary>
    ///     Memoized mouth column list.
    /// </summary>
    private IReadOnlyList<(int X, int Y)>? mouths;

    /// <summary>
    ///     Per level open-cell counts, in level order.
    /// </summary>
    public int[] LevelOpenCounts { get; private set; } = null!;

    /// <summary>
    ///     Counts the open cells per level, filling <see cref="LevelOpenCounts" />. Called
    ///     by the cave stage once carving is final.
    /// </summary>
    public void CountOpenCells()
    {
        var counts = new int[Levels.Count];
        for (var i = 0; i < Levels.Count; ++i)
        {
            var open = Levels[i].Open;
            var count = 0;
            for (var y = 0; y < Height; ++y)
            {
                for (var x = 0; x < Width; ++x)
                {
                    if (open[x, y]) ++count;
                }
            }

            counts[i] = count;
        }

        LevelOpenCounts = counts;
    }

    /// <summary>
    ///     Builds the flat mouth column list from the placed mouths.
    /// </summary>
    /// <returns>Mouth columns in placement order.</returns>
    private IReadOnlyList<(int X, int Y)> BuildMouthColumns()
    {
        var columns = new List<(int X, int Y)>(MouthList.Count * 4);
        foreach (var mouth in MouthList)
        {
            columns.Add((mouth.X, mouth.Y));
            columns.Add((mouth.X + 1, mouth.Y));
            columns.Add((mouth.X, mouth.Y + 1));
            columns.Add((mouth.X + 1, mouth.Y + 1));
        }

        return columns;
    }
}
