using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Nokori.Core;

namespace Nokori;

/// <summary>会社休日・有休と、祝日CSVの取り込み。変えるたびに保存する</summary>
public partial class WorkWindow : Window
{
    const string Week = "日月火水木金土";
    readonly Store store;
    readonly List<Button> cells = [];
    DateOnly month;

    public WorkWindow(Store store, DateOnly baseDate)
    {
        this.store = store;
        month = new(baseDate.Year, baseDate.Month, 1);
        InitializeComponent();
        foreach (var w in Week)
            HeadGrid.Children.Add(new TextBlock { Text = w.ToString(), TextAlignment = TextAlignment.Center, Style = (Style)FindResource("Sub") });
        for (var i = 0; i < 42; i++)
        {
            var b = new Button
            {
                Height = 50, Margin = new(2), Padding = new(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            b.Click += (s, _) => Toggle((DateOnly)((Button)s).Tag);
            cells.Add(b);
            DayGrid.Children.Add(b);
        }
        store.Changed += Render;
        Closed += (_, _) => store.Changed -= Render;
        Render();
    }

    void Csv_Click(object s, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "内閣府の公式CSVを選択", Filter = "祝日CSV|*.csv" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(picker.FileName).Length > 1000000) throw new InvalidDataException("1MB以下の公式CSVを選んでください。");
            var years = WorkDays.ParseHolidayCsv(File.ReadAllText(picker.FileName, System.Text.Encoding.Latin1));
            store.Put(years);
            MessageBox.Show(this, $"{string.Join("、", years.Select(y => y.Days[0].Year))}年の祝日を取り込みました。", "のこり帳");
        }
        catch (Exception x) when (x is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, x.Message, "のこり帳", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void Toggle(DateOnly d)
    {
        var kind = PaidKind.IsChecked == true ? "paid" : "company";
        var same = new WorkDays(store.Items).Mark(d) == kind;
        store.Put(new Item { Id = WorkDays.DayoffId(d), Type = "dayoff", Date = d, Kind = kind, Deleted = same });
    }

    void Prev_Click(object s, RoutedEventArgs e) { month = month.AddMonths(-1); Render(); }
    void Next_Click(object s, RoutedEventArgs e) { month = month.AddMonths(1); Render(); }

    void Render()
    {
        var cal = new WorkDays(store.Items);
        MonthText.Text = $"{month.Year}年{month.Month}月";
        var (offset, length, count) = ((int)month.DayOfWeek, DateTime.DaysInMonth(month.Year, month.Month), 0);
        for (var i = 0; i < cells.Count; i++)
        {
            var b = cells[i];
            var n = i - offset;
            b.Visibility = n >= 0 && n < length ? Visibility.Visible : n < length || (offset + length - 1) / 7 >= i / 7 ? Visibility.Hidden : Visibility.Collapsed;
            if (n < 0 || n >= length) continue;
            var d = month.AddDays(n);
            var (mark, on) = (cal.Mark(d), cal.IsBusiness(d));
            if (on) count++;
            var label = mark switch { "company" => "会社休日", "paid" => "有休", _ => cal.Holiday(d) ?? "" };
            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = d.Day.ToString(), TextAlignment = TextAlignment.Center, FontWeight = mark is null ? FontWeights.Normal : FontWeights.Bold,
                TextDecorations = d == DateOnly.FromDateTime(DateTime.Now) ? TextDecorations.Underline : null,
            });
            text.Children.Add(new TextBlock { Text = label, FontSize = 11, MaxWidth = 68, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center });
            b.Content = text;
            b.Tag = d;
            b.ToolTip = label == "" ? null : label;
            b.BorderThickness = new(mark is null ? 1 : 2);
            if (on) b.ClearValue(ForegroundProperty); else b.SetResourceReference(ForegroundProperty, "SystemFillColorCriticalBrush");
            if (on) b.ClearValue(BackgroundProperty); else b.SetResourceReference(BackgroundProperty, "SystemFillColorCriticalBackgroundBrush");
            if (mark is null) b.ClearValue(BorderBrushProperty);
            else b.SetResourceReference(BorderBrushProperty, on ? "AccentFillColorDefaultBrush" : "SystemFillColorCriticalBrush");
            AutomationProperties.SetName(b, $"{d.Month}月{d.Day}日 {Week[(int)d.DayOfWeek]}曜 {(label != "" ? label : on ? "平日" : "休み")}");
        }
        SumText.Text = $"土日祝と休みを除くと{count}日です。色のついた日は休みです。";
    }
}
