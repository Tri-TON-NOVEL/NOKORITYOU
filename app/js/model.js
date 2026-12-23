// 画面にも通信にも依存しない、データ処理だけのモジュール

const DAY = 86400000;
const TOMBSTONE_TTL = 180 * DAY; // 削除の記録を残す期間（他の端末へ削除を伝えるため）

export const emptyData = () => ({ version: 1, items: [] });

/** "YYYY-MM-DD" が実在する日付か */
export function isValidDate(s) {
  if (typeof s !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(s)) return false;
  const d = new Date(`${s}T00:00:00Z`);
  return !Number.isNaN(d.getTime()) && d.toISOString().slice(0, 10) === s;
}

/** 今日から date までの日数（今日=0、過去は負）。端末のローカル日付で数える */
export function daysUntil(date, now = new Date()) {
  const [y, m, d] = date.split('-').map(Number);
  const today = Date.UTC(now.getFullYear(), now.getMonth(), now.getDate());
  return Math.round((Date.UTC(y, m - 1, d) - today) / DAY);
}

function cleanItem(x) {
  if (!x || typeof x.id !== 'string' || !Number.isFinite(x.updatedAt)) return null;
  const base = { id: x.id, type: x.type === 'memo' ? 'memo' : 'schedule', updatedAt: x.updatedAt };
  if (x.deleted) return { ...base, deleted: true };
  const item = {
    ...base,
    title: String(x.title ?? ''),
    note: String(x.note ?? ''),
    createdAt: Number.isFinite(x.createdAt) ? x.createdAt : x.updatedAt,
  };
  item.done = Boolean(x.done);
  if (item.type === 'schedule') {
    if (!isValidDate(x.date)) return null;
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

export function view(data, now = new Date()) {
  const live = data.items.filter((x) => !x.deleted);
  const schedules = live
    .filter((x) => x.type === 'schedule')
    .map((x) => ({ ...x, days: daysUntil(x.date, now) }))
    .sort((a, b) => a.days - b.days || a.createdAt - b.createdAt);
  const memos = live.filter((x) => x.type === 'memo').sort((a, b) => b.createdAt - a.createdAt);
  return {
    upcoming: schedules.filter((x) => !x.done && x.days >= 0),
    past: schedules.filter((x) => !x.done && x.days < 0).reverse(),
    scheduleDone: schedules.filter((x) => x.done).reverse(),
    open: memos.filter((x) => !x.done),
    done: memos.filter((x) => x.done),
  };
}
