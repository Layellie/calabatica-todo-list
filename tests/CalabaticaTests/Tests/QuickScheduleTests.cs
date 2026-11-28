using System.IO;
using CyberTodo.Models;
using CyberTodo.Services;
using CyberTodo.ViewModels;

namespace CalabaticaTests;

/// <summary>
/// Hızlı ekleme panelindeki "ne zaman" çipleri ve saat kutusu. Kural: satıra yazılan komutlar (@, *) her zaman önce
/// gelir; panel yalnızca satırın söylemediğini doldurur. Bugün = Çarşamba 2026-03-04.
/// </summary>
internal static class QuickScheduleTests
{
    private static readonly DateOnly s_today = new(2026, 3, 4);

    public static async Task Run(TestContext ctx)
    {
        void Check(bool ok, string name) => ctx.Check(ok, name);
        static DateOnly D(int day) => new(2026, 3, day);

        void Case(string line, QuickWhen when, TimeOnly? picked, DateOnly? date, TimeOnly? time, Recurrence? recurrence, WeekDays days = WeekDays.None)
        {
            var r = QuickAddParser.Parse(line, s_today, when, picked);
            bool ok = r.DueDate == date && r.DueTime == time && r.Recurrence == recurrence && r.RepeatDays == days;
            Check(ok, $"quick-panel: '{line}' + {when} {picked} -> {(ok ? "as expected" : $"got date={r.DueDate} time={r.DueTime} rec={r.Recurrence} days={r.RepeatDays}")}");
        }

        var nine = new TimeOnly(9, 0);
        Case("x", QuickWhen.None, null, null, null, null);
        Case("x", QuickWhen.Today, null, D(4), null, null);
        Case("x", QuickWhen.Tomorrow, nine, D(5), nine, null);
        Case("x", QuickWhen.Daily, nine, D(4), nine, Recurrence.Daily);
        Case("x", QuickWhen.Weekdays, null, D(4), null, Recurrence.SelectedDays, WeekDays.Weekdays);
        Case("x", QuickWhen.Weekend, nine, D(7), nine, Recurrence.SelectedDays, WeekDays.Weekend);
        Case("x", QuickWhen.None, nine, D(4), nine, null);                       // yalnız saat -> bugün
        Case("x @14:00", QuickWhen.Tomorrow, null, D(5), new TimeOnly(14, 0), null); // satırdaki saat + panelden gün
        Case("x @14:00", QuickWhen.Tomorrow, nine, D(5), new TimeOnly(14, 0), null); // satırdaki saat, panel saatinden önce
        Case("x @cuma", QuickWhen.Tomorrow, null, D(6), null, null);               // satırdaki tarih önce
        Case("x *weekly", QuickWhen.Tomorrow, null, D(5), null, Recurrence.Weekly);
        Case("x *haftasonu", QuickWhen.Daily, null, D(7), null, Recurrence.SelectedDays, WeekDays.Weekend); // satırdaki tekrar önce
        Case("x @cuma", QuickWhen.Daily, null, D(6), null, Recurrence.Daily);      // cumadan başlayan günlük

        // ── ViewModel ──
        var clock = ctx.Clock;
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var vm = new MainViewModel(new StorageService(Path.Combine(ctx.Dir, "quickpanel", "cyber_data.json")), time: clock);
        await vm.InitializeAsync();
        LocalizedOption<QuickWhen> When(QuickWhen w) => vm.WhenOptions.First(o => o.Value == w);

        Check(vm.WhenOptions.Select(o => o.Value).SequenceEqual(Enum.GetValues<QuickWhen>()) && vm.SelectedWhenOption.Value == QuickWhen.None
            && vm.HourOptions.Count == 24 && vm.MinuteOptions.SequenceEqual(["00", "15", "30", "45"]), "quick-panel: options (6 'when' chips, 24 hours, quarter minutes)");

        vm.NewTaskTitle = "Ders";
        vm.SelectedWhenOption = When(QuickWhen.Weekdays);
        vm.NewTaskTime = "18:30";
        Check(vm.QuickAddPreview.Length > 0 && vm.QuickAddPreview.Contains("18:30"), "quick-panel: preview shows the panel selection: " + vm.QuickAddPreview);
        await vm.AddTaskCommand.ExecuteAsync(null);
        var lesson = vm.ActiveTasks.Single(t => t.Title == "Ders");
        var expectedDate = RecurrenceRules.FirstMatchOnOrAfter(today, WeekDays.Weekdays);
        Check(lesson.Recurrence == Recurrence.SelectedDays && lesson.RepeatDays == WeekDays.Weekdays && lesson.HasDueTime
            && lesson.DueAt == expectedDate.ToDateTime(new TimeOnly(18, 30)), "quick-panel: weekdays + time creates a repeating task: " + lesson.DueAt);
        Check(vm.SelectedWhenOption.Value == QuickWhen.None && vm.NewTaskTime.Length == 0 && vm.QuickAddPreview.Length == 0,
            "quick-panel: 'when' and time reset after adding (no accidental repeats)");

        vm.NewTaskTitle = "Sade";
        await vm.AddTaskCommand.ExecuteAsync(null);
        Check(vm.ActiveTasks.Single(t => t.Title == "Sade") is { DueAt: null, Recurrence: Recurrence.None }, "quick-panel: nothing selected -> no date, no repeat");

        vm.NewTaskTitle = "Saat testi";
        vm.NewTaskTime = "25:99";
        Check(!vm.AddTaskCommand.CanExecute(null) && vm.QuickAddPreview == Localizer.Instance["Err_Time"], "quick-panel: invalid time blocks adding and says why");
        vm.NewTaskTime = "7";
        Check(vm.AddTaskCommand.CanExecute(null), "quick-panel: a bare hour is accepted");
        await vm.AddTaskCommand.ExecuteAsync(null);
        Check(vm.ActiveTasks.Single(t => t.Title == "Saat testi").DueAt == today.ToDateTime(new TimeOnly(7, 0)), "quick-panel: bare hour '7' means 07:00 today");

        // Saat seçici: saat seç -> dakika korunur; dakika seç -> kapanır; saat yokken dakika seçilirse sıradaki tam saat
        vm.NewTaskTime = "";
        vm.ToggleTimePickerCommand.Execute(null);
        vm.PickHourCommand.Execute("14");
        Check(vm.NewTaskTime == "14:00" && vm.IsTimePickerOpen, "time picker: hour sets HH:00 and keeps the picker open for minutes");
        vm.PickMinuteCommand.Execute("45");
        Check(vm.NewTaskTime == "14:45" && !vm.IsTimePickerOpen, "time picker: minute completes the time and closes the picker");
        vm.PickHourCommand.Execute("09");
        Check(vm.NewTaskTime == "09:45", "time picker: changing the hour keeps the minutes");
        vm.ClearTimeCommand.Execute(null);
        vm.PickMinuteCommand.Execute("30");
        int nextHour = (clock.GetLocalNow().Hour + 1) % 24;
        Check(vm.NewTaskTime == $"{nextHour:00}:30", "time picker: minute without an hour uses the next full hour: " + vm.NewTaskTime);
        vm.ClearTimeCommand.Execute(null);
        Check(vm.NewTaskTime.Length == 0 && !vm.IsTimePickerOpen, "time picker: clear empties the time and closes");
    }
}
