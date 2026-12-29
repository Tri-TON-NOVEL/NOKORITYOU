using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nokori.Core;

/// <summary>期日前の表示の1段階。締め切りまでの残りが Amount 日（時間）以下になったら、行の色を変える</summary>
public sealed record Stage(bool On, double Amount, bool Hours, bool Background, string Color)
{
    public double Limit => Amount * (Hours ? 1 : 24);
}

/// <summary>予定・備忘録・設定・日ごとの休みなどのうちの1件。保存形式は Web 版（app/js/model.js）と同じ</summary>
public sealed partial record Item
{
    static readonly string[] Types = ["schedule", "memo", "work", "dayoff", "prefs", "holidays", "goals"];
    public static readonly string[] Sorts = ["title", "date", "total", "business", "office"];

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
    public TimeOnly? Time { get; init; }     // 終日なら null
    public DateOnly? Due { get; init; }      // memo: 知らせる日。なければ null
    public Stage[]? Stages { get; init; }    // 期日前の表示。使っていなければ null
    public int? Pin { get; init; }           // ★固定の順番
    public string Kind { get; init; } = "";  // dayoff: company / paid（以前の版の work も残す）
    public int Weekdays { get; init; }       // work（以前の版）: 日曜を最下位にしたビット
    public bool Holidays { get; init; }      // work（以前の版）
    public double Pace { get; init; } = 2;   // prefs: 週の出社日数
    public bool Include { get; init; }       // prefs: 基準日も含める
    public string Sort { get; init; } = "date"; // prefs
    public bool Desc { get; init; }          // prefs
    public DateOnly[] Days { get; init; } = []; // holidays: 公式CSVの1年分の祝日

    public string Goals { get; init; } = ""; // goals: 1行に1つずつ書いた目標

