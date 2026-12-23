import { timeLeft, view } from './model.js';
import { DEFAULT_WORK, calendar, dayoffId, toNum, toStr, weekdayOf } from './workdays.js';
import { parseClientId } from './clientid.js';
import * as auth from './auth.js';
import * as store from './store.js';

const $ = (id) => document.getElementById(id);
const editor = $('editor');
const form = $('form');
let editing = null;
let undoItems = [];
let toastTimer;
let selection = null; // 複数選択中だけ { type, ids }

const fmtDate = (s) => {
  const [y, m, d] = s.split('-').map(Number);
  const w = new Date(y, m - 1, d).toLocaleDateString('ja-JP', { weekday: 'short' });
  return `${y}年${m}月${d}日（${w}）`;
};

function el(tag, className, ...children) {
  const e = document.createElement(tag);
  if (className) e.className = className;
  e.append(...children);
  return e;
}

const pad = (n) => String(n).padStart(2, '0');
/** 端末の現地時刻 "YYYY-MM-DDTHH:MM" */
const nowText = () => {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};
const todayText = () => nowText().slice(0, 10);

let fixedBase = null; // 基準日。null なら常に今日（開き直すと今日に戻る）
const baseDate = () => fixedBase ?? todayText();

function fmtWhen(item) {
  const start = fmtDate(item.date) + (item.time ? ` ${item.time}` : '');
  if (!item.endDate) return item.time && item.endTime !== item.time ? `${start}〜${item.endTime}` : start;
  return `${start} 〜 ${fmtDate(item.endDate)}${item.time ? ` ${item.endTime}` : ''}`;
}

function daysLabel(item) {
  const n = item.days;
  const box = el('span', 'days');
  const big = (...parts) => box.append(el('span', 'abs', ...parts));
  if (n < 0 && item.endDays >= 0) {
    big(el('b', 'word', '期間中'));
    box.append(el('span', 'office', item.endDays ? `残り${item.endDays}日` : '最終日'));
  } else if (n === 0) {
    big(el('b', 'word', fixedBase ? '当日' : '今日'));
    const left = fixedBase ? '' : timeLeft(item, nowText());
    if (left && !item.done) box.append(el('span', 'office', left));
  } else if (n > 0) {
    big('あと', el('b', '', String(n)), '日');
    if (item.workDays !== null && !item.done) box.append(el('span', 'office', `出社 ${item.workDays}日`));
  } else {
    big(el('b', '', String(-n)), '日前');
  }
  if (Math.abs(n) >= 1000) box.classList.add('long');
  return box;
}

function rowBody(item) {
  const body = el('span', 'body', el('span', 'title', item.title));
  if (item.date) body.append(el('span', 'date', fmtWhen(item)));
  if (item.note) body.append(el('span', 'note', item.note));
  return body;
}

function row(item) {
  const picking = selection?.type === item.type;
  const btn = el('button', 'row');
  btn.type = 'button';
  btn.dataset.id = item.id;
  const li = el('li');
  const box = el('input');
  box.type = 'checkbox';
  box.dataset.check = item.id;
  if (picking) {
    // 選択中は、行のどこを押しても選択の切り替えになる
    box.checked = selection.ids.has(item.id);
    box.setAttribute('aria-label', `${item.title}を選択`);
    box.addEventListener('change', () => toggleSelected(item.id));
    btn.setAttribute('aria-pressed', String(box.checked));
    btn.addEventListener('click', () => toggleSelected(item.id));
    if (box.checked) li.classList.add('selected');
  } else {
    box.checked = item.done;
    box.setAttribute('aria-label', `${item.title}を完了にする`);
    box.addEventListener('change', () => store.save({ ...item, done: box.checked }));
    btn.title = '編集';
    btn.addEventListener('click', () => openEditor(item.type, item));
  }
  li.append(el('label', 'check', box));
  if (item.done) li.classList.add('finished');
  if (item.type === 'schedule') {
    btn.append(daysLabel(item));
    if (!item.done && item.endDays < 0) li.classList.add('past');
    else if (!item.done && item.days <= 3) li.classList.add('soon');
    if (!item.done && item.days === 0) li.classList.add('is-today');
  }
  btn.append(rowBody(item));
  li.append(btn);
  return li;
}

function toggleSelected(id) {
  if (!selection.ids.delete(id)) selection.ids.add(id);
  render();
}

function select(type) {
  selection = type ? { type, ids: new Set() } : null;
  render();
}

