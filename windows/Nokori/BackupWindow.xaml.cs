using System.Windows;
using System.Windows.Controls;
using Nokori.Core;

namespace Nokori;

/// <summary>一覧の1行。Changes は、戻すと変わる項目の数</summary>
public sealed record BackupRow(Backup Backup, int Changes)
{
    int Count(Func<Item, bool> type) => Backup.Items.Count(i => !i.Deleted && type(i));
    public string When => Backup.Time.ToString("yyyy年M月d日 H:mm:ss");
    public string Summary => $"予定{Count(i => i.IsSchedule)}件・備忘録{Count(i => i.IsMemo)}件　{(Changes > 0 ? $"今と違うところ{Changes}件" : "今と同じ内容")}";
    public override string ToString() => $"{When} {Summary}"; // 読み上げ用
}

/// <summary>バックアップを選んで、その内容に戻す</summary>
public partial class BackupWindow : Window
{
    readonly Store store;

    public BackupWindow(Store store)
    {
        this.store = store;
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    async Task LoadAsync()
    {
        Show("読み込み中…");
        try
        {
            var list = await store.ListBackupsAsync();
            List.ItemsSource = list.Select(b => new BackupRow(b, Model.RestoreChanges(store.Items, b.Items).Length)).ToList();
            Show(list.Count == 0 ? "バックアップはまだありません。次に保存した時から作ります。" : "");
        }
        catch (InvalidDataException e) { Show(e.Message); }
        List.Visibility = List.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Show(string text)
    {
        MessageText.Text = text;
        MessageText.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    void List_Changed(object s, SelectionChangedEventArgs e) => RestoreButton.IsEnabled = List.SelectedItem is BackupRow { Changes: > 0 };

    void Restore_Click(object s, RoutedEventArgs e)
    {
        if (List.SelectedItem is not BackupRow row) return;
        if (MessageBox.Show(this, $"{row.When} のバックアップに戻しますか？\n\nその後の追加・変更・削除は取り消され、他の端末にも反映されます。今の内容もバックアップに残ります。",
            "のこり帳", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try { store.Restore(row.Backup); }
        catch (InvalidDataException ex) { Show(ex.Message); return; }
        MessageBox.Show(this, "バックアップの内容に戻しました。", "のこり帳");
        DialogResult = true;
    }
}
