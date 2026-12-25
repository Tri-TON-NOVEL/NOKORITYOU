using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nokori.Core;

/// <summary>接続先と保存場所。--dummy を付けた時だけ、このPC内のダミーへ切り替える</summary>
public sealed record Endpoints(string Login, string Token, string Api, string Upload)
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
    public string Email { get; set; } = "";
    public string User { get; set; } = ""; // クラウドの保存データにつける名前
    public string Key { get; set; } = ""; // データの鍵（Vault）。一度パスワードを入力すれば、次からは聞かない
    // 約1時間有効
    public string AccessToken { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}

public static partial class ClientFile
{
    [GeneratedRegex(@"^\d+-[a-z0-9]+\.apps\.googleusercontent\.com$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();

    public static bool IsClientId(string s) => IdPattern().IsMatch(s);

    /// <summary>貼り付けられたクライアントIDを確かめる</summary>
    public static string ParseId(string input)
    {
        var s = Clean(input);
        if (s == "") throw new InvalidDataException("クライアントIDを入力してください。");
        if (s.StartsWith("GOCSPX-")) throw new InvalidDataException("これはクライアント シークレットです。「クライアント ID」のほうを貼り付けてください。");
        if (!IsClientId(s)) throw new InvalidDataException("クライアントIDの形ではないようです。「.apps.googleusercontent.com」で終わる文字列を貼り付けてください。");
        return s;
    }

    public static string ParseSecret(string input)
    {
        var s = Clean(input);
        if (s == "") throw new InvalidDataException("クライアント シークレットを入力してください。");
        if (IsClientId(s)) throw new InvalidDataException("これはクライアントIDです。「クライアント シークレット」のほうを貼り付けてください。");
        return s;
    }

    /// <summary>ユーザー名を整える。クラウドのファイル名に入れるので、使えない文字は断る（Web 版の parseUser と同じ）</summary>
    public static string ParseUser(string input)
    {
        var s = input.Normalize().Trim();
        if (s == "") throw new InvalidDataException("ユーザー名を入力してください。");
        if (s.Length > 30) throw new InvalidDataException("ユーザー名は30文字までにしてください。");
        if (s.Any(c => char.IsControl(c) || c is '/' or '\\' or '|')) throw new InvalidDataException("ユーザー名に「/」「\\」「|」は使えません。");
        return s;
    }

    /// <summary>同じ Google アカウントの人はファイルを手に入れられるので、短いパスワードは断る</summary>
    public static string ParsePassword(string s) =>
        s.Normalize().Length >= 8 ? s : throw new InvalidDataException("パスワードは8文字以上にしてください。");

    static string Clean(string s) => s.Trim().Trim('\'', '"', '「', '」', ' ');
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

    public bool HasData(string owner) => File.Exists(DataPath(owner));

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

    /// <summary>このPCで使った全員のうち、未保存の変更が残っている人がいるか</summary>
    public bool HasUnsaved => Directory.EnumerateFiles(dir, "data-*.json.dirty").Any();
    public void DeleteAllData()
    {
        foreach (var f in Directory.GetFiles(dir, "data-*.json").Concat(Directory.GetFiles(dir, "data-*.json.dirty"))) File.Delete(f);
    }
    public void DeleteData(string owner) { File.Delete(DataPath(owner)); SetDirty(owner, false); }
}
