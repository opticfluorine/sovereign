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

namespace Sovereign.WorldGen.Biomes;

/// <summary>
///     Normalized temperature and moisture fields for a plan footprint, shared between the
///     terrain shaper (per-biome terracing needs the prospective biome of a cell before
///     heights exist) and the biome classifier.
/// </summary>
public sealed class BiomeClimate
{
    /// <summary>
    ///     Normalized temperature field in [0, 1], indexed [x, y].
    /// </summary>
    public required float[,] Temperature { get; init; }

    /// <summary>
    ///     Normalized moisture field in [0, 1], indexed [x, y].
    /// </summary>
    public required float[,] Moisture { get; init; }
}
