using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Nokori.Core;

namespace Nokori;

/// <summary>一覧の1行の表示内容。複数選択中は、チェックが「完了」ではなく「選択」を表す</summary>
public sealed class Row(Item item, DayCount count, int official, bool picking, bool selected) : INotifyPropertyChanged
{
    static readonly CultureInfo Ja = new("ja-JP");
    readonly Stage? stage = item.IsMemo || item.Done ? null : Model.ActiveStage(item, DateTime.Now);
    bool selected = selected;
    bool? drop; // 引っぱっている★が入る場所（true=この行の後、false=前）

    public event PropertyChangedEventHandler? PropertyChanged;
    public Item Item => item;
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
    public bool? Drop
    {
        get => drop;
        set
        {
            if (drop == value) return;
            drop = value;
            PropertyChanged?.Invoke(this, new(nameof(DropAt)));
            PropertyChanged?.Invoke(this, new(nameof(DropVisibility)));
        }
    }
    public VerticalAlignment DropAt => drop == true ? VerticalAlignment.Bottom : VerticalAlignment.Top;
    public Visibility DropVisibility => drop is null ? Visibility.Collapsed : Visibility.Visible;

    public bool IsChecked => picking ? selected : item.Done;
    public bool IsDone => item.Done;
    public bool IsPinned => item.Pin is not null;
    bool Listed => !item.IsMemo && !item.Done;

    static string Text(int? n) => n is { } x ? x.ToString("N0") : "—";
    public string Total => Text(count.Total);
    public string Business => Text(count.Business);
    public string Office => Text(count.Office);
    public string DateText { get; } = item.IsMemo ? item.Due is { } due ? DayText(due) : "" : DayText(item.Date) + (item.Time is { } t ? $" {t:HH\\:mm}" : "");
    public static string DayText(DateOnly d) => d.ToString("yyyy年M月d日（ddd）", Ja);
    public string Tag { get; } = item.Done ? "" : item.IsMemo ? DueTag(item) : TagOf(item, official);
    static string DueTag(Item item)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        return item.Due == today ? "　今日" : item.Due < today ? "　期限経過" : "";
    }
    static string TagOf(Item item, int official)
    {
        var s = Model.IsExpired(item, DateTime.Now) ? "　期限経過" : Model.TimeLeft(item, DateTime.Now) is { Length: > 0 } left ? $"　{left}" : "";
        return item.Date.Year > official ? s + "　暫定" : s;
    }

    public bool HasBack => stage is { Background: true };
    public bool HasInk => stage is not null;
    static Color ColorOf(Stage s) => (Color)ColorConverter.ConvertFromString(s.Color);
    public Brush? Back => HasBack ? new SolidColorBrush(ColorOf(stage!)) : null;
    /// <summary>文字の色。背景に色をつけた時は、その上で読める色</summary>
    public Brush? Ink => stage is null ? null : new SolidColorBrush(!stage.Background ? ColorOf(stage)
        : ColorOf(stage) is var c && c.R * 0.299 + c.G * 0.587 + c.B * 0.114 < 140 ? Colors.White : Color.FromRgb(0x19, 0x23, 0x1f));

    public string Star => IsPinned ? "★" : "☆";
    public string StarHint => IsPinned ? "押すと固定を外す。引っぱると並べ替え" : "一番上に固定";
    public string StarName => IsPinned ? $"{item.Title}の固定を外す" : $"{item.Title}を固定";
    public Visibility StarVisibility => Listed && !picking ? Visibility.Visible : Visibility.Collapsed;
    public string Hint => picking ? "選択" : "編集";
    public string CheckName => picking ? $"{item.Title}を選択" : $"{item.Title}を完了にする";
    public string FullName => item.IsMemo ? $"{item.Title} {DateText}{Tag}".Trim() : !Listed ? $"{item.Title} {DateText}"
        : $"{item.Title} {DateText}{Tag} 全日数{Total}日 土日祝を除く{Business}日 出社{Office}日";
    public Visibility DateVisibility => DateText == "" ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CountVisibility => Listed ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoteVisibility => item.Note == "" ? Visibility.Collapsed : Visibility.Visible;
}

