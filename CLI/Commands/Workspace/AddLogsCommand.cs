using System.CommandLine;
using System.Globalization;

namespace CLI.Commands.Workspace;

internal static class AddLogsCommand
{
    public static Command Create()
    {
        var command = new Command("add", "Add pomodoro sessions.");
        var user = new Argument<string>("user_id");
        var task = new Argument<string>("task_id");
        var date = new Option<string>("--date")
        {
            Required = true
        };
        var start = new Option<string>("--start")
        {
            Required = true
        };
        var count = new Option<int>("--pomodoros")
        {
            Required = true
        };

        command.Arguments.Add(user);
        command.Arguments.Add(task);
        command.Options.Add(date);
        command.Options.Add(start);
        command.Options.Add(count);

        command.SetAction(async (parse, ct) => await WorkspaceCommandRunner.RunAsync(async (workspace, _, token) =>
        {
            if (!TimeOnly.TryParseExact(parse.GetValue(start), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                throw new ArgumentException("--start must use HH:mm.");
            }

            var added = await workspace.AddAsync(parse.GetValue(user)!, parse.GetValue(task)!, WorkspaceCommandRunner.ParseDate(parse.GetValue(date)), time, parse.GetValue(count), token);
            Console.WriteLine($"Added {added} session record(s).");
        }, ct));

        return command;
    }
}
