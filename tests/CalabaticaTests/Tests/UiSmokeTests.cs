using System.IO;
using System.Windows.Threading;
using CyberTodo;
using CyberTodo.Models;
using CyberTodo.Services;
using CyberTodo.ViewModels;
using CyberTodo.Views;
using static CalabaticaTests.TestSupport;

namespace CalabaticaTests;
internal static class UiSmokeTests
{
    public static async Task Run(TestContext ctx)
    {
        void Check(bool ok, string name) => ctx.Check(ok, name);
        string dir = ctx.Dir;
        string path = ctx.DataPath;
        var clock = ctx.Clock;
        Task<MainViewModel> Fresh() => ctx.Fresh();

        // ══════════════ UI duman testi: gerçek pencere, ekran dışında, odak çalmadan ══════════════
        // Tüm sekmeler/paneller açılır; WPF binding hataları toplanır (XAML değişikliklerinin güvenlik ağı).
        // CALA_UI_SHOTS ortam değişkeni bir klasörse her ekranın PNG'si oraya yazılır (pencere göstermeden görsel kontrol).
        // Uygulamanın gerçek varsayılanı (yazılım render): gerçek HWND bu yolla oluşturulup tüm paneller gezilir.
        Check(RenderPolicy.Apply(string.Empty) == RenderPreference.Software && System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly,
            "render: software is the default process render mode");
        var uiApp = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        CyberTodo.Themes.ThemeResources.EnsureLoaded(uiApp);
        var bindingErrors = new List<string>();
        var bindingListener = new CollectingTraceListener(bindingErrors);
        System.Diagnostics.PresentationTraceSources.Refresh();
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(bindingListener);
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Error;
        string? shots = Environment.GetEnvironmentVariable("CALA_UI_SHOTS");

        async Task Idle()
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(60);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        void Shot(System.Windows.FrameworkElement element, string name)
        {
            if (string.IsNullOrEmpty(shots) || element.ActualWidth < 1)
            {
                return;
            }

            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(element);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            Directory.CreateDirectory(shots);
            using var stream = File.Create(Path.Combine(shots, name + ".png"));
            png.Save(stream);
        }

        var uiClock = new ManualTime(DateTime.Today.AddHours(11));
        var uiVm = new MainViewModel(new StorageService(Path.Combine(dir, "ui", "cyber_data.json")), time: uiClock);
        MainWindow? win = null;
        System.Windows.FrameworkElement winRoot0() => (System.Windows.FrameworkElement)win!.Content;
        win = new MainWindow(uiVm, tray: null)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
        };
        win.Show();
        await Idle();
        Check(uiVm.IsOnboardingOpen, "ui: first run shows the onboarding guide");
        var deferredViews = FindAll<DeferredView>(win);
        Check(deferredViews.Count == 8 && deferredViews.Count(d => d.IsCreated) == 1 && deferredViews.Single(d => d.IsCreated).ViewType == typeof(OnboardingOverlay),
            $"ui: hidden panels are not created at startup (8 deferred, created: {string.Join(",", deferredViews.Where(d => d.IsCreated).Select(d => d.ViewType!.Name))})");
        Shot(winRoot0(), "onboarding");
        uiVm.CloseOnboardingCommand.Execute(null);
        foreach (string title in new[] { "Write report #work @today @17:00 !", "Gym *mon,wed,fri @today", "Read book #study ~2" })
        {
            uiVm.NewTaskTitle = title;
            await uiVm.AddTaskCommand.ExecuteAsync(null);
        }

        await uiVm.StartFocusCommand.ExecuteAsync(uiVm.ActiveTasks[0]);
        uiVm.MoveSelection(1);
        await Idle();
        var winRoot = winRoot0();
        Shot(winRoot, "main");
        foreach (var mode in Enum.GetValues<ChartMode>())
        {
            uiVm.ChartMode = mode;
            await Idle();
            Shot(winRoot, "tab-" + mode);
        }

