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
using System.IO;
using System.Linq;
using Sovereign.WorldGen.Caves;

namespace Sovereign.WorldGen.Output;

/// <summary>
///     Renders one cave entrance run — from its mouth on the hillside down the entrance
///     tube to the cavern it reaches — as an isometric cutaway. The terrain surface is
///     drawn dimmed as a heightfield; the carved void is drawn bright on top: the tube
///     in amber (mouth marked green, blind end marked purple) and any other underground
///     air near it in blue. The image is a diagnostic, not art.
/// </summary>
public sealed class CaveEntranceIsoRenderer
{
    /// <summary>
    ///     Default pixels per block edge: the projected block diamond is twice as wide as
    ///     tall (2:1 isometric), and one Z step is one <c>scale</c> tall.
    /// </summary>
    public const int DefaultScale = 6;

    /// <summary>
    ///     Default blocks of terrain context around the tube's footprint.
    /// </summary>
    public const int DefaultMargin = 12;

    /// <summary>
    ///     Blocks scanned below the lowest tube floor, so the cavern floor under the
    ///     tube's end is drawn.
    /// </summary>
    private const int DepthBelowFloor = 6;

    /// <summary>
    ///     Pixels of blank padding around the projected content.
    /// </summary>
    private const int PadPixels = 4;

    /// <summary>
    ///     Background color.
    /// </summary>
    private static readonly (byte R, byte G, byte B) Background = (8, 8, 12);

    /// <summary>
    ///     Tube interior color (all cells but the mouth and the end).
    /// </summary>
    private static readonly (byte R, byte G, byte B) TubeColor = (240, 150, 50);

    /// <summary>
    ///     Mouth cell color (first tube cell).
    /// </summary>
    private static readonly (byte R, byte G, byte B) MouthColor = (110, 235, 130);

    /// <summary>
    ///     Tube end cell color (last tube cell).
    /// </summary>
    private static readonly (byte R, byte G, byte B) TerminusColor = (205, 110, 235);

    /// <summary>
    ///     Other underground air (caverns, level paths) near the tube.
    /// </summary>
    private static readonly (byte R, byte G, byte B) CaveColor = (52, 128, 176);

    /// <summary>
    ///     Brightness of the terrain heightfield relative to its palette color.
    /// </summary>
    private const float TerrainDim = 0.55f;

    /// <summary>
    ///     Cut-face color of the terrain block's skirt at the window boundary.
    /// </summary>
    private static readonly (byte R, byte G, byte B) SkirtColor = (120, 100, 82);

    /// <summary>
    ///     Face brightness multipliers: top, +X face (right), +Y face (left).
    /// </summary>
    private const float TopShade = 1.0f;

    /// <summary>
    ///     See <see cref="TopShade" />.
    /// </summary>
    private const float RightShade = 0.78f;

    /// <summary>
    ///     See <see cref="TopShade" />.
    /// </summary>
    private const float LeftShade = 0.60f;

    /// <summary>
    ///     Renders one entrance run from a staging directory's committed segment blobs.
    /// </summary>
    /// <param name="stagingDirectory">Staging directory holding <c>segments/</c>.</param>
    /// <param name="entrance">Entrance tube to render.</param>
    /// <param name="names">Template entity ID to name lookup for terrain colors.</param>
    /// <param name="scale">Pixels per block edge.</param>
    /// <param name="margin">Blocks of terrain context around the tube footprint.</param>
    /// <param name="minZ">Lowest world Z to scan (never below this).</param>
    /// <param name="maxZ">Highest world Z to scan for the terrain surface.</param>
    /// <param name="xray">When true the cavern void is drawn first and the tube over it,
    /// so a tube that runs inside a cavern's air stays visible; when false all void is
    /// painted in one back-to-front pass.</param>
    /// <returns>Rendered image.</returns>
    public PreviewImage Render(string stagingDirectory, CaveEntranceTube entrance,
        IReadOnlyDictionary<ulong, string> names, int scale = DefaultScale,
        int margin = DefaultMargin, int minZ = -64, int maxZ = 64, bool xray = false)
    {
        if (entrance.Cells.Count == 0)
        {
            throw new ArgumentException("Entrance has no carved cells.", nameof(entrance));
        }

        var (minX, maxX, minY, maxY, bottom, top) = ScanBounds(entrance, margin, minZ, maxZ);
        var segments = LoadSegments(stagingDirectory, minX, maxX, minY, maxY, bottom, top);
        return RenderCore((x, y, z) => Lookup(segments, x, y, z), entrance, names, scale,
            margin, minZ, maxZ, minX, maxX, minY, maxY, bottom, top, xray);
    }

