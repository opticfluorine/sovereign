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
///     Parses the command line arguments of Sovereign.ManageAccount.
/// </summary>
/// <remarks>
///     Parsing is strict: unknown options and misplaced arguments are
///     rejected as usage errors.
/// </remarks>
internal static class ArgumentParser
{
    /// <summary>
    ///     Option that requests the usage text.
    /// </summary>
    public const string HelpOption = "--help";

    /// <summary>
    ///     Option that reads the new password from standard input.
    /// </summary>
    public const string PasswordStdinOption = "--password-stdin";

    /// <summary>
    ///     Option that restricts setadmin to a single player character.
    /// </summary>
    public const string PlayerOption = "--player";

    /// <summary>
    ///     Determines whether the given arguments request the usage text.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>true if help was requested, false otherwise.</returns>
    public static bool IsHelpRequest(string[] args)
    {
        return args.Length == 1
               && (args[0] == HelpOption || args[0] == "-h"
                   || args[0] == "/?" || args[0] == "help");
    }

    /// <summary>
    ///     Attempts to parse the command line arguments.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <param name="errorOut">Writer for specific usage error messages.</param>
    /// <returns>Parsed arguments, or null if the arguments are invalid
    /// (a specific message has been written to errorOut).</returns>
    public static ParsedArguments? TryParse(string[] args, TextWriter errorOut)
    {
        if (args.Length < 2)
        {
            errorOut.WriteLine("A database path and a command are required.");
            return null;
        }

        var dbPath = args[0];
        if (dbPath.Length == 0 || dbPath[0] == '-')
        {
            errorOut.WriteLine($"Unknown option \"{dbPath}\".");
            return null;
        }

        var command = ParseCommand(args[1]);
        if (command == null)
        {
            errorOut.WriteLine($"Unknown command \"{args[1]}\".");
            return null;
        }

        var rest = args[2..];
        switch (command)
        {
            case ManageAccountCommand.SetAdmin:
                return ParseSetAdmin(dbPath, rest, errorOut);

            case ManageAccountCommand.SetPassword:
                return ParseSetPassword(dbPath, rest, errorOut);

            case ManageAccountCommand.List:
                return ParseList(dbPath, rest, errorOut);

            default:
                // Unreachable; all commands are handled above.
                errorOut.WriteLine($"Unknown command \"{args[1]}\".");
                return null;
        }
    }

    /// <summary>
    ///     Parses the arguments of the setadmin command.
    /// </summary>
    /// <param name="dbPath">Database path.</param>
    /// <param name="rest">Arguments following the command.</param>
    /// <param name="errorOut">Writer for specific usage error messages.</param>
    /// <returns>Parsed arguments, or null on a usage error.</returns>
    private static ParsedArguments? ParseSetAdmin(string dbPath, string[] rest, TextWriter errorOut)
    {
        if (rest.Length < 2)
        {
            errorOut.WriteLine("setadmin requires a username and a value of true or false.");
            return null;
        }

        var username = rest[0];
        if (username.Length == 0 || username[0] == '-')
        {
            errorOut.WriteLine($"Unknown option \"{username}\".");
            return null;
        }

        if (!bool.TryParse(rest[1], out var grantAdmin))
        {
            errorOut.WriteLine($"Invalid value \"{rest[1]}\"; expected true or false.");
            return null;
        }

        // Parse the optional player filter.
        string? playerName = null;
        var index = 2;
        if (index < rest.Length)
        {
            if (rest[index] != PlayerOption)
            {
                errorOut.WriteLine($"Unknown option \"{rest[index]}\".");
                return null;
            }

            if (index + 1 >= rest.Length)
            {
                errorOut.WriteLine($"The {PlayerOption} option requires a player name.");
                return null;
            }

            playerName = rest[index + 1];
            if (playerName.Length == 0 || playerName[0] == '-')
            {
                errorOut.WriteLine($"Unknown option \"{playerName}\".");
                return null;
            }

            index += 2;
        }

        if (index < rest.Length)
        {
            errorOut.WriteLine($"Unknown option \"{rest[index]}\".");
            return null;
        }

        return new ParsedArguments
        {
            DatabasePath = dbPath,
            Command = ManageAccountCommand.SetAdmin,
            Username = username,
            GrantAdmin = grantAdmin,
            PlayerName = playerName
        };
    }

    /// <summary>
    ///     Parses the arguments of the setpassword command.
    /// </summary>
    /// <param name="dbPath">Database path.</param>
    /// <param name="rest">Arguments following the command.</param>
    /// <param name="errorOut">Writer for specific usage error messages.</param>
    /// <returns>Parsed arguments, or null on a usage error.</returns>
    private static ParsedArguments? ParseSetPassword(string dbPath, string[] rest, TextWriter errorOut)
    {
        if (Array.IndexOf(rest, PlayerOption) >= 0)
        {
            errorOut.WriteLine($"The {PlayerOption} option is only valid for setadmin.");
            return null;
        }

        if (rest.Length is < 1 or > 2)
        {
            errorOut.WriteLine("setpassword requires a username and optionally the "
                               + $"{PasswordStdinOption} option.");
            return null;
        }

        var username = rest[0];
        if (username.Length == 0 || username[0] == '-')
        {
            errorOut.WriteLine($"Unknown option \"{username}\".");
            return null;
        }

        var passwordFromStdin = false;
        if (rest.Length == 2)
        {
            if (rest[1] != PasswordStdinOption)
            {
                errorOut.WriteLine($"Unknown option \"{rest[1]}\".");
                return null;
            }

            passwordFromStdin = true;
        }

        return new ParsedArguments
        {
            DatabasePath = dbPath,
            Command = ManageAccountCommand.SetPassword,
            Username = username,
            PasswordFromStdin = passwordFromStdin
        };
    }

    /// <summary>
    ///     Parses the arguments of the list command.
    /// </summary>
    /// <param name="dbPath">Database path.</param>
    /// <param name="rest">Arguments following the command.</param>
    /// <param name="errorOut">Writer for specific usage error messages.</param>
    /// <returns>Parsed arguments, or null on a usage error.</returns>
    private static ParsedArguments? ParseList(string dbPath, string[] rest, TextWriter errorOut)
    {
        if (Array.IndexOf(rest, PlayerOption) >= 0)
        {
            errorOut.WriteLine($"The {PlayerOption} option is only valid for setadmin.");
            return null;
        }

        // Check the flag before the arity so that an unsupported option such
        // as --player is reported as such rather than as an excess argument.
        if (rest.Length > 0 && (rest[0].Length == 0 || rest[0][0] == '-'))
        {
            errorOut.WriteLine($"Unknown option \"{rest[0]}\".");
            return null;
        }

        if (rest.Length > 1)
        {
            errorOut.WriteLine("list takes at most one username.");
            return null;
        }

        var username = rest.Length == 1 ? rest[0] : null;

        return new ParsedArguments
        {
            DatabasePath = dbPath,
            Command = ManageAccountCommand.List,
            Username = username
        };
    }

    /// <summary>
    ///     Parses a command name.
    /// </summary>
    /// <param name="name">Command name.</param>
    /// <returns>The command, or null if the name is not recognized.</returns>
    private static ManageAccountCommand? ParseCommand(string name)
    {
        return name switch
        {
            "setadmin" => ManageAccountCommand.SetAdmin,
            "setpassword" => ManageAccountCommand.SetPassword,
            "list" => ManageAccountCommand.List,
            _ => null
        };
    }
}
