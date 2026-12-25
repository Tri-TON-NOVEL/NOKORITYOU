using System.Windows;

using Nokori.Core;

namespace Nokori;

public partial class SettingsWindow : Window
{
    readonly Store store;

    public SettingsWindow(Store store)
    {
        this.store = store;
        var auth = store.Auth;
        InitializeComponent();
        (UserBox.ItemsSource, UserBox.Text) = (store.Users, auth.Account.User);
        // シークレットがない時に残っているのは、以前の方式で使った Web 用のID。ここでは使えない
        if (auth.IsConfigured) (IdBox.Text, SecretBox.Password) = (auth.Account.ClientId, auth.Account.ClientSecret);
        if (auth.Account.Key != "") PasswordLabel.Content = "パスワード（入力済み。同じユーザーなら空のままでよい）";
        ChangePanel.Visibility = auth.Account.Key != "" && auth.HasLogin ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => UserBox.Focus();
    }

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
