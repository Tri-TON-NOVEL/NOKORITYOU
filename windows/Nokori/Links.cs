using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Nokori.Core;

namespace Nokori;

/// <summary>文章の中のURLをリンクにして表示する。Text の代わりに local:Links.Text を使う</summary>
public static class Links
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Links), new("", (d, _) => Render((TextBlock)d)));
    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);

    static void Render(TextBlock block)
    {
        var text = GetText(block) ?? "";
        var parts = Model.LinkParts(text);
        // 複数選択中は、行のどこを押しても選択の切り替えになる
        if (block.DataContext is Row { Picking: true } || parts.All(p => p.Url is null))
        {
            block.Text = text;
            return;
        }
        block.Inlines.Clear();
        foreach (var (s, url) in parts) block.Inlines.Add(url is null ? new Run(s) : Link(s, url, block));
    }

    /// <summary>色は周りの文字と同じにする（行に色がついていても読めるように）</summary>
    public static Hyperlink Link(string text, string url, TextBlock block)
    {
        var link = new Hyperlink(new Run(text)) { ToolTip = url };
        link.SetBinding(TextElement.ForegroundProperty, new System.Windows.Data.Binding(nameof(block.Foreground)) { Source = block });
        link.Click += (_, e) => { e.Handled = true; App.OpenUrl(url); };
        return link;
    }
}

/// <summary>入力欄の中ではリンクを押せないので、入っているURLを欄の下に並べる</summary>
public sealed class LinkList : ScrollViewer
{
    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(string), typeof(LinkList), new("", (d, _) => ((LinkList)d).Render()));
    public string Source { get => (string)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    readonly StackPanel rows = new();

    public LinkList()
    {
        (Content, MaxHeight, Margin, Focusable) = (rows, 78, new(0, 4, 0, 0), false);
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Visibility = Visibility.Collapsed;
    }

    void Render()
    {
        rows.Children.Clear();
        foreach (var url in Model.LinkParts(Source ?? "").Select(p => p.Url).OfType<string>().Distinct())
        {
            var block = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(2, 3, 2, 3) };
            block.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            block.Inlines.Add(Links.Link(url, url, block));
            rows.Children.Add(block);
        }
        Visibility = rows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
