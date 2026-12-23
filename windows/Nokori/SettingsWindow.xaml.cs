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
        IdBox.Text = auth.Account.ClientId;
        Loaded += (_, _) => IdBox.Focus();
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        try
        {
            auth.SetClient(ClientFile.ParseId(IdBox.Text));
            DialogResult = true;
        }
        catch (InvalidDataException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