const selectedItems = () => store.getData().items.filter((x) => !x.deleted && selection.ids.has(x.id));

const ACTIONS = {
  // 折りたたんで見えていない項目は、知らずに消さないよう対象にしない
  all() {
    const lists = document.querySelectorAll(`#${selection.type} .list`);
    const shown = [...lists].filter((l) => !l.closest('details:not([open])'));
    const ids = shown.flatMap((l) => [...l.querySelectorAll('[data-id]')].map((b) => b.dataset.id));
    const every = ids.length > 0 && ids.every((id) => selection.ids.has(id));
    selection.ids = new Set(every ? [] : ids);
    render();
  },
  done() {
    const items = selectedItems();
    const done = !items.every((x) => x.done);
    const changed = items.filter((x) => x.done !== done);
    selection = null;
    store.save(...changed.map((x) => ({ ...x, done })));
    showUndo(changed, `${changed.length}件を${done ? '完了にしました' : '未完了に戻しました'}`);
  },
  delete() {
    const items = selectedItems();
    selection = null;
    store.save(...items.map((x) => ({ ...x, deleted: true })));
    showUndo(items, `${items.length}件を削除しました`);
  },
  end: () => select(null),
};

function renderSelection() {
  for (const b of document.querySelectorAll('[data-normal]')) b.hidden = selection?.type === b.dataset.normal;
  for (const bar of document.querySelectorAll('[data-bar]')) {
    bar.hidden = selection?.type !== bar.dataset.bar;
    if (bar.hidden) continue;
    const items = selectedItems();
    bar.querySelector('.selcount').textContent = `${items.length}件を選択中`;
    const done = bar.querySelector('[data-act=done]');
    done.disabled = !items.length;
    done.textContent = items.length && items.every((x) => x.done) ? '未完了に戻す' : '完了にする';
    bar.querySelector('[data-act=delete]').disabled = !items.length;
  }
}

function showUndo(items, text) {
  undoItems = items;
  $('toast').firstElementChild.textContent = text;
  $('toast').hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { $('toast').hidden = true; }, 10000);
}

const STATUS = {
  idle: () => '',
  syncing: () => '同期中…',
  saved: (s) => `クラウドに保存済み ${new Date(s.at).toLocaleTimeString('ja-JP', { hour: '2-digit', minute: '2-digit' })}`,
  offline: () => (store.isDirty() ? 'オフライン。接続できたら保存します' : 'オフライン'),
  error: (s) => `同期できませんでした。${s.detail}`,
  login: () => (auth.getEmail() ? 'Googleへの再接続が必要です' : 'この端末だけに保存しています'),
  unconfigured: () => 'この端末だけに保存しています',
};

function render() {
  const v = view(store.getData(), baseDate());
  // 描き直してもキーボードの位置を保つ
  const { id, check } = document.activeElement?.dataset ?? {};
  $('upcoming').replaceChildren(...v.upcoming.map(row));
  $('past').replaceChildren(...v.past.map(row));
  $('open').replaceChildren(...v.open.map(row));
  $('done').replaceChildren(...v.done.map(row));
  $('scheduleDone').replaceChildren(...v.scheduleDone.map(row));
  $('scheduleDoneBox').hidden = !v.scheduleDone.length;
  $('scheduleDoneCount').textContent = `${v.scheduleDone.length}件`;
  document.querySelector('[data-select=schedule]').hidden = !(v.upcoming.length + v.past.length + v.scheduleDone.length);
  document.querySelector('[data-select=memo]').hidden = !(v.open.length + v.done.length);
  renderSelection();
  if (id) document.querySelector(`[data-id="${CSS.escape(id)}"]`)?.focus();
  if (check) document.querySelector(`[data-check="${CSS.escape(check)}"]`)?.focus();

  $('upcoming').hidden = !v.upcoming.length;
  $('scheduleEmpty').hidden = v.upcoming.length > 0;
  $('open').hidden = !v.open.length;
  $('memoEmpty').hidden = v.open.length > 0;
  $('pastBox').hidden = !v.past.length;
  $('doneBox').hidden = !v.done.length;
  $('pastCount').textContent = `${v.past.length}件`;
  $('doneCount').textContent = `${v.done.length}件`;
  $('today').textContent = new Date().toLocaleDateString('ja-JP', { month: 'long', day: 'numeric', weekday: 'long' });

  $('baseDate').value = baseDate();
  $('baseToday').setAttribute('aria-pressed', String(!fixedBase));
  $('basebar').classList.toggle('moved', Boolean(fixedBase));
  if ($('work').open) renderWork();

  const s = store.getStatus();
  $('status').textContent = STATUS[s.kind](s);
  $('syncBtn').hidden = s.kind === 'unconfigured' || s.kind === 'idle';
  $('syncBtn').disabled = s.kind === 'syncing';
  $('syncBtn').textContent = s.kind === 'login' ? (auth.getEmail() ? '再接続' : 'Googleでログイン') : '今すぐ同期';
  $('logout').hidden = !auth.getEmail();
  $('logout').disabled = s.kind === 'syncing';
  $('logout').title = auth.getEmail() ?? '';
}

