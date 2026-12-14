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
///     Formats exception messages for CLI error output.
/// </summary>
internal static class ExceptionText
{
    /// <summary>
    ///     Describes an exception and its inner exceptions, if any.
    /// </summary>
    /// <param name="e">Exception to describe.</param>
    /// <returns>Description of the exception.</returns>
    public static string Describe(Exception e)
    {
        var messages = new List<string> { e.Message };
        var inner = e.InnerException;
        while (inner != null)
        {
            messages.Add(inner.Message);
            inner = inner.InnerException;
        }

        return string.Join(" ", messages.Where(m => !string.IsNullOrWhiteSpace(m)));
    }
}
