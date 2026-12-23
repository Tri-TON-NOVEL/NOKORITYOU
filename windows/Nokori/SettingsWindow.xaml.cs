using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using Nokori.Core;

namespace Nokori;

public partial class SettingsWindow : Window
{
    readonly Auth auth;

    public SettingsWindow(Auth auth)
    {
        this.auth = auth;
        InitializeComponent();
        UriBox.Text = Auth.RedirectUri;
        CurrentText.Text = auth.IsConfigured ? $"登録済み：{auth.Account.ClientId}" : "まだ登録していません。";
    }

    void Clients_Click(object s, RoutedEventArgs e) => App.OpenUrl("https://console.cloud.google.com/auth/clients");

    void Copy_Click(object s, RoutedEventArgs e)
    {
        try { Clipboard.SetText(UriBox.Text); CopyButton.Content = "コピーしました"; }
        catch (COMException) { UriBox.Focus(); UriBox.SelectAll(); } // 他のアプリがクリップボードを使用中
    }

    void Pick_Click(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "JSON ファイル|*.json", Title = "Googleからダウンロードした JSON ファイルを選ぶ" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var (id, secret) = ClientFile.Parse(File.ReadAllText(d.FileName));
            auth.SetClient(id, secret);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