const F = form.elements;
const minutes = (date, time) => Date.parse(`${date}T${time || '00:00'}Z`) / 60000;
const splitMinutes = (m) => new Date(m * 60000).toISOString().slice(0, 16).split('T');
let lastStart = null; // 開始を動かした時に、終了を同じ長さだけ動かすため

const startOf = () => (F.date.value ? minutes(F.date.value, F.allDay.checked ? '' : F.time.value) : null);

function setAllDay(on) {
  F.allDay.checked = on;
  for (const l of form.querySelectorAll('[data-time]')) l.hidden = on;
  if (!on && !F.time.value) {
    // 次の30分ちょうどから30分間
    const [, time] = splitMinutes(Math.ceil((minutes(...nowText().split('T')) + 1) / 30) * 30);
    F.time.value = time;
    const [endDate, endTime] = splitMinutes(minutes(F.date.value || todayText(), time) + 30);
    F.endTime.value = endTime;
    if (F.endDate.value <= F.date.value) F.endDate.value = endDate;
  }
  F.time.required = F.endTime.required = editing?.type === 'schedule' && !on;
  lastStart = startOf();
}

function startChanged() {
  const start = startOf();
  if (start === null) return;
  if (lastStart !== null && F.endDate.value) {
    const [endDate, endTime] = splitMinutes(minutes(F.endDate.value, F.allDay.checked ? '' : F.endTime.value) + start - lastStart);
    F.endDate.value = endDate;
    if (!F.allDay.checked) F.endTime.value = endTime;
  } else F.endDate.value = F.date.value;
  F.endDate.setCustomValidity('');
  lastStart = start;
}

function openEditor(type, item) {
  editing = item ?? { id: crypto.randomUUID(), type, createdAt: Date.now(), done: false };
  const name = type === 'memo' ? '備忘録' : '予定';
  $('editorTitle').textContent = item ? `${name}を編集` : `${name}を追加`;
  const schedule = type === 'schedule';
  $('dateField').hidden = !schedule;
  F.date.required = F.endDate.required = schedule;
  F.title.value = item?.title ?? '';
  F.date.value = schedule ? item?.date ?? baseDate() : '';
  F.endDate.value = item?.endDate ?? F.date.value;
  F.time.value = item?.time ?? '';
  F.endTime.value = item?.endTime ?? '';
  F.note.value = item?.note ?? '';
  setAllDay(!schedule || !item?.time);
  F.title.setCustomValidity('');
  F.endDate.setCustomValidity('');
  $('del').hidden = !item;
  editor.showModal();
  F.title.focus();
}

F.title.addEventListener('input', () => F.title.setCustomValidity(''));
F.allDay.addEventListener('change', () => setAllDay(F.allDay.checked));
F.date.addEventListener('change', startChanged);
F.time.addEventListener('change', startChanged);
for (const x of [F.endDate, F.endTime]) x.addEventListener('input', () => F.endDate.setCustomValidity(''));

form.addEventListener('submit', (e) => {
  e.preventDefault();
  const fail = (input, text) => {
    input.setCustomValidity(text);
    input.reportValidity();
  };
  const title = F.title.value.trim();
  if (!title) return fail(F.title, '項目名を入力してください');
  const { id, type, createdAt, done } = editing;
  const item = { id, type, createdAt, done, title, note: F.note.value.trim() };
  if (type === 'schedule') {
    const timed = !F.allDay.checked;
    const end = minutes(F.endDate.value, timed ? F.endTime.value : '');
    if (end < startOf()) return fail(F.endDate, '終了は開始より後にしてください');
    item.date = F.date.value;
    item.endDate = F.endDate.value;
    if (timed) Object.assign(item, { time: F.time.value, endTime: F.endTime.value });
  }
  editor.close();
  return store.save(item);
});

