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
using Sovereign.Persistence.Players;

namespace Sovereign.Persistence.Database.Queries;

/// <summary>
///     Database query for listing the player characters of an account
///     along with their admin state.
/// </summary>
public interface IListPlayersWithAdminQuery
{
    /// <summary>
    ///     Lists the non-deleted player characters associated with the given
    ///     account, along with their admin state.
    /// </summary>
    /// <param name="accountId">Account ID.</param>
    /// <returns>Player characters with admin state. Empty if the account has no player characters.</returns>
    List<PlayerAdminInfo> ListPlayersWithAdmin(Guid accountId);
}
