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

namespace Sovereign.WorldGen;

/// <summary>
///     Lake generation options within a world generation profile.
/// </summary>
public sealed class LakeOptions
{
    /// <summary>
    ///     Minimum number of cells a closed depression must cover before it is filled as a
    ///     lake. Smaller basins are left dry. Zero or one disables the minimum, so every
    ///     sufficiently deep closed basin becomes a lake.
    /// </summary>
    public int MinCells { get; set; }

    /// <summary>
    ///     Maximum number of cells a closed depression may cover and still be filled to its
    ///     spill height before hydrology runs, removing small dry pits. Zero disables filling.
    /// </summary>
    public int FillMaxCells { get; set; }
}
