using System.CommandLine;
using CLI.Commands.Database;
using CLI.Commands.Migrations;
using CLI.Commands.User;
using CLI.Commands.Workspace;
using Shared.Exceptions;

namespace CLI.Commands;

internal static class CliCommandLine
{
    public static RootCommand Create()
    {
        var root = new RootCommand("FlowMate administrative CLI");
        root.Subcommands.Add(DatabaseCommand.Create());
        root.Subcommands.Add(MigrationsCommand.Create());
        root.Subcommands.Add(UserCommand.Create());
        root.Subcommands.Add(TasksCommand.Create());
        root.Subcommands.Add(LogsCommand.Create());

        return root;
    }
}

internal static class CliError
{
    public static string SafeError(Exception exception) => exception switch
    {
        Auth0ManagementException auth0 => auth0.Message,
        InvalidOperationException invalid when invalid.Message is "ConnectionStrings:Storage is required for user reset."
            or "Database:AccountEndpoint and Database:Key (or ConnectionStrings:database) are required for user reset."
            or "Database:AccountEndpoint and Database:Key (or ConnectionStrings:database) are required for granting Pro access." => invalid.Message,
        _ => "an operation error occurred. Check configuration and service availability."
    };
}
