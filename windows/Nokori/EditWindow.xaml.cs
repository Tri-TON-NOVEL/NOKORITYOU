using System.Windows;
using Nokori.Core;

namespace Nokori;

public partial class EditWindow : Window
{
    readonly Item? item;
    readonly bool memo;
    public Item? Result { get; private set; }

    public EditWindow(Item? item, bool memo)
    {
        (this.item, this.memo) = (item, memo);
        InitializeComponent();
        Title = (memo ? "備忘録" : "予定") + (item is null ? "を追加" : "を編集");
        DatePanel.Visibility = memo ? Visibility.Collapsed : Visibility.Visible;
        DeleteButton.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        TitleBox.Text = item?.Title ?? "";
        NoteBox.Text = item?.Note.ReplaceLineEndings() ?? "";
        if (item is { IsMemo: false }) DateBox.SelectedDate = item.Date.ToDateTime(TimeOnly.MinValue);
        Loaded += (_, _) => { TitleBox.Focus(); TitleBox.CaretIndex = TitleBox.Text.Length; };
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title == "") { Fail("項目名を入力してください。", TitleBox); return; }
        if (!memo && DateBox.SelectedDate is null) { Fail("日付を選んでください。", DateBox); return; }
        var basis = item ?? new Item { Id = Guid.NewGuid().ToString(), IsMemo = memo, CreatedAt = Model.Now };
        Result = basis with
        {
            Title = title,
            Note = NoteBox.Text.Trim().ReplaceLineEndings("\n"), // Web 版と同じ改行にそろえる
            Date = memo ? default : DateOnly.FromDateTime(DateBox.SelectedDate!.Value),
        };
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
