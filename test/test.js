// serve.ps1 を起動して http://localhost:5178/__test/ を開くと実行される
import { parseClientId } from '/js/clientid.js';
import { daysUntil, isValidDate, merge, parseData, put, view, emptyData } from '/js/model.js';
const out = [];
const eq = (name, a, b) => out.push(`${JSON.stringify(a) === JSON.stringify(b) ? 'OK' : `NG 実際:${JSON.stringify(a)} 期待:${JSON.stringify(b)}`} ${name}`);
const now = new Date(2026, 11, 23, 23, 59);
eq('今日は0日', daysUntil('2026-12-23', now), 0);
eq('深夜でも明日は1日', daysUntil('2026-12-24', now), 1);
eq('年をまたぐ', daysUntil('2027-01-01', now), 9);
eq('うるう年', daysUntil('2028-03-01', new Date(2028, 1, 28)), 2);
eq('過去は負', daysUntil('2026-12-20', now), -3);
eq('実在しない日付', isValidDate('2026-02-30'), false);

const s = { id: 'a', type: 'schedule', title: 'x', note: '', date: '2026-12-25', createdAt: 1 };
const base = put(emptyData(), s, 100);
const pc = put(base, { ...s, title: 'PC' }, 200);
const phone = put(put(base, { ...s, title: 'スマホ' }, 300), { id: 'b', type: 'memo', title: 'm', createdAt: 1 }, 310);
eq('新しい編集を採用', merge([pc, phone], 400).items.map((i) => i.title), ['スマホ', 'm']);
eq('統合の順序に依存しない', merge([pc, phone], 400), merge([phone, pc], 400));
const del = put(pc, { ...s, deleted: true }, 500);
eq('削除が他端末へ伝わる', merge([phone, del], 600).items.find((i) => i.id === 'a').deleted, true);
eq('元に戻せる', put(del, s, 600).items[0].title, 'x');
eq('時計が遅れても更新が勝つ', put(base, { ...s, title: '後' }, 50).items[0].updatedAt, 101);
eq('古い削除記録を掃除', merge([del], 500 + 181 * 86400000).items.length, 0);
let threw = false;
try { parseData({ foo: 1 }); } catch { threw = true; }
eq('壊れた保存データを空扱いしない', threw, true);
const v = view({ version: 1, items: [{ ...s, id: '1', date: '2027-01-01' }, { ...s, id: '2' }, { ...s, id: '3', date: '2026-12-01' }] }, now);
eq('近い順', v.upcoming.map((i) => i.id), ['2', '1']);
eq('過ぎた予定は別枠', v.past.map((i) => i.id), ['3']);
const ID = '123-abc.apps.googleusercontent.com';
eq('IDの空白と引用符を除く', parseClientId(` '${ID}' `), { id: ID });
eq('リンクの貼り付け', parseClientId(`https://x.test/a/#client=${ID}`), { id: ID });
eq('シークレットを拒否', parseClientId('GOCSPX-abc').id, undefined);
eq('別の文字列を拒否', [parseClientId('abc').id, parseClientId('').id].filter(Boolean), []);
document.getElementById('out').textContent = out.join('\n');
