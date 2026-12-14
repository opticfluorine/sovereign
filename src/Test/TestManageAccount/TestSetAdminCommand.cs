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

using Microsoft.Data.Sqlite;
using Sovereign.Persistence.Database.Sqlite;
using Xunit;

namespace Sovereign.ManageAccount;

/// <summary>
///     Unit tests for SetAdminCommand against a real SQLite database.
/// </summary>
public class TestSetAdminCommand : IClassFixture<ManageAccountTestFixture>
{
    private readonly ManageAccountTestFixture fixture;

    public TestSetAdminCommand(ManageAccountTestFixture fixture)
    {
        this.fixture = fixture;
    }

    [Fact]
    public void SetAdmin_True_GrantsAdminToAllLivePlayers()
    {
        var accountId = fixture.AddAccount("alice", "initial-password");
        fixture.AddPlayer(accountId, 100, "Bob");
        fixture.AddPlayer(accountId, 101, "Carol");

        var command = new SetAdminCommand();
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "alice", true, output, error);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(error.ToString());

        var players = fixture.Provider.ListPlayersWithAdminQuery.ListPlayersWithAdmin(accountId);
        Assert.Equal(2, players.Count);
        Assert.Contains(players, player => player.Name == "Bob" && player.IsAdmin);
        Assert.Contains(players, player => player.Name == "Carol" && player.IsAdmin);

        Assert.Contains("Granted admin to player \"Bob\".", output.ToString());
        Assert.Contains("Granted admin to player \"Carol\".", output.ToString());
    }

    [Fact]
    public void SetAdmin_False_RevokesAdminFromAllLivePlayers()
    {
        var accountId = fixture.AddAccount("bruce", "initial-password");
        fixture.AddPlayer(accountId, 110, "Dave");
        fixture.AddPlayer(accountId, 111, "Eve");
        Assert.True(new SetAdminCommand().Execute(fixture.Provider, "bruce", true,
            new StringWriter(), new StringWriter()) == ExitCodes.Success);

        var command = new SetAdminCommand();
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "BRUCE", false, output, error);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(error.ToString());

        var players = fixture.Provider.ListPlayersWithAdminQuery.ListPlayersWithAdmin(accountId);
        Assert.Equal(2, players.Count);
        Assert.DoesNotContain(players, player => player.IsAdmin);
        Assert.Contains("Revoked admin from player \"Dave\".", output.ToString());
        Assert.Contains("Revoked admin from player \"Eve\".", output.ToString());
    }

    [Fact]
    public void SetAdmin_DeletedPlayerIsUntouched()
    {
        var accountId = fixture.AddAccount("clara", "initial-password");
        fixture.AddPlayer(accountId, 120, "Frank");
        fixture.AddPlayer(accountId, 121, "Grace");

        // Grace is deleted after having been granted admin.
        Assert.True(fixture.Provider.AddAdminRoleQuery.TryAddAdminRole("Grace"));
        fixture.DeletePlayer(121);

        var exitCode = new SetAdminCommand().Execute(fixture.Provider, "clara", false,
            new StringWriter(), new StringWriter());

        Assert.Equal(ExitCodes.Success, exitCode);

        // Frank (live) lost admin, but the deleted Grace kept it.
        Assert.False(fixture.IsAdmin(120));
        Assert.True(fixture.IsAdmin(121));
    }

    [Fact]
    public void SetAdmin_UnknownUsername_ReturnsNotFound()
    {
        var command = new SetAdminCommand();
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "nobody", true,
            new StringWriter(), error);

        Assert.Equal(ExitCodes.NotFound, exitCode);
        Assert.Contains("No account found", error.ToString());
    }

    [Fact]
    public void SetAdmin_NoLivePlayers_ReturnsNotFound()
    {
        var accountId = fixture.AddAccount("derek", "initial-password");
        fixture.AddPlayer(accountId, 130, "Heidi");
        fixture.DeletePlayer(130);

        var command = new SetAdminCommand();
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "derek", true,
            new StringWriter(), error);

        Assert.Equal(ExitCodes.NotFound, exitCode);
        Assert.Contains("no player characters", error.ToString());
    }

    [Fact]
    public void SetAdmin_DatabaseLockedByRunningServer_ReturnsDatabaseUnavailable()
    {
        var accountId = fixture.AddAccount("erin", "initial-password");
        fixture.AddPlayer(accountId, 140, "Ivan");

        // Simulate a running server by holding the write lock on a second
        // connection. The command must refuse to write.
        using (var locked = fixture.OpenWriteLockedConnection())
        {
            var command = new SetAdminCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
            var error = new StringWriter();

            var exitCode = command.Execute(fixture.Provider, "erin", true,
                new StringWriter(), error);

            Assert.Equal(ExitCodes.DatabaseUnavailable, exitCode);
            Assert.Contains("server appears to be running", error.ToString());
            Assert.False(fixture.IsAdmin(140));

            // Release the lock before disposing the connection, so that the
            // pooled handle does not keep holding it.
            ManageAccountTestFixture.ReleaseWriteLock(locked);
        }

        // With the lock released, the same command succeeds.
        var retry = new SetAdminCommand(new SqliteExclusiveLockProbe(TimeSpan.FromSeconds(1)));
        var exitCodeAfterRelease = retry.Execute(fixture.Provider, "erin", true,
            new StringWriter(), new StringWriter());
        Assert.Equal(ExitCodes.Success, exitCodeAfterRelease);
        Assert.True(fixture.IsAdmin(140));
    }

    [Fact]
    public void SetAdmin_PrintsStopServerNotice()
    {
        var accountId = fixture.AddAccount("fred", "initial-password");
        fixture.AddPlayer(accountId, 150, "Judy");

        var output = new StringWriter();
        new SetAdminCommand().Execute(fixture.Provider, "fred", true, output, new StringWriter());

        Assert.Contains("server must be stopped", output.ToString());
    }
}
