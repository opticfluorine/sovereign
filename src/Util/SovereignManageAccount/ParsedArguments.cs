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
///     The commands supported by Sovereign.ManageAccount.
/// </summary>
internal enum ManageAccountCommand
{
    /// <summary>
    ///     Grants or revokes the admin role for all player characters of an account,
    ///     or for a single named player character.
    /// </summary>
    SetAdmin,

    /// <summary>
    ///     Resets the password of an account.
    /// </summary>
    SetPassword,

    /// <summary>
    ///     Lists accounts with their player characters and admin state.
    /// </summary>
    List
}

/// <summary>
///     Parsed command line arguments of Sovereign.ManageAccount.
/// </summary>
internal sealed class ParsedArguments
{
    /// <summary>
    ///     Path of the database to operate on.
    /// </summary>
    public required string DatabasePath { get; init; }

    /// <summary>
    ///     Command to execute.
    /// </summary>
    public required ManageAccountCommand Command { get; init; }

    /// <summary>
    ///     Username the command applies to. Null for a "list" command
    ///     without a username.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    ///     Name of the single player character the command applies to
    /// (setadmin only). Null to apply the command to every player character
    /// of the account.
    /// </summary>
    public string? PlayerName { get; init; }

    /// <summary>
    ///     Whether admin privileges are granted (setadmin only).
    /// </summary>
    public bool GrantAdmin { get; init; }

    /// <summary>
    ///     Whether the new password is read from standard input (setpassword only).
    /// </summary>
    public bool PasswordFromStdin { get; init; }
}
