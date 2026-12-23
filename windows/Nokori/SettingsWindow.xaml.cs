using System.Windows;
using Nokori.Core;

namespace Nokori;

public partial class SettingsWindow : Window
{
    readonly Auth auth;

    public SettingsWindow(Auth auth)
    {
        this.auth = auth;
        InitializeComponent();
        // シークレットがない時に残っているのは、以前の方式で使った Web 用のID。ここでは使えない
        if (auth.IsConfigured) (IdBox.Text, SecretBox.Password) = (auth.Account.ClientId, auth.Account.ClientSecret);
        Loaded += (_, _) => IdBox.Focus();
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        try
        {
            auth.SetClient(ClientFile.ParseId(IdBox.Text), ClientFile.ParseSecret(SecretBox.Password));
            DialogResult = true;
        }
        catch (InvalidDataException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
