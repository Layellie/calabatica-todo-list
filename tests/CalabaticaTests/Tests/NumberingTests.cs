using System.IO;
using CyberTodo.Models;
using CyberTodo.Services;
using CyberTodo.ViewModels;

namespace CalabaticaTests;

/// <summary>
/// Görev numarası: listedeki (aktif + tamamlanan) en büyük numaradan devam eder. Silinen görevlerin numarası geri
/// kullanılır, liste boşalınca #001'e döner; silmeyi sırasız geri almak aynı numaradan iki görev üretmez.
/// </summary>
internal static class NumberingTests
{
    public static async Task Run(TestContext ctx)
    {
        void Check(bool ok, string name) => ctx.Check(ok, name);
        string path = Path.Combine(ctx.Dir, "numbering", "cyber_data.json");
        var vm = new MainViewModel(new StorageService(path), time: ctx.Clock);
        await vm.InitializeAsync();

        async Task<CyberTask> Add(string title)
        {
            vm.NewTaskTitle = title;
            await vm.AddTaskCommand.ExecuteAsync(null);
            return vm.ActiveTasks.Single(t => t.Title == title);
        }

        async Task DeleteAll()
        {
            foreach (var task in vm.ActiveTasks.Concat(vm.CompletedTasks).ToList())
            {
                await vm.DeleteTaskCommand.ExecuteAsync(task);
            }
        }

        var a = await Add("a");
        var b = await Add("b");
        var c = await Add("c");
        Check(a.Number == 1 && b.Number == 2 && c.Number == 3, "numbering: tasks count up from 1");

        await DeleteAll();
        var fresh = await Add("fresh");
        Check(fresh.Number == 1, $"numbering: after deleting everything the next task is #001 (got #{fresh.Number:000})");

        var second = await Add("second");
        var third = await Add("third");
        await vm.DeleteTaskCommand.ExecuteAsync(second);
        var gap = await Add("gap");
        Check(gap.Number == 4, $"numbering: a hole in the middle is not refilled, numbering continues after the highest (got #{gap.Number:000})");
        await vm.DeleteTaskCommand.ExecuteAsync(gap);
        await vm.DeleteTaskCommand.ExecuteAsync(third);
        var reuse = await Add("reuse");
        Check(reuse.Number == 2, $"numbering: deleting the newest tasks frees their numbers (got #{reuse.Number:000})");

        // Tamamlanan görevler de "öncesinde görev var" sayılır
        await DeleteAll();
        var done = await Add("done");
        await vm.CompleteTaskCommand.ExecuteAsync(done);
        var afterDone = await Add("after-done");
        Check(afterDone.Number == 2, $"numbering: completed tasks keep their number reserved (got #{afterDone.Number:000})");

        // Silme bildirimindeki GERİ AL sırasız çalışır: numara bu arada kullanıldıysa geri gelen görev yeni numara alır
        await DeleteAll();
        var victim = await Add("victim");
        await vm.DeleteTaskCommand.ExecuteAsync(victim);
        var deleteToast = vm.Toasts.Last(t => t.HasAction);
        var taker = await Add("taker");
        await vm.RunToastActionCommand.ExecuteAsync(deleteToast);
        var numbers = vm.ActiveTasks.Select(t => t.Number).ToList();
        Check(vm.ActiveTasks.Contains(victim) && taker.Number == 1 && numbers.Distinct().Count() == numbers.Count,
            "numbering: undoing a delete from its toast never creates two tasks with the same number: " + string.Join(",", numbers));

        // Ctrl+Z sırayla (önce ekleme, sonra silme geri alınır): eski numara aynen döner
        await DeleteAll();
        var original = await Add("original");
        await vm.DeleteTaskCommand.ExecuteAsync(original);
        await Add("replacement");
        await vm.UndoCommand.ExecuteAsync(null);
        await vm.UndoCommand.ExecuteAsync(null);
        Check(vm.ActiveTasks.Count == 1 && vm.ActiveTasks[0] == original && original.Number == 1, "numbering: undoing in order gives the task its old number back");

        // Kalıcılık: dosyadaki eski sayaç yok sayılır (mevcut kullanıcı verisinde yüksek kalmış olabilir)
        var stale = new CyberData { NextTaskNumber = 99 };
        string stalePath = Path.Combine(ctx.Dir, "numbering-stale", "cyber_data.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stalePath)!);
        await File.WriteAllBytesAsync(stalePath, StorageService.Serialize(stale));
        var staleVm = new MainViewModel(new StorageService(stalePath), time: ctx.Clock);
        await staleVm.InitializeAsync();
        staleVm.NewTaskTitle = "first";
        await staleVm.AddTaskCommand.ExecuteAsync(null);
        staleVm.FlushNow(); // kayıtlar 400 ms birleştirilir; okumadan önce diske indir
        var saved = await StorageService.ReadFileAsync(stalePath);
        Check(staleVm.ActiveTasks[0].Number == 1 && saved.NextTaskNumber == 2, $"numbering: a stale stored counter does not push numbers up (got #{staleVm.ActiveTasks[0].Number:000}, saved next {saved.NextTaskNumber})");
    }
}
