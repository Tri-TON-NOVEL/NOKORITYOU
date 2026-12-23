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

const TYPES = ['schedule', 'memo', 'work', 'dayoff'];
export const isValidTime = (s) => typeof s === 'string' && /^([01]\d|2[0-3]):[0-5]\d$/.test(s);

function cleanItem(x) {
  if (!x || typeof x.id !== 'string' || !Number.isFinite(x.updatedAt)) return null;
  const base = { id: x.id, type: TYPES.includes(x.type) ? x.type : 'schedule', updatedAt: x.updatedAt };
  if (x.deleted) return { ...base, deleted: true };
  // 出社する曜日の設定
  if (base.type === 'work') {
    const days = Array.isArray(x.weekdays) ? x.weekdays : [];
    return { ...base, weekdays: [0, 1, 2, 3, 4, 5, 6].filter((d) => days.includes(d)), holidays: Boolean(x.holidays) };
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
  item.done = Boolean(x.done);
  if (item.type === 'schedule') {
    if (!isValidDate(x.date)) return null;
    // 終日なら time と endTime はない。1日だけなら endDate はない。
    // 並び順は変えない（以前の版が時刻を落として書き戻しても、merge で時刻のある方が残る）
    const timed = isValidTime(x.time);
    if (isValidDate(x.endDate) && x.endDate > x.date) item.endDate = x.endDate;
    if (timed) {
      item.endTime = isValidTime(x.endTime) && (item.endDate || x.endTime > x.time) ? x.endTime : x.time;
      item.time = x.time;
    }
    item.date = x.date;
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

/** base: 残りを数える基準日 "YYYY-MM-DD" */
export function view(data, base) {
  const live = data.items.filter((x) => !x.deleted);
  const cal = calendar(live);
  const from = toNum(base);
  const schedules = live
    .filter((x) => x.type === 'schedule')
    .map((x) => {
      const to = toNum(x.date);
      const days = to - from;
      return { ...x, days, endDays: toNum(x.endDate ?? x.date) - from, workDays: days > 0 ? cal.count(from, to) : null };
    })
    .sort((a, b) => a.days - b.days || (a.time ?? '').localeCompare(b.time ?? '') || a.createdAt - b.createdAt);
  const memos = live.filter((x) => x.type === 'memo').sort((a, b) => b.createdAt - a.createdAt);
  return {
    upcoming: schedules.filter((x) => !x.done && x.endDays >= 0),
    past: schedules.filter((x) => !x.done && x.endDays < 0).reverse(),
    scheduleDone: schedules.filter((x) => x.done).reverse(),
    open: memos.filter((x) => !x.done),
    done: memos.filter((x) => x.done),
  };
}

/** 今日の時刻つき予定の、残り時間か状態。now は "YYYY-MM-DDTHH:MM" の現地時刻 */
export function timeLeft(item, now) {
  if (!item.time) return '';
  const start = `${item.date}T${item.time}`;
  const end = `${item.endDate ?? item.date}T${item.endTime}`;
  if (now >= start) return now < end ? '進行中' : '終了';
  const min = (Date.parse(`${start}Z`) - Date.parse(`${now}Z`)) / 60000;
  const [h, m] = [Math.floor(min / 60), min % 60];
  return `あと${h ? `${h}時間` : ''}${m || !h ? `${m}分` : ''}`;
}