public partial class MainWindow : Window
{
    readonly Store store;
    readonly DispatcherTimer undoTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly DispatcherTimer dayTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    string shown = "";
    DateOnly? fixedBase; // 基準日。null なら常に今日（開き直すと今日に戻る）
    DateTime lastSync;
    Item[] undo = [];
    bool? picking; // 複数選択中の一覧（true=備忘録、false=スケジュール、null=選択していない）
    readonly HashSet<string> selected = [];
    bool closing;
    CancellationTokenSource? login; // ログイン中だけ入る
    bool canceled;

    public MainWindow(Store store)
    {
        this.store = store;
        InitializeComponent();
        store.Changed += Render;
        // 起動時は、他の端末の変更を読み終えてから知らせる
        store.Changed += () =>
        {
            if (store.State is not (SyncState.Idle or SyncState.Syncing or SyncState.Asking or SyncState.Confirming)) Dispatcher.BeginInvoke(Remind);
        };
        // 予定の編集中などに見つかった時は、その画面の手前に出す
        Window Front() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? this;
        store.ConfirmUpdate = count => Task.FromResult(new UpdateWindow(count) { Owner = Front() }.ShowDialog() == true);
        // 名前の打ち間違いで、別の人として登録するのを防ぐ
        store.ConfirmNew = user => Task.FromResult(MessageBox.Show(Front(),
            $"「{user}」には、まだパスワードがありません。このパスワードで新しく登録しますか？\n\n"
            + "忘れた時は、「のこり帳 パスワード初期化」アプリで付け直せます。",
            "のこり帳", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK);
        undoTimer.Tick += (_, _) => HideUndo();
        dayTimer.Tick += (_, _) => Tick();
        dayTimer.Start();
        Render();
        Loaded += (_, _) => SyncNow();
        Activated += (_, _) => { if (DateTime.Now - lastSync > TimeSpan.FromSeconds(30)) SyncNow(); };
    }

    static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>時刻とともに変わる表示。開いたままでも、残り時間・期限経過・期日前の色を今の時刻に合わせる</summary>
    string Live() => Today + string.Join("|", store.Items.Where(i => i is { IsSchedule: true, Deleted: false, Done: false })
        .Select(i => (Model.IsExpired(i, DateTime.Now), Model.TimeLeft(i, DateTime.Now), Model.ActiveStage(i, DateTime.Now)?.Limit)));

    void Tick()
    {
        if (shown != Live()) Render();
        Remind(); // 同期が長引いている時や、他の画面を閉じた後は、ここで知らせる
    }

    // ---- 備忘録の日にちのお知らせ。起動するたびと、開いている間に日にちになった時に出す ----

    readonly HashSet<(string, DateOnly?)> told = [];

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr window);

    void Remind()
    {
        // 編集画面や他のメッセージを出している間は、この画面が無効になっている。閉じてから出す
        if (!IsLoaded || closing || dragging || !IsWindowEnabled(new System.Windows.Interop.WindowInteropHelper(this).Handle)) return;
        var items = Model.DueMemos(store.Items, Today).Where(i => !told.Contains((i.Id, i.Due))).ToList();
        if (items.Count == 0) return;
        told.UnionWith(items.Select(i => (i.Id, i.Due)));
        var lines = items.Take(10).Select(i => $"・{i.Title}\n　 {Row.DayText(i.Due!.Value)}");
        var more = items.Count > 10 ? $"\n\nほか{items.Count - 10}件" : "";
        // 最小化していたり、他のアプリの後ろにあったりしても見えるようにする
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        Topmost = true;
        try { MessageBox.Show(this, $"備忘録の日にちになりました。\n\n{string.Join("\n", lines)}{more}", "のこり帳", MessageBoxButton.OK, MessageBoxImage.Information); }
        finally { Topmost = false; }
    }

    void SetBase(DateOnly? date)
    {
        date = date == Today ? null : date;
        if (date == fixedBase) return;
        fixedBase = date;
        Render();
    }

    void Base_Changed(object? s, SelectionChangedEventArgs e)
    {
        if (BaseBox.SelectedDate is { } d) SetBase(DateOnly.FromDateTime(d));
    }
    void BaseToday_Click(object s, RoutedEventArgs e) => SetBase(null);

    // ---- 目標。電光掲示板のように、1行ずつ順に右から左へ流す ----

    Storyboard? flow;
    string[]? mottos;
    int mottoAt;

