using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace Nokori.Core;

/// <summary>
/// Asking=更新を取り込むか尋ねている、Held=「更新しない」を選んだ、UserRequired=ユーザー名の設定が必要、
/// Confirming=新しい登録の確認中、PasswordRequired=パスワードの入力が必要
/// </summary>
public enum SyncState { Idle, Unconfigured, LoginRequired, UserRequired, PasswordRequired, Syncing, Asking, Confirming, Held, Saved, Offline, Error }

sealed class UserRequiredException : Exception;
sealed class PasswordRequiredException(string message) : Exception(message);

/// <summary>バックアップ1つ分。Time はその内容が置き換わった時刻</summary>
public sealed record Backup(DateTime Time, List<Item> Items);

/// <summary>端末内の控えと、クラウドとの同期。画面のスレッドからだけ使う</summary>
public sealed class Store
{
    const string Guest = "guest";
    const int MaxBackups = 10; // Web 版と同じ
    readonly LocalFiles files;
    readonly Drive drive;
    public Auth Auth { get; }

    string owner;
    int revision;
    bool again;
    int epoch;     // ユーザーを切り替えるたびに増える
    bool isChecked; // 起動してから、他の端末の更新を確かめたか
    bool held;     // 「更新しない」を選んだ
    Task? running;

    public List<Item> Items { get; private set; }
    public SyncState State { get; private set; } = SyncState.Idle;
    public string Detail { get; private set; } = "";
    public DateTime SavedAt { get; private set; }
    string password = ""; // 設定画面で入力され、まだ確かめていないパスワード
    bool confirmed;       // 新しく登録してよいか確かめた
    JsonNode? admin;      // 初期化用の鍵（クラウドの控え）
    string? adminFile;
    string? backedUp;     // 最後にバックアップした内容の印。保存に失敗してやり直す時に、同じ内容を重ねない

    public event Action? Changed;
    /// <summary>その名前にまだパスワードがない時、新しく登録するか尋ねる。名前を受け取る</summary>
    public Func<string, Task<bool>> ConfirmNew { get; set; } = _ => Task.FromResult(false);
    /// <summary>クラウドに保存データのあるユーザー名</summary>
    public string[] Users { get; private set; } = [];
    /// <summary>他の端末の更新を取り込むか尋ねる。件数を受け取る</summary>
    public Func<int, Task<bool>> ConfirmUpdate { get; set; } = _ => Task.FromResult(true);

    public Store(LocalFiles files, Auth auth, Drive drive)
    {
        (this.files, Auth, this.drive) = (files, auth, drive);
        owner = ResolveOwner();
        Items = files.LoadData(owner);
    }

    /// <summary>控えの持ち主。ユーザー名を登録する前の控えは、メールアドレスだけで表す</summary>
    static string OwnerOf(string email, string user) => user == "" ? email : $"{email}|{user}";

    string ResolveOwner()
    {
        var (email, user) = (Auth.Account.Email, Auth.Account.User);
        if (email == "") return Guest;
        // 登録した名前でまだ同期していない間は、登録前の控えを使う（次の同期で引き継ぐ）
        return files.HasData(OwnerOf(email, user)) ? OwnerOf(email, user) : email;
    }

    /// <summary>ユーザー名とパスワードを登録・切り替える（パスワードが空なら、今の鍵のまま）。続けて SyncAsync を呼ぶ</summary>
    public void SetUser(string user, string newPassword)
    {
        var (change, now) = (user != Auth.Account.User, Auth.Account.User);
        if (!change && newPassword == "") return;
        if (change && now != "" && IsDirty)
            throw new InvalidDataException($"「{now}」に、クラウドへ未保存の変更があります。同期してから切り替えてください。");
        epoch++;
        password = newPassword;
        confirmed = false;
        if (!change) return;
        if (now != "") files.DeleteData(owner); // 前の人の内容が、パスワードなしで見えないようにする
        (Auth.Account.User, Auth.Account.Key) = (user, "");
        Auth.Save();
        owner = ResolveOwner();
        Items = files.LoadData(owner);
        held = false;
        Changed?.Invoke();
    }

    /// <summary>「更新しない」を選んだ後で、やはり取り込む</summary>
    public Task AdoptAsync()
    {
        held = false;
        return SyncAsync();
    }

    public bool IsDirty => files.IsDirty(owner);
    public bool HasUnsaved => files.HasUnsaved;

    void Set(SyncState s, string detail = "")
    {
        (State, Detail) = (s, detail);
        if (s == SyncState.Saved) SavedAt = DateTime.Now;
        Changed?.Invoke();
    }

    public void Put(params Item[] items)
    {
        foreach (var item in items) Items = Model.Put(Items, item);
        revision++;
        files.SetDirty(owner, true);
        files.SaveData(owner, Items);
        Changed?.Invoke();
        _ = SyncAsync();
    }

