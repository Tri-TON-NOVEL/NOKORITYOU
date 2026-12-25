using System.Windows;
using Nokori.Core;

namespace Nokori;

/// <summary>パスワードの変更・初期化</summary>
public partial class PasswordWindow : Window
{
    readonly Func<string, Task> change;

    /// <param name="change">新しいパスワードを受け取って保存する処理</param>
    public PasswordWindow(string message, Func<string, Task> change)
    {
        this.change = change;
        InitializeComponent();
        MessageText.Text = message;
        Loaded += (_, _) => FirstBox.Focus();
    }

    async void Ok_Click(object s, RoutedEventArgs e)
    {

        OkButton.IsEnabled = false;
        try
        {
            ClientFile.ParsePassword(FirstBox.Password);
            if (FirstBox.Password != SecondBox.Password) throw new InvalidDataException("2つのパスワードが違います。");
            await change(FirstBox.Password);
            if (IsVisible) DialogResult = true;
        }
        catch (InvalidDataException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
        finally { OkButton.IsEnabled = true; }
    }
}
