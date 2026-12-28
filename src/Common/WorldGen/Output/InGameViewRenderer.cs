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
///     Renders a 3x3 segment neighbourhood as the in-game world renderer draws it: the
///     client's fixed 3/4 oblique projection, real block tile sprites, the client's
///     tile-context matching, and the client's layer/depth ordering.
/// </summary>
/// <remarks>
///     The rules reproduced here are the client's, from
///     <c>VeldridRenderer/.../WorldVertexConstantsUpdater.cs</c> (projection),
///     <c>ClientCore/.../PerspectiveLineManager.cs</c> (face placement),
///     <c>ClientCore/.../WorldEntityRetriever.cs</c> and <c>WorldLayerVertexSequencer.cs</c>
///     (layer and depth order), and <c>ClientCore/.../BlockAnimatedSpriteCache.cs</c>
///     (tile contexts). In brief: screen X is block X, screen-up is Y + Z, and depth is Y
///     (smaller Y is nearer the camera). A block draws a front face at tile (x, y + z) on
///     layer z and a top face at tile (x, y + z + 1) on layer z + 1. Layers draw bottom to
///     top; within a layer top faces draw before front faces; the depth test is
///     less-or-equal with depth writes, so a front face wins its tie with the top face of
///     the block directly below it. The visible face at a screen tile is therefore: the
///     highest layer with a face present, front before top at that layer. Faces are
///     alpha-blended in that order from the nearest opaque face outward, which is what
///     makes water translucent over the bed below it.
///     <para />
///     The window is the exact 3x3 segment neighbourhood: the outer one-block ring's
///     neighbour-dependent tile contexts see the window edge as air, because the
///     adjacent segments are not loaded. Lighting (the sun shadow map and point lights)
///     is not reproduced.
/// </remarks>
public sealed class InGameViewRenderer
{
    /// <summary>
    ///     Screen pixels per block at the game's native tile size (the client's
    ///     <c>TileWidth</c>).
    /// </summary>
    public const int NativePixelsPerBlock = 32;

    /// <summary>
    ///     Side of the inspected neighbourhood in blocks (3 segments).
    /// </summary>
    private const int BlockSide = SegmentSliceRenderer.BlockSide;

    /// <summary>
    ///     Background colour for empty screen tiles.
    /// </summary>
    private static readonly (byte R, byte G, byte B) Background = (8, 8, 12);

    /// <summary>
    ///     Block template appearance by template entity ID. Template names without a block
    ///     appearance (decoration placeholders, items) are absent.
    /// </summary>
    private readonly Dictionary<ulong, BlockTemplateAppearance> appearances;

    private readonly int pixelsPerBlock;
    private readonly ClientSpriteCatalog sprites;
    private readonly IReadOnlyDictionary<ulong, string> templateNames;
    private readonly ulong timeUs;

