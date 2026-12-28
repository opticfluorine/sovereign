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
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Sovereign.WorldGen.Output;
using Xunit;
using PngDecoder = Sovereign.WorldGen.Output.PngReader;

namespace TestWorldGen;

/// <summary>
///     Tests for the in-game view renderer and its supporting loaders: PNG decoding of
///     the client's spritesheets, the seed-derived block template table, tile context
///     matching, and the 3/4 projection/draw order.
/// </summary>
public sealed class TestInGameView : IDisposable
{
    private const int BlockSide = SegmentSliceRenderer.BlockSide;

    private readonly string root = Path.Combine(Path.GetTempPath(),
        "wg-ingameview-" + Guid.NewGuid().ToString("N"));

    public TestInGameView()
    {
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, true);
        }
        catch (IOException)
        {
            // Best effort cleanup of the temp tree.
        }
    }

    // ------------------------------------------------------------ PNG reader

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(2, 4)]
    [InlineData(6, 0)]
    [InlineData(6, 1)]
    [InlineData(6, 2)]
    [InlineData(6, 3)]
    [InlineData(6, 4)]
    public void PngReader_DecodesTruecolorAndAlphaWithEveryFilter(int colorType, int filter)
    {
        const int width = 5;
        const int height = 4;
        var channels = colorType == 6 ? 4 : 3;
        var raw = new byte[width * height * channels];
        for (var i = 0; i < raw.Length; ++i) raw[i] = (byte)(i * 37 + 11);

        var png = EncodePng(width, height, colorType, raw, filter);
        var image = PngDecoder.Decode(png);

        Assert.Equal(width, image.Width);
        Assert.Equal(height, image.Height);
        for (var i = 0; i < width * height; ++i)
        {
            Assert.Equal(raw[i * channels], image.Pixels[i * 4]);
            Assert.Equal(raw[i * channels + 1], image.Pixels[i * 4 + 1]);
            Assert.Equal(raw[i * channels + 2], image.Pixels[i * 4 + 2]);
            Assert.Equal(channels == 4 ? raw[i * channels + 3] : (byte)255, image.Pixels[i * 4 + 3]);
        }
    }

    [Fact]
    public void PngReader_RejectsIndexedAndForeignData()
    {
        Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(new byte[] { 1, 2, 3, 4 }));

        // Fit a valid IHDR with colour type 3 (indexed): rejected before any unfiltering.
        const int paletteType = 3;
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), 1);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 8;
        header[9] = paletteType;
        var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }
            .Concat(Chunk("IHDR", header))
            .Concat(Chunk("IEND", Array.Empty<byte>()))
            .ToArray();
        Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(png));
    }

    // ------------------------------------------------------------ template table

    [Fact]
    public void BlockTemplateTable_ReadsTheServerSeedMigration()
    {
        var table = BlockTemplateTable.LoadFromSeedSql(
            Path.Combine("Migrations", "Full", "Full_sqlite.sql"));

        Assert.Equal(new BlockTemplateAppearance(3, 2), table.Find("Grass"));
        Assert.Equal(new BlockTemplateAppearance(1, 0), table.Find("Water"));
        Assert.Equal(new BlockTemplateAppearance(13, 12), table.Find("Bedrock"));
        Assert.Equal(new BlockTemplateAppearance(10, 9), table.Find("Basalt"));
        Assert.Equal(new BlockTemplateAppearance(3, 2), table.Find("grass"));
        // Decoration placeholders are seeded as NPC templates with no tile IDs.
        Assert.Null(table.Find("Oak Tree"));
        Assert.Null(table.Find("Sword"));
        Assert.True(table.Count >= 15);
    }

    [Fact]
    public void BlockTemplateTable_ParsesQuotedNamesAndRejectsEmptySql()
    {
        var table = BlockTemplateTable.ParseSeedSql("""
            INSERT INTO Entity (id, name, front_tile_id, top_tile_id, cast_block_shadows)
            VALUES (0x7FFE000000000000, 'Dead Bush', 4, 5, 1);
            INSERT INTO Entity (id, name, entity_type, stackable)
            VALUES (0x7FFE000000000001, 'Shield', 1, NULL);
            """);

        Assert.Equal(new BlockTemplateAppearance(4, 5), table.Find("Dead Bush"));
        Assert.Null(table.Find("Shield"));
        Assert.Equal(1, table.Count);
        Assert.Throws<InvalidDataException>(() => BlockTemplateTable.ParseSeedSql("-- nothing here"));
    }

    // ------------------------------------------------------------ sprite catalog

    [Fact]
    public void Catalog_ResolvesContextByPriorityThenWildcard()
    {
        var builder = new ClientDataBuilder();
        var tinted = builder.AddSprite(200, 0, 0);
        var plain = builder.AddSprite(0, 200, 0);
        var edge = builder.AddSprite(0, 0, 200);
        var tintedAnim = builder.AddAnimated(1, tinted);
        var plainAnim = builder.AddAnimated(1, plain);
        var edgeAnim = builder.AddAnimated(1, edge);

        // Tile sprite 0: a specific context (north neighbour is tile sprite 1) above the
        // all-wildcard default.
        var specific = ClientDataBuilder.Context(1, -3, -3, -3, -3, -3, -3, -3,
            new[] { edgeAnim });
        var wildcard = ClientDataBuilder.WildcardContext(new[] { tintedAnim });
        builder.AddTileSprite(specific, wildcard);

        // Tile sprite 1: an Empty-north context above the default.
        var emptyNorth = ClientDataBuilder.Context(-1, -3, -3, -3, -3, -3, -3, -3,
            new[] { plainAnim });
        builder.AddTileSprite(emptyNorth, ClientDataBuilder.WildcardContext(new[] { tintedAnim }));

        var catalog = ClientSpriteCatalog.Load(builder.Build(root));

        var withNorthBlock = new TileNeighbourKey(1, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);
        Assert.Equal(edge, catalog.Resolve(0, withNorthBlock, false, 0).Slices[0].X);

        var withNorthAir = new TileNeighbourKey(-1, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);
        Assert.Equal(tinted, catalog.Resolve(0, withNorthAir, false, 0).Slices[0].X);

        var otherNorth = new TileNeighbourKey(-1, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);
        Assert.Equal(plain, catalog.Resolve(1, otherNorth, false, 0).Slices[0].X);
    }

    [Fact]
    public void Catalog_EqualWildcardContextsPreferHigherNorthPattern()
    {
        var builder = new ClientDataBuilder();
        var a = builder.AddSprite(10, 0, 0);
        var b = builder.AddSprite(20, 0, 0);
        var c = builder.AddSprite(30, 0, 0);
        var animA = builder.AddAnimated(1, a);
        var animB = builder.AddAnimated(1, b);
        var animC = builder.AddAnimated(1, c);

        // Two contexts with the same wildcard count (7 each); the one with a non-wildcard
        // north pattern sorts first, matching the client's SortContexts order.
        var northPattern = ClientDataBuilder.Context(2, -3, -3, -3, -3, -3, -3, -3, new[] { animA });
        var eastPattern = ClientDataBuilder.Context(-3, -3, 2, -3, -3, -3, -3, -3, new[] { animB });
        builder.AddTileSprite(eastPattern, northPattern, ClientDataBuilder.WildcardContext(new[] { animC }));

        var catalog = ClientSpriteCatalog.Load(builder.Build(root));
        var neighbours = new TileNeighbourKey(2, -3, 2, -3, -3, -3, -3, -3, TileDirection.None);
        Assert.Equal(a, catalog.Resolve(0, neighbours, false, 0).Slices[0].X);
    }

    [Fact]
    public void Catalog_SelectsObscuredSpritesAndAnimationFrames()
    {
        var builder = new ClientDataBuilder();
        var normal0 = builder.AddSprite(100, 0, 0);
        var normal1 = builder.AddSprite(110, 0, 0);
        var obscured = builder.AddSprite(200, 0, 0);
        var normalAnim = builder.AddAnimated(1000, normal0, normal1);
        var obscuredAnim = builder.AddAnimated(1, obscured);
        builder.AddTileSprite(ClientDataBuilder.WildcardContext(new[] { normalAnim }, new[] { obscuredAnim }));

        var catalog = ClientSpriteCatalog.Load(builder.Build(root));
        var none = new TileNeighbourKey(-3, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);

        Assert.Equal(normal0, catalog.Resolve(0, none, false, 0).Slices[0].X);
        Assert.Equal(normal1, catalog.Resolve(0, none, false, 1000).Slices[0].X);
        Assert.Equal(normal0, catalog.Resolve(0, none, false, 2000).Slices[0].X);
        Assert.Equal(obscured, catalog.Resolve(0, none, true, 0).Slices[0].X);
    }

    [Fact]
    public void Catalog_OpaqueRequiresAFullyOpaqueSprite()
    {
        var builder = new ClientDataBuilder();
        var clear = builder.AddSprite(50, 0, 0, 128);
        var solid = builder.AddSprite(60, 0, 0, 255);
        var clearAnim = builder.AddAnimated(1, clear);
        var solidAnim = builder.AddAnimated(1, solid);

        // Tile sprite 0: north block -> one solid sprite; otherwise a translucent one.
        var solidNorth = ClientDataBuilder.Context(1, -3, -3, -3, -3, -3, -3, -3, new[] { solidAnim });
        builder.AddTileSprite(solidNorth, ClientDataBuilder.WildcardContext(new[] { clearAnim }));

        var catalog = ClientSpriteCatalog.Load(builder.Build(root));
        var solidKey = new TileNeighbourKey(1, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);
        var clearKey = new TileNeighbourKey(-1, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);

        Assert.True(catalog.Resolve(0, solidKey, false, 0).Opaque);
        Assert.False(catalog.Resolve(0, clearKey, false, 0).Opaque);
    }

    [Fact]
    public void Catalog_RejectsUnknownTileSprite()
    {
        var builder = new ClientDataBuilder();
        var sprite = builder.AddSprite(1, 2, 3);
        builder.AddTileSprite(ClientDataBuilder.WildcardContext(new[] { builder.AddAnimated(1, sprite) }));
        var catalog = ClientSpriteCatalog.Load(builder.Build(root));
        var none = new TileNeighbourKey(-3, -3, -3, -3, -3, -3, -3, -3, TileDirection.None);
        Assert.Throws<InvalidDataException>(() => catalog.Resolve(99, none, false, 0));
    }

    // ------------------------------------------------------------ renderer

    [Fact]
    public void Render_FlatGroundDrawsTopFacesWithNearEdgeFrontFace()
    {
        var catalog = ColourCatalog(out var colours);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [1] = "Stone"
        }, 1);

        var image = renderer.Render((x, y, z) =>
            x >= 0 && x < BlockSide && y >= 0 && y < BlockSide && z == 0 ? 1UL : 0UL,
            0, 0, 0, 0);

        Assert.Equal(BlockSide, image.Width);
        Assert.Equal(BlockSide + 1, image.Height);
        // Top row (screen-up 96) is the top face of the farthest block row; the bottom row
        // is the front face of the nearest block row, trimmed at the window edge.
        AssertPixel(image, 0, 0, colours[2]);
        AssertPixel(image, 0, BlockSide - 1, colours[2]);
        AssertPixel(image, 0, BlockSide, colours[1]);
        AssertPixel(image, BlockSide - 1, BlockSide, colours[1]);
    }

    [Fact]
    public void Render_RisingCliffShowsTheWallFaces()
    {
        var catalog = ColourCatalog(out var colours);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [1] = "Stone"
        }, 1);

        // Ground at z=0 for y <= 10; a three-block wall at y = 11 whose column reaches z=3.
        var image = renderer.Render((x, y, z) =>
        {
            if (x < 0 || x >= BlockSide || y < 0 || y >= BlockSide) return 0UL;
            if (y <= 10 && z == 0) return 1UL;
            if (y == 11 && z >= 0 && z <= 3) return 1UL;
            return 0UL;
        }, 0, 0, 0, 3);

        var rows = BlockSide + 3 + 1;
        Assert.Equal(rows, image.Height);
        // Screen-up 12..14 are the exposed wall faces of the y=11 column (front faces win
        // their tie against the top face of the block beneath them); screen-up 11 is the
        // ground top face in front of the wall.
        AssertPixel(image, 0, rows - 1 - 11, colours[2]);
        AssertPixel(image, 0, rows - 1 - 12, colours[1]);
        AssertPixel(image, 0, rows - 1 - 13, colours[1]);
        AssertPixel(image, 0, rows - 1 - 14, colours[1]);
        // The wall's own top face sits above the wall faces.
        AssertPixel(image, 0, rows - 1 - 15, colours[2]);
        // Below the ground surface the near-edge front face of the y=0 column shows.
        AssertPixel(image, 0, rows - 1, colours[1]);
    }

    [Fact]
    public void Render_FlipY_MirrorsTheWindowInYWithoutFlippingTheFaces()
    {
        var catalog = ColourCatalog(out var colours);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [1] = "Stone"
        }, 1);

        ulong World(int x, int y, int z)
        {
            if (x < 0 || x >= BlockSide || y < 0 || y >= BlockSide) return 0UL;
            if (z == 0) return 1UL;
            if (y == 11 && z >= 1 && z <= 3) return 1UL;
            return 0UL;
        }

        var original = renderer.Render(World, 0, 0, 0, 3);
        var flipped = renderer.Render(World, 0, 0, 0, 3, flipY: true);
        var mirroredWorld = renderer.Render((x, y, z) => World(x, BlockSide - 1 - y, z), 0, 0, 0, 3);

        // flipY is a re-render of the Y-mirrored window, not a vertical flip of the
        // finished image: it equals the ordinary render of the mirrored world.
        Assert.Equal(mirroredWorld.Height, flipped.Height);
        Assert.Equal(mirroredWorld.Pixels, flipped.Pixels);

        var flippedByImage = new byte[original.Pixels.Length];
        var stride = original.Width * 3;
        for (var row = 0; row < original.Height; ++row)
        {
            Array.Copy(original.Pixels, row * stride, flippedByImage,
                (original.Height - 1 - row) * stride, stride);
        }

        Assert.NotEqual(flippedByImage, flipped.Pixels);

        // The wall column sits at y = 84 in the mirrored window (was y = 11) and is still
        // drawn upright: ground top face at screen-up 84, wall front faces at 85..87, wall
        // top face at 88.
        var rows = flipped.Height;
        AssertPixel(flipped, 0, rows - 1 - 84, colours[2]);
        AssertPixel(flipped, 0, rows - 1 - 85, colours[1]);
        AssertPixel(flipped, 0, rows - 1 - 87, colours[1]);
        AssertPixel(flipped, 0, rows - 1 - 88, colours[2]);
    }

    [Fact]
    public void Render_WallHidesBlockDirectlyBehindIt()
    {
        var catalog = ColourCatalog(out var colours);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [1] = "Stone"
        }, 1);

        // A solid wall column at y=5, z=0..3, and a lone block tucked behind it at
        // (0, 6, 0). Every screen cell the tucked block could claim is already covered by
        // the nearer wall faces.
        var image = renderer.Render((x, y, z) =>
        {
            if (x != 0) return 0UL;
            if (y == 5 && z >= 0 && z <= 3) return 1UL;
            if (y == 6 && z == 0) return 1UL;
            return 0UL;
        }, 0, 0, 0, 3);

        var rows = image.Height;
        // Wall front faces at screen-up 5..8; wall top face at screen-up 9.
        for (var su = 5; su <= 8; ++su) AssertPixel(image, 0, rows - 1 - su, colours[1]);
        AssertPixel(image, 0, rows - 1 - 9, colours[2]);
        // Nothing else in column 0 is lit: the tucked block and the space above are hidden
        // or empty.
        AssertPixel(image, 0, rows - 1 - 4, new Rgba(8, 8, 12));
        AssertPixel(image, 0, rows - 1 - 10, new Rgba(8, 8, 12));
    }

    [Fact]
    public void Render_TranslucentFaceBlendsOverWhatIsBehindIt()
    {
        var catalog = ColourCatalog(out var colours);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [1] = "Stone",
            [2] = "Glass"
        }, 1);

        // Stone block at (0, 6, 0) and a glass block at (0, 5, 0) in front of it; the glass
        // top face (screen-up 6) is translucent and blends over the stone front face (also
        // screen-up 6).
        var image = renderer.Render((x, y, z) =>
        {
            if (x != 0) return 0UL;
            if (y == 5 && z == 0) return 2UL;
            if (y == 6 && z == 0) return 1UL;
            return 0UL;
        }, 0, 0, 0, 0);

        var rows = image.Height; // 97
        var glassTop = colours[4];
        var stoneFront = colours[1];
        var expected = Blend(stoneFront, glassTop);
        AssertPixel(image, 0, rows - 1 - 6, expected);
    }

    [Fact]
    public void Render_TopFaceContextSeesTheBlockNorthInY()
    {
        var builder = new ClientDataBuilder();
        var plain = builder.AddSprite(10, 120, 10);
        var capped = builder.AddSprite(120, 10, 10);
        var plainAnim = builder.AddAnimated(1, plain);
        var cappedAnim = builder.AddAnimated(1, capped);
        // Tile sprite 0: a north neighbour of tile sprite 0 changes the sprite.
        var northPresent = ClientDataBuilder.Context(0, -3, -3, -3, -3, -3, -3, -3, new[] { cappedAnim });
        builder.AddTileSprite(northPresent, ClientDataBuilder.WildcardContext(new[] { plainAnim }));
        var catalog = ClientSpriteCatalog.Load(builder.Build(root));
        var sql = """
            INSERT INTO Entity (id, name, front_tile_id, top_tile_id, cast_block_shadows)
            VALUES (0x7FFE000000000000, 'Stone', 0, 0, 1);
            """;
        var renderer = new InGameViewRenderer(catalog, BlockTemplateTable.ParseSeedSql(sql),
            new Dictionary<ulong, string> { [1] = "Stone" }, 1);

        // Row y=0 has a block at y=1 (north), row y=2 has none.
        var image = renderer.Render((x, y, z) =>
            x == 0 && z == 0 && (y == 0 || y == 1 || y == 2) ? 1UL : 0UL, 0, 0, 0, 0);
        var rows = image.Height;
        AssertPixel(image, 0, rows - 1 - 1, new Rgba(120, 10, 10)); // top of y=0 sees y=1
        AssertPixel(image, 0, rows - 1 - 2, new Rgba(120, 10, 10)); // top of y=1 sees y=2
        AssertPixel(image, 0, rows - 1 - 3, new Rgba(10, 120, 10)); // top of y=2 sees air
    }

    [Fact]
    public void Render_WindowEdgeAirProducesBackground()
    {
        var catalog = ColourCatalog(out var colours);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [1] = "Stone"
        }, 1);

        var image = renderer.Render((_, _, _) => 0UL, 0, 0, 0, 0);
        Assert.Equal(BlockSide, image.Width);
        Assert.Equal(BlockSide + 1, image.Height);
        var background = new Rgba(8, 8, 12);
        AssertPixel(image, 0, 0, background);
        AssertPixel(image, BlockSide - 1, image.Height - 1, background);
        for (var i = 0; i < image.Pixels.Length; i += 3)
        {
            Assert.Equal(background.R, image.Pixels[i]);
            Assert.Equal(background.G, image.Pixels[i + 1]);
            Assert.Equal(background.B, image.Pixels[i + 2]);
        }
    }

    [Fact]
    public void Render_RejectsBlockTemplateWithoutAppearance()
    {
        var catalog = ColourCatalog(out _);
        var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
        {
            [7] = "Mystery"
        }, 1);
        var exception = Assert.Throws<InvalidDataException>(() =>
            renderer.Render((x, y, z) => x == 0 && y == 0 && z == 0 ? 7UL : 0UL, 0, 0, 0, 0));
        Assert.Contains("Mystery", exception.Message);
    }

    [Fact]
    public void Render_MatchesTheClientDrawOrderOnRandomWorlds()
    {
        foreach (var seed in new[] { 1, 7, 42 })
        {
            var catalog = ColourCatalog(out var colours);
            var renderer = new InGameViewRenderer(catalog, Templates(), new Dictionary<ulong, string>
            {
                [1] = "Stone",
                [2] = "Glass"
            }, 1);

            const int maxZ = 4;
            var random = new Random(seed);
            var blocks = new ulong[8, 8, maxZ + 1];
            for (var x = 0; x < 8; ++x)
            {
                for (var y = 0; y < 8; ++y)
                {
                    for (var z = 0; z <= maxZ; ++z)
                    {
                        var roll = random.Next(10);
                        blocks[x, y, z] = roll < 5 ? 0UL : roll < 9 ? 1UL : 2UL;
                    }
                }
            }

            ulong BlockAt(int x, int y, int z)
            {
                if (x < 0 || x >= 8 || y < 0 || y >= 8 || z < 0 || z > maxZ) return 0UL;
                return blocks[x, y, z];
            }

            var image = renderer.Render(BlockAt, 0, 0, 0, maxZ);
            var oracle = Oracle(BlockAt, 0, 0, 0, maxZ, colours);
            Assert.Equal(oracle.Width, image.Width);
            Assert.Equal(oracle.Height, image.Height);
            for (var y = 0; y < image.Height; ++y)
            {
                for (var x = 0; x < image.Width; ++x)
                {
                    var offset = (y * image.Width + x) * 3;
                    var expected = (oracle.Pixels[offset], oracle.Pixels[offset + 1],
                        oracle.Pixels[offset + 2]);
                    var actual = (image.Pixels[offset], image.Pixels[offset + 1],
                        image.Pixels[offset + 2]);
                    if (expected != actual)
                    {
                        Assert.Fail(
                            $"seed {seed}: pixel ({x},{y}) expected {expected} but rendered {actual}.");
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------ helpers

    /// <summary>
    ///     Literal emulation of the client's world draw order for one screen column:
    ///     perspective line (x, y + z), near-to-far z-floor walk with opaque culling,
    ///     then the GPU's layer-ordered, depth-tested alpha compositing.
    /// </summary>
    private static PreviewImage Oracle(Func<int, int, int, ulong> blockAt, int originX, int originY,
        int minZ, int maxZ, Rgba[] colours)
    {
        var rows = BlockSide + (maxZ - minZ) + 1;
        var pixels = new byte[BlockSide * rows * 3];
        for (var i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = 8;
            pixels[i + 1] = 8;
            pixels[i + 2] = 12;
        }

        for (var sx = 0; sx < BlockSide; ++sx)
        {
            var x = originX + sx;
            for (var su = 0; su < rows; ++su)
            {
                var s = originY + minZ + su;
                var added = new List<(int Floor, int Order, Rgba Colour, bool Opaque)>();
                var foundOpaque = false;
                for (var f = maxZ + 1; f >= minZ; --f)
                {
                    var y = s - f;
                    Rgba? front = null;
                    Rgba? top = null;
                    if (f >= minZ && f <= maxZ)
                    {
                        var t = blockAt(x, y, f);
                        if (t != 0) front = FaceColour(t, false, colours);
                    }

                    if (f - 1 >= minZ && f - 1 <= maxZ)
                    {
                        var t = blockAt(x, y, f - 1);
                        if (t != 0) top = FaceColour(t, true, colours);
                    }

                    var opaqueThisDepth = foundOpaque;
                    if (front is { } frontColour && !foundOpaque)
                    {
                        added.Add((f, 1, frontColour, frontColour.A == 255));
                        opaqueThisDepth |= frontColour.A == 255;
                    }

                    if (top is { } topColour && !foundOpaque && !opaqueThisDepth)
                    {
                        added.Add((f, 0, topColour, topColour.A == 255));
                        opaqueThisDepth |= topColour.A == 255;
                    }

                    foundOpaque = opaqueThisDepth;
                }

                var r = 8;
                var g = 8;
                var b = 12;
                foreach (var face in added.OrderBy(f => f.Floor).ThenBy(f => f.Order))
                {
                    var (dstR, dstG, dstB) = (r, g, b);
                    r = (face.Colour.R * face.Colour.A + dstR * (255 - face.Colour.A) + 127) / 255;
                    g = (face.Colour.G * face.Colour.A + dstG * (255 - face.Colour.A) + 127) / 255;
                    b = (face.Colour.B * face.Colour.A + dstB * (255 - face.Colour.A) + 127) / 255;
                }

                var offset = ((rows - 1 - su) * BlockSide + sx) * 3;
                pixels[offset] = (byte)r;
                pixels[offset + 1] = (byte)g;
                pixels[offset + 2] = (byte)b;
            }
        }

        return new PreviewImage { Width = BlockSide, Height = rows, Pixels = pixels };
    }

    /// <summary>
    ///     Face colour for the standard test templates: Stone front = colour 1, top = 2;
    ///     Glass front = 3, top = 4.
    /// </summary>
    private static Rgba FaceColour(ulong templateId, bool isTop, Rgba[] colours)
    {
        var index = templateId == 1
            ? isTop ? 2 : 1
            : isTop ? 4 : 3;
        return colours[index];
    }

    private static Rgba Blend(Rgba destination, Rgba source)
    {
        byte Channel(byte s, byte d)
        {
            return (byte)((s * source.A + d * (255 - source.A) + 127) / 255);
        }

        return new Rgba(Channel(source.R, destination.R), Channel(source.G, destination.G),
            Channel(source.B, destination.B));
    }

    /// <summary>
    ///     Builds a colour catalog for the standard test templates: tile sprite 1 = red
    ///     (Stone front), 2 = green (Stone top), 3 = translucent blue (Glass front),
    ///     4 = translucent yellow (Glass top).
    /// </summary>
    private ClientSpriteCatalog ColourCatalog(out Rgba[] colours)
    {
        colours = new Rgba[]
        {
            new(0, 0, 0),
            new(255, 0, 0),
            new(0, 255, 0),
            new(0, 0, 255, 128),
            new(255, 255, 0, 128)
        };
        var builder = new ClientDataBuilder();
        foreach (var colour in colours)
        {
            var sprite = builder.AddSprite(colour.R, colour.G, colour.B, colour.A);
            var animated = builder.AddAnimated(1, sprite);
            builder.AddTileSprite(ClientDataBuilder.WildcardContext(new[] { animated }));
        }

        return ClientSpriteCatalog.Load(builder.Build(root));
    }

    /// <summary>
    ///     Block template table for the standard test templates.
    /// </summary>
    private static BlockTemplateTable Templates()
    {
        return BlockTemplateTable.ParseSeedSql("""
            INSERT INTO Entity (id, name, front_tile_id, top_tile_id, cast_block_shadows)
            VALUES (0x7FFE000000000000, 'Stone', 1, 2, 1);
            INSERT INTO Entity (id, name, front_tile_id, top_tile_id, cast_block_shadows)
            VALUES (0x7FFE000000000001, 'Glass', 3, 4, 1);
            """);
    }

    private static void AssertPixel(PreviewImage image, int x, int y, Rgba expected)
    {
        var offset = (y * image.Width + x) * 3;
        var actual = (image.Pixels[offset], image.Pixels[offset + 1], image.Pixels[offset + 2]);
        Assert.True(actual == (expected.R, expected.G, expected.B),
            $"pixel ({x},{y}) expected {expected} but was {actual}.");
    }

    /// <summary>
    ///     Encodes a PNG with a chosen scanline filter for decoder tests.
    /// </summary>
    private static byte[] EncodePng(int width, int height, int colorType, byte[] raw, int filter)
    {
        var channels = colorType == 6 ? 4 : 3;
        var stride = width * channels;
        var filtered = new byte[height * (stride + 1)];
        for (var y = 0; y < height; ++y)
        {
            filtered[y * (stride + 1)] = (byte)filter;
            for (var i = 0; i < stride; ++i)
            {
                int left = i >= channels ? raw[y * stride + i - channels] : 0;
                int up = y > 0 ? raw[(y - 1) * stride + i] : 0;
                int upLeft = y > 0 && i >= channels ? raw[(y - 1) * stride + i - channels] : 0;
                var predictor = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, upLeft),
                    _ => throw new ArgumentOutOfRangeException(nameof(filter))
                };
                filtered[y * (stride + 1) + 1 + i] = (byte)(raw[y * stride + i] - predictor);
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.NoCompression, true))
        {
            zlib.Write(filtered);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = (byte)colorType;

        var result = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        result.AddRange(Chunk("IHDR", header));
        result.AddRange(Chunk("IDAT", compressed.ToArray()));
        result.AddRange(Chunk("IEND", Array.Empty<byte>()));
        return result.ToArray();
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(0), data.Length);
        Encoding.ASCII.GetBytes(type, chunk.AsSpan(4, 4));
        data.CopyTo(chunk.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), Crc(type, data));
        return chunk;
    }

    private static uint Crc(string type, byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in Encoding.ASCII.GetBytes(type).Concat(data))
        {
            crc ^= b;
            for (var k = 0; k < 8; ++k)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }

    private static int Paeth(int left, int up, int upLeft)
    {
        var p = left + up - upLeft;
        var pa = Math.Abs(p - left);
        var pb = Math.Abs(p - up);
        var pc = Math.Abs(p - upLeft);
        if (pa <= pb && pa <= pc) return left;
        return pb <= pc ? up : upLeft;
    }

    private readonly record struct Rgba(byte R, byte G, byte B, byte A = 255);

    /// <summary>
    ///     Builds a minimal client Data tree on disk: every sprite is 1x1 on a single-row
    ///     spritesheet, so a sprite's column equals its ID.
    /// </summary>
    private sealed class ClientDataBuilder
    {
        private readonly List<object> animatedSprites = new();
        private readonly List<(byte R, byte G, byte B, byte A)> colours = new();
        private readonly List<object> sprites = new();
        private readonly List<object> tileSprites = new();

        public int AddSprite(byte r, byte g, byte b, byte a = 255)
        {
            var id = colours.Count;
            colours.Add((r, g, b, a));
            sprites.Add(new { Id = id, SpritesheetName = "sheet.png", Row = 0, Column = id });
            return id;
        }

        public int AddAnimated(ulong timestep, params int[] spriteIds)
        {
            var id = animatedSprites.Count;
            animatedSprites.Add(new
            {
                Id = id,
                Phases = new Dictionary<string, object>
                {
                    ["Default"] = new
                    {
                        AnimationTimestep = timestep,
                        Faces = new Dictionary<string, object>
                        {
                            ["South"] = new { SpriteIds = spriteIds }
                        }
                    }
                }
            });
            return id;
        }

        public int AddTileSprite(params object[] contexts)
        {
            var id = tileSprites.Count;
            tileSprites.Add(new { Id = id, TileContexts = contexts });
            return id;
        }

        public static object Context(int north, int northEast, int east, int southEast, int south,
            int southWest, int west, int northWest, int[] animatedIds, int[]? obscuredIds = null)
        {
            return new
            {
                NorthTileSpriteId = north,
                NortheastTileSpriteId = northEast,
                EastTileSpriteId = east,
                SoutheastTileSpriteId = southEast,
                SouthTileSpriteId = south,
                SouthwestTileSpriteId = southWest,
                WestTileSpriteId = west,
                NorthwestTileSpriteId = northWest,
                AnimatedSpriteIds = animatedIds,
                ObscuredAnimatedSpriteIds = obscuredIds ?? animatedIds
            };
        }

        public static object WildcardContext(int[] animatedIds, int[]? obscuredIds = null)
        {
            return Context(-3, -3, -3, -3, -3, -3, -3, -3, animatedIds, obscuredIds);
        }

        public string Build(string parentDirectory)
        {
            var dataDirectory = Path.Combine(parentDirectory, "Data-" + Guid.NewGuid().ToString("N"));
            var spriteDirectory = Path.Combine(dataDirectory, "Sprite");
            var sheetDirectory = Path.Combine(dataDirectory, "Spritesheet");
            Directory.CreateDirectory(spriteDirectory);
            Directory.CreateDirectory(sheetDirectory);

            var rgba = new byte[colours.Count * 4];
            for (var i = 0; i < colours.Count; ++i)
            {
                rgba[i * 4] = colours[i].R;
                rgba[i * 4 + 1] = colours[i].G;
                rgba[i * 4 + 2] = colours[i].B;
                rgba[i * 4 + 3] = colours[i].A;
            }

            File.WriteAllBytes(Path.Combine(sheetDirectory, "sheet.png"),
                EncodePng(colours.Count, 1, 6, rgba, 0));
            File.WriteAllText(Path.Combine(sheetDirectory, "sheet.json"), JsonSerializer.Serialize(new
            {
                Filename = "sheet.png",
                SpriteWidth = 1,
                SpriteHeight = 1,
                Author = "test",
                License = "CC0"
            }));
            File.WriteAllText(Path.Combine(spriteDirectory, "SpriteDefinitions.json"),
                JsonSerializer.Serialize(new { Sprites = sprites }));
            File.WriteAllText(Path.Combine(spriteDirectory, "AnimatedSpriteDefinitions.json"),
                JsonSerializer.Serialize(new { AnimatedSprites = animatedSprites }));
            File.WriteAllText(Path.Combine(spriteDirectory, "TileSpriteDefinitions.json"),
                JsonSerializer.Serialize(new { TileSprites = tileSprites }));
            return dataDirectory;
        }
    }
}
