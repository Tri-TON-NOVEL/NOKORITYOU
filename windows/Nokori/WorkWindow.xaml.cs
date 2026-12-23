using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Nokori.Core;

namespace Nokori;

/// <summary>出社する曜日と、日ごとの休みの設定。変えるたびに保存する</summary>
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
        foreach (var d in new[] { 1, 2, 3, 4, 5, 6, 0 })
        {
            var box = new CheckBox { Content = Week[d].ToString(), Tag = d, MinWidth = 0, Margin = new(0, 0, 16, 0) };
            box.Click += Work_Changed;
            WeekPanel.Children.Add(box);
        }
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

    void Work_Changed(object s, RoutedEventArgs e)
    {
        var days = WeekPanel.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Sum(b => 1 << (int)b.Tag);
        store.Put(WorkDays.Default with { Weekdays = days, Holidays = HolidayBox.IsChecked == true });
    }

    void Toggle(DateOnly d)
    {
        var kind = PaidKind.IsChecked == true ? "paid" : WorkKind.IsChecked == true ? "work" : "company";
        var same = new WorkDays(store.Items).Mark(d) == kind;
        store.Put(new Item { Id = WorkDays.DayoffId(d), Type = "dayoff", Date = d, Kind = kind, Deleted = same });
    }

    void Prev_Click(object s, RoutedEventArgs e) { month = month.AddMonths(-1); Render(); }
    void Next_Click(object s, RoutedEventArgs e) { month = month.AddMonths(1); Render(); }

    void Render()
    {
        var cal = new WorkDays(store.Items);
        var week = 0;
        foreach (var b in WeekPanel.Children.OfType<CheckBox>())
        {
            b.IsChecked = (cal.Work.Weekdays >> (int)b.Tag & 1) == 1;
            if (b.IsChecked == true) week++;
        }
        WeekText.Text = $"出社する曜日（週{week}日）";
        HolidayBox.IsChecked = cal.Work.Holidays;
        MonthText.Text = $"{month.Year}年{month.Month}月";
        var (offset, length, count) = ((int)month.DayOfWeek, DateTime.DaysInMonth(month.Year, month.Month), 0);
        for (var i = 0; i < cells.Count; i++)
        {
            var b = cells[i];
            var n = i - offset;
            b.Visibility = n >= 0 && n < length ? Visibility.Visible : n < length || (offset + length - 1) / 7 >= i / 7 ? Visibility.Hidden : Visibility.Collapsed;
            if (n < 0 || n >= length) continue;
            var d = month.AddDays(n);
            var (mark, on) = (cal.Mark(d), cal.IsWork(d));
            if (on) count++;
            var label = mark switch { "company" => "会社休日", "paid" => "有休", "work" => "出社", _ => cal.Holiday(d) ?? "" };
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
            AutomationProperties.SetName(b, $"{d.Month}月{d.Day}日 {Week[(int)d.DayOfWeek]}曜 {(label != "" ? label : on ? "出社" : "休み")}");
        }
        SumText.Text = $"この月の出社は{count}日です。色のついた日は休みです。";
    }
}
