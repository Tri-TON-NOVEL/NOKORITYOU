namespace Nokori.Core;

/// <summary>土日祝などを除いた日数と、出社日数の概算。数えられないほど遠ければ null</summary>
public readonly record struct DayCount(int Total, int? Business, int? Office);

/// <summary>日数の計算。規則は Web 版（app/js/workdays.js）と同じにする</summary>
public sealed class WorkDays
{
    const int MaxDays = 10000; // 約27年より先は、土日祝を除く日数を数えない
    static readonly Dictionary<int, Dictionary<DateOnly, string>> Cache = [];
    readonly Dictionary<DateOnly, string> marks;
    readonly Dictionary<int, HashSet<DateOnly>> imported;

    public Item Prefs { get; }
    /// <summary>祝日が公表済みの最後の年。これより先は暫定</summary>
    public int Official { get; }

    public WorkDays(IEnumerable<Item> items)
    {
        var live = items.Where(i => !i.Deleted).ToList();
        var old = live.Find(i => i.Type == "work");
        Prefs = live.Find(i => i.Type == "prefs") ?? new Item
            { Id = "prefs", Type = "prefs", Pace = old is null ? 2 : Math.Min(5, int.PopCount(old.Weekdays)) };
        // work は以前の版の「出社する日」。今は数え方に使わない
        marks = live.Where(i => i.Type == "dayoff" && i.Kind != "work").ToDictionary(i => i.Date, i => i.Kind);
        imported = live.Where(i => i.Type == "holidays").ToDictionary(i => i.Days[0].Year, i => i.Days.ToHashSet());
        Official = imported.Keys.Append(2027).Max();
    }

    public static string DayoffId(DateOnly d) => $"dayoff:{d:yyyy-MM-dd}";

    public string? Mark(DateOnly d) => marks.GetValueOrDefault(d);

    public string? Holiday(DateOnly d)
    {
        var name = HolidaysOf(d.Year).GetValueOrDefault(d);
        return imported.TryGetValue(d.Year, out var days) ? days.Contains(d) ? name ?? "祝日" : null : name;
    }

    /// <summary>土日祝・会社休日・有休ではない日か</summary>
    public bool IsBusiness(DateOnly d) =>
        d.DayOfWeek is not (DayOfWeek.Sunday or DayOfWeek.Saturday) && Mark(d) is null && Holiday(d) is null;

    /// <summary>基準日の翌日（設定により基準日）から締め切り日までの日数。過ぎていれば0日</summary>
    public DayCount Count(DateOnly from, DateOnly to)
    {
        var first = Prefs.Include ? 0 : 1;
        var total = Math.Max(0, to.DayNumber - from.DayNumber - first + 1);
        if (total > MaxDays) return new(total, null, null);
        var business = Enumerable.Range(first, total).Count(i => IsBusiness(from.AddDays(i)));
        return new(total, business, (int)Math.Floor(business * Prefs.Pace / 5 + 0.5));
    }

    /// <summary>内閣府の祝日CSVから、年ごとの保存項目を作る。日付だけ使うので文字コードは問わない</summary>
    public static Item[] ParseHolidayCsv(string text)
    {
        var days = new List<DateOnly>();
        foreach (var line in text.Split('\n'))
            if (line.IndexOf(',') is > 0 and var comma
                && DateOnly.TryParseExact(line[..comma].Trim('"'), ["yyyy/M/d", "yyyy/MM/dd"], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var d) && d.Year >= 2026) days.Add(d);
        var years = days.Distinct().GroupBy(d => d.Year).ToList();
        if (years.Count == 0 || years.Any(y => y.Count() < 16))
            throw new System.IO.InvalidDataException("2026年以降の祝日が1年分そろった、内閣府の公式CSVを選んでください。");
        return [.. years.Select(y => new Item { Id = $"holidays:{y.Key}", Type = "holidays", Days = [.. y.Order()] })];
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
