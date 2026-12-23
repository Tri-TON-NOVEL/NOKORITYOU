// 使い方: 先に serve.ps1 -Dummy を起動し、dotnet run --project windows/Nokori.Test
using Nokori.Core;
using System.Net.Http;

// ブラウザーの代わり: 転送をたどり、戻り先のページと同じように結果を送り直す
static async Task Browse(HttpClient h, string url)
{
    using var res = await h.GetAsync(url);
    var end = res.RequestMessage!.RequestUri!;
    var result = end.Fragment != "" ? end.Fragment[1..] : end.Query[1..];
    await h.PostAsync(Auth.RedirectUri + "result", new StringContent(result));
}

// 画面の確認用: ダミー版アプリの保存場所に、ログイン済みの状態と見本データを作る
if (args.Contains("--seed") || args.Contains("--seed-id"))
{
    using var h = new HttpClient();
    await h.GetStringAsync("http://localhost:5179/__dummy/reset");
    var folder = Path.Combine(Path.GetTempPath(), "Nokori-dummy");
    if (Directory.Exists(folder)) Directory.Delete(folder, true);
    var f = new LocalFiles(folder);
    var au = new Auth(h, Endpoints.Dummy, f, url => _ = Browse(h, url));
    au.SetClient("123-abc.apps.googleusercontent.com", args.Contains("--seed-id") ? "" : "secret");
    await au.LoginAsync(false, CancellationToken.None);
    var st = new Store(f, au, new Drive(h, Endpoints.Dummy));
    var t = DateOnly.FromDateTime(DateTime.Now);
    foreach (var (title, days, note) in new[] { ("大掃除", 0, "換気扇と窓"), ("年賀状を投函", 2, ""), ("車検", 45, "予約番号と車検証を持っていく"), ("運転免許の更新", 1240, ""), ("歯医者", -5, "") })
        { st.Put(new Item { Id = Guid.NewGuid().ToString(), Title = title, Note = note, Date = t.AddDays(days), CreatedAt = Model.Now }); await st.SyncAsync(); }
    foreach (var (title, done, note) in new[] { ("プリンターのインクを買う", false, "BCI-381 黒\n予備も1つ"), ("写真の整理", false, ""), ("保険証の住所変更", true, "") })
        { st.Put(new Item { Id = Guid.NewGuid().ToString(), IsMemo = true, Title = title, Note = note, Done = done, CreatedAt = Model.Now }); await st.SyncAsync(); }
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
string Client(string kind, string uri) => $"{{\"{kind}\":{{\"client_id\":\"{Id}\",\"client_secret\":\"s\",\"redirect_uris\":[\"{uri}\"]}}}}";
Eq("予定の完了を保存する", Model.Parse(Model.Serialize([s with { Done = true }]))[0].Done, true);
Eq("IDの貼り付け", (ClientFile.ParseId($" {Id} "), ClientFile.ParseId($"https://x.test/#client={Id}")), (Id, Id));
Eq("シークレットの貼り間違いを検出", Throws(() => ClientFile.ParseId("GOCSPX-abc")), "InvalidDataException");
Eq("JSONを読む", ClientFile.Parse(Client("web", Auth.RedirectUri)), (Id, "s"));
Eq("戻り先の登録漏れを検出", Throws(() => ClientFile.Parse(Client("web", "https://x.test/"))), "InvalidDataException");
Eq("種類の間違いを検出", Throws(() => ClientFile.Parse(Client("installed", Auth.RedirectUri))), "InvalidDataException");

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
async Task Login(Store x, string secret = "secret", bool silent = false)
{
    x.Auth.SetClient(Id, secret);
    using var cts = new CancellationTokenSource(10000);
    await x.Auth.LoginAsync(silent, cts.Token);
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
    await Ctl("expire");
    a.Put(new Item { Id = "m", IsMemo = true, Title = "期限切れ後", CreatedAt = 2 });
    await a.SyncAsync();
    Eq("期限切れでも自動で保存", (a.State, (await Dump()).Contains("期限切れ後")), (SyncState.Saved, true));
    var c = Open("pc");
    Eq("再起動しても控えが残る", c.Items.Count, 2);
    await c.SyncAsync();
    Eq("再起動後はブラウザーなしで接続", c.State, SyncState.Saved);
    var d = Open("other");
    await Login(d);
    Eq("別の端末に届く", d.Items.Count, 2);
    d.Put(d.Items.First(i => i.Id == "a") with { Deleted = true });
    await d.SyncAsync();
    await c.SyncAsync();
    Eq("別の端末の削除が届く", c.Items.Single(i => i.Id == "a").Deleted, true);
    await Ctl("revoke");
    c.Put(c.Items.First(i => i.Id == "m") with { Done = true });
    await c.SyncAsync();
    Eq("許可の取り消しで再ログインを促し、変更は残す", (c.State, c.IsDirty), (SyncState.LoginRequired, true));
    await Login(c);
    Eq("再ログインで保存", (c.State, c.IsDirty, (await Dump()).Contains("\"done\":true")), (SyncState.Saved, false, true));
    c.Logout();
    Eq("ログアウト", (c.Items.Count, c.State), (0, SyncState.LoginRequired));
    // クライアントIDだけの方式
    await Ctl("reset");
    var w = Open("idonly");
    await Login(w, "");
    w.Put(new Item { Id = "n", IsMemo = true, Title = "IDだけ", CreatedAt = 3 });
    await w.SyncAsync();
    Eq("IDだけで保存できる", (w.State, w.IsDirty, (await Dump()).Contains("IDだけ")), (SyncState.Saved, false, true));
    var before = opened;
    w = Open("idonly");
    await w.SyncAsync();
    Eq("1時間以内の再起動ではブラウザーを開かない", (w.State, opened - before), (SyncState.Saved, 0));
    await Ctl("expire");
    w.Put(new Item { Id = "n2", IsMemo = true, Title = "切れた後", CreatedAt = 4 });
    await w.SyncAsync();
    Eq("期限切れなら再接続を求め、変更は残す", (w.State, w.IsDirty, w.Auth.CanReconnect), (SyncState.LoginRequired, true, true));
    await Login(w, "", true);
    Eq("画面操作なしの再接続で保存", (w.State, w.IsDirty, (await Dump()).Contains("切れた後")), (SyncState.Saved, false, true));
    await Ctl("expire");
    await Ctl("deny?on=1");
    await w.SyncAsync();
    try { await Login(w, "", true); } catch (LoginFailedException) { }
    Eq("再接続に失敗したら繰り返さない", w.Auth.CanReconnect, false);
    await Ctl("reset");
    Eq("ログイン情報は平文で残らない", Directory.GetFiles(root, "account.bin", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains(Id)), false);
}
finally { Directory.Delete(root, true); }
Console.WriteLine(fail == 0 ? "すべて成功" : $"{fail}件失敗");
return fail;
