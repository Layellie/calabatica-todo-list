using System.IO;
using CyberTodo.Models;
using CyberTodo.Services;
using CyberTodo.ViewModels;

namespace CalabaticaTests;

/// <summary>
/// Saati geçen görev: "GEÇTİ (1 sa 10 dk)" yazısı ve satır içi "Yaptın mı?" erteleme düğmeleri (+1 saat / yarın).
/// Erteleme tekrarlayan görevin planını kaydırmaz.
/// </summary>
internal static class OverdueTests
{
    public static async Task Run(TestContext ctx)
    {
        void Check(bool ok, string name) => ctx.Check(ok, name);
        var clock = new ManualTime(DateTime.Today.AddHours(13));
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        DateTime Today(int hour, int minute = 0) => today.ToDateTime(new TimeOnly(hour, minute));

        string path = Path.Combine(ctx.Dir, "overdue", "cyber_data.json");
        var vm = new MainViewModel(new StorageService(path), time: clock);
        await vm.InitializeAsync();
        var attention = new List<string>();
        vm.AttentionRequested += (_, message) => attention.Add(message);

        async Task<CyberTask> Add(string line, string time = "", int? reminder = 0)
        {
            vm.NewTaskTitle = line;
            vm.NewTaskTime = time;
            vm.SelectedQuickReminder = vm.ReminderOptions.First(o => o.Value == reminder);
            await vm.AddTaskCommand.ExecuteAsync(null);
            return vm.ActiveTasks.Last();
        }

        void AdvanceTo(DateTime target)
        {
            clock.Advance(target - clock.GetLocalNow().DateTime);
            vm.Tick();
        }

        // ── Yazı ──
        var task = await Add("ders", "14:00");
        Check(task.OverdueText.Length == 0 && !task.IsOverdue, "overdue: nothing before the time");
        AdvanceTo(Today(14, 0).AddSeconds(30));
        Check(task.IsOverdue && task.OverdueText == "GEÇTİ (az önce)", "overdue: just passed: " + task.OverdueText);
        AdvanceTo(Today(14, 45));
        Check(task.OverdueText == "GEÇTİ (45 dk)", "overdue: minutes: " + task.OverdueText);
        AdvanceTo(Today(15, 10));
        Check(task.OverdueText == "GEÇTİ (1 sa 10 dk)", "overdue: hours and minutes, updated by the clock: " + task.OverdueText);
        AdvanceTo(Today(16, 0));
        Check(task.OverdueText == "GEÇTİ (2 sa)", "overdue: whole hours: " + task.OverdueText);

        var old = new CyberTask { Number = 50, Title = "eski", DueAt = today.AddDays(-3).ToDateTime(new TimeOnly(9, 0)), HasDueTime = true };
        var dateOnly = new CyberTask { Number = 51, Title = "dünden", DueAt = today.AddDays(-1).ToDateTime(TimeOnly.MinValue) };
        string seededPath = Path.Combine(ctx.Dir, "overdue-seeded", "cyber_data.json");
        Directory.CreateDirectory(Path.GetDirectoryName(seededPath)!);
        await File.WriteAllBytesAsync(seededPath, StorageService.Serialize(new CyberData { Tasks = [old, dateOnly] }));
        var seeded = new MainViewModel(new StorageService(seededPath), time: clock);
        await seeded.InitializeAsync();
        Check(seeded.ActiveTasks.Single(t => t.Number == 50).OverdueText == "GEÇTİ (3 gün)"
            && seeded.ActiveTasks.Single(t => t.Number == 51).OverdueText == "GEÇTİ (1 gün)",
            "overdue: days; a date-only task counts calendar days: " + string.Join(" | ", seeded.ActiveTasks.Select(t => t.OverdueText)));

        // ── +1 saat ──
        attention.Clear();
        await vm.PostponeHourCommand.ExecuteAsync(task);
        Check(task.DueAt == Today(17, 0) && task.HasDueTime && !task.IsOverdue && task.OverdueText.Length == 0 && !task.ReminderFired,
            "postpone +1h: one hour from NOW, no longer overdue, reminder re-armed: " + task.DueAt);
        AdvanceTo(Today(16, 59));
        Check(attention.Count == 0, "postpone +1h: does not ring early");
        AdvanceTo(Today(17, 0));
        Check(attention.Count == 1, "postpone +1h: rings at the new time");

        // Geri alma eski hâline döndürür
        await vm.UndoCommand.ExecuteAsync(null);
        Check(task.DueAt == Today(14, 0) && task.IsOverdue, "postpone: undo restores the old due time: " + task.DueAt);

        // Hatırlatıcısı kapalı görev ertelenince hatırlatıcı kurulur
        var silent = await Add("sessiz", "17:30", null);
        AdvanceTo(Today(18, 0));
        await vm.PostponeHourCommand.ExecuteAsync(silent);
        Check(silent.ReminderMinutesBefore == 0, "postpone: a task without a reminder gets an on-time one");

        // Öncesinden haber süresi yeni saate sığmıyorsa hemen çalmaz, saatinde çalar
        var lead = await Add("erken", "19:00", 60);
        AdvanceTo(Today(19, 5));
        attention.Clear();
        await vm.PostponeHourCommand.ExecuteAsync(lead);
        vm.Tick();
        Check(attention.All(m => !m.Contains("erken")) && lead.ReminderMinutesBefore == 60, "postpone: a lead time longer than the delay does not ring immediately");
        AdvanceTo(Today(20, 5));
        Check(attention.Count(m => m.Contains("erken")) == 1, "postpone: ...and still rings once at the new time");

        // ── Yarın ──
        await vm.PostponeTomorrowCommand.ExecuteAsync(task);
        Check(task.DueAt == today.AddDays(1).ToDateTime(new TimeOnly(14, 0)) && task.HasDueTime && !task.IsOverdue, "postpone tomorrow: same time of day: " + task.DueAt);
        var yesterday = seeded.ActiveTasks.Single(t => t.Number == 51);
        await seeded.PostponeTomorrowCommand.ExecuteAsync(yesterday);
        Check(yesterday.DueAt == DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddDays(1).ToDateTime(TimeOnly.MinValue) && !yesterday.HasDueTime
            && yesterday.ReminderMinutesBefore is null, "postpone tomorrow: a date-only task stays date-only, no reminder invented");

        var future = await Add("ileride @yarın");
        var before = future.DueAt;
        await vm.PostponeHourCommand.ExecuteAsync(future);
        Check(future.DueAt == before, "postpone: ignored for a task that is not overdue");

        // ── Tekrarlayan görevin planı kaymaz ──
        var recurringClock = new ManualTime(Today(12));
        var recurring = new MainViewModel(new StorageService(Path.Combine(ctx.Dir, "overdue-recurring", "cyber_data.json")), time: recurringClock);
        await recurring.InitializeAsync();
        async Task<CyberTask> AddRecurring(string line)
        {
            recurring.NewTaskTitle = line;
            await recurring.AddTaskCommand.ExecuteAsync(null);
            return recurring.ActiveTasks.Last();
        }

        var daily = await AddRecurring("ilaç *günlük @14:00");
        recurringClock.Advance(Today(16, 10) - recurringClock.GetLocalNow().DateTime);
        recurring.Tick();
        await recurring.PostponeHourCommand.ExecuteAsync(daily);
        Check(daily.DueAt == Today(17, 10) && daily.PostponedFromDueAt == Today(14, 0), "recurring postpone: remembers the planned time: " + daily.PostponedFromDueAt);

        recurring.FlushNow();
        var reloaded = await StorageService.ReadFileAsync(Path.Combine(ctx.Dir, "overdue-recurring", "cyber_data.json"));
        Check(reloaded.Tasks.Single(t => t.Id == daily.Id).PostponedFromDueAt == Today(14, 0), "recurring postpone: the planned time survives save/load");

        await recurring.CompleteTaskCommand.ExecuteAsync(daily);
        var nextDaily = recurring.ActiveTasks.Single(t => t.Id == daily.SpawnedNextId);
        Check(nextDaily.DueAt == today.AddDays(1).ToDateTime(new TimeOnly(14, 0)) && nextDaily.PostponedFromDueAt is null,
            "recurring postpone: the next daily occurrence is back at the planned 14:00: " + nextDaily.DueAt);

        // Haftalık görev yarına ertelenip tamamlanınca sıradaki yine planlanan gün + 7
        var weeklyClock = new ManualTime(Today(12));
        var weeklyVm = new MainViewModel(new StorageService(Path.Combine(ctx.Dir, "overdue-weekly", "cyber_data.json")), time: weeklyClock);
        await weeklyVm.InitializeAsync();
        weeklyVm.NewTaskTitle = "spor *haftalık @13:00";
        await weeklyVm.AddTaskCommand.ExecuteAsync(null);
        var sport = weeklyVm.ActiveTasks.Single();
        weeklyClock.Advance(TimeSpan.FromHours(2));
        weeklyVm.Tick();
        await weeklyVm.PostponeTomorrowCommand.ExecuteAsync(sport);
        weeklyClock.Advance(TimeSpan.FromDays(1)); // ertelendiği gün gelince yapılır (günü gelmeden tek tıkla tamamlanmaz)
        weeklyVm.Tick();
        await weeklyVm.CompleteTaskCommand.ExecuteAsync(sport);
        var nextSport = weeklyVm.ActiveTasks.Single(t => t.Id == sport.SpawnedNextId);
        Check(nextSport.DueAt == today.AddDays(7).ToDateTime(new TimeOnly(13, 0)), "recurring postpone: a weekly task keeps its weekday: " + nextSport.DueAt);

        // Düzenleyiciden yeni tarih/saat verilirse bu artık yeni plandır
        var replanned = new CyberTask { Number = 60, Title = "r", EstimatedHours = 1, Recurrence = Recurrence.Daily, DueAt = Today(17), HasDueTime = true, PostponedFromDueAt = Today(14), PostponedFromHadTime = true };
        var editor = new TaskEditorViewModel(replanned, clock) { DueTimeText = "18:00" };
        Check(editor.TryApply() && replanned.PostponedFromDueAt is null, "recurring postpone: editing the time makes it the new plan");
        var renamed = new CyberTask { Number = 61, Title = "r", EstimatedHours = 1, Recurrence = Recurrence.Daily, DueAt = Today(17), HasDueTime = true, PostponedFromDueAt = Today(14), PostponedFromHadTime = true };
        var renameEditor = new TaskEditorViewModel(renamed, clock) { Title = "yeni ad" };
        Check(renameEditor.TryApply() && renamed.PostponedFromDueAt == Today(14), "recurring postpone: renaming keeps the planned time");
    }
}
