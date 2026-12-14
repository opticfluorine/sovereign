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
using Microsoft.Data.Sqlite;
using Sovereign.Persistence.Database.Queries;
using Sovereign.Persistence.Players;

namespace Sovereign.Persistence.Database.Sqlite.Queries;

/// <summary>
///     SQLite implementation of IListPlayersWithAdminQuery.
/// </summary>
public sealed class SqliteListPlayersWithAdminQuery : IListPlayersWithAdminQuery
{
    /// <summary>
    ///     SQL query.
    /// </summary>
    private const string Query =
        @"SELECT name, admin FROM Entity
            WHERE account_id = @AccountId AND player_char = TRUE AND player_char_deleted = FALSE
            ORDER BY name";

    private readonly SqliteConnection connection;

    public SqliteListPlayersWithAdminQuery(SqliteConnection connection)
    {
        this.connection = connection;
    }

    public List<PlayerAdminInfo> ListPlayersWithAdmin(Guid accountId)
    {
        // Prepare query.
        using var cmd = new SqliteCommand(Query, connection);
        var param = new SqliteParameter("AccountId", SqliteType.Blob);
        param.Value = accountId.ToByteArray();
        cmd.Parameters.Add(param);

        // Execute query and process results.
        using var reader = cmd.ExecuteReader();
        var results = new List<PlayerAdminInfo>();
        while (reader.Read())
        {
            results.Add(new PlayerAdminInfo
            {
                Name = reader.IsDBNull(0) ? null : reader.GetString(0),
                IsAdmin = !reader.IsDBNull(1) && reader.GetBoolean(1)
            });
        }

        return results;
    }
}
