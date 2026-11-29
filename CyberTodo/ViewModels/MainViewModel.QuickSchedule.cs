using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CyberTodo.Services;

namespace CyberTodo.ViewModels;

public sealed partial class MainViewModel
{
    // ───────── Hızlı ekleme: "ne zaman" çipleri ve saat seçici ─────────

    public IReadOnlyList<LocalizedOption<QuickWhen>> WhenOptions => OptionSets.QuickWhens;

    /// <summary>Saat seçicideki saatler ("00".."23").</summary>
    public IReadOnlyList<string> HourOptions { get; } =
        [.. Enumerable.Range(0, 24).Select(static h => h.ToString("00", CultureInfo.InvariantCulture))];

    public IReadOnlyList<string> MinuteOptions { get; } = ["00", "15", "30", "45"];

    [ObservableProperty]
    private LocalizedOption<QuickWhen> _selectedWhenOption = OptionSets.QuickWhens[0];

    /// <summary>Elle yazılan ya da seçiciden gelen saat ("14:30"; yalnız "14" de olur). Boş = saat yok.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTaskCommand))]
    private string _newTaskTime = string.Empty;

    [ObservableProperty]
    private bool _isTimePickerOpen;

    public IReadOnlyList<LocalizedOption<int?>> ReminderOptions => OptionSets.Reminders;

    /// <summary>Saat verilen yeni görevin hatırlatıcısı. Varsayılan "zamanında": saat veren kullanıcı haber bekler.</summary>
    [ObservableProperty]
    private LocalizedOption<int?> _selectedQuickReminder = DefaultQuickReminder;

    /// <summary>Hatırlatıcı seçimi yalnızca saat verildiğinde (kutudan ya da satırdaki "@14:00") gösterilir.</summary>
    [ObservableProperty]
    private bool _showQuickReminder;

    private static LocalizedOption<int?> DefaultQuickReminder => OptionSets.Find(OptionSets.Reminders, 0);

    partial void OnSelectedQuickReminderChanged(LocalizedOption<int?> value) => UpdateQuickAddPreview();

    partial void OnSelectedWhenOptionChanged(LocalizedOption<QuickWhen> value) => UpdateQuickAddPreview();

    partial void OnNewTaskTimeChanged(string value) => UpdateQuickAddPreview();

    /// <summary>Satırdaki komutlar + panel seçimi. Saat kutusu geçersizse false (ekleme engellenir).</summary>
    private bool TryParseQuickAdd(out QuickAddResult result)
    {
        bool timeOk = TryReadPickedTime(NewTaskTime, out var picked);
        result = QuickAddParser.Parse(NewTaskTitle, Today, SelectedWhenOption?.Value ?? QuickWhen.None, picked);
        return timeOk;
    }

    private static bool TryReadPickedTime(string text, out TimeOnly? time)
    {
        time = null;
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int hour) && hour is >= 0 and <= 23)
        {
            time = new TimeOnly(hour, 0);
            return true;
        }

        if (InputParsing.TryParseTime(trimmed, out var parsed))
        {
            time = parsed;
            return true;
        }

        return false;
    }

    private void ResetQuickSchedule()
    {
        SelectedWhenOption = OptionSets.QuickWhens[0];
        NewTaskTime = string.Empty;
        SelectedQuickReminder = DefaultQuickReminder;
        IsTimePickerOpen = false;
    }

    [RelayCommand]
    private void ToggleTimePicker() => IsTimePickerOpen = !IsTimePickerOpen;

    /// <summary>Saat seçilir, dakika korunur; seçici dakika için açık kalır.</summary>
    [RelayCommand]
    private void PickHour(string? hour)
    {
        if (int.TryParse(hour, NumberStyles.None, CultureInfo.InvariantCulture, out int h) && h is >= 0 and <= 23)
        {
            int minute = TryReadPickedTime(NewTaskTime, out var current) && current is { } time ? time.Minute : 0;
            NewTaskTime = FormatClock(h, minute);
        }
    }

    /// <summary>Dakika seçilir ve seçici kapanır. Henüz saat yoksa sıradaki tam saat alınır.</summary>
    [RelayCommand]
    private void PickMinute(string? minute)
    {
        if (int.TryParse(minute, NumberStyles.None, CultureInfo.InvariantCulture, out int m) && m is >= 0 and <= 59)
        {
            int hour = TryReadPickedTime(NewTaskTime, out var current) && current is { } time ? time.Hour : (Now.Hour + 1) % 24;
            NewTaskTime = FormatClock(hour, m);
            IsTimePickerOpen = false;
        }
    }

    [RelayCommand]
    private void ClearTime()
    {
        NewTaskTime = string.Empty;
        IsTimePickerOpen = false;
    }

    private static string FormatClock(int hour, int minute) => string.Create(CultureInfo.InvariantCulture, $"{hour:00}:{minute:00}");
}
