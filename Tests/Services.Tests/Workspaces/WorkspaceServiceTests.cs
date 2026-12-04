using ChrisUsher.Core.Shared;
using Services.Database;
using Services.Repositories;
using Services.Tests.Doubles;
using Services.Workspaces;

namespace Services.Tests.Workspaces;

public sealed class WorkspaceServiceTests
{
    [Test]
    public async Task SaveAsync_ChangedAuthoritativeProjects_RejectsWorkspaceWrite()
    {
        var repository = new InMemoryWorkspaceRepository();
        var current = new WorkspaceSnapshot
        {
            Projects = [new ProjectRecord
            {
                Id = "project",
                Name = "Current"
            }]
        };
        repository.Seed("user", current, "revision-1", projectsAuthoritative: true);
        var stale = new WorkspaceSnapshot
        {
            Projects = [new ProjectRecord
            {
                Id = "project",
                Name = "Stale"
            }]
        };

        var result = await CreateService(repository).SaveAsync("user", new(stale, "revision-1"));

        Assert.That(result.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.RevisionConflict));
        Assert.That(repository.SaveCount, Is.Zero);
        Assert.That(repository.Read("user").Projects.Single().Name, Is.EqualTo("Current"));
    }

    [Test]
    public async Task SaveAsync_ArchivedTimerProject_RejectsWorkspaceWrite()
    {
        var repository = new InMemoryWorkspaceRepository();
        var workspace = new WorkspaceSnapshot
        {
            Projects = [new ProjectRecord
            {
                Id = "project",
                Name = "Archived",
                IsArchived = true
            }]
        };
        repository.Seed("user", workspace, "revision-1", projectsAuthoritative: true);
        workspace.Timer.ProjectId = "project";
        workspace.Timer.Phase = TimerPhase.Focus;

        var result = await CreateService(repository).SaveAsync("user", new(workspace, "revision-1"));

        Assert.That(result.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.TimerConflict));
        Assert.That(repository.SaveCount, Is.Zero);
    }

    [Test]
    public async Task ConcurrentClientsCannotOverwriteAnAcceptedWorkspaceRevision()
    {
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", new WorkspaceSnapshot { DisplayName = "Initial" }, "revision-1");
        var service = CreateService(repository);

        var first = await service.SaveAsync("user", new(new WorkspaceSnapshot { DisplayName = "First device" }, "revision-1"));
        var stale = await service.SaveAsync("user", new(new WorkspaceSnapshot { DisplayName = "Second device" }, "revision-1"));

        Assert.That(first.Succeeded, Is.True);
        Assert.That(first.Response!.Revision, Is.EqualTo("revision-2"));
        Assert.That(stale.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.RevisionConflict));
        Assert.That(repository.Read("user").DisplayName, Is.EqualTo("First device"));
    }

    [Test]
    public async Task ExistingWorkspaceRejectsAClientThatOmitsItsRevision()
    {
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", new WorkspaceSnapshot { DisplayName = "Initial" }, "revision-1");
        var service = CreateService(repository);

        var result = await service.SaveAsync("user", new(new WorkspaceSnapshot { DisplayName = "Unversioned write" }, null));

        Assert.That(result.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.RevisionConflict));
        Assert.That(repository.Read("user").DisplayName, Is.EqualTo("Initial"));
        Assert.That(repository.SaveCount, Is.Zero);
    }

    [Test]
    public async Task SubmittedPlanCannotGrantPaidEntitlements()
    {
        var repository = new InMemoryWorkspaceRepository();
        var requested = new WorkspaceSnapshot
        {
            Plan = BillingPlan.Pro
        };

        var result = await CreateService(repository).SaveAsync("user", new(requested, null));

        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Response!.Workspace.Plan, Is.EqualTo(BillingPlan.Free));
    }

    [Test]
    public async Task TimerOwnedByAnotherClientIsPreservedWhenConflictingSaveIsRejected()
    {
        var current = new WorkspaceSnapshot
        {
            ClientId = "device-a",
            Timer = new()
            {
                Phase = TimerPhase.Focus,
                OwnerClientId = "device-a",
                StartedAt = DateTimeOffset.UtcNow,
                EndsAt = DateTimeOffset.UtcNow.AddMinutes(20),
                DurationSeconds = 1200
            }
        };
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", current, "revision-1");
        var service = CreateService(repository);
        var otherDevice = new WorkspaceSnapshot { ClientId = "device-b" };

        var result = await service.SaveAsync("user", new(otherDevice, "revision-1"));

        Assert.That(result.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.TimerConflict));
        Assert.That(repository.Read("user").Timer.OwnerClientId, Is.EqualTo("device-a"));
        Assert.That(repository.SaveCount, Is.Zero);
    }

    [Test]
    public async Task ExplicitReclaimTransfersAnUnchangedActiveTimerToTheRequestingClient()
    {
        var timer = new TimerSnapshot
        {
            Phase = TimerPhase.Paused,
            OwnerClientId = "closed-device",
            RemainingSeconds = 900,
            DurationSeconds = 1500,
            FocusSessionId = "focus-session"
        };
        var current = new WorkspaceSnapshot { ClientId = "closed-device", Timer = timer };
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", current, "revision-1");
        var service = CreateService(repository);
        var reclaimed = new WorkspaceSnapshot
        {
            ClientId = "reopened-device",
            Timer = new TimerSnapshot
            {
                Phase = timer.Phase,
                OwnerClientId = "reopened-device",
                RemainingSeconds = timer.RemainingSeconds,
                DurationSeconds = timer.DurationSeconds,
                FocusSessionId = timer.FocusSessionId
            }
        };

        var result = await service.SaveAsync("user", new(reclaimed, "revision-1", ReclaimTimer: true));

        Assert.That(result.Succeeded, Is.True);
        Assert.That(repository.Read("user").Timer.OwnerClientId, Is.EqualTo("reopened-device"));
    }

    [Test]
    public async Task ArchivingAProjectAllowsAReplacementWithoutRemovingItsHistory()
    {
        var current = new WorkspaceSnapshot
        {
            Projects =
            [
                new() { Id = "one", Name = "One" },
                new() { Id = "two", Name = "Two" },
                new() { Id = "three", Name = "Three" }
            ],
            Tasks = [new() { Id = "task-one", ProjectId = "one", Title = "Keep this task" }],
            Sessions = [new() { Id = "session-one", ProjectId = "one", FocusMinutes = 12 }]
        };
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", current, "revision-1");
        var service = CreateService(repository);
        current.Projects[0].IsArchived = true;
        current.Projects.Add(new()
        {
            Id = "four",
            Name = "Four"
        });

        var result = await service.SaveAsync("user", new(current, "revision-1"));

        Assert.That(result.Succeeded, Is.True);
        var saved = repository.Read("user");
        Assert.That(saved.Projects.Count(project => !project.IsArchived), Is.EqualTo(3));
        Assert.That(saved.Projects.Single(project => project.Id == "one").IsArchived, Is.True);
        Assert.That(saved.Tasks.Single().ProjectId, Is.EqualTo("one"));
        Assert.That(saved.Sessions.Single().ProjectId, Is.EqualTo("one"));
    }

    [Test]
    public async Task ServerRejectsAddingAnActiveProjectBeyondTheLimit()
    {
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", new WorkspaceSnapshot
        {
            Projects =
            [
                new() { Id = "one", Name = "One" },
                new() { Id = "two", Name = "Two" },
                new() { Id = "three", Name = "Three" }
            ]
        }, "revision-1");
        var request = repository.Read("user");
        request.Projects.Add(new()
        {
            Id = "four",
            Name = "Four"
        });

        var result = await CreateService(repository).SaveAsync("user", new(request, "revision-1"));

        Assert.That(result.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.ProjectLimit));
        Assert.That(repository.SaveCount, Is.Zero);
    }

    [Test]
    public async Task DowngradedOverLimitWorkspaceCannotReplaceAnArchivedProjectWithANewActiveProject()
    {
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", new WorkspaceSnapshot
        {
            Projects =
            [
                new() { Id = "one", Name = "One" },
                new() { Id = "two", Name = "Two" },
                new() { Id = "three", Name = "Three" },
                new() { Id = "four", Name = "Four" }
            ]
        }, "revision-1");
        var request = repository.Read("user");
        request.Projects.Single(project => project.Id == "four").IsArchived = true;
        request.Projects.Add(new()
        {
            Id = "new",
            Name = "New project"
        });

        var result = await CreateService(repository).SaveAsync("user", new(request, "revision-1"));

        Assert.That(result.ErrorCode, Is.EqualTo(WorkspaceSaveErrorCode.ProjectLimit));
        Assert.That(repository.SaveCount, Is.Zero);
    }

    [Test]
    public async Task SaveAsync_DeletedTaskAndOlderClient_PreservesLabelsAndIntervals()
    {
        var start = new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);
        var current = new WorkspaceSnapshot
        {
            Projects = [new ProjectRecord
            {
                Id = "p",
                Name = "Project",
                Color = "#123456"
            }],
            Tasks = [new TaskRecord
            {
                Id = "t",
                ProjectId = "p",
                Title = "Task"
            }],
            Sessions = [new FocusSessionRecord
            {
                Id = "s",
                ProjectId = "p",
                TaskId = "t",
                StartedAt = start,
                EndedAt = start.AddMinutes(5),
                FocusSeconds = 300,
                Intervals = [new FocusIntervalRecord
                {
                    StartedAt = start,
                    EndedAt = start.AddMinutes(5)
                }]
            }]
        };
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", current, "revision-1");
        var requested = repository.Read("user");
        requested.Tasks.Clear();
        requested.Projects.Clear();
        requested.Sessions[0].Intervals.Clear();

        var result = await CreateService(repository).SaveAsync("user", new(requested, "revision-1"));

        Assert.That(result.Succeeded, Is.True);
        var session = repository.Read("user").Sessions.Single();
        Assert.That(session.TaskName, Is.EqualTo("Task"));
        Assert.That(session.ProjectName, Is.EqualTo("Project"));
        Assert.That(session.ProjectColour, Is.EqualTo("#123456"));
        Assert.That(session.Intervals.Single().StartedAt, Is.EqualTo(start));
    }

    [Test]
    public async Task SaveAsync_CompletionTransitions_PersistsAndPreservesCompletionTime()
    {
        var repository = new InMemoryWorkspaceRepository();
        repository.Seed("user", new WorkspaceSnapshot
        {
            Tasks = [new TaskRecord
            {
                Id = "task"
            }, new TaskRecord
            {
                Id = "legacy",
                IsComplete = true
            }]
        }, "revision-1");
        var service = CreateService(repository);
        var request = repository.Read("user");
        request.Tasks[0].IsComplete = true;
        await service.SaveAsync("user", new(request, "revision-1"));
        var saved = repository.Read("user");
        var completedAt = saved.Tasks[0].CompletedAt;
        Assert.That(completedAt, Is.Not.Null);
        Assert.That(saved.Tasks[1].CompletedAt, Is.Null);

        saved.Tasks[0].Title = "Edited";
        saved.Tasks[0].CompletedAt = null;
        await service.SaveAsync("user", new(saved, "revision-2"));
        saved = repository.Read("user");
        Assert.That(saved.Tasks[0].CompletedAt, Is.EqualTo(completedAt));

        saved.Tasks[0].IsComplete = false;
        await service.SaveAsync("user", new(saved, "revision-3"));
        saved = repository.Read("user");
        Assert.That(saved.Tasks[0].CompletedAt, Is.Null);
        saved.Tasks[0].IsComplete = true;
        await service.SaveAsync("user", new(saved, "revision-4"));
        Assert.That(repository.Read("user").Tasks[0].CompletedAt, Is.GreaterThanOrEqualTo(completedAt!.Value));
    }

    private static WorkspaceService CreateService(IWorkspaceRepository repository) =>
        new(repository, new EmptyActivityArchiveRepository(), new StubBillingRepository());

    private sealed class InMemoryWorkspaceRepository : IWorkspaceRepository
    {
        private readonly Dictionary<string, WorkspaceDocument> _documents = new(StringComparer.Ordinal);
        public int SaveCount
        {
            get; private set;
        }

        private static WorkspaceSnapshot Clone(WorkspaceSnapshot snapshot) =>
            JsonSerializer.Deserialize<WorkspaceSnapshot>(JsonSerializer.Serialize(snapshot, SharedCommon.JsonOptions), SharedCommon.JsonOptions)!;

        public void Seed(string ownerId, WorkspaceSnapshot snapshot, string revision, bool projectsAuthoritative = false) =>
            _documents[ownerId] = new WorkspaceDocument
            {
                UserId = ownerId,
                Workspace = Clone(snapshot),
                ProjectsAuthoritative = projectsAuthoritative,
                ETag = revision
            };

        public WorkspaceSnapshot Read(string ownerId) =>
            Clone(_documents[ownerId].Workspace!);

        public Task<WorkspaceDocument?> GetAsync(string ownerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_documents.TryGetValue(ownerId, out var document) ? document : null);

        public Task<WorkspaceDocument?> SaveAsync(string ownerId, WorkspaceSnapshot workspace, string? expectedRevision, CancellationToken cancellationToken = default)
        {
            if (_documents.TryGetValue(ownerId, out var existing) && !string.Equals(existing.ETag, expectedRevision, StringComparison.Ordinal))
            {
                return Task.FromResult<WorkspaceDocument?>(null);
            }

            SaveCount++;
            var saved = new WorkspaceDocument
            {
                UserId = ownerId,
                Workspace = Clone(workspace),
                ETag = $"revision-{SaveCount + 1}"
            };
            _documents[ownerId] = saved;

            return Task.FromResult<WorkspaceDocument?>(saved);
        }
    }

    private sealed class EmptyActivityArchiveRepository : IActivityArchiveRepository
    {
        public Task ArchiveAsync(string ownerId, IReadOnlyCollection<FocusSessionRecord> sessions, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