$('cancel').addEventListener('click', () => editor.close());
$('del').addEventListener('click', () => {
  editor.close();
  store.save({ ...editing, deleted: true });
  showUndo([editing], `「${editing.title}」を削除しました`);
});
$('toast').querySelector('button').addEventListener('click', () => {
  $('toast').hidden = true;
  store.save(...undoItems);
});

for (const b of document.querySelectorAll('[data-add]')) b.addEventListener('click', () => openEditor(b.dataset.add));

for (const b of document.querySelectorAll('[data-select]')) {
  b.addEventListener('click', () => {
    select(b.dataset.select);
    document.querySelector(`[data-bar=${b.dataset.select}] [data-act=all]`).focus();
  });
}
for (const b of document.querySelectorAll('[data-act]')) b.addEventListener('click', () => ACTIONS[b.dataset.act]());
addEventListener('keydown', (e) => {
  if (e.key === 'Escape' && selection && !document.querySelector('dialog[open]')) select(null);
});

function showTab(name) {
  if (selection && selection.type !== name && matchMedia('(max-width: 759px)').matches) select(null);
  document.body.dataset.tab = name;
  for (const b of document.querySelectorAll('[data-show]')) b.setAttribute('aria-pressed', String(b.dataset.show === name));
  localStorage.setItem('nokori.tab', name);
}
for (const b of document.querySelectorAll('[data-show]')) b.addEventListener('click', () => showTab(b.dataset.show));

// ---- 基準日 ----
function setBase(date) {
  fixedBase = date && date !== todayText() ? date : null;
  render();
}
$('baseDate').addEventListener('change', () => setBase($('baseDate').value));
$('baseToday').addEventListener('click', () => setBase(null));

// ---- 出社日・休日 ----
const WEEK = '日月火水木金土';
const KIND = { company: '会社休', paid: '有休', work: '出社' };
let month = null; // 表示中の月の1日（日番号）

for (const d of [1, 2, 3, 4, 5, 6, 0]) {
  const box = el('input');
  Object.assign(box, { type: 'checkbox', value: d });
  box.addEventListener('change', saveWork);
  $('weekdays').append(el('label', 'inline', box, WEEK[d]));
}
$('useHolidays').addEventListener('change', saveWork);

function saveWork() {
  const weekdays = [...document.querySelectorAll('#weekdays input:checked')].map((b) => Number(b.value));
  store.save({ ...DEFAULT_WORK, weekdays, holidays: $('useHolidays').checked });
}

function toggleDay(n) {
  const day = toStr(n);
  const kind = document.querySelector('[name=kind]:checked').value;
  const cur = store.getData().items.find((x) => x.id === dayoffId(day) && !x.deleted);
  store.save({ id: dayoffId(day), type: 'dayoff', day, kind, ...(cur?.kind === kind && { deleted: true }) });
}

function moveMonth(step) {
  const d = new Date(month * 86400000);
  month = Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + step, 1) / 86400000;
  renderWork();
}

function renderWork() {
  const cal = calendar(store.getData().items);
  for (const b of document.querySelectorAll('#weekdays input')) b.checked = cal.work.weekdays.includes(Number(b.value));
  $('weekCount').textContent = `（週${cal.work.weekdays.length}日）`;
  $('useHolidays').checked = cal.work.holidays;
  const [y, m] = toStr(month).split('-').map(Number);
  $('calMonth').textContent = `${y}年${m}月`;
  const length = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const cells = [...WEEK].map((w) => el('span', 'wd', w));
  for (let i = 0; i < weekdayOf(month); i += 1) cells.push(el('span'));
  let count = 0;
  for (let i = 0; i < length; i += 1) {
    const n = month + i;
    const mark = cal.mark(n);
    const on = cal.isWork(n);
    if (on) count += 1;
    const label = KIND[mark] ?? cal.holiday(n) ?? '';
    const b = el('button', `day${on ? '' : ' off'}${mark ? ` ${mark}` : ''}`, el('b', '', String(i + 1)), el('small', '', label));
    b.type = 'button';
    b.dataset.day = n;
    if (toStr(n) === todayText()) b.classList.add('now');
    b.title = label;
    b.setAttribute('aria-label', `${m}月${i + 1}日 ${WEEK[weekdayOf(n)]}曜 ${label || (on ? '出社' : '休み')}`);
    b.addEventListener('click', () => toggleDay(n));
    cells.push(b);
  }
  const focused = document.activeElement?.dataset?.day;
  $('cal').replaceChildren(...cells);
  if (focused) document.querySelector(`[data-day="${focused}"]`)?.focus();
  $('calSum').textContent = `この月の出社は${count}日です。色のついた日は休みです。`;
}

