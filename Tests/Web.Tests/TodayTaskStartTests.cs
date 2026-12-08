using Shared.Enums;
using Web.Components.Features.Today;

namespace Web.Tests;

public sealed class TodayTaskStartTests : WorkspaceComponentTest
{
    [TestCase(TimerPhase.Focus, 125, 120)]
    [TestCase(TimerPhase.Paused, 125, 120)]
    [TestCase(TimerPhase.Focus, 30, 0)]
    public async Task StartTodayTaskAsync_DifferentTask_RecordsWholeMinutesAndStartsFresh(TimerPhase phase, int elapsed, int expected)
    {
        var timer = Store.Data.Timer;
        var now = Store.UtcNow;
        timer.Phase = phase;
        timer.TaskId = Store.Data.Tasks[1].Id;
        timer.ProjectId = Project.Id;
        timer.DurationSeconds = 1500;
        timer.RemainingSeconds = 1000;
        timer.OwnerClientId = Store.ClientId;

        if (phase == TimerPhase.Focus)
        {
            timer.StartedAt = now.AddSeconds(-elapsed);
            timer.EndsAt = now.AddSeconds(1000);
        }
        else
        {
            timer.CompletedIntervals.Add(new FocusIntervalRecord
            {
                StartedAt = now.AddSeconds(-elapsed),
                EndedAt = now
            });
        }

        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.True);
        Assert.That(timer.TaskId, Is.EqualTo(PlannedTask.Id));
        Assert.That(timer.Phase, Is.EqualTo(TimerPhase.Focus));
        Assert.That(timer.DurationSeconds, Is.EqualTo(1500));
        Assert.That(timer.CompletedIntervals, Is.Empty);
        Assert.That(Store.Data.Sessions.Sum(session => session.ElapsedSeconds), Is.EqualTo(expected));
        Assert.That(Store.Data.Sessions.All(session => session.TaskId == Store.Data.Tasks[1].Id), Is.True);
    }

    [TestCase(TimerPhase.Focus)]
    [TestCase(TimerPhase.Paused)]
    public async Task StartTodayTaskAsync_SameTask_PreservesSessionAndResumes(TimerPhase phase)
    {
        await Timer.StartTodayTaskAsync(PlannedTask.Id);
        var timer = Store.Data.Timer;
        var id = timer.FocusSessionId;

        if (phase == TimerPhase.Paused)
        {
            await Timer.PauseTimer();
        }
        var deadline = timer.EndsAt;

        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.True);
        Assert.That(timer.Phase, Is.EqualTo(TimerPhase.Focus));
        Assert.That(timer.FocusSessionId, Is.EqualTo(id));

        if (phase == TimerPhase.Focus)
        {
            Assert.That(timer.EndsAt, Is.EqualTo(deadline));
        }
        Assert.That(Store.Data.Sessions, Is.Empty);
    }

    [TestCase(TimerPhase.ShortBreak)]
    [TestCase(TimerPhase.LongBreak)]
    public async Task StartTodayTaskAsync_Break_StartsSelectedTask(TimerPhase phase)
    {
        Store.Data.Timer.Phase = phase;
        Store.Data.Timer.TaskId = Store.Data.Tasks[1].Id;
        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.True);
        Assert.That(Store.Data.Timer.TaskId, Is.EqualTo(PlannedTask.Id));
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Focus));
        Assert.That(Store.Data.Sessions, Is.Empty);
    }

    [Test]
    public async Task StartTodayTaskAsync_OtherDevice_RequiresTakeControl()
    {
        Store.Data.Timer.Phase = TimerPhase.Paused;
        Store.Data.Timer.OwnerClientId = "other-device";
        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.False);
        await Timer.ReclaimControl();
        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.True);
    }

    [Test]
    public async Task StartTodayTaskAsync_CompletedTask_DoesNotStart()
    {
        PlannedTask.IsComplete = true;
        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.False);
        Assert.That(Render<TodayPlanCard>().FindAll(".start-task"), Is.Empty);
    }

    [TestCase(-1, true)]
    [TestCase(0, false)]
    [TestCase(1, false)]
    public async Task StartTodayTaskAsync_UnplannedTaskWithDueDate_StartsOnlyWhenOverdue(int daysFromToday, bool expected)
    {
        PlannedTask.PlannedToday = false;
        PlannedTask.DueDate = Stats.TodayDate.AddDays(daysFromToday);

        Assert.That(await Timer.StartTodayTaskAsync(PlannedTask.Id), Is.EqualTo(expected));
    }

    [Test]
    public void TodayPlanCard_StartAction_StartsTask()
    {
        var card = Render<TodayPlanCard>();
        card.Find(".start-task").Click();
        Assert.That(Store.Data.Timer.TaskId, Is.EqualTo(PlannedTask.Id));
        Assert.That(Store.Data.Timer.Phase, Is.EqualTo(TimerPhase.Focus));
    }
}
