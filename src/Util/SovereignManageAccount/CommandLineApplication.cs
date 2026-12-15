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

using Sovereign.Persistence.Database.Sqlite;

namespace Sovereign.ManageAccount;

/// <summary>
///     Top-level application logic of Sovereign.ManageAccount: argument
///     parsing, database opening, and command dispatch.
/// </summary>
internal sealed class CommandLineApplication(TextReader stdin, TextWriter stdout, TextWriter stderr)
{
    /// <summary>
    ///     Runs the application.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>Process exit code.</returns>
    public int Run(string[] args)
    {
        // Handle help requests before any database is needed.
        if (ArgumentParser.IsHelpRequest(args))
        {
            stdout.Write(UsageText.Text);
            return ExitCodes.Success;
        }

        // Parse the arguments strictly.
        var parsed = ArgumentParser.TryParse(args, stderr);
        if (parsed == null)
        {
            stderr.WriteLine();
            stderr.Write(UsageText.Text);
            return ExitCodes.UsageError;
        }

        // Open the database; it must already exist.
        var opener = new DatabaseOpener();
        using var provider = opener.TryOpen(parsed.DatabasePath, stderr);
        if (provider == null) return ExitCodes.DatabaseUnavailable;

        // Execute the requested command.
        try
        {
            switch (parsed.Command)
            {
                case ManageAccountCommand.SetAdmin:
                    return new SetAdminCommand().Execute(provider, parsed.Username!,
                        parsed.GrantAdmin, stdout, stderr, parsed.PlayerName);

                case ManageAccountCommand.SetPassword:
                    IPasswordSource passwordSource = parsed.PasswordFromStdin
                        ? new StdinPasswordSource(stdin)
                        : new InteractivePasswordSource();
                    return new SetPasswordCommand().Execute(provider, parsed.Username!,
                        passwordSource, stdout, stderr);

                case ManageAccountCommand.List:
                    return new ListCommand().Execute(provider, parsed.Username, stdout, stderr);

                default:
                    // Unreachable; the parser only produces known commands.
                    stderr.WriteLine($"Unknown command \"{parsed.Command}\".");
                    return ExitCodes.UsageError;
            }
        }
        catch (Exception e)
        {
            // Unexpected database errors are reported without a stack trace.
            stderr.WriteLine($"Database error: {ExceptionText.Describe(e)}");
            return ExitCodes.DatabaseUnavailable;
        }
    }
}
