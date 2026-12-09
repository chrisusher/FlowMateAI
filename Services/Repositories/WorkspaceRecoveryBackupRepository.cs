using Microsoft.EntityFrameworkCore;
using Services.Database;

namespace Services.Repositories;

/// <summary>Captures the records that workspace synchronisation can replace.</summary>
public sealed class WorkspaceRecoveryBackupRepository(DatabaseContext database)
{
    public async Task<WorkspaceRecoveryBackup> CaptureAsync(string userId, CancellationToken cancellationToken)
    {
        var workspace = await database.Workspaces.AsNoTracking().SingleAsync(item => item.UserId == userId && item.Id == "workspace", cancellationToken);
        var records = await database.WorkspaceRecords.AsNoTracking().Where(item => item.UserId == userId).ToListAsync(cancellationToken);
        var projects = await database.Projects.AsNoTracking().Where(item => item.UserId == userId).ToListAsync(cancellationToken);
        var tasks = await database.Tasks.AsNoTracking().Where(item => item.UserId == userId).ToListAsync(cancellationToken);
        var sessions = await database.Sessions.AsNoTracking().Where(item => item.UserId == userId).ToListAsync(cancellationToken);
        var conversations = await database.Conversations.AsNoTracking().Where(item => item.UserId == userId).ToListAsync(cancellationToken);

        return new(workspace, records, projects, tasks, sessions, conversations);
    }
}

public sealed record WorkspaceRecoveryBackup(
    WorkspaceDocument Workspace,
    List<WorkspaceRecordDocument> Records,
    List<WorkspaceProjectDocument> Projects,
    List<WorkspaceTaskDocument> Tasks,
    List<WorkspaceSessionDocument> Sessions,
    List<WorkspaceConversationDocument> Conversations);
