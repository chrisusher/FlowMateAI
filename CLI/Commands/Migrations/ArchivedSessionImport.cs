using System.Security.Cryptography;
using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using ChrisUsher.Core.Shared;
using Microsoft.Extensions.Azure;
using Shared.Models;

namespace CLI.Commands.Migrations;

internal sealed class ArchivedSessionImport(IAzureClientFactory<BlobServiceClient> clients)
{
    public async Task<List<FocusSessionRecord>> ReadAsync(string userId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var container = clients.CreateClient("FlowMate").GetBlobContainerClient("flowmate-activity");
        var sessions = new List<FocusSessionRecord>();
        var month = new DateOnly(from.Year, from.Month, 1);
        var endMonth = new DateOnly(to.Year, to.Month, 1);

        while (month <= endMonth)
        {
            var prefix = $"{Uri.EscapeDataString(userId)}/{month:yyyy/MM}/";

            await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken))
            {
                var content = await container.GetBlobClient(blob.Name).DownloadContentAsync(cancellationToken);
                using var json = JsonDocument.Parse(content.Value.Content.ToString());

                if (!json.RootElement.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String ||
                    !json.RootElement.TryGetProperty("StartedAt", out _) || !json.RootElement.TryGetProperty("EndedAt", out _))
                {
                    throw new InvalidDataException($"Archive blob '{blob.Name}' is missing required session fields.");
                }

                var session = json.RootElement.Deserialize<FocusSessionRecord>(SharedCommon.JsonOptions) ?? throw new InvalidDataException("An archived session is empty.");

                if (string.IsNullOrWhiteSpace(session.Id) || Path.GetFileName(blob.Name) != $"{session.Id}.json" || session.EndedAt < session.StartedAt || session.StartedAt == default || session.Intervals is null)
                {
                    throw new InvalidDataException($"Archive blob '{blob.Name}' contains an invalid session.");
                }

                var date = DateOnly.FromDateTime(session.StartedAt.UtcDateTime);

                if (date >= from && date <= to)
                {
                    sessions.Add(session);
                }
            }

            if (month == endMonth)
            {
                break;
            }
            month = month.AddMonths(1);
        }

        if (sessions.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != sessions.Count)
        {
            throw new InvalidDataException("The archive contains duplicate session IDs in the selected period.");
        }

        return sessions.OrderBy(item => item.StartedAt).ThenBy(item => item.Id, StringComparer.Ordinal).ToList();
    }

    public static List<FocusSessionRecord> Missing(IReadOnlyList<FocusSessionRecord> archived, IReadOnlyList<FocusSessionRecord> existing)
    {
        var existingIds = existing
            .Select(item => item.Id)
            .ToHashSet(StringComparer.Ordinal);

        return archived
            .Where(item => !existingIds.Contains(item.Id))
            .ToList();
    }

    public static string Fingerprint(string endpoint, string database, string userId, DateOnly from, DateOnly to, string revision, IReadOnlyList<FocusSessionRecord> candidates)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            endpoint,
            database,
            userId,
            from,
            to,
            revision,
            candidates
        }, SharedCommon.JsonOptions);

        return Convert.ToHexString(SHA256.HashData(payload));
    }
}
