using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Nokori.Core;

namespace Nokori;

/// <summary>一覧の1行の表示内容。複数選択中は、チェックが「完了」ではなく「選択」を表す</summary>
public sealed class Row(Item item, DateOnly today, bool picking, bool selected) : INotifyPropertyChanged
{
    static readonly CultureInfo Ja = new("ja-JP");
    readonly int days = item.IsMemo ? 0 : Model.DaysUntil(item.Date, today);
    bool selected = selected;

    public event PropertyChangedEventHandler? PropertyChanged;
    public Item Item => item;
    public int Days => days;
    public bool Picking => picking;
    public bool IsSelected
    {
        get => selected;
        set
        {
            selected = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new(nameof(IsChecked)));
        }
    }
    public bool IsChecked => picking ? selected : item.Done;
    public bool IsDone => item.Done;
    public bool IsPast => days < 0;
    public bool IsMuted => IsPast || item.Done;
    public bool IsSoon => !item.IsMemo && !item.Done && days is >= 0 and <= 3;
    public string Before => days > 0 ? "あと " : "";
    public string Number => days == 0 ? "今日" : Math.Abs(days).ToString();
    public string After => days > 0 ? " 日" : days < 0 ? " 日前" : "";
    public double NumberSize => IsMuted ? 20 : Math.Abs(days) >= 1000 ? 22 : 30;
    public string DateText => item.Date.ToString("yyyy年M月d日（ddd）", Ja);
    public string Hint => picking ? "選択" : "編集";
    public string CheckName => picking ? $"{item.Title}を選択" : $"{item.Title}を完了にする";
    public string FullName => item.IsMemo ? item.Title : $"{Before}{Number}{After} {item.Title} {DateText}";
    public Visibility DaysVisibility => item.IsMemo ? Visibility.Collapsed : Visibility.Visible;
    public Visibility NoteVisibility => item.Note == "" ? Visibility.Collapsed : Visibility.Visible;
}

public partial class MainWindow : Window
{
    readonly Store store;
    readonly DispatcherTimer undoTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly DispatcherTimer dayTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    DateOnly shownDay;
    DateTime lastSync;
    Item[] undo = [];
    bool? picking; // 複数選択中の一覧（true=備忘録、false=スケジュール、null=選択していない）
    readonly HashSet<string> selected = [];
    bool closing;
    CancellationTokenSource? login; // ログイン中だけ入る
    bool canceled;
    bool starting = true;

