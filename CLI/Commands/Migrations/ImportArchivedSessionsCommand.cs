using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Services.Repositories;

namespace CLI.Commands.Migrations;

internal static class ImportArchivedSessionsCommand
{
    public static Command Create()
    {
        var command = new Command("import-archived-sessions", "Preview or import missing archived sessions. Dates are UTC.");
        var user = new Option<string>("--user-id")
        {
            Required = true,
            Description = "Exact account user ID."
        };
        var from = new Option<string>("--from")
        {
            Required = true,
            Description = "First UTC date, yyyy-MM-dd."
        };
        var to = new Option<string>("--to")
        {
            Required = true,
            Description = "Last UTC date, yyyy-MM-dd, inclusive."
        };
        var endpoint = new Option<string>("--endpoint")
        {
            Required = true,
            Description = "Expected Cosmos endpoint."
        };
        var database = new Option<string>("--database")
        {
            Required = true,
            Description = "Expected Cosmos database name."
        };
        var apply = new Option<bool>("--apply")
        {
            Description = "Apply a previously reviewed preview."
        };
        var fingerprint = new Option<string?>("--preview-token")
        {
            Description = "Token printed by the reviewed preview."
        };
        var backup = new Option<string?>("--backup")
        {
            Description = "New private backup file, required when applying."
        };
        var stopped = new Option<bool>("--writers-stopped")
        {
            Description = "Confirm all workspace writers are stopped until import finishes."
        };
        var overlaps = new Option<bool>("--accept-overlaps")
        {
            Description = "Explicitly accept session time overlaps reported in the preview."
        };

        command.Options.Add(user);
        command.Options.Add(from);
        command.Options.Add(to);
        command.Options.Add(endpoint);
        command.Options.Add(database);
        command.Options.Add(apply);
        command.Options.Add(fingerprint);
        command.Options.Add(backup);
        command.Options.Add(stopped);
        command.Options.Add(overlaps);

        command.SetAction(async (result, token) => await ExecuteAsync(result.GetValue(user), result.GetValue(from), result.GetValue(to), result.GetValue(endpoint), result.GetValue(database), result.GetValue(apply), result.GetValue(fingerprint), result.GetValue(backup), result.GetValue(stopped), result.GetValue(overlaps), token));

        return command;
    }

