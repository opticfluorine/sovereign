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

namespace Sovereign.WorldGen;

/// <summary>
///     Placement of a generation footprint within a larger tiled world: the world-space
///     origin of the footprint plus the world extent. Fields whose sampling depends on
///     world position (continentalness, the terrain noise fields, the climate fields, and
///     the edge margin) read the placement so that adjacent footprints sample one
///     continuous world instead of independent tile-local fields. A null placement keeps
///     the single-tile behavior: the footprint is the whole world.
/// </summary>
/// <param name="OriginX">World X coordinate of the footprint's low corner.</param>
/// <param name="OriginY">World Y coordinate of the footprint's low corner.</param>
/// <param name="WorldWidth">World extent along X in blocks.</param>
/// <param name="WorldHeight">World extent along Y in blocks.</param>
/// <param name="EdgeMarginOnSeams">When true, the edge margin is applied at the
///     footprint's own edges even where they are interior seams of the world, so every
///     footprint keeps its own ocean frame; the wobble stays in world coordinates, so
///     both sides of a seam get the same wobble. When false (default) the margin applies
///     only at the world's outer border and interior seams stay at full continentalness.
///     Has no effect when the footprint is the whole world.</param>
public readonly record struct WorldPlacement(int OriginX, int OriginY, int WorldWidth,
    int WorldHeight, bool EdgeMarginOnSeams = false)
{
    /// <summary>
    ///     Determines whether the placement covers exactly the footprint it is applied to,
    ///     in which case the sampled fields are the single-tile fields.
    /// </summary>
    /// <param name="width">Footprint width.</param>
    /// <param name="height">Footprint height.</param>
    /// <returns>true when the placement is the footprint itself as the whole world.</returns>
    public bool IsFootprintWorld(int width, int height)
    {
        return OriginX == 0 && OriginY == 0 && WorldWidth == width && WorldHeight == height;
    }

    /// <summary>
    ///     Throws when the footprint does not lie inside the placement's world.
    /// </summary>
    /// <param name="width">Footprint width.</param>
    /// <param name="height">Footprint height.</param>
    /// <exception cref="ArgumentOutOfRangeException">When the footprint escapes the world.</exception>
    public void Validate(int width, int height)
    {
        if (OriginX < 0 || OriginY < 0 || WorldWidth <= 0 || WorldHeight <= 0
            || OriginX + width > WorldWidth || OriginY + height > WorldHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(width),
                $"Footprint ({OriginX},{OriginY})+({width}x{height}) does not fit the world " +
                $"{WorldWidth}x{WorldHeight}.");
        }
    }
}
