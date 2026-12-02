namespace DbMcp.Server;

/// <summary>The arguments the stdio server itself understands: today only <c>--connections &lt;file&gt;</c>,
/// which names the JSON file holding the connections to serve.</summary>
/// <remarks>
/// <para>
/// WHY an argument and not only appsettings.json: a Claude Desktop extension (.mcpb) passes the user's
/// chosen connections file on the command line (<c>${user_config.connections_file}</c>); its connections are
/// added to those in appsettings.json. Claude Desktop replaces the package's own files on every extension
/// update, so the user's connections belong in a file outside it. Without the argument, connections come
/// from appsettings.json exactly as before.
/// </para>
/// <para>
/// The option is removed from <see cref="HostArgs"/> before the host sees the arguments: the host's
/// command-line provider would otherwise store the path under the key <c>connections</c>, which collides
/// with the <c>Connections</c> section because configuration keys ignore case.
/// </para>
/// </remarks>
/// <param name="ConnectionsFile">Full path of the connections file, or <see langword="null"/> when the option was not given.</param>
/// <param name="HostArgs">Every other argument, in order, for the generic host.</param>
public sealed record ServerArguments(string? ConnectionsFile, string[] HostArgs)
{
    /// <summary>The option naming the connections file.</summary>
    public const string ConnectionsOption = "--connections";

    /// <summary>True for a token that is one of the server's own options, so the CLI verb dispatcher lets it through.</summary>
    public static bool IsServerOption(string token) =>
        token.Equals(ConnectionsOption, StringComparison.OrdinalIgnoreCase)
        || token.StartsWith(ConnectionsOption + "=", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the server's options out of the process arguments.</summary>
    /// <param name="args">The process arguments.</param>
    /// <param name="launchDirectory">The working directory at launch. A relative path resolves against it, not
    /// against the exe folder the server later switches to.</param>
    /// <exception cref="ArgumentException">The option has no path, or is given more than once.</exception>
    public static ServerArguments Parse(IReadOnlyList<string> args, string launchDirectory)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? file = null;
        var seen = false;
        var hostArgs = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (!IsServerOption(token)) { hostArgs.Add(token); continue; }

            var value = token.Length > ConnectionsOption.Length
                ? token[(ConnectionsOption.Length + 1)..]
                : NextValue(args, ref i);
            if (value is null)
                throw new ArgumentException($"{ConnectionsOption} needs a file path: {ConnectionsOption} <file>.");
            if (seen)
                throw new ArgumentException($"{ConnectionsOption} was given more than once; give one file.");
            seen = true;
            // No file when the value is empty or is the extension's own placeholder left unfilled: the extension
            // always passes the option, and when the user picked no connections file Claude Desktop passes the
            // literal "${user_config.connections_file}" (seen 2026-12-01 21:10, despite the manifest's default "").
            file = IsUnset(value) ? null : Path.GetFullPath(value, launchDirectory);
        }

        return new ServerArguments(file, [.. hostArgs]);
    }

    /// <summary>True for an empty value or an unfilled extension placeholder such as <c>${user_config.connections_file}</c>.</summary>
    private static bool IsUnset(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 0
            || (trimmed.StartsWith("${user_config.", StringComparison.Ordinal) && trimmed.EndsWith('}'));
    }

    /// <summary>The token after the option, unless it is missing or is itself another option.</summary>
    private static string? NextValue(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal)) return null;
        return args[++i];
    }
}
