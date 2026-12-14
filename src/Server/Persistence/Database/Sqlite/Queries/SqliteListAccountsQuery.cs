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
using Sovereign.Persistence.Accounts;
using Sovereign.Persistence.Database.Queries;

namespace Sovereign.Persistence.Database.Sqlite.Queries;

/// <summary>
///     SQLite implementation of IListAccountsQuery.
/// </summary>
public sealed class SqliteListAccountsQuery : IListAccountsQuery
{
    /// <summary>
    ///     SQL query.
    /// </summary>
    private const string Query =
        @"SELECT id, username FROM Account ORDER BY username";

    private readonly SqliteConnection connection;

    public SqliteListAccountsQuery(SqliteConnection connection)
    {
        this.connection = connection;
    }

    public List<AccountSummary> ListAccounts()
    {
        // Execute query and process results.
        using var cmd = new SqliteCommand(Query, connection);
        using var reader = cmd.ExecuteReader();
        var results = new List<AccountSummary>();
        while (reader.Read())
        {
            results.Add(new AccountSummary
            {
                Id = new Guid((byte[])reader.GetValue(0)),
                Username = reader.GetString(1)
            });
        }

        return results;
    }
}
