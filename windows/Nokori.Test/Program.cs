// 使い方: 先に serve.ps1 -Dummy を起動し、dotnet run --project windows/Nokori.Test
using Nokori.Core;
using System.Net.Http;

// アプリの画面と同じく、待った後の続きを1本の流れで順に動かす
SynchronizationContext.SetSynchronizationContext(new OneThread());
await Task.Yield();

// ブラウザーの代わり: ログイン画面を開き、転送をたどって戻り先まで行く。その前に、実際のブラウザーがする余計な接続もする
static async Task Browse(HttpClient h, string url)
{
    var back = new Uri(System.Web.HttpUtility.ParseQueryString(new Uri(url).Query)["redirect_uri"]!);
    using var silent = new System.Net.Sockets.TcpClient();
    await silent.ConnectAsync(back.Host, back.Port);
    using var icon = h.GetAsync(new Uri(back, "favicon.ico"));
    using var fake = h.GetAsync(new Uri(back, "?code=x&state=wrong"));
    using var res = await h.GetAsync(url);
}


// 画面の確認用: ダミー版アプリの保存場所に、ログイン済みの状態と見本データを作る
// 使い方: --open 名前 パスワード 。ダミーに今あるデータを開いて題名を出す（Web 版との行き来の確認用）
if (args is ["--open", var who, var pass])
{
    using var h = new HttpClient();
    var folder = Path.Combine(Path.GetTempPath(), "nokori-open-" + Guid.NewGuid().ToString("N"));
    var f = new LocalFiles(folder);
    var au = new Auth(h, Endpoints.Dummy, f, url => _ = Browse(h, url));
    au.SetClient("123-abc.apps.googleusercontent.com", "dummy-secret");
    await au.LoginAsync(CancellationToken.None);
    var st = new Store(f, au, new Drive(h, Endpoints.Dummy));
    st.ConfirmNew = _ => Task.FromResult(true);
    st.SetUser(who, pass);
    await st.SyncAsync();
    Console.WriteLine($"{st.State} {st.Detail} [{string.Join(",", st.Items.Where(i => !i.Deleted).Select(i => i.Title))}]");
    Directory.Delete(folder, true);
    return 0;
}
// 使い方: --reset 名前 パスワード 。ダミーのユーザー一覧を出し、初期化する。名前が - なら一覧だけ
if (args is ["--reset", var whom, var renewed])
{
    using var h = new HttpClient();
    var folder = Path.Combine(Path.GetTempPath(), "nokori-open-" + Guid.NewGuid().ToString("N"));
    var au = new Auth(h, Endpoints.Dummy, new LocalFiles(folder), url => _ = Browse(h, url));
    au.SetClient("123-abc.apps.googleusercontent.com", "dummy-secret");
    await au.LoginAsync(CancellationToken.None);
    var tool = new ResetTool(au, new Drive(h, Endpoints.Dummy));
    Console.WriteLine(string.Join(" / ", (await tool.ListAsync()).Select(m => $"{m.User}:{(m.Problem == "" ? "初期化できる" : m.Problem)}")));
    if (whom != "-") await tool.ResetAsync(whom, renewed);
    Directory.Delete(folder, true);
    return 0;
}
if (args.Contains("--seed"))
{
    using var h = new HttpClient();
    await h.GetStringAsync("http://localhost:5179/__dummy/reset");
    var folder = Path.Combine(Path.GetTempPath(), "Nokori-dummy");
    if (Directory.Exists(folder)) Directory.Delete(folder, true);
    var f = new LocalFiles(folder);
    var au = new Auth(h, Endpoints.Dummy, f, url => _ = Browse(h, url));
    au.SetClient("123-abc.apps.googleusercontent.com", "dummy-secret");
    await au.LoginAsync(CancellationToken.None);
    var st = new Store(f, au, new Drive(h, Endpoints.Dummy));
    var t = DateOnly.FromDateTime(DateTime.Now);
    foreach (var (title, days, note) in new[] { ("大掃除", 0, "換気扇と窓"), ("年賀状を投函", 2, ""), ("車検", 45, "予約番号と車検証を持っていく"), ("運転免許の更新", 1240, ""), ("歯医者", -5, "") })
        { st.Put(new Item { Id = Guid.NewGuid().ToString(), Title = title, Note = note, Date = t.AddDays(days), CreatedAt = Model.Now }); await st.SyncAsync(); }
    foreach (var (title, done, note) in new[] { ("プリンターのインクを買う", false, "BCI-381 黒\n予備も1つ"), ("写真の整理", false, ""), ("保険証の住所変更", true, "") })
        { st.Put(new Item { Id = Guid.NewGuid().ToString(), IsMemo = true, Title = title, Note = note, Done = done, CreatedAt = Model.Now }); await st.SyncAsync(); }
    st.Put(new Item { Id = "due1", IsMemo = true, Title = "ごみ袋を買う", Due = t, CreatedAt = 1 }, new Item { Id = "due2", IsMemo = true, Title = "図書館に本を返す", Due = t.AddDays(-2), CreatedAt = 2 },
        new Item { Id = "due3", IsMemo = true, Title = "灯油を頼む", Due = t.AddDays(3), CreatedAt = 3 });
    Stage Mark(double amount, string color, bool back = true) => new(true, amount, false, back, color);
    st.Put(new Item { Id = "timed", Title = "打合せ", Date = t.AddDays(16), Time = new(14, 0), CreatedAt = 1 },
        new Item { Id = "late", Title = "夕食", Date = t, Time = new(23, 50), CreatedAt = 1 },
        new Item { Id = "retire", Title = "定年退職", Date = new(2029, 3, 31), Pin = 1, CreatedAt = 1 },
        new Item { Id = "exam", Title = "試験", Date = t.AddDays(60), Pin = 2, CreatedAt = 1 },
        new Item { Id = "c1", Title = "見積もり提出", Date = t.AddDays(3), Stages = [Mark(7, "#ffe0b2")], CreatedAt = 1 },
        new Item { Id = "c2", Title = "濃い背景", Date = t.AddDays(4), Stages = [Mark(7, "#1a3a6b")], CreatedAt = 1 },
        new Item { Id = "c3", Title = "文字の色", Date = t.AddDays(5), Stages = [Mark(7, "#c2185b", false)], CreatedAt = 1 },
        new Item { Id = WorkDays.DayoffId(t.AddDays(7)), Type = "dayoff", Date = t.AddDays(7), Kind = "paid" },
        new Item { Id = "goals", Type = "goals", Goals = "早寝早起き\n毎日30分歩く http://localhost:5179/?goal\nあせらず、くらべず、あきらめず" },
        new Item { Id = "l1", Title = "リンクの予定 http://localhost:5179/?title", Note = "資料はhttp://localhost:5179/?noteを見る", Date = t.AddDays(6), Stages = [Mark(7, "#1a3a6b")], CreatedAt = 1 },
        new Item { Id = "l2", IsMemo = true, Title = "リンクの備忘録", Note = "地図 http://localhost:5179/?memo\nもう1つ www.example.com", CreatedAt = 1 },
        new Item { Id = "l3", IsMemo = true, Done = true, Title = "済んだリンク http://localhost:5179/?done", CreatedAt = 1 });
    await st.SyncAsync();
    st.ConfirmNew = _ => Task.FromResult(true);
    st.SetUser("太郎", "taro-pass-1");
    await st.SyncAsync();
    Console.WriteLine($"{st.State} {st.Items.Count}件");
    return 0;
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
Eq("IDの貼り付け", (ClientFile.ParseId($" {Id} "), ClientFile.ParseSecret(" GOCSPX-abc ")), (Id, "GOCSPX-abc"));
Eq("IDとシークレットの入れ違いを検出", (Throws(() => ClientFile.ParseId("GOCSPX-abc")), Throws(() => ClientFile.ParseSecret(Id))), ("InvalidDataException", "InvalidDataException"));

// 時刻と出社日（期待値は Web 版の test.js と同じ）
Item One(string extra) => Model.Parse($"{{\"version\":1,\"items\":[{{\"id\":\"a\",\"type\":\"schedule\",\"updatedAt\":1,\"title\":\"x\",\"note\":\"\",\"createdAt\":1,\"done\":false,{extra}}}]}}")[0];
string Items(params Item[] x) => Model.Serialize(x)["{\"version\":1,\"items\":".Length..^1];
const string At = "\"date\":\"2026-12-25\"", Orange = "\"color\":\"#ffe0b2\"";
string St(string amount, string hours) => $"{{\"on\":true,\"amount\":{amount},\"hours\":{hours},\"bg\":true,{Orange}}}";
Eq("時刻・段階・固定の保存形式", Items(One($"{At},\"pin\":2,\"time\":\"09:00\",\"stages\":[{St("7.5", "false").Replace("ffe0b2", "FFE0B2")},{St("3", "true").Replace("\"bg\":true", "\"bg\":false")}]")), "[{\"id\":\"a\",\"type\":\"schedule\",\"updatedAt\":1,\"title\":\"x\",\"note\":\"\",\"createdAt\":1,\"done\":false,\"time\":\"09:00\",\"stages\":[{\"on\":true,\"amount\":7.5,\"hours\":false,\"bg\":true,\"color\":\"#ffe0b2\"},{\"on\":true,\"amount\":3,\"hours\":true,\"bg\":false,\"color\":\"#ffe0b2\"}],\"pin\":2,\"date\":\"2026-12-25\"}]");
Eq("以前の期間つき予定は、終わりが締め切り", One($"{At},\"time\":\"09:00\",\"endTime\":\"10:30\",\"endDate\":\"2026-12-26\"").Deadline, new DateTime(2026, 12, 26, 10, 30, 0));
Eq("以前の1日の予定は、開始時刻のまま", One($"{At},\"time\":\"09:00\",\"endTime\":\"10:30\"").Deadline, new DateTime(2026, 12, 25, 9, 0, 0));
Eq("おかしな値を除く", (One($"{At},\"time\":\"25:00\"").Time, One($"{At},\"stages\":[{St("1", "false").Replace("\"on\":true", "\"on\":false")}]").Stages, One($"{At},\"pin\":\"x\"").Pin), (null, null, null));
foreach (var (name, extra) in new[] { ("時刻", "\"time\":\"09:00\""), ("段階", $"\"stages\":[{St("1", "false")}]"), ("固定", "\"pin\":1") })
    Eq($"以前の版が{name}を落としても残る", Items(Model.Merge([[One(At)], [One($"{At},{extra}")]], 2)[0]), Items(One($"{At},{extra}")));
