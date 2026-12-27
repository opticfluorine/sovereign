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

namespace Sovereign.WorldGen.Output;

/// <summary>
///     One decoded world segment: every cell resolved to its block template entity ID,
///     or zero for air. Decoded from the staged blob the server would load, so that
///     inspection reflects committed output rather than the in-memory column model.
/// </summary>
public sealed class DecodedSegment
{
    /// <summary>
    ///     Sentinel template entity ID for an air cell.
    /// </summary>
    public const ulong Air = 0;

    /// <summary>
    ///     Segment length in blocks.
    /// </summary>
    public const int Length = 32;

    private readonly ulong[] cells = new ulong[Length * Length * Length];

    /// <summary>
    ///     World segment X index.
    /// </summary>
    public required int SegmentX { get; init; }

    /// <summary>
    ///     World segment Y index.
    /// </summary>
    public required int SegmentY { get; init; }

    /// <summary>
    ///     World segment Z index.
    /// </summary>
    public required int SegmentZ { get; init; }

    /// <summary>
    ///     Gets the template entity ID of a cell, or <see cref="Air" />.
    /// </summary>
    /// <param name="dx">X offset within the segment, 0..31.</param>
    /// <param name="dy">Y offset within the segment, 0..31.</param>
    /// <param name="dz">Z offset within the segment, 0..31.</param>
    /// <returns>Template entity ID, or zero for air.</returns>
    public ulong this[int dx, int dy, int dz]
    {
        get => cells[Index(dx, dy, dz)];
        private set => cells[Index(dx, dy, dz)] = value;
    }

    /// <summary>
    ///     Gets the template entity ID of a block by world position, or
    ///     <see cref="Air" /> when the position lies outside this segment.
    /// </summary>
    /// <param name="x">World X.</param>
    /// <param name="y">World Y.</param>
    /// <param name="z">World Z.</param>
    /// <returns>Template entity ID, or zero for air or out of segment.</returns>
    public ulong At(int x, int y, int z)
    {
        var (dx, dy, dz) = (x - SegmentX * Length, y - SegmentY * Length, z - SegmentZ * Length);
        if (dx < 0 || dy < 0 || dz < 0 || dx >= Length || dy >= Length || dz >= Length) return Air;
        return cells[Index(dx, dy, dz)];
    }

    /// <summary>
    ///     Decodes a staged segment blob. Plane defaults fill the grid first and explicit
    ///     plane entries override them, which is the loader's resolution order.
    /// </summary>
    /// <param name="segmentsDirectory">Directory holding <c>{sx}_{sy}_{sz}.bin</c> blobs.</param>
    /// <param name="segmentX">World segment X index.</param>
    /// <param name="segmentY">World segment Y index.</param>
    /// <param name="segmentZ">World segment Z index.</param>
    /// <returns>Decoded segment.</returns>
    /// <exception cref="FileNotFoundException">When the blob does not exist.</exception>
    public static DecodedSegment Read(string segmentsDirectory, int segmentX, int segmentY,
        int segmentZ)
    {
        var path = Path.Combine(segmentsDirectory, $"{segmentX}_{segmentY}_{segmentZ}.bin");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Staged segment blob not found: {path}");
        }

        var data = MessageConfig.DeserializeMsgPack<WorldSegmentBlockData>(File.ReadAllBytes(path))
                   ?? throw new InvalidDataException($"Segment blob at {path} is empty.");
        var segment = new DecodedSegment
        {
            SegmentX = segmentX,
            SegmentY = segmentY,
            SegmentZ = segmentZ
        };

        for (var dz = 0; dz < Length; ++dz)
        {
            var planeDefault = data.DefaultsPerPlane[dz];
            var id = BlockIdOf(planeDefault);
            for (var dy = 0; dy < Length; ++dy)
            {
                for (var dx = 0; dx < Length; ++dx)
                {
                    segment[dx, dy, dz] = id;
                }
            }
        }

        foreach (var plane in data.DataPlanes)
        {
            foreach (var line in plane.Lines)
            {
                foreach (var entry in line.BlockData)
                {
                    segment[entry.OffsetX, line.OffsetY, plane.OffsetZ] = BlockIdOf(entry.Data);
                }
            }
        }

        return segment;
    }

    /// <summary>
    ///     Whether a staged segment blob exists.
    /// </summary>
    /// <param name="segmentsDirectory">Segments directory.</param>
    /// <param name="segmentX">World segment X index.</param>
    /// <param name="segmentY">World segment Y index.</param>
    /// <param name="segmentZ">World segment Z index.</param>
    /// <returns>true when the blob exists.</returns>
    public static bool Exists(string segmentsDirectory, int segmentX, int segmentY, int segmentZ)
    {
        return File.Exists(Path.Combine(segmentsDirectory,
            $"{segmentX}_{segmentY}_{segmentZ}.bin"));
    }

    /// <summary>
    ///     Resolves a block data entry to a template entity ID, or air.
    /// </summary>
    /// <param name="block">Block data entry.</param>
    /// <returns>Template entity ID, or zero for air.</returns>
    private static ulong BlockIdOf(BlockData block)
    {
        return block.BlockType == BlockDataType.Air
            ? Air
            : EntityConstants.FirstTemplateEntityId + block.TemplateIdOffset;
    }

    /// <summary>
    ///     Plane-major cell index, matching the assembler and the runtime generator.
    /// </summary>
    private static int Index(int dx, int dy, int dz)
    {
        return dz * Length * Length + dy * Length + dx;
    }
}
