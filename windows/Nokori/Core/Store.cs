using System.IO;
using System.Net;
using System.Net.Http;

namespace Nokori.Core;

public enum SyncState { Idle, Unconfigured, LoginRequired, Syncing, Saved, Offline, Error }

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
    Task? running;

    public List<Item> Items { get; private set; }
    public SyncState State { get; private set; } = SyncState.Idle;
    public string Detail { get; private set; } = "";
    public DateTime SavedAt { get; private set; }
    public event Action? Changed;

    public Store(LocalFiles files, Auth auth, Drive drive)
    {
        (this.files, Auth, this.drive) = (files, auth, drive);
        owner = auth.Account.Email == "" ? Guest : auth.Account.Email;
        Items = files.LoadData(owner);
    }

    public bool IsDirty => files.IsDirty(owner);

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
            Set(SyncState.Saved);
        }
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
        var token = await Auth.GetAccessTokenAsync(ct);
        SwitchOwner(await drive.EmailAsync(token, ct));
        var ids = await drive.ListAsync(token, ct);
        var remotes = new List<List<Item>>();
        foreach (var id in ids) remotes.Add(Model.Parse(await drive.DownloadAsync(token, id, ct)));

        // 読み込み中に編集されていても、ここで最新の手元データと統合する
        var merged = Model.Merge([Items, .. remotes]);
        var sent = revision;
        Items = merged;
        files.SaveData(owner, Items);
        Changed?.Invoke();

        var text = Model.Serialize(merged);
        if (ids.Count == 0) await drive.CreateAsync(token, text, ct);
        else if (text != Model.Serialize(remotes[0])) await drive.UpdateAsync(token, ids[0], text, ct);
        foreach (var id in ids.Skip(1)) await drive.DeleteAsync(token, id, ct);

        if (sent == revision) files.SetDirty(owner, false);
        else again = true;
    }

    /// <summary>ログインしたアカウントの控えに切り替える。ログイン前に書いた内容は引き継ぐ</summary>
    void SwitchOwner(string email)
    {
        if (email == owner) return;
        var carried = owner == Guest ? Items : [];
        var merged = Model.Merge([files.LoadData(email), carried]);
        if (carried.Count > 0) files.SetDirty(email, true);
        files.SaveData(email, merged);
        if (owner == Guest) files.DeleteData(Guest);
        (owner, Items) = (email, merged);
        Auth.Account.Email = email;
        Auth.Save();
    }

    public void Logout()
    {
        files.DeleteData(owner);
        Auth.Forget();
        owner = Guest;
        Items = files.LoadData(Guest);
        Set(SyncState.LoginRequired);
    }
}
