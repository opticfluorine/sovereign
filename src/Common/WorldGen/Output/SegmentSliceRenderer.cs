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

namespace Sovereign.WorldGen.Output;

/// <summary>
///     Renders Z-plane and cross-section images of a 3x3 block of world segments decoded
///     from a staged plan. One pixel per block, no downscaling: the purpose is to see what
///     a player would see standing in the segment. These are diagnostic images, not art.
/// </summary>
public sealed class SegmentSliceRenderer
{
    /// <summary>
    ///     Blocks per segment.
    /// </summary>
    private const int Length = DecodedSegment.Length;

    /// <summary>
    ///     Side of the inspected neighbourhood in blocks (3 segments).
    /// </summary>
    public const int BlockSide = 3 * Length;

    /// <summary>
    ///     Gap between slices in a contact sheet, in pixels.
    /// </summary>
    private const int SheetGap = 4;

    /// <summary>
    ///     Colors by template name. Unlisted templates get a stable hashed color so that
    ///     every material is visually distinct without a palette edit.
    /// </summary>
    private static readonly Dictionary<string, (byte R, byte G, byte B)> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Air"] = (8, 8, 12),
        ["Water"] = (40, 90, 200),
        ["Bedrock"] = (0, 0, 0),
        ["Shale"] = (72, 74, 86),
        ["Granite"] = (128, 126, 122),
        ["Basalt"] = (56, 50, 54),
        ["Gravel"] = (110, 104, 96),
        ["Sand"] = (218, 196, 130),
        ["Sandstone"] = (196, 168, 104),
        ["Grass"] = (84, 150, 56),
        ["Dirt"] = (112, 78, 48),
        ["Snow"] = (238, 242, 248),
        ["Stone"] = (120, 120, 120)
    };

    /// <summary>
    ///     World-block origin of the inspected window: the low corner of the 3x3 segment
    ///     neighbourhood containing the center block. Segment-aligned, so the window
    ///     exactly covers the loaded segments; a block-aligned origin would let the
    ///     window's high edge cross into an uncovered segment and render those columns
    ///     as empty air.
    /// </summary>
    /// <param name="centerX">Center block X.</param>
    /// <param name="centerY">Center block Y.</param>
    /// <returns>(originX, originY) of the window's low corner.</returns>
    public static (int OriginX, int OriginY) WindowOrigin(int centerX, int centerY)
    {
        return (((centerX >> 5) - 1) * Length, ((centerY >> 5) - 1) * Length);
    }

    /// <summary>
    ///     Renders horizontal Z-plane slices of the neighbourhood.
    /// </summary>
    /// <param name="stagingDirectory">Plan staging directory holding <c>segments/</c>.</param>
    /// <param name="names">Template entity ID to name lookup for coloring.</param>
    /// <param name="centerX">Any world block inside the center segment.</param>
    /// <param name="centerY">Any world block inside the center segment.</param>
    /// <param name="minZ">Lowest Z to render, inclusive.</param>
    /// <param name="maxZ">Highest Z to render, inclusive.</param>
    /// <returns>One image per Z plane, low to high, plus the Z each image covers.</returns>
    public IReadOnlyList<(int Z, PreviewImage Image)> RenderPlanes(string stagingDirectory,
        IReadOnlyDictionary<ulong, string> names, int centerX, int centerY, int minZ, int maxZ)
    {
        var (originX, originY) = WindowOrigin(centerX, centerY);
        var segments = LoadNeighbourhood(stagingDirectory, centerX, centerY, minZ, maxZ);
        var images = new List<(int, PreviewImage)>();
        for (var z = minZ; z <= maxZ; ++z)
        {
            var pixels = new byte[BlockSide * BlockSide * 3];
            for (var y = 0; y < BlockSide; ++y)
            {
                for (var x = 0; x < BlockSide; ++x)
                {
                    var id = Lookup(segments, originX + x, originY + y, z);
                    var color = ColorOf(id, names);
                    var offset = (y * BlockSide + x) * 3;
                    pixels[offset] = color.R;
                    pixels[offset + 1] = color.G;
                    pixels[offset + 2] = color.B;
                }
            }

            images.Add((z, new PreviewImage { Width = BlockSide, Height = BlockSide, Pixels = pixels }));
        }

        return images;
    }

    /// <summary>
    ///     Renders the neighbourhood as seen from above: the topmost non-air block of
    ///     each column, in the same color legend as the slices, shaded by the height of
    ///     that block so that relief reads even where the surface material is uniform.
    ///     Intended as the first tile of a contact sheet, before the Z planes.
    /// </summary>
    /// <param name="stagingDirectory">Plan staging directory holding <c>segments/</c>.</param>
    /// <param name="names">Template entity ID to name lookup for coloring.</param>
    /// <param name="centerX">World X of the center segment's origin block.</param>
    /// <param name="centerY">World Y of the center segment's origin block.</param>
    /// <param name="minZ">Lowest Z of the rendered range, the shading floor.</param>
    /// <param name="maxZ">Highest Z to scan down from, inclusive.</param>
    /// <returns>Top-down surface image.</returns>
    public PreviewImage RenderSurface(string stagingDirectory,
        IReadOnlyDictionary<ulong, string> names, int centerX, int centerY,
        int minZ, int maxZ)
    {
        var (originX, originY) = WindowOrigin(centerX, centerY);
        var segments = LoadNeighbourhood(stagingDirectory, centerX, centerY, minZ, maxZ);
        var span = Math.Max(maxZ - minZ, 1);
        var pixels = new byte[BlockSide * BlockSide * 3];
        for (var y = 0; y < BlockSide; ++y)
        {
            for (var x = 0; x < BlockSide; ++x)
            {
                var (id, topZ) = (DecodedSegment.Air, minZ - 1);
                for (var z = maxZ; z >= minZ; --z)
                {
                    var block = Lookup(segments, originX + x, originY + y, z);
                    if (block == DecodedSegment.Air) continue;
                    (id, topZ) = (block, z);
                    break;
                }

                var color = ColorOf(id, names);
                // Shade between 55% and 105% of the legend color by surface height, so
                // that a uniform material still shows its relief.
                var t = topZ < minZ ? 0f : (topZ - minZ) / (float)span;
                var shade = 0.55f + 0.5f * t;
                var offset = (y * BlockSide + x) * 3;
                pixels[offset] = Clamp(color.R * shade);
                pixels[offset + 1] = Clamp(color.G * shade);
                pixels[offset + 2] = Clamp(color.B * shade);
            }
        }

        return new PreviewImage { Width = BlockSide, Height = BlockSide, Pixels = pixels };
    }

    /// <summary>
    ///     Clamps a color channel scaled by a shade factor.
    /// </summary>
    /// <param name="value">Scaled channel value.</param>
    /// <returns>Clamped byte.</returns>
    private static byte Clamp(float value)
    {
        return (byte)Math.Clamp((int)value, 0, 255);
    }

    /// <summary>
    ///     Lays images into one contact sheet, left to right. For a plan inspection the
    ///     first image is the top-down surface view followed by the Z planes, low to
    ///     high, so the sheet reads as "surface, then the core sample beneath it". Slice
    ///     order is annotated in the file name rather than burned into the pixels.
    /// </summary>
    /// <param name="images">Images in layout order; all should share dimensions.</param>
    /// <param name="perRow">Tiles per row; further tiles wrap onto new rows.</param>
    /// <returns>Contact sheet image.</returns>
    public static PreviewImage ContactSheet(IReadOnlyList<PreviewImage> images,
        int perRow = 8)
    {
        if (images.Count == 0)
        {
            return new PreviewImage { Width = 1, Height = 1, Pixels = new byte[] { 0, 0, 0 } };
        }

        var side = images[0].Width;
        var rows = (images.Count + perRow - 1) / perRow;
        var width = perRow * side + (perRow - 1) * SheetGap;
        var height = rows * side + (rows - 1) * SheetGap;
        var pixels = new byte[width * height * 3];
        Array.Fill(pixels, (byte)40);

        for (var i = 0; i < images.Count; ++i)
        {
            var row = i / perRow;
            var column = i % perRow;
            var originX = column * (side + SheetGap);
            var originY = row * (side + SheetGap);
            var source = images[i].Pixels;
            var sourceHeight = Math.Min(side, images[i].Height);
            for (var y = 0; y < sourceHeight; ++y)
            {
                var sourceOffset = y * images[i].Width * 3;
                var targetOffset = ((originY + y) * width + originX) * 3;
                Array.Copy(source, sourceOffset, pixels, targetOffset, images[i].Width * 3);
            }
        }

        return new PreviewImage { Width = width, Height = height, Pixels = pixels };
    }

    /// <summary>
    ///     Renders a vertical cross-section through the neighborhood along a fixed Y
    ///     (an X-Z slice, looking north) or a fixed X (a Y-Z slice, looking east). Z rises
    ///     up the image; air above the surface is visible so that caves, water skins, and
    ///     overhangs read at a glance.
    /// </summary>
    /// <param name="stagingDirectory">Plan staging directory holding <c>segments/</c>.</param>
    /// <param name="names">Template entity ID to name lookup for coloring.</param>
    /// <param name="centerX">Any world block inside the center segment.</param>
    /// <param name="centerY">Any world block inside the center segment.</param>
    /// <param name="axis"><c>XZ</c> slices at fixed Y; <c>YZ</c> slices at fixed X.</param>
    /// <param name="fixedOffset">Offset in blocks from the neighbourhood's low edge for
    ///     the fixed axis; the center line is <c>BlockSide / 2</c>.</param>
    /// <param name="minZ">Lowest Z to render, inclusive.</param>
    /// <param name="maxZ">Highest Z to render, inclusive.</param>
    /// <returns>Cross-section image.</returns>
    public PreviewImage RenderSection(string stagingDirectory,
        IReadOnlyDictionary<ulong, string> names, int centerX, int centerY,
        SectionAxis axis, int fixedOffset, int minZ, int maxZ)
    {
        var (originX, originY) = WindowOrigin(centerX, centerY);
        var segments = LoadNeighbourhood(stagingDirectory, centerX, centerY, minZ, maxZ);
        var span = maxZ - minZ + 1;
        var pixels = new byte[BlockSide * span * 3];

        for (var row = 0; row < span; ++row)
        {
            // Image rows run top (high Z) to bottom (low Z).
            var z = maxZ - row;
            for (var column = 0; column < BlockSide; ++column)
            {
                int x;
                int y;
                if (axis == SectionAxis.XZ)
                {
                    x = originX + column;
                    y = originY + fixedOffset;
                }
                else
                {
                    x = originX + fixedOffset;
                    y = originY + column;
                }

                var color = ColorOf(Lookup(segments, x, y, z), names);
                var offset = (row * BlockSide + column) * 3;
                pixels[offset] = color.R;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.B;
            }
        }

        return new PreviewImage { Width = BlockSide, Height = span, Pixels = pixels };
    }

    /// <summary>
    ///     Determines the color of a block by its template name.
    /// </summary>
    /// <param name="templateEntityId">Template entity ID, or zero for air.</param>
    /// <param name="names">Template entity ID to name lookup.</param>
    /// <returns>Color.</returns>
    public static (byte R, byte G, byte B) ColorOf(ulong templateEntityId,
        IReadOnlyDictionary<ulong, string> names)
    {
        if (templateEntityId == DecodedSegment.Air) return NamedColors["Air"];
        var name = names.GetValueOrDefault(templateEntityId) ?? $"#{templateEntityId}";
        if (NamedColors.TryGetValue(name, out var named)) return named;

        // Stable hash so unnamed templates are distinct between runs and between each other.
        var hash = (ulong)StringComparer.OrdinalIgnoreCase.GetHashCode(name) * 0x9E3779B97F4A7C15UL;
        hash ^= hash >> 29;
        hash *= 0xBF58476D1CE4E5B9UL;
        hash ^= hash >> 32;
        var hue = hash % 360UL;
        return HslToRgb((int)hue, 0.55, 0.6);
    }

    /// <summary>
    ///     Loads the 3x3 segment neighbourhood covering the Z range.
    /// </summary>
    private static Dictionary<(int, int, int), DecodedSegment> LoadNeighbourhood(
        string stagingDirectory, int centerX, int centerY, int minZ, int maxZ)
    {
        var segmentsDirectory = Path.Combine(stagingDirectory, "segments");
        var centerSx = centerX >> 5;
        var centerSy = centerY >> 5;
        var segments = new Dictionary<(int, int, int), DecodedSegment>();
        for (var sz = minZ >> 5; sz <= maxZ >> 5; ++sz)
        {
            for (var sy = centerSy - 1; sy <= centerSy + 1; ++sy)
            {
                for (var sx = centerSx - 1; sx <= centerSx + 1; ++sx)
                {
                    if (!DecodedSegment.Exists(segmentsDirectory, sx, sy, sz)) continue;
                    segments[(sx, sy, sz)] = DecodedSegment.Read(segmentsDirectory, sx, sy, sz);
                }
            }
        }

        return segments;
    }

    /// <summary>
    ///     Looks up a block by world position across the loaded neighbourhood.
    /// </summary>
    private static ulong Lookup(Dictionary<(int, int, int), DecodedSegment> segments,
        int x, int y, int z)
    {
        if (!segments.TryGetValue((x >> 5, y >> 5, z >> 5), out var segment))
        {
            return DecodedSegment.Air;
        }

        return segment.At(x, y, z);
    }

    /// <summary>
    ///     Converts a color from HSL to RGB.
    /// </summary>
    /// <param name="hue">Hue in degrees, 0..359.</param>
    /// <param name="saturation">Saturation, 0..1.</param>
    /// <param name="lightness">Lightness, 0..1.</param>
    /// <returns>RGB color.</returns>
    private static (byte R, byte G, byte B) HslToRgb(int hue, double saturation, double lightness)
    {
        var c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var h = hue / 60.0;
        var x = c * (1 - Math.Abs(h % 2 - 1));
        (double R, double G, double B) rgb = h switch
        {
            < 1 => (c, x, 0),
            < 2 => (x, c, 0),
            < 3 => (0, c, x),
            < 4 => (0, x, c),
            < 5 => (x, 0, c),
            _ => (c, 0, x)
        };
        var m = lightness - c / 2;
        return ((byte)((rgb.R + m) * 255), (byte)((rgb.G + m) * 255), (byte)((rgb.B + m) * 255));
    }
}

/// <summary>
///     Orientation of a vertical cross-section.
/// </summary>
public enum SectionAxis
{
    /// <summary>
    ///     Slice at fixed Y; the image's horizontal axis is world X.
    /// </summary>
    XZ,

    /// <summary>
    ///     Slice at fixed X; the image's horizontal axis is world Y.
    /// </summary>
    YZ
}
