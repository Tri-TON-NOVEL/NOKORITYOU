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
        IdBox.Text = auth.Account.ClientId;
        SecretText.Text = auth.HasSecret ? "読み込み済みです。" : "まだ読み込んでいません。";
        Loaded += (_, _) => IdBox.Focus();
    }

    void Clients_Click(object s, RoutedEventArgs e) => App.OpenUrl("https://console.cloud.google.com/auth/clients");

    void Copy_Click(object s, RoutedEventArgs e)
    {
        try { Clipboard.SetText(UriBox.Text); CopyButton.Content = "コピーしました"; }
        catch (COMException) { UriBox.Focus(); UriBox.SelectAll(); } // 他のアプリがクリップボードを使用中
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        try
        {
            auth.SetClient(ClientFile.ParseId(IdBox.Text), null);
            DialogResult = true;
        }
        catch (InvalidDataException ex) { Fail(ex.Message); }
    }

    void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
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
            Fail(ex.Message);
        }
    }
}