        uiVm.OpenSettingsCommand.Execute(null); await Idle(); Shot(winRoot, "settings");
        uiVm.OpenDataCommand.Execute(null); await Idle(); Shot(winRoot, "data");
        uiVm.OpenTemplatesCommand.Execute(null); await Idle(); Shot(winRoot, "templates");
        uiVm.CloseTemplatesCommand.Execute(null);
        uiVm.EditTaskCommand.Execute(uiVm.ActiveTasks[1]); await Idle(); Shot(winRoot, "editor");
        uiVm.CancelEditCommand.Execute(null);

        // %100 ölçekte varsayılan pencerede "ne zaman" çipleri ve grafik sekmeleri tek satırda kalmalı;
        // saati geçmiş görevde satır içi "Yaptın mı?" sorusu ve düğmeleri görünmeli.
        // Küçük ekranlı makinede (CI: 1044x788) Windows pencereyi kısar; yerleşim bu yüzden içerik kökünde sabitlenir.
        var scaleBefore = uiVm.SelectedScaleOption;
        uiVm.SelectedScaleOption = uiVm.ScaleOptions.First(o => o.Value == 1.0);
        var contentRoot = winRoot0();
        (contentRoot.Width, contentRoot.Height) = (1440, 860);
        await Idle();
        var whenList = (System.Windows.FrameworkElement)win.FindName("WhenList");
        var chartTabs = (System.Windows.Controls.WrapPanel)win.FindName("ChartTabs");
        int tabRows = chartTabs.Children.OfType<System.Windows.FrameworkElement>().Select(c => Math.Round(c.TranslatePoint(new System.Windows.Point(0, 0), chartTabs).Y)).Distinct().Count();
        Check(contentRoot.ActualWidth == 1440 && whenList.ActualHeight < 34 && tabRows == 1,
            $"ui: at 100 % the 'when' chips and chart tabs stay on one line (layout width {contentRoot.ActualWidth:0}, chips height {whenList.ActualHeight:0}, tab rows {tabRows})");

        uiClock.Advance(TimeSpan.FromHours(7)); // 17:00'lik görev geçti
        uiVm.Tick();
        await Idle();
        var lateTask = uiVm.ActiveTasks.First(t => t.IsOverdue && t.HasDueTime);
        var lateButtons = FindAll<System.Windows.Controls.Button>(winRoot)
            .Where(b => ReferenceEquals(b.CommandParameter, lateTask) && b.IsVisible
                && (b.Command == uiVm.PostponeHourCommand || b.Command == uiVm.PostponeTomorrowCommand || b.Content as string == Localizer.Instance["Overdue_Done"]))
            .ToList();
        Check(lateButtons.Count == 3, $"ui: an overdue row asks 'done?' with three wired buttons ({lateButtons.Count})");
        Shot(winRoot, "main-overdue");
        uiClock.Advance(TimeSpan.FromHours(-7));
        uiVm.Tick();
        (contentRoot.Width, contentRoot.Height) = (double.NaN, double.NaN);
        uiVm.SelectedScaleOption = scaleBefore;
        await Idle();

        // Tamamlananlar kapalıyken aktif liste büyür; açılınca liste görünür ve sınırlı yükseklikte kalır.
        var activeList = (System.Windows.FrameworkElement)win.FindName("ActiveList");
        var completedList = (System.Windows.FrameworkElement)win.FindName("CompletedList");
        await uiVm.CompleteTaskCommand.ExecuteAsync(uiVm.ActiveTasks.First(t => t.Recurrence == Recurrence.None));
        await Idle();
        double closedHeight = activeList.ActualHeight;
        bool hiddenWhenClosed = !completedList.IsVisible && !uiVm.IsCompletedExpanded;
        ((System.Windows.Controls.Button)win.FindName("CompletedHeader")).Command.Execute(null);
        await Idle();
        Check(hiddenWhenClosed && completedList.IsVisible && completedList.ActualHeight is > 0 and <= 171 && closedHeight > activeList.ActualHeight,
            $"ui: completed section is closed by default and gives its space to the active list (active {closedHeight:0} closed vs {activeList.ActualHeight:0} open)");
        Shot(winRoot, "main-completed-open");
        uiVm.ToggleCompletedSectionCommand.Execute(null);
        await Idle();
        Shot(winRoot, "main-completed-closed");

