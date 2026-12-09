using System.CommandLine;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Services.Repositories;
using Services.Workspaces;
using Shared.Contracts;
using Shared.Enums;
using Shared.Models;

namespace CLI.Commands;

internal static class WorkspaceCommands
{
    public static Command Tasks()
    {
        var command = new Command("tasks", "List tasks in a user's workspace.");
        var user = new Argument<string>("user_id");
        var project = new Argument<string?>("project_id") { Arity = ArgumentArity.ZeroOrOne };
        var active = new Option<bool>("--active");
        command.Arguments.Add(user);
        command.Arguments.Add(project);
        command.Options.Add(active);
        command.SetAction(async (parse, ct) => await RunAsync(async (workspace, _, token) =>
        {
            var data = await workspace.LoadAsync(parse.GetValue(user)!, token);

            foreach (var task in WorkspaceOperations.FilterTasks(data.Workspace, parse.GetValue(project), parse.GetValue(active)))
            {
                Console.WriteLine($"{task.Id}\t{task.ProjectId}\t{(task.IsComplete ? "complete" : "active")}\t{task.Title}");
            }
        }, ct));

        return command;
    }

    public static Command Logs()
    {
        var command = new Command("logs", "List focus sessions on a local date.");
        var user = new Argument<string>("user_id");
        var task = new Argument<string?>("task_id") { Arity = ArgumentArity.ZeroOrOne };
        var date = new Option<string>("--date") { Required = true };
        command.Arguments.Add(user);
        command.Arguments.Add(task);
        command.Options.Add(date);
        command.SetAction(async (parse, ct) => await RunAsync(async (workspace, _, token) =>
        {
            var data = await workspace.LoadAsync(parse.GetValue(user)!, token);
            var zone = WorkspaceOperations.Zone(data.Workspace.TimeZone);
            var day = ParseDate(parse.GetValue(date));

            foreach (var session in WorkspaceOperations.FilterLogs(data.Workspace, parse.GetValue(task), day, zone))
            {
                Console.WriteLine($"{session.Id}\t{session.TaskId}\t{session.ProjectId}\t{TimeZoneInfo.ConvertTime(session.StartedAt, zone):yyyy-MM-dd HH:mm zzz}\t{TimeZoneInfo.ConvertTime(session.EndedAt, zone):yyyy-MM-dd HH:mm zzz}\t{session.FocusMinutes} min");
            }
        }, ct));
        command.Subcommands.Add(Add());

        return command;
    }

    private static Command Add()
    {
        var command = new Command("add", "Add pomodoro sessions.");
        var user = new Argument<string>("user_id");
        var task = new Argument<string>("task_id");
        var date = new Option<string>("--date") { Required = true };
        var start = new Option<string>("--start") { Required = true };
        var count = new Option<int>("--pomodoros") { Required = true };
        command.Arguments.Add(user);
        command.Arguments.Add(task);
        command.Options.Add(date);
        command.Options.Add(start);
        command.Options.Add(count);
        command.SetAction(async (parse, ct) => await RunAsync(async (workspace, _, token) =>
        {
            if (!TimeOnly.TryParseExact(parse.GetValue(start), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                throw new ArgumentException("--start must use HH:mm.");
            }
            var added = await workspace.AddAsync(parse.GetValue(user)!, parse.GetValue(task)!, ParseDate(parse.GetValue(date)), time, parse.GetValue(count), token);
            Console.WriteLine($"Added {added} session record(s).");
        }, ct));

        return command;
    }

    private static DateOnly ParseDate(string? value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? date : throw new ArgumentException("--date must use YYYY-MM-DD.");

    private static async Task<int> RunAsync(Func<WorkspaceOperations, IServiceProvider, CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            using var host = Program.CreateHost();
            await host.StartAsync(cancellationToken);
            using var linked = Program.LinkCancellation(host, cancellationToken);
            await using var scope = host.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var operations = new WorkspaceOperations(services.GetRequiredService<IWorkspaceRepository>(), services.GetRequiredService<IWorkspaceService>());
            await action(operations, services, linked.Token);

            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Operation cancelled.");

            return 2;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);

            return 1;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine(exception.Message);

            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Workspace operation failed: {CliError.SafeError(exception)}");

            return 1;
        }
    }
}

