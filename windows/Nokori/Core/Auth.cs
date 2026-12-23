using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Nokori.Core;

public sealed class LoginRequiredException(string message) : Exception(message);
public sealed class LoginFailedException(string message) : Exception(message);

/// <summary>
/// ブラウザーで Web 版のログイン用ページ（windows.html）を開き、約1時間有効の許可をこのPC内で受け取る。
/// Web 版と同じ場所からログインするので、Google Cloud への追加の登録は要らない。
/// </summary>
public sealed class Auth(Endpoints ep, LocalFiles files, Action<string> openBrowser)
{
    public const string ReceiveUri = "http://localhost:53178/"; // windows.js の APP と同じにする
    const string Scope = "https://www.googleapis.com/auth/drive.appdata"; // アプリ専用領域だけ

    public Credentials Account { get; private set; } = files.LoadCredentials();

    public bool IsConfigured => Account.ClientId != "";
    public bool HasLogin => Account.AccessToken != "" && DateTime.UtcNow < Account.ExpiresAt;

    public void Save() => files.SaveCredentials(Account);

    public void SetClient(string id)
    {
        if (id != Account.ClientId) Account.AccessToken = "";
        Account.ClientId = id;
        Save();
    }

    public void InvalidateAccessToken()
    {
        Account.AccessToken = "";
        Save();
    }

    public void Forget()
    {
        Account.AccessToken = Account.Email = "";
        Save();
    }

    public string GetAccessToken() => HasLogin ? Account.AccessToken : throw new LoginRequiredException("ログインが必要です");

    public async Task LoginAsync(CancellationToken ct)
    {
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        using var listener = new HttpListener();
        listener.Prefixes.Add(ReceiveUri);
        try { listener.Start(); }
        catch (HttpListenerException) { throw new LoginFailedException("ログイン結果の受け取り口（53178番）を別のプログラムが使っています。"); }
        using var stop = ct.Register(listener.Abort);
        // # より後ろはサーバーへ送られない
        openBrowser($"{ep.LoginPage}#client={Uri.EscapeDataString(Account.ClientId)}&state={state}");

        var r = await ReceiveAsync(listener, state, ct);
        if (!r.GetValueOrDefault("scope", "").Split(' ').Contains(Scope) || r.GetValueOrDefault("access_token", "") == ""
            || !double.TryParse(r.GetValueOrDefault("expires_in"), System.Globalization.CultureInfo.InvariantCulture, out var seconds))
            throw new LoginFailedException("ログインを確認できませんでした。もう一度お試しください。");
        Account.AccessToken = r["access_token"];
        Account.ExpiresAt = DateTime.UtcNow.AddSeconds(seconds - 60);
        Save();
    }

    // 結果はURLの # の後ろに付く。ページの中からしか読めないので、受け取って送り直す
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
}
