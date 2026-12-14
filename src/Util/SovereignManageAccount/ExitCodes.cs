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
///     Process exit codes used by the Sovereign.ManageAccount tool.
/// </summary>
internal static class ExitCodes
{
    /// <summary>
    ///     The operation completed successfully.
    /// </summary>
    public const int Success = 0;

    /// <summary>
    ///     The command line arguments were invalid.
    /// </summary>
    public const int UsageError = 1;

    /// <summary>
    ///     The requested account or player was not found.
    /// </summary>
    public const int NotFound = 2;

    /// <summary>
    ///     The database is missing, invalid, or locked by a running server.
    /// </summary>
    public const int DatabaseUnavailable = 3;
}
