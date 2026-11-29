using System.IO;
using CyberTodo.Models;
using CyberTodo.Services;
using CyberTodo.ViewModels;

namespace CalabaticaTests;

/// <summary>
/// "Saat verince haber ver": saat girilen yeni görevde hatırlatıcı varsayılan olarak ZAMANINDA'dır (kapatılabilir);
/// mevcut görevler kendiliğinden değişmez. Ayrıca pencere önde değilse Windows bildirimi gösterilir.
/// </summary>
internal static class ReminderDefaultTests
{
    public static async Task Run(TestContext ctx)
    {
        void Check(bool ok, string name) => ctx.Check(ok, name);

        // ── Pencere durumuna göre dikkat çekme ──
        foreach (var (visible, minimized, active, notify, flash, what) in new[]
        {
            (true, false, true, false, false, "window in front -> in-app toast only"),
            (true, false, false, true, true, "window behind other apps -> Windows notification + taskbar flash"),
            (true, true, false, true, true, "minimized -> notification + flash"),
            (false, false, false, true, false, "hidden in the tray -> notification"),
        })
        {
            var decision = AttentionPolicy.Decide(visible, minimized, active);
            Check(decision.Notify == notify && decision.Flash == flash, $"attention: {what} (got notify={decision.Notify}, flash={decision.Flash})");
        }

        var clock = new ManualTime(DateTime.Today.AddHours(12));
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var vm = new MainViewModel(new StorageService(Path.Combine(ctx.Dir, "reminder-default", "cyber_data.json")), time: clock);
        await vm.InitializeAsync();
        var attention = new List<string>();
        vm.AttentionRequested += (_, message) => attention.Add(message);
        LocalizedOption<int?> Reminder(int? minutes) => vm.ReminderOptions.First(o => o.Value == minutes);

        async Task<CyberTask> Add(string line, string time = "", int? reminder = 0, bool pickReminder = false)
        {
            vm.NewTaskTitle = line;
            vm.NewTaskTime = time;
            if (pickReminder)
            {
                vm.SelectedQuickReminder = Reminder(reminder);
            }

            await vm.AddTaskCommand.ExecuteAsync(null);
            return vm.ActiveTasks.Last();
        }

        // ── Hızlı ekleme ──
        Check(!vm.ShowQuickReminder && vm.SelectedQuickReminder.Value == 0, "quick reminder: hidden without a time, default is 'on time'");
        vm.NewTaskTitle = "x";
        vm.NewTaskTime = "12:30";
        Check(vm.ShowQuickReminder && vm.QuickAddPreview.Contains(Localizer.Instance["Rem_AtTime"]), "quick reminder: shown once a time is set, preview says so: " + vm.QuickAddPreview);
        vm.NewTaskTime = "";
        vm.NewTaskTitle = "x @13:00";
        Check(vm.ShowQuickReminder, "quick reminder: a time typed in the line counts too");
        vm.NewTaskTitle = "";

        var fromBox = await Add("from box", "12:30");
        Check(fromBox.ReminderMinutesBefore == 0 && !fromBox.ReminderFired, "quick add with a time -> reminder 'on time'");
        var typed = await Add("typed @12:45");
        Check(typed.ReminderMinutesBefore == 0, "quick add with a typed @time -> reminder 'on time'");
        var noTime = await Add("no time @yarın");
        Check(noTime.ReminderMinutesBefore is null, "quick add without a time -> no reminder");
        var off = await Add("off", "13:10", null, pickReminder: true);
        Check(off.ReminderMinutesBefore is null && vm.SelectedQuickReminder.Value == 0, "quick reminder: can be switched off, resets to 'on time' after adding");
        var early = await Add("early", "13:20", 15, pickReminder: true);
        Check(early.ReminderMinutesBefore == 15, "quick reminder: 15 minutes before is honoured");
        var past = await Add("already past", "09:00");
        Check(past.ReminderMinutesBefore == 0 && past.ReminderFired, "quick add with a time that already passed does not ring immediately");

        vm.Tick();
        Check(attention.Count == 0, "no notification before the time (and none for the past one)");
        clock.Advance(TimeSpan.FromMinutes(30));
        vm.Tick();
        Check(attention.Count == 1 && attention[0].Contains("from box"), "the 12:30 task notifies when its time comes: " + string.Join(" | ", attention));

        var soon = await Add("soon", "12:40", 15, pickReminder: true);
        Check(!soon.ReminderFired, "a lead time that already started but whose due time is ahead still rings");

        // ── Düzenleyici ──
        TaskEditorViewModel Editor(CyberTask task) => new(task, clock);
        var bare = new CyberTask { Number = 90, Title = "bare", EstimatedHours = 1 };
        var editor = Editor(bare);
        editor.DueDateText = InputParsing.FormatDate(today.AddDays(1));
        editor.DueTimeText = "1";
        Check(editor.SelectedReminder.Value is null, "editor: a half-typed time changes nothing");
        editor.DueTimeText = "10:00";
        Check(editor.SelectedReminder.Value == 0, "editor: adding a time to a task turns the reminder to 'on time'");
        editor.DueTimeText = "";
        Check(editor.SelectedReminder.Value is null, "editor: removing the time again turns it back off");
        editor.DueTimeText = "10:00";
        editor.SelectedReminder = OptionSets.Find(OptionSets.Reminders, null);
        editor.DueTimeText = "11:00";
        Check(editor.SelectedReminder.Value is null, "editor: once the user picks a reminder, it is never overridden");
        editor.DueTimeText = "11:00";
        Check(editor.TryApply() && bare.ReminderMinutesBefore is null, "editor: the user's 'off' is what gets saved");

        var existing = new CyberTask { Number = 91, Title = "old", EstimatedHours = 1, DueAt = today.AddDays(1).ToDateTime(new TimeOnly(14, 0)), HasDueTime = true };
        var existingEditor = Editor(existing);
        existingEditor.DueTimeText = "15:00";
        Check(existingEditor.SelectedReminder.Value is null && existingEditor.TryApply() && existing.ReminderMinutesBefore is null,
            "editor: a task that already had a time keeps its reminder setting (existing tasks do not change)");
    }
}
