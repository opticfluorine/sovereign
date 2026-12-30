// Sovereign Engine
// Copyright (c) 2026 opticfluorine
//
// Regression tests for PR #172 Finding 1: the non-seam edge margin must measure distance
// to the tiled world's outer border in world-relative coordinates, so a tiled world
// staged at a nonzero origin keeps its ocean frame at its own border.

using System;
using System.IO;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Terrain;
using Xunit;

namespace TestWorldGen;

/// <summary>
///     Regression tests for the tiled-world edge margin at nonzero world origins. Before
///     the fix, the non-seam branch of <c>TerrainFieldStack.EdgeScale</c> measured border
///     distance against absolute world coordinates divided by footprint extents, so a
///     tile placed at the world's outer border of a world staged at a nonzero origin got
///     no ocean frame there (seed 1424576336 measured 9/128 ocean cells in the border
///     column; the same tile at world origin (0,0) measured 128/128).
/// </summary>
public class TestTiledWorldEdgeMargin
{
    /// <summary>
    ///     Seed for the margin tests, drawn from the PR #172 seam-measurement runs.
    /// </summary>
    private const ulong Seed = 1424576336;

    /// <summary>
    ///     World extents shared by every case: one 128x128 tile inside a 2048x2048 world.
    ///     The world is far larger than the footprint so a tile's local border and the
    ///     world's outer border are distinct edges.
    /// </summary>
    private const int WorldSize = 2048;

    [Fact]
    public void TileAtWorldOrigin_ZeroStagedOrigin_HasFullOceanFrame()
    {
        // Control: with the world staged at (0,0) and the tile at the world's low corner,
        // the local border IS the world border, so every border cell must be ocean.
        var map = PlanTile(0, 0, 0, 0);

        AssertBorderAllOcean(map, "column 0", x => (x, 0));
        AssertBorderAllOcean(map, "row 0", y => (0, y));
    }

    [Fact]
    public void TileAtOuterBorder_NonZeroStagedOrigin_HasOceanFrameAtWorldBorder()
    {
        // The fixed case: the world is staged at (1000, 1000) and the tile sits at the
        // world's low corner, i.e. at absolute (1000, 1000). The world border is at
        // world-relative x=0, y=0, so the tile's own low border must carry the margin
        // even though the tile's absolute coordinates are 1000 blocks into world space.
        var map = PlanTile(1000, 1000, 1000, 1000);

        AssertBorderAllOcean(map, "column 0", x => (x, 0));
        AssertBorderAllOcean(map, "row 0", y => (0, y));
    }

    [Fact]
    public void TileAtOuterBorder_NegativeStagedOrigin_HasOceanFrameAtWorldBorder()
    {
        // The negative-origin case from the finding: a tiled world staged at a negative
        // origin must validate, plan, and keep its world-border ocean frame. Interior
        // edges must keep land, so the margin does not drown the whole tile (the
        // pre-fix formula produced negative distances here, which scaled every cell to
        // the border scale, not just the frame).
        var map = PlanTile(1000, -500, 1000, -500);

        AssertBorderAllOcean(map, "low border row", i => (i, 0));
        AssertBorderAllOcean(map, "low border column", i => (0, i));

        // High edges sit 1921 blocks from the world's high border in world-relative
        // coordinates — far outside the margin band, so they must keep land.
        var landColumn = CountLand(map, i => (map.Width - 1, i));
        var landRow = CountLand(map, i => (i, map.Height - 1));
        Assert.True(landColumn > 0,
            "The interior edge column of the negative-origin tile should keep land.");
        Assert.True(landRow > 0,
            "The interior edge row of the negative-origin tile should keep land.");
    }

    [Fact]
    public void TileAtWorldInterior_NonZeroStagedOrigin_InteriorEdgesStayLand()
    {
        // Interior edges of a tiled world (no seam margin) must stay at full
        // continentalness: a tile staged well inside a large world keeps land at its own
        // edges. Guards against the fix over-applying the margin at interior edges.
        var map = PlanTile(1000, 1000, 1000, 1000);

        // The tile's high edges (world-relative x=127, y=127 of a 2048 world) are 1921
        // blocks from the world's high border — far outside the margin band.
        var landColumn = CountLand(map, x => (map.Width - 1, x));
        var landRow = CountLand(map, y => (y, map.Height - 1));
        Assert.True(landColumn > 0,
            "The interior edge column should keep land; the margin must not apply there.");
        Assert.True(landRow > 0,
            "The interior edge row should keep land; the margin must not apply there.");
    }

    /// <summary>
    ///     Plans one 128x128 tile at the given world placement and returns its terrain map.
    /// </summary>
    /// <param name="tileX">Absolute world X of the tile's low corner.</param>
    /// <param name="tileY">Absolute world Y of the tile's low corner.</param>
    /// <param name="worldOriginX">Absolute world X of the tiled world's low corner.</param>
    /// <param name="worldOriginY">Absolute world Y of the tiled world's low corner.</param>
    /// <returns>Terrain map of the planned tile.</returns>
    private static TerrainMap PlanTile(int tileX, int tileY, int worldOriginX,
        int worldOriginY)
    {
        var profile = TestProfiles.CreateSmall128();
        var placement = new WorldPlacement(tileX, tileY, WorldSize, WorldSize, false,
            worldOriginX, worldOriginY);
        var staging = Path.Combine(Path.GetTempPath(), "worldgen-edge-margin-test",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var plan = new WorldGenPipeline().Plan(profile, "test128", Seed,
                tileX, tileY, Path.Combine(staging, "preview.png"), staging,
                TestResolvedTemplates.ForProfile(profile), null,
                CancellationToken.None, placement);
            return plan.Terrain;
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }

    /// <summary>
    ///     Asserts that every cell reached by the given probe is ocean.
    /// </summary>
    /// <param name="map">Terrain map.</param>
    /// <param name="what">Border description for the failure message.</param>
    /// <param name="cell">Probe from the running index to a (x, y) cell of the border.</param>
    private static void AssertBorderAllOcean(TerrainMap map, string what,
        Func<int, (int x, int y)> cell)
    {
        for (var i = 0; i < map.Width; ++i)
        {
            var (x, y) = cell(i);
            Assert.True(map.IsOcean[x, y],
                $"World-border ocean frame missing at {what} cell ({x}, {y}): the margin " +
                "must measure distance to the tiled world's outer border in " +
                "world-relative coordinates.");
        }
    }

    /// <summary>
    ///     Counts land cells reached by the given probe.
    /// </summary>
    /// <param name="map">Terrain map.</param>
    /// <param name="cell">Probe from the running index to a (x, y) cell.</param>
    /// <returns>Land cell count along the probed line.</returns>
    private static int CountLand(TerrainMap map, Func<int, (int x, int y)> cell)
    {
        var land = 0;
        for (var i = 0; i < map.Width; ++i)
        {
            var (x, y) = cell(i);
            if (!map.IsOcean[x, y]) ++land;
        }

        return land;
    }
}
