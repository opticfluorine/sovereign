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

using Xunit;

namespace Sovereign.ManageAccount;

/// <summary>
///     Unit tests for ListCommand against a real SQLite database.
/// </summary>
public class TestListCommand : IClassFixture<ManageAccountTestFixture>
{
    private readonly ManageAccountTestFixture fixture;

    public TestListCommand(ManageAccountTestFixture fixture)
    {
        this.fixture = fixture;
    }

    [Fact]
    public void List_AllAccounts_ShowsUsernamesAndPlayersWithoutSensitiveData()
    {
        var aliceId = fixture.AddAccount("alice", "initial-password");
        var bobId = fixture.AddAccount("bob", "initial-password");
        fixture.AddPlayer(aliceId, 200, "AliceHero");
        fixture.AddPlayer(bobId, 201, "BobHero");
        fixture.AddPlayer(bobId, 202, "BobAlt");

        var aliceAuth = fixture.GetAuthentication("alice");
        var bobAuth = fixture.GetAuthentication("bob");

        var command = new ListCommand();
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, null, output, error);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(error.ToString());
        var text = output.ToString();
        Assert.Contains("alice:", text);
        Assert.Contains("bob:", text);
        Assert.Contains("AliceHero", text);
        Assert.Contains("BobHero", text);
        Assert.Contains("BobAlt", text);

        // The output must contain no identifiers or hashes.
        Assert.DoesNotContain(aliceId.ToString(), text);
        Assert.DoesNotContain(bobId.ToString(), text);
        Assert.DoesNotContain(Convert.ToBase64String(aliceAuth.Salt), text);
        Assert.DoesNotContain(Convert.ToBase64String(aliceAuth.Hash), text);
        Assert.DoesNotContain(Convert.ToBase64String(bobAuth.Salt), text);
        Assert.DoesNotContain(Convert.ToBase64String(bobAuth.Hash), text);
    }

    [Fact]
    public void List_SingleUsername_CaseInsensitive_ShowsOnlyThatAccount()
    {
        var aliceId = fixture.AddAccount("casealice", "initial-password");
        fixture.AddAccount("casebob", "initial-password");
        fixture.AddPlayer(aliceId, 210, "CaseAliceHero");

        var command = new ListCommand();
        var output = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "CASEALICE", output, new StringWriter());

        Assert.Equal(ExitCodes.Success, exitCode);
        var text = output.ToString();
        Assert.Contains("casealice:", text);
        Assert.Contains("CaseAliceHero", text);
        Assert.DoesNotContain("casebob:", text);
    }

    [Fact]
    public void List_ShowsAdminStateOfPlayers()
    {
        var accountId = fixture.AddAccount("adminstate", "initial-password");
        fixture.AddPlayer(accountId, 220, "AdminPlayer");
        fixture.AddPlayer(accountId, 221, "RegularPlayer");

        // Grant admin to one player directly through the per-player role
        // query. The account-wide SetAdminCommand would grant admin to every
        // character on the account by design, which would make the two
        // players indistinguishable here.
        Assert.True(fixture.Provider.AddAdminRoleQuery.TryAddAdminRole("AdminPlayer"));

        var command = new ListCommand();
        var output = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "adminstate", output, new StringWriter());

        Assert.Equal(ExitCodes.Success, exitCode);
        var text = output.ToString();
        Assert.Contains("AdminPlayer (admin)", text);
        Assert.Contains("RegularPlayer", text);
        Assert.DoesNotContain("RegularPlayer (admin)", text);
    }

    [Fact]
    public void List_AccountWithNoPlayers()
    {
        fixture.AddAccount("playerless", "initial-password");

        var command = new ListCommand();
        var output = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "playerless", output, new StringWriter());

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("playerless:", output.ToString());
        Assert.Contains("(no player characters)", output.ToString());
    }

    [Fact]
    public void List_UnknownUsername_ReturnsNotFound()
    {
        var command = new ListCommand();
        var error = new StringWriter();

        var exitCode = command.Execute(fixture.Provider, "nobody", new StringWriter(), error);

        Assert.Equal(ExitCodes.NotFound, exitCode);
        Assert.Contains("No account found", error.ToString());
    }

    [Fact]
    public void List_EmptyDatabase_ReturnsSuccess()
    {
        // Use a fresh, empty database: the shared class fixture accumulates
        // accounts created by the other tests.
        var provider = ManageAccountTestFixture.CreateEmptyDatabase(out var dbPath);
        using (provider)
        {
            var command = new ListCommand();
            var output = new StringWriter();

            var exitCode = command.Execute(provider, null, output, new StringWriter());

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Empty(output.ToString());
        }

        ManageAccountTestFixture.DeleteDatabaseFiles(dbPath);
    }
}