internal sealed class WorkspaceOperations(IWorkspaceRepository repository, IWorkspaceService service)
{
    public static IEnumerable<TaskRecord> FilterTasks(WorkspaceSnapshot workspace, string? projectId, bool active) =>
        workspace.Tasks.Where(task => (projectId is null || task.ProjectId == projectId) && (!active || !task.IsComplete));

    public static IEnumerable<FocusSessionRecord> FilterLogs(WorkspaceSnapshot workspace, string? taskId, DateOnly date, TimeZoneInfo zone) =>
        workspace.Sessions.Where(session => (taskId is null || session.TaskId == taskId) &&
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(session.StartedAt, zone).DateTime) == date).OrderBy(session => session.StartedAt);

    public async Task<WorkspaceResponse> LoadAsync(string userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId) || await repository.GetAsync(userId, cancellationToken) is null)
        {
            throw new ArgumentException($"Workspace not found for user '{userId}'.");
        }

        return await service.GetAsync(userId, cancellationToken);
    }

    public async Task<int> AddAsync(string userId, string taskId, DateOnly date, TimeOnly time, int count, CancellationToken cancellationToken)
    {
        if (count is < 1 or > 1000)
        {
            throw new ArgumentException("--pomodoros must be between 1 and 1000.");
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var response = await LoadAsync(userId, cancellationToken);
            var workspace = response.Workspace;
            var task = workspace.Tasks.FirstOrDefault(t => t.Id == taskId) ?? throw new ArgumentException($"Task '{taskId}' was not found in this workspace.");
            var project = workspace.Projects.FirstOrDefault(p => p.Id == task.ProjectId) ?? throw new ArgumentException($"Project '{task.ProjectId}' was not found in this workspace.");
            var sessions = Generate(date, time, count, Zone(workspace.TimeZone), task, project);

            foreach (var session in sessions)
            {
                var conflict = workspace.Sessions.FirstOrDefault(existing => session.StartedAt < existing.EndedAt && existing.StartedAt < session.EndedAt);

                if (conflict is not null)
                {
                    throw new InvalidOperationException($"Session conflicts with existing session '{conflict.Id}' ({conflict.StartedAt:O}–{conflict.EndedAt:O}). No sessions were added.");
                }
            }
            workspace.Sessions.AddRange(sessions);
            var result = await service.SaveAsync(userId, new WorkspaceSaveRequest(workspace, response.Revision), cancellationToken);

            if (result.Response is not null)
            {
                return sessions.Count;
            }

            if (result.ErrorCode != WorkspaceSaveErrorCode.RevisionConflict)
            {
                throw new InvalidOperationException(result.ErrorMessage ?? "Workspace save failed.");
            }
        }
        throw new InvalidOperationException("Workspace revision kept changing; no sessions were added. Try again.");
    }

    public static TimeZoneInfo Zone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            throw new ArgumentException("The workspace time zone is unusable.");
        }
    }

    public static List<FocusSessionRecord> Generate(DateOnly date, TimeOnly time, int count, TimeZoneInfo zone, TaskRecord task, ProjectRecord project)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
        {
            throw new ArgumentException("The local start time is invalid or ambiguous in the workspace time zone.");
        }
        var cursor = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
        var records = new List<FocusSessionRecord>();

        for (var i = 0; i < count; i++)
        {
            var finish = cursor.AddMinutes(25);

            while (cursor < finish)
            {
                var midnight = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(cursor, zone).Date.AddDays(1), DateTimeKind.Unspecified);

                while (zone.IsInvalidTime(midnight))
                {
                    midnight = midnight.AddMinutes(1);
                }
                var boundary = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, zone), TimeSpan.Zero);
                var end = boundary > cursor && boundary < finish ? boundary : finish;
                var seconds = (end - cursor).TotalSeconds;
                records.Add(new FocusSessionRecord
                {
                    StartedAt = cursor,
                    EndedAt = end,
                    FocusSeconds = seconds,
                    FocusMinutes = (int)(seconds / 60),
                    PlannedSeconds = 1500,
                    TaskId = task.Id,
                    TaskName = task.Title,
                    ProjectId = project.Id,
                    ProjectName = project.Name,
                    ProjectColour = project.Color,
                    Intervals = [new FocusIntervalRecord
                    {
                        StartedAt = cursor,
                        EndedAt = end
                    }]
                });
                cursor = end;
            }
            cursor = finish.AddMinutes((i + 1) % 4 == 0 ? 15 : 5);
        }

        return records;
    }
}
