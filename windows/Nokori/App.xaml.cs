using System.Diagnostics;
using System.Windows;
using Nokori.Core;

namespace Nokori;

public partial class App : Application
{
    static Mutex? single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            MessageBox.Show($"処理できませんでした。\n{x.Exception.Message}", "のこり帳", MessageBoxButton.OK, MessageBoxImage.Error);
            x.Handled = true;
        };
        // --dummy はテスト用。保存場所も接続先も本番と分ける
        var dummy = e.Args.Contains("--dummy");
        single = new Mutex(true, dummy ? "Nokori.Dummy" : "Nokori", out var first);
        if (!first)
        {
            MessageBox.Show("のこり帳はすでに開いています。", "のこり帳");
            Shutdown();
            return;
        }
        var dir = dummy
            ? Path.Combine(Path.GetTempPath(), "Nokori-dummy")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nokori");
        var ep = dummy ? Endpoints.Dummy : Endpoints.Google;
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var files = new LocalFiles(dir);
        var auth = new Auth(http, ep, files, OpenUrl);
        new MainWindow(new Store(files, auth, new Drive(http, ep))).Show();
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
