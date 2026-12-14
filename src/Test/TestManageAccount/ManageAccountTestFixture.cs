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

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Sovereign.Accounts.Accounts.Authentication;
using Sovereign.Persistence.Database.Sqlite;
using Sovereign.ServerCore.Configuration;
using Xunit;

namespace Sovereign.ManageAccount;

/// <summary>
///     Test fixture providing a real SQLite database on a temporary file,
///     with the full schema applied, along with helpers for creating
///     accounts and player characters through the persistence queries.
/// </summary>
public sealed class ManageAccountTestFixture : IDisposable
{
    public ManageAccountTestFixture()
    {
        DbPath = CreateTempDbPath();
        Provider = CreateProvider(DbPath);
    }

    /// <summary>
    ///     Path of the temporary database file.
    /// </summary>
    public string DbPath { get; }

    /// <summary>
    ///     Persistence provider for the temporary database.
    /// </summary>
    public SqlitePersistenceProvider Provider { get; }

    public void Dispose()
    {
        Provider.Dispose();
        DeleteDatabaseFiles(DbPath);
    }

    /// <summary>
    ///     Adds an account with the given username and password.
    /// </summary>
    /// <param name="username">Username.</param>
    /// <param name="password">Password.</param>
    /// <returns>Account ID.</returns>
    public Guid AddAccount(string username, string password)
    {
        var id = Guid.NewGuid();
        var salt = PasswordHasher.GenerateSalt();
        var (hash, opslimit, memlimit) = PasswordHasher.Hash(password, salt);
        Assert.True(Provider.AddAccountQuery.AddAccount(id, username, salt, hash, opslimit, memlimit));
        return id;
    }

    /// <summary>
    ///     Adds a live player character to the given account.
    /// </summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="entityId">Player entity ID.</param>
    /// <param name="name">Player name.</param>
    public void AddPlayer(Guid accountId, ulong entityId, string name)
    {
        using var transaction = Provider.Connection.BeginTransaction();
        Provider.AddEntityQuery.AddEntity(entityId, transaction);
        Provider.AddPlayerCharacterQuery.Add(entityId, true, transaction);
        Provider.AddNameQuery.Add(entityId, name, transaction);
        Provider.AddAccountComponentQuery.Add(entityId, accountId, transaction);
        Provider.AddAnimatedSpriteComponentQuery.Add(entityId, 0, transaction);
        transaction.Commit();
    }

    /// <summary>
    ///     Logically deletes a player character.
    /// </summary>
    /// <param name="entityId">Player entity ID.</param>
    public void DeletePlayer(ulong entityId)
    {
        Provider.DeletePlayerQuery.DeletePlayer(entityId);
    }

    /// <summary>
    ///     Reads the admin state of an entity directly from the database.
    /// </summary>
    /// <param name="entityId">Entity ID.</param>
    /// <returns>true if the entity has the admin role, false otherwise.</returns>
    public bool IsAdmin(ulong entityId)
    {
        using var cmd = ((SqliteConnection)Provider.Connection).CreateCommand();
        cmd.CommandText = "SELECT admin FROM Entity WHERE id = @Id";
        var pId = new SqliteParameter("Id", SqliteType.Integer);
        pId.Value = entityId;
        cmd.Parameters.Add(pId);

        var result = cmd.ExecuteScalar();
        return result != null && result != DBNull.Value && (long)result != 0;
    }

    /// <summary>
    ///     Reads the stored authentication details of the account with the
    ///     given username.
    /// </summary>
    /// <param name="username">Username.</param>
    /// <returns>Salt and hash of the stored password.</returns>
    public (byte[] Salt, byte[] Hash, ulong Opslimit, ulong Memlimit) GetAuthentication(string username)
    {
        using var reader = Provider.RetrieveAccountWithAuthQuery.RetrieveAccountWithAuth(username);
        Assert.True(reader.Reader.Read());
        var salt = (byte[])reader.Reader.GetValue(1);
        var hash = (byte[])reader.Reader.GetValue(2);
        var opslimit = (ulong)(long)reader.Reader.GetValue(3);
        var memlimit = (ulong)(long)reader.Reader.GetValue(4);
        return (salt, hash, opslimit, memlimit);
    }

    /// <summary>
    ///     Opens a second connection to the database that holds the write
    ///     lock, simulating a running server.
    /// </summary>
    /// <returns>The connection, which holds the lock until released with
    /// ReleaseWriteLock.</returns>
    public SqliteConnection OpenWriteLockedConnection()
    {
        var connection = new SqliteConnection("Data Source=" + DbPath);
        connection.Open();

        var begin = connection.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE";
        begin.ExecuteNonQuery();
        begin.Dispose();

        return connection;
    }

    /// <summary>
    ///     Releases the write lock held by a connection opened with
    ///     OpenWriteLockedConnection, then closes the connection.
    /// </summary>
    /// <param name="connection">Connection to release.</param>
    /// <remarks>
    ///     The rollback must happen before the connection is disposed:
    ///     Microsoft.Data.Sqlite pools connections, and a handle that is
    ///     returned to the pool with an open transaction keeps holding the
    ///     write lock.
    /// </remarks>
    public static void ReleaseWriteLock(SqliteConnection connection)
    {
        var rollback = connection.CreateCommand();
        rollback.CommandText = "ROLLBACK";
        rollback.ExecuteNonQuery();
        rollback.Dispose();
        connection.Dispose();
    }

    /// <summary>
    ///     Creates a fresh, empty database at a new temporary path.
    /// </summary>
    /// <param name="dbPath">Path of the created database.</param>
    /// <returns>Persistence provider for the database.</returns>
    public static SqlitePersistenceProvider CreateEmptyDatabase(out string dbPath)
    {
        dbPath = CreateTempDbPath();
        return CreateProvider(dbPath);
    }

    /// <summary>
    ///     Deletes a temporary database and its sidecar files. Pooled
    ///     connections are cleared first, since an idle pooled handle keeps
    ///     the file open.
    /// </summary>
    /// <param name="dbPath">Database path.</param>
    public static void DeleteDatabaseFiles(string dbPath)
    {
        SqliteConnection.ClearAllPools();

        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try
            {
                File.Delete(dbPath + suffix);
            }
            catch (IOException)
            {
                // Best effort; the files are in the temporary directory.
            }
        }
    }

    /// <summary>
    ///     Generates a unique temporary database path.
    /// </summary>
    /// <returns>Temporary database path.</returns>
    private static string CreateTempDbPath()
    {
        return Path.Combine(Path.GetTempPath(),
            "sovereign-manageaccount-test-" + Guid.NewGuid().ToString("N") + ".db");
    }

    /// <summary>
    ///     Creates a persistence provider for a new database at the given
    ///     path, applying the full schema.
    /// </summary>
    /// <param name="dbPath">Database path.</param>
    /// <returns>Persistence provider.</returns>
    private static SqlitePersistenceProvider CreateProvider(string dbPath)
    {
        return new SqlitePersistenceProvider(new DatabaseOptions
        {
            DatabaseType = DatabaseType.Sqlite,
            Host = dbPath,
            CreateIfMissing = true
        }, NullLogger<SqlitePersistenceProvider>.Instance);
    }
}
