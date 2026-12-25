using System.Windows;
using System.Windows.Controls;
using Nokori.Core;

namespace Nokori.Reset;

/// <summary>ログイン → ユーザーの一覧 → 新しいパスワード、を同じ窓で切り替える</summary>
public partial class MainWindow : Window
{
    enum Page { Login, Members, Password }

    readonly Auth auth;
    readonly ResetTool tool;
    Page page;
    Member[] members = [];
    string target = ""; // 初期化するユーザー
    CancellationTokenSource? login;

    public MainWindow(Auth auth, ResetTool tool)
    {
        (this.auth, this.tool) = (auth, tool);
        InitializeComponent();
        if (auth.IsConfigured) (IdBox.Text, SecretBox.Password) = (auth.Account.ClientId, auth.Account.ClientSecret);
        Show(Page.Login);
        Loaded += async (_, _) => { if (auth.HasLogin) await RunAsync(ListAsync); };
        Closing += (_, _) => login?.Cancel();
    }

    void Show(Page next, string message = "")
    {
        page = next;
        (FirstBox.Password, SecondBox.Password) = ("", "");
        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        LoginPanel.Visibility = On(page == Page.Login);
        MemberPanel.Visibility = LogoutButton.Visibility = On(page == Page.Members);
        PasswordPanel.Visibility = BackButton.Visibility = On(page == Page.Password);
        (TitleText.Text, GuideText.Text, OkButton.Content) = page switch
        {
            Page.Login => ("Googleにログイン", "のこり帳のデータを保存しているGoogleアカウントでログインしてください。", "ログイン"),
            Page.Members => ("ユーザー", "パスワードを忘れた人に、新しいパスワードを付けられます。データは残り、本人が今使っている端末もそのまま使えます。", "一覧を更新"),
            _ => ($"「{target}」のパスワードの初期化", "新しいパスワードを決めて、本人に伝えてください。", "決定"),
        };
        MessageText.Text = message;
        if (page == Page.Members) ShowMembers();
    }

    void ShowMembers()
    {
        MemberList.Children.Clear();
        if (members.Length == 0)
            MemberList.Children.Add(new TextBlock { Text = "ユーザーはまだ登録されていません。", Style = (Style)FindResource("Sub") });
        foreach (var m in members)
        {
            var row = new DockPanel { Margin = new(0, 6, 8, 0) };
            var b = new Button { Content = "初期化", Style = (Style)FindResource("Plain"), IsEnabled = m.Problem == "" };
            System.Windows.Automation.AutomationProperties.SetName(b, $"{m.User}のパスワードを初期化");
            b.Click += (_, _) => { target = m.User; Show(Page.Password); FirstBox.Focus(); };
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = m.User, TextTrimming = TextTrimming.CharacterEllipsis });
            if (m.Problem != "") text.Children.Add(new TextBlock { Text = m.Problem, Style = (Style)FindResource("Sub") });
            row.Children.Add(text);
            MemberList.Children.Add(row);
        }
    }

    async Task ListAsync()
    {
        members = await tool.ListAsync();
        Show(Page.Members);
    }

    async Task LoginAsync()
    {
        auth.SetClient(ClientFile.ParseId(IdBox.Text), ClientFile.ParseSecret(SecretBox.Password));
        if (!auth.HasLogin)
        {
            using var cts = login = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try { await auth.LoginAsync(cts.Token); }
            finally { login = null; }
            Activate();
        }
        await ListAsync();
    }

    async Task ResetAsync()
    {
        ClientFile.ParsePassword(FirstBox.Password);
        if (FirstBox.Password != SecondBox.Password) throw new InvalidDataException("2つのパスワードが違います。");
        await tool.ResetAsync(target, FirstBox.Password);
        Show(Page.Members, $"「{target}」のパスワードを初期化しました。");
    }

    /// <summary>通信する処理。終わるまで操作を止め、失敗は画面に出す</summary>
    async Task RunAsync(Func<Task> work)
    {
        var parts = new UIElement[] { LoginPanel, MemberPanel, PasswordPanel, OkButton, BackButton, LogoutButton };
        foreach (var p in parts) p.IsEnabled = false;
        const string Wait = "処理中…", Browser = "ブラウザーでGoogleにログインしてください…";
        MessageText.Text = page == Page.Login && !auth.HasLogin ? Browser : Wait;
        string? error = null;
        try { await work(); }
        catch (Exception e) when (e is LoginRequiredException or HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized })
        {
            auth.InvalidateAccessToken();
            Show(Page.Login);
            error = "Googleの接続が切れました。もう一度ログインしてください。";
        }
        catch (OperationCanceledException) { error = "時間内に終わりませんでした。もう一度お試しください。"; }
        catch (HttpRequestException) { error = "Googleに接続できませんでした。ネット接続を確認して、もう一度お試しください。"; }
        catch (Exception e) { error = e.Message; }
        foreach (var p in parts) p.IsEnabled = true;
        if (error is not null || MessageText.Text is Wait or Browser) MessageText.Text = error ?? "";
    }

    async void Ok_Click(object s, RoutedEventArgs e) =>
        await RunAsync(page switch { Page.Login => LoginAsync, Page.Members => ListAsync, _ => ResetAsync });

    void Back_Click(object s, RoutedEventArgs e) => Show(Page.Members);

    void Logout_Click(object s, RoutedEventArgs e)
    {
        auth.Forget();
        Show(Page.Login, "ログアウトしました。");
    }
}
