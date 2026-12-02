using DbMcp.Server;

namespace DbMcp.Data.Tests;

public class ServerArgumentsTests
{
    private static readonly string LaunchDir = Path.Combine(Path.GetTempPath(), "dbmcp-launch");

    [Fact]
    public void No_arguments_means_no_connections_file()
    {
        var parsed = ServerArguments.Parse([], LaunchDir);

        Assert.Null(parsed.ConnectionsFile);
        Assert.Empty(parsed.HostArgs);
    }

    [Fact]
    public void A_relative_path_resolves_against_the_launch_directory()
    {
        var parsed = ServerArguments.Parse(["--connections", "conn.json"], LaunchDir);

        Assert.Equal(Path.Combine(LaunchDir, "conn.json"), parsed.ConnectionsFile);
    }

    [Fact]
    public void An_absolute_path_is_kept()
    {
        var absolute = Path.Combine(Path.GetTempPath(), "elsewhere", "conn.json");

        var parsed = ServerArguments.Parse(["--connections", absolute], LaunchDir);

        Assert.Equal(absolute, parsed.ConnectionsFile);
    }

    [Theory]
    [InlineData("--connections=conn.json")]
    [InlineData("--Connections=conn.json")]
    public void The_equals_form_and_any_letter_case_are_accepted(string token)
    {
        var parsed = ServerArguments.Parse([token], LaunchDir);

        Assert.Equal(Path.Combine(LaunchDir, "conn.json"), parsed.ConnectionsFile);
    }

    [Fact]
    public void The_option_is_removed_and_other_arguments_reach_the_host_in_order()
    {
        var parsed = ServerArguments.Parse(["a", "--connections", "conn.json", "--Logging:LogLevel:Default=Debug", "b"], LaunchDir);

        Assert.Equal(["a", "--Logging:LogLevel:Default=Debug", "b"], parsed.HostArgs);
    }

    public static TheoryData<string[]> WithoutAPath => new()
    {
        new[] { "--connections" },
        new[] { "--connections", "--other" },
    };

    public static TheoryData<string[]> WithAnEmptyPath => new()
    {
        new[] { "--connections", "" },
        new[] { "--connections", "   " },
        new[] { "--connections=" },
        // What Claude Desktop actually passed when no file was picked (2026-12-01 21:10).
        new[] { "--connections", "${user_config.connections_file}" },
    };

    [Theory]
    [MemberData(nameof(WithAnEmptyPath))]
    public void An_empty_path_means_no_connections_file_as_when_the_extension_setting_is_left_blank(string[] args)
    {
        var parsed = ServerArguments.Parse(args, LaunchDir);

        Assert.Null(parsed.ConnectionsFile);
        Assert.Empty(parsed.HostArgs);
    }

    [Fact]
    public void An_empty_path_given_twice_still_fails_loudly()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => ServerArguments.Parse(["--connections", "", "--connections", "b.json"], LaunchDir));

        Assert.Contains("more than once", ex.Message);
    }

    [Theory]
    [MemberData(nameof(WithoutAPath))]
    public void An_option_without_a_path_fails_loudly(string[] args)
    {
        var ex = Assert.Throws<ArgumentException>(() => ServerArguments.Parse(args, LaunchDir));

        Assert.Contains("needs a file path", ex.Message);
    }

    [Fact]
    public void The_option_given_twice_fails_loudly()
    {
        var ex = Assert.Throws<ArgumentException>(
            () => ServerArguments.Parse(["--connections", "a.json", "--connections", "b.json"], LaunchDir));

        Assert.Contains("more than once", ex.Message);
    }

    [Theory]
    [InlineData("--connections")]
    [InlineData("--connections=conn.json")]
    public void The_cli_verb_dispatcher_lets_the_option_through_to_the_server(string first)
    {
        var handled = Installer.TryHandleCli([first, "conn.json"], out var exitCode);

        Assert.False(handled);
        Assert.Equal(0, exitCode);
    }
}
