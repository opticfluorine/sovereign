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

using Sovereign.Accounts.Accounts.Authentication;
using Sovereign.Persistence.Database.Sqlite;
using Xunit;

namespace Sovereign.ManageAccount;

/// <summary>
///     Unit tests for SetPasswordCommand against a real SQLite database.
/// </summary>
public class TestSetPasswordCommand : IClassFixture<ManageAccountTestFixture>
{
    private readonly ManageAccountTestFixture fixture;

    public TestSetPasswordCommand(ManageAccountTestFixture fixture)
    {
        this.fixture = fixture;
    }

    [Fact]
    public void SetPassword_ResetsHashAndVerifiesWithLoginImplementation()
    {
        fixture.AddAccount("carol", "old-password-1234");
        var originalAuth = fixture.GetAuthentication("carol");

        var command = new SetPasswordCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
        var output = new StringWriter();
        var error = new StringWriter();
        var source = new FakePasswordSource("new-password-5678");

        var exitCode = command.Execute(fixture.Provider, "carol", source, output, error);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(error.ToString());
        Assert.Contains("Password updated for account \"carol\".", output.ToString());

        // The stored authentication details must have been replaced with a
        // fresh salt and hash that the shared login implementation verifies.
        var updatedAuth = fixture.GetAuthentication("carol");
        Assert.NotEqual(originalAuth.Salt, updatedAuth.Salt);
        Assert.NotEqual(originalAuth.Hash, updatedAuth.Hash);
        Assert.True(PasswordHasher.Verify("new-password-5678", updatedAuth.Salt,
            updatedAuth.Hash, updatedAuth.Opslimit, updatedAuth.Memlimit));
        Assert.False(PasswordHasher.Verify("old-password-1234", updatedAuth.Salt,
            updatedAuth.Hash, updatedAuth.Opslimit, updatedAuth.Memlimit));

        // The hashing parameters must match those used by registration.
        Assert.Equal((ulong)PasswordHasher.Opslimit, updatedAuth.Opslimit);
        Assert.Equal((ulong)PasswordHasher.Memlimit, updatedAuth.Memlimit);
    }

    [Fact]
    public void SetPassword_UnknownUsername_ReturnsNotFound()
    {
        var command = new SetPasswordCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "nobody",
            new FakePasswordSource("some-password-90"), new StringWriter(), error);

        Assert.Equal(ExitCodes.NotFound, exitCode);
        Assert.Contains("No account found", error.ToString());
    }

    [Fact]
    public void SetPassword_TooShortPassword_ReturnsUsageError()
    {
        fixture.AddAccount("dave", "initial-password");

        var command = new SetPasswordCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "dave",
            new FakePasswordSource("short"), new StringWriter(), error);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("at least 8 characters", error.ToString());

        // The stored password must be unchanged.
        var auth = fixture.GetAuthentication("dave");
        Assert.True(PasswordHasher.Verify("initial-password", auth.Salt,
            auth.Hash, auth.Opslimit, auth.Memlimit));
    }

    [Fact]
    public void SetPassword_DatabaseLockedByRunningServer_ReturnsDatabaseUnavailable()
    {
        fixture.AddAccount("erin", "initial-password");

        using (var locked = fixture.OpenWriteLockedConnection())
        {
            var command = new SetPasswordCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
            var error = new StringWriter();

            var exitCode = command.Execute(fixture.Provider, "erin",
                new FakePasswordSource("replacement-1"), new StringWriter(), error);

            Assert.Equal(ExitCodes.DatabaseUnavailable, exitCode);
            Assert.Contains("server appears to be running", error.ToString());

            // Release the lock before disposing the connection, so that the
            // pooled handle does not keep holding it.
            ManageAccountTestFixture.ReleaseWriteLock(locked);
        }

        // The old password is still in effect after the refused reset.
        var auth = fixture.GetAuthentication("erin");
        Assert.True(PasswordHasher.Verify("initial-password", auth.Salt,
            auth.Hash, auth.Opslimit, auth.Memlimit));
    }

    [Fact]
    public void SetPassword_PasswordSourceFailure_ReturnsUsageError()
    {
        fixture.AddAccount("frank", "initial-password");

        var command = new SetPasswordCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "frank",
            new FailingPasswordSource(), new StringWriter(), error);

        Assert.Equal(ExitCodes.UsageError, exitCode);

        // The stored password must be unchanged.
        var auth = fixture.GetAuthentication("frank");
        Assert.True(PasswordHasher.Verify("initial-password", auth.Salt,
            auth.Hash, auth.Opslimit, auth.Memlimit));
    }

    [Fact]
    public void StdinPasswordSource_ReadsFirstLine()
    {
        var source = new StdinPasswordSource(new StringReader("line-one\nline-two\n"));

        Assert.Equal("line-one", source.ReadPassword(new StringWriter()));
    }

    [Fact]
    public void StdinPasswordSource_EmptyInput_ReportsError()
    {
        var source = new StdinPasswordSource(new StringReader(""));
        var error = new StringWriter();

        Assert.Null(source.ReadPassword(error));
        Assert.Contains("No password was provided", error.ToString());
    }

    /// <summary>
    ///     Password source that always succeeds with a fixed password.
    /// </summary>
    private sealed class FakePasswordSource(string password) : IPasswordSource
    {
        public string? ReadPassword(TextWriter errorOut)
        {
            return password;
        }
    }

    /// <summary>
    ///     Password source that always fails, reporting a message.
    /// </summary>
    private sealed class FailingPasswordSource : IPasswordSource
    {
        public string? ReadPassword(TextWriter errorOut)
        {
            errorOut.WriteLine("Failed to read the password.");
            return null;
        }
    }
}
