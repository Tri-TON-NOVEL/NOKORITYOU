using System.Diagnostics;
using System.Windows;
using Nokori.Core;

namespace Nokori.Reset;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            MessageBox.Show($"処理できませんでした。\n{x.Exception.Message}", "のこり帳 パスワード初期化", MessageBoxButton.OK, MessageBoxImage.Error);
            x.Handled = true;
        };
        // --dummy はテスト用。保存場所も接続先も本番と分ける
        var dummy = e.Args.Contains("--dummy");
        var root = dummy ? Path.GetTempPath() : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var main = Path.Combine(root, dummy ? "Nokori-dummy" : "Nokori");
        var ep = dummy ? Endpoints.Dummy : Endpoints.Google;
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var auth = new Auth(http, ep, new LocalFiles(main + "-Reset"), url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
        // このPCののこり帳に設定済みなら、IDとシークレットを引き継ぐ
        if (!auth.IsConfigured && Directory.Exists(main) && new LocalFiles(main).LoadCredentials() is { ClientId: not "", ClientSecret: not "" } c)
            auth.SetClient(c.ClientId, c.ClientSecret);
        new MainWindow(auth, new ResetTool(auth, new Drive(http, ep))).Show();
    }
}
