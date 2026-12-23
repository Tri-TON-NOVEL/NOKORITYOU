// 使い方: 先に serve.ps1 -Dummy を起動し、dotnet run --project windows/Nokori.Test
using Nokori.Core;
using System.Net.Http;

// ブラウザーの代わり: windows.html と同じように、ログインして結果をアプリへ渡す
static async Task Browse(HttpClient h, string url)
{
    var p = System.Web.HttpUtility.ParseQueryString(new Uri(url).Fragment[1..]);
    var scope = Uri.EscapeDataString("https://www.googleapis.com/auth/drive.appdata");
    using var res = await h.GetAsync($"http://localhost:5179/__dummy/auth?response_type=token&client_id={p["client"]}&state={p["state"]}&scope={scope}&redirect_uri={Uri.EscapeDataString(Auth.ReceiveUri)}");
    await h.PostAsync(Auth.ReceiveUri + "result", new StringContent(res.RequestMessage!.RequestUri!.Fragment[1..]));
}


// 画面の確認用: ダミー版アプリの保存場所に、ログイン済みの状態と見本データを作る
if (args.Contains("--seed"))
{
    using var h = new HttpClient();
    await h.GetStringAsync("http://localhost:5179/__dummy/reset");
    var folder = Path.Combine(Path.GetTempPath(), "Nokori-dummy");
    if (Directory.Exists(folder)) Directory.Delete(folder, true);
    var f = new LocalFiles(folder);
    var au = new Auth(Endpoints.Dummy, f, url => _ = Browse(h, url));
    au.SetClient("123-abc.apps.googleusercontent.com");
    await au.LoginAsync(CancellationToken.None);
    var st = new Store(f, au, new Drive(h, Endpoints.Dummy));
    var t = DateOnly.FromDateTime(DateTime.Now);
    foreach (var (title, days, note) in new[] { ("大掃除", 0, "換気扇と窓"), ("年賀状を投函", 2, ""), ("車検", 45, "予約番号と車検証を持っていく"), ("運転免許の更新", 1240, ""), ("歯医者", -5, "") })
        { st.Put(new Item { Id = Guid.NewGuid().ToString(), Title = title, Note = note, Date = t.AddDays(days), CreatedAt = Model.Now }); await st.SyncAsync(); }
    foreach (var (title, done, note) in new[] { ("プリンターのインクを買う", false, "BCI-381 黒\n予備も1つ"), ("写真の整理", false, ""), ("保険証の住所変更", true, "") })
        { st.Put(new Item { Id = Guid.NewGuid().ToString(), IsMemo = true, Title = title, Note = note, Done = done, CreatedAt = Model.Now }); await st.SyncAsync(); }
    st.Put(new Item { Id = "timed", Title = "打合せ", Date = t.AddDays(16), Time = new(14, 0), EndTime = new(15, 30), CreatedAt = 1 },
        new Item { Id = "late", Title = "夕食", Date = t, Time = new(23, 50), EndTime = new(23, 59), CreatedAt = 1 },
        new Item { Id = "trip", Title = "旅行", Date = t.AddDays(-1), EndDate = t.AddDays(1), CreatedAt = 1 },
        new Item { Id = WorkDays.DayoffId(t.AddDays(7)), Type = "dayoff", Date = t.AddDays(7), Kind = "paid" });
    await st.SyncAsync();
    Console.WriteLine($"{st.State} {st.Items.Count}件");
    return 0;
}

// ログイン用ページとの受け渡しの確認用: 表示した URL をブラウザーで開いてログインすると、結果を表示する
if (args.Contains("--login"))
{
    var tmp = Path.Combine(Path.GetTempPath(), "nokori-login-" + Guid.NewGuid().ToString("N"));
    try
    {
        var x = new Auth(Endpoints.Dummy, new LocalFiles(tmp), Console.WriteLine);
        x.SetClient("123-abc.apps.googleusercontent.com");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await x.LoginAsync(limit.Token);
        Console.WriteLine($"ログイン結果: {x.HasLogin}");
        return 0;
    }
    finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
}

var fail = 0;
void Eq<T>(string name, T a, T b)
{
    var ok = EqualityComparer<T>.Default.Equals(a, b);
    if (!ok) fail++;
    Console.WriteLine($"{(ok ? "OK" : $"NG 実際:{a} 期待:{b}")} {name}");
}
string Throws(Action f) { try { f(); return ""; } catch (Exception e) { return e.GetType().Name; } }

