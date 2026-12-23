using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nokori.Core;

/// <summary>予定・備忘録・出社する曜日・日ごとの休みのうちの1件。保存形式は Web 版（app/js/model.js）と同じ</summary>
public sealed record Item
{
    static readonly string[] Types = ["schedule", "memo", "work", "dayoff"];

    public required string Id { get; init; }
    public string Type { get; init; } = "schedule";
    public bool IsMemo { get => Type == "memo"; init => Type = value ? "memo" : "schedule"; }
    public bool IsSchedule => Type == "schedule";
    public long UpdatedAt { get; init; }
    public bool Deleted { get; init; }
    public string Title { get; init; } = "";
    public string Note { get; init; } = "";
    public long CreatedAt { get; init; }
    public bool Done { get; init; }
    public DateOnly Date { get; init; }
    public DateOnly? EndDate { get; init; }  // 1日だけなら null
    public TimeOnly? Time { get; init; }     // 終日なら null
    public TimeOnly? EndTime { get; init; }
    public string Kind { get; init; } = "";  // dayoff: company / paid / work
    public int Weekdays { get; init; }       // work: 日曜を最下位にしたビット
    public bool Holidays { get; init; }      // work: 祝日を休みにする

    public DateOnly LastDate => EndDate ?? Date;
    public DateTime Start => Date.ToDateTime(Time ?? TimeOnly.MinValue);
    public DateTime End => LastDate.ToDateTime(EndTime ?? TimeOnly.MinValue);

    static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string Text(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["id"] = Id, ["type"] = Type, ["updatedAt"] = UpdatedAt };
        if (Deleted) { o["deleted"] = true; return o; }
        if (Type == "work")
        {
            o["weekdays"] = new JsonArray([.. Enumerable.Range(0, 7).Where(d => (Weekdays >> d & 1) == 1).Select(d => (JsonNode)d)]);
            o["holidays"] = Holidays;
            return o;
        }
        if (Type == "dayoff")
        {
            o["day"] = Text(Date);
            o["kind"] = Kind;
            return o;
        }
        o["title"] = Title;
        o["note"] = Note;
        o["createdAt"] = CreatedAt;
        o["done"] = Done;
        if (!IsSchedule) return o;
        // 並び順は Web 版と同じにする（理由は model.js の cleanItem）
        if (EndDate is { } ed && ed > Date) o["endDate"] = Text(ed);
        if (Time is { } t)
        {
            o["endTime"] = Text(EndTime ?? t);
            o["time"] = Text(t);
        }
        o["date"] = Text(Date);
        return o;
    }

    public static Item? FromJson(JsonNode? n)
    {
        if (n is not JsonObject o || Str(o, "id") is not { } id || Num(o, "updatedAt") is not { } updated) return null;
        var type = Str(o, "type") is { } s && Types.Contains(s) ? s : "schedule";
        var item = new Item { Id = id, Type = type, UpdatedAt = updated };
        if (Flag(o, "deleted")) return item with { Deleted = true };
        if (type == "work")
        {
            var days = 0;
            if (o["weekdays"] is JsonArray a)
                foreach (var v in a.OfType<JsonValue>())
                    if (v.TryGetValue(out int d) && d is >= 0 and <= 6) days |= 1 << d;
            return item with { Weekdays = days, Holidays = Flag(o, "holidays") };
        }
        if (type == "dayoff")
            return Day(o, "day") is { } day && Str(o, "kind") is ("company" or "paid" or "work") and var kind
                ? item with { Date = day, Kind = kind } : null;
        item = item with
        {
            Title = Str(o, "title") ?? "", Note = Str(o, "note") ?? "",
            CreatedAt = Num(o, "createdAt") ?? updated, Done = Flag(o, "done"),
        };
        if (type == "memo") return item;
        if (Day(o, "date") is not { } date) return null;
        var (endDate, time, endTime) = (Day(o, "endDate"), Clock(o, "time"), Clock(o, "endTime"));
        if (endDate <= date) endDate = null;
        if (time is null) endTime = null;
        else if (endTime is null || endDate is null && endTime < time) endTime = time;
        return item with { Date = date, EndDate = endDate, Time = time, EndTime = endTime };
    }

    static DateOnly? Day(JsonObject o, string k) =>
        DateOnly.TryParseExact(Str(o, k), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    static TimeOnly? Clock(JsonObject o, string k) =>
        TimeOnly.TryParseExact(Str(o, k), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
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

    /// <summary>今日の時刻つき予定の、残り時間か状態</summary>
    public static string TimeLeft(Item item, DateTime now)
    {
        if (item.Time is null) return "";
        now = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        if (now >= item.Start) return now < item.End ? "進行中" : "終了";
        var left = item.Start - now;
        var (h, m) = ((int)left.TotalHours, left.Minutes);
        return $"あと{(h > 0 ? $"{h}時間" : "")}{(m > 0 || h == 0 ? $"{m}分" : "")}";
    }
}
