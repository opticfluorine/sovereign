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
using Sovereign.WorldGen.Caves;
using Sovereign.WorldGen.Output;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Tests for the isometric cave-entrance-run renderer: the projection is isometric,
///     the tube is drawn cell by cell with distinct mouth/tube/end colors, cavern air is
///     drawn as cave void, and the terrain surface is drawn dimmed.
/// </summary>
public class TestCaveEntranceIsoRenderer
{
    private const ulong Air = 0;
    private const ulong Grass = 1;
    private const ulong Stone = 2;

    private static readonly Dictionary<ulong, string> Names = new()
    {
        [Grass] = "Grass",
        [Stone] = "Stone"
    };

    [Fact]
    public void Render_DrawsMouthTubeEndAndCaveColors()
    {
        // Flat 12x12 ground with its top solid block at z=8 over z=-8..8; a tunnel of
        // three cells cut at z=5..6 (floor 4, height 2) running along +x at y=6, and a
        // small cavern void carved out of the ground at the tunnel's end.
        var tubeCells = new List<CaveTubeCell>
        {
            new() { X = 3, Y = 6, FloorZ = 4, Height = 2 },
            new() { X = 4, Y = 6, FloorZ = 4, Height = 2 },
            new() { X = 5, Y = 6, FloorZ = 4, Height = 2 }
        };
        var entrance = new CaveEntranceTube
        {
            EntranceX = 3,
            EntranceY = 6,
            SurfaceZ = 8,
            HeadingX = 1,
            HeadingY = 0,
            ReachesCavern = true,
            Cells = tubeCells
        };

        ulong BlockAt(int x, int y, int z)
        {
            if (x < 0 || y < 0 || x > 11 || y > 11 || z < -8 || z > 8) return Air;
            var tubeCell = tubeCells.Find(c => c.X == x && c.Y == y);
            if (tubeCell is not null && z > tubeCell.FloorZ && z <= tubeCell.FloorZ + tubeCell.Height)
            {
                return Air;
            }

            // Cavern volume: columns (6..8, 5..7) open for z in 2..6.
            if (x >= 6 && x <= 8 && y >= 5 && y <= 7 && z >= 2 && z <= 6) return Air;
            return z >= 5 ? Stone : Grass;
        }

        var renderer = new CaveEntranceIsoRenderer();
        var image = renderer.Render(BlockAt, entrance, Names, scale: 4, margin: 1, minZ: -8,
            maxZ: 8);

        Assert.True(image.Width > 0 && image.Height > 0);
        Assert.Equal(image.Width * image.Height * 3, image.Pixels.Length);
        Assert.Equal((byte)8, image.Pixels[0]);
        Assert.Equal((byte)8, image.Pixels[1]);
        Assert.Equal((byte)12, image.Pixels[2]);

        var counts = CountClasses(image);
        Assert.True(counts.Mouth > 0, "mouth color missing");
        Assert.True(counts.Tube > 0, "tube color missing");
        Assert.True(counts.Terminus > 0, "terminus color missing");
        Assert.True(counts.Cave > 0, "cave color missing");
        Assert.True(counts.Background > 0, "background missing");
    }

    [Fact]
    public void Render_TerrainIsDimmedRelativeToTheTunnel()
    {
        // A single-column slab of Stone with no cave: the top face is drawn dimmed
        // (TerrainDim = 0.55) so the terrain never equals the bright palette color.
        var entrance = new CaveEntranceTube
        {
            EntranceX = 0,
            EntranceY = 0,
            SurfaceZ = 0,
            HeadingX = 1,
            HeadingY = 0,
            ReachesCavern = false,
            Cells = new List<CaveTubeCell>
            {
                new() { X = 0, Y = 0, FloorZ = -2, Height = 1 }
            }
        };

        ulong BlockAt(int x, int y, int z)
        {
            if (x != 0 || y != 0) return Air;
            return z <= 0 ? Stone : Air;
        }

        var renderer = new CaveEntranceIsoRenderer();
        var image = renderer.Render(BlockAt, entrance, Names, scale: 4, margin: 1, minZ: -4,
            maxZ: 2);

        var counts = CountClasses(image);
        // Stone's palette color is (120,120,120); dimmed top face = (66,66,66).
        Assert.True(counts.DimTerrain > 0, "dimmed terrain top face missing");
        Assert.True(counts.Mouth > 0, "mouth color missing");
        Assert.False(counts.BrightTerrain, "terrain was drawn at full brightness");
    }

