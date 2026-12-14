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

using Sovereign.Accounts.Accounts.Authentication;
using Sovereign.Persistence.Database;
using Sovereign.Persistence.Database.Sqlite;

namespace Sovereign.ManageAccount;

/// <summary>
///     Implements the setpassword command, which resets the password of
///     an account.
/// </summary>
/// <remarks>
///     The password is hashed with the same shared implementation used by
///     the registration and login paths, so a reset password remains
///     usable for login.
/// </remarks>
internal sealed class SetPasswordCommand
{
    /// <summary>
    ///     Minimum length enforced for new passwords.
    /// </summary>
    /// <remarks>
    ///     The server enforces a configurable minimum password length at
    ///     registration time (see AccountsOptions.MinimumPasswordLength,
    ///     which defaults to 8). The offline tool has no access to the
    ///     server configuration, so it enforces this fixed floor of 8
    ///     characters, matching the default.
    /// </remarks>
    private const int MinimumPasswordLength = 8;

    private readonly SqliteExclusiveLockProbe lockProbe;

    /// <summary>
    ///     Creates the command.
    /// </summary>
    /// <param name="lockProbe">Probe used to detect a running server.</param>
    public SetPasswordCommand(SqliteExclusiveLockProbe? lockProbe = null)
    {
        this.lockProbe = lockProbe ?? new SqliteExclusiveLockProbe();
    }

    /// <summary>
    ///     Resets the password of the given account.
    /// </summary>
    /// <param name="provider">Persistence provider for the account database.</param>
    /// <param name="username">Username of the account (case-insensitive).</param>
    /// <param name="passwordSource">Source of the new password.</param>
    /// <param name="output">Writer for normal output.</param>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>Process exit code.</returns>
    public int Execute(IPersistenceProvider provider, string username, IPasswordSource passwordSource,
        TextWriter output, TextWriter errorOut)
    {
        // The server must be stopped: a write racing a running server's
        // state flush can be lost or corrupt data.
        output.WriteLine("Note: the server must be stopped before changing account data.");
        if (!lockProbe.TryAcquireExclusiveLock(provider.Connection))
        {
            errorOut.WriteLine("The database is locked; the server appears to be running. Stop the server first.");
            return ExitCodes.DatabaseUnavailable;
        }

        // Resolve the account.
        if (!provider.GetAccountForUsernameQuery.TryGetAccount(username, out var accountId))
        {
            errorOut.WriteLine($"No account found with username \"{username}\".");
            return ExitCodes.NotFound;
        }

        // Read the new password, which is never accepted as a command
        // line argument.
        var password = passwordSource.ReadPassword(errorOut);
        if (password == null) return ExitCodes.UsageError;

        if (password.Length < MinimumPasswordLength)
        {
            errorOut.WriteLine($"Password must be at least {MinimumPasswordLength} characters.");
            return ExitCodes.UsageError;
        }

        // Hash the password with a fresh salt, using the shared hasher so
        // that login can verify it.
        var salt = PasswordHasher.GenerateSalt();
        var (hash, opslimit, memlimit) = PasswordHasher.Hash(password, salt);

        if (!provider.UpdateAccountPasswordQuery.UpdateAccountPassword(accountId, salt, hash,
                opslimit, memlimit))
        {
            errorOut.WriteLine($"Account \"{username}\" has no authentication record to update.");
            return ExitCodes.NotFound;
        }

        output.WriteLine($"Password updated for account \"{username}\".");
        return ExitCodes.Success;
    }
}
