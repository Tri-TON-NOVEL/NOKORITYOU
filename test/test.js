// serve.ps1 を起動して http://localhost:5178/__test/ を開くと実行される
import { parseClientId } from '/js/clientid.js';
import { activeStage, dueMemos, goalLines, isValidDate, linkParts, merge, movePin, parseData, parseUser, put, restoreChanges, timeLeft, togglePin, view, emptyData } from '/js/model.js';
import { calendar, holidaysOf, parseHolidayCsv, toNum, toStr } from '/js/workdays.js';
const out = [];
const eq = (name, a, b) => out.push(`${JSON.stringify(a) === JSON.stringify(b) ? 'OK' : `NG 実際:${JSON.stringify(a)} 期待:${JSON.stringify(b)}`} ${name}`);
const now = '2026-12-23';
const daysUntil = (d, b) => toNum(d) - toNum(b);
eq('今日は0日', daysUntil('2026-12-23', now), 0);
eq('年をまたぐ', daysUntil('2027-01-01', now), 9);
eq('うるう年', daysUntil('2028-03-01', '2028-02-28'), 2);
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
const at = `${now}T12:00`;
const v = view({ version: 1, items: [{ ...s, id: '1', date: '2027-01-01' }, { ...s, id: '2' }, { ...s, id: '3', date: '2026-12-01' }] }, now, at);
eq('締め切りの近い順。過ぎたら0日で期限経過', v.schedules.map((i) => [i.id, i.total, i.expired]), [['3', 0, true], ['2', 2, false], ['1', 9, false]]);
const ID = '123-abc.apps.googleusercontent.com';
eq('IDの空白と引用符を除く', parseClientId(` '${ID}' `), { id: ID });
eq('リンクの貼り付け', parseClientId(`https://x.test/a/#client=${ID}`), { id: ID });
eq('シークレットを拒否', parseClientId('GOCSPX-abc').id, undefined);
eq('別の文字列を拒否', [parseClientId('abc').id, parseClientId('').id].filter(Boolean), []);
const mix = { version: 1, items: [{ ...s, id: '1', done: true }, { ...s, id: '2' }] };
eq('完了した予定は別枠', [view(mix, now, at).schedules.map((i) => i.id), view(mix, now, at).scheduleDone.map((i) => i.id)], [['2'], ['1']]);
eq('予定の完了を保存する', parseData(put(emptyData(), { ...s, done: true }, 1)).items[0].done, true);
eq('以前の予定は未完了として読む', parseData({ version: 1, items: [{ ...s, updatedAt: 1 }] }).items[0].done, false);
// 時刻
const one = (x) => parseData({ version: 1, items: [{ ...s, updatedAt: 1, ...x }] }).items[0];
eq('終日は時刻を持たない', JSON.stringify(one({})), '{"id":"a","type":"schedule","updatedAt":1,"title":"x","note":"","createdAt":1,"done":false,"date":"2026-12-25"}');
const stage = (amount, hours, more) => ({ on: true, amount, hours, bg: true, color: '#ffe0b2', ...more });
eq('時刻・段階・固定の保存形式', JSON.stringify(one({ pin: 2, time: '09:00', stages: [stage(7.5, false, { color: '#FFE0B2' }), stage(3, true, { bg: false })] })), '{"id":"a","type":"schedule","updatedAt":1,"title":"x","note":"","createdAt":1,"done":false,"time":"09:00","stages":[{"on":true,"amount":7.5,"hours":false,"bg":true,"color":"#ffe0b2"},{"on":true,"amount":3,"hours":true,"bg":false,"color":"#ffe0b2"}],"pin":2,"date":"2026-12-25"}');
eq('以前の期間つき予定は、終わりが締め切り', ((x) => [x.date, x.time, x.endDate])(one({ time: '09:00', endTime: '10:30', endDate: '2026-12-26' })), ['2026-12-26', '10:30', undefined]);
eq('以前の1日の予定は、開始時刻のまま', ((x) => [x.date, x.time])(one({ time: '09:00', endTime: '10:30' })), ['2026-12-25', '09:00']);
eq('おかしな値を除く', [one({ time: '25:00' }).time, one({ stages: [stage(1, false, { on: false })] }).stages, one({ pin: 'x' }).pin].filter((x) => x !== undefined), []);
const stripped = { version: 1, items: [one({})] };
for (const [name, x] of [['時刻', { time: '09:00' }], ['段階', { stages: [stage(1, false)] }], ['固定', { pin: 1 }]]) {
  eq(`以前の版が${name}を落としても残る`, merge([stripped, { version: 1, items: [one(x)] }], 2).items[0], one(x));
}
eq('同じ日は時刻の順。終日は最後', view({ version: 1, items: [{ ...one({ time: '15:00' }), id: '3' }, { ...one({ time: '09:00' }), id: '2' }, { ...one({}), id: '1' }] }, now, at).schedules.map((i) => i.id), ['2', '3', '1']);
const ev = one({ time: '14:00' });
eq('残り時間', ['2026-12-24T14:00', '2026-12-25T10:40', '2026-12-25T12:00', '2026-12-25T13:59', '2026-12-25T14:00', '2026-12-25T14:01'].map((n) => timeLeft(ev, n)), ['', 'あと3時間20分', 'あと2時間', 'あと1分', 'あと0分', '']);
const expired = (x, n) => view({ version: 1, items: [x] }, now, n).schedules[0].expired;
eq('期限経過は時刻で決まる', [expired(ev, '2026-12-25T14:00'), expired(ev, '2026-12-25T14:01'), expired(one({}), '2026-12-25T23:59'), expired(one({}), '2026-12-26T00:00')], [false, true, false, true]);
// 期日前の表示（元のアプリの検査と同じ場面）
const al = one({ time: '12:00', stages: [stage(7, false), stage(3, true)] });
eq('期日前の表示', ['2026-12-17T12:00', '2026-12-18T12:00', '2026-12-23T12:00', '2026-12-25T09:00', '2026-12-25T13:00'].map((n) => activeStage(al, n)?.amount ?? null), [null, 7, 7, 3, 3]);
// 固定と並べ替え
const p = (id, date, more) => ({ ...one({ date, ...more }), id });
const pins = [p('A', '2029-01-01', { pin: 1 }), p('B', '2028-01-01', { pin: 2 }), p('C', '2027-01-01'), p('D', '2027-02-01')];
const prefs = (more) => ({ id: 'prefs', type: 'prefs', updatedAt: 1, pace: 2, include: false, sort: 'date', desc: false, ...more });
const ids = (items, more) => view({ version: 1, items: [...items, prefs(more)] }, now, at).schedules.map((i) => i.id).join('');
eq('固定が先。残りを並べ替え', [ids(pins), ids(pins, { desc: true }), ids(pins, { sort: 'total', desc: true })], ['ABCD', 'ABDC', 'ABDC']);
eq('固定の並べ替え', movePin(pins, 'B', 'A', false).map((x) => [x.id, x.pin]), [['B', 1], ['A', 2]]);
eq('固定していないものへは動かない', [movePin(pins, 'A', 'C', true), movePin(pins, 'C', 'A', true), movePin(pins, 'A', 'A', true)], [[], [], []]);
eq('固定の付け外し', [togglePin(pins, pins[2]).pin, 'pin' in togglePin(pins, pins[0])], [3, false]);
// 祝日（内閣府の一覧と同じ日）
const hol = (y) => [...holidaysOf(y).keys()].sort((a, b) => a - b).map((n) => toStr(n).slice(5)).join(' ');
eq('2026年の祝日', hol(2026), '01-01 01-12 02-11 02-23 03-20 04-29 05-03 05-04 05-05 05-06 07-20 08-11 09-21 09-22 09-23 10-12 11-03 11-23');
eq('2027年の祝日', hol(2027), '01-01 01-11 02-11 02-23 03-21 03-22 04-29 05-03 05-04 05-05 07-19 08-11 09-20 09-23 10-11 11-03 11-23');
// 日数（元のアプリの検査と同じ値）
const cnt = (items, a, b) => { const c = calendar(items).count(toNum(a), toNum(b)); return [c.total, c.business, c.office]; };
const off = (day, kind) => ({ id: `dayoff:${day}`, type: 'dayoff', updatedAt: 1, day, kind });
eq('全日数と土日祝を除く日数', [cnt([], '2026-11-26', '2029-03-31'), cnt([], '2027-03-19', '2027-03-22')], [[856, 576, 230], [3, 0, 0]]);
eq('基準日も含める', cnt([prefs({ include: true })], '2026-11-26', '2029-03-31'), [857, 577, 231]);
eq('過去と当日は0日', [cnt([], '2026-11-26', '2026-11-25'), cnt([], '2026-11-26', '2026-11-26'), cnt([prefs({ include: true })], '2026-11-26', '2026-11-26')], [[0, 0, 0], [0, 0, 0], [1, 1, 0]]);
eq('会社休日・有休を除く。土日と重なっても二重に引かない', cnt([off('2026-11-28', 'company'), off('2026-11-30', 'paid')], '2026-11-26', '2026-11-30'), [4, 1, 0]);
eq('以前の「出社する日」は数え方に使わない', cnt([off('2026-11-28', 'work')], '2026-11-26', '2026-11-30')[1], 2);
eq('週の出社日数', [0, 0.5, 3, 5].map((pace) => cnt([prefs({ pace })], '2026-12-23', '2026-12-30')[2]), [0, 1, 3, 5]);
eq('以前の曜日の設定を引き継ぐ', calendar([{ id: 'work', type: 'work', updatedAt: 1, weekdays: [1, 3, 5], holidays: true }]).prefs.pace, 3);
eq('遠すぎる日', cnt([], '2026-01-01', '2099-01-01').slice(1), [null, null]);
// 祝日CSV
const csv = (days) => ['国民の祝日・休日月日,名称', '2025/1/1,元日', ...days.map((d) => `2027/${d},x`)].join('\r\n');
const sixteen = ['1/4', ...Array.from({ length: 15 }, (_, i) => `8/${i + 1}`)];
const got = parseHolidayCsv(csv(sixteen));
eq('祝日CSVを読む', [got.length, got[0].id, got[0].days.length, got[0].days[0]], [1, 'holidays:2027', 16, '2027-01-04']);
eq('CSVの年は公式の祝日に置き換える', [cnt(got, '2027-01-03', '2027-01-04')[1], cnt(got, '2027-01-10', '2027-01-11')[1], cnt([], '2027-01-10', '2027-01-11')[1]], [0, 1, 0]);
threw = false;
try { parseHolidayCsv(csv(['1/1'])); } catch { threw = true; }
eq('1年分そろわないCSVを断る', threw, true);
eq('暫定の年', [[], [{ ...got[0], id: 'holidays:2028', days: ['2028-01-01'] }]].map((x) => calendar(x).official), [2027, 2028]);
const settings = [prefs({ pace: 2.5, include: true, sort: 'office', desc: true }), off('2026-12-29', 'paid'), { id: 'holidays:2027', type: 'holidays', updatedAt: 1, days: ['2027-01-01'] }];
eq('設定は一覧に出ない', view({ version: 1, items: settings }, now, at).schedules.length, 0);
eq('設定の保存形式', JSON.stringify(parseData({ version: 1, items: settings }).items), '[{"id":"prefs","type":"prefs","updatedAt":1,"pace":2.5,"include":true,"sort":"office","desc":true},{"id":"dayoff:2026-12-29","type":"dayoff","updatedAt":1,"day":"2026-12-29","kind":"paid"},{"id":"holidays:2027","type":"holidays","updatedAt":1,"days":["2027-01-01"]}]');
// 備忘録の日にち
const memo = (more) => parseData({ version: 1, items: [{ id: 'm', type: 'memo', updatedAt: 1, title: 'x', createdAt: 1, ...more }] }).items[0];
eq('備忘録の日にちの保存形式', JSON.stringify(memo({ due: '2026-12-25' })), '{"id":"m","type":"memo","updatedAt":1,"title":"x","note":"","createdAt":1,"due":"2026-12-25","done":false}');
eq('日にちはなくてもよい', ['due' in memo({}), 'due' in memo({ due: '2026-02-30' })], [false, false]);
eq('以前の版が日にちを落としても残る', [[memo({}), memo({ due: '2026-12-25' })], [memo({ due: '2026-12-25' }), memo({})]].map((l) => merge(l.map((x) => ({ version: 1, items: [x] })), 2).items[0].due), ['2026-12-25', '2026-12-25']);
const dues = [['a', '2026-12-25'], ['b', '2026-12-24'], ['c', '2026-12-26'], ['d'], ['e', '2026-12-25', { done: true }]].map(([id, due, more]) => ({ ...memo({ due, ...more }), id }));
eq('日にちになった未完了の備忘録', [dueMemos([...dues, { ...s, due: '2026-12-01' }], '2026-12-25').map((x) => x.id), dueMemos(dues, '2026-12-23').length], [['b', 'a'], 0]);
// 目標
const goals = (text, more) => parseData({ version: 1, items: [{ id: 'goals', type: 'goals', updatedAt: 1, text, ...more }] }).items;
eq('目標の保存形式', JSON.stringify(goals('早起き\n歩く')), '[{"id":"goals","type":"goals","updatedAt":1,"text":"早起き\\n歩く"}]');
const three = goalLines(goals(' 早起き \n\n歩く\r\n　\n読書'));
eq('目標を1行ずつに分け、空の行を除く', [three, goalLines([]), goalLines(goals('x', { deleted: true }))], [['早起き', '歩く', '読書'], [], []]);
eq('目標は予定や備忘録の一覧に出ない', ((x) => [x.schedules.length, x.open.length])(view({ version: 1, items: goals('x') }, now, at)), [0, 0]);
// 文章の中のリンク。[ ] の中がリンク
const links = (s) => linkParts(s).map((p) => (p.url ? `[${p.text}${p.url === p.text ? '' : `→${p.url}`}]` : p.text)).join('');
eq('リンク：日本語の間のURL', links('資料はhttps://example.com/a?b=1&c=%E3%81%82#dを見る'), '資料は[https://example.com/a?b=1&c=%E3%81%82#d]を見る');
eq('リンク：複数と改行', links('http://a.jp/\nHTTPS://B.jp 終わり'), '[http://a.jp/]\n[HTTPS://B.jp] 終わり');
eq('リンク：wwwから始まる', links('www.example.com。'), '[www.example.com→https://www.example.com]。');
eq('リンク：文の記号とかっこは除く', links('(https://a.jp/x). https://a.jp/w_(y), 「https://a.jp」'), '([https://a.jp/x]). [https://a.jp/w_(y)], 「[https://a.jp]」');
eq('リンク：URLでないもの', links('javascript:alert(1) file:///c:/a https:// <b>x</b>'), 'javascript:alert(1) file:///c:/a https:// <b>x</b>');
eq('リンク：空と、リンクなし', [linkParts(''), linkParts('歩く')], [[], [{ text: '歩く' }]]);
// バックアップからの復旧
const m2 = (id, title, updatedAt, more) => ({ ...memo({ title, updatedAt, ...more }), id });
const old = [m2('a', '前', 1), m2('b', '同じ', 1), m2('c', '消した', 1), { id: 'd', type: 'memo', updatedAt: 1, deleted: true }];
const cur = { version: 1, items: [m2('a', '後', 5), m2('b', '同じ', 9), { id: 'c', type: 'memo', updatedAt: 5, deleted: true }, m2('d', '戻した', 5), m2('e', '増えた', 5)] };
const back = restoreChanges(cur.items, old).reduce((d, x) => put(d, x, 3), cur);
eq('復旧で変わる項目', restoreChanges(cur.items, old).map((x) => [x.id, Boolean(x.deleted)]), [['a', false], ['c', false], ['d', true], ['e', true]]);
eq('復旧するとバックアップの内容になる', [back.items.filter((x) => !x.deleted).map((x) => x.title).sort(), restoreChanges(back.items, old).length], [['消した', '前', '同じ'].sort(), 0]);
eq('復旧した内容は、他の端末の前の内容に勝つ', merge([cur, back], 10).items.filter((x) => !x.deleted).length, 3);
eq('ユーザー名', [parseUser(' 太郎 ').user, parseUser('').user, parseUser('a/b').user, parseUser('あ'.repeat(31)).user], ['太郎', undefined, undefined, undefined]);
document.getElementById('out').textContent = out.join('\n');
