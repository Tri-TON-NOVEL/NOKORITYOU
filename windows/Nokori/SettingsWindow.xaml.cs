using System.Windows;
using System.Windows.Controls;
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
        if (auth.Account.Key != "") PasswordLabel.Content = "パスワード（入力済み。同じユーザーなら空のままでよい）";
        ShowMembers();
        Loaded += (_, _) => UserBox.Focus();
    }

    /// <summary>自分のパスワードの変更と、管理者による他の人の初期化</summary>
    void ShowMembers()
    {
        var (me, admin) = (store.Auth.Account.User, store.Admin);
        if (me == "" || admin == "" || store.Auth.Account.Key == "" || !store.Auth.HasLogin)
        {
            MemberBox.Visibility = Visibility.Collapsed;
            return;
        }
        MemberHint.Text = me == admin
            ? "あなたは管理者です。パスワードを忘れた人の代わりに、新しいパスワードを付けられます。データは残ります。"
            : $"パスワードを忘れた時は、管理者の「{admin}」さんが初期化できます。";
        foreach (var user in me == admin ? store.Users.Where(u => u != me).Prepend(me) : [me])
        {
            var b = new Button { Content = user == me ? "変更" : "初期化", Style = (Style)FindResource("Plain") };
            System.Windows.Automation.AutomationProperties.SetName(b, $"{user}のパスワードを{b.Content}");
            b.Click += (_, _) =>
            {
                var message = $"「{user}」の新しいパスワードを決めます。{(user == me ? "" : "決めたパスワードを本人に伝えてください。")}";
                if (new PasswordWindow(message, p => store.ChangePasswordAsync(user, p)) { Owner = this }.ShowDialog() == true)
                    MessageBox.Show(this, $"「{user}」のパスワードを変えました。", "のこり帳");
            };
            DockPanel.SetDock(b, Dock.Right);
            var row = new DockPanel { Margin = new(0, 6, 0, 0) };
            row.Children.Add(b);
            row.Children.Add(new TextBlock
            {
                Text = user + (user == admin ? "（管理者）" : ""), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            MemberList.Children.Add(row);
        }
    }

    void Save_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var (user, id, secret) = (ClientFile.ParseUser(UserBox.Text), ClientFile.ParseId(IdBox.Text), ClientFile.ParseSecret(SecretBox.Password));
            // 同じ名前で入力済みなら、パスワードは空のままでよい
            if (PasswordBox.Password != "" || user != store.Auth.Account.User || store.Auth.Account.Key == "") ClientFile.ParsePassword(PasswordBox.Password);
            if (PasswordBox.Password != PasswordBox2.Password) throw new InvalidDataException("2つのパスワードが違います。");
            store.SetUser(user, PasswordBox.Password);
            store.Auth.SetClient(id, secret);
            DialogResult = true;
        }
        catch (InvalidDataException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
