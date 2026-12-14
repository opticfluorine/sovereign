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
using System.Data;
using Microsoft.Data.Sqlite;
using Sovereign.Persistence.Database.Queries;

namespace Sovereign.Persistence.Database.Sqlite.Queries;

/// <summary>
///     SQLite implementation of IUpdateAccountPasswordQuery.
/// </summary>
public sealed class SqliteUpdateAccountPasswordQuery : IUpdateAccountPasswordQuery
{
    /// <summary>
    ///     SQL query.
    /// </summary>
    private const string Query =
        @"UPDATE Account_Authentication
            SET password_salt = @Salt,
                password_hash = @Hash,
                opslimit = @Opslimit,
                memlimit = @Memlimit
            WHERE id = @Id";

    private readonly SqliteConnection connection;

    public SqliteUpdateAccountPasswordQuery(SqliteConnection connection)
    {
        this.connection = connection;
    }

    public bool UpdateAccountPassword(Guid accountId, byte[] passwordSalt, byte[] passwordHash,
        ulong opslimit, ulong memlimit)
    {
        // Prepare query.
        using var cmd = new SqliteCommand(Query, connection);

        var pId = new SqliteParameter("Id", accountId.ToByteArray());
        pId.SqliteType = SqliteType.Blob;
        cmd.Parameters.Add(pId);

        var pSalt = new SqliteParameter("Salt", passwordSalt);
        pSalt.SqliteType = SqliteType.Blob;
        cmd.Parameters.Add(pSalt);

        var pHash = new SqliteParameter("Hash", passwordHash);
        pHash.SqliteType = SqliteType.Blob;
        cmd.Parameters.Add(pHash);

        var pOpslimit = new SqliteParameter("Opslimit", opslimit);
        pOpslimit.SqliteType = SqliteType.Integer;
        cmd.Parameters.Add(pOpslimit);

        var pMemlimit = new SqliteParameter("Memlimit", memlimit);
        pMemlimit.SqliteType = SqliteType.Integer;
        cmd.Parameters.Add(pMemlimit);

        // An account that exists always has an authentication record, so zero
        // affected rows indicates that the account itself does not exist.
        return cmd.ExecuteNonQuery() > 0;
    }
}