    public MainWindow(Store store)
    {
        this.store = store;
        InitializeComponent();
        store.Changed += Render;
        store.Changed += () => Dispatcher.BeginInvoke(ReconnectIfNeeded);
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
        var rows = store.Items.Where(i => !i.Deleted).Select(i => new Row(i, shownDay, picking == i.IsMemo, selected.Contains(i.Id))).ToList();
        var schedules = rows.Where(r => !r.Item.IsMemo).OrderBy(r => r.Days).ThenBy(r => r.Item.CreatedAt).ToList();
        var memos = rows.Where(r => r.Item.IsMemo).OrderByDescending(r => r.Item.CreatedAt).ToList();
        var upcoming = schedules.Where(r => !r.IsDone && !r.IsPast).ToList();
        var past = schedules.Where(r => !r.IsDone && r.IsPast).Reverse().ToList();
        var scheduleDone = schedules.Where(r => r.IsDone).Reverse().ToList();
        var open = memos.Where(r => !r.IsDone).ToList();
        var done = memos.Where(r => r.IsDone).ToList();
        (Upcoming.ItemsSource, Past.ItemsSource, Open.ItemsSource, Done.ItemsSource) = (upcoming, past, open, done);
        ScheduleDone.ItemsSource = scheduleDone;
        ScheduleDoneBox.Visibility = Show(scheduleDone.Count > 0);
        ScheduleDoneBox.Header = $"完了 {scheduleDone.Count}件";
        ScheduleSelect.Visibility = Show(schedules.Count > 0);
        MemoSelect.Visibility = Show(memos.Count > 0);
        RenderSelection();
        ScheduleEmpty.Visibility = Show(upcoming.Count == 0);
        MemoEmpty.Visibility = Show(open.Count == 0);
        PastBox.Visibility = Show(past.Count > 0);
        DoneBox.Visibility = Show(done.Count > 0);
        PastBox.Header = $"過ぎた予定 {past.Count}件";
        DoneBox.Header = $"完了 {done.Count}件";

        var known = store.Auth.Account.Email != "";
        StatusText.Text = login is not null ? "ブラウザーでログインしてください…" : store.State switch
        {
            SyncState.Unconfigured => "このPCだけに保存しています。「設定」からGoogleと連携できます",
            SyncState.LoginRequired => known ? "Googleへの再接続が必要です" : "このPCだけに保存しています",
            SyncState.Syncing => "同期中…",
            SyncState.Saved => $"クラウドに保存済み {store.SavedAt:HH:mm}",
            SyncState.Offline => store.IsDirty ? "オフライン。接続できたら保存します" : "オフライン",
            SyncState.Error => $"同期できませんでした。{store.Detail}",
            _ => "",
        };
        SyncButton.Visibility = Show(login is not null || store.State is not (SyncState.Unconfigured or SyncState.Idle));
        SyncButton.IsEnabled = login is not null || store.State != SyncState.Syncing;
        SyncButton.Content = login is not null ? "やめる" : store.State == SyncState.LoginRequired ? (known ? "再接続" : "Googleでログイン") : "今すぐ同期";
        SettingsButton.IsEnabled = login is null;
        LogoutButton.Visibility = Show(known);
        LogoutButton.IsEnabled = login is null && store.State != SyncState.Syncing;
        LogoutButton.ToolTip = store.Auth.Account.Email;
    }

    static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    void Edit(Item? item, bool memo)
    {
        var w = new EditWindow(item, memo) { Owner = this };
        if (w.ShowDialog() != true || w.Result is null) return;
        store.Put(w.Result);
        if (!w.Result.Deleted) return;
        ShowUndo([item!], $"「{item!.Title}」を削除しました");
    }

    // ---- 複数選択 ----

    IEnumerable<Item> SelectedItems => store.Items.Where(i => !i.Deleted && selected.Contains(i.Id));

    void Toggle(Row r)
    {
        if (!selected.Remove(r.Item.Id)) selected.Add(r.Item.Id);
        r.IsSelected = selected.Contains(r.Item.Id);
        RenderSelection();
    }

    void SetPicking(bool? memo)
    {
        picking = memo;
        selected.Clear();
        Render();
    }

    void RenderSelection()
    {
        ScheduleButtons.Visibility = Show(picking != false);
        MemoButtons.Visibility = Show(picking != true);
        ScheduleBar.Visibility = Show(picking == false);
        MemoBar.Visibility = Show(picking == true);
        var items = SelectedItems.ToList();
        ScheduleCount.Text = MemoCount.Text = $"{items.Count}件を選択中";
        foreach (var b in new[] { ScheduleDoneButton, MemoDoneButton, ScheduleDeleteButton, MemoDeleteButton }) b.IsEnabled = items.Count > 0;
        ScheduleDoneButton.Content = MemoDoneButton.Content = items.Count > 0 && items.All(i => i.Done) ? "未完了に戻す" : "完了にする";
    }

    void Select_Click(object s, RoutedEventArgs e) => SetPicking((string)((Button)s).Tag == "Memo");
    void EndSelect_Click(object s, RoutedEventArgs e) => SetPicking(null);

    /// <summary>折りたたんで見えていない項目は、知らずに消さないよう対象にしない</summary>
    void SelectAll_Click(object s, RoutedEventArgs e)
    {
        var rows = new List<Row>();
        void Add(ItemsControl list, Expander? box = null) { if (box?.IsExpanded != false) rows.AddRange(list.Items.OfType<Row>()); }
        if (picking == true) { Add(Open); Add(Done, DoneBox); }
        else { Add(Upcoming); Add(Past, PastBox); Add(ScheduleDone, ScheduleDoneBox); }
        var every = rows.Count > 0 && rows.All(r => r.IsSelected);
        selected.Clear();
        if (!every) selected.UnionWith(rows.Select(r => r.Item.Id));
        Render();
    }

