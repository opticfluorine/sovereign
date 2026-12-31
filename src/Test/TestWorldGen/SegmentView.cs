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
using Sovereign.EngineCore.Components.Types;
using Sovereign.EngineCore.Entities;
using Sovereign.EngineCore.Network;
using Sovereign.EngineCore.Systems.WorldManagement;
using Sovereign.WorldGen;
using Sovereign.WorldGen.Caves;
using Sovereign.WorldGen.Output;

namespace TestWorldGen;

/// <summary>
///     Decoded view of one committed world segment: every cell resolved to a block
///     template name or <see cref="Air" />. Built from the staged blob so that tests
///     assert against the artifact the server would actually load, not the in-memory
///     column model that produced it.
/// </summary>
public sealed class SegmentView
{
    /// <summary>
    ///     Sentinel for an air cell.
    /// </summary>
    public const string Air = "\0air";

    /// <summary>
    ///     Segment side length in blocks.
    /// </summary>
    private const int Side = 32;

    /// <summary>
    ///     Per-cell template names indexed by local (dx, dy, dz). A flat array rather than
    ///     a dictionary: the retained-plan fixture caches every decoded segment it reads,
    ///     and with the 44-height cap a sampled-column walk touches four z-layers of segments
    ///     (thousands of views); one dictionary per 32^3 segment does not fit on a small host.
    /// </summary>
    private readonly string?[] cells = new string?[Side * Side * Side];

    private SegmentView(int segmentX, int segmentY, int segmentZ)
    {
        SegmentX = segmentX;
        SegmentY = segmentY;
        SegmentZ = segmentZ;
    }

    /// <summary>
    ///     World segment X index.
    /// </summary>
    public int SegmentX { get; }

    /// <summary>
    ///     World segment Y index.
    /// </summary>
    public int SegmentY { get; }

    /// <summary>
    ///     World segment Z index.
    /// </summary>
    public int SegmentZ { get; }

    /// <summary>
    ///     Gets the block at a world position: the template name, or <see cref="Air" />.
    /// </summary>
    /// <param name="x">World X.</param>
    /// <param name="y">World Y.</param>
    /// <param name="z">World Z.</param>
    /// <returns>Template name or <see cref="Air" />.</returns>
    public string this[int x, int y, int z]
    {
        get
        {
            var dx = x - SegmentX * Side;
            var dy = y - SegmentY * Side;
            var dz = z - SegmentZ * Side;
            if (dx < 0 || dx >= Side || dy < 0 || dy >= Side || dz < 0 || dz >= Side) return Air;
            return cells[(dz * Side + dy) * Side + dx] ?? Air;
        }
    }

    /// <summary>
    ///     Decodes a staged segment blob to per-cell template names. The palette is
    ///     reconstructed from the resolved template set so that names are stable across
    ///     assembler palette-order changes.
    /// </summary>
    /// <param name="stagingDirectory">Plan staging directory holding <c>segments/</c>.</param>
    /// <param name="segmentX">World segment X index.</param>
    /// <param name="segmentY">World segment Y index.</param>
    /// <param name="segmentZ">World segment Z index.</param>
    /// <param name="templates">Resolved templates of the plan, used to name palette entries.</param>
    /// <returns>Decoded segment.</returns>
    public static SegmentView Read(string stagingDirectory, int segmentX, int segmentY,
        int segmentZ, WorldGenResolvedTemplates templates)
    {
        var path = Path.Combine(stagingDirectory, "segments",
            $"{segmentX}_{segmentY}_{segmentZ}.bin");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Staged segment blob not found: {path}");
        }

        var data = MessageConfig.DeserializeMsgPack<WorldSegmentBlockData>(
            File.ReadAllBytes(path))!;
        var view = new SegmentView(segmentX, segmentY, segmentZ);
        var namesById = new Dictionary<ulong, string>();
        foreach (var (name, id) in templates.IdsByName)
        {
            namesById[id] = name;
        }

        void Place(int dx, int dy, int dz, BlockData block)
        {
            view.cells[(dz * Side + dy) * Side + dx] = block.BlockType == BlockDataType.Air
                ? Air
                : namesById.GetValueOrDefault(
                    EntityConstants.FirstTemplateEntityId + block.TemplateIdOffset,
                    "#" + block.TemplateIdOffset);
        }

        for (var dz = 0; dz < Side; ++dz)
        {
            var planeDefault = data.DefaultsPerPlane[dz];
            for (var dy = 0; dy < Side; ++dy)
            {
                for (var dx = 0; dx < Side; ++dx)
                {
                    Place(dx, dy, dz, planeDefault);
                }
            }
        }

        foreach (var plane in data.DataPlanes)
        {
            foreach (var line in plane.Lines)
            {
                foreach (var entry in line.BlockData)
                {
                    Place(entry.OffsetX, line.OffsetY, plane.OffsetZ, entry.Data);
                }
            }
        }

        return view;
    }

    /// <summary>
    ///     Determines whether the assembler was entitled to carve a cell: an open level
    ///     cell within its carve range, a level path cell, a surface mouth, or an entrance
    ///     tube cell. Mirrors <c>SegmentAssembler.CarveCaves</c>; allocates nothing.
    /// </summary>
    /// <param name="caves">Cave map of the plan, or null.</param>
    /// <param name="x">Footprint-local X.</param>
    /// <param name="y">Footprint-local Y.</param>
    /// <param name="z">Absolute Z.</param>
    /// <returns>true if the cell may legitimately be air below the surface.</returns>
    public static bool IsCarved(CaveMap? caves, int x, int y, int z)
    {
        if (caves is null) return false;

        foreach (var level in caves.Levels)
        {
            if (!level.Open[x, y]) continue;
            var floor = level.FloorZ[x, y];
            if (z >= floor + 1 && z <= floor + level.CarveHeight[x, y]) return true;
        }

        foreach (var path in caves.LevelPaths)
        {
            foreach (var cell in path.Cells)
            {
                if (cell.X != x || cell.Y != y) continue;
                if (z >= cell.FloorZ + 1 && z <= cell.FloorZ + cell.Height) return true;
            }
        }

        foreach (var mouth in caves.MouthList)
        {
            if (x < mouth.X || x > mouth.X + 1 || y < mouth.Y || y > mouth.Y + 1) continue;
            if (mouth.Columns.Count == 0)
            {
                if (z >= mouth.FloorZ + 1 && z <= mouth.SurfaceZ) return true;
                continue;
            }

            foreach (var column in mouth.Columns)
            {
                if (column.X != x || column.Y != y) continue;
                foreach (var stepZ in column.StepZs)
                {
                    if (z >= stepZ + 1 && z <= stepZ + mouth.Headroom) return true;
                }
            }
        }

        foreach (var tube in caves.Entrances)
        {
            foreach (var cell in tube.Cells)
            {
                if (cell.X != x || cell.Y != y) continue;
                if (z >= cell.FloorZ + 1 && z <= cell.FloorZ + cell.Height) return true;
            }
        }

        return false;
    }
}
