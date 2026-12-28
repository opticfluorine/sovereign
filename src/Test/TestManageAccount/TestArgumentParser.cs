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
///     Unit tests for the strict argument parser.
/// </summary>
public class TestArgumentParser
{
    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    [InlineData("help")]
    public void IsHelpRequest_RecognizesHelpOptions(string option)
    {
        Assert.True(ArgumentParser.IsHelpRequest([option]));
    }

    [Fact]
    public void IsHelpRequest_RejectsOtherArguments()
    {
        Assert.False(ArgumentParser.IsHelpRequest(["--player"]));
        Assert.False(ArgumentParser.IsHelpRequest(["path.db", "--help"]));
        Assert.False(ArgumentParser.IsHelpRequest(Array.Empty<string>()));
    }

    [Fact]
    public void Parse_SetAdmin_True()
    {
        var parsed = ArgumentParser.TryParse(["path.db", "setadmin", "alice", "true"],
            new StringWriter());

        Assert.NotNull(parsed);
        Assert.Equal(ManageAccountCommand.SetAdmin, parsed!.Command);
        Assert.Equal("path.db", parsed.DatabasePath);
        Assert.Equal("alice", parsed.Username);
        Assert.True(parsed.GrantAdmin);
    }

    [Fact]
    public void Parse_SetAdmin_False_CaseInsensitiveValue()
    {
        var parsed = ArgumentParser.TryParse(["path.db", "setadmin", "alice", "FALSE"],
            new StringWriter());

        Assert.NotNull(parsed);
        Assert.False(parsed!.GrantAdmin);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("yes")]
    [InlineData("--player")]
    [InlineData("")]
    public void Parse_SetAdmin_InvalidValue_ReturnsNull(string value)
    {
        var error = new StringWriter();

        var parsed = ArgumentParser.TryParse(["path.db", "setadmin", "alice", value], error);

        Assert.Null(parsed);
        Assert.NotEmpty(error.ToString());
    }

    [Fact]
    public void Parse_SetAdmin_PlayerFilter()
    {
        var parsed = ArgumentParser.TryParse(
            ["path.db", "setadmin", "alice", "true", "--player", "AliceMule"],
            new StringWriter());

        Assert.NotNull(parsed);
        Assert.Equal(ManageAccountCommand.SetAdmin, parsed!.Command);
        Assert.Equal("alice", parsed.Username);
        Assert.True(parsed.GrantAdmin);
        Assert.Equal("AliceMule", parsed.PlayerName);
    }

    [Fact]
    public void Parse_SetAdmin_WithoutPlayerFilter_HasNoPlayerName()
    {
        var parsed = ArgumentParser.TryParse(["path.db", "setadmin", "alice", "true"],
            new StringWriter());

        Assert.NotNull(parsed);
        Assert.Null(parsed!.PlayerName);
    }

    [Theory]
    [InlineData("path.db;setadmin;alice;true;--player")]
    [InlineData("path.db;setadmin;alice;true;--player;--password-stdin")]
    [InlineData("path.db;setadmin;alice;true;--player;Bob;extra")]
    [InlineData("path.db;setadmin;alice;true;--other;Bob")]
    public void Parse_SetAdmin_InvalidPlayerOption_ReturnsNull(string joinedArgs)
    {
        var error = new StringWriter();

        Assert.Null(ArgumentParser.TryParse(SplitArgs(joinedArgs), error));
        Assert.NotEmpty(error.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("path.db")]
    [InlineData("path.db;setadmin")]
    [InlineData("path.db;setadmin;alice")]
    [InlineData("path.db;setadmin;alice;true;extra")]
    [InlineData("--player;list;alice")]
    [InlineData("path.db;nonsense;alice")]
    [InlineData("path.db;SETADMIN")]
    public void Parse_MissingOrInvalidArguments_ReturnsNull(string joinedArgs)
    {
        var error = new StringWriter();

        Assert.Null(ArgumentParser.TryParse(SplitArgs(joinedArgs), error));
        Assert.NotEmpty(error.ToString());
    }

    [Fact]
    public void Parse_SetPassword_Interactive()
    {
        var parsed = ArgumentParser.TryParse(["path.db", "setpassword", "alice"],
            new StringWriter());

        Assert.NotNull(parsed);
        Assert.Equal(ManageAccountCommand.SetPassword, parsed!.Command);
        Assert.Equal("alice", parsed.Username);
        Assert.False(parsed.PasswordFromStdin);
    }

    [Fact]
    public void Parse_SetPassword_Stdin()
    {
        var parsed = ArgumentParser.TryParse(["path.db", "setpassword", "alice", "--password-stdin"],
            new StringWriter());

        Assert.NotNull(parsed);
        Assert.True(parsed!.PasswordFromStdin);
    }

    [Fact]
    public void Parse_SetPassword_PasswordAsArgumentIsRejected()
    {
        // Passwords must never be accepted as command line arguments.
        var error = new StringWriter();

        var parsed = ArgumentParser.TryParse(["path.db", "setpassword", "alice", "secret"],
            error);

        Assert.Null(parsed);
        Assert.Contains("Unknown option", error.ToString());
    }

    [Fact]
    public void Parse_SetPassword_PlayerFilterIsRejected()
    {
        var error = new StringWriter();

        var parsed = ArgumentParser.TryParse(["path.db", "setpassword", "alice", "--player", "Bob"],
            error);

        Assert.Null(parsed);
        Assert.Contains("--player", error.ToString());
        Assert.Contains("only valid for setadmin", error.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("alice")]
    public void Parse_List(string? username)
    {
        var args = username == null
            ? new[] { "path.db", "list" }
            : new[] { "path.db", "list", username };

        var parsed = ArgumentParser.TryParse(args, new StringWriter());

        Assert.NotNull(parsed);
        Assert.Equal(ManageAccountCommand.List, parsed!.Command);
        Assert.Equal(username, parsed.Username);
    }

    [Fact]
    public void Parse_List_PlayerFilterIsRejected()
    {
        // A --player filter is intentionally not supported.
        var error = new StringWriter();

        var parsed = ArgumentParser.TryParse(["path.db", "list", "--player", "Bob"],
            error);

        Assert.Null(parsed);
        Assert.Contains("--player", error.ToString());
        Assert.Contains("only valid for setadmin", error.ToString());
    }

    [Theory]
    [InlineData("path.db;list;alice;bob")]
    [InlineData("path.db;setpassword;--password-stdin;alice")]
    [InlineData("path.db;setpassword;alice;--password-stdin;extra")]
    [InlineData("path.db;setpassword;alice;--other")]
    public void Parse_MisplacedArguments_ReturnsNull(string joinedArgs)
    {
        Assert.Null(ArgumentParser.TryParse(SplitArgs(joinedArgs), new StringWriter()));
    }

    /// <summary>
    ///     Splits a semicolon-joined argument list for use in theories.
    /// </summary>
    /// <param name="joinedArgs">Semicolon-joined arguments.</param>
    /// <returns>Arguments.</returns>
    private static string[] SplitArgs(string joinedArgs)
    {
        return joinedArgs.Length == 0 ? Array.Empty<string>() : joinedArgs.Split(';');
    }
}
