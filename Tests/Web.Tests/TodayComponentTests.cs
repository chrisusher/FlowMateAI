using Web.Components.Features.Today;
using Shared.Enums;

namespace Web.Tests;

public sealed class TodayComponentTests : WorkspaceComponentTest
{
    [Test]
    public void FocusTimerCardStartsPausesResumesAndFinishesFocus()
    {
        var cut = Render<FocusTimerCard>();
        cut.Find(".timer-primary").Click();
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Focus));
        Assert.That(Store.Data.Timer.TaskId, Is.EqualTo(PlannedTask.Id));
        Assert.That(cut.Find(".timer-digits").TextContent, Does.Contain("25:00"));
        cut.Find(".timer-primary").Click();
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Paused));
        Assert.That(cut.Find(".timer-primary").TextContent, Does.Contain("Resume focus"));
        cut.Find(".timer-primary").Click();
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Focus));
        cut.Find(".timer-secondary").Click();
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Idle));
        Assert.That(cut.Find(".timer-primary").TextContent, Does.Contain("Start focus"));
    }

    [TestCase(TimerPhase.Focus, "Timer active on another device")]
    [TestCase(TimerPhase.Paused, "Timer paused on another device")]
    [TestCase(TimerPhase.ShortBreak, "Timer active on another device")]
    public void FocusTimerCardHidesControlsForAnotherDevice(TimerPhase phase, string message)
    {
        Store.Data.Timer.Phase = phase;
        Store.Data.Timer.OwnerClientId = "other-device";
        var cut = Render<FocusTimerCard>();
        Assert.That(cut.Find(".timer-other-device").TextContent, Does.Contain(message));
        Assert.That(cut.FindAll(".timer-primary,.timer-secondary:not(.timer-reclaim)"), Is.Empty);
        Assert.That(cut.FindAll(".timer-reclaim"), Has.Exactly(1).Items);
    }

    [Test]
    public void FocusTimerCardCanStartAfterRecoveryFromAnotherDevice()
    {
        Store.Data.Timer.OwnerClientId = "other-device";
        var cut = Render<FocusTimerCard>();
        cut.Find(".timer-primary").Click();
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Focus));
        Assert.That(Store.Data.Timer.OwnerClientId, Is.EqualTo(Store.ClientId));
    }

    [TestCase(TimerPhase.Focus)]
    [TestCase(TimerPhase.Paused)]
    [TestCase(TimerPhase.ShortBreak)]
    public void FocusTimerCardAllowsReclaimingATimerFromAClosedTab(TimerPhase phase)
    {
        Store.Data.Timer.Phase = phase;
        Store.Data.Timer.OwnerClientId = "closed-tab";
        Store.Data.Timer.DurationSeconds = phase == TimerPhase.ShortBreak ? 300 : 1500;
        Store.Data.Timer.RemainingSeconds = 900;

        var cut = Render<FocusTimerCard>();

        cut.Find(".timer-reclaim").Click();

        Assert.That(Store.Data.Timer.OwnerClientId, Is.EqualTo(Store.ClientId));
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(phase));
        Assert.That(Timer.CanControlTimer, Is.True);
        Assert.That(cut.FindAll(".timer-reclaim"), Is.Empty);
    }

    [TestCase(TimerPhase.ShortBreak)]
    [TestCase(TimerPhase.LongBreak)]
    public void FocusTimerCardSkipsBreakAndTogglesSounds(TimerPhase phase)
    {
        Store.Data.Timer.Phase = phase;
        var cut = Render<FocusTimerCard>();
        Assert.That(cut.Markup, Does.Contain("Break in progress"));
        cut.Find(".timer-secondary").Click();
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Focus));
        cut.Find(".sound-button").Click();
        Assert.That(Store.Data.Muted, Is.True);
        Assert.That(cut.Find(".sound-button").GetAttribute("aria-label"), Is.EqualTo("Turn sounds on"));
    }

    [Test]
    public void TodayPlanCardSelectsAndUnplansTasks()
    {
        var cut = Render<TodayPlanCard>();
        Assert.That(cut.FindAll(".task-row"), Has.Exactly(1).Items);
        cut.Find(".task-title").Click();
        Assert.That(Store.Data.Timer.TaskId, Is.EqualTo(PlannedTask.Id));
        cut.Find(".row-menu").Click();
        Assert.That(PlannedTask.PlannedToday, Is.False);
        Assert.That(cut.Find(".empty-state").TextContent, Does.Contain("No open tasks"));
        cut.Find(".add-inline").Click();
        Assert.That(Tasks.DialogOpen, Is.True);
        Assert.That(Tasks.Draft.PlannedToday, Is.True);
    }

    [Test]
    public void TodayPlanCardHidesCompletedTasksImmediately()
    {
        var cut = Render<TodayPlanCard>();
        cut.Find(".check-circle").Click();

        Assert.That(PlannedTask.IsComplete, Is.True);
        Assert.That(cut.FindAll(".task-row"), Is.Empty);
        Assert.That(cut.Find(".empty-state").TextContent, Does.Contain("No open tasks"));
        Assert.That(cut.Find(".panel-heading p").TextContent, Does.Contain("0 tasks"));
    }

    [Test]
    public void TodayPlanCard_OverdueAndPlannedTasks_ShowsDistinctCountsAndSections()
    {
        PlannedTask.DueDate = Stats.TodayDate.AddDays(-1);
        Store.Data.Tasks.Add(new TaskRecord
        {
            Title = "Unplanned overdue",
            ProjectId = PlannedTask.ProjectId,
            DueDate = Stats.TodayDate.AddDays(-1)
        });
        Store.Data.Tasks.Add(new TaskRecord
        {
            Title = "Future planned",
            ProjectId = PlannedTask.ProjectId,
            PlannedToday = true,
            DueDate = Stats.TodayDate.AddDays(1)
        });

        var cut = Render<TodayPlanCard>();

        Assert.That(cut.Find("h3").TextContent, Is.EqualTo("Today's plan (2)"));
        Assert.That(cut.Find(".panel-heading p").TextContent, Does.Contain("3 tasks"));
        Assert.That(cut.FindAll(".task-row"), Has.Count.EqualTo(3));
        Assert.That(cut.FindAll(".plan-section-heading").Select(Content), Is.EqualTo(new[] { "Today", "Overdue" }));
        Assert.That(cut.FindAll(".task-row")[0].TextContent, Does.Contain(PlannedTask.Title));
        cut.FindAll(".row-menu").Last().Click();
        Assert.That(Store.Data.Tasks.Single(t => t.Title == "Unplanned overdue").PlannedToday, Is.True);
        Assert.That(cut.FindAll(".plan-section-heading").Select(Content), Is.EqualTo(new[] { "Today" }));
        Assert.That(cut.FindAll(".task-row"), Has.Count.EqualTo(3));
    }

    [Test]
    public void TodayPlanCard_OnlyPlannedOverdueTask_ShowsTodaySection()
    {
        PlannedTask.DueDate = Stats.TodayDate.AddDays(-1);

        var cut = Render<TodayPlanCard>();

        Assert.That(cut.FindAll(".plan-section-heading").Select(Content), Is.EqualTo(new[] { "Today" }));
        Assert.That(cut.Find(".task-row").TextContent, Does.Contain(PlannedTask.Title));
        Assert.That(cut.Find(".panel-heading p").TextContent, Does.Contain("1 tasks"));
    }

    [Test]
    public void TodayPlanCardNavigatesToAllTasks()
    {
        var cut = Render<TodayPlanCard>();
        cut.Find(".text-button").Click();
        Assert.That(Navigation.Uri, Does.EndWith("/tasks"));
    }

    [TestCase(0, "0m")]
    [TestCase(59, "59m")]
    [TestCase(60, "1h")]
    [TestCase(75, "1h 15m")]
    [TestCase(120, "2h")]
    public void FocusStatsCard_TodayMinutes_FormatsDuration(int minutes, string expected)
    {
        if (minutes > 0)
        {
            AddSession(minutes);
        }

        var cut = Render<FocusStatsCard>();
        Assert.That(Content(cut.Find(".focus-total strong")), Is.EqualTo(expected));
    }

    [Test]
    public async Task FocusStatsCardUpdatesWhenWorkspaceChanges()
    {
        var cut = Render<FocusStatsCard>();
        Assert.That(Content(cut.Find(".focus-total strong")), Does.Contain("0m"));
        AddSession(30);
        PlannedTask.IsComplete = true;
        PlannedTask.CompletedAt = DateTimeOffset.UtcNow;
        await cut.InvokeAsync(Store.SaveAsync);
        cut.WaitForState(() => cut.FindAll(".focus-total strong").Any(element => Content(element).Contains("30m")));
        Assert.That(Content(cut.Find(".focus-total strong")), Does.Contain("30m"));
        Assert.That(cut.FindAll(".mini-stat-row strong").Select(Content), Is.EqualTo(new[] { "1.0", "1", "1 days 🔥" }));
    }

    [Test]
    public void CompletedTodayTasks_LocalMidnightAndMissingTimestamp_CountsOnlyCurrentDay()
    {
        Store.Data.TimeZone = "Pacific/Auckland";
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Store.Data.TimeZone);
        var localToday = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        var midnight = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localToday, zone), TimeSpan.Zero);
        Store.Data.Tasks.Clear();
        Store.Data.Tasks.AddRange([
            new TaskRecord
            {
                IsComplete = true,
                CompletedAt = midnight.AddTicks(-1)
            },
            new TaskRecord
            {
                IsComplete = true,
                CompletedAt = midnight
            },
            new TaskRecord
            {
                IsComplete = true
            },
            new TaskRecord
            {
                IsComplete = false,
                CompletedAt = midnight
            }
        ]);

        Assert.That(Stats.CompletedTodayTasks.Count(), Is.EqualTo(1));
    }

    [Test]
    public async Task ToggleComplete_ReopenedAndCompletedAgain_RecordsNewTime()
    {
        PlannedTask.IsComplete = true;
        PlannedTask.CompletedAt = DateTimeOffset.UtcNow.AddDays(-1);
        await Tasks.ToggleComplete(PlannedTask);
        Assert.That(PlannedTask.CompletedAt, Is.Null);
        await Tasks.ToggleComplete(PlannedTask);
        Assert.That(PlannedTask.CompletedAt, Is.GreaterThan(DateTimeOffset.UtcNow.AddMinutes(-1)));
        Tasks.OpenTaskEditor(PlannedTask);
        Assert.That(Tasks.Draft.CompletedAt, Is.EqualTo(PlannedTask.CompletedAt));
    }

    [Test]
    public void CoachPromoCardNavigatesToCoach()
    {
        var cut = Render<CoachPromoCard>();
        cut.Find("button").Click();
        Assert.That(Navigation.Uri, Does.EndWith("/coach"));
        Assert.That(cut.Find(".coach-footer").TextContent, Does.Contain("Grounded in your tasks"));
    }

    [Test]
    public void TodayProjectsCardShowsOnlyThreeProjectsAndTheirFocusTime()
    {
        AddSession(20);
        Store.Data.Projects.AddRange(Enumerable.Range(2, 3).Select(i => new ProjectRecord { Name = $"Project {i}" }));
        var cut = Render<TodayProjectsCard>();
        Assert.That(cut.FindAll(".project-meter-row").Count, Is.EqualTo(3));
        Assert.That(Content(cut.Find(".project-meter-row strong")), Does.Contain("20m"));
        cut.Find(".text-button").Click();
        Assert.That(Navigation.Uri, Does.EndWith("/reports"));
    }

    [Test]
    public void TodayProjectsCard_ActiveProjectsWithTiesAndArchivedFocus_RanksTopThreeStably()
    {
        var second = new ProjectRecord
        {
            Id = "second",
            Name = "Second"
        };
        var third = new ProjectRecord
        {
            Id = "third",
            Name = "Third"
        };
        var highest = new ProjectRecord
        {
            Id = "highest",
            Name = "Highest"
        };
        var archived = new ProjectRecord
        {
            Id = "archived",
            Name = "Archived",
            IsArchived = true
        };
        Store.Data.Projects.AddRange([second, third, highest, archived]);
        AddSession(10);
        var now = DateTimeOffset.UtcNow;

        foreach (var (project, minutes) in new[] { (second, 10), (highest, 30), (archived, 60) })
        {
            Store.Data.Sessions.Add(new()
            {
                ProjectId = project.Id,
                StartedAt = now,
                EndedAt = now.AddMinutes(minutes),
                FocusMinutes = minutes
            });
        }

        var cut = Render<TodayProjectsCard>();

        Assert.That(cut.FindAll(".project-meter-name").Select(Content), Is.EqualTo(new[] { "Highest", "Personal", "Second" }));
        Assert.That(cut.FindAll(".project-meter-row strong").Select(Content), Is.EqualTo(new[] { "30m", "10m", "10m" }));
    }

    [Test]
    public void TodayProjectsCard_ZeroTotalsAndWorkspaceMidnight_PreservesOrderAndUsesLocalDate()
    {
        Store.Data.TimeZone = "Pacific/Auckland";
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Store.Data.TimeZone);
        var localToday = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        var midnight = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localToday, zone), TimeSpan.Zero);
        Store.Data.Projects.AddRange([
            new ProjectRecord
            {
                Id = "second",
                Name = "Second"
            },
            new ProjectRecord
            {
                Id = "third",
                Name = "Third"
            },
            new ProjectRecord
            {
                Id = "fourth",
                Name = "Fourth"
            }
        ]);
        AddSession(30, midnight.AddMinutes(-30));

        var cut = Render<TodayProjectsCard>();

        Assert.That(cut.FindAll(".project-meter-name").Select(Content), Is.EqualTo(new[] { "Personal", "Second", "Third" }));
        Assert.That(cut.FindAll(".project-meter-row strong").Select(Content), Is.EqualTo(new[] { "0m", "0m", "0m" }));
    }
}
