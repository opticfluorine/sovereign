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

namespace Sovereign.Persistence.Players;

/// <summary>
///     Describes a player character along with its admin state.
/// </summary>
public sealed class PlayerAdminInfo
{
    /// <summary>
    ///     Player character name, or null if the character has no name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    ///     Whether the player character has the Admin role.
    /// </summary>
    public bool IsAdmin { get; set; }
}
