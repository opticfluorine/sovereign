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

using System;

namespace Sovereign.Persistence.Database.Queries;

/// <summary>
///     Query for updating the password of an existing account.
/// </summary>
public interface IUpdateAccountPasswordQuery
{
    /// <summary>
    ///     Replaces the stored authentication details of the given account.
    /// </summary>
    /// <param name="accountId">Account ID.</param>
    /// <param name="passwordSalt">New password salt.</param>
    /// <param name="passwordHash">New password hash.</param>
    /// <param name="opslimit">Password hashing opslimit value.</param>
    /// <param name="memlimit">Password hashing memlimit value.</param>
    /// <returns>true if the account had authentication details to update, false otherwise.</returns>
    bool UpdateAccountPassword(Guid accountId, byte[] passwordSalt, byte[] passwordHash,
        ulong opslimit, ulong memlimit);
}
