namespace Nokori.Core;

/// <summary>出社日の計算。規則は Web 版（app/js/workdays.js）と同じにする</summary>
public sealed class WorkDays
{
    const int MaxDays = 7320; // 約20年より先は数えない
    static readonly Dictionary<int, Dictionary<DateOnly, string>> Cache = [];
    readonly Dictionary<DateOnly, string> marks;

    public Item Work { get; }

    public WorkDays(IEnumerable<Item> items)
    {
        var live = items.Where(i => !i.Deleted).ToList();
        Work = live.Find(i => i.Type == "work") ?? Default;
        marks = live.Where(i => i.Type == "dayoff").ToDictionary(i => i.Date, i => i.Kind);
    }

    public static Item Default => new() { Id = "work", Type = "work", Weekdays = 0b0111110, Holidays = true };
    public static string DayoffId(DateOnly d) => $"dayoff:{d:yyyy-MM-dd}";

    public string? Mark(DateOnly d) => marks.GetValueOrDefault(d);
    public string? Holiday(DateOnly d) => Work.Holidays ? HolidaysOf(d.Year).GetValueOrDefault(d) : null;

    /// <summary>個別の指定が、祝日や曜日より優先</summary>
    public bool IsWork(DateOnly d) => Mark(d) is { } mark
        ? mark == "work"
        : (Work.Weekdays >> (int)d.DayOfWeek & 1) == 1 && Holiday(d) is null;

    /// <summary>基準日の翌日から当日までの出社日数。遠すぎる日は null</summary>
    public int? Count(DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber;
        if (days > MaxDays) return null;
        return Enumerable.Range(1, Math.Max(0, days)).Count(i => IsWork(from.AddDays(i)));
    }

    /// <summary>その年の日本の祝日（2022年以降の祝日法による）</summary>
    public static Dictionary<DateOnly, string> HolidaysOf(int year)
    {
        if (Cache.TryGetValue(year, out var map)) return map;
        map = [];
        void Add(int m, int d, string name) => map[new(year, m, d)] = name;
        void Monday(int m, int nth, string name) =>
            Add(m, 1 + (8 - (int)new DateOnly(year, m, 1).DayOfWeek) % 7 + (nth - 1) * 7, name);
        int Equinox(double b) => (int)Math.Floor(b + 0.242194 * (year - 1980)) - (int)Math.Floor((year - 1980) / 4.0);
        Add(1, 1, "元日");
        Monday(1, 2, "成人の日");
        Add(2, 11, "建国記念の日");
        Add(2, 23, "天皇誕生日");
        Add(3, Equinox(20.8431), "春分の日");
        Add(4, 29, "昭和の日");
        Add(5, 3, "憲法記念日");
        Add(5, 4, "みどりの日");
        Add(5, 5, "こどもの日");
        Monday(7, 3, "海の日");
        Add(8, 11, "山の日");
        Monday(9, 3, "敬老の日");
        Add(9, Equinox(23.2488), "秋分の日");
        Monday(10, 2, "スポーツの日");
        Add(11, 3, "文化の日");
        Add(11, 23, "勤労感謝の日");
        var basis = map.Keys.Order().ToList();
        // 祝日に挟まれた日
        foreach (var d in basis)
            if (map.ContainsKey(d.AddDays(2)) && !map.ContainsKey(d.AddDays(1)) && d.AddDays(1).DayOfWeek != DayOfWeek.Sunday)
                map[d.AddDays(1)] = "国民の休日";
        // 日曜と重なった祝日の振替
        foreach (var d in basis.Where(d => d.DayOfWeek == DayOfWeek.Sunday))
        {
            var next = d.AddDays(1);
            while (map.ContainsKey(next)) next = next.AddDays(1);
            map[next] = "振替休日";
        }
        return Cache[year] = map;
    }
}
