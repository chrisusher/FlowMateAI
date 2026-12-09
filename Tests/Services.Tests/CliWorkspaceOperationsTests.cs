using CLI.Commands.Workspace;
using Services.Database;
using Services.Repositories;
using Services.Workspaces;
using Shared.Contracts;
using Shared.Enums;
using Shared.Models;
using SystemTasks = System.Threading.Tasks;

namespace Services.Tests;

public class CliWorkspaceOperationsTests
{
    private static readonly TaskRecord _task = new()
    {
        Id = "task",
        ProjectId = "project",
        Title = "Task"
    };
    private static readonly ProjectRecord _project = new()
    {
        Id = "project",
        Name = "Project"
    };

    [Test]
    public void FilterTasks_ProjectAndActive_ReturnsMatchingTasks()
    {
        var workspace = new WorkspaceSnapshot
        {
            Tasks = [_task, new TaskRecord
            {
                Id = "done",
                ProjectId = "project",
                IsComplete = true
            }, new TaskRecord
            {
                Id = "other",
                ProjectId = "other"
            }]
        };
        Assert.That(WorkspaceOperations.FilterTasks(workspace, null, false).Count(), Is.EqualTo(3));
        Assert.That(WorkspaceOperations.FilterTasks(workspace, "project", true).Select(t => t.Id), Is.EqualTo(new[] { "task" }));
    }

    [Test]
    public void FilterLogs_HistoricalLocalDateAndTask_ReturnsMatchingRecords()
    {
        var workspace = new WorkspaceSnapshot
        {
            Sessions = [new FocusSessionRecord
            {
                Id = "match",
                TaskId = "task",
                StartedAt = new DateTimeOffset(2020, 7, 1, 23, 30, 0, TimeSpan.Zero)
            }, new FocusSessionRecord
            {
                Id = "other",
                TaskId = "other",
                StartedAt = new DateTimeOffset(2020, 7, 1, 23, 30, 0, TimeSpan.Zero)
            }]
        };
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        Assert.That(WorkspaceOperations.FilterLogs(workspace, "task", new DateOnly(2020, 7, 2), zone).Select(s => s.Id), Is.EqualTo(new[] { "match" }));
        Assert.That(WorkspaceOperations.FilterLogs(workspace, null, new DateOnly(2020, 7, 2), zone).Count(), Is.EqualTo(2));
    }

    [Test]
    public void Generate_FivePomodoros_IncludesShortAndLongBreaks()
    {
        var records = WorkspaceOperations.Generate(new DateOnly(2026, 1, 1), new TimeOnly(9, 0), 5, TimeZoneInfo.Utc, _task, _project);
        Assert.That(records.Select(r => r.StartedAt.Hour * 60 + r.StartedAt.Minute), Is.EqualTo(new[] { 540, 570, 600, 630, 670 }));
        Assert.That(FocusSessionRecord.TotalSessions(records), Is.EqualTo(5));
        Assert.That(records.All(r => r.Intervals.Count == 1 && r.TaskName == "Task" && r.ProjectName == "Project"), Is.True);
    }

    [Test]
    public void Generate_AcrossMidnight_SplitsWithoutLosingFocus()
    {
        var records = WorkspaceOperations.Generate(new DateOnly(2026, 1, 1), new TimeOnly(23, 50), 1, TimeZoneInfo.Utc, _task, _project);
        Assert.That(records.Select(r => r.FocusMinutes), Is.EqualTo(new[] { 10, 15 }));
        Assert.That(FocusSessionRecord.TotalSessions(records), Is.EqualTo(1));
        Assert.That(records[0].EndedAt, Is.EqualTo(records[1].StartedAt));
    }

    [TestCase(2026, 3, 29, 1, 30)]
    [TestCase(2026, 10, 25, 1, 30)]
    public void Generate_InvalidOrAmbiguousStart_Throws(int year, int month, int day, int hour, int minute)
    {
        Assert.Throws<ArgumentException>(() => WorkspaceOperations.Generate(new DateOnly(year, month, day), new TimeOnly(hour, minute), 1, TimeZoneInfo.FindSystemTimeZoneById("Europe/London"), _task, _project));
    }

    [Test]
    public async Task AddAsync_RevisionConflict_ReloadsAndRejectsNewOverlap()
    {
        var store = new FakeWorkspace();
        store.ConflictOnFirstSave = true;
        var operations = new WorkspaceOperations(store, store);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await operations.AddAsync("user", "task", new DateOnly(2026, 1, 1), new TimeOnly(9, 0), 1, CancellationToken.None));
        Assert.That(exception!.Message, Does.Contain("existing"));
        Assert.That(store.Saves, Is.EqualTo(1));
    }

    [Test]
    public async Task AddAsync_MissingTask_RejectsWithoutSaving()
    {
        var store = new FakeWorkspace();
        var operations = new WorkspaceOperations(store, store);
        await Assert.ThrowsAsync<ArgumentException>(async () => await operations.AddAsync("user", "missing", new DateOnly(2026, 1, 1), new TimeOnly(9, 0), 1, CancellationToken.None));
        Assert.That(store.Saves, Is.Zero);
    }

    private sealed class FakeWorkspace : IWorkspaceRepository, IWorkspaceService
    {
        public int Saves
        {
            get; private set;
        }
        public bool ConflictOnFirstSave
        {
            get; set;
        }
        private bool _overlap;

        public Task<WorkspaceDocument?> GetAsync(string ownerId, CancellationToken cancellationToken = default) => SystemTasks.Task.FromResult<WorkspaceDocument?>(new WorkspaceDocument());
        Task<WorkspaceResponse> IWorkspaceService.GetAsync(string ownerId, CancellationToken cancellationToken)
        {
            var workspace = new WorkspaceSnapshot
            {
                TimeZone = "UTC",
                Tasks = [_task],
                Projects = [_project],
                Sessions = _overlap ? [new FocusSessionRecord
                {
                    Id = "existing",
                    StartedAt = new DateTimeOffset(2026, 1, 1, 9, 10, 0, TimeSpan.Zero),
                    EndedAt = new DateTimeOffset(2026, 1, 1, 9, 20, 0, TimeSpan.Zero)
                }] : []
            };

            return Task.FromResult(new WorkspaceResponse(workspace, "revision"));
        }
        public Task<WorkspaceSaveResult> SaveAsync(string ownerId, WorkspaceSaveRequest request, CancellationToken cancellationToken = default)
        {
            Saves++;

            if (ConflictOnFirstSave)
            {
                _overlap = true;

                return Task.FromResult(new WorkspaceSaveResult(null, WorkspaceSaveErrorCode.RevisionConflict, "conflict"));
            }

            return Task.FromResult(new WorkspaceSaveResult(new WorkspaceResponse(request.Workspace, "next"), null, null));
        }
        public Task<WorkspaceDocument?> SaveAsync(string ownerId, WorkspaceSnapshot workspace, string? expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
