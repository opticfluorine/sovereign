/*
 * Sovereign Engine
 * Copyright (c) 2019 opticfluorine
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System;
using Sovereign.Accounts.Accounts.Authentication;
using Sovereign.Persistence.Database;

namespace Sovereign.Accounts.Accounts.Registration;

/// <summary>
///     Responsible for performing registrations.
/// </summary>
public sealed class RegistrationController(PersistenceProviderManager providerManager)
{
    /// <summary>
    ///     Registers the given username and password.
    /// </summary>
    /// <param name="username">Username.</param>
    /// <param name="password">Password.</param>
    /// <returns>true if successful, false otherwise.</returns>
    public bool RegisterSync(string username, string password)
    {
        /* Generate authentication details. */
        var salt = PasswordHasher.GenerateSalt();
        var (hash, opsLimit, memLimit) = PasswordHasher.Hash(password, salt);

        /* Create account. */
        providerManager.PersistenceProvider.TransactionLock.Acquire();
        try
        {
            var query = providerManager.PersistenceProvider.AddAccountQuery;
            return query.AddAccount(Guid.NewGuid(), username,
                salt, hash, opsLimit, memLimit);
        }
        finally
        {
            providerManager.PersistenceProvider.TransactionLock.Release();
        }
    }
}
