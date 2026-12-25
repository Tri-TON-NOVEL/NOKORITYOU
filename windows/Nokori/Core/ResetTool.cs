using System.IO;
using System.Text.Json.Nodes;

namespace Nokori.Core;

/// <summary>ユーザー1人の状態。Problem が空なら初期化できる</summary>
public sealed record Member(string User, string Problem);

/// <summary>パスワード初期化アプリ（Nokori.Reset）の処理</summary>
public sealed class ResetTool(Auth auth, Drive drive)
{
    static CancellationToken Ct => CancellationToken.None;

    async Task<(JsonNode? Admin, List<(CloudFile File, JsonNode Raw)> Files)> ReadAsync(string token)
    {
        var (files, id) = await drive.ListAsync(token, Ct);
        var admin = id is null ? null : Vault.ParseFile(await drive.DownloadAsync(token, id, Ct));
        var all = new List<(CloudFile, JsonNode)>();
        foreach (var f in files.Where(f => f.User != "")) all.Add((f, Vault.ParseFile(await drive.DownloadAsync(token, f.Id, Ct))));
        return (admin, all);
    }

    static string Problem(JsonNode? admin, JsonNode raw) =>
        !Vault.IsEncrypted(raw) ? "まだパスワードを付けていません"
        : (string?)admin?["user"] is { } old ? $"「{old}」が新しい版ののこり帳を開くと、初期化できるようになります"
        : admin is null || (string?)raw["admin"]?["id"] != (string?)admin["id"] ? "本人が新しい版ののこり帳を開くと、初期化できるようになります"
        : "";

    public async Task<Member[]> ListAsync()
    {
        var (admin, files) = await ReadAsync(auth.GetAccessToken());
        return [.. files.GroupBy(f => f.File.User).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Member(g.Key, g.Select(f => Problem(admin, f.Raw)).FirstOrDefault(p => p != "") ?? ""))];
    }

    /// <summary>パスワードを付け直す。データは残り、本人が今使っている端末もそのまま使える</summary>
    public async Task ResetAsync(string user, string password)
    {
        var token = auth.GetAccessToken();
        var (admin, all) = await ReadAsync(token);
        var files = all.Where(f => f.File.User == user).ToList();
        if (files.Count == 0) throw new InvalidDataException($"「{user}」のデータがありません。");
        if (files.Select(f => Problem(admin, f.Raw)).FirstOrDefault(p => p != "") is { } problem) throw new InvalidDataException(problem + "。");
        foreach (var (file, raw) in files)
        {
            // 取り出した鍵で本当に開けることを確かめてから、付け直す
            var key = Vault.UnwrapAsAdmin(admin!, raw);
            if (key is null || Vault.Decrypt(raw, key) is null) throw new InvalidDataException($"「{user}」のデータを開けないため、初期化できませんでした。");
            await drive.UpdateAsync(token, file.Id, await Task.Run(() => Vault.ChangePassword(raw, key, password)), Ct);
        }
    }
}
