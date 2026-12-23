using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Nokori.Core;

namespace Nokori;

public partial class EditWindow : Window
{
    readonly Item? item;
    readonly bool memo;
    DateTime? lastStart; // 開始を動かした時に、終了を同じ長さだけ動かすため
    bool ready;
    public Item? Result { get; private set; }

    public EditWindow(Item? item, bool memo, DateOnly baseDate)
    {
        (this.item, this.memo) = (item, memo);
        InitializeComponent();
        Title = (memo ? "備忘録" : "予定") + (item is null ? "を追加" : "を編集");
        DatePanel.Visibility = memo ? Visibility.Collapsed : Visibility.Visible;
        DeleteButton.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        TitleBox.Text = item?.Title ?? "";
        NoteBox.Text = item?.Note.ReplaceLineEndings() ?? "";
        var times = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}").ToList();
        (TimeBox.ItemsSource, EndTimeBox.ItemsSource) = (times, times);
        DateBox.SelectedDate = (item?.Date ?? baseDate).ToDateTime(TimeOnly.MinValue);
        EndDateBox.SelectedDate = (item?.LastDate ?? baseDate).ToDateTime(TimeOnly.MinValue);
        TimeBox.Text = item?.Time?.ToString("HH:mm") ?? "";
        EndTimeBox.Text = item?.EndTime?.ToString("HH:mm") ?? "";
        ready = true;
        AllDayBox.IsChecked = item?.Time is null;
        ApplyAllDay();
        Loaded += (_, _) => { TitleBox.Focus(); TitleBox.CaretIndex = TitleBox.Text.Length; };
    }

    bool AllDay => AllDayBox.IsChecked == true;

    /// <summary>「9:00」「900」「9」のどれでも読む</summary>
    static TimeOnly? ParseTime(string text)
    {
        var s = text.Trim().Normalize(System.Text.NormalizationForm.FormKC);
        if (s.Length is 3 or 4 && s.All(char.IsAsciiDigit)) s = s.Insert(s.Length - 2, ":");
        string[] formats = ["H:mm", "%H", "H時m分", "H時"];
        return TimeOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    }

    static DateTime? Join(DatePicker date, ComboBox time, bool allDay) =>
        date.SelectedDate is not { } d ? null : allDay ? d.Date : ParseTime(time.Text) is { } t ? d.Date + t.ToTimeSpan() : null;

    void AllDay_Changed(object s, RoutedEventArgs e) { if (ready) ApplyAllDay(); }

    void ApplyAllDay()
    {
        foreach (var x in new UIElement[] { TimeLabel, TimeBox, EndTimeLabel, EndTimeBox })
            x.Visibility = AllDay ? Visibility.Collapsed : Visibility.Visible;
        if (!AllDay && ParseTime(TimeBox.Text) is null)
        {
            // 次の30分ちょうどから30分間
            var now = DateTime.Now;
            var start = now.Date.AddMinutes((Math.Floor(now.TimeOfDay.TotalMinutes / 30) + 1) * 30);
            var end = (DateBox.SelectedDate ?? now).Date + start.TimeOfDay + TimeSpan.FromMinutes(30);
            TimeBox.Text = start.ToString("HH:mm");
            EndTimeBox.Text = end.ToString("HH:mm");
            if (EndDateBox.SelectedDate is not { } d || d <= DateBox.SelectedDate) EndDateBox.SelectedDate = end.Date;
        }
        lastStart = Join(DateBox, TimeBox, AllDay);
    }

    void Start_Changed(object? s, SelectionChangedEventArgs e) => StartMoved();
    void Time_Left(object s, KeyboardFocusChangedEventArgs e) => StartMoved();
    void Time_Picked(object s, SelectionChangedEventArgs e) => Dispatcher.BeginInvoke(StartMoved); // 文字に反映された後で読む

    void StartMoved()
    {
        if (!ready || Join(DateBox, TimeBox, AllDay) is not { } start || start == lastStart) return;
        if (lastStart is { } last && Join(EndDateBox, EndTimeBox, AllDay) is { } end)
        {
            end += start - last;
            EndDateBox.SelectedDate = end.Date;
            if (!AllDay) EndTimeBox.Text = end.ToString("HH:mm");
        }
        lastStart = start;
    }

    /// <summary>日付欄は、欄を離れるまで入力した文字を反映しない。保存の前に確定させる</summary>
    static bool Commit(DatePicker box)
    {
        if (!DateTime.TryParse(box.Text, out var d)) return false;
        if (box.SelectedDate != d.Date) box.SelectedDate = d.Date;
        return true;
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title == "") { Fail("項目名を入力してください。", TitleBox); return; }
        var basis = item ?? new Item { Id = Guid.NewGuid().ToString(), IsMemo = memo, CreatedAt = Model.Now };
        basis = basis with { Title = title, Note = NoteBox.Text.Trim().ReplaceLineEndings("\n") }; // Web 版と同じ改行にそろえる
        if (!memo)
        {
            // 終了を先に確定する。開始を動かすと、終了も同じだけ動くため
            var endEdited = EndDateBox.SelectedDate is not { } shownEnd || !DateTime.TryParse(EndDateBox.Text, out var typed) || typed.Date != shownEnd;
            if (!Commit(EndDateBox)) { Fail("終了日を選んでください。", EndDateBox); return; }
            var typedEnd = EndDateBox.SelectedDate;
            if (!Commit(DateBox)) { Fail("開始日を選んでください。", DateBox); return; }
            StartMoved();
            if (endEdited) EndDateBox.SelectedDate = typedEnd;
            if (Join(DateBox, TimeBox, AllDay) is not { } start) { Fail("開始時刻を「9:00」の形で入力してください。", TimeBox); return; }
            if (Join(EndDateBox, EndTimeBox, AllDay) is not { } end) { Fail("終了時刻を「9:00」の形で入力してください。", EndTimeBox); return; }
            if (end < start) { Fail("終了は開始より後にしてください。", EndDateBox); return; }
            basis = basis with
            {
                Date = DateOnly.FromDateTime(start),
                EndDate = end.Date > start.Date ? DateOnly.FromDateTime(end) : null,
                Time = AllDay ? null : TimeOnly.FromDateTime(start),
                EndTime = AllDay ? null : TimeOnly.FromDateTime(end),
            };
        }
        Result = basis;
        DialogResult = true;
    }

    void Fail(string message, UIElement focus)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        focus.Focus();
    }

    void Delete_Click(object s, RoutedEventArgs e)
    {
        Result = item! with { Deleted = true };
        DialogResult = true;
    }
}
