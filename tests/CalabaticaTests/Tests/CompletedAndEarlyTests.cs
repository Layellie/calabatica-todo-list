using System.IO;
using CyberTodo.Models;
using CyberTodo.Services;
using CyberTodo.ViewModels;

namespace CalabaticaTests;

/// <summary>
/// Tamamlananlar bölümü varsayılan kapalıdır ve tercih hatırlanır. Günü henüz gelmemiş tekrar kopyası tek tıkla
/// tamamlanmaz (art arda basıp planı günlerce ileri atmayı önler); "yine de tamamla" ile bilerek tamamlanır.
/// </summary>
internal static class CompletedAndEarlyTests
{
    public static async Task Run(TestContext ctx)
    {
        void Check(bool ok, string name) => ctx.Check(ok, name);
        var clock = new ManualTime(DateTime.Today.AddHours(14));
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

        // ── Katlanan bölüm ──
        string path = Path.Combine(ctx.Dir, "completed-section", "cyber_data.json");
        var vm = new MainViewModel(new StorageService(path), time: clock);
        await vm.InitializeAsync();
        Check(!vm.IsCompletedExpanded, "completed section: collapsed by default");
        vm.ToggleCompletedSectionCommand.Execute(null);
        vm.FlushNow();
        var reopened = new MainViewModel(new StorageService(path), time: clock);
        await reopened.InitializeAsync();
        Check(vm.IsCompletedExpanded && reopened.IsCompletedExpanded, "completed section: the open state is remembered");
        reopened.ToggleCompletedSectionCommand.Execute(null);
        Check(!reopened.IsCompletedExpanded, "completed section: can be closed again");

        // ── Günü gelmemiş tekrar ──
        async Task<CyberTask> Add(string line)
        {
            vm.NewTaskTitle = line;
            await vm.AddTaskCommand.ExecuteAsync(null);
            return vm.ActiveTasks.Last();
        }

        async Task Complete(CyberTask task)
        {
            await Task.Delay(380); // liste kaydıktan hemen sonraki tıklama koruması (gerçek saat)
            await vm.CompleteTaskCommand.ExecuteAsync(task);
        }

        List<ToastItem> EarlyToasts() => [.. vm.Toasts.Where(t => t.ActionLabel == Localizer.Instance["Early_Anyway"])];

        var daily = await Add("ders *günlük @14:00");
        await Complete(daily);
        var tomorrow = vm.ActiveTasks.Single(t => t.Id == daily.SpawnedNextId);
        Check(daily.IsCompleted && tomorrow.DueAt == today.AddDays(1).ToDateTime(new TimeOnly(14, 0)), "early: today's occurrence completes with one click");

        for (int i = 0; i < 4; i++)
        {
            await Complete(tomorrow);
        }

        Check(!tomorrow.IsCompleted && vm.CompletedTasks.Count == 1 && vm.ActiveTasks.Count == 1,
            $"early: clicking tomorrow's occurrence again and again changes nothing (completed {vm.CompletedTasks.Count})");
        var warnings = EarlyToasts();
        Check(warnings.Count == 1 && warnings[0].Message.Contains(tomorrow.Code) && warnings[0].Message.Contains(tomorrow.DueText),
            "early: one warning (not one per click) that names the task and its day: " + string.Join(" | ", warnings.Select(t => t.Message)));

        await vm.RunToastActionCommand.ExecuteAsync(warnings.FirstOrDefault());
        Check(tomorrow.IsCompleted && vm.CompletedTasks.Count == 2 && EarlyToasts().Count == 0
            && vm.ActiveTasks.Single().DueAt == today.AddDays(2).ToDateTime(new TimeOnly(14, 0)),
            "early: 'complete anyway' completes it and creates the next one");

        await vm.UndoCommand.ExecuteAsync(null);
        Check(!tomorrow.IsCompleted && vm.CompletedTasks.Count == 1 && vm.ActiveTasks.Single() == tomorrow, "early: that completion can be undone");

        // Uyarıdan sonra görev silinirse "yine de tamamla" hiçbir şey yapmaz
        await Complete(tomorrow);
        var stale = EarlyToasts().SingleOrDefault();
        await vm.DeleteTaskCommand.ExecuteAsync(tomorrow);
        if (stale is not null && vm.Toasts.Contains(stale))
        {
            await vm.RunToastActionCommand.ExecuteAsync(stale);
        }

        Check(stale is not null && !tomorrow.IsCompleted && vm.CompletedTasks.Count == 1, "early: the warning's button is harmless after the task is deleted");

        // Etkilenmeyenler
        var overdue = await Add("gecikmiş *günlük @09:00");
        overdue.DueAt = today.AddDays(-2).ToDateTime(new TimeOnly(9, 0));
        await Complete(overdue);
        Check(overdue.IsCompleted, "early: an overdue occurrence completes directly");
        var once = await Add("tek sefer @yarın");
        await Complete(once);
        Check(once.IsCompleted, "early: a non-repeating future task completes directly");
        var laterToday = await Add("akşam *günlük @22:00");
        await Complete(laterToday);
        Check(laterToday.IsCompleted, "early: an occurrence due later today completes directly");
    }
}
