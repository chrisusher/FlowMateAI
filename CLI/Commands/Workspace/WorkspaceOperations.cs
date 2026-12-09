using Services.Repositories;
using Services.Workspaces;
using Shared.Contracts;
using Shared.Enums;
using Shared.Models;

namespace CLI.Commands.Workspace;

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

        for (var sessionIndex = 0; sessionIndex < count; sessionIndex++)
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
            cursor = finish.AddMinutes((sessionIndex + 1) % 4 == 0 ? 15 : 5);
        }

        return records;
    }
}