    /// <summary>同期する。実行中に呼ばれたら、終わってからもう一度行う</summary>
    public Task SyncAsync()
    {
        if (running is { IsCompleted: false }) { again = true; return running; }
        return running = RunAsync();
    }

    async Task RunAsync()
    {
        if (!Auth.IsConfigured) { Set(SyncState.Unconfigured); return; }
        if (!Auth.HasLogin) { Set(SyncState.LoginRequired); return; }
        Set(SyncState.Syncing);
        var retried = false;
        try
        {
            do
            {
                again = false;
                try { await OnceAsync(CancellationToken.None); }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized && !retried)
                {
                    retried = true;
                    Auth.InvalidateAccessToken();
                    again = true;
                }
            } while (again);
            Set(held ? SyncState.Held : SyncState.Saved);
        }
        catch (UserRequiredException) { Set(SyncState.UserRequired); }
        catch (PasswordRequiredException e) { Set(SyncState.PasswordRequired, e.Message); }
        catch (LoginRequiredException) { Set(SyncState.LoginRequired); }
        catch (LoginFailedException e) { Set(SyncState.Error, e.Message); }
        catch (HttpRequestException e) when (e.StatusCode is null) { Set(SyncState.Offline); }
        catch (OperationCanceledException) { Set(SyncState.Offline); }
        catch (HttpRequestException e)
        {
            Set(SyncState.Error, e.StatusCode == HttpStatusCode.Forbidden
                ? "Google Drive API が有効か確認してください。" : "しばらくしてから再試行してください。");
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { Set(SyncState.Error, e.Message); }
        catch (Exception) { Set(SyncState.Error, "しばらくしてから再試行してください。"); }
    }

    async Task OnceAsync(CancellationToken ct)
    {
        var token = Auth.GetAccessToken();
        var (started, user) = (epoch, Auth.Account.User);
        var email = await drive.EmailAsync(token, ct);
        var (all, backups, adminId) = await drive.ListAllAsync(token, ct);
        if (adminId != adminFile) // 変わらないので、一度読んだら使い回す
        {
            admin = adminId is null ? null : Vault.ParseFile(await drive.DownloadAsync(token, adminId, ct));
            adminFile = adminId;
        }
        if (started != epoch) { again = true; return; }

        Users = [.. all.Select(f => f.User).Where(u => u != "").Distinct().Order(StringComparer.Ordinal)];
        if (user == "" && Users.Length > 0) throw new UserRequiredException();
        // 最初に登録した人が、名前のないデータを引き継ぐ
        var first = user != "" && Users.Length == 0;
        var ids = all.Where(f => f.User == (first ? "" : user)).Select(f => f.Id).ToList();
        if (user != "" && password == "" && Auth.Account.Key == "") throw new PasswordRequiredException("パスワードを設定してください");

        var raws = new List<JsonNode>();
        foreach (var id in ids) raws.Add(Vault.ParseFile(await drive.DownloadAsync(token, id, ct)));
        var locked = raws.FindIndex(Vault.IsEncrypted); // 今後使うファイル。なければ -1
        if (started != epoch) { again = true; return; }
        if (password != "" && !confirmed && locked < 0)
        {
            Set(SyncState.Confirming);
            var yes = await ConfirmNew(user);
            if (started != epoch) { again = true; return; }
            confirmed = yes;
            if (!yes)
            {
                password = "";
                throw new PasswordRequiredException("パスワードを設定してください");
            }
            Set(SyncState.Syncing);
            again = true; // 確かめている間に他の端末が登録したかもしれないので、読み直す
            return;
        }
        List<List<Item>> remotes;
        JsonNode? head;
        string key;
        try { (remotes, head, key) = await OpenAsync(raws, user); }
        catch (PasswordRequiredException) when (started == epoch) { password = ""; throw; }
        if (started != epoch) { again = true; return; }
        if (first) foreach (var id in ids) await drive.RenameAsync(token, id, user, ct);
        if (started != epoch) { again = true; return; }
        void Settle()
        {
            if (started != epoch) return;
            password = "";
            if (Auth.Account.Key == key) return;
            Auth.Account.Key = key;
            Auth.Save();
        }
        if (locked >= 0) Settle(); // 新しいパスワードは、クラウドに書けてから確定する
        SwitchOwner(email, user, first);

        // 読み込み中に編集されていても、ここで最新の手元データと統合する
        var merged = Model.Merge([Items, .. remotes]);
        if (!isChecked)
        {
            isChecked = true;
            if (Items.Count > 0 && CountUpdates(merged) is > 0 and var count)
            {
                Set(SyncState.Asking);
                held = !await ConfirmUpdate(count);
                Set(SyncState.Syncing);
                again = true; // 尋ねている間にも変わりうるので、読み直してから続ける
                return;
            }
        }
        var sent = revision;
        // 「更新しない」の間は、画面は変えずに、手元の変更だけをクラウドへ足す
        if (held && CountUpdates(merged) == 0) held = false;
        if (!held)
        {
            Items = merged;
            files.SaveData(owner, Items);
            Changed?.Invoke();
        }

        var text = Model.Serialize(merged);
        // 暗号化していないファイルは、上書きすると前の版に中身が残るので、新しく作ってから消す
        var keep = user != "" ? locked : ids.Count > 0 ? 0 : -1;
        // 初期化アプリ（Nokori.Reset）で付け直せるように、データの鍵を初期化用の鍵でも包んでおく
        var wrap = user != "" && admin is not null && (string?)head!["admin"]?["id"] != (string?)admin["id"];
        if (wrap) head!["admin"] = Vault.WrapForAdmin(admin!, key);
        string Body() => user == "" ? text : Vault.Encrypt(head!, key, text);
        if (keep < 0)
        {
            await drive.CreateAsync(token, user, Body(), ct);
            Settle();
        }
        else if ((text != Model.Serialize(remotes[keep])) is var changed && (wrap || changed))
        {
            if (changed && user != "") await BackupAsync(token, user, raws[keep], [.. backups.Where(b => b.User == user)], ct);
            await drive.UpdateAsync(token, ids[keep], Body(), ct);
        }
        for (var i = 0; i < ids.Count; i++) if (i != keep) await drive.DeleteAsync(token, ids[i], ct);

        // 初期化用の鍵がなければ作る。以前の版の管理者の鍵は、その人の端末で今の形に直す（データが作り直されていて直せなければ、作り直す）
        if (user != "" && (admin is null || (string?)admin["user"] == user))
        {
            if (admin is not null && Vault.AdoptAdmin(admin, key) is { } next) await drive.UpdateAsync(token, adminFile!, next, ct);
            else
            {
                await drive.CreateAdminAsync(token, await Task.Run(Vault.NewAdmin), ct);
                if (adminFile is not null) await drive.DeleteAsync(token, adminFile, ct);
            }
            (admin, adminFile) = (null, null); // 次の同期で読む
            again = true;
        }

        if (sent == revision && started == epoch) files.SetDirty(owner, false);
        else again = true;
    }