// 備忘録の日にち
Item Due(string id, string? due, bool done = false) => new() { Id = id, IsMemo = true, Title = "x", UpdatedAt = 1, CreatedAt = 1, Done = done, Due = due is null ? null : DateOnly.Parse(due) };
const string DueJson = "{\"id\":\"m\",\"type\":\"memo\",\"updatedAt\":1,\"title\":\"x\",\"note\":\"\",\"createdAt\":1,\"due\":\"2026-12-25\",\"done\":false}";
Eq("備忘録の日にちの保存形式", Items(Due("m", "2026-12-25")), $"[{DueJson}]");
Eq("備忘録の日にちを読む", Items([.. Model.Parse($"{{\"version\":1,\"items\":[{DueJson}]}}")]), $"[{DueJson}]");
Eq("日にちはなくてもよい", Model.Parse($"{{\"version\":1,\"items\":[{DueJson.Replace("12-25", "02-30")}]}}")[0].Due, null);
Eq("以前の版が日にちを落としても残る", (Model.Merge([[Due("m", null)], [Due("m", "2026-12-25")]], 2)[0].Due, Model.Merge([[Due("m", "2026-12-25")], [Due("m", null)]], 2)[0].Due), (new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 25)));
Item[] dues = [Due("a", "2026-12-25"), Due("b", "2026-12-24"), Due("c", "2026-12-26"), Due("d", null), Due("e", "2026-12-25", true)];
Eq("日にちになった未完了の備忘録", (string.Concat(Model.DueMemos([.. dues, s], new(2026, 12, 25)).Select(i => i.Id)), Model.DueMemos(dues, new(2026, 12, 23)).Count), ("ba", 0));
// 目標（期待値は Web 版の test.js と同じ）
Item Goal(string text) => new() { Id = "goals", Type = "goals", UpdatedAt = 1, Goals = text };
const string GoalJson = "[{\"id\":\"goals\",\"type\":\"goals\",\"updatedAt\":1,\"text\":\"早起き\\n歩く\"}]";
Eq("目標の保存形式", Items(Goal("早起き\n歩く")), GoalJson);
Eq("目標を読む", Items([.. Model.Parse($"{{\"version\":1,\"items\":{GoalJson}}}")]), GoalJson);
var three = Model.GoalLines([Goal(" 早起き \n\n歩く\r\n　\n読書")]);
Eq("目標を1行ずつに分け、空の行を除く", (string.Join(",", three), Model.GoalLines([]).Length, Model.GoalLines([Goal("x") with { Deleted = true }]).Length), ("早起き,歩く,読書", 0, 0));
// 文章の中のリンク（期待値は Web 版の test.js と同じ）
string Links(string x) => string.Concat(Model.LinkParts(x).Select(p => p.Url is null ? p.Text : $"[{p.Text}{(p.Url == p.Text ? "" : $"→{p.Url}")}]"));
Eq("リンク：日本語の間のURL", Links("資料はhttps://example.com/a?b=1&c=%E3%81%82#dを見る"), "資料は[https://example.com/a?b=1&c=%E3%81%82#d]を見る");
Eq("リンク：複数と改行", Links("http://a.jp/\nHTTPS://B.jp 終わり"), "[http://a.jp/]\n[HTTPS://B.jp] 終わり");
Eq("リンク：wwwから始まる", Links("www.example.com。"), "[www.example.com→https://www.example.com]。");
Eq("リンク：文の記号とかっこは除く", Links("(https://a.jp/x). https://a.jp/w_(y), 「https://a.jp」"), "([https://a.jp/x]). [https://a.jp/w_(y)], 「[https://a.jp]」");
Eq("リンク：URLでないもの", Links("javascript:alert(1) file:///c:/a https:// <b>x</b>"), "javascript:alert(1) file:///c:/a https:// <b>x</b>");
Eq("リンク：空と、リンクなし", (Model.LinkParts("").Count, Links("歩く")), (0, "歩く"));
// バックアップからの復旧（期待値は Web 版の test.js と同じ）
Item M2(string id, string title, long updated, bool deleted = false) => Due(id, null) with { Title = title, UpdatedAt = updated, Deleted = deleted };
Item[] old = [M2("a", "前", 1), M2("b", "同じ", 1), M2("c", "消した", 1), M2("d", "", 1, true)];
List<Item> cur = [M2("a", "後", 5), M2("b", "同じ", 9), M2("c", "", 5, true), M2("d", "戻した", 5), M2("e", "増えた", 5)];
var back = Model.RestoreChanges(cur, old).Aggregate(cur, (l, i) => Model.Put(l, i, 3));
Eq("復旧で変わる項目", string.Join(" ", Model.RestoreChanges(cur, old).Select(i => i.Id + (i.Deleted ? "×" : ""))), "a c d× e×");
Eq("復旧するとバックアップの内容になる", (string.Join(",", back.Where(i => !i.Deleted).OrderBy(i => i.Id).Select(i => i.Title)), Model.RestoreChanges(back, old).Length), ("前,同じ,消した", 0));
Eq("復旧した内容は、他の端末の前の内容に勝つ", Model.Merge([cur, back], 10).Count(i => !i.Deleted), 3);
DateTime T(string t) => DateTime.Parse(t);
var ev = One($"{At},\"time\":\"14:00\"");
Eq("残り時間", string.Join(" ", new[] { "24T14:00", "25T10:40", "25T12:00", "25T13:59", "25T14:00", "25T14:01" }.Select(t => Model.TimeLeft(ev, T($"2026-12-{t}")))), " あと3時間20分 あと2時間 あと1分 あと0分 ");
Eq("期限経過は時刻で決まる", (Model.IsExpired(ev, T("2026-12-25T14:00")), Model.IsExpired(ev, T("2026-12-25T14:01")), Model.IsExpired(One(At), T("2026-12-25T23:59")), Model.IsExpired(One(At), T("2026-12-26T00:00"))), (false, true, false, true));
var al = One($"{At},\"time\":\"12:00\",\"stages\":[{St("7", "false")},{St("3", "true")}]");
Eq("期日前の表示", string.Join(" ", new[] { "17T12:00", "18T12:00", "23T12:00", "25T09:00", "25T13:00" }.Select(t => Model.ActiveStage(al, T($"2026-12-{t}"))?.Amount.ToString() ?? "-")), "- 7 7 3 3");
Item P(string id, string date, int? pin = null) => new() { Id = id, Title = id, UpdatedAt = 1, CreatedAt = 1, Date = DateOnly.Parse(date), Pin = pin };
Item[] pins = [P("A", "2029-01-01", 1), P("B", "2028-01-01", 2), P("C", "2027-01-01"), P("D", "2027-02-01")];
var prefs = new Item { Id = "prefs", Type = "prefs", UpdatedAt = 1 };
string Ids(Item p) => string.Concat(Model.Order([.. pins, p], new WorkDays([.. pins, p]), today).Select(i => i.Id));
Eq("固定が先。残りを並べ替え", (Ids(prefs), Ids(prefs with { Desc = true }), Ids(prefs with { Sort = "total", Desc = true })), ("ABCD", "ABDC", "ABDC"));
Eq("固定の並べ替え", string.Join(" ", Model.MovePin(pins, "B", "A", false).Select(i => i.Id + i.Pin)), "B1 A2");
Eq("固定していないものへは動かない", (Model.MovePin(pins, "A", "C", true).Length, Model.MovePin(pins, "C", "A", true).Length, Model.MovePin(pins, "A", "A", true).Length), (0, 0, 0));
Eq("固定の付け外し", (Model.TogglePin(pins, pins[2]).Pin, Model.TogglePin(pins, pins[0]).Pin), (3, null));
string Hol(int y) => string.Join(" ", WorkDays.HolidaysOf(y).Keys.Order().Select(d => d.ToString("MM-dd")));
Eq("2026年の祝日", Hol(2026), "01-01 01-12 02-11 02-23 03-20 04-29 05-03 05-04 05-05 05-06 07-20 08-11 09-21 09-22 09-23 10-12 11-03 11-23");
Eq("2027年の祝日", Hol(2027), "01-01 01-11 02-11 02-23 03-21 03-22 04-29 05-03 05-04 05-05 07-19 08-11 09-20 09-23 10-11 11-03 11-23");
string Cnt(Item[] x, string from, string to) => new WorkDays(x).Count(DateOnly.Parse(from), DateOnly.Parse(to)) is var c ? $"{c.Total} {c.Business} {c.Office}" : "";
Item Off(string d, string kind) => new() { Id = "dayoff:" + d, Type = "dayoff", UpdatedAt = 1, Date = DateOnly.Parse(d), Kind = kind };
var incl = prefs with { Include = true };
Eq("全日数と土日祝を除く日数", (Cnt([], "2026-11-26", "2029-03-31"), Cnt([], "2027-03-19", "2027-03-22")), ("856 576 230", "3 0 0"));
Eq("基準日も含める", Cnt([incl], "2026-11-26", "2029-03-31"), "857 577 231");
Eq("過去と当日は0日", (Cnt([], "2026-11-26", "2026-11-25"), Cnt([], "2026-11-26", "2026-11-26"), Cnt([incl], "2026-11-26", "2026-11-26")), ("0 0 0", "0 0 0", "1 1 0"));
Eq("会社休日・有休を除く。土日と重なっても二重に引かない", Cnt([Off("2026-11-28", "company"), Off("2026-11-30", "paid")], "2026-11-26", "2026-11-30"), "4 1 0");
Eq("以前の「出社する日」は数え方に使わない", Cnt([Off("2026-11-28", "work")], "2026-11-26", "2026-11-30"), "4 2 1");
Eq("週の出社日数", string.Join(" ", new[] { 0, 0.5, 3, 5 }.Select(p => Cnt([prefs with { Pace = p }], "2026-12-23", "2026-12-30").Split(' ')[2])), "0 1 3 5");
Eq("以前の曜日の設定を引き継ぐ", new WorkDays([new Item { Id = "work", Type = "work", Weekdays = 0b101010 }]).Prefs.Pace, 3);
Eq("遠すぎる日", Cnt([], "2026-01-01", "2099-01-01").EndsWith("  "), true);
string Csv(IEnumerable<string> days) => string.Join("\r\n", ["国民の祝日・休日月日,名称", "2025/1/1,元日", .. days.Select(d => $"2027/{d},x")]);
var got = WorkDays.ParseHolidayCsv(Csv(["1/4", .. Enumerable.Range(1, 15).Select(i => $"8/{i}")]));
Eq("祝日CSVを読む", (got.Length, got[0].Id, got[0].Days.Length, got[0].Days[0]), (1, "holidays:2027", 16, new DateOnly(2027, 1, 4)));
Eq("CSVの年は公式の祝日に置き換える", (Cnt(got, "2027-01-03", "2027-01-04"), Cnt(got, "2027-01-10", "2027-01-11"), Cnt([], "2027-01-10", "2027-01-11")), ("1 0 0", "1 1 0", "1 0 0"));
Eq("1年分そろわないCSVを断る", Throws(() => WorkDays.ParseHolidayCsv(Csv(["1/1"]))), "InvalidDataException");
Eq("暫定の年", (new WorkDays([]).Official, new WorkDays([new Item { Id = "holidays:2028", Type = "holidays", Days = [new(2028, 1, 1)] }]).Official), (2027, 2028));
const string Settings = "[{\"id\":\"prefs\",\"type\":\"prefs\",\"updatedAt\":1,\"pace\":2.5,\"include\":true,\"sort\":\"office\",\"desc\":true},{\"id\":\"dayoff:2026-12-29\",\"type\":\"dayoff\",\"updatedAt\":1,\"day\":\"2026-12-29\",\"kind\":\"paid\"},{\"id\":\"holidays:2027\",\"type\":\"holidays\",\"updatedAt\":1,\"days\":[\"2027-01-01\"]}]";
Eq("設定の保存形式", Items(prefs with { Pace = 2.5, Include = true, Sort = "office", Desc = true }, Off("2026-12-29", "paid"), new Item { Id = "holidays:2027", Type = "holidays", UpdatedAt = 1, Days = [new(2027, 1, 1)] }), Settings);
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
    var auth = new Auth(http, Endpoints.Dummy, files, url => { opened++; _ = Browse(http, url); });
    return new Store(files, auth, new Drive(http, Endpoints.Dummy));
}
async Task Login(Store x)
{
    x.Auth.SetClient(Id, "dummy-secret");
    using var cts = new CancellationTokenSource(10000);
    await x.Auth.LoginAsync(cts.Token);
    await x.SyncAsync();
}
try
{
    var a = Open("pc");
    await a.SyncAsync();
    Eq("未設定", a.State, SyncState.Unconfigured);
    a.Auth.SetClient(Id, "");
    await a.SyncAsync();
    Eq("以前の方式のIDだけなら未設定", a.State, SyncState.Unconfigured);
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
    await UserTests();
    await BackupTests();
    c.Logout();
    Eq("ログアウト", (c.Items.Count, c.State), (0, SyncState.LoginRequired));
    Eq("ログイン情報は平文で残らない", Directory.GetFiles(root, "account.bin", SearchOption.AllDirectories).Any(f => File.ReadAllText(f) is var x && (x.Contains(Id) || x.Contains("dummy-secret"))), false);
}
finally { Directory.Delete(root, true); }