    void Tab_Checked(object s, RoutedEventArgs e)
    {
        if (!IsInitialized) return; // 画面を組み立てている途中
        if (s == GoalsTab && picking is not null) SetPicking(null);
        GoalsView.Visibility = Show(s == GoalsTab);
        HomeView.Visibility = Show(s == HomeTab);
    }

    void EditGoals_Click(object s, RoutedEventArgs e)
    {
        var w = new GoalsWindow(Model.Goals(store.Items)) { Owner = this };
        if (w.ShowDialog() == true && w.Result != Model.Goals(store.Items)) store.Put(new Item { Id = "goals", Type = "goals", Goals = w.Result });
    }

    void RenderGoals()
    {
        var lines = Model.GoalLines(store.Items);
        if (mottos is not null && lines.SequenceEqual(mottos)) return; // 描き直すたびに、流れが最初に戻らないようにする
        mottos = lines;
        GoalList.ItemsSource = lines;
        GoalsHint.Text = lines.Length > 0 ? "上から1行ずつ順番に、画面の上に流れます。" : "目標はまだありません。1行に1つずつ書くと、画面の上に順番に流れます。";
        Board.Visibility = Show(lines.Length > 0);
        PlayMotto(0);
    }

    /// <summary>1行を右の端の外から左の端の外まで流し、消えたら次の行へ進む。最後の行の次は最初に戻る</summary>
    void PlayMotto(int index)
    {
        flow?.Remove(this);
        flow = null;
        mottoAt = index;
        var line = mottos is { Length: > 0 } ? mottos[index] : "";
        Links.SetText(Motto, line);
        Lane.UpdateLayout(); // 新しい文の幅を測る
        var (lane, text) = (Lane.ActualWidth, Motto.ActualWidth);
        if (line == "" || lane <= 0 || text <= 0) return; // 画面が出る前なら、大きさが決まった時に始める
        // 文の長さが違っても、速さは同じにする。Windows の設定でアニメーションを切っている時は、止めたまま6秒ずつ出す
        var rest = Math.Max(12, (lane - text) / 2);
        var move = SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(lane, -text, TimeSpan.FromSeconds((lane + text) / 90))
            : new DoubleAnimation(rest, rest, TimeSpan.FromSeconds(6));
        Storyboard.SetTargetName(move, nameof(MottoMove));
        Storyboard.SetTargetProperty(move, new(TranslateTransform.XProperty));
        var current = flow = new Storyboard { Children = { move } };
        current.Completed += (_, _) => { if (flow == current) PlayMotto((index + 1) % mottos!.Length); };
        current.Begin(this, true);
    }

