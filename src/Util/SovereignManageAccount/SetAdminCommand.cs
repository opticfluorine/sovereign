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

using Sovereign.NetworkCore.Network.Rest.Data;
using Sovereign.Persistence.Database;
using Sovereign.Persistence.Database.Sqlite;

namespace Sovereign.ManageAccount;

/// <summary>
///     Implements the setadmin command, which grants or revokes the admin
///     role for every player character of an account or for a single named
///     player character.
/// </summary>
/// <remarks>
///     The admin role is stored per player character rather than per
///     account, so the command resolves the account, lists its live player
///     characters, and applies the role change to each of them or to the
///     requested one.
/// </remarks>
internal sealed class SetAdminCommand
{
    private readonly SqliteExclusiveLockProbe lockProbe;

    /// <summary>
    ///     Creates the command.
    /// </summary>
    /// <param name="lockProbe">Probe used to detect a running server.</param>
    public SetAdminCommand(SqliteExclusiveLockProbe? lockProbe = null)
    {
        this.lockProbe = lockProbe ?? new SqliteExclusiveLockProbe();
    }

    /// <summary>
    ///     Grants or revokes admin privileges for the player characters of
    ///     the given account.
    /// </summary>
    /// <param name="provider">Persistence provider for the account database.</param>
    /// <param name="username">Username of the account (case-insensitive).</param>
    /// <param name="grantAdmin">Whether to grant admin privileges.</param>
    /// <param name="output">Writer for normal output.</param>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <param name="playerName">Name of the single player character to change
    /// (case-insensitive), or null to change every player character of the
    /// account.</param>
    /// <returns>Process exit code.</returns>
    public int Execute(IPersistenceProvider provider, string username, bool grantAdmin,
        TextWriter output, TextWriter errorOut, string? playerName = null)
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

        // List the live player characters of the account.
        var players = provider.ListPlayersQuery.ListPlayersForAccount(accountId);

        // Apply the role change to a single player character if requested.
        if (playerName != null)
            return ExecuteForPlayer(provider, username, accountId, players, playerName,
                grantAdmin, output, errorOut);

        if (players.Count == 0)
        {
            errorOut.WriteLine($"Account \"{username}\" has no player characters.");
            return ExitCodes.NotFound;
        }

        // Apply the role change to each player character.
        foreach (var player in players)
        {
            if (player.Name == null)
            {
                // A player character without a name cannot be matched by the
                // role queries, which resolve players by name.
                errorOut.WriteLine("Warning: skipped a player character with no name.");
                continue;
            }

            if (grantAdmin)
            {
                if (!provider.AddAdminRoleQuery.TryAddAdminRole(player.Name))
                {
                    errorOut.WriteLine($"Player \"{player.Name}\" no longer exists; aborting.");
                    return ExitCodes.NotFound;
                }

                output.WriteLine($"Granted admin to player \"{player.Name}\".");
            }
            else
            {
                provider.RemoveAdminRoleQuery.RemoveAdminRole(player.Name);
                output.WriteLine($"Revoked admin from player \"{player.Name}\".");
            }
        }

        output.WriteLine(grantAdmin
            ? $"Admin privileges granted to {players.Count} player character(s) of account \"{username}\"."
            : $"Admin privileges revoked from {players.Count} player character(s) of account \"{username}\".");
        return ExitCodes.Success;
    }

    /// <summary>
    ///     Grants or revokes admin privileges for a single named player
    ///     character of an account.
    /// </summary>
    /// <param name="provider">Persistence provider for the account database.</param>
    /// <param name="username">Username of the account.</param>
    /// <param name="accountId">Account ID.</param>
    /// <param name="players">Live player characters of the account.</param>
    /// <param name="playerName">Name of the player character to change (case-insensitive).</param>
    /// <param name="grantAdmin">Whether to grant admin privileges.</param>
    /// <param name="output">Writer for normal output.</param>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>Process exit code.</returns>
    private static int ExecuteForPlayer(IPersistenceProvider provider, string username,
        Guid accountId, List<PlayerInfo> players, string playerName, bool grantAdmin,
        TextWriter output, TextWriter errorOut)
    {
        // Find the requested player character, matching case-insensitively.
        var player = players.FirstOrDefault(
            candidate => candidate.Name != null
                         && candidate.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase));

        if (player == null || player.Name == null)
        {
            // Distinguish a deleted character from a name that never belonged
            // to the account.
            if (provider.PlayerCharacterDeletedQuery.IsDeleted(accountId, playerName))
            {
                errorOut.WriteLine(
                    $"Player \"{playerName}\" on account \"{username}\" has been deleted and cannot be changed.");
                return ExitCodes.NotFound;
            }

            var available = players.Count == 0
                ? "(none)"
                : string.Join(", ", players.Where(candidate => candidate.Name != null)
                    .Select(candidate => candidate.Name)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
            errorOut.WriteLine(
                $"No player named \"{playerName}\" found on account \"{username}\". Players on this account: {available}");
            return ExitCodes.NotFound;
        }

        if (grantAdmin)
        {
            if (!provider.AddAdminRoleQuery.TryAddAdminRole(player.Name))
            {
                errorOut.WriteLine($"Player \"{player.Name}\" no longer exists; aborting.");
                return ExitCodes.NotFound;
            }
        }
        else
        {
            provider.RemoveAdminRoleQuery.RemoveAdminRole(player.Name);
        }

        // Report the single character that was changed, in the same form as
        // the account-wide path.
        if (grantAdmin)
        {
            output.WriteLine($"Granted admin to player \"{player.Name}\".");
            output.WriteLine(
                $"Admin privileges granted to 1 player character of account \"{username}\" (--player \"{playerName}\").");
        }
        else
        {
            output.WriteLine($"Revoked admin from player \"{player.Name}\".");
            output.WriteLine(
                $"Admin privileges revoked from 1 player character of account \"{username}\" (--player \"{playerName}\").");
        }

        return ExitCodes.Success;
    }
}
