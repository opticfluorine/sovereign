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

using System.Text;

namespace Sovereign.ManageAccount;

/// <summary>
///     Source of the new password for a password reset.
/// </summary>
internal interface IPasswordSource
{
    /// <summary>
    ///     Reads the new password, prompting for confirmation when the
    ///     source is interactive.
    /// </summary>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>The password, or null if it could not be read (the reason
    /// has already been written to errorOut).</returns>
    string? ReadPassword(TextWriter errorOut);
}

/// <summary>
///     Reads the new password from the first line of standard input,
///     for use in scripts.
/// </summary>
internal sealed class StdinPasswordSource(TextReader reader) : IPasswordSource
{
    /// <summary>
    ///     Reads the new password from the first line of the input stream.
    /// </summary>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>The password, or null if the input stream contained no line.</returns>
    public string? ReadPassword(TextWriter errorOut)
    {
        var line = reader.ReadLine();
        if (line == null)
        {
            errorOut.WriteLine("No password was provided on standard input.");
            return null;
        }

        return line;
    }
}

/// <summary>
///     Prompts interactively for the new password, with hidden input and
///     a confirmation prompt.
/// </summary>
internal sealed class InteractivePasswordSource : IPasswordSource
{
    /// <summary>
    ///     Prompts twice for the new password with echo disabled.
    /// </summary>
    /// <param name="errorOut">Writer for error messages.</param>
    /// <returns>The password, or null if it could not be read or the
    /// entries did not match.</returns>
    public string? ReadPassword(TextWriter errorOut)
    {
        try
        {
            var first = ReadMaskedLine("New password: ");
            var second = ReadMaskedLine("Confirm password: ");
            if (first != second)
            {
                errorOut.WriteLine("Passwords do not match.");
                return null;
            }

            return first;
        }
        catch (InvalidOperationException)
        {
            // Console.ReadKey cannot read interactively when the input is
            // redirected, e.g. when the tool is run non-interactively.
            errorOut.WriteLine("Failed to read the password interactively; "
                               + "use --password-stdin when input is redirected.");
            return null;
        }
    }

    /// <summary>
    ///     Reads a line from the console with echo disabled.
    /// </summary>
    /// <param name="prompt">Prompt to display.</param>
    /// <returns>The line read.</returns>
    private static string ReadMaskedLine(string prompt)
    {
        Console.Write(prompt);
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Length > 0)
                {
                    password.Remove(password.Length - 1, 1);
                    Console.Write("\b \b");
                }

                continue;
            }

            // Append printable characters only, masking them on output.
            if (key.KeyChar == '\0' || char.IsControl(key.KeyChar)) continue;

            password.Append(key.KeyChar);
            Console.Write('*');
        }
    }
}
