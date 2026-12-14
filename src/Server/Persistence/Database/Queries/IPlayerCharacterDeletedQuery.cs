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

namespace Sovereign.Persistence.Database.Queries;

/// <summary>
///     Query for determining whether a player character of an account has
///     been logically deleted.
/// </summary>
public interface IPlayerCharacterDeletedQuery
{
    /// <summary>
    ///     Determines whether the named player character of the given account
    ///     has been logically deleted.
    /// </summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="playerName">Player character name (matched case-insensitively).</param>
    /// <returns>true if a deleted player character with that name belongs to
    /// the account, false otherwise.</returns>
    bool IsDeleted(Guid accountId, string playerName);
}
