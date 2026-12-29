// 画面にも通信にも依存しない、データ処理だけのモジュール
import { calendar, toNum } from './workdays.js';

const DAY = 86400000;
const TOMBSTONE_TTL = 180 * DAY; // 削除の記録を残す期間（他の端末へ削除を伝えるため）

export const emptyData = () => ({ version: 1, items: [] });

/** "YYYY-MM-DD" が実在する日付か */
export function isValidDate(s) {
  if (typeof s !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(s)) return false;
  const d = new Date(`${s}T00:00:00Z`);
  return !Number.isNaN(d.getTime()) && d.toISOString().slice(0, 10) === s;
}

const TYPES = ['schedule', 'memo', 'work', 'dayoff', 'prefs', 'holidays', 'goals'];
export const SORTS = ['title', 'date', 'total', 'business', 'office'];
export const isValidTime = (s) => typeof s === 'string' && /^([01]\d|2[0-3]):[0-5]\d$/.test(s);

/** 期日前の表示。締め切りまでの残りが amount 日（時間）以下になったら、行の色を変える */
function cleanStages(list) {
  const stages = (Array.isArray(list) ? list : [])
    .filter((s) => s && Number.isFinite(s.amount) && s.amount >= 0 && s.amount <= 100000 && /^#[0-9a-f]{6}$/i.test(s.color))
    .slice(0, 3)
    .map((s) => ({ on: Boolean(s.on), amount: Math.floor(s.amount * 10 + 0.5) / 10, hours: Boolean(s.hours), bg: Boolean(s.bg), color: s.color.toLowerCase() }));
  return stages.some((s) => s.on) ? stages : null;
}

function cleanItem(x) {
  if (!x || typeof x.id !== 'string' || !Number.isFinite(x.updatedAt)) return null;
  const base = { id: x.id, type: TYPES.includes(x.type) ? x.type : 'schedule', updatedAt: x.updatedAt };
  if (x.deleted) return { ...base, deleted: true };
  // 以前の版の、出社する曜日の設定。今は週の日数の初期値にだけ使う
  if (base.type === 'work') {
    const days = Array.isArray(x.weekdays) ? x.weekdays : [];
    return { ...base, weekdays: [0, 1, 2, 3, 4, 5, 6].filter((d) => days.includes(d)), holidays: Boolean(x.holidays) };
  }
  // 数え方と並べ替えの設定
  if (base.type === 'prefs') {
    return {
      ...base,
      pace: Number.isFinite(x.pace) ? Math.min(5, Math.max(0, Math.floor(x.pace * 2 + 0.5) / 2)) : 2,
      include: Boolean(x.include),
      sort: SORTS.includes(x.sort) ? x.sort : 'date',
      desc: Boolean(x.desc),
    };
  }
  // 目標。1行に1つずつ書いた文章
  if (base.type === 'goals') return { ...base, text: String(x.text ?? '') };
  // 公式CSVから取り込んだ、1年分の祝日
  if (base.type === 'holidays') {
    const year = x.id.slice('holidays:'.length);
    const days = (Array.isArray(x.days) ? x.days : []).filter((d) => isValidDate(d) && d.startsWith(`${year}-`));
    return days.length ? { ...base, days: [...new Set(days)].sort() } : null;
  }
  // 日ごとの指定。以前の版が予定と読み違えないよう、date ではなく day に入れる
  if (base.type === 'dayoff') {
    if (!isValidDate(x.day) || !['company', 'paid', 'work'].includes(x.kind)) return null;
    return { ...base, day: x.day, kind: x.kind };
  }
  const item = {
    ...base,
    title: String(x.title ?? ''),
    note: String(x.note ?? ''),
    createdAt: Number.isFinite(x.createdAt) ? x.createdAt : x.updatedAt,
  };
  // 備忘録の日にち（任意）。名前と、done より前に置くことには意味がある。
  // 以前の版が知らずに落として書き戻しても、merge の文字列比較で、落ちていない方が残る
  if (item.type === 'memo' && isValidDate(x.due)) item.due = x.due;
  item.done = Boolean(x.done);
  if (item.type === 'schedule') {
    if (!isValidDate(x.date)) return null;
    // 締め切りは1つ。以前の版で期間のあった予定は、終わりを締め切りにする。終日なら time はない。
    // 並び順は変えない（以前の版が知らない項目を落として書き戻しても、merge で落ちていない方が残る）
    const ends = isValidDate(x.endDate) && x.endDate > x.date;
    if (isValidTime(x.time)) item.time = ends && isValidTime(x.endTime) ? x.endTime : x.time;
    const stages = cleanStages(x.stages);
    if (stages) item.stages = stages;
    if (Number.isInteger(x.pin)) item.pin = x.pin;
    item.date = ends ? x.endDate : x.date;
  }
  return item;
}

export function parseData(raw) {
  if (!raw || raw.version !== 1 || !Array.isArray(raw.items)) {
    throw new Error('保存データの形式を読み取れません');
  }
  return { version: 1, items: raw.items.map(cleanItem).filter(Boolean) };
}

/** 項目ごとに、更新日時が新しい方を採用して統合する。どの順で統合しても同じ結果になる */
export function merge(list, now = Date.now()) {
  const map = new Map();
  for (const data of list) {
    for (const item of data.items) {
      const cur = map.get(item.id);
      if (!cur || item.updatedAt > cur.updatedAt ||
        (item.updatedAt === cur.updatedAt && JSON.stringify(item) > JSON.stringify(cur))) {
        map.set(item.id, item);
      }
    }
  }
  const items = [...map.values()]
    .filter((x) => !x.deleted || now - x.updatedAt < TOMBSTONE_TTL)
    .sort((a, b) => (a.id < b.id ? -1 : 1));
  return { version: 1, items };
}

export const sameData = (a, b) => JSON.stringify(a) === JSON.stringify(b);

/** 追加・変更・削除。端末の時計がずれていても、直前の版より必ず新しい日時にする */
export function put(data, item, now = Date.now()) {
  const prev = data.items.find((x) => x.id === item.id);
  const next = cleanItem({ ...item, updatedAt: Math.max(now, prev ? prev.updatedAt + 1 : 0) });
  if (!next) throw new Error('入力内容が正しくありません');
  return { version: 1, items: [...data.items.filter((x) => x.id !== item.id), next] };
}

/** items をバックアップの内容に戻すために、保存し直す項目。バックアップの後に増えた項目は削除にする。
 *  更新日時は put で新しくなるので、他の端末にも戻した内容が伝わる */
export function restoreChanges(items, backup) {
  const text = (x) => JSON.stringify({ ...x, updatedAt: 0 });
  const now = new Map(items.map((x) => [x.id, x]));
  const kept = new Set(backup.filter((x) => !x.deleted).map((x) => x.id));
  return [
    ...backup.filter((x) => !x.deleted && !(now.has(x.id) && text(now.get(x.id)) === text(x))),
    ...items.filter((x) => !x.deleted && !kept.has(x.id)).map((x) => ({ ...x, deleted: true })),
  ];
}

/** 締め切りの日時。終日はその日の終わりまで */
const deadline = (item) => `${item.date}T${item.time ?? '23:59'}`;
const minutesTo = (item, now) => (Date.parse(`${deadline(item)}Z`) - Date.parse(`${now}Z`)) / 60000;

/** 今の時点で当てはまる、締め切りに一番近い段階 */
export function activeStage(item, now) {
  const limit = (s) => s.amount * (s.hours ? 60 : 1440);
  const left = minutesTo(item, now);
  return (item.stages ?? []).filter((s) => s.on && left <= limit(s)).sort((a, b) => limit(a) - limit(b))[0] ?? null;
}

const pinned = (items) => items
  .filter((x) => x.type === 'schedule' && !x.deleted && !x.done && x.pin !== undefined)
  .sort((a, b) => a.pin - b.pin || a.createdAt - b.createdAt);

/** ★の付け外し。付けた時は★の最後に入る */
export function togglePin(items, item) {
  const { pin, ...rest } = item;
  return pin === undefined ? { ...rest, pin: Math.max(0, ...pinned(items).map((x) => x.pin)) + 1 } : rest;
}

/** ★どうしの並べ替え。順番の変わった項目だけを返す */
export function movePin(items, id, targetId, after) {
  const list = pinned(items);
  const source = list.find((x) => x.id === id);
  if (!source || id === targetId || !list.some((x) => x.id === targetId)) return [];
  const rest = list.filter((x) => x !== source);
  rest.splice(rest.findIndex((x) => x.id === targetId) + (after ? 1 : 0), 0, source);
  return rest.map((x, i) => ({ ...x, pin: i + 1 })).filter((x) => x.pin !== list.find((y) => y.id === x.id).pin);
}

/** base: 残りを数える基準日 "YYYY-MM-DD"、now: 現地時刻 "YYYY-MM-DDTHH:MM"（期限経過と色の判定用） */
export function view(data, base, now) {
  const live = data.items.filter((x) => !x.deleted);
  const cal = calendar(live);
  const { prefs } = cal;
  const from = toNum(base);
  const byDate = (a, b) => deadline(a).localeCompare(deadline(b)) || a.createdAt - b.createdAt;
  const schedules = live
    .filter((x) => x.type === 'schedule')
    .map((x) => ({
      ...x, ...cal.count(from, toNum(x.date)),
      expired: minutesTo(x, now) < 0, stage: activeStage(x, now), tentative: Number(x.date.slice(0, 4)) > cal.official,
    }));
  const value = { title: (a, b) => a.title.localeCompare(b.title, 'ja'), date: byDate }[prefs.sort]
    ?? ((a, b) => (a[prefs.sort] ?? Infinity) - (b[prefs.sort] ?? Infinity) || 0);
  const open = schedules.filter((x) => !x.done);
  const rest = open.filter((x) => x.pin === undefined).sort((a, b) => (prefs.desc ? -1 : 1) * value(a, b) || byDate(a, b));
  const memos = live.filter((x) => x.type === 'memo').sort((a, b) => b.createdAt - a.createdAt);
  return {
    prefs,
    schedules: [...pinned(open), ...rest],
    scheduleDone: schedules.filter((x) => x.done).sort((a, b) => byDate(b, a)),
    open: memos.filter((x) => !x.done),
    done: memos.filter((x) => x.done),
  };
}

/** 日にちになった（過ぎたものも含む）、未完了の備忘録。日にちの順 */
export const dueMemos = (items, today) => items
  .filter((x) => x.type === 'memo' && !x.deleted && !x.done && x.due && x.due <= today)
  .sort((a, b) => a.due.localeCompare(b.due) || a.createdAt - b.createdAt);

export const GOALS = { id: 'goals', type: 'goals', text: '' };
export const goalsOf = (items) => items.find((x) => x.type === 'goals' && !x.deleted) ?? GOALS;
/** 目標を1行ずつに分ける。空の行は除く */
export const goalLines = (items) => goalsOf(items).text.split('\n').map((s) => s.trim()).filter(Boolean);

const URL_TEXT = /(?:\bhttps?:\/\/|\bwww\.)[a-z0-9][!#-;=?-_a-~]*/gi;

/** 文章を、URLのところとそれ以外に分ける。URLのところだけ url が付く */
export function linkParts(text) {
  const parts = [];
  let end = 0;
  for (const m of text.matchAll(URL_TEXT)) {
    let s = m[0];
    // 文の終わりの記号や、文のほうのかっこは、URLに含めない
    while (/[.,;:!?']$/.test(s) || (s.endsWith(')') && s.split(')').length > s.split('(').length)) s = s.slice(0, -1);
    const url = /^www/i.test(s) ? `https://${s}` : s;
    try { new URL(url); } catch { continue; }
    if (m.index > end) parts.push({ text: text.slice(end, m.index) });
    parts.push({ text: s, url });
    end = m.index + s.length;
  }
  if (end < text.length) parts.push({ text: text.slice(end) });
  return parts;
}

/** 今日が締め切りの、時刻つきの予定の残り時間 */
export function timeLeft(item, now) {
  const min = minutesTo(item, now);
  if (!item.time || item.date !== now.slice(0, 10) || min < 0) return '';
  const [h, m] = [Math.floor(min / 60), min % 60];
  return `あと${h ? `${h}時間` : ''}${m || !h ? `${m}分` : ''}`;
}

/** ユーザー名を整える。クラウドのファイル名に入れるので、使えない文字は断る */
export function parseUser(input) {
  const user = String(input).normalize('NFC').trim();
  if (!user) return { error: 'ユーザー名を入力してください。' };
  if (user.length > 30) return { error: 'ユーザー名は30文字までにしてください。' };
  if (/[\p{Cc}/\\|]/u.test(user)) return { error: 'ユーザー名に「/」「\\」「|」は使えません。' };
  return { user };
}

/** 同じ Google アカウントの人はファイルを手に入れられるので、短いパスワードは断る */
export const passwordError = (s) => (s.normalize('NFC').length < 8 ? 'パスワードは8文字以上にしてください。' : '');
