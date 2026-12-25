using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nokori.Core;

/// <summary>クラウドの保存ファイル。User が空なら、ユーザー名を登録する前のデータ</summary>
public sealed record CloudFile(string Id, string User);

/// <summary>Google ドライブのアプリ専用領域の読み書き。ファイル名と形式は Web 版と共通</summary>
public sealed partial class Drive(HttpClient http, Endpoints ep)
{
    static string FileName(string user) => user == "" ? "nokori-data.json" : $"nokori-data-{user}.json";

    const string AdminName = "nokori-admin.json"; // 管理者の情報（Vault.NewAdmin）

    [GeneratedRegex(@"^nokori-data(?:-(.+))?\.json$")]
    private static partial Regex FilePattern();

    async Task<string> CallAsync(string token, HttpMethod method, string url, HttpContent? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url) { Content = body };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Google Drive {(int)res.StatusCode}", null, res.StatusCode);
        return text;
    }

    static string Query(Dictionary<string, string> q) =>
        string.Join("&", q.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));

    static StringContent Json(string s) => new(s, Encoding.UTF8, "application/json");

    public async Task<string> EmailAsync(string token, CancellationToken ct) =>
        JsonNode.Parse(await CallAsync(token, HttpMethod.Get, $"{ep.Api}/about?fields=user(emailAddress)", null, ct))!["user"]!["emailAddress"]!.ToString();

    /// <summary>全ユーザーの保存ファイルと、管理者の情報のファイルID</summary>
    public async Task<(List<CloudFile> Files, string? AdminId)> ListAsync(string token, CancellationToken ct)
    {
        var q = Query(new() { ["spaces"] = "appDataFolder", ["q"] = "name contains 'nokori-'", ["orderBy"] = "createdTime", ["pageSize"] = "1000", ["fields"] = "files(id,name)" });
        var r = JsonNode.Parse(await CallAsync(token, HttpMethod.Get, $"{ep.Api}/files?{q}", null, ct));
        var all = r!["files"]!.AsArray().Select(f => (Id: f!["id"]!.ToString(), Name: f["name"]!.ToString())).ToList();
        return ([.. all.Select(f => (f.Id, Name: FilePattern().Match(f.Name))).Where(f => f.Name.Success).Select(f => new CloudFile(f.Id, f.Name.Groups[1].Value))],
            all.Find(f => f.Name == AdminName).Id);
    }

    public Task RenameAsync(string token, string id, string user, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Patch, FileUrl(ep.Api, id), Json(new JsonObject { ["name"] = FileName(user) }.ToJsonString()), ct);

    string FileUrl(string root, string id) => $"{root}/files/{Uri.EscapeDataString(id)}";

    public Task<string> DownloadAsync(string token, string id, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Get, FileUrl(ep.Api, id) + "?alt=media", null, ct);

    public Task UpdateAsync(string token, string id, string data, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Patch, FileUrl(ep.Upload, id) + "?uploadType=media", Json(data), ct);

    public Task CreateAsync(string token, string user, string data, CancellationToken ct) => CreateFileAsync(token, FileName(user), data, ct);
    public Task CreateAdminAsync(string token, string data, CancellationToken ct) => CreateFileAsync(token, AdminName, data, ct);

    Task CreateFileAsync(string token, string name, string data, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Post, $"{ep.Upload}/files?uploadType=multipart", new MultipartContent("related")
        {
            Json(new JsonObject { ["name"] = name, ["parents"] = new JsonArray("appDataFolder") }.ToJsonString()), Json(data),
        }, ct);

    public Task DeleteAsync(string token, string id, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Delete, FileUrl(ep.Api, id), null, ct);
}