    /// <summary>
    ///     Renders one entrance run from an arbitrary block source.
    /// </summary>
    /// <param name="blockAt">Template entity ID at a world block position, or
    ///     <see cref="DecodedSegment.Air" /> for air.</param>
    /// <param name="entrance">Entrance tube to render.</param>
    /// <param name="names">Template entity ID to name lookup for terrain colors.</param>
    /// <param name="scale">Pixels per block edge.</param>
    /// <param name="margin">Blocks of terrain context around the tube footprint.</param>
    /// <param name="minZ">Lowest world Z to scan (never below this).</param>
    /// <param name="maxZ">Highest world Z to scan for the terrain surface.</param>
    /// <param name="xray">See the staging overload.</param>
    /// <returns>Rendered image.</returns>
    public PreviewImage Render(Func<int, int, int, ulong> blockAt, CaveEntranceTube entrance,
        IReadOnlyDictionary<ulong, string> names, int scale = DefaultScale,
        int margin = DefaultMargin, int minZ = -64, int maxZ = 64, bool xray = false)
    {
        if (entrance.Cells.Count == 0)
        {
            throw new ArgumentException("Entrance has no carved cells.", nameof(entrance));
        }

        var (minX, maxX, minY, maxY, bottom, top) = ScanBounds(entrance, margin, minZ, maxZ);
        return RenderCore(blockAt, entrance, names, scale, margin, minZ, maxZ, minX, maxX, minY,
            maxY, bottom, top, xray);
    }

    /// <summary>
    ///     Computes the world-space scan bounds: the tube footprint plus margin in X/Y, and
    ///     a Z range from a few blocks below the lowest tube floor up to the caller's top.
    /// </summary>
    private static (int MinX, int MaxX, int MinY, int MaxY, int Bottom, int Top) ScanBounds(
        CaveEntranceTube entrance, int margin, int minZ, int maxZ)
    {
        var minX = entrance.Cells.Min(c => c.X) - margin;
        var maxX = entrance.Cells.Max(c => c.X) + margin;
        var minY = entrance.Cells.Min(c => c.Y) - margin;
        var maxY = entrance.Cells.Max(c => c.Y) + margin;
        var bottom = Math.Max(minZ, entrance.Cells.Min(c => c.FloorZ) - DepthBelowFloor);
        return (minX, maxX, minY, maxY, bottom, maxZ);
    }

