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

using Sovereign.Persistence.Accounts;
using Sovereign.Persistence.Database;

namespace Sovereign.ManageAccount;

/// <summary>
///     Implements the list command, which lists accounts together with
///     their player characters and admin state.
/// </summary>
internal sealed class ListCommand
{
    /// <summary>
    ///     Lists accounts with their player characters and admin state.
    /// </summary>
    /// <param name="provider">Persistence provider for the account database.</param>
    /// <param name="username">Username of a single account to list
    /// (case-insensitive), or null to list all accounts.</param>
    /// <param name="output">Writer for normal output.</param>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>Process exit code.</returns>
    public int Execute(IPersistenceProvider provider, string? username,
        TextWriter output, TextWriter errorOut)
    {
        // Gather the accounts to display.
        var accounts = provider.ListAccountsQuery.ListAccounts();
        if (username != null)
        {
            var match = accounts.FirstOrDefault(
                account => account.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                errorOut.WriteLine($"No account found with username \"{username}\".");
                return ExitCodes.NotFound;
            }

            accounts = new List<AccountSummary> { match };
        }

        // Display each account with its player characters.
        // The output deliberately contains no identifiers or hashes.
        foreach (var account in accounts)
        {
            output.WriteLine($"{account.Username}:");

            var players = provider.ListPlayersWithAdminQuery.ListPlayersWithAdmin(account.Id);
            if (players.Count == 0)
            {
                output.WriteLine("  (no player characters)");
                continue;
            }

            foreach (var player in players)
            {
                var name = player.Name ?? "(unnamed)";
                output.WriteLine(player.IsAdmin
                    ? $"  {name} (admin)"
                    : $"  {name}");
            }
        }

        return ExitCodes.Success;
    }
}
