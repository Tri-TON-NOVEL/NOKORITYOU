using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nokori.Core;

/// <summary>クラウドの保存データの暗号化。鍵の持ち方と形式は Web 版（app/js/vault.js）の説明どおりで、必ず同じにする</summary>
public static class Vault
{
    const int Iterations = 600000;

    static JsonObject Seal(string key, byte[] plain)
    {
        var iv = RandomNumberGenerator.GetBytes(12);
        var body = new byte[plain.Length + 16]; // 末尾の16バイトは改ざん検出用
        using var aes = new AesGcm(Convert.FromBase64String(key), 16);
        aes.Encrypt(iv, plain, body.AsSpan(0, plain.Length), body.AsSpan(plain.Length));
        return new() { ["iv"] = Convert.ToBase64String(iv), ["data"] = Convert.ToBase64String(body) };
    }

    /// <summary>鍵が違えば null</summary>
    static byte[]? Unseal(string key, JsonNode box)
    {
        var body = Convert.FromBase64String((string)box["data"]!);
        var plain = new byte[body.Length - 16];
        using var aes = new AesGcm(Convert.FromBase64String(key), 16);
        try { aes.Decrypt(Convert.FromBase64String((string)box["iv"]!), body.AsSpan(0, plain.Length), body.AsSpan(plain.Length), plain); }
        catch (AuthenticationTagMismatchException) { return null; }
        return plain;
    }

    static string FromPassword(string password, byte[] salt) => Convert.ToBase64String(
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize()), salt, Iterations, HashAlgorithmName.SHA256, 32));

    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public static bool IsEncrypted(JsonNode? raw) => raw is JsonObject && raw["version"]?.ToJsonString() == "2";

    public static JsonNode ParseFile(string text)
    {
        try { return JsonNode.Parse(text) ?? throw new JsonException(); }
        catch (JsonException) { throw new InvalidDataException("保存データの形式を読み取れません。"); }
    }

    /// <summary>データの鍵をパスワードで包む</summary>
    public static JsonObject Lock(string key, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new()
        {
            ["iterations"] = Iterations, ["salt"] = Convert.ToBase64String(salt),
            ["key"] = Seal(FromPassword(password, salt), Convert.FromBase64String(key)),
        };
    }

    /// <summary>パスワードでデータの鍵を取り出す。違えば null</summary>
    public static string? Unlock(JsonNode raw, string password)
    {
        if (raw["iterations"]?.ToJsonString() != Iterations.ToString()) throw new InvalidDataException("保存データの形式を読み取れません。");
        return Unseal(FromPassword(password, Convert.FromBase64String((string)raw["salt"]!)), raw["key"]!) is { } key ? Convert.ToBase64String(key) : null;
    }

    /// <summary>head: 鍵を包んだ部分（Lock の結果と admin）</summary>
    public static string Encrypt(JsonNode head, string key, string text)
    {
        var o = new JsonObject { ["version"] = 2 };
        foreach (var name in new[] { "iterations", "salt", "key", "admin" }) o[name] = head[name]?.DeepClone();
        foreach (var (name, value) in Seal(key, Encoding.UTF8.GetBytes(text))) o[name] = value!.DeepClone();
        return o.ToJsonString();
    }

    /// <summary>鍵が違えば null</summary>
    public static string? Decrypt(JsonNode raw, string key) => Unseal(key, raw) is { } b ? Encoding.UTF8.GetString(b) : null;

    /// <summary>head のパスワードの部分だけを付け直す</summary>
    public static string ChangePassword(JsonNode raw, string key, string password)
    {
        foreach (var (name, value) in Lock(key, password)) raw[name] = value!.DeepClone();
        return raw.ToJsonString();
    }

    /// <summary>user を管理者にする</summary>
    public static string NewAdmin(string user, string key)
    {
        using var rsa = RSA.Create(3072);
        return new JsonObject
        {
            ["version"] = 1, ["id"] = Guid.NewGuid().ToString(), ["user"] = user,
            ["publicKey"] = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()), ["privateKey"] = Seal(key, rsa.ExportPkcs8PrivateKey()),
        }.ToJsonString();
    }

    public static JsonObject WrapForAdmin(JsonNode admin, string key)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String((string)admin["publicKey"]!), out _);
        return new()
        {
            ["id"] = (string)admin["id"]!,
            ["data"] = Convert.ToBase64String(rsa.Encrypt(Convert.FromBase64String(key), RSAEncryptionPadding.OaepSHA256)),
        };
    }

    /// <summary>管理者として、他の人のデータの鍵を取り出す。できなければ null</summary>
    public static string? UnwrapAsAdmin(JsonNode admin, string adminKey, JsonNode raw)
    {
        if ((string?)raw["admin"]?["id"] != (string?)admin["id"] || Unseal(adminKey, admin["privateKey"]!) is not { } pkcs8) return null;
        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(pkcs8, out _);
        return Convert.ToBase64String(rsa.Decrypt(Convert.FromBase64String((string)raw["admin"]!["data"]!), RSAEncryptionPadding.OaepSHA256));
    }
}
