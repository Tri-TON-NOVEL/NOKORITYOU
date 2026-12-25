using System.IO;
using System.Net;
using System.Net.Http;

namespace Nokori.Core;

/// <summary>Asking=更新を取り込むか尋ねている、Held=「更新しない」を選んだ、UserRequired=ユーザー名の設定が必要</summary>
public enum SyncState { Idle, Unconfigured, LoginRequired, UserRequired, Syncing, Asking, Held, Saved, Offline, Error }

sealed class UserRequiredException : Exception;

/// <summary>端末内の控えと、クラウドとの同期。画面のスレッドからだけ使う</summary>
public sealed class Store
{
    const string Guest = "guest";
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
    public event Action? Changed;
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

    /// <summary>ユーザー名を登録・切り替える。続けて SyncAsync を呼ぶ</summary>
    public void SetUser(string user)
    {
        if (user == Auth.Account.User) return;
        Auth.Account.User = user;
        Auth.Save();
        epoch++;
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
        var all = await drive.ListAsync(token, ct);
        if (started != epoch) { again = true; return; }

        Users = [.. all.Select(f => f.User).Where(u => u != "").Distinct().Order(StringComparer.Ordinal)];
        if (user == "" && Users.Length > 0) throw new UserRequiredException();
        // 最初に登録した人が、名前のないデータを引き継ぐ
        var first = user != "" && Users.Length == 0;
        var ids = all.Where(f => f.User == (first ? "" : user)).Select(f => f.Id).ToList();
        if (first) foreach (var id in ids) await drive.RenameAsync(token, id, user, ct);

        var remotes = new List<List<Item>>();
        foreach (var id in ids) remotes.Add(Model.Parse(await drive.DownloadAsync(token, id, ct)));
        if (started != epoch) { again = true; return; }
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
        if (ids.Count == 0) await drive.CreateAsync(token, user, text, ct);
        else if (text != Model.Serialize(remotes[0])) await drive.UpdateAsync(token, ids[0], text, ct);
        foreach (var id in ids.Skip(1)) await drive.DeleteAsync(token, id, ct);

        if (sent == revision && started == epoch) files.SetDirty(owner, false);
        else again = true;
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
        held = false;
        Set(SyncState.LoginRequired);
    }
}