async Task<bool> Fails(Func<Task> f) { try { await f(); return false; } catch (InvalidDataException) { return true; } }
async Task<string> AllNames() => await http.GetStringAsync("http://localhost:5179/__dummy/names");
async Task<string> Names() => string.Join("\n", (await AllNames()).Split('\n').Where(n => !n.StartsWith("nokori-backup-")));
string Titles(Store x) => string.Join(",", x.Items.Where(i => !i.Deleted).Select(i => i.Title).Order(StringComparer.Ordinal));
Item Memo(string id, string title) => new() { Id = id, IsMemo = true, Title = title, CreatedAt = 1 };
async Task BackupTests()
{
    await Ctl("reset");
    var (a, b) = (Open("k1"), Open("k2"));
    async Task<int> Count() => (await AllNames()).Split('\n').Count(n => n.StartsWith("nokori-backup-"));
    async Task Save(Store x, string title)
    {
        x.Put(Memo("a", title));
        await x.SyncAsync();
    }
    foreach (var (x, name) in new[] { (a, "太郎"), (b, "花子") })
    {
        x.ConfirmNew = _ => Task.FromResult(true);
        await Login(x);
        x.SetUser(name, "backup-pass-1");
        await x.SyncAsync();
    }
    Eq("登録しただけではバックアップしない", (await a.ListBackupsAsync()).Count, 0);
    await Save(a, "1");
    await a.SyncAsync();
    Eq("変更がなければ増えない", await Count(), 1);
    foreach (var i in Enumerable.Range(2, 4)) await Save(a, $"{i}");
    async Task<string> History(Store x) => string.Join(",", (await x.ListBackupsAsync()).Select(l => string.Concat(l.Items.Where(i => !i.Deleted).Select(i => i.Title))));
    Eq("一つ前の内容が、新しい順に残る", await History(a), "4,3,2,1,");
    await Save(b, "花");
    Eq("人ごとに分かれる", (await History(b), await History(a)), ("", "4,3,2,1,"));
    foreach (var i in Enumerable.Range(6, 7)) await Save(a, $"{i}");
    Eq("10個を超えたら古いものから消える", (await History(a), await Count()), ("11,10,9,8,7,6,5,4,3,2", 11));
    var dump = await Dump();
    Eq("バックアップは暗号化され、鍵を含まない", dump.Split("\"salt\"").Length - 1, 2);
    var target = (await a.ListBackupsAsync())[4];
    a.Put(Memo("x", "増えた"));
    Eq("保存前は復旧しない", Throws(() => a.Restore(target)), "InvalidDataException");
    await a.SyncAsync();
    a.Restore(target);
    await a.SyncAsync();
    var d = Open("k3");
    await Login(d);
    d.SetUser("太郎", "backup-pass-1");
    await d.SyncAsync();
    Eq("復旧した内容が他の端末にも届く", (Titles(a), Titles(d), a.State), ("7", "7", SyncState.Saved));
    Eq("復旧する前の内容にも戻せる", Titles2((await d.ListBackupsAsync())[0]), "12,増えた");
    var tool = new ResetTool(a.Auth, new Drive(http, Endpoints.Dummy));
    await tool.ResetAsync("太郎", "backup-pass-2");
    Eq("パスワードを初期化しても開ける", (await a.ListBackupsAsync()).Count, 10);
}
string Titles2(Backup x) => string.Join(",", x.Items.Where(i => !i.Deleted).Select(i => i.Title).Order(StringComparer.Ordinal));
async Task UserTests()
{
    const string Taro = "taro-パスワード", Hana = "hana-pass-1";
    await Ctl("reset");
    var (a, b) = (Open("u1"), Open("u2"));
    a.ConfirmNew = _ => Task.FromResult(false);
    b.ConfirmNew = _ => Task.FromResult(true);
    await Login(a);
    a.Put(Memo("a", "前から"));
    await a.SyncAsync();
    await Login(b);
    Eq("登録前は名前なしのファイル", await Names(), "nokori-data.json");
    a.SetUser("太郎", Taro);
    Eq("登録した直後も前の内容が見える", Titles(a), "前から");
    await a.SyncAsync();
    Eq("「やめる」なら登録しない", (a.State, await Names(), Titles(a)), (SyncState.PasswordRequired, "nokori-data.json", "前から"));
    a.ConfirmNew = _ => Task.FromResult(true);
    a.SetUser("太郎", Taro);
    await a.SyncAsync();
    Eq("最初に登録した人が前のデータを引き継ぎ、初期化用の鍵ができる", (await Names(), Titles(a), a.State), ("nokori-data-太郎.json\nnokori-admin.json", "前から", SyncState.Saved));
    Eq("クラウドの中身は読めない", (await Dump()).Contains("前から"), false);
    await b.SyncAsync();
    Eq("他の端末には名前を求める", (b.State, string.Join(",", b.Users)), (SyncState.UserRequired, "太郎"));
    b.SetUser("太郎", "wrong-password");
    await b.SyncAsync();
    Eq("違うパスワードでは開けない", (b.State, b.Detail, b.Auth.Account.Key), (SyncState.PasswordRequired, "「太郎」のパスワードが違います", ""));
    b.SetUser("花子", Hana);
    await b.SyncAsync();
    Eq("別の人には見えない", (Titles(b), b.State), ("", SyncState.Saved));
    b.Put(Memo("h", "花子の用事"));
    await b.SyncAsync();
    await a.SyncAsync();
    Eq("人ごとに別のファイル", (Titles(a), Titles(b), (await Names()).Split('\n').Length), ("前から", "花子の用事", 3));
    var d = Open("u3");
    await Login(d);
    d.SetUser("花子", Hana);
    await d.SyncAsync();
    Eq("他の端末でもパスワードで開ける", Titles(d), "花子の用事");
    var tool = new ResetTool(a.Auth, new Drive(http, Endpoints.Dummy));
    async Task<string> List() => string.Join(",", (await tool.ListAsync()).Select(m => m.User + (m.Problem == "" ? "" : "×")));
    Eq("初期化アプリの一覧", await List(), "太郎,花子");
    Eq("いない人は初期化できない", await Fails(() => tool.ResetAsync("次郎", "reset-pass-1")), true);
    await tool.ResetAsync("花子", "reset-pass-1");
    d.Put(Memo("h2", "初期化の後"));
    await d.SyncAsync();
    Eq("初期化しても、使っている端末はそのまま使える", d.State, SyncState.Saved);
    var e1 = Open("u4");
    await Login(e1);
    e1.SetUser("花子", Hana);
    await e1.SyncAsync();
    Eq("初期化すると、前のパスワードでは開けない", e1.State, SyncState.PasswordRequired);
    e1.SetUser("花子", "reset-pass-1");
    await e1.SyncAsync();
    Eq("初期化したパスワードで、データが残っている", Titles(e1), "初期化の後,花子の用事");
    await e1.ChangePasswordAsync(Hana);
    var e2 = Open("u5");
    await Login(e2);
    e2.SetUser("花子", Hana);
    await e2.SyncAsync();
    Eq("自分で変えたパスワードで開ける", (e2.State, Titles(e2)), (SyncState.Saved, "初期化の後,花子の用事"));

    // 以前の版: 最初にパスワードを付けた太郎が管理者で、秘密鍵は太郎のデータの鍵で暗号化され、太郎の分は包まれていない
    var (drive, token) = (new Drive(http, Endpoints.Dummy), a.Auth.GetAccessToken());
    var (cloud, adminId) = await drive.ListAsync(token, default);
    var now = Vault.ParseFile(await drive.DownloadAsync(token, adminId!, default));
    var before = new System.Text.Json.Nodes.JsonObject
    {
        ["version"] = 1, ["id"] = (string)now["id"]!, ["user"] = "太郎", ["publicKey"] = (string)now["publicKey"]!,
        ["privateKey"] = Vault.Seal(a.Auth.Account.Key, Convert.FromBase64String((string)now["privateKey"]!)),
    };
    await drive.UpdateAsync(token, adminId!, before.ToJsonString(), default);
    var taroFile = cloud.Single(f => f.User == "太郎").Id;
    var taroRaw = Vault.ParseFile(await drive.DownloadAsync(token, taroFile, default));
    taroRaw["admin"] = null;
    await drive.UpdateAsync(token, taroFile, taroRaw.ToJsonString(), default);
    Eq("以前の版の管理者のままなら、まだ初期化できない", (await List(), await Fails(() => tool.ResetAsync("花子", Hana))), ("太郎×,花子×", true));
    a = Open("u1");
    await a.SyncAsync();
    Eq("以前の管理者が開くと、全員を初期化できる", (a.State, await List()), (SyncState.Saved, "太郎,花子"));
    await tool.ResetAsync("太郎", Taro);
    await tool.ResetAsync("花子", Hana);
    before["privateKey"] = Vault.Seal(Vault.NewKey(), [1]);
    await drive.UpdateAsync(token, adminId!, before.ToJsonString(), default);
    a = Open("u1");
    await a.SyncAsync();
    await d.SyncAsync();
    var (_, nextId) = await drive.ListAsync(token, default);
    Eq("以前の鍵を直せない時は作り直す", (a.State, nextId != adminId, (await Names()).Split('\n').Length, await List()), (SyncState.Saved, true, 3, "太郎,花子"));
    d.Put(d.Items.Single(i => i.Id == "h2") with { Deleted = true });
    await d.SyncAsync();
    await b.SyncAsync();
    b.Put(Memo("dirty", "未保存"));
    await Ctl("expire");
    await b.SyncAsync();
    Eq("未保存の変更があれば切り替えない", Throws(() => b.SetUser("太郎", Taro)), "InvalidDataException");
    await Login(b);
    b.Put(b.Items.Single(i => i.Id == "dirty") with { Deleted = true });
    await b.SyncAsync();
    await Login(a);
    b.SetUser("太郎", Taro);
    await b.SyncAsync();
    Eq("同じ名前なら同じ内容", Titles(b), "前から");

    // 起動時の確認
    int asked = 0;
    Store Restart(bool answer)
    {
        var x = Open("u2");
        x.ConfirmUpdate = n => { asked = n; return Task.FromResult(answer); };
        return x;
    }
    b = Restart(false);
    await b.SyncAsync();
    Eq("更新がなければ尋ねない", (asked, b.State), (0, SyncState.Saved));
    a.Put(Memo("n", "追加"), a.Items.Single(i => i.Id == "a") with { Title = "変更" });
    await a.SyncAsync();
    b = Restart(false);
    await b.SyncAsync();
    Eq("更新しない", (asked, Titles(b), b.State), (2, "前から", SyncState.Held));
    b.Put(Memo("k", "手元"));
    await b.SyncAsync();
    Eq("更新しない間も手元の変更は保存する", (Titles(b), b.IsDirty, b.State), ("前から,手元", false, SyncState.Held));
    await a.SyncAsync();
    Eq("クラウドの更新は消えない", Titles(a), "変更,手元,追加");
    await b.AdoptAsync();
    Eq("後から更新", (Titles(b), b.State), ("変更,手元,追加", SyncState.Saved));
    a.Put(Memo("z", "また追加"));
    await a.SyncAsync();
    asked = 0;
    b = Restart(true);
    await b.SyncAsync();
    Eq("更新する", (asked, Titles(b).Contains("また追加"), b.State), (1, true, SyncState.Saved));
    var switching = b.SyncAsync();
    b.SetUser("花子", Hana);
    await b.SyncAsync();
    await switching;
    Eq("同期中に切り替えても混ざらない", (Titles(b), Titles(a).Contains("花子")), ("花子の用事", false));
    await a.SyncAsync();
    Eq("切り替え後も太郎のデータは無事", Titles(a), "また追加,変更,手元,追加");
    b.Logout();
    Eq("ログアウトで、切り替えた全員の控えを消す", (Directory.GetFiles(Path.Combine(root, "u2"), "data-*").Length, b.Auth.Account.User), (0, ""));
    Eq("使えない名前", Throws(() => ClientFile.ParseUser("a/b")), "InvalidDataException");
}
Console.WriteLine(fail == 0 ? "すべて成功" : $"{fail}件失敗");
return fail;

sealed class OneThread : SynchronizationContext
{
    readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Run, object? State)> queue = [];

    public OneThread() => new Thread(() =>
    {
        SetSynchronizationContext(this);
        foreach (var (run, state) in queue.GetConsumingEnumerable()) run(state);
    }) { IsBackground = true }.Start();

    public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));
}