    /// <summary>
    ///     Renders the entrance run over the given world bounds.
    /// </summary>
    private static PreviewImage RenderCore(Func<int, int, int, ulong> blockAt,
        CaveEntranceTube entrance, IReadOnlyDictionary<ulong, string> names, int scale,
        int margin, int minZ, int maxZ, int minX, int maxX, int minY, int maxY, int bottom,
        int top, bool xray)
    {
        if (scale < 1) throw new ArgumentOutOfRangeException(nameof(scale));

        var width = maxX - minX + 1;
        var height = maxY - minY + 1;

        // Terrain surface per column: topmost non-air block in [bottom, top].
        var topZ = new int[width * height];
        Array.Fill(topZ, int.MinValue);
        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                for (var z = top; z >= bottom; --z)
                {
                    if (blockAt(minX + x, minY + y, z) == DecodedSegment.Air) continue;
                    topZ[y * width + x] = z;
                    break;
                }
            }
        }

        // Screen bounds: the projection is linear, so the eight bbox corners suffice.
        var s = (float)scale;
        var sxMin = (minX - (maxY + 1)) * s;
        var sxMax = ((maxX + 1) - minY) * s;
        var syMin = ((minX + minY) * 0.5f - (top + 1)) * s;
        var syMax = (((maxX + 1) + (maxY + 1)) * 0.5f - bottom) * s;
        var imageWidth = (int)MathF.Ceiling(sxMax - sxMin) + 2 * PadPixels + 1;
        var imageHeight = (int)MathF.Ceiling(syMax - syMin) + 2 * PadPixels + 1;
        var pixels = new byte[imageWidth * imageHeight * 3];
        for (var i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = Background.R;
            pixels[i + 1] = Background.G;
            pixels[i + 2] = Background.B;
        }

        var sxOffset = -sxMin + PadPixels;
        var syOffset = -syMin + PadPixels;

        (float X, float Y) Project(float px, float py, float pz)
        {
            return ((px - py) * s + sxOffset, (px + py) * 0.5f * s - pz * s + syOffset);
        }

        // Terrain heightfield, back to front by (x + y): top diamond plus the side walls
        // down to the neighbouring column's top, so slopes read as solid ground.
        for (var depth = 0; depth <= width + height - 2; ++depth)
        {
            var xStart = Math.Max(0, depth - (height - 1));
            var xEnd = Math.Min(width - 1, depth);
            for (var x = xStart; x <= xEnd; ++x)
            {
                var y = depth - x;
                var z = topZ[y * width + x];
                if (z == int.MinValue) continue;

                var wx = minX + x;
                var wy = minY + y;
                var color = Shade(SegmentSliceRenderer.ColorOf(blockAt(wx, wy, z), names),
                    TerrainDim);
                FillQuad(pixels, imageWidth, imageHeight,
                    Project(wx, wy, z + 1), Project(wx + 1, wy, z + 1),
                    Project(wx + 1, wy + 1, z + 1), Project(wx, wy + 1, z + 1),
                    Shade(color, TopShade));

                if (x + 1 < width)
                {
                    var neighbor = topZ[y * width + x + 1];
                    if (neighbor != int.MinValue && neighbor < z)
                    {
                        FillQuad(pixels, imageWidth, imageHeight,
                            Project(wx + 1, wy, neighbor + 1), Project(wx + 1, wy + 1, neighbor + 1),
                            Project(wx + 1, wy + 1, z + 1), Project(wx + 1, wy, z + 1),
                            Shade(color, RightShade));
                    }
                }

                if (y + 1 < height)
                {
                    var neighbor = topZ[(y + 1) * width + x];
                    if (neighbor != int.MinValue && neighbor < z)
                    {
                        FillQuad(pixels, imageWidth, imageHeight,
                            Project(wx, wy + 1, neighbor + 1), Project(wx + 1, wy + 1, neighbor + 1),
                            Project(wx + 1, wy + 1, z + 1), Project(wx, wy + 1, z + 1),
                            Shade(color, LeftShade));
                    }
                }

                // Cut faces at the window's near edges, stippled so the terrain reads as
                // a block of earth you can see into rather than an opaque wall.
                if (x == width - 1)
                {
                    FillQuad(pixels, imageWidth, imageHeight,
                        Project(wx + 1, wy, bottom), Project(wx + 1, wy + 1, bottom),
                        Project(wx + 1, wy + 1, z + 1), Project(wx + 1, wy, z + 1),
                        Shade(SkirtColor, RightShade), stipple: true);
                }

                if (y == height - 1)
                {
                    FillQuad(pixels, imageWidth, imageHeight,
                        Project(wx, wy + 1, bottom), Project(wx + 1, wy + 1, bottom),
                        Project(wx + 1, wy + 1, z + 1), Project(wx, wy + 1, z + 1),
                        Shade(SkirtColor, LeftShade), stipple: true);
                }
            }
        }

        // Cave void: the entrance tube plus any other underground air in the window.
        var tubeCells = new HashSet<(int X, int Y, int Z)>();
        var tubeCubes = new List<(int X, int Y, int Z, (byte R, byte G, byte B) Color)>();
        var cavernCubes = new List<(int X, int Y, int Z, (byte R, byte G, byte B) Color)>();
        for (var i = 0; i < entrance.Cells.Count; ++i)
        {
            var cell = entrance.Cells[i];
            var color = i == 0 ? MouthColor
                : i == entrance.Cells.Count - 1 ? TerminusColor
                : TubeColor;
            for (var z = cell.FloorZ + 1; z <= cell.FloorZ + cell.Height; ++z)
            {
                tubeCells.Add((cell.X, cell.Y, z));
                tubeCubes.Add((cell.X, cell.Y, z, color));
            }
        }

        for (var y = 0; y < height; ++y)
        {
            for (var x = 0; x < width; ++x)
            {
                var zTop = topZ[y * width + x];
                if (zTop == int.MinValue) continue;
                var wx = minX + x;
                var wy = minY + y;
                for (var z = bottom; z < zTop; ++z)
                {
                    if (blockAt(wx, wy, z) != DecodedSegment.Air) continue;
                    if (tubeCells.Contains((wx, wy, z))) continue;
                    cavernCubes.Add((wx, wy, z, CaveColor));
                }
            }
        }

        // Painter order for the cave volume: ascending (x + y + z) is back to front for
        // this projection (larger x + y + z lies nearer the viewer).
        static int BackToFront((int X, int Y, int Z, (byte R, byte G, byte B) Color) a,
            (int X, int Y, int Z, (byte R, byte G, byte B) Color) b)
        {
            var byDepth = (a.X + a.Y + a.Z).CompareTo(b.X + b.Y + b.Z);
            if (byDepth != 0) return byDepth;
            var byZ = a.Z.CompareTo(b.Z);
            if (byZ != 0) return byZ;
            var byY = a.Y.CompareTo(b.Y);
            return byY != 0 ? byY : a.X.CompareTo(b.X);
        }

        void DrawCube((int X, int Y, int Z, (byte R, byte G, byte B) Color) cube)
        {
            var (x, y, z, color) = cube;
            FillQuad(pixels, imageWidth, imageHeight,
                Project(x, y, z + 1), Project(x + 1, y, z + 1),
                Project(x + 1, y + 1, z + 1), Project(x, y + 1, z + 1),
                Shade(color, TopShade));
            FillQuad(pixels, imageWidth, imageHeight,
                Project(x + 1, y, z), Project(x + 1, y + 1, z),
                Project(x + 1, y + 1, z + 1), Project(x + 1, y, z + 1),
                Shade(color, RightShade));
            FillQuad(pixels, imageWidth, imageHeight,
                Project(x, y + 1, z), Project(x + 1, y + 1, z),
                Project(x + 1, y + 1, z + 1), Project(x, y + 1, z + 1),
                Shade(color, LeftShade));
        }

        if (xray)
        {
            // X-ray order: cavern void first, the tube over it. A tube that runs through
            // a cavern's air volume would otherwise be buried behind the cavern's near
            // wall of void cubes.
            cavernCubes.Sort(BackToFront);
            tubeCubes.Sort(BackToFront);
            foreach (var cube in cavernCubes) DrawCube(cube);
            foreach (var cube in tubeCubes) DrawCube(cube);
        }
        else
        {
            var cubes = new List<(int X, int Y, int Z, (byte R, byte G, byte B) Color)>(cavernCubes);
            cubes.AddRange(tubeCubes);
            cubes.Sort(BackToFront);
            foreach (var cube in cubes) DrawCube(cube);
        }

        return new PreviewImage { Width = imageWidth, Height = imageHeight, Pixels = pixels };
    }

    /// <summary>
    ///     Scales a color by a brightness factor.
    /// </summary>
    private static (byte R, byte G, byte B) Shade((byte R, byte G, byte B) color, float factor)
    {
        return ((byte)Math.Clamp((int)(color.R * factor), 0, 255),
            (byte)Math.Clamp((int)(color.G * factor), 0, 255),
            (byte)Math.Clamp((int)(color.B * factor), 0, 255));
    }

    /// <summary>
    ///     Fills a convex quad with a flat color, testing pixel centers. When
    ///     <paramref name="stipple" /> is true only every other pixel in a checkerboard is
    ///     written, so the cut faces read as a ghosted cutaway instead of an opaque wall.
    /// </summary>
    private static void FillQuad(byte[] pixels, int width, int height,
        (float X, float Y) a, (float X, float Y) b, (float X, float Y) c, (float X, float Y) d,
        (byte R, byte G, byte B) color, bool stipple = false)
    {
        var minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        var maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        var yStart = Math.Max(0, (int)MathF.Ceiling(minY - 0.5f));
        var yEnd = Math.Min(height - 1, (int)MathF.Floor(maxY - 0.5f));
        ReadOnlySpan<(float X, float Y)> pts = stackalloc[] { a, b, c, d };
        for (var py = yStart; py <= yEnd; ++py)
        {
            var yc = py + 0.5f;
            var xLeft = float.MaxValue;
            var xRight = float.MinValue;
            for (var i = 0; i < 4; ++i)
            {
                var p = pts[i];
                var q = pts[(i + 1) & 3];
                if ((p.Y <= yc) == (q.Y <= yc)) continue;
                var t = (yc - p.Y) / (q.Y - p.Y);
                var xi = p.X + t * (q.X - p.X);
                if (xi < xLeft) xLeft = xi;
                if (xi > xRight) xRight = xi;
            }

            if (xLeft > xRight) continue;
            var xStart = Math.Max(0, (int)MathF.Ceiling(xLeft - 0.5f));
            var xEnd = Math.Min(width - 1, (int)MathF.Floor(xRight - 0.5f));
            for (var px = xStart; px <= xEnd; ++px)
            {
                if (stipple && ((px + py) & 1) != 0) continue;
                var offset = (py * width + px) * 3;
                pixels[offset] = color.R;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.B;
            }
        }
    }

    /// <summary>
    ///     Loads every committed segment covering the given block bounds.
    /// </summary>
    private static Dictionary<(int Sx, int Sy, int Sz), DecodedSegment> LoadSegments(
        string stagingDirectory, int minX, int maxX, int minY, int maxY, int bottom, int top)
    {
        var segmentsDirectory = Path.Combine(stagingDirectory, "segments");
        var segments = new Dictionary<(int, int, int), DecodedSegment>();
        for (var sz = bottom >> 5; sz <= top >> 5; ++sz)
        {
            for (var sy = minY >> 5; sy <= maxY >> 5; ++sy)
            {
                for (var sx = minX >> 5; sx <= maxX >> 5; ++sx)
                {
                    if (!DecodedSegment.Exists(segmentsDirectory, sx, sy, sz)) continue;
                    segments[(sx, sy, sz)] = DecodedSegment.Read(segmentsDirectory, sx, sy, sz);
                }
            }
        }

        return segments;
    }

    /// <summary>
    ///     Looks up a block by world position across the loaded segments; missing segments
    ///     read as air.
    /// </summary>
    private static ulong Lookup(Dictionary<(int, int, int), DecodedSegment> segments, int x,
        int y, int z)
    {
        if (!segments.TryGetValue((x >> 5, y >> 5, z >> 5), out var segment))
        {
            return DecodedSegment.Air;
        }

        return segment[x & 31, y & 31, z & 31];
    }
}