    /// <summary>上書きする前の保存データを残し、多すぎる分を古い方から消す。
    /// 鍵を包んだ部分は残さない（パスワードを変えた後に、前のパスワードで開けないようにするため）</summary>
    async Task BackupAsync(string token, string user, JsonNode raw, List<BackupFile> list, CancellationToken ct)
    {
        var iv = (string)raw["iv"]!;
        if (iv == backedUp) return;
        // 時計の遅れた端末で作っても、必ず一番新しいものになる
        var time = Math.Max(Model.Now, list.Count == 0 ? 0 : list[^1].Time + 1);
        await drive.CreateBackupAsync(token, user, time,
            new JsonObject { ["version"] = 2, ["iv"] = iv, ["data"] = (string)raw["data"]! }.ToJsonString(), ct);
        backedUp = iv;
        foreach (var b in list.Take(list.Count + 1 - MaxBackups))
        {
            try { await drive.DeleteAsync(token, b.Id, ct); }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { } // 他の端末が先に消した
        }
    }

    /// <summary>自分のバックアップ。新しい順。今の鍵で開けないものは除く</summary>
    public async Task<List<Backup>> ListBackupsAsync()
    {
        var (user, key, ct) = (Auth.Account.User, Auth.Account.Key, CancellationToken.None);
        if (user == "" || key == "" || !Auth.HasLogin) throw new InvalidDataException("Googleにログインしてから、もう一度お試しください。");
        try
        {
            var token = Auth.GetAccessToken();
            var files = (await drive.ListAllAsync(token, ct)).Backups.Where(b => b.User == user).Reverse();
            var all = await Task.WhenAll(files.Select(async b =>
            {
                string text;
                try { text = await drive.DownloadAsync(token, b.Id, ct); }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { return null; }
                return Vault.Decrypt(Vault.ParseFile(text), key) is { } plain
                    ? new Backup(DateTimeOffset.FromUnixTimeMilliseconds(b.Time).LocalDateTime, Model.Parse(plain)) : null;
            }));
            return [.. all.OfType<Backup>()];
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or LoginRequiredException)
        {
            throw new InvalidDataException("バックアップを読み込めませんでした。しばらくしてから、もう一度お試しください。");
        }
    }

