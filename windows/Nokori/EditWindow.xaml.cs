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
    readonly List<StageRow> stages = [];
    public Item? Result { get; private set; }

    public EditWindow(Item? item, bool memo, DateOnly baseDate)
    {
        (this.item, this.memo) = (item, memo);
        InitializeComponent();
        Title = (memo ? "備忘録" : "予定") + (item is null ? "を追加" : "を編集");
        DatePanel.Visibility = memo ? Visibility.Collapsed : Visibility.Visible;
        DuePanel.Visibility = memo ? Visibility.Visible : Visibility.Collapsed;
        DueBox.SelectedDate = item?.Due?.ToDateTime(TimeOnly.MinValue);
        DeleteButton.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        TitleBox.Text = item?.Title ?? "";
        NoteBox.Text = item?.Note.ReplaceLineEndings() ?? "";
        TimeBox.ItemsSource = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}").ToList();
        DateBox.SelectedDate = (item?.Date ?? baseDate).ToDateTime(TimeOnly.MinValue);
        TimeBox.Text = item?.Time?.ToString("HH:mm") ?? "";
        AllDayBox.IsChecked = item?.Time is null;
        ApplyAllDay();
        StageBox.Visibility = DatePanel.Visibility;
        StageBox.IsExpanded = item?.Stages is not null;
        Stage[] initial = [new(false, 7, false, true, "#ffe0b2"), new(false, 1, false, true, "#ffe0b2"), new(false, 3, true, true, "#ffe0b2")];
        for (var i = 0; i < initial.Length; i++)
        {
            stages.Add(new(this, i + 1, item?.Stages?.ElementAtOrDefault(i) ?? initial[i]));
            StageRows.Children.Add(stages[i].Panel);
        }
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

    void AllDay_Changed(object s, RoutedEventArgs e) => ApplyAllDay();

    void ApplyAllDay()
    {
        TimeLabel.Visibility = TimeBox.Visibility = AllDay ? Visibility.Collapsed : Visibility.Visible;
        if (AllDay || ParseTime(TimeBox.Text) is not null) return;
        // 次の30分ちょうど
        var now = DateTime.Now;
        TimeBox.Text = now.Date.AddMinutes((Math.Floor(now.TimeOfDay.TotalMinutes / 30) + 1) * 30).ToString("HH:mm");
    }

    /// <summary>期日前の表示の1段階分の入力欄</summary>
    sealed class StageRow
    {
        readonly CheckBox on;
        readonly ComboBox unit, where;
        readonly Button pick;
        string color;
        public TextBox Amount { get; }
        public DockPanel Panel { get; } = new() { Margin = new(0, 8, 0, 0), LastChildFill = false };

        public StageRow(Window owner, int number, Stage s)
        {
            T Add<T>(T control, string name) where T : Control
            {
                System.Windows.Automation.AutomationProperties.SetName(control, $"段階{number}{name}");
                control.Margin = new(0, 0, 8, 0);
                Panel.Children.Add(control);
                return control;
            }
            color = s.Color;
            on = Add(new CheckBox { Content = $"段階{number}", IsChecked = s.On, MinWidth = 84 }, "");
            Amount = Add(new TextBox { Text = s.Amount.ToString(CultureInfo.InvariantCulture), Width = 72 }, "の数");
            unit = Add(new ComboBox { ItemsSource = new[] { "日前", "時間前" }, SelectedIndex = s.Hours ? 1 : 0, Width = 100 }, "の単位");
            where = Add(new ComboBox { ItemsSource = new[] { "背景の色", "文字の色" }, SelectedIndex = s.Background ? 0 : 1, Width = 118 }, "の色の付け方");
            pick = Add(new Button { Width = 60, Height = 32, ToolTip = "色を選ぶ" }, "の色");
            pick.Click += (_, _) => { color = ColorPicker.Show(owner, color) ?? color; Paint(); };
            Paint();
        }

        void Paint() => pick.Content = new System.Windows.Shapes.Rectangle
        {
            Width = 30, Height = 14, RadiusX = 2, RadiusY = 2,
            Fill = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color)),
        };

        /// <summary>数が正しくなければ null</summary>
        public Stage? Read() =>
            double.TryParse(Amount.Text.Normalize(System.Text.NormalizationForm.FormKC), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var n) && n <= 100000
                ? new(on.IsChecked == true, n, unit.SelectedIndex == 1, where.SelectedIndex == 0, color) : null;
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
        if (memo)
        {
            var empty = string.IsNullOrWhiteSpace(DueBox.Text);
            if (!empty && !Commit(DueBox)) { Fail("日にちを「2026/1/31」の形で入力してください。", DueBox); return; }
            basis = basis with { Due = empty ? null : DateOnly.FromDateTime(DueBox.SelectedDate!.Value) };
        }
        else
        {
            if (!Commit(DateBox)) { Fail("締め切り日を選んでください。", DateBox); return; }
            var time = AllDay ? null : ParseTime(TimeBox.Text);
            if (!AllDay && time is null) { Fail("時刻を「9:00」の形で入力してください。", TimeBox); return; }
            var read = stages.Select(r => r.Read()).ToList();
            void StageFail(string message, int i) { StageBox.IsExpanded = true; Fail(message, stages[i].Amount); }
            if (read.IndexOf(null) is >= 0 and var bad) { StageFail($"段階{bad + 1}の数を、0〜100000で入力してください。", bad); return; }
            var used = read.OfType<Stage>().Where(x => x.On).Select(x => x.Limit).ToList();
            if (used.Distinct().Count() != used.Count) { StageFail("同じ長さの段階があります。違う長さにしてください。", 0); return; }
            basis = basis with
            {
                Date = DateOnly.FromDateTime(DateBox.SelectedDate!.Value), Time = time, Stages = Item.CleanStages(read.OfType<Stage>()),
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
