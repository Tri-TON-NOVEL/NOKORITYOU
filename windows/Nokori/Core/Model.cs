using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nokori.Core;

/// <summary>予定または備忘録の1件。保存形式は Web 版（app/js/model.js）と同じ</summary>
public sealed record Item
{
    public required string Id { get; init; }
    public bool IsMemo { get; init; }
    public long UpdatedAt { get; init; }
    public bool Deleted { get; init; }
    public string Title { get; init; } = "";
    public string Note { get; init; } = "";
    public long CreatedAt { get; init; }
    public bool Done { get; init; }
    public DateOnly Date { get; init; }

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["id"] = Id, ["type"] = IsMemo ? "memo" : "schedule", ["updatedAt"] = UpdatedAt };
        if (Deleted) { o["deleted"] = true; return o; }
        o["title"] = Title;
        o["note"] = Note;
        o["createdAt"] = CreatedAt;
        if (IsMemo) o["done"] = Done;
        else o["date"] = Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return o;
    }

    public static Item? FromJson(JsonNode? n)
    {
        if (n is not JsonObject o || Str(o, "id") is not { } id || Num(o, "updatedAt") is not { } updated) return null;
        var memo = Str(o, "type") == "memo";
        if (Flag(o, "deleted")) return new Item { Id = id, IsMemo = memo, UpdatedAt = updated, Deleted = true };
        DateOnly date = default;
        if (!memo && !DateOnly.TryParseExact(Str(o, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return null;
        return new Item
        {
            Id = id, IsMemo = memo, UpdatedAt = updated, Date = date,
            Title = Str(o, "title") ?? "", Note = Str(o, "note") ?? "",
            CreatedAt = Num(o, "createdAt") ?? updated, Done = memo && Flag(o, "done"),
        };
    }

    static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    static bool Flag(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out bool b) && b;
    static long? Num(JsonObject o, string k) =>
        o[k] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? (long)double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture) : null;
}

public static class Model
{
    const long TombstoneTtl = 180L * 86400000; // Web 版と同じ
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string Serialize(IEnumerable<Item> items) =>
        new JsonObject { ["version"] = 1, ["items"] = new JsonArray([.. items.Select(i => (JsonNode)i.ToJson())]) }.ToJsonString(Json);

    /// <summary>読み取れない形式なら例外にする。空とみなしてクラウドを上書きしないため</summary>
    public static List<Item> Parse(string text)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text); }
        catch (JsonException e) { throw new InvalidDataException("保存データの形式を読み取れません", e); }
        if (root is not JsonObject o || o["version"]?.ToJsonString() != "1" || o["items"] is not JsonArray a)
            throw new InvalidDataException("保存データの形式を読み取れません");
        return [.. a.Select(Item.FromJson).OfType<Item>()];
    }

    /// <summary>項目ごとに、更新日時が新しい方を採用する</summary>
    public static List<Item> Merge(IEnumerable<IEnumerable<Item>> lists, long? now = null)
    {
        var map = new Dictionary<string, Item>();
        foreach (var item in lists.SelectMany(x => x))
        {
            if (!map.TryGetValue(item.Id, out var cur) || item.UpdatedAt > cur.UpdatedAt ||
                (item.UpdatedAt == cur.UpdatedAt &&
                 string.CompareOrdinal(item.ToJson().ToJsonString(Json), cur.ToJson().ToJsonString(Json)) > 0))
                map[item.Id] = item;
        }
        var t = now ?? Now;
        return [.. map.Values.Where(x => !x.Deleted || t - x.UpdatedAt < TombstoneTtl).OrderBy(x => x.Id, StringComparer.Ordinal)];
    }

    public static List<Item> Put(List<Item> items, Item item, long? now = null)
    {
        var prev = items.Find(x => x.Id == item.Id);
        var next = item with { UpdatedAt = Math.Max(now ?? Now, prev is null ? 0 : prev.UpdatedAt + 1) };
        return [.. items.Where(x => x.Id != item.Id), next];
    }

    public static int DaysUntil(DateOnly date, DateOnly today) => date.DayNumber - today.DayNumber;
}
