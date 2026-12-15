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

namespace Sovereign.ManageAccount;

/// <summary>
///     Usage text printed for help requests and usage errors.
/// </summary>
internal static class UsageText
{
    /// <summary>
    ///     Full usage text.
    /// </summary>
    public const string Text =
        """
        Usage: Sovereign-ManageAccount <path-to-db> <command> <username> [options]

        Commands:
          setadmin <username> <true|false> [--player <name>]
              Grants or revokes admin privileges for every player
              character of the account. With --player, only the named
              player character is changed (case-insensitive).
          setpassword <username> [--password-stdin]
              Resets the password of the account. The new password is
              prompted for twice with hidden input, or read from the
              first line of standard input when --password-stdin is
              given. The password is never accepted as a command line
              argument.
          list [username]
              Lists all accounts with their player characters and
              admin state, or only the given account.

        The database is never created; it must already exist. Usernames
        are matched case-insensitively. The server must be stopped
        before running setadmin or setpassword; these commands refuse
        to run while the database is locked.

        Exit codes:
          0  success
          1  usage error
          2  account or player not found
          3  database missing, invalid, or locked by a running server
        """;
}
