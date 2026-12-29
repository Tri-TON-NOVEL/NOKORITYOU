using System.Windows;

namespace Nokori;

/// <summary>目標を1行に1つずつ書く</summary>
public partial class GoalsWindow : Window
{
    public string Result { get; private set; } = "";

    public GoalsWindow(string text)
    {
        InitializeComponent();
        GoalsBox.Text = text.Replace("\n", "\r\n");
        GoalsBox.CaretIndex = GoalsBox.Text.Length;
        GoalsBox.Focus();
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        Result = GoalsBox.Text.ReplaceLineEndings("\n").Trim(); // 改行の形は Web 版に合わせる
        DialogResult = true;
    }
}