var today = new DateOnly(2026, 12, 23);
Eq("今日は0日", Model.DaysUntil(today, today), 0);
Eq("年をまたぐ", Model.DaysUntil(new(2027, 1, 1), today), 9);
var s = new Item { Id = "a", Title = "x", Date = new(2026, 12, 25), CreatedAt = 1 };
var b = Model.Put([], s, 100);
var pc = Model.Put(b, s with { Title = "PC" }, 200);
var phone = Model.Put(b, s with { Title = "スマホ" }, 300);
Eq("新しい編集を採用", Model.Merge([pc, phone], 400)[0].Title, "スマホ");
Eq("順序に依存しない", Model.Serialize(Model.Merge([pc, phone], 400)), Model.Serialize(Model.Merge([phone, pc], 400)));
Eq("削除が伝わる", Model.Merge([phone, Model.Put(pc, s with { Deleted = true }, 500)], 600)[0].Deleted, true);
Eq("壊れたデータを空扱いしない", Throws(() => Model.Parse("{\"broken\":1}")), "InvalidDataException");
Eq("Web版と同じ形式", Model.Serialize(b), "{\"version\":1,\"items\":[{\"id\":\"a\",\"type\":\"schedule\",\"updatedAt\":100,\"title\":\"x\",\"note\":\"\",\"createdAt\":1,\"done\":false,\"date\":\"2026-12-25\"}]}");
const string Id = "123-abc.apps.googleusercontent.com";
Eq("予定の完了を保存する", Model.Parse(Model.Serialize([s with { Done = true }]))[0].Done, true);
Eq("IDの貼り付け", (ClientFile.ParseId($" {Id} "), ClientFile.ParseId($"https://x.test/#client={Id}")), (Id, Id));
Eq("シークレットの貼り間違いを検出", Throws(() => ClientFile.ParseId("GOCSPX-abc")), "InvalidDataException");

// 時刻と出社日（期待値は Web 版の test.js と同じ）
Item One(string extra) => Model.Parse($"{{\"version\":1,\"items\":[{{\"id\":\"a\",\"type\":\"schedule\",\"updatedAt\":1,\"title\":\"x\",\"note\":\"\",\"createdAt\":1,\"done\":false,{extra}}}]}}")[0];
string Items(params Item[] x) => Model.Serialize(x)["{\"version\":1,\"items\":".Length..^1];
Eq("時刻つきの保存形式", Items(One("\"date\":\"2026-12-25\",\"time\":\"09:00\",\"endTime\":\"10:30\",\"endDate\":\"2026-12-26\"")), "[{\"id\":\"a\",\"type\":\"schedule\",\"updatedAt\":1,\"title\":\"x\",\"note\":\"\",\"createdAt\":1,\"done\":false,\"endDate\":\"2026-12-26\",\"endTime\":\"10:30\",\"time\":\"09:00\",\"date\":\"2026-12-25\"}]");
Eq("おかしな時刻と終了を直す", (One("\"date\":\"2026-12-25\",\"time\":\"25:00\"").Time, One("\"date\":\"2026-12-25\",\"time\":\"10:00\",\"endTime\":\"09:00\"").EndTime, One("\"date\":\"2026-12-25\",\"endDate\":\"2026-12-01\"").EndDate), (null, new TimeOnly(10, 0), null));
var timed = One("\"date\":\"2026-12-25\",\"time\":\"14:00\",\"endTime\":\"15:00\"");
Eq("以前の版が時刻を落としても残る", Model.Merge([[timed], [One("\"date\":\"2026-12-25\"")]], 2)[0].Time, new TimeOnly(14, 0));
Eq("残り時間", string.Join(" ", new[] { "10:40", "12:00", "13:59", "14:00", "15:00" }.Select(t => Model.TimeLeft(timed, DateTime.Parse($"2026-12-25T{t}")))), "あと3時間20分 あと2時間 あと1分 進行中 終了");
string Hol(int y) => string.Join(" ", WorkDays.HolidaysOf(y).Keys.Order().Select(d => d.ToString("MM-dd")));
Eq("2026年の祝日", Hol(2026), "01-01 01-12 02-11 02-23 03-20 04-29 05-03 05-04 05-05 05-06 07-20 08-11 09-21 09-22 09-23 10-12 11-03 11-23");
Eq("2027年の祝日", Hol(2027), "01-01 01-11 02-11 02-23 03-21 03-22 04-29 05-03 05-04 05-05 07-19 08-11 09-20 09-23 10-11 11-03 11-23");
int? Cnt(Item[] x, string from, string to) => new WorkDays(x).Count(DateOnly.Parse(from), DateOnly.Parse(to));
Item Off(string d, string kind) => new() { Id = "dayoff:" + d, Type = "dayoff", UpdatedAt = 1, Date = DateOnly.Parse(d), Kind = kind };
var work = new Item { Id = "work", Type = "work", UpdatedAt = 1, Weekdays = 0b1010 };
Eq("平日だけ数える", Cnt([], "2026-12-23", "2026-12-28"), 3);
Eq("祝日を除く", Cnt([], "2026-12-30", "2027-01-04"), 2);
Eq("曜日の設定", Cnt([work], "2026-12-27", "2027-01-03"), 2);
Eq("会社休日・有休・出社する日", Cnt([Off("2026-12-29", "company"), Off("2026-12-30", "paid"), Off("2027-01-01", "work")], "2026-12-27", "2027-01-03"), 3);
const string Settings = "[{\"id\":\"work\",\"type\":\"work\",\"updatedAt\":1,\"weekdays\":[1,3],\"holidays\":false},{\"id\":\"dayoff:2026-12-29\",\"type\":\"dayoff\",\"updatedAt\":1,\"day\":\"2026-12-29\",\"kind\":\"paid\"}]";
Eq("設定の保存形式", Items(work, Off("2026-12-29", "paid")), Settings);
Eq("設定を読み直しても同じ", Items([.. Model.Parse($"{{\"version\":1,\"items\":{Settings}}}")]), Settings);