    /// <summary>バックアップの内容に戻す。戻す前の内容も、保存する時にバックアップに残る</summary>
    public void Restore(Backup backup)
    {
        if (IsDirty || held) throw new InvalidDataException("クラウドと同期が終わっていません。同期してから、もう一度お試しください。");
        Put(Model.RestoreChanges(Items, backup.Items));
    }

    /// <summary>保存ファイルの中身を読む。読めない暗号のファイルが1つでもあれば、書き込まずに止める</summary>
    async Task<(List<List<Item>>, JsonNode? Head, string Key)> OpenAsync(List<JsonNode> raws, string user)
    {
        var (datas, pass, saved) = (new List<List<Item>>(), password, Auth.Account.Key);
        JsonNode? head = null; // 使い続けるファイルの、鍵を包んだ部分
        var key = "";
        foreach (var raw in raws)
        {
            if (!Vault.IsEncrypted(raw)) { datas.Add(Model.Parse(raw.ToJsonString())); continue; }
            var k = pass != "" ? await Task.Run(() => Vault.Unlock(raw, pass)) : saved;
            if (string.IsNullOrEmpty(k) || Vault.Decrypt(raw, k) is not { } plain)
                throw new PasswordRequiredException(pass != "" ? $"「{user}」のパスワードが違います" : "パスワードを入力してください");
            datas.Add(Model.Parse(plain));
            if (head is null) (head, key) = (raw, k);
        }
        if (user != "" && head is null)
        {
            if (pass == "") throw new PasswordRequiredException("パスワードを設定してください");
            key = Vault.NewKey();
            head = await Task.Run(() => Vault.Lock(key, pass));
        }
        return (datas, head, key);
    }

    /// <summary>自分のパスワードを変える。今使っている端末は、そのまま使える</summary>
    public async Task ChangePasswordAsync(string newPassword)
    {
        if (running is { IsCompleted: false }) throw new InvalidDataException("同期中です。少し待ってから、もう一度お試しください。");
        var work = ChangeAsync(newPassword);
        running = work;
        try { await work; }
        catch (LoginRequiredException) { throw new InvalidDataException("Googleに再接続してから、もう一度お試しください。"); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            throw new InvalidDataException("保存できませんでした。しばらくしてから、もう一度お試しください。");
        }
        finally { _ = SyncAsync(); }
    }

    async Task ChangeAsync(string newPassword)
    {
        var (token, ct, user, key) = (Auth.GetAccessToken(), CancellationToken.None, Auth.Account.User, Auth.Account.Key);
        foreach (var f in (await drive.ListAsync(token, ct)).Files.Where(f => f.User == user))
        {
            var raw = Vault.ParseFile(await drive.DownloadAsync(token, f.Id, ct));
            if (!Vault.IsEncrypted(raw)) continue;
            if (Vault.Decrypt(raw, key) is null) throw new InvalidDataException("先に、今のパスワードを入力して同期してください。");
            await drive.UpdateAsync(token, f.Id, await Task.Run(() => Vault.ChangePassword(raw, key, newPassword)), ct);
        }
    }

    /// <summary>取り込むと、この端末で変わる項目の数</summary>
    int CountUpdates(List<Item> merged)
    {
        var mine = Items.ToDictionary(i => i.Id, i => Model.Serialize([i]));
        return merged.Count(i => mine.TryGetValue(i.Id, out var text) ? text != Model.Serialize([i]) : !i.Deleted);
    }

    /// <summary>ログインした人の控えに切り替える。ログイン前や、名前の登録前に書いた内容は引き継ぐ</summary>
    void SwitchOwner(string email, string user, bool first)
    {
        if (Auth.Account.Email != email)
        {
            Auth.Account.Email = email;
            Auth.Save();
        }
        var target = OwnerOf(email, user);
        var old = user != "" && files.HasData(email); // 名前の登録前の控え
        if (owner == target && !old) return;
        var carried = new List<Item>[]
        {
            owner == Guest ? Items : [],
            // 他の人が先に登録していれば、登録前のデータはその人のもの。未保存の変更だけは失わないように引き継ぐ
            old && (first || files.IsDirty(email)) ? files.LoadData(email) : [],
        };
        var merged = Model.Merge([files.LoadData(target), .. carried]);
        if (carried.Any(c => c.Count > 0)) files.SetDirty(target, true);
        files.SaveData(target, merged);
        if (owner == Guest) files.DeleteData(Guest);
        if (old) files.DeleteData(email);
        (owner, Items) = (target, merged);
        isChecked = true; // 初めて開く人のデータなので、尋ねずに取り込む
    }


    public void Logout()
    {
        files.DeleteAllData();
        Auth.Forget();
        owner = Guest;
        Items = files.LoadData(Guest);
        Users = [];
        (admin, adminFile, password) = (null, null, "");
        epoch++;
        held = false;
        Set(SyncState.LoginRequired);
    }
}