    /// <summary>
    ///     Creates a renderer for the given template set and client sprite data.
    /// </summary>
    /// <param name="sprites">Client sprite catalog.</param>
    /// <param name="templates">Block template appearance table.</param>
    /// <param name="templateNames">Template entity ID to name lookup for the plan being
    ///     rendered.</param>
    /// <param name="pixelsPerBlock">Output pixels per block; the native tile size is 32.</param>
    /// <param name="timeUs">Animation time in microseconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">If <paramref name="pixelsPerBlock" /> is
    ///     not positive.</exception>
    public InGameViewRenderer(ClientSpriteCatalog sprites, BlockTemplateTable templates,
        IReadOnlyDictionary<ulong, string> templateNames, int pixelsPerBlock = NativePixelsPerBlock,
        ulong timeUs = 0)
    {
        if (pixelsPerBlock <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pixelsPerBlock),
                "Pixels per block must be positive.");
        }

        this.sprites = sprites;
        this.templateNames = templateNames;
        this.pixelsPerBlock = pixelsPerBlock;
        this.timeUs = timeUs;

        appearances = new Dictionary<ulong, BlockTemplateAppearance>();
        foreach (var (id, name) in templateNames)
        {
            if (templates.Find(name) is { } appearance) appearances[id] = appearance;
        }
    }

    /// <summary>
    ///     Renders the neighbourhood around a center block from a staging directory's
    ///     committed segment blobs.
    /// </summary>
    /// <param name="stagingDirectory">Staging directory holding <c>segments/</c>.</param>
    /// <param name="centerX">Any world block inside the center segment.</param>
    /// <param name="centerY">Any world block inside the center segment.</param>
    /// <param name="minZ">Lowest Z to render, inclusive.</param>
    /// <param name="maxZ">Highest Z to render, inclusive.</param>
    /// <param name="flipY">When true the window is mirrored in Y before rendering: the
    ///     image then has the top-down preview's orientation (its top edge is the low-Y
    ///     side) with faces still drawn upright. The client projection itself puts +Y
    ///     (north) up-screen; the preview writes row = Y, so its top is the low-Y side.</param>
    /// <returns>Rendered view.</returns>
    public PreviewImage Render(string stagingDirectory, int centerX, int centerY, int minZ, int maxZ,
        bool flipY = false)
    {
        var (originX, originY) = SegmentSliceRenderer.WindowOrigin(centerX, centerY);
        var segments = LoadNeighbourhood(stagingDirectory, centerX, centerY, minZ, maxZ);
        if (!flipY)
        {
            return RenderCore((x, y, z) => Lookup(segments, x, y, z), originX, originY, minZ, maxZ);
        }

        var mirror = 2 * originY + BlockSide - 1;
        return RenderCore((x, y, z) => Lookup(segments, x, mirror - y, z), originX, originY, minZ,
            maxZ);
    }

    /// <summary>
    ///     Renders the neighbourhood from an arbitrary block source. The window covers
    ///     <c>[originX, originX + 96) x [originY, originY + 96)</c> in block X, Y and
    ///     <c>[minZ, maxZ]</c> in Z.
    /// </summary>
    /// <param name="blockAt">Template entity ID at a world block position, or
    ///     <see cref="DecodedSegment.Air" /> for air.</param>
    /// <param name="originX">Window origin X (segment-aligned).</param>
    /// <param name="originY">Window origin Y (segment-aligned).</param>
    /// <param name="minZ">Lowest Z to render, inclusive.</param>
    /// <param name="maxZ">Highest Z to render, inclusive.</param>
    /// <param name="flipY">When true the window is mirrored in Y (block row
    ///     <c>y</c> reads world row <c>2 * originY + BlockSide - 1 - y</c>) before
    ///     rendering, so the image has the top-down preview's orientation.</param>
    /// <returns>Rendered view.</returns>
    /// <exception cref="ArgumentException">If <paramref name="minZ" /> exceeds
    ///     <paramref name="maxZ" />.</exception>
    public PreviewImage Render(Func<int, int, int, ulong> blockAt, int originX, int originY, int minZ,
        int maxZ, bool flipY = false)
    {
        if (!flipY) return RenderCore(blockAt, originX, originY, minZ, maxZ);

        var mirror = 2 * originY + BlockSide - 1;
        return RenderCore((x, y, z) => blockAt(x, mirror - y, z), originX, originY, minZ, maxZ);
    }

    /// <summary>
    ///     Renders the view.
    /// </summary>
    /// <param name="blockAt">Block source.</param>
    /// <param name="originX">Window origin X.</param>
    /// <param name="originY">Window origin Y.</param>
    /// <param name="minZ">Lowest Z.</param>
    /// <param name="maxZ">Highest Z.</param>
    /// <returns>Rendered image.</returns>
    private PreviewImage RenderCore(Func<int, int, int, ulong> blockAt, int originX, int originY, int minZ,
        int maxZ)
    {
        if (minZ > maxZ)
        {
            throw new ArgumentException($"Z range is empty: minZ {minZ} exceeds maxZ {maxZ}.");
        }

        var ppb = pixelsPerBlock;
        var rows = BlockSide + (maxZ - minZ) + 1;
        var width = BlockSide * ppb;
        var height = rows * ppb;
        var pixels = new byte[width * height * 3];
        for (var i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = Background.R;
            pixels[i + 1] = Background.G;
            pixels[i + 2] = Background.B;
        }

        for (var sx = 0; sx < BlockSide; ++sx)
        {
            var x = originX + sx;
            var px = sx * ppb;
            for (var su = 0; su < rows; ++su)
            {
                // Screen-up coordinate su maps to world (y + z) = originY + minZ + su.
                var s = originY + minZ + su;
                var py = (rows - 1 - su) * ppb;

                // Pass 1, near to far: the nearest layer holding an opaque face decides
                // how deep the composite needs to go; everything behind it is hidden.
                var startLayer = minZ;
                for (var f = maxZ + 1; f >= minZ; --f)
                {
                    var y = s - f;
                    var frontOpaque = FaceAt(blockAt, originY, minZ, maxZ, x, y, f, false) is { Opaque: true };
                    var topOpaque = FaceAt(blockAt, originY, minZ, maxZ, x, y, f - 1, true) is { Opaque: true };
                    if (!frontOpaque && !topOpaque) continue;
                    startLayer = f;
                    break;
                }

                // Pass 2, far to near: blend each layer's faces, top before front, which
                // is the client's in-layer draw order (the front face wins an equal-depth
                // tie against the top face of the block directly beneath it).
                for (var f = startLayer; f <= maxZ + 1; ++f)
                {
                    var y = s - f;
                    Blend(FaceAt(blockAt, originY, minZ, maxZ, x, y, f - 1, true), pixels, width, px, py,
                        ppb);
                    Blend(FaceAt(blockAt, originY, minZ, maxZ, x, y, f, false), pixels, width, px, py,
                        ppb);
                }
            }
        }

        return new PreviewImage { Width = width, Height = height, Pixels = pixels };
    }

    /// <summary>
    ///     Resolves the face of the block at a position, or null when there is no block or
    ///     no face at that layer.
    /// </summary>
    /// <param name="blockAt">Block source.</param>
    /// <param name="originY">Window origin Y.</param>
    /// <param name="minZ">Lowest Z.</param>
    /// <param name="maxZ">Highest Z.</param>
    /// <param name="x">Block X.</param>
    /// <param name="y">Block Y.</param>
    /// <param name="z">Block Z.</param>
    /// <param name="isTop">True for the top face, false for the front face.</param>
    /// <returns>Resolved face, or null.</returns>
    private ResolvedFace? FaceAt(Func<int, int, int, ulong> blockAt, int originY, int minZ, int maxZ,
        int x, int y, int z, bool isTop)
    {
        if (z < minZ || z > maxZ) return null;
        if (y < originY || y >= originY + BlockSide) return null;
        var templateId = blockAt(x, y, z);
        if (templateId == DecodedSegment.Air) return null;

        var tileSpriteId = TileOf(templateId, isTop);
        var obscured = TileDirection.None;
        int n, ne, e, se, s, sw, w, nw;
        if (isTop)
        {
            // Top face lies in the XY plane: north is +Y, east is +X. A neighbour's
            // covering block is the cell directly above it.
            n = Neighbour(blockAt, x, y + 1, z, true, TileDirection.North, ref obscured);
            ne = Neighbour(blockAt, x + 1, y + 1, z, true, TileDirection.Northeast, ref obscured);
            e = Neighbour(blockAt, x + 1, y, z, true, TileDirection.East, ref obscured);
            se = Neighbour(blockAt, x + 1, y - 1, z, true, TileDirection.Southeast, ref obscured);
            s = Neighbour(blockAt, x, y - 1, z, true, TileDirection.South, ref obscured);
            sw = Neighbour(blockAt, x - 1, y - 1, z, true, TileDirection.Southwest, ref obscured);
            w = Neighbour(blockAt, x - 1, y, z, true, TileDirection.West, ref obscured);
            nw = Neighbour(blockAt, x - 1, y + 1, z, true, TileDirection.Northwest, ref obscured);
        }
        else
        {
            // Front face lies in the XZ plane: north is +Z, east is +X. A neighbour's
            // covering block is the cell directly in front of it (toward the camera, -Y).
            n = Neighbour(blockAt, x, y, z + 1, false, TileDirection.North, ref obscured);
            ne = Neighbour(blockAt, x + 1, y, z + 1, false, TileDirection.Northeast, ref obscured);
            e = Neighbour(blockAt, x + 1, y, z, false, TileDirection.East, ref obscured);
            se = Neighbour(blockAt, x + 1, y, z - 1, false, TileDirection.Southeast, ref obscured);
            s = Neighbour(blockAt, x, y, z - 1, false, TileDirection.South, ref obscured);
            sw = Neighbour(blockAt, x - 1, y, z - 1, false, TileDirection.Southwest, ref obscured);
            w = Neighbour(blockAt, x - 1, y, z, false, TileDirection.West, ref obscured);
            nw = Neighbour(blockAt, x - 1, y, z + 1, false, TileDirection.Northwest, ref obscured);
        }

        var neighbours = new TileNeighbourKey(n, ne, e, se, s, sw, w, nw, obscured);
        var selfObscured = isTop && blockAt(x, y, z + 1) != DecodedSegment.Air;
        return sprites.Resolve(tileSpriteId, neighbours, selfObscured, timeUs);
    }

    /// <summary>
    ///     Gets the neighbour tile sprite ID in one direction of a face plane.
    /// </summary>
    /// <param name="blockAt">Block source.</param>
    /// <param name="qx">Neighbour block X.</param>
    /// <param name="qy">Neighbour block Y.</param>
    /// <param name="qz">Neighbour block Z.</param>
    /// <param name="isTop">True when resolving a top face plane, false for a front face.</param>
    /// <param name="direction">Direction of the neighbour.</param>
    /// <param name="obscured">Accumulates directions whose neighbour is obscured by a
    ///     covering block.</param>
    /// <returns>Tile sprite ID, or <see cref="TileSpriteIds.Empty" /> for air.</returns>
    private int Neighbour(Func<int, int, int, ulong> blockAt, int qx, int qy, int qz, bool isTop,
        TileDirection direction, ref TileDirection obscured)
    {
        var templateId = blockAt(qx, qy, qz);
        if (templateId == DecodedSegment.Air) return TileSpriteIds.Empty;

        var cover = isTop ? blockAt(qx, qy, qz + 1) : blockAt(qx, qy - 1, qz);
        if (cover != DecodedSegment.Air) obscured |= direction;

        return TileOf(templateId, isTop);
    }

    /// <summary>
    ///     Resolves the face tile sprite ID of a template, failing loudly on a template
    ///     that has no block appearance.
    /// </summary>
    /// <param name="templateId">Template entity ID.</param>
    /// <param name="isTop">True for the top face tile, false for the front face tile.</param>
    /// <returns>Tile sprite ID.</returns>
    /// <exception cref="InvalidDataException">If the template is not a block template in
    ///     the appearance table.</exception>
    private int TileOf(ulong templateId, bool isTop)
    {
        if (appearances.TryGetValue(templateId, out var appearance))
        {
            return isTop ? appearance.TopTileId : appearance.FrontTileId;
        }

        var name = templateNames.TryGetValue(templateId, out var n) ? n : $"#{templateId:X16}";
        throw new InvalidDataException(
            $"Template '{name}' has no block tile appearance in the template table; it cannot be " +
            "rendered as a block.");
    }

    /// <summary>
    ///     Blends a resolved face onto the output image at a block-aligned rectangle.
    /// </summary>
    /// <param name="face">Resolved face, or null for nothing.</param>
    /// <param name="pixels">Output RGB buffer.</param>
    /// <param name="width">Output width in pixels.</param>
    /// <param name="px">Left pixel of the face rectangle.</param>
    /// <param name="py">Top pixel of the face rectangle.</param>
    /// <param name="ppb">Face rectangle size in pixels.</param>
    private static void Blend(ResolvedFace? face, byte[] pixels, int width, int px, int py, int ppb)
    {
        if (face is null) return;

        foreach (var slice in face.Slices)
        {
            var sheet = slice.Sheet.Pixels;
            var sheetWidth = slice.Sheet.Width;
            for (var dy = 0; dy < ppb; ++dy)
            {
                var sy = slice.Y + dy * slice.Height / ppb;
                var dst = ((py + dy) * width + px) * 3;
                for (var dx = 0; dx < ppb; ++dx)
                {
                    var sx = slice.X + dx * slice.Width / ppb;
                    var src = (sy * sheetWidth + sx) * 4;
                    var alpha = sheet[src + 3];
                    if (alpha == 255)
                    {
                        pixels[dst] = sheet[src];
                        pixels[dst + 1] = sheet[src + 1];
                        pixels[dst + 2] = sheet[src + 2];
                    }
                    else if (alpha != 0)
                    {
                        pixels[dst] = BlendChannel(sheet[src], pixels[dst], alpha);
                        pixels[dst + 1] = BlendChannel(sheet[src + 1], pixels[dst + 1], alpha);
                        pixels[dst + 2] = BlendChannel(sheet[src + 2], pixels[dst + 2], alpha);
                    }

                    dst += 3;
                }
            }
        }
    }

    /// <summary>
    ///     Source-over blend of one channel.
    /// </summary>
    /// <param name="source">Source channel value.</param>
    /// <param name="destination">Destination channel value.</param>
    /// <param name="alpha">Source alpha, 0..255.</param>
    /// <returns>Blended channel value.</returns>
    private static byte BlendChannel(byte source, byte destination, int alpha)
    {
        return (byte)((source * alpha + destination * (255 - alpha) + 127) / 255);
    }

    /// <summary>
    ///     Loads the 3x3 segment neighbourhood covering the Z range.
    /// </summary>
    /// <param name="stagingDirectory">Staging directory holding <c>segments/</c>.</param>
    /// <param name="centerX">Any world block inside the center segment.</param>
    /// <param name="centerY">Any world block inside the center segment.</param>
    /// <param name="minZ">Lowest Z.</param>
    /// <param name="maxZ">Highest Z.</param>
    /// <returns>Loaded segments keyed by segment index.</returns>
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
    /// <param name="segments">Loaded segments.</param>
    /// <param name="x">World X.</param>
    /// <param name="y">World Y.</param>
    /// <param name="z">World Z.</param>
    /// <returns>Template entity ID, or air.</returns>
    private static ulong Lookup(Dictionary<(int, int, int), DecodedSegment> segments,
        int x, int y, int z)
    {
        if (!segments.TryGetValue((x >> 5, y >> 5, z >> 5), out var segment))
        {
            return DecodedSegment.Air;
        }

        return segment.At(x, y, z);
    }
}