// ここからダミーのGoogleとの通し
using var http = new HttpClient();
Task Ctl(string p) => http.GetStringAsync("http://localhost:5179/__dummy/" + p);
async Task<string> Dump() => await http.GetStringAsync("http://localhost:5179/__dummy/dump");
await Ctl("reset");
var opened = 0;
var root = Path.Combine(Path.GetTempPath(), "nokori-test-" + Guid.NewGuid().ToString("N"));
Store Open(string name)
{
    var files = new LocalFiles(Path.Combine(root, name));
    // ブラウザーの代わりに、転送をたどって戻り先まで開く
    var auth = new Auth(Endpoints.Dummy, files, url => { opened++; _ = Browse(http, url); });
    return new Store(files, auth, new Drive(http, Endpoints.Dummy));
}
async Task Login(Store x)
{
    x.Auth.SetClient(Id);
    using var cts = new CancellationTokenSource(10000);
    await x.Auth.LoginAsync(cts.Token);
    await x.SyncAsync();
}
try
{
    var a = Open("pc");
    await a.SyncAsync();
    Eq("未設定", a.State, SyncState.Unconfigured);
    a.Put(s with { Title = "ログイン前" });
    await Login(a);
    Eq("ログインと初回保存", (a.State, a.IsDirty, (await Dump()).Contains("ログイン前")), (SyncState.Saved, false, true));
    var before = opened;
    var c = Open("pc");
    Eq("再起動しても控えが残る", c.Items.Count, 1);
    await c.SyncAsync();
    Eq("1時間以内の再起動ではログイン不要", (c.State, opened - before), (SyncState.Saved, 0));
    var d = Open("other");
    await Login(d);
    Eq("別の端末に届く", d.Items.Count, 1);
    d.Put(d.Items[0] with { Deleted = true });
    await d.SyncAsync();
    await c.SyncAsync();
    Eq("別の端末の削除が届く", c.Items.Single(i => i.Id == "a").Deleted, true);
    await Ctl("expire");
    before = opened;
    c.Put(new Item { Id = "m", IsMemo = true, Title = "切れた後", CreatedAt = 2 });
    await c.SyncAsync();
    Eq("期限切れなら再接続を求め、変更は残す", (c.State, c.IsDirty, opened - before), (SyncState.LoginRequired, true, 0));
    await Login(c);
    Eq("再接続で保存", (c.State, c.IsDirty, (await Dump()).Contains("切れた後")), (SyncState.Saved, false, true));
    c.Logout();
    Eq("ログアウト", (c.Items.Count, c.State), (0, SyncState.LoginRequired));
    Eq("ログイン情報は平文で残らない", Directory.GetFiles(root, "account.bin", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains(Id)), false);
}
finally { Directory.Delete(root, true); }
Console.WriteLine(fail == 0 ? "すべて成功" : $"{fail}件失敗");
return fail;