    void Lane_SizeChanged(object s, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) PlayMotto(mottoAt);
    }
    void Board_Enter(object s, MouseEventArgs e) => flow?.Pause(this);
    void Board_Leave(object s, MouseEventArgs e) => flow?.Resume(this);

    // ---- 数え方と並べ替え ----

    Item Prefs => new WorkDays(store.Items).Prefs;
    void Sort_Click(object s, RoutedEventArgs e)
    {
        var (key, now) = ((string)((Button)s).Tag, Prefs);
        store.Put(now with { Sort = key, Desc = now.Sort == key && !now.Desc });
    }

    void RenderColumns(Item prefs)
    {
        foreach (var b in Columns.Children.OfType<Button>().Concat(((StackPanel)Columns.Children[0]).Children.OfType<Button>()))
        {
            var key = (string)b.Tag;
            var on = key == prefs.Sort;
            var name = key switch { "title" => "項目名", "date" => "締め切り日", "total" => "全日数", "business" => "土日祝を除く", _ => "出社" };
            b.Content = name + (on ? prefs.Desc ? "▼" : "▲" : "");
            b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            b.ToolTip = on ? $"{(prefs.Desc ? "降順" : "昇順")}。押すと逆順" : "押すと並べ替え";
        }
    }

    // ---- ★固定。押すと付け外し、引っぱると★どうしで並べ替え ----

    Row? dragRow;
    Point dragFrom;
    bool dragging;

    void Star_Click(object s, RoutedEventArgs e) => store.Put(Model.TogglePin(store.Items, RowOf(s).Item));

    void Star_Down(object s, MouseButtonEventArgs e)
    {
        dragRow = RowOf(s).IsPinned ? RowOf(s) : null;
        dragFrom = e.GetPosition(this);
    }

    void Star_Move(object s, MouseEventArgs e)
    {
        if (dragRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        if (!dragging && (e.GetPosition(this) - dragFrom).Length < 8) return;
        dragging = true;
        foreach (var r in Upcoming.Items.OfType<Row>().Where(r => r.IsPinned))
        {
            var box = (FrameworkElement)Upcoming.ItemContainerGenerator.ContainerFromItem(r);
            var y = e.GetPosition(box).Y;
            r.Drop = r != dragRow && y >= 0 && y < box.ActualHeight ? y > box.ActualHeight / 2 : null;
        }
    }

    void Star_Up(object s, MouseButtonEventArgs e)
    {
        if (!dragging) { dragRow = null; return; }
        e.Handled = true; // 引っぱった時は、★の付け外しにしない
        var (id, target) = (dragRow!.Item.Id, Upcoming.Items.OfType<Row>().FirstOrDefault(r => r.Drop is not null));
        var changed = target is null ? [] : Model.MovePin(store.Items, id, target.Item.Id, target.Drop == true);
        (dragging, dragRow) = (false, null);
        ((Button)s).ReleaseMouseCapture();
        if (changed.Length > 0) store.Put(changed);
        else Render(); // 引っぱっている間に止めていた描き直し
    }

    void Star_Lost(object s, MouseEventArgs e)
    {
        if (!dragging) return;
        (dragging, dragRow) = (false, null);
        Render();
    }

    void Star_KeyDown(object s, KeyEventArgs e)
    {
        var step = e.Key switch { Key.Up => -1, Key.Down => 1, _ => 0 };
        if (step == 0 || !RowOf(s).IsPinned) return;
        e.Handled = true;
        var pins = Upcoming.Items.OfType<Row>().Where(r => r.IsPinned).ToList();
        var (id, next) = (RowOf(s).Item.Id, pins.IndexOf(RowOf(s)) + step);
        if (next < 0 || next >= pins.Count) return;
        store.Put(Model.MovePin(store.Items, id, pins[next].Item.Id, step > 0));
        // 描き直した後も、同じ★で続けて動かせるようにする
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Upcoming.Items.OfType<Row>().FirstOrDefault(r => r.Item.Id == id) is { } row)
                StarIn(Upcoming.ItemContainerGenerator.ContainerFromItem(row))?.Focus();
        });
    }

    static Button? StarIn(DependencyObject? parent)
    {
        if (parent is null or Button { Tag: "Star" }) return parent as Button;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (StarIn(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
        return null;
    }

    void SyncNow()
    {
        lastSync = DateTime.Now;
        _ = store.SyncAsync();
    }

    void Render()
    {
        if (dragging) return;
        shown = Live();
        var (basis, cal) = (fixedBase ?? Today, new WorkDays(store.Items));
        BaseBox.SelectedDate = basis.ToDateTime(TimeOnly.MinValue);
        BaseToday.IsEnabled = fixedBase is not null;
        RenderColumns(cal.Prefs);
        RenderGoals();
        Formula.Text = $"出社は、土日祝・会社休日・有休を除いた日数 × 週{cal.Prefs.Pace}日 ÷ 5 の概算です。{(cal.Prefs.Include ? "どの日数も、基準日を含めています。" : "")}「暫定」は、祝日がまだ公表されていない年です。";
        TodayText.Text = DateTime.Now.ToString("M月d日 dddd", new CultureInfo("ja-JP"));
        Row Make(Item i) => new(i, i.IsMemo ? default : cal.Count(basis, i.Date), cal.Official, picking == i.IsMemo, selected.Contains(i.Id));
        var live = store.Items.Where(i => !i.Deleted).ToList();
        var upcoming = Model.Order(live, cal, basis).Select(Make).ToList();
        var scheduleDone = live.Where(i => i is { IsSchedule: true, Done: true }).OrderByDescending(i => i.Deadline).Select(Make).ToList();
        var memos = live.Where(i => i.IsMemo).OrderByDescending(i => i.CreatedAt).Select(Make).ToList();
        var open = memos.Where(r => !r.IsDone).ToList();
        var done = memos.Where(r => r.IsDone).ToList();
        (Upcoming.ItemsSource, Open.ItemsSource, Done.ItemsSource) = (upcoming, open, done);
        Columns.Visibility = Show(upcoming.Count > 0);
        ScheduleDone.ItemsSource = scheduleDone;
        ScheduleDoneBox.Visibility = Show(scheduleDone.Count > 0);
        ScheduleDoneBox.Header = $"完了 {scheduleDone.Count}件";
        ScheduleSelect.Visibility = Show(upcoming.Count + scheduleDone.Count > 0);
        MemoSelect.Visibility = Show(memos.Count > 0);
        RenderSelection();
        ScheduleEmpty.Visibility = Show(upcoming.Count == 0);
        MemoEmpty.Visibility = Show(open.Count == 0);
        DoneBox.Visibility = Show(done.Count > 0);
        DoneBox.Header = $"完了 {done.Count}件";

        var known = store.Auth.Account.Email != "";
        StatusText.Text = login is not null ? "ブラウザーでGoogleにログインしてください" : store.State switch
        {
            SyncState.Unconfigured => "このPCだけに保存しています。「設定」からGoogleと連携できます",
            SyncState.LoginRequired => known ? "Googleへの再接続が必要です" : "このPCだけに保存しています",
            SyncState.UserRequired => "ユーザー名を設定してください",
            SyncState.PasswordRequired => store.Detail,
            SyncState.Confirming => "新しい登録の確認中",
            SyncState.Asking => "他の端末で更新があります",
            SyncState.Held => "他の端末の更新を、まだ反映していません",
            SyncState.Syncing => "同期中…",
            SyncState.Saved => $"クラウドに保存済み {store.SavedAt:HH:mm}",
            SyncState.Offline => store.IsDirty ? "オフライン。接続できたら保存します" : "オフライン",
            SyncState.Error => $"同期できませんでした。{store.Detail}",
            _ => "",
        };
        SyncButton.Visibility = Show(login is not null || store.State is not (SyncState.Unconfigured or SyncState.Idle));
        var idle = store.State is not (SyncState.Syncing or SyncState.Asking or SyncState.Confirming);
        UserText.Text = store.Auth.Account.User is { Length: > 0 } user ? $"{user} さん" : "";
        SyncButton.IsEnabled = login is not null || idle;
        SyncButton.Content = login is not null ? "やめる" : store.State switch
        {
            SyncState.LoginRequired => known ? "再接続" : "Googleでログイン",
            SyncState.UserRequired => "設定する",
            SyncState.PasswordRequired => "入力する",
            SyncState.Held => "更新",
            _ => "今すぐ同期",
        };
        SettingsButton.IsEnabled = login is null;
        LogoutButton.Visibility = Show(known);
        LogoutButton.IsEnabled = login is null && idle;
        LogoutButton.ToolTip = store.Auth.Account.Email;
    }

    static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    void Edit(Item? item, bool memo)
    {
        var w = new EditWindow(item, memo, fixedBase ?? Today) { Owner = this };
        if (w.ShowDialog() != true || w.Result is null) return;
        if (w.Result.Due <= Today) told.Add((w.Result.Id, w.Result.Due)); // 今入れた本人には、すぐには知らせない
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
        else { Add(Upcoming); Add(ScheduleDone, ScheduleDoneBox); }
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
        else if (store.State is SyncState.UserRequired or SyncState.PasswordRequired) Settings_Click(s, e);
        else if (store.State == SyncState.Held) _ = store.AdoptAsync();
        else SyncNow();
    }

    void Settings_Click(object s, RoutedEventArgs e)
    {
        if (new SettingsWindow(store, fixedBase ?? Today) { Owner = this }.ShowDialog() != true) return;
        if (store.Auth.HasLogin) SyncNow();
        else _ = LoginAsync();
    }


    async Task LoginAsync()
    {
        if (login is not null) return;
        using var cts = login = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        Render();
        string? error = null;
        try { await store.Auth.LoginAsync(cts.Token); }
        catch (OperationCanceledException) { error = canceled ? null : "時間内にログインが終わりませんでした。もう一度お試しください。"; }
        catch (Exception ex) { error = ex.Message; }
        login = null;
        canceled = false;
        if (closing) return;
        Activate();
        SyncNow();
        Render();
        if (error is not null) MessageBox.Show(this, error, "のこり帳", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void Logout_Click(object s, RoutedEventArgs e)
    {
        var msg = store.HasUnsaved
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
