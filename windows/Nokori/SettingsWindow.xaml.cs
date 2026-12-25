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
        Loaded += (_, _) => UserBox.Focus();
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var (user, id, secret) = (ClientFile.ParseUser(UserBox.Text), ClientFile.ParseId(IdBox.Text), ClientFile.ParseSecret(SecretBox.Password));
            store.Auth.SetClient(id, secret);
            store.SetUser(user);
            DialogResult = true;
        }
        catch (InvalidDataException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
