// 日数の計算。画面にも通信にも依存しない（windows/Nokori/Core/WorkDays.cs と同じ規則にする）
const DAY = 86400000;
const MAX_DAYS = 10000; // 約27年より先は、土日祝を除く日数を数えない
const OFFICIAL = 2027; // 公表済みの祝日と照合した年。これより先は暫定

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

export const PREFS = { id: 'prefs', type: 'prefs', pace: 2, include: false, sort: 'date', desc: false };
export const dayoffId = (day) => `dayoff:${day}`;

/** 内閣府の祝日CSVから、年ごとの保存項目を作る。日付だけ使うので文字コードは問わない */
export function parseHolidayCsv(text) {
  const years = new Map();
  for (const line of text.split(/\r?\n/)) {
    const m = /^"?(\d{4})\/(\d{1,2})\/(\d{1,2})"?,/.exec(line);
    if (!m || Number(m[1]) < 2026) continue;
    if (!years.has(m[1])) years.set(m[1], new Set());
    years.get(m[1]).add(`${m[1]}-${m[2].padStart(2, '0')}-${m[3].padStart(2, '0')}`);
  }
  if (!years.size || [...years.values()].some((d) => d.size < 16)) {
    throw new Error('2026年以降の祝日が1年分そろった、内閣府の公式CSVを選んでください。');
  }
  return [...years].map(([year, days]) => ({ id: `holidays:${year}`, type: 'holidays', days: [...days].sort() }));
}

/** 保存データから、日数を数えるものを作る */
export function calendar(items) {
  const live = items.filter((x) => !x.deleted);
  const old = live.find((x) => x.type === 'work');
  const prefs = live.find((x) => x.type === 'prefs') ?? { ...PREFS, ...(old && { pace: Math.min(5, old.weekdays.length) }) };
  // work は以前の版の「出社する日」。今は数え方に使わない
  const marks = new Map(live.filter((x) => x.type === 'dayoff' && x.kind !== 'work').map((x) => [toNum(x.day), x.kind]));
  const imported = new Map(live.filter((x) => x.type === 'holidays').map((x) => [Number(x.id.slice(9)), new Set(x.days.map(toNum))]));
  const holiday = (n) => {
    const year = new Date(n * DAY).getUTCFullYear();
    const name = holidaysOf(year).get(n);
    return imported.has(year) ? (imported.get(year).has(n) ? name ?? '祝日' : undefined) : name;
  };
  /** 土日祝・会社休日・有休ではない日か */
  const isBusiness = (n) => weekdayOf(n) !== 0 && weekdayOf(n) !== 6 && !marks.has(n) && !holiday(n);
  /** 全日数、土日祝などを除いた日数、出社日数の概算。過ぎていれば0日 */
  const count = (from, to) => {
    const start = from + (prefs.include ? 0 : 1);
    const total = Math.max(0, to - start + 1);
    if (total > MAX_DAYS) return { total, business: null, office: null };
    let business = 0;
    for (let n = start; n <= to; n += 1) if (isBusiness(n)) business += 1;
    return { total, business, office: Math.round((business * prefs.pace) / 5) };
  };
  return { prefs, mark: (n) => marks.get(n), holiday, isBusiness, count, official: Math.max(OFFICIAL, ...imported.keys()) };
}
