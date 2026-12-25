using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nokori.Core;

public sealed class LoginRequiredException(string message) : Exception(message);
public sealed class LoginFailedException(string message) : Exception(message);

/// <summary>
/// IdeaMemo の Windows 版と同じ方式。ブラウザーで Google のログイン画面を直接開き、
/// このPC内の空いている番号で結果を受け取って、約1時間有効の許可に交換する。
/// </summary>
public sealed class Auth(HttpClient http, Endpoints ep, LocalFiles files, Action<string> openBrowser)
{
    const string Scope = "https://www.googleapis.com/auth/drive.appdata"; // アプリ専用領域だけ

    public Credentials Account { get; private set; } = files.LoadCredentials();

    public bool IsConfigured => Account.ClientId != "" && Account.ClientSecret != "";
    public bool HasLogin => Account.AccessToken != "" && DateTime.UtcNow < Account.ExpiresAt;

    public void Save() => files.SaveCredentials(Account);

    public void SetClient(string id, string secret)
    {
        if (id != Account.ClientId) Account.AccessToken = "";
        (Account.ClientId, Account.ClientSecret) = (id, secret);
        Save();
    }

    public void InvalidateAccessToken()
    {
        Account.AccessToken = "";
        Save();
    }

    public void Forget()
    {
        Account.AccessToken = Account.Email = Account.User = Account.Key = "";
        Save();
    }

    public string GetAccessToken() => HasLogin ? Account.AccessToken : throw new LoginRequiredException("ログインが必要です");

    static string Random() => Base64Url(RandomNumberGenerator.GetBytes(32));
    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task LoginAsync(CancellationToken ct)
    {
        var (verifier, state) = (Random(), Random());
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        openBrowser($"{ep.Login}?response_type=code&scope={Uri.EscapeDataString(Scope)}&client_id={Uri.EscapeDataString(Account.ClientId)}"
            + $"&redirect_uri={Uri.EscapeDataString(redirect)}&state={state}&code_challenge_method=S256"
            + $"&code_challenge={Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}");
        var code = await ReceiveAsync(listener, state, ct);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = code, ["client_id"] = Account.ClientId, ["client_secret"] = Account.ClientSecret,
            ["redirect_uri"] = redirect, ["code_verifier"] = verifier, ["grant_type"] = "authorization_code",
        });
        using var res = await http.PostAsync(ep.Token, form, ct);
        JsonNode? r = null;
        try { r = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)); }
        catch (JsonException) { } // 途中の機器が返したページなど
        if (!res.IsSuccessStatusCode)
            throw new LoginFailedException((string?)r?["error"] == "invalid_client"
                ? "クライアントIDとシークレットの組み合わせを確認してください。"
                : $"Googleの認証情報を確認してください。（{(int)res.StatusCode} {(string?)r?["error"]}）");
        var token = (string?)r?["access_token"] ?? "";
        if (token == "") throw new LoginFailedException("ログインを確認できませんでした。もう一度お試しください。");
        if (!((string?)r!["scope"] ?? "").Split(' ').Contains(Scope))
            throw new LoginFailedException("Googleドライブへの保存が許可されていません。ログイン画面で許可してください。");
        Account.AccessToken = token;
        Account.ExpiresAt = DateTime.UtcNow.AddSeconds(((double?)r["expires_in"] ?? 3600) - 60);
        Save();
    }

    static async Task<string> ReceiveAsync(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var connection = await listener.AcceptTcpClientAsync(ct);
            using var stream = connection.GetStream();
            // ブラウザーは、何も送らない接続や favicon の要求もしてくる。それらは読み飛ばす
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                using var reader = new StreamReader(stream, leaveOpen: true);
                var parts = (await reader.ReadLineAsync(limit.Token) ?? "").Split(' ');
                while (await reader.ReadLineAsync(limit.Token) is { Length: > 0 }) { }
                var mine = parts is ["GET", var path, ..] && path.StartsWith("/?");
                var q = System.Web.HttpUtility.ParseQueryString(mine ? parts[1][2..] : "");
                mine = mine && q["state"] == state;
                var code = q["code"] ?? "";
                var body = Encoding.UTF8.GetBytes(!mine ? "" : code != ""
                    ? "Googleの確認が終わりました。このタブを閉じて、のこり帳に戻ってください。" : "ログインできませんでした。のこり帳に戻ってください。");
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(mine ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/plain; charset=utf-8\r\n"
                    + $"Cache-Control: no-store\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n"), limit.Token);
                await stream.WriteAsync(body, limit.Token);
                if (!mine) continue;
                return code != "" ? code : throw new LoginFailedException("Googleログインがキャンセルされました。");
            }
            catch (IOException) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
    }
}
