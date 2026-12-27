using System.Windows;
using System.Windows.Controls;
using Nokori.Core;

namespace Nokori;

public partial class SettingsWindow : Window
{
    readonly Store store;
    readonly DateOnly baseDate;

    /// <param name="baseDate">会社休日・有休のカレンダーを開く月</param>
    public SettingsWindow(Store store, DateOnly baseDate)
    {
        (this.store, this.baseDate) = (store, baseDate);
        var auth = store.Auth;
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        PaceBox.ItemsSource = new[] { 0, 0.5, 1, 2, 3, 4, 5 };
        ShowPrefs();
        store.Changed += ShowPrefs;
        Closed += (_, _) => store.Changed -= ShowPrefs;
        (UserBox.ItemsSource, UserBox.Text) = (store.Users, auth.Account.User);
        // シークレットがない時に残っているのは、以前の方式で使った Web 用のID。ここでは使えない
        if (auth.IsConfigured) (IdBox.Text, SecretBox.Password) = (auth.Account.ClientId, auth.Account.ClientSecret);
        if (auth.Account.Key != "") PasswordLabel.Content = "パスワード（入力済み。同じユーザーなら空のままでよい）";
        ChangePanel.Visibility = auth.Account.Key != "" && auth.HasLogin ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => UserBox.Focus();
    }

    // ---- 日数の数え方。変えるたびに保存する ----

    Item Prefs => new WorkDays(store.Items).Prefs;
    void ShowPrefs()
    {
        var prefs = Prefs;
        PaceBox.SelectedItem = PaceBox.Items.OfType<double>().MinBy(p => Math.Abs(p - prefs.Pace));
        IncludeBox.IsChecked = prefs.Include;
    }
    void Pace_Changed(object s, SelectionChangedEventArgs e)
    {
        // 保存内容を表示した時にも呼ばれるので、変わった時だけ保存する
        if (PaceBox.SelectedItem is double pace && pace != Prefs.Pace) store.Put(Prefs with { Pace = pace });
    }
    void Include_Changed(object s, RoutedEventArgs e)
    {
        var include = IncludeBox.IsChecked == true;
        if (include != Prefs.Include) store.Put(Prefs with { Include = include });
    }
    void Work_Click(object s, RoutedEventArgs e) => new WorkWindow(store, baseDate) { Owner = this }.ShowDialog();

    void Backup_Click(object s, RoutedEventArgs e) => new BackupWindow(store) { Owner = this }.ShowDialog();

    // ---- ユーザーと連携 ----

    void Change_Click(object s, RoutedEventArgs e)
    {
        if (new PasswordWindow($"「{store.Auth.Account.User}」の新しいパスワードを決めます。", store.ChangePasswordAsync) { Owner = this }.ShowDialog() == true)
            MessageBox.Show(this, "パスワードを変えました。", "のこり帳");
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var (user, id, secret) = (ClientFile.ParseUser(UserBox.Text), ClientFile.ParseId(IdBox.Text), ClientFile.ParseSecret(SecretBox.Password));
            // 同じ名前で入力済みなら、パスワードは空のままでよい
            if (PasswordBox.Password != "" || user != store.Auth.Account.User || store.Auth.Account.Key == "") ClientFile.ParsePassword(PasswordBox.Password);
            if (PasswordBox.Password != PasswordBox2.Password) throw new InvalidDataException("2つのパスワードが違います。");
            store.SetUser(user, PasswordBox.Password);
            store.Auth.SetClient(id, secret);
            DialogResult = true;
        }
        catch (InvalidDataException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
