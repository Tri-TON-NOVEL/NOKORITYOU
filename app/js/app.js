import { view } from './model.js';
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

function daysLabel(n) {
  if (n === 0) return el('span', 'days', el('b', '', '今日'));
  const box = n > 0
    ? el('span', 'days', 'あと', el('b', '', String(n)), '日')
    : el('span', 'days', el('b', '', String(-n)), '日前');
  if (Math.abs(n) >= 1000) box.classList.add('long');
  return box;
}

function rowBody(item) {
  const body = el('span', 'body', el('span', 'title', item.title));
  if (item.date) body.append(el('span', 'date', fmtDate(item.date)));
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
    btn.append(daysLabel(item.days));
    if (!item.done && item.days < 0) li.classList.add('past');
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
  const v = view(store.getData());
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

  const s = store.getStatus();
  $('status').textContent = STATUS[s.kind](s);
  $('syncBtn').hidden = s.kind === 'unconfigured' || s.kind === 'idle';
  $('syncBtn').disabled = s.kind === 'syncing';
  $('syncBtn').textContent = s.kind === 'login' ? (auth.getEmail() ? '再接続' : 'Googleでログイン') : '今すぐ同期';
  $('logout').hidden = !auth.getEmail();
  $('logout').disabled = s.kind === 'syncing';
  $('logout').title = auth.getEmail() ?? '';
}

function openEditor(type, item) {
  editing = item ?? { id: crypto.randomUUID(), type, createdAt: Date.now(), done: false };
  const name = type === 'memo' ? '備忘録' : '予定';
  $('editorTitle').textContent = item ? `${name}を編集` : `${name}を追加`;
  $('dateField').hidden = type === 'memo';
  form.elements.date.required = type === 'schedule';
  form.elements.title.value = item?.title ?? '';
  form.elements.date.value = item?.date ?? '';
  form.elements.note.value = item?.note ?? '';
  form.elements.title.setCustomValidity('');
  $('del').hidden = !item;
  editor.showModal();
  form.elements.title.focus();
}

form.elements.title.addEventListener('input', (e) => e.target.setCustomValidity(''));

form.addEventListener('submit', (e) => {
  e.preventDefault();
  const title = form.elements.title.value.trim();
  if (!title) {
    form.elements.title.setCustomValidity('項目名を入力してください');
    form.elements.title.reportValidity();
    return;
  }
  const { days, ...base } = editing; // days は表示用の計算値なので保存しない
  const item = { ...base, title, note: form.elements.note.value.trim() };
  if (item.type === 'schedule') item.date = form.elements.date.value;
  editor.close();
  store.save(item);
});

$('cancel').addEventListener('click', () => editor.close());
$('del').addEventListener('click', () => {
  editor.close();
  const { days, ...item } = editing;
  store.save({ ...item, deleted: true });
  showUndo([item], `「${item.title}」を削除しました`);
});
$('toast').querySelector('button').addEventListener('click', () => {
  $('toast').hidden = true;
  store.save(...undoItems);
});
// 入力中に見送った再接続を、閉じた後に行う
editor.addEventListener('close', () => { if (store.getStatus().kind === 'login') store.sync(); });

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

function notice(text) {
  $('notice').textContent = text;
  $('notice').hidden = !text;
}

$('syncBtn').addEventListener('click', () => {
  notice('');
  if (store.getStatus().kind === 'login') auth.login();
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
  $('redirectUri').value = auth.redirectUri();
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
$('copyUri').addEventListener('click', () => copy(auth.redirectUri()));
$('copyWindowsUri').addEventListener('click', () => copy($('windowsUri').value));
$('copyShare').addEventListener('click', () => copy(`${auth.redirectUri()}#client=${encodeURIComponent(auth.getClientId())}`));
settingsForm.addEventListener('submit', (e) => {
  e.preventDefault();
  const { id, error } = parseClientId(settingsForm.elements.clientId.value);
  if (error) {
    $('settingsMsg').textContent = error;
    settingsForm.elements.clientId.focus();
    return;
  }
  auth.setClientId(id);
  auth.login();
});
settings.addEventListener('close', () => { if (store.getStatus().kind === 'login') store.sync(); });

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
// 開いたまま日付が変わったら残り日数を更新する
let shownDay = new Date().toDateString();
setInterval(() => {
  const d = new Date().toDateString();
  if (d !== shownDay) {
    shownDay = d;
    render();
  }
}, 30000);

showTab(localStorage.getItem('nokori.tab') === 'memo' ? 'memo' : 'schedule');
store.init({ onChange: render, mayLeave: () => !document.querySelector('dialog[open]') });
const back = auth.handleRedirect();
if (back?.error === 'scope_denied') notice('保存の許可がオフになっています。もう一度ログインし、アプリデータへのアクセスを許可してください。');
else if (back?.error === 'state_mismatch') notice('ログインを確認できませんでした。もう一度お試しください。');
else if (!auth.isConfigured()) notice('Googleとの連携が未設定です。「設定」から連携すると、クラウドに保存して他の端末でも使えます。');
render();
store.sync();

openFromLink();

if ('serviceWorker' in navigator) navigator.serviceWorker.register('sw.js');