    [Fact]
    public void Render_ScalesWithTheScaleAndMarginOptions()
    {
        var entrance = new CaveEntranceTube
        {
            EntranceX = 0,
            EntranceY = 0,
            SurfaceZ = 0,
            HeadingX = 1,
            HeadingY = 0,
            ReachesCavern = false,
            Cells = new List<CaveTubeCell>
            {
                new() { X = 0, Y = 0, FloorZ = -2, Height = 2 }
            }
        };

        ulong BlockAt(int x, int y, int z)
        {
            if (Math.Abs(x) > 8 || Math.Abs(y) > 8) return Air;
            if (z > 0) return Air;
            return z >= -1 ? Stone : Grass;
        }

        var renderer = new CaveEntranceIsoRenderer();
        var small = renderer.Render(BlockAt, entrance, Names, scale: 4, margin: 2, minZ: -4,
            maxZ: 2);
        var large = renderer.Render(BlockAt, entrance, Names, scale: 8, margin: 2, minZ: -4,
            maxZ: 2);
        var wide = renderer.Render(BlockAt, entrance, Names, scale: 4, margin: 4, minZ: -4,
            maxZ: 2);

        Assert.True(large.Width > small.Width && large.Height > small.Height);
        Assert.True(wide.Width > small.Width && wide.Height > small.Height);
    }

    [Fact]
    public void Render_Xray_DrawsTheTubeOverTheCavernVoid()
    {
        // A tube buried in a 9x9x6 room of cavern air: in the normal painter pass the
        // cavern void in front of it hides most of the tube; in x-ray mode the tube is
        // drawn over the void and stays visible.
        var tubeCells = new List<CaveTubeCell>
        {
            new() { X = 4, Y = 6, FloorZ = 2, Height = 2 },
            new() { X = 5, Y = 6, FloorZ = 2, Height = 2 },
            new() { X = 6, Y = 6, FloorZ = 2, Height = 2 }
        };
        var entrance = new CaveEntranceTube
        {
            EntranceX = 4,
            EntranceY = 6,
            SurfaceZ = 8,
            HeadingX = 1,
            HeadingY = 0,
            ReachesCavern = true,
            Cells = tubeCells
        };

        ulong BlockAt(int x, int y, int z)
        {
            if (x < 0 || y < 0 || x > 12 || y > 12 || z < -2 || z > 8) return Air;
            if (x >= 2 && x <= 10 && y >= 2 && y <= 10 && z >= 1 && z <= 6) return Air;
            return z >= 7 ? Stone : Grass;
        }

        var renderer = new CaveEntranceIsoRenderer();
        var normal = renderer.Render(BlockAt, entrance, Names, scale: 4, margin: 1,
            minZ: -2, maxZ: 8);
        var xray = renderer.Render(BlockAt, entrance, Names, scale: 4, margin: 1,
            minZ: -2, maxZ: 8, xray: true);

        var normalCounts = CountClasses(normal);
        var xrayCounts = CountClasses(xray);
        Assert.True(xrayCounts.Tube > normalCounts.Tube,
            $"x-ray tube pixels ({xrayCounts.Tube}) should exceed normal ({normalCounts.Tube})");
        Assert.True(xrayCounts.Mouth > 0, "mouth color missing in x-ray render");
        Assert.True(xrayCounts.Terminus > 0, "terminus color missing in x-ray render");
    }

    /// <summary>
    ///     Counts pixel classes of a rendered image.
    /// </summary>
    private static (int Mouth, int Tube, int Terminus, int Cave, int Background,
        int DimTerrain, bool BrightTerrain) CountClasses(PreviewImage image)
    {
        int mouth = 0, tube = 0, terminus = 0, cave = 0, background = 0, dimTerrain = 0;
        var brightTerrain = false;
        for (var i = 0; i < image.Pixels.Length; i += 3)
        {
            var r = image.Pixels[i];
            var g = image.Pixels[i + 1];
            var b = image.Pixels[i + 2];
            if (r == 8 && g == 8 && b == 12) ++background;
            else if (Near(r, g, b, 110, 235, 130)) ++mouth;
            else if (Near(r, g, b, 240, 150, 50)) ++tube;
            else if (Near(r, g, b, 205, 110, 235)) ++terminus;
            else if (Near(r, g, b, 52, 128, 176)) ++cave;
            else if (Near(r, g, b, 66, 66, 66)) ++dimTerrain;
            else if (r == 120 && g == 120 && b == 120) brightTerrain = true;
        }

        return (mouth, tube, terminus, cave, background, dimTerrain, brightTerrain);
    }

    /// <summary>
    ///     Exact-or-near color match.
    /// </summary>
    private static bool Near(byte r, byte g, byte b, int tr, int tg, int tb)
    {
        return Math.Abs(r - tr) <= 1 && Math.Abs(g - tg) <= 1 && Math.Abs(b - tb) <= 1;
    }
}
