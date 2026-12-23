using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Nokori.Core;

public sealed class LoginRequiredException(string message) : Exception(message);
public sealed class LoginFailedException(string message) : Exception(message);

/// <summary>普段のブラウザーでログインし、結果をこのPC内で受け取る。以後はブラウザーなしで再接続する</summary>
public sealed class Auth(HttpClient http, Endpoints ep, LocalFiles files, Action<string> openBrowser)
{
    public const string RedirectUri = "http://localhost:53178/";
    const string Scope = "https://www.googleapis.com/auth/drive.appdata"; // アプリ専用領域だけ

    string? accessToken;
    DateTime expiresAt;
    public Credentials Account { get; private set; } = files.LoadCredentials();

    public bool IsConfigured => Account.ClientId != "" && Account.ClientSecret != "";
    public bool HasLogin => Account.RefreshToken != "";

    public void Save() => files.SaveCredentials(Account);

    public void SetClient(string id, string secret)
    {
        if (id != Account.ClientId) { Account.RefreshToken = ""; accessToken = null; }
        Account.ClientId = id;
        Account.ClientSecret = secret;
        Save();
    }

    public void InvalidateAccessToken() => accessToken = null;

    public void Forget()
    {
        accessToken = null;
        Account.RefreshToken = "";
        Account.Email = "";
        Save();
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task LoginAsync(CancellationToken ct)
    {
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        using var listener = new HttpListener();
        listener.Prefixes.Add(RedirectUri);
        try { listener.Start(); }
        catch (HttpListenerException) { throw new LoginFailedException("ログイン結果の受け取り口（53178番）を別のプログラムが使っています。"); }
        using var stop = ct.Register(listener.Abort);

        openBrowser(ep.Auth + "?" + Query(new()
        {
            ["client_id"] = Account.ClientId, ["redirect_uri"] = RedirectUri, ["response_type"] = "code",
            ["scope"] = Scope, ["state"] = state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
            ["access_type"] = "offline", ["prompt"] = "consent select_account",
        }));

        var code = await ReceiveAsync(listener, state, ct);
        var r = await TokenAsync(new()
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri, ["code_verifier"] = verifier,
        }, ct);
        if (!(r["scope"]?.ToString() ?? "").Split(' ').Contains(Scope))
            throw new LoginFailedException("保存の許可がオフになっています。もう一度ログインし、アプリデータへのアクセスを許可してください。");
        Account.RefreshToken = r["refresh_token"]?.ToString() ?? throw new LoginFailedException("Googleから継続用の許可を受け取れませんでした。");
        Save();
    }

    static async Task<string> ReceiveAsync(HttpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
            var q = ctx.Request.QueryString;
            // 他のページからの偽の応答や favicon の要求は無視する
            if (ctx.Request.Url?.AbsolutePath != "/" || q["state"] != state)
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                continue;
            }
            var ok = q["code"] is not null;
            var html = Encoding.UTF8.GetBytes($"<!DOCTYPE html><html lang=\"ja\"><meta charset=\"utf-8\"><title>のこり帳</title><body style=\"font-family:'Yu Gothic UI',sans-serif;padding:3em\"><h1>{(ok ? "ログインしました" : "ログインできませんでした")}</h1><p>このタブを閉じて、のこり帳に戻ってください。</p></body></html>");
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.OutputStream.WriteAsync(html, CancellationToken.None);
            ctx.Response.Close();
            return q["code"] ?? throw new LoginFailedException(q["error"] == "access_denied" ? "ログインが取り消されました。" : $"ログインできませんでした（{q["error"]}）。");
        }
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (accessToken is not null && DateTime.UtcNow < expiresAt) return accessToken;
        if (!HasLogin) throw new LoginRequiredException("ログインが必要です");
        await TokenAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = Account.RefreshToken }, ct);
        return accessToken!;
    }

    async Task<JsonObject> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = Account.ClientId;
        form["client_secret"] = Account.ClientSecret;
        using var res = await http.PostAsync(ep.Token, new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonObject? r = null;
        try { r = JsonNode.Parse(text) as JsonObject; } catch (System.Text.Json.JsonException) { }
        if (!res.IsSuccessStatusCode || r is null)
        {
            var error = r?["error"]?.ToString();
            if (error == "invalid_grant")
            {
                Account.RefreshToken = "";
                Save();
                throw new LoginRequiredException("ログインの期限が切れました");
            }
            if (error is "invalid_client" or "unauthorized_client")
                throw new LoginFailedException("クライアントIDかシークレットが正しくありません。「設定」で JSON ファイルを選び直してください。");
            throw new HttpRequestException($"token {(int)res.StatusCode} {error}", null, res.StatusCode);
        }
        accessToken = r["access_token"]!.ToString();
        expiresAt = DateTime.UtcNow.AddSeconds(double.Parse(r["expires_in"]!.ToString()) - 60);
        return r;
    }

    internal static string Query(Dictionary<string, string> q) =>
        string.Join("&", q.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
}
