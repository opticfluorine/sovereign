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
///     Entry point of the Sovereign.ManageAccount command line tool, which
///     manages accounts in a Sovereign Engine server database.
/// </summary>
public static class Program
{
    /// <summary>
    ///     Main entry point.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>Process exit code.</returns>
    public static int Main(string[] args)
    {
        return new CommandLineApplication(Console.In, Console.Out, Console.Error).Run(args);
    }
}