$('openWork').addEventListener('click', () => {
  month = toNum(`${baseDate().slice(0, 7)}-01`);
  renderWork();
  $('work').showModal();
});
$('calPrev').addEventListener('click', () => moveMonth(-1));
$('calNext').addEventListener('click', () => moveMonth(1));
$('workClose').addEventListener('click', () => $('work').close());

function notice(text) {
  $('notice').textContent = text;
  $('notice').hidden = !text;
}

async function login() {
  const say = (text) => { if (settings.open) $('settingsMsg').textContent = text; else notice(text); };
  say('');
  try {
    await auth.login();
  } catch (e) {
    say(e.message);
    return;
  }
  settings.close();
  notice('');
  store.sync();
}

$('syncBtn').addEventListener('click', () => {
  notice('');
  if (store.getStatus().kind === 'login') login();
  else store.sync();
});
$('logout').addEventListener('click', () => {
  const msg = store.isDirty()
    ? 'クラウドに未保存の変更があります。ログアウトすると、その変更は失われます。ログアウトしますか？'
    : 'ログアウトして、この端末内の控えを消します。クラウドのデータは残ります。';
  if (confirm(msg)) store.logout();
});

const settings = $('settings');
const settingsForm = $('settingsForm');

function openSettings(id = auth.getClientId()) {
  auth.prepare().catch(() => {});
  settingsForm.elements.clientId.value = id;
  $('shareBox').hidden = !auth.isConfigured();
  $('settingsMsg').textContent = '';
  if (!settings.open) settings.showModal();
}

async function copy(text) {
  try {
    await navigator.clipboard.writeText(text);
    $('settingsMsg').textContent = 'コピーしました。';
  } catch {
    $('settingsMsg').textContent = `コピーできませんでした。手動でコピーしてください：${text}`;
  }
}

$('openSettings').addEventListener('click', () => openSettings());
$('settingsCancel').addEventListener('click', () => settings.close());
$('copyShare').addEventListener('click', () => copy(`${new URL('./', location.href).href.split(/[?#]/)[0]}#client=${encodeURIComponent(auth.getClientId())}`));
settingsForm.addEventListener('submit', (e) => {
  e.preventDefault();
  const { id, error } = parseClientId(settingsForm.elements.clientId.value);
  if (error) {
    $('settingsMsg').textContent = error;
    settingsForm.elements.clientId.focus();
    return;
  }
  auth.setClientId(id);
  login();
});

// 「他の端末用のリンク」で開いた時は、IDを入れた状態で設定画面を出す（保存は本人が押してから）
function openFromLink() {
  if (!location.hash.startsWith('#client=')) return;
  const { id } = parseClientId(location.hash);
  history.replaceState(null, '', location.pathname + location.search);
  if (id) openSettings(id);
}
addEventListener('hashchange', openFromLink);

// 起動時・画面に戻った時に読み込み、離れる時に未保存があれば保存する
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible') {
    render();
    store.sync();
  } else if (store.isDirty() && auth.getToken()) store.sync();
});
addEventListener('online', () => store.sync());
addEventListener('beforeunload', (e) => {
  if (store.isSyncing() && store.isDirty() && auth.getToken()) e.preventDefault();
});
// 開いたまま日付が変わった時は残り日数を、今日の時刻つき予定がある時は残り時間を更新する
let shown = nowText();
setInterval(() => {
  const t = nowText();
  if (t === shown) return;
  const sameDay = t.slice(0, 10) === shown.slice(0, 10);
  shown = t;
  if (!sameDay || (!fixedBase && document.querySelector('.is-today .office'))) render();
}, 10000);

showTab(localStorage.getItem('nokori.tab') === 'memo' ? 'memo' : 'schedule');
store.init(render);
if (auth.isConfigured()) auth.prepare().catch(() => {}); // 失敗は押した時に知らせる
else notice('Googleとの連携が未設定です。「設定」から連携すると、クラウドに保存して他の端末でも使えます。');
render();
store.sync();

openFromLink();

if ('serviceWorker' in navigator) navigator.serviceWorker.register('sw.js');
