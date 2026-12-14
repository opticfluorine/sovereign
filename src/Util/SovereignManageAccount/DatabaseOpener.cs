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

using Microsoft.Extensions.Logging.Abstractions;
using Sovereign.Persistence.Database.Sqlite;
using Sovereign.ServerCore.Configuration;

namespace Sovereign.ManageAccount;

/// <summary>
///     Opens the account database for the account management tool.
/// </summary>
/// <remarks>
///     The database is never created by this tool: a missing path or a file
///     that is not a Sovereign Engine database is an error.
/// </remarks>
internal sealed class DatabaseOpener
{
    /// <summary>
    ///     Tries to open the database at the given path.
    /// </summary>
    /// <param name="dbPath">Path of the database file.</param>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>The persistence provider, or null if the database could not
    /// be opened (an explanatory message has been written to errorOut).</returns>
    public SqlitePersistenceProvider? TryOpen(string dbPath, TextWriter errorOut)
    {
        // A typo'd path must fail rather than silently mint a new database.
        if (!File.Exists(dbPath))
        {
            errorOut.WriteLine($"Database not found: {dbPath}");
            return null;
        }

        try
        {
            return new SqlitePersistenceProvider(new DatabaseOptions
            {
                DatabaseType = DatabaseType.Sqlite,
                Host = dbPath,
                CreateIfMissing = false
            }, NullLogger<SqlitePersistenceProvider>.Instance);
        }
        catch (Exception e)
        {
            // The provider fails when the file is not a Sovereign Engine
            // database, when migrations cannot be applied, or when the
            // database is locked by a running server.
            errorOut.WriteLine($"Could not open database \"{dbPath}\": {ExceptionText.Describe(e)}");
            return null;
        }
    }
}