        // Saat verilince hatırlatıcı satırı görünür (ekran görüntüsü: panelin en dolu hâli)
        uiVm.NewTaskTime = "14:00";
        await Idle();
        var quickReminder = (System.Windows.FrameworkElement)win.FindName("QuickReminderPanel");
        Check(quickReminder.IsVisible && quickReminder.ActualHeight > 0, "ui: the reminder row appears in the new task panel once a time is set");
        Shot(winRoot, "main-with-time");
        uiVm.NewTaskTime = "";
        await Idle();
        Check(!quickReminder.IsVisible, "ui: the reminder row hides again without a time");

        // Saat seçici: Popup ayrı bir pencere açtığı için ekranda AÇILMAZ; içeriği sökülüp ekran dışında yerleştirilir.
        var pickerPopup = (System.Windows.Controls.Primitives.Popup)win.FindName("TimePickerPopup");
        var pickerContent = (System.Windows.FrameworkElement)pickerPopup.Child;
        pickerPopup.Child = null;
        var pickerHost = new System.Windows.Controls.Border { DataContext = uiVm, Child = pickerContent, Background = System.Windows.Media.Brushes.Black };
        pickerHost.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        pickerHost.Arrange(new System.Windows.Rect(pickerHost.DesiredSize));
        await Idle();
        var pickerButtons = FindAll<System.Windows.Controls.Button>(pickerHost);
        var hour15 = pickerButtons.FirstOrDefault(b => b.Content as string == "15" && (b.CommandParameter as string) == "15");
        hour15?.Command.Execute(hour15.CommandParameter);
        Check(pickerButtons.Count == 24 + 4 + 1 && uiVm.NewTaskTime == "15:00",
            $"ui: time picker shows 24 hours, 4 minute steps and clear; the hour button is wired ({pickerButtons.Count} buttons, time '{uiVm.NewTaskTime}')");
        Shot(pickerHost, "timepicker");
        uiVm.ClearTimeCommand.Execute(null);
        pickerHost.Child = null;
        pickerPopup.Child = pickerContent;

        // Düzenleyici en dolu hâliyle (seçili günler + 3 alt görev + hata metni) kaydırma çubuğu olmadan pencereye sığmalı:
        // varsayılan boyut %100 ve %85, ayrıca en küçük pencere (900x600) %100.
        var (startWidth, startHeight, startScale) = (win.Width, win.Height, uiVm.SelectedScaleOption);
        foreach (var (width, height, scale) in new[] { (1440.0, 860.0, 1.0), (1440.0, 860.0, 0.85), (900.0, 600.0, 1.0) })
        {
            win.Width = width;
            win.Height = height;
            uiVm.SelectedScaleOption = uiVm.ScaleOptions.First(o => o.Value == scale);
            uiVm.EditTaskCommand.Execute(uiVm.ActiveTasks[1]);
            var draft = uiVm.Editor!;
            draft.SelectedRecurrence = OptionSets.Find(OptionSets.Recurrences, Recurrence.SelectedDays);
            for (int i = draft.Subtasks.Count; i < 3; i++)
            {
                draft.Subtasks.Add(new SubTask { Title = $"Alt görev {i + 1}" });
            }

            draft.ValidationError = Localizer.Instance["Err_DaysRequired"];
            await Idle();
            var dialog = (System.Windows.FrameworkElement)win.FindName("EditorDialog");
            var bounds = dialog.TransformToAncestor(winRoot).TransformBounds(new System.Windows.Rect(dialog.RenderSize));
            bool inside = bounds.Left >= -0.5 && bounds.Top >= -0.5 && bounds.Right <= winRoot.ActualWidth + 0.5 && bounds.Bottom <= winRoot.ActualHeight + 0.5;
            int scrollBars = FindAll<System.Windows.Controls.ScrollViewer>(dialog)
                .Count(s => s.TemplatedParent is not System.Windows.Controls.TextBox && s.IsVisible
                    && s.ComputedVerticalScrollBarVisibility == System.Windows.Visibility.Visible);
            Check(inside && scrollBars == 0,
                $"ui: editor fits {width}x{height} at {scale:0.00} without scrolling (dialog {bounds.Width:0}x{bounds.Height:0} in {winRoot.ActualWidth:0}x{winRoot.ActualHeight:0}, scroll bars {scrollBars})");
            Shot(winRoot, $"editor-{width:0}x{height:0}-{scale * 100:0}");
            uiVm.CancelEditCommand.Execute(null);
        }