    /// <summary>締め切りの日時。終日はその日の終わりまで</summary>
    public DateTime Deadline => Date.ToDateTime(Time ?? new TimeOnly(23, 59));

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
        if (Type == "prefs")
        {
            o["pace"] = Pace;
            o["include"] = Include;
            o["sort"] = Sort;
            o["desc"] = Desc;
            return o;
        }
        if (Type == "holidays")
        {
            o["days"] = new JsonArray([.. Days.Select(d => (JsonNode)Text(d))]);
            return o;
        }
        if (Type == "goals")
        {
            o["text"] = Goals;
            return o;
        }
        o["title"] = Title;
        o["note"] = Note;
        o["createdAt"] = CreatedAt;
        // done より前に置く（理由は model.js の cleanItem）
        if (IsMemo && Due is { } due) o["due"] = Text(due);
        o["done"] = Done;
        if (!IsSchedule) return o;
        // 並び順は Web 版と同じにする（理由は model.js の cleanItem）
        if (Time is { } t) o["time"] = Text(t);
        if (Stages is { } stages)
            o["stages"] = new JsonArray([.. stages.Select(s => (JsonNode)new JsonObject
                { ["on"] = s.On, ["amount"] = s.Amount, ["hours"] = s.Hours, ["bg"] = s.Background, ["color"] = s.Color })]);
        if (Pin is { } pin) o["pin"] = pin;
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
        if (type == "prefs")
            return item with
            {
                Pace = Real(o, "pace") is { } p ? Math.Clamp(Math.Floor(p * 2 + 0.5) / 2, 0, 5) : 2, Include = Flag(o, "include"),
                Sort = Str(o, "sort") is { } sort && Sorts.Contains(sort) ? sort : "date", Desc = Flag(o, "desc"),
            };
        if (type == "holidays")
        {
            var days = (o["days"] as JsonArray ?? []).Select(n => n is JsonValue v && v.TryGetValue(out string? s) ? ParseDay(s) : null)
                .OfType<DateOnly>().Where(d => id == $"holidays:{d.Year}").Distinct().Order().ToArray();
            return days.Length > 0 ? item with { Days = days } : null;
        }
        if (type == "goals") return item with { Goals = Str(o, "text") ?? "" };
        item = item with
        {
            Title = Str(o, "title") ?? "", Note = Str(o, "note") ?? "",
            CreatedAt = Num(o, "createdAt") ?? updated, Done = Flag(o, "done"),
        };
        if (type == "memo") return item with { Due = Day(o, "due") };
        if (Day(o, "date") is not { } date) return null;
        // 締め切りは1つ。以前の版で期間のあった予定は、終わりを締め切りにする
        var (time, end) = (Clock(o, "time"), Day(o, "endDate") is { } e && e > date ? Day(o, "endDate") : null);
        if (time is not null && end is not null) time = Clock(o, "endTime") ?? time;
        return item with
        {
            Date = end ?? date, Time = time, Stages = CleanStages((o["stages"] as JsonArray ?? []).Select(ReadStage).OfType<Stage>()),
            Pin = Real(o, "pin") is { } pin && pin == Math.Floor(pin) && Math.Abs(pin) < int.MaxValue ? (int)pin : null,
        };
    }

    /// <summary>有効な段階が1つもなければ保存しない</summary>
    public static Stage[]? CleanStages(IEnumerable<Stage> list)
    {
        var stages = list.Where(s => s.Amount is >= 0 and <= 100000 && ColorPattern().IsMatch(s.Color)).Take(3)
            .Select(s => s with { Amount = Math.Floor(s.Amount * 10 + 0.5) / 10, Color = s.Color.ToLowerInvariant() }).ToArray();
        return stages.Any(s => s.On) ? stages : null;
    }

    static Stage? ReadStage(JsonNode? n) => n is JsonObject s && Real(s, "amount") is { } amount && Str(s, "color") is { } color
        ? new(Flag(s, "on"), amount, Flag(s, "hours"), Flag(s, "bg"), color) : null;

    [GeneratedRegex("^#[0-9a-f]{6}$", RegexOptions.IgnoreCase)]
    private static partial Regex ColorPattern();

    static DateOnly? ParseDay(string? s) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    static double? Real(JsonObject o, string k) =>
        o[k] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture) : null;
    static DateOnly? Day(JsonObject o, string k) => ParseDay(Str(o, k));
    static TimeOnly? Clock(JsonObject o, string k) =>
        TimeOnly.TryParseExact(Str(o, k), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    static bool Flag(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out bool b) && b;
    static long? Num(JsonObject o, string k) => (long?)Real(o, k);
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

    /// <summary>items をバックアップの内容に戻すために、保存し直す項目。バックアップの後に増えた項目は削除にする。
    /// 更新日時は Put で新しくなるので、他の端末にも戻した内容が伝わる</summary>
    public static Item[] RestoreChanges(IReadOnlyCollection<Item> items, IReadOnlyCollection<Item> backup)
    {
        static string Text(Item i) => (i with { UpdatedAt = 0 }).ToJson().ToJsonString(Json);
        var now = items.ToDictionary(i => i.Id);
        var kept = backup.Where(i => !i.Deleted).Select(i => i.Id).ToHashSet();
        return [.. backup.Where(i => !i.Deleted && !(now.TryGetValue(i.Id, out var x) && Text(x) == Text(i))),
            .. items.Where(i => !i.Deleted && !kept.Contains(i.Id)).Select(i => i with { Deleted = true })];
    }

    /// <summary>今の時点で当てはまる、締め切りに一番近い段階</summary>
    public static Stage? ActiveStage(Item item, DateTime now) =>
        item.Stages?.Where(s => s.On && (item.Deadline - Minute(now)).TotalHours <= s.Limit).MinBy(s => s.Limit);

    public static bool IsExpired(Item item, DateTime now) => item.Deadline < Minute(now);

    static DateTime Minute(DateTime t) => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);

    static IEnumerable<Item> Pinned(IEnumerable<Item> items) =>
        items.Where(i => i is { IsSchedule: true, Deleted: false, Done: false, Pin: not null }).OrderBy(i => i.Pin).ThenBy(i => i.CreatedAt);

    /// <summary>★固定を先に、残りを設定の順に並べる</summary>
    public static List<Item> Order(IEnumerable<Item> items, WorkDays cal, DateOnly baseDate)
    {
        var open = items.Where(i => i is { IsSchedule: true, Deleted: false, Done: false }).ToList();
        var counts = open.ToDictionary(i => i.Id, i => cal.Count(baseDate, i.Date));
        var ja = StringComparer.Create(CultureInfo.GetCultureInfo("ja-JP"), false);
        int Compare(Item a, Item b)
        {
            var (x, y) = (counts[a.Id], counts[b.Id]);
            return cal.Prefs.Sort switch
            {
                "title" => ja.Compare(a.Title, b.Title),
                "total" => x.Total.CompareTo(y.Total),
                "business" => (x.Business ?? int.MaxValue).CompareTo(y.Business ?? int.MaxValue),
                "office" => (x.Office ?? int.MaxValue).CompareTo(y.Office ?? int.MaxValue),
                _ => a.Deadline.CompareTo(b.Deadline) is var c and not 0 ? c : a.CreatedAt.CompareTo(b.CreatedAt),
            };
        }
        var value = Comparer<Item>.Create((a, b) => cal.Prefs.Desc ? Compare(b, a) : Compare(a, b));
        return [.. Pinned(open), .. open.Where(i => i.Pin is null).OrderBy(i => i, value).ThenBy(i => i.Deadline).ThenBy(i => i.CreatedAt)];
    }

    /// <summary>★の付け外し。付けた時は★の最後に入る</summary>
    public static Item TogglePin(IEnumerable<Item> items, Item item) =>
        item with { Pin = item.Pin is null ? Pinned(items).Select(i => i.Pin!.Value).Append(0).Max() + 1 : null };

    /// <summary>★どうしの並べ替え。順番の変わった項目だけを返す</summary>
    public static Item[] MovePin(IEnumerable<Item> items, string id, string targetId, bool after)
    {
        var list = Pinned(items).ToList();
        if (id == targetId || list.Find(i => i.Id == id) is not { } source || list.All(i => i.Id != targetId)) return [];
        list.Remove(source);
        list.Insert(list.FindIndex(i => i.Id == targetId) + (after ? 1 : 0), source);
        return [.. list.Select((x, i) => (Item: x, Pin: i + 1)).Where(x => x.Item.Pin != x.Pin).Select(x => x.Item with { Pin = x.Pin })];
    }

    /// <summary>日にちになった（過ぎたものも含む）、未完了の備忘録。日にちの順</summary>
    public static List<Item> DueMemos(IEnumerable<Item> items, DateOnly today) =>
        [.. items.Where(i => i is { IsMemo: true, Deleted: false, Done: false } && i.Due <= today).OrderBy(i => i.Due).ThenBy(i => i.CreatedAt)];

    public static string Goals(IEnumerable<Item> items) => items.FirstOrDefault(i => i is { Type: "goals", Deleted: false })?.Goals ?? "";

    /// <summary>目標を1行ずつに分ける。空の行は除く</summary>
    public static string[] GoalLines(IEnumerable<Item> items) =>
        Goals(items).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    static readonly Regex UrlText = new(@"(?:\bhttps?://|\bwww\.)[a-z0-9][!#-;=?-_a-~]*", RegexOptions.ECMAScript | RegexOptions.IgnoreCase);

    /// <summary>文章を、URLのところとそれ以外に分ける。URLのところだけ Url が付く</summary>
    public static List<(string Text, string? Url)> LinkParts(string text)
    {
        List<(string, string?)> parts = [];
        var end = 0;
        foreach (Match m in UrlText.Matches(text))
        {
            var s = m.Value;
            // 文の終わりの記号や、文のほうのかっこは、URLに含めない
            while (s.Length > 0 && (".,;:!?'".Contains(s[^1]) || s[^1] == ')' && s.Count(c => c == ')') > s.Count(c => c == '('))) s = s[..^1];
            var url = s.StartsWith("www", StringComparison.OrdinalIgnoreCase) ? "https://" + s : s;
            if (!Uri.TryCreate(url, UriKind.Absolute, out _)) continue;
            if (m.Index > end) parts.Add((text[end..m.Index], null));
            parts.Add((s, url));
            end = m.Index + s.Length;
        }
        if (end < text.Length) parts.Add((text[end..], null));
        return parts;
    }

    /// <summary>今日が締め切りの、時刻つきの予定の残り時間</summary>
    public static string TimeLeft(Item item, DateTime now)
    {
        now = Minute(now);
        if (item.Time is null || item.Date != DateOnly.FromDateTime(now) || item.Deadline < now) return "";
        var left = item.Deadline - now;
        var (h, m) = ((int)left.TotalHours, left.Minutes);
        return $"あと{(h > 0 ? $"{h}時間" : "")}{(m > 0 || h == 0 ? $"{m}分" : "")}";
    }
}
