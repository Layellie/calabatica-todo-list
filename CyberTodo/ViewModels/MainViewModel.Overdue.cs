using CommunityToolkit.Mvvm.Input;
using CyberTodo.Models;

namespace CyberTodo.ViewModels;

public sealed partial class MainViewModel
{
    // ───────── Saati geçen görev: gecikme yazısı ve erteleme ─────────

    /// <summary>"GEÇTİ (1 sa 10 dk)". Saatli görevde süre; yalnız tarihli görevde takvim günü sayılır.</summary>
    private string FormatOverdue(CyberTask task, DateTime now)
    {
        if (!task.HasDueTime && task.DueAt is { } date)
        {
            int calendarDays = Math.Max(1, DateOnly.FromDateTime(now).DayNumber - DateOnly.FromDateTime(date).DayNumber);
            return _loc.Format("Overdue_Label", _loc.Format("Stat_Days", calendarDays));
        }

        var late = now - GetEffectiveDue(task);
        if (late < TimeSpan.FromMinutes(1))
        {
            return _loc["Overdue_Now"];
        }

        string amount = late.TotalDays >= 1 ? _loc.Format("Stat_Days", (int)late.TotalDays)
            : late.TotalHours < 1 ? _loc.Format("Fmt_Minutes", late.Minutes)
            : late.Minutes == 0 ? _loc.Format("Fmt_Hours", late.Hours)
            : _loc.Format("Fmt_HoursMinutes", late.Hours, late.Minutes);
        return _loc.Format("Overdue_Label", amount);
    }

    /// <summary>"+1 SAAT": ŞİMDİDEN bir saat sonrası (eski saate eklense görev gecikmiş kalabilirdi).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PostponeHourAsync(CyberTask? task) => PostponeAsync(task, static (_, now) =>
        (new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddHours(1), true));

    /// <summary>"YARIN": aynı saatte; saati olmayan görev saatsiz kalır.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PostponeTomorrowAsync(CyberTask? task) => PostponeAsync(task, static (t, now) =>
        (now.Date.AddDays(1) + (t.HasDueTime && t.DueAt is { } due ? due.TimeOfDay : TimeSpan.Zero), t.HasDueTime));

    private async Task PostponeAsync(CyberTask? task, Func<CyberTask, DateTime, (DateTime Due, bool HasTime)> newDue)
    {
        if (task is null || !task.IsOverdue || !ActiveTasks.Contains(task))
        {
            return;
        }

        var now = Now;
        var before = TaskMemento.Capture(task);
        var (due, hasTime) = newDue(task, now);

        // Tekrarlayan görev: erteleme yalnızca BU kopyayı taşır; asıl plan saklanır, sıradaki kopya ondan üretilir.
        if (task.Recurrence != Recurrence.None && task.PostponedFromDueAt is null)
        {
            task.PostponedFromDueAt = task.DueAt;
            task.PostponedFromHadTime = task.HasDueTime;
        }

        task.DueAt = due;
        task.HasDueTime = hasTime;
        RearmReminder(task, now);
        UpdateDerivedState(task, now);
        OnTasksChanged();

        PushUndo(_loc.Format("Undo_Postpone", task.Code), async () =>
        {
            if (!ActiveTasks.Contains(task))
            {
                return;
            }

            before.ApplyTo(task);
            UpdateDerivedState(task, Now);
            OnTasksChanged();
            await SaveAsync();
        });

        await SaveAsync();
    }

    /// <summary>
    /// Yeni zamana göre hatırlatıcı: saatli görevde kapalıysa "zamanında" kurulur (erteleyen haber bekler). Öncesinden
    /// haber süresi yeni zamana sığmıyorsa hemen çalmak yerine görevin saatinde çalar.
    /// </summary>
    private static void RearmReminder(CyberTask task, DateTime now)
    {
        if (task.HasDueTime)
        {
            task.ReminderMinutesBefore ??= 0;
        }

        task.ReminderFired = false;
        task.SnoozedUntil = null;
        if (task.ReminderMinutesBefore is { } minutes && ReminderScheduler.GetReminderMoment(task, minutes) <= now)
        {
            task.SnoozedUntil = ReminderScheduler.GetReminderMoment(task, 0);
        }
    }
}
