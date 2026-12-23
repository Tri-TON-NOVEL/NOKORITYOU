using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Nokori.Core;

namespace Nokori;

/// <summary>一覧の1行の表示内容</summary>
public sealed class Row(Item item, DateOnly today)
{
    static readonly CultureInfo Ja = new("ja-JP");
    readonly int days = item.IsMemo ? 0 : Model.DaysUntil(item.Date, today);

    public Item Item => item;
    public int Days => days;
    public bool IsDone => item.Done;
    public bool IsPast => days < 0;
    public bool IsSoon => !item.IsMemo && days is >= 0 and <= 3;
    public string Before => days > 0 ? "あと " : "";
    public string Number => days == 0 ? "今日" : Math.Abs(days).ToString();
    public string After => days > 0 ? " 日" : days < 0 ? " 日前" : "";
    public double NumberSize => IsPast ? 20 : Math.Abs(days) >= 1000 ? 22 : 30;
    public string DateText => item.Date.ToString("yyyy年M月d日（ddd）", Ja);
    public string CheckName => $"{item.Title}を完了にする";
    public string FullName => item.IsMemo ? item.Title : $"{Before}{Number}{After} {item.Title} {DateText}";
    public Visibility CheckVisibility => item.IsMemo ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DaysVisibility => item.IsMemo ? Visibility.Collapsed : Visibility.Visible;
    public Visibility NoteVisibility => item.Note == "" ? Visibility.Collapsed : Visibility.Visible;
}

public partial class MainWindow : Window
{
    readonly Store store;
    readonly DispatcherTimer undoTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly DispatcherTimer dayTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    DateOnly shownDay;
    DateTime lastSync;
    Item? undo;
    bool closing;
    bool loggingIn;

    public MainWindow(Store store)
    {
        this.store = store;
        InitializeComponent();
        store.Changed += Render;
        undoTimer.Tick += (_, _) => HideUndo();
        dayTimer.Tick += (_, _) => { if (shownDay != Today) Render(); }; // 開いたまま日付が変わった時
        dayTimer.Start();
        Render();
        Loaded += (_, _) => SyncNow();
        Activated += (_, _) => { if (DateTime.Now - lastSync > TimeSpan.FromSeconds(30)) SyncNow(); };
    }

    static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    void SyncNow()
    {
        lastSync = DateTime.Now;
        _ = store.SyncAsync();
    }

    void Render()
    {
        shownDay = Today;
        TodayText.Text = DateTime.Now.ToString("M月d日 dddd", new CultureInfo("ja-JP"));
        var rows = store.Items.Where(i => !i.Deleted).Select(i => new Row(i, shownDay)).ToList();
        var schedules = rows.Where(r => !r.Item.IsMemo).OrderBy(r => r.Days).ThenBy(r => r.Item.CreatedAt).ToList();
        var memos = rows.Where(r => r.Item.IsMemo).OrderByDescending(r => r.Item.CreatedAt).ToList();
        var upcoming = schedules.Where(r => !r.IsPast).ToList();
        var past = schedules.Where(r => r.IsPast).Reverse().ToList();
        var open = memos.Where(r => !r.IsDone).ToList();
        var done = memos.Where(r => r.IsDone).ToList();
        (Upcoming.ItemsSource, Past.ItemsSource, Open.ItemsSource, Done.ItemsSource) = (upcoming, past, open, done);
        ScheduleEmpty.Visibility = Show(upcoming.Count == 0);
        MemoEmpty.Visibility = Show(open.Count == 0);
        PastBox.Visibility = Show(past.Count > 0);
        DoneBox.Visibility = Show(done.Count > 0);
        PastBox.Header = $"過ぎた予定 {past.Count}件";
        DoneBox.Header = $"完了 {done.Count}件";

        var known = store.Auth.Account.Email != "";
        StatusText.Text = loggingIn ? "ブラウザーでログインしてください…" : store.State switch
        {
            SyncState.Unconfigured => "このPCだけに保存しています。「設定」からGoogleと連携できます",
            SyncState.LoginRequired => known ? "Googleへの再接続が必要です" : "このPCだけに保存しています",
            SyncState.Syncing => "同期中…",
            SyncState.Saved => $"クラウドに保存済み {store.SavedAt:HH:mm}",
            SyncState.Offline => store.IsDirty ? "オフライン。接続できたら保存します" : "オフライン",
            SyncState.Error => $"同期できませんでした。{store.Detail}",
            _ => "",
        };
        SyncButton.Visibility = Show(store.State is not (SyncState.Unconfigured or SyncState.Idle));
        SyncButton.IsEnabled = !loggingIn && store.State != SyncState.Syncing;
        SyncButton.Content = store.State == SyncState.LoginRequired ? (known ? "再接続" : "Googleでログイン") : "今すぐ同期";
        SettingsButton.IsEnabled = !loggingIn;
        LogoutButton.Visibility = Show(known);
        LogoutButton.IsEnabled = SyncButton.IsEnabled;
        LogoutButton.ToolTip = store.Auth.Account.Email;
    }

