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
using System.Threading;
using Microsoft.Data.Sqlite;

namespace Sovereign.Persistence.Database.Sqlite;

/// <summary>
///     Probes whether an exclusive write lock can be acquired on a SQLite
///     database, in order to detect a concurrently running server before
///     performing offline write operations.
/// </summary>
/// <remarks>
///     The server holds a long-lived open connection to its database. A
///     command-line write that races with a server state flush can be lost,
///     so offline write tools are expected to refuse to run while the write
///     lock is unavailable.
/// </remarks>
public sealed class SqliteExclusiveLockProbe
{
    /// <summary>
    ///     SQL statement that starts an immediate (exclusive) transaction.
    /// </summary>
    private const string BeginImmediateSql = "BEGIN IMMEDIATE";

    /// <summary>
    ///     SQL statement that rolls back the probe transaction.
    /// </summary>
    private const string RollbackSql = "ROLLBACK";

    /// <summary>
    ///     Delay between lock acquisition attempts, in milliseconds.
    /// </summary>
    private const int RetryDelayMs = 50;

    /// <summary>
    ///     Timeout of the probe, which is also the default.
    /// </summary>
    private readonly TimeSpan timeout;

    /// <summary>
    ///     Creates a lock probe with the default timeout of two seconds.
    /// </summary>
    public SqliteExclusiveLockProbe() : this(TimeSpan.FromSeconds(2))
    {
    }

    /// <summary>
    ///     Creates a lock probe with the given timeout.
    /// </summary>
    /// <param name="timeout">
    ///     Maximum time to spend attempting to acquire the exclusive lock.
    /// </param>
    public SqliteExclusiveLockProbe(TimeSpan timeout)
    {
        this.timeout = timeout;
    }

    /// <summary>
    ///     Attempts to acquire and immediately release an exclusive write
    ///     lock on the database associated with the given open connection.
    /// </summary>
    /// <param name="connection">Open database connection.</param>
    /// <returns>true if the lock was acquired and released, false if it
    /// timed out or could not be released.</returns>
    /// <remarks>
    ///     The connection is left usable for subsequent operations; any lock
    ///     acquired by the probe is released before returning.
    /// </remarks>
    public bool TryAcquireExclusiveLock(IDbConnection connection)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            try
            {
                // Begin an immediate transaction, which requires the write lock.
                using (var begin = connection.CreateCommand())
                {
                    begin.CommandText = BeginImmediateSql;
                    begin.CommandTimeout = RemainingSeconds(deadline);
                    begin.ExecuteNonQuery();
                }

                // Lock acquired. Release it immediately; fail closed if the
                // release fails, since a probe that keeps its lock would
                // block all subsequent writes on the connection.
                return TryRollback(connection);
            }
            catch (SqliteException)
            {
                // The lock could not be acquired (e.g. another process holds it).
                if (Environment.TickCount64 >= deadline) return false;

                Thread.Sleep(RetryDelayMs);
            }
        }
    }

    /// <summary>
    ///     Rolls back the probe transaction.
    /// </summary>
    /// <param name="connection">Open database connection.</param>
    /// <returns>true if the rollback succeeded, false otherwise.</returns>
    private static bool TryRollback(IDbConnection connection)
    {
        try
        {
            using var rollback = connection.CreateCommand();
            rollback.CommandText = RollbackSql;
            rollback.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException)
        {
            // The connection is likely unusable; subsequent database
            // operations will surface the problem.
            return false;
        }
    }

    /// <summary>
    ///     Computes the command timeout in whole seconds for the lock
    ///     acquisition attempt that is about to be made.
    /// </summary>
    /// <param name="deadline">Deadline in TickCount64 units.</param>
    /// <returns>Remaining whole seconds, with a minimum of one second.</returns>
    private int RemainingSeconds(long deadline)
    {
        var remainingMs = deadline - Environment.TickCount64;
        var seconds = (int)(remainingMs / 1000);
        return seconds < 1 ? 1 : seconds;
    }
}