    void DoneSelected_Click(object s, RoutedEventArgs e)
    {
        var items = SelectedItems.ToList();
        var done = !items.All(i => i.Done);
        var changed = items.Where(i => i.Done != done).ToArray();
        SetPicking(null);
        store.Put([.. changed.Select(i => i with { Done = done })]);
        ShowUndo(changed, $"{changed.Length}件を{(done ? "完了にしました" : "未完了に戻しました")}");
    }

    void DeleteSelected_Click(object s, RoutedEventArgs e)
    {
        var items = SelectedItems.ToArray();
        SetPicking(null);
        store.Put([.. items.Select(i => i with { Deleted = true })]);
        ShowUndo(items, $"{items.Length}件を削除しました");
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape || picking is null) return;
        SetPicking(null);
        e.Handled = true;
    }

    void ShowUndo(Item[] items, string text)
    {
        undo = items;
        UndoText.Text = text;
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
        store.Put(undo);
    }

    static Row RowOf(object s) => (Row)((FrameworkElement)s).DataContext;
    void Row_Click(object s, RoutedEventArgs e)
    {
        if (RowOf(s).Picking) Toggle(RowOf(s));
        else Edit(RowOf(s).Item, RowOf(s).Item.IsMemo);
    }
    void Check_Changed(object s, RoutedEventArgs e)
    {
        // 一覧を描いた時の初期表示でも呼ばれるので、変わった時だけ保存する
        var (row, on) = (RowOf(s), ((CheckBox)s).IsChecked == true);
        if (row.IsChecked == on) return;
        if (row.Picking) Toggle(row);
        else store.Put(row.Item with { Done = on });
    }
    void AddSchedule_Click(object s, RoutedEventArgs e) => Edit(null, false);
    void AddMemo_Click(object s, RoutedEventArgs e) => Edit(null, true);

    void Sync_Click(object s, RoutedEventArgs e)
    {
        if (login is not null) { canceled = true; login.Cancel(); }
        else if (store.State == SyncState.LoginRequired) _ = LoginAsync();
        else SyncNow();
    }

    void Settings_Click(object s, RoutedEventArgs e)
    {
        if (new SettingsWindow(store.Auth) { Owner = this }.ShowDialog() == true) _ = LoginAsync();
    }

    /// <summary>IDだけの方式で許可が切れた時、起動直後か未保存の変更がある時だけ、ブラウザー経由で取り直す</summary>
    void ReconnectIfNeeded()
    {
        if (store.State != SyncState.LoginRequired || closing || login is not null || !store.Auth.CanReconnect) return;
        if (!starting && !store.IsDirty) return;
        starting = false;
        _ = LoginAsync(true);
    }

    async Task LoginAsync(bool silent = false)
    {
        if (login is not null) return;
        using var cts = login = new CancellationTokenSource(silent ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(5));
        Render();
        string? error = null;
        try { await store.Auth.LoginAsync(silent, cts.Token); }
        catch (OperationCanceledException) { error = canceled ? null : "時間内にログインが終わりませんでした。もう一度お試しください。"; }
        catch (HttpRequestException) { error = "Googleに接続できませんでした。ネット接続を確認してください。"; }
        catch (LoginRequiredException) { error = "ログインを確認できませんでした。もう一度お試しください。"; }
        catch (Exception ex) { error = ex.Message; }
        login = null;
        canceled = false;
        if (closing) return;
        if (!silent) Activate();
        SyncNow();
        Render();
        if (error is not null && !silent) MessageBox.Show(this, error, "のこり帳", MessageBoxButton.OK, MessageBoxImage.Warning);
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
