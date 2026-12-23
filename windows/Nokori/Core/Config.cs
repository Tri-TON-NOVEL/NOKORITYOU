using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nokori.Core;

/// <summary>接続先と保存場所。--dummy を付けた時だけ、このPC内のダミーへ切り替える</summary>
public sealed record Endpoints(string Auth, string Token, string Api, string Upload)
{
    public static readonly Endpoints Google = new(
        "https://accounts.google.com/o/oauth2/v2/auth", "https://oauth2.googleapis.com/token",
        "https://www.googleapis.com/drive/v3", "https://www.googleapis.com/upload/drive/v3");

    const string D = "http://localhost:5179/__dummy";
    public static readonly Endpoints Dummy = new($"{D}/auth", $"{D}/token", $"{D}/drive/v3", $"{D}/upload/drive/v3");
}

public sealed class Credentials
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string Email { get; set; } = "";
    // IDだけの方式で使う。約1時間有効
    public string AccessToken { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}

public static partial class ClientFile
{
    [GeneratedRegex(@"^\d+-[a-z0-9]+\.apps\.googleusercontent\.com$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();

    public static bool IsClientId(string s) => IdPattern().IsMatch(s);

    /// <summary>貼り付けられたクライアントIDを確かめる。Web 版の「他の端末用のリンク」でもよい</summary>
    public static string ParseId(string input)
    {
        var s = input.Trim();
        var at = s.IndexOf("#client=", StringComparison.Ordinal);
        if (at >= 0) s = Uri.UnescapeDataString(s[(at + 8)..].Split('&')[0]);
        s = s.Trim('\'', '"', '「', '」', ' ');
        if (s == "") throw new InvalidDataException("クライアントIDを入力してください。");
        if (s.StartsWith("GOCSPX-")) throw new InvalidDataException("これはクライアント シークレットです。「クライアント ID」のほうを貼り付けてください。");
        if (!IsClientId(s)) throw new InvalidDataException("クライアントIDの形ではないようです。「.apps.googleusercontent.com」で終わる文字列を貼り付けてください。");
        return s;
    }

    /// <summary>Google Cloud からダウンロードした JSON を読む</summary>
    public static (string Id, string Secret) Parse(string json)
    {
        JsonNode? web;
        try { web = JsonNode.Parse(json)?["web"]; }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new InvalidDataException("Googleからダウンロードした JSON ファイルではないようです。"); }
        if (web is not JsonObject)
            throw new InvalidDataException("種類が「ウェブ アプリケーション」のクライアントの JSON ファイルを選んでください。");
        var id = web["client_id"]?.ToString() ?? "";
        var secret = web["client_secret"]?.ToString() ?? "";
        if (!IsClientId(id) || secret == "") throw new InvalidDataException("ファイルにクライアントIDかシークレットがありません。");
        if (web["redirect_uris"] is not JsonArray uris || !uris.Any(u => u?.ToString() == Auth.RedirectUri))
            throw new InvalidDataException($"「承認済みのリダイレクト URI」に {Auth.RedirectUri} がありません。Googleの画面で追加し、JSON をダウンロードし直してください。");
        return (id, secret);
    }
}

/// <summary>端末内の保存。ログイン情報は Windows の機能で暗号化し、このユーザー以外は読めないようにする</summary>
public sealed class LocalFiles
{
    readonly string dir;
    public LocalFiles(string dir) { this.dir = dir; Directory.CreateDirectory(dir); }

    static void Write(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".tmp", bytes); // 書き込み中に電源が切れても元のファイルを壊さない
        File.Move(path + ".tmp", path, true);
    }

    string CredentialPath => Path.Combine(dir, "account.bin");

    public Credentials LoadCredentials()
    {
        try
        {
            var b = ProtectedData.Unprotect(File.ReadAllBytes(CredentialPath), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Credentials>(b) ?? new();
        }
        catch (Exception e) when (e is IOException or CryptographicException or JsonException) { return new(); }
    }

    public void SaveCredentials(Credentials c) =>
        Write(CredentialPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(c), null, DataProtectionScope.CurrentUser));

    string DataPath(string owner) =>
        Path.Combine(dir, $"data-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)))[..16]}.json");

    public List<Item> LoadData(string owner)
    {
        var path = DataPath(owner);
        if (!File.Exists(path)) return [];
        try { return Model.Parse(File.ReadAllText(path)); }
        catch (InvalidDataException)
        {
            File.Move(path, path + ".broken", true); // 消さずに残す
            return [];
        }
    }

    public void SaveData(string owner, List<Item> items) => Write(DataPath(owner), Encoding.UTF8.GetBytes(Model.Serialize(items)));

    // 未保存の印は別ファイル。印を先に付けてからデータを書く
    public bool IsDirty(string owner) => File.Exists(DataPath(owner) + ".dirty");
    public void SetDirty(string owner, bool on)
    {
        if (on) File.WriteAllText(DataPath(owner) + ".dirty", "");
        else File.Delete(DataPath(owner) + ".dirty");
    }

    public void DeleteData(string owner) { File.Delete(DataPath(owner)); SetDirty(owner, false); }
}
