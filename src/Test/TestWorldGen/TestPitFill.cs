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
using Sovereign.WorldGen.Hydrology;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Unit tests for <see cref="PitFill" />.
/// </summary>
public class TestPitFill
{
    /// <summary>
    ///     Synthetic map side used by the tests.
    /// </summary>
    private const int Size = 40;

    /// <summary>
    ///     Builds a flat map at height 20 and applies the given carve.
    /// </summary>
    /// <param name="carve">Carve applied to the flat surface.</param>
    /// <returns>Terrain map.</returns>
    private static TerrainMap CreateMap(Action<TerrainMap> carve)
    {
        var map = new TerrainMap
        {
            Width = Size,
            Height = Size,
            Heights = new int[Size, Size],
            IsOcean = new bool[Size, Size],
            IsCliff = new bool[Size, Size],
            IsBeach = new bool[Size, Size],
            IsRiver = new bool[Size, Size],
            RiverWidth = new int[Size, Size],
            IsBank = new bool[Size, Size],
            IsLake = new bool[Size, Size],
            LakeSurfaceZ = new int[Size, Size]
        };
        for (var y = 0; y < Size; ++y)
            for (var x = 0; x < Size; ++x)
                map.Heights[x, y] = 20;
        carve(map);
        return map;
    }

    [Fact]
    public void Fill_ClosesPitsUpToMaxCells()
    {
        var map = CreateMap(m =>
        {
            // One-cell pit.
            m.Heights[5, 5] = 15;
            // Two-cell pit.
            m.Heights[10, 10] = 15;
            m.Heights[11, 10] = 15;
            // Three-cell pit: over the limit, left alone.
            m.Heights[20, 20] = 15;
            m.Heights[21, 20] = 15;
            m.Heights[22, 20] = 15;
        });

        var filled = PitFill.Fill(map, 2);

        Assert.Equal(2, filled);
        Assert.Equal(20, map.Heights[5, 5]);
        Assert.Equal(20, map.Heights[10, 10]);
        Assert.Equal(20, map.Heights[11, 10]);
        Assert.Equal(15, map.Heights[20, 20]);
        Assert.Equal(15, map.Heights[21, 20]);
        Assert.Equal(15, map.Heights[22, 20]);
    }

    [Fact]
    public void Fill_LeavesOceanAdjacentPitAlone()
    {
        var map = CreateMap(m =>
        {
            m.Heights[5, 5] = 15;
            m.Heights[6, 5] = 12;
            m.IsOcean[6, 5] = true;
        });

        var filled = PitFill.Fill(map, 2);

        Assert.Equal(0, filled);
        Assert.Equal(15, map.Heights[5, 5]);
    }

    [Fact]
    public void Fill_ZeroMaxCells_FillsNothing()
    {
        var map = CreateMap(m => m.Heights[5, 5] = 15);

        Assert.Equal(0, PitFill.Fill(map, 0));
        Assert.Equal(15, map.Heights[5, 5]);
    }
}
