using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Nokori.Core;

public sealed class LoginRequiredException(string message) : Exception(message);
public sealed class LoginFailedException(string message) : Exception(message);

/// <summary>
/// 普段のブラウザーでログインし、結果をこのPC内で受け取る。
/// クライアントIDだけの時は約1時間有効の許可を受け取り、切れたらブラウザー経由で取り直す。
/// シークレットもある時は継続用の許可を受け取り、以後はブラウザーなしで更新する。
/// </summary>
public sealed class Auth(HttpClient http, Endpoints ep, LocalFiles files, Action<string> openBrowser)
{
    public const string RedirectUri = "http://localhost:53178/";
    const string Scope = "https://www.googleapis.com/auth/drive.appdata"; // アプリ専用領域だけ

    bool silentFailed;
    public Credentials Account { get; private set; } = files.LoadCredentials();

    public bool IsConfigured => Account.ClientId != "";
    public bool HasSecret => Account.ClientSecret != "";
    bool HasValidToken => Account.AccessToken != "" && DateTime.UtcNow < Account.ExpiresAt;
    public bool HasLogin => Account.RefreshToken != "" || HasValidToken;

    /// <summary>画面操作なしの再接続を試してよいか。一度失敗したら、本人がログインするまで試さない</summary>
    public bool CanReconnect => IsConfigured && !HasLogin && !HasSecret && Account.Email != "" && !silentFailed;

    public void Save() => files.SaveCredentials(Account);

    /// <summary>secret が null なら、同じIDで登録済みのシークレットを残す</summary>
    public void SetClient(string id, string? secret)
    {
        if (id != Account.ClientId)
        {
            Account.RefreshToken = Account.AccessToken = "";
            secret ??= "";
        }
        Account.ClientId = id;
        Account.ClientSecret = secret ?? Account.ClientSecret;
        Save();
    }

    public void InvalidateAccessToken()
    {
        Account.AccessToken = "";
        Save();
    }

    public void Forget()
    {
        Account.AccessToken = Account.RefreshToken = Account.Email = "";
        Save();
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task LoginAsync(bool silent, CancellationToken ct)
    {
        silentFailed = silent; // 成功したら下で戻す
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var q = new Dictionary<string, string>
        {
            ["client_id"] = Account.ClientId, ["redirect_uri"] = RedirectUri, ["scope"] = Scope, ["state"] = state,
        };
        if (HasSecret)
        {
            q["response_type"] = "code";
            q["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            q["code_challenge_method"] = "S256";
            q["access_type"] = "offline";
            q["prompt"] = "consent select_account";
        }
        else
        {
            q["response_type"] = "token";
            q["prompt"] = silent ? "none" : "select_account";
            if (silent) q["login_hint"] = Account.Email;
        }

        using var listener = new HttpListener();
        listener.Prefixes.Add(RedirectUri);
        try { listener.Start(); }
        catch (HttpListenerException) { throw new LoginFailedException("ログイン結果の受け取り口（53178番）を別のプログラムが使っています。"); }
        using var stop = ct.Register(listener.Abort);
        openBrowser(ep.Auth + "?" + Query(q));

        var r = await ReceiveAsync(listener, state, ct);
        if (r.TryGetValue("error", out var error))
            throw new LoginFailedException(error == "access_denied" ? "ログインが取り消されました。" : $"ログインできませんでした（{error}）。");

        var scope = "";
        if (HasSecret)
        {
            var t = await TokenAsync(new()
            {
                ["grant_type"] = "authorization_code", ["code"] = r.GetValueOrDefault("code", ""),
                ["redirect_uri"] = RedirectUri, ["code_verifier"] = verifier,
            }, ct);
            scope = t["scope"]?.ToString() ?? "";
            Account.RefreshToken = t["refresh_token"]?.ToString() ?? throw new LoginFailedException("Googleから継続用の許可を受け取れませんでした。");
        }
        else
        {
            scope = r.GetValueOrDefault("scope", "");
            SetToken(r.GetValueOrDefault("access_token", ""), r.GetValueOrDefault("expires_in", "0"));
        }
        if (!scope.Split(' ').Contains(Scope))
        {
            Account.AccessToken = Account.RefreshToken = "";
            Save();
            throw new LoginFailedException("保存の許可がオフになっています。もう一度ログインし、アプリデータへのアクセスを許可してください。");
        }
        Save();
        silentFailed = false;
    }

    // IDだけの方式では、結果がURLの # の後ろに付く。これはページの中からしか読めないので、受け取って送り直す
    const string Page = """
        <!DOCTYPE html><html lang="ja"><meta charset="utf-8"><title>のこり帳</title>
        <body style="font-family:'Yu Gothic UI',sans-serif;padding:3em"><h1 id="h">ログインを確認しています…</h1><p>このタブを閉じて、のこり帳に戻ってください。</p>
        <script>
        const result = location.hash.slice(1) || location.search.slice(1);
        history.replaceState(null, '', '/');
        fetch('/result', { method: 'POST', body: result }).then((r) => {
          const ok = r.ok && !new URLSearchParams(result).has('error');
          document.getElementById('h').textContent = ok ? 'ログインしました' : 'ログインできませんでした';
          if (ok) window.close();
        });
        </script></body></html>
        """;

    static async Task<Dictionary<string, string>> ReceiveAsync(HttpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
            var (method, path) = (ctx.Request.HttpMethod, ctx.Request.Url?.AbsolutePath);
            if (method == "GET" && path == "/")
            {
                ctx.Response.ContentType = "text/html; charset=utf-8";
                ctx.Response.Headers["Cache-Control"] = "no-store";
                await ctx.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(Page), CancellationToken.None);
                ctx.Response.Close();
                continue;
            }
            if (method == "POST" && path == "/result")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var form = System.Web.HttpUtility.ParseQueryString(await reader.ReadToEndAsync(ct));
                if (form["state"] == state)
                {
                    ctx.Response.StatusCode = 204;
                    ctx.Response.Close();
                    return form.AllKeys.OfType<string>().ToDictionary(k => k, k => form[k] ?? "");
                }
            }
            // 他のページからの偽の応答や favicon の要求は受け付けない
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (HasValidToken) return Account.AccessToken;
        if (Account.RefreshToken == "") throw new LoginRequiredException("ログインが必要です");
        await TokenAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = Account.RefreshToken }, ct);
        Save();
        return Account.AccessToken;
    }

    void SetToken(string token, string seconds)
    {
        Account.AccessToken = token;
        Account.ExpiresAt = DateTime.UtcNow.AddSeconds(double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture) - 60);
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
        SetToken(r["access_token"]!.ToString(), r["expires_in"]!.ToString());
        return r;
    }

    internal static string Query(Dictionary<string, string> q) =>
        string.Join("&", q.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
}
