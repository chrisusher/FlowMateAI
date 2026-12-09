using System.CommandLine;

namespace CLI.Commands.Workspace;

internal static class TasksCommand
{
    public static Command Create()
    {
        var command = new Command("tasks", "List tasks in a user's workspace.");
        var user = new Argument<string>("user-id");
        var project = new Argument<string?>("project-id")
        {
            Arity = ArgumentArity.ZeroOrOne
        };
        var active = new Option<bool>("--active");

        command.Arguments.Add(user);
        command.Arguments.Add(project);
        command.Options.Add(active);

        command.SetAction(async (parse, ct) => await WorkspaceCommandRunner.RunAsync(async (workspace, _, token) =>
        {
            var data = await workspace.LoadAsync(parse.GetValue(user)!, token);

            foreach (var task in WorkspaceOperations.FilterTasks(data.Workspace, parse.GetValue(project), parse.GetValue(active)))
            {
                Console.WriteLine($"{task.Id}\t{task.ProjectId}\t{(task.IsComplete ? "complete" : "active")}\t{task.Title}");
            }
        }, ct));

        return command;
    }
}