    static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    void Edit(Item? item, bool memo)
    {
        var w = new EditWindow(item, memo) { Owner = this };
        if (w.ShowDialog() != true || w.Result is null) return;
        store.Put(w.Result);
        if (!w.Result.Deleted) return;
        undo = item;
        UndoText.Text = $"「{item!.Title}」を削除しました";
        UndoBar.Visibility = Visibility.Visible;
        undoTimer.Stop();
        undoTimer.Start();
    }

    void HideUndo()
    {
        undoTimer.Stop();
        UndoBar.Visibility = Visibility.Collapsed;
    }

    void Undo_Click(object s, RoutedEventArgs e)
    {
        HideUndo();
        if (undo is not null) store.Put(undo);
    }

    static Row RowOf(object s) => (Row)((FrameworkElement)s).DataContext;
    void Row_Click(object s, RoutedEventArgs e) => Edit(RowOf(s).Item, RowOf(s).Item.IsMemo);
    void Check_Changed(object s, RoutedEventArgs e)
    {
        // 一覧を描いた時の初期表示でも呼ばれるので、変わった時だけ保存する
        var (item, done) = (RowOf(s).Item, ((CheckBox)s).IsChecked == true);
        if (item.Done != done) store.Put(item with { Done = done });
    }
    void AddSchedule_Click(object s, RoutedEventArgs e) => Edit(null, false);
    void AddMemo_Click(object s, RoutedEventArgs e) => Edit(null, true);

    void Sync_Click(object s, RoutedEventArgs e)
    {
        if (store.State == SyncState.LoginRequired) _ = LoginAsync();
        else SyncNow();
    }

    void Settings_Click(object s, RoutedEventArgs e)
    {
        if (new SettingsWindow(store.Auth) { Owner = this }.ShowDialog() == true) _ = LoginAsync();
    }

    async Task LoginAsync()
    {
        if (loggingIn) return;
        loggingIn = true;
        Render();
        string? error = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await store.Auth.LoginAsync(cts.Token);
        }
        catch (OperationCanceledException) { error = "時間内にログインが終わりませんでした。もう一度お試しください。"; }
        catch (HttpRequestException) { error = "Googleに接続できませんでした。ネット接続を確認してください。"; }
        catch (LoginRequiredException) { error = "ログインを確認できませんでした。もう一度お試しください。"; }
        catch (Exception ex) { error = ex.Message; }
        loggingIn = false;
        Activate();
        SyncNow();
        Render();
        if (error is not null) MessageBox.Show(this, error, "のこり帳", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void Logout_Click(object s, RoutedEventArgs e)
    {
        var msg = store.IsDirty
            ? "クラウドに未保存の変更があります。ログアウトすると、その変更は失われます。ログアウトしますか？"
            : "ログアウトして、このPC内の控えを消します。クラウドのデータは残ります。";
        if (MessageBox.Show(this, msg, "のこり帳", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        HideUndo();
        store.Logout();
    }

    /// <summary>未保存の変更があれば、保存してから閉じる。つながらない時も5秒で閉じ、次の起動時に保存する</summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closing || !store.IsDirty || !store.Auth.HasLogin) return;
        e.Cancel = true;
        closing = true;
        IsEnabled = false;
        await Task.WhenAny(store.SyncAsync(), Task.Delay(5000));
        await Dispatcher.Yield();
        Close();
    }
}
