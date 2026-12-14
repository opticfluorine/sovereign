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
///     Unit tests for DatabaseOpener.
/// </summary>
public class TestDatabaseOpener : IClassFixture<ManageAccountTestFixture>
{
    private readonly ManageAccountTestFixture fixture;

    public TestDatabaseOpener(ManageAccountTestFixture fixture)
    {
        this.fixture = fixture;
    }

    [Fact]
    public void TryOpen_MissingFile_ReturnsNullWithoutCreatingDatabase()
    {
        var missingPath = Path.Combine(Path.GetTempPath(),
            "sovereign-manageaccount-missing-" + Guid.NewGuid().ToString("N") + ".db");
        var opener = new DatabaseOpener();
        var error = new StringWriter();

        var provider = opener.TryOpen(missingPath, error);

        Assert.Null(provider);
        Assert.Contains("Database not found", error.ToString());
        Assert.False(File.Exists(missingPath));
    }

    [Fact]
    public void TryOpen_NonSovereignDatabase_ReturnsNull()
    {
        var garbagePath = Path.Combine(Path.GetTempPath(),
            "sovereign-manageaccount-garbage-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllBytes(garbagePath, "this is not a database"u8.ToArray());
        try
        {
            var opener = new DatabaseOpener();
            var error = new StringWriter();

            var provider = opener.TryOpen(garbagePath, error);

            Assert.Null(provider);
            Assert.Contains("Could not open database", error.ToString());
        }
        finally
        {
            File.Delete(garbagePath);
        }
    }

    [Fact]
    public void TryOpen_EmptyFile_ReturnsNull()
    {
        var emptyPath = Path.Combine(Path.GetTempPath(),
            "sovereign-manageaccount-empty-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllBytes(emptyPath, Array.Empty<byte>());
        try
        {
            var opener = new DatabaseOpener();
            var error = new StringWriter();

            var provider = opener.TryOpen(emptyPath, error);

            Assert.Null(provider);
            Assert.Contains("Could not open database", error.ToString());
        }
        finally
        {
            File.Delete(emptyPath);
        }
    }

    [Fact]
    public void TryOpen_ValidDatabase_ReturnsProvider()
    {
        var opener = new DatabaseOpener();
        var error = new StringWriter();

        using var provider = opener.TryOpen(fixture.DbPath, error);

        Assert.NotNull(provider);
        Assert.Empty(error.ToString());

        // The opened provider must be usable.
        var accounts = provider!.ListAccountsQuery.ListAccounts();
        Assert.NotNull(accounts);
    }
}
