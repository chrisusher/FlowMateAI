using System.CommandLine;

namespace CLI.Commands.Workspace;

internal static class LogsCommand
{
    public static Command Create()
    {
        var command = new Command("logs", "List focus sessions on a local date.");
        var user = new Argument<string>("user_id");
        var task = new Argument<string?>("task_id")
        {
            Arity = ArgumentArity.ZeroOrOne
        };
        var date = new Option<string>("--date")
        {
            Required = true
        };

        command.Arguments.Add(user);
        command.Arguments.Add(task);
        command.Options.Add(date);

        command.SetAction(async (parse, ct) => await WorkspaceCommandRunner.RunAsync(async (workspace, _, token) =>
        {
            var data = await workspace.LoadAsync(parse.GetValue(user)!, token);
            var zone = WorkspaceOperations.Zone(data.Workspace.TimeZone);
            var day = WorkspaceCommandRunner.ParseDate(parse.GetValue(date));

            foreach (var session in WorkspaceOperations.FilterLogs(data.Workspace, parse.GetValue(task), day, zone))
            {
                Console.WriteLine($"{session.Id}\t{session.TaskId}\t{session.ProjectId}\t{TimeZoneInfo.ConvertTime(session.StartedAt, zone):yyyy-MM-dd HH:mm zzz}\t{TimeZoneInfo.ConvertTime(session.EndedAt, zone):yyyy-MM-dd HH:mm zzz}\t{session.FocusMinutes} min");
            }
        }, ct));
        command.Subcommands.Add(AddLogsCommand.Create());

        return command;
    }
}
