using System.Windows;

namespace Nokori;

/// <summary>起動時に他の端末の更新が見つかった時、取り込むか尋ねる</summary>
public partial class UpdateWindow : Window
{
    public UpdateWindow(int count)
    {
        InitializeComponent();
        MessageText.Text = $"他の端末で{count}件の更新があります。このPCに反映しますか？";
    }

    void Yes_Click(object s, RoutedEventArgs e) => DialogResult = true;
}