    private static async Task<int> ExecuteAsync(string? userId, string? fromValue, string? toValue, string? endpoint, string? database, bool apply, string? fingerprint, string? backupPath, bool writersStopped, bool acceptOverlaps, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(database) ||
            !DateOnly.TryParseExact(fromValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
            !DateOnly.TryParseExact(toValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to) ||
            to < from || to.DayNumber - from.DayNumber > 366 ||
            (apply && (string.IsNullOrWhiteSpace(fingerprint) || string.IsNullOrWhiteSpace(backupPath) || !writersStopped)))
        {
            Console.Error.WriteLine("Supply the exact account, endpoint, database and valid UTC dates (maximum 367 days). Applying also requires --preview-token, --backup and --writers-stopped.");

            return 2;
        }

        var backupCreated = false;

        try
        {
            using var host = Program.CreateHost();
            await host.StartAsync(token);

            using var cancellation = Program.LinkCancellation(host, token);
            var ct = cancellation.Token;

            var configuration = host.Services.GetRequiredService<IConfiguration>();
            var settings = Services.Services.ResolveDatabaseSettings(configuration);

            if (string.IsNullOrWhiteSpace(configuration["Database:DatabaseName"]) ||
                !string.Equals(settings.DatabaseName, database, StringComparison.Ordinal) ||
                !Uri.TryCreate(endpoint, UriKind.Absolute, out var expectedEndpoint) ||
                !Uri.Equals(new Uri(settings.AccountEndpoint), expectedEndpoint))
            {
                throw new InvalidOperationException("The configured Cosmos endpoint or database does not match the supplied scope.");
            }

            await using var scope = host.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IWorkspaceRepository>();

            var document = await repository.GetAsync(userId, ct) ?? throw new InvalidOperationException("Workspace not found.");

            if (document.PendingProjectArchive is not null || string.IsNullOrWhiteSpace(document.ETag) || document.Workspace is null)
            {
                throw new InvalidOperationException("The workspace has a pending operation or no usable revision.");
            }

            var archived = await scope.ServiceProvider.GetRequiredService<ArchivedSessionImport>().ReadAsync(userId, from, to, ct);
            var candidates = ArchivedSessionImport.Missing(archived, document.Workspace.Sessions);
            var allSessions = document.Workspace.Sessions.Concat(candidates).OrderBy(item => item.StartedAt).ToList();
            var overlapsFound = new HashSet<string>(StringComparer.Ordinal);

            foreach (var candidate in candidates)
            {
                if (allSessions.Any(other => other.Id != candidate.Id && candidate.StartedAt < other.EndedAt && other.StartedAt < candidate.EndedAt))
                {
                    overlapsFound.Add(candidate.Id);
                }
            }
            var projectIds = document.Workspace.Projects.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            var taskIds = document.Workspace.Tasks.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            var previewToken = ArchivedSessionImport.Fingerprint(settings.AccountEndpoint, settings.DatabaseName, userId, from, to, document.ETag, candidates);

            Console.WriteLine($"Cosmos endpoint: {settings.AccountEndpoint}; database: {settings.DatabaseName}; account: {userId}");
            Console.WriteLine($"UTC dates: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}; archived: {archived.Count}; already present: {archived.Count - candidates.Count}; to import: {candidates.Count}; overlapping: {overlapsFound.Count}");

            foreach (var item in candidates)
            {
                var missingProject = !projectIds.Contains(item.ProjectId);
                var missingTask = !string.IsNullOrEmpty(item.TaskId) && !taskIds.Contains(item.TaskId);
                Console.WriteLine($"{item.Id}\t{item.StartedAt:O}\t{item.EndedAt:O}\t{item.ProjectName}\t{item.TaskName}\toverlap={overlapsFound.Contains(item.Id)}\tmissingProject={missingProject}\tmissingTask={missingTask}");
            }
            Console.WriteLine($"Preview token: {previewToken}");

            if (!apply)
            {
                Console.WriteLine("Preview only. Review the records, stop all writers, then pass --apply, --preview-token, --backup and --writers-stopped.");

                return 0;
            }

            if (!string.Equals(previewToken, fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The workspace or archive changed since the preview; review a new preview.");
            }

            if (overlapsFound.Count > 0 && !acceptOverlaps)
            {
                throw new InvalidOperationException("Overlapping sessions require explicit --accept-overlaps after reviewing the preview.");
            }

            if (candidates.Count == 0)
            {
                Console.WriteLine("Nothing to import.");

                return 0;
            }
            var captured = await scope.ServiceProvider.GetRequiredService<WorkspaceRecoveryBackupRepository>().CaptureAsync(userId, ct);

            if (!string.Equals(captured.Workspace.ETag, document.ETag, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The workspace changed while capturing the backup; review a new preview.");
            }
            var fileOptions = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous
            };

            if (!OperatingSystem.IsWindows())
            {
                fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            await using (var file = new FileStream(backupPath!, fileOptions))
            {
                backupCreated = true;
                await JsonSerializer.SerializeAsync(file, new
                {
                    Endpoint = settings.AccountEndpoint,
                    Database = settings.DatabaseName,
                    UserId = userId,
                    CapturedAt = DateTimeOffset.UtcNow,
                    Backup = captured
                }, cancellationToken: ct);
                await file.FlushAsync(ct);
            }
            document.Workspace.Sessions.AddRange(candidates);
            var saved = await repository.SaveAsync(userId, document.Workspace, document.ETag, ct);

            if (saved is null)
            {
                throw new InvalidOperationException("The workspace revision changed; no workspace write was accepted.");
            }
            Console.WriteLine($"Imported {candidates.Count} sessions. Backup: {backupPath}");

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception is InvalidOperationException or InvalidDataException
                ? $"Import failed: {exception.Message}"
                : $"Import failed ({exception.GetType().Name}); check configuration and service availability.");

            if (backupCreated)
            {
                Console.Error.WriteLine("A backup file was created. A workspace or projection write may have partially completed; retain it and inspect before retrying.");
            }

            return 1;
        }
    }
}
