using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Nokori.Core;

/// <summary>Google ドライブのアプリ専用領域の読み書き。ファイル名と形式は Web 版と共通</summary>
public sealed class Drive(HttpClient http, Endpoints ep)
{
    const string FileName = "nokori-data.json";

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

    public async Task<List<string>> ListAsync(string token, CancellationToken ct)
    {
        var q = Query(new() { ["spaces"] = "appDataFolder", ["q"] = $"name='{FileName}'", ["orderBy"] = "createdTime", ["fields"] = "files(id)" });
        var r = JsonNode.Parse(await CallAsync(token, HttpMethod.Get, $"{ep.Api}/files?{q}", null, ct));
        return [.. r!["files"]!.AsArray().Select(f => f!["id"]!.ToString())];
    }

    string FileUrl(string root, string id) => $"{root}/files/{Uri.EscapeDataString(id)}";

    public Task<string> DownloadAsync(string token, string id, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Get, FileUrl(ep.Api, id) + "?alt=media", null, ct);

    public Task UpdateAsync(string token, string id, string data, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Patch, FileUrl(ep.Upload, id) + "?uploadType=media", Json(data), ct);

    public Task CreateAsync(string token, string data, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Post, $"{ep.Upload}/files?uploadType=multipart", new MultipartContent("related")
        {
            Json($"{{\"name\":\"{FileName}\",\"parents\":[\"appDataFolder\"]}}"), Json(data),
        }, ct);

    public Task DeleteAsync(string token, string id, CancellationToken ct) =>
        CallAsync(token, HttpMethod.Delete, FileUrl(ep.Api, id), null, ct);
}
