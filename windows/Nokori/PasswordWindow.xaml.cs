using System.Windows;
using Nokori.Core;

namespace Nokori;

/// <summary>新しいパスワードの確認（もう一度だけ入力）と、パスワードの変更・初期化（2回入力）</summary>
public partial class PasswordWindow : Window
{
    readonly Func<string, Task>? change;

    /// <param name="change">変更・初期化の時の保存処理。null なら確認だけで、入力は Password で受け取る</param>
    public PasswordWindow(string message, Func<string, Task>? change = null)
    {
        this.change = change;
        InitializeComponent();
        MessageText.Text = message;
        if (change is null) FirstPanel.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => (change is null ? SecondBox : FirstBox).Focus();
    }

    public string Password => SecondBox.Password;

    async void Ok_Click(object s, RoutedEventArgs e)
    {
        if (change is null) { DialogResult = true; return; }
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
