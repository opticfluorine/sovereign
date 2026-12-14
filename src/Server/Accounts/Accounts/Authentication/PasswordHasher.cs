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
using Sodium;

namespace Sovereign.Accounts.Accounts.Authentication;

/// <summary>
///     Shared Argon2 password hashing implementation used by both the
///     registration and authentication paths, and by offline account
///     management tools.
/// </summary>
/// <remarks>
///     Registration and password resets MUST use this same implementation
///     so that stored hashes are always verifiable by the login path.
/// </remarks>
public static class PasswordHasher
{
    /// <summary>
    ///     Argon2 opslimit.
    /// </summary>
    /// <remarks>
    ///     Ideally the "Interactive" constant would be used,
    ///     but the design of the Sodium.Core bindings unfortunately precludes
    ///     this - it is possible to use these constants, but not to retrieve
    ///     the values and store them alongside the hash in the database.
    /// </remarks>
    public const ulong Opslimit = 4;

    /// <summary>
    ///     Argon2 memlimit.
    /// </summary>
    /// <remarks>
    ///     See remarks on Opslimit.
    /// </remarks>
    public const ulong Memlimit = 33554432;

    /// <summary>
    ///     Generates a random salt for a password hash.
    /// </summary>
    /// <returns>Salt.</returns>
    public static byte[] GenerateSalt()
    {
        return PasswordHash.ArgonGenerateSalt();
    }

    /// <summary>
    ///     Hashes a password with the given salt.
    /// </summary>
    /// <param name="password">Password to be hashed.</param>
    /// <param name="salt">Password salt.</param>
    /// <returns>Password hash along with the opslimit and memlimit values
    /// used to produce it, for storage alongside the hash.</returns>
    public static (byte[] Hash, ulong Opslimit, ulong Memlimit) Hash(string password, byte[] salt)
    {
        var hash = PasswordHash.ArgonHashBinary(Encoding.UTF8.GetBytes(password), salt,
            (long)Opslimit, (int)Memlimit);
        return (hash, Opslimit, Memlimit);
    }

    /// <summary>
    ///     Verifies a password against a stored hash and its parameters.
    /// </summary>
    /// <param name="password">Password attempt.</param>
    /// <param name="salt">Stored password salt.</param>
    /// <param name="hash">Stored password hash.</param>
    /// <param name="opslimit">Stored Argon2 opslimit.</param>
    /// <param name="memlimit">Stored Argon2 memlimit.</param>
    /// <returns>true if the password matches, false otherwise.</returns>
    /// <remarks>
    ///     A stored hash whose length differs from the trial hash (e.g. due
    ///     to a corrupted record) also fails verification.
    /// </remarks>
    public static bool Verify(string password, byte[] salt, byte[] hash, ulong opslimit, ulong memlimit)
    {
        // Compute trial hash.
        var trialHash = ComputeHash(password, salt, opslimit, memlimit);

        // Sanity check on hash sizes.
        if (trialHash.Length != hash.Length) return false;

        // Hash comparison.
        return AuthenticationUtil.CompareHashes(trialHash, hash);
    }

    /// <summary>
    ///     Computes the Argon2 hash of a password under given parameters.
    /// </summary>
    /// <param name="password">Password to be hashed.</param>
    /// <param name="salt">Password salt.</param>
    /// <param name="opslimit">Argon2 opslimit.</param>
    /// <param name="memlimit">Argon2 memlimit.</param>
    /// <returns>Password hash.</returns>
    public static byte[] ComputeHash(string password, byte[] salt, ulong opslimit, ulong memlimit)
    {
        return PasswordHash.ArgonHashBinary(Encoding.UTF8.GetBytes(password), salt,
            (long)opslimit, (int)memlimit);
    }
}
