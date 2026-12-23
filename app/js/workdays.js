// 出社日の計算。画面にも通信にも依存しない（windows/Nokori/Core/WorkDays.cs と同じ規則にする）
const DAY = 86400000;
const MAX_DAYS = 7320; // 約20年より先は数えない

export const toNum = (s) => Date.parse(`${s}T00:00:00Z`) / DAY;
export const toStr = (n) => new Date(n * DAY).toISOString().slice(0, 10);
/** 0=日曜 … 6=土曜 */
export const weekdayOf = (n) => (n + 4) % 7;

const cache = new Map();
/** その年の日本の祝日。日番号 → 名前（2022年以降の祝日法による） */
export function holidaysOf(year) {
  if (cache.has(year)) return cache.get(year);
  const map = new Map();
  const num = (m, d) => Date.UTC(year, m - 1, d) / DAY;
  const add = (m, d, name) => map.set(num(m, d), name);
  const monday = (m, nth, name) => {
    const first = num(m, 1);
    map.set(first + ((8 - weekdayOf(first)) % 7) + (nth - 1) * 7, name);
  };
  const equinox = (base) => Math.floor(base + 0.242194 * (year - 1980)) - Math.floor((year - 1980) / 4);
  add(1, 1, '元日');
  monday(1, 2, '成人の日');
  add(2, 11, '建国記念の日');
  add(2, 23, '天皇誕生日');
  add(3, equinox(20.8431), '春分の日');
  add(4, 29, '昭和の日');
  add(5, 3, '憲法記念日');
  add(5, 4, 'みどりの日');
  add(5, 5, 'こどもの日');
  monday(7, 3, '海の日');
  add(8, 11, '山の日');
  monday(9, 3, '敬老の日');
  add(9, equinox(23.2488), '秋分の日');
  monday(10, 2, 'スポーツの日');
  add(11, 3, '文化の日');
  add(11, 23, '勤労感謝の日');
  const base = [...map.keys()].sort((a, b) => a - b);
  // 祝日に挟まれた日
  for (const n of base) if (map.has(n + 2) && !map.has(n + 1) && weekdayOf(n + 1) !== 0) map.set(n + 1, '国民の休日');
  // 日曜と重なった祝日の振替
  for (const n of base) {
    if (weekdayOf(n) !== 0) continue;
    let d = n + 1;
    while (map.has(d)) d += 1;
    map.set(d, '振替休日');
  }
  cache.set(year, map);
  return map;
}

export const DEFAULT_WORK = { id: 'work', type: 'work', weekdays: [1, 2, 3, 4, 5], holidays: true };
export const dayoffId = (day) => `dayoff:${day}`;

/** 保存データから、出社日を判定するものを作る */
export function calendar(items) {
  const work = items.find((x) => x.type === 'work' && !x.deleted) ?? DEFAULT_WORK;
  const marks = new Map(items.filter((x) => x.type === 'dayoff' && !x.deleted).map((x) => [toNum(x.day), x.kind]));
  const holiday = (n) => (work.holidays ? holidaysOf(new Date(n * DAY).getUTCFullYear()).get(n) : undefined);
  const isWork = (n) => {
    const mark = marks.get(n);
    if (mark) return mark === 'work'; // 個別の指定が、祝日や曜日より優先
    return work.weekdays.includes(weekdayOf(n)) && !holiday(n);
  };
  /** 基準日の翌日から当日までの出社日数。遠すぎる日は null */
  const count = (from, to) => {
    if (to - from > MAX_DAYS) return null;
    let c = 0;
    for (let n = from + 1; n <= to; n += 1) if (isWork(n)) c += 1;
    return c;
  };
  return { work, mark: (n) => marks.get(n), holiday, isWork, count };
}
