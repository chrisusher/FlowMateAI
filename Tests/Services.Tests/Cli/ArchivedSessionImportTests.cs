using CLI.Commands;
using CLI.Commands.Migrations;
using NUnit.Framework;
using Shared.Models;

namespace Services.Tests.Cli;

[TestFixture]
public sealed class ArchivedSessionImportTests
{
    [Test]
    public void Missing_ExistingAndNewIds_ReturnsOnlyNewSessions()
    {
        var archived = new List<FocusSessionRecord>
        {
            new()
            {
                Id = "existing"
            },
            new()
            {
                Id = "missing"
            }
        };
        var existing = new List<FocusSessionRecord>
        {
            new()
            {
                Id = "existing"
            },
            new()
            {
                Id = "newer"
            }
        };

        var result = ArchivedSessionImport.Missing(archived, existing);

        Assert.That(result.Select(item => item.Id), Is.EqualTo(new[] { "missing" }));
        Assert.That(existing.Select(item => item.Id), Is.EqualTo(new[] { "existing", "newer" }));
    }

    [Test]
    public void Fingerprint_RevisionOrCandidateChanges_ChangesToken()
    {
        var date = new DateOnly(2026, 12, 1);
        var candidates = new List<FocusSessionRecord>
        {
            new()
            {
                Id = "session",
                FocusMinutes = 25
            }
        };
        var token = ArchivedSessionImport.Fingerprint("endpoint", "database", "user", date, date, "revision", candidates);
        var differentRevision = ArchivedSessionImport.Fingerprint("endpoint", "database", "user", date, date, "other", candidates);
        candidates[0].FocusMinutes = 20;
        var differentContent = ArchivedSessionImport.Fingerprint("endpoint", "database", "user", date, date, "revision", candidates);

        Assert.That(differentRevision, Is.Not.EqualTo(token));
        Assert.That(differentContent, Is.Not.EqualTo(token));
    }

    [Test]
    public void Create_AllCommandsAndArguments_UseHyphenatedLowercaseNames()
    {
        var root = CliCommandLine.Create();
        var errors = new List<string>();

        void Check(System.CommandLine.Command command)
        {
            foreach (var option in command.Options)
            {
                if (option.Name.Contains('_') || option.Name.Any(char.IsUpper))
                {
                    errors.Add(option.Name);
                }
            }
            
            foreach (var argument in command.Arguments)
            {
                if (argument.Name.Contains('_') || argument.Name.Any(char.IsUpper))
                {
                    errors.Add(argument.Name);
                }
            }

            foreach (var subcommand in command.Subcommands)
            {
                if (subcommand.Name.Contains('_') || subcommand.Name.Any(char.IsUpper))
                {
                    errors.Add(subcommand.Name);
                }
                Check(subcommand);
            }
        }
        Check(root);

        Assert.That(errors, Is.Empty);
        Assert.That(root.Subcommands.Single(item => item.Name == "migrations").Subcommands.Any(item => item.Name == "import-archived-sessions"), Is.True);
    }
}