        (win.Width, win.Height, uiVm.SelectedScaleOption) = (startWidth, startHeight, startScale);
        await Idle();
        uiClock.Advance(TimeSpan.FromMinutes(25)); uiVm.Tick(); await Idle(); Shot(winRoot, "break");
        uiVm.SelectedCategoryFilter = uiVm.CategoryFilters.Last(); await uiVm.SaveCurrentFilterCommand.ExecuteAsync(null);
        uiVm.SetSystemHighContrast(true); await Idle(); Shot(winRoot, "highcontrast");
        uiVm.SetSystemHighContrast(false);

        // Mini pencere doğrudan (MainWindow'un ShowMini'si ekrana yerleştirip etkinleştirirdi)
        // (IsMiniMode'u değiştirmek MainWindow'un gerçek mini penceresini ekrana çıkarıp etkinleştirirdi; burada yapılmaz.)
        var mini = new MiniWindow(uiVm) { ShowActivated = false, Left = -32000, Top = -32000 };
        uiVm.MiniTasks.Refresh();
        mini.Show();
        await Idle();
        Shot((System.Windows.FrameworkElement)mini.Content, "mini");

        // Erişilebilirlik: ekran okuyucu her düğmeye bir ad okuyabilmeli (AutomationProperties.Name, metin içeriği veya ipucu).
        var unnamed = new List<string>();
        foreach (var root in new System.Windows.DependencyObject[] { win, mini })
        {
            foreach (var button in FindAll<System.Windows.Controls.Primitives.ButtonBase>(root))
            {
                // Şablonda tetikleyiciyle gizlenenler (ör. eylemi olmayan toast düğmeleri) ekran okuyucuya zaten görünmez.
                if (button.Visibility == System.Windows.Visibility.Visible && !HasAccessibleName(button))
                {
                    unnamed.Add($"{root.GetType().Name}:{button.GetType().Name} name='{button.Name}' content={button.Content?.GetType().Name ?? "null"} dc={button.DataContext?.GetType().Name}");
                }
            }
        }

        Check(unnamed.Count == 0, $"a11y: every button has an accessible name ({unnamed.Count} without)" +
            (unnamed.Count > 0 ? "\n      " + string.Join("\n      ", unnamed.Distinct().Take(40)) : string.Empty));
        Check(bindingErrors.Count == 0, $"ui: no binding errors across all tabs/panels ({bindingErrors.Count})" +
            (bindingErrors.Count > 0 ? "\n      " + string.Join("\n      ", bindingErrors.Distinct().Take(8)) : string.Empty));
        Check(winRoot.ActualWidth > 0 && win.IsLoaded, "ui: main window loaded and laid out off-screen");
        Check(deferredViews.All(d => d.IsCreated), "ui: every deferred panel is created on first use");
        Check(deferredViews.Where(d => d.ViewType != typeof(OnboardingOverlay)).All(d => d.Visibility == System.Windows.Visibility.Collapsed || d.IsOpen),
            "ui: deferred panels follow their open flag");
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingListener);
        mini.CloseForShutdown();
        win.Hide();
    }

    /// <summary>Düğmenin ekran okuyucuya verdiği ad: AutomationProperties.Name, metin içerik (ya da içindeki metin) veya ipucu.</summary>
    private static bool HasAccessibleName(System.Windows.Controls.Primitives.ButtonBase button)
    {
        static bool Has(object? o) => o switch
        {
            string s => !string.IsNullOrWhiteSpace(s),
            System.Windows.Controls.TextBlock tb => !string.IsNullOrWhiteSpace(tb.Text),
            System.Windows.Controls.Panel p => p.Children.OfType<object>().Any(Has),
            System.Windows.Controls.ContentControl cc => Has(cc.Content),
            _ => false,
        };

        return !string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(button))
            || Has(button.Content) || Has(button.ToolTip)
            || System.Windows.Automation.AutomationProperties.GetLabeledBy(button) is not null;
    }
}
