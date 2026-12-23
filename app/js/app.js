import { view } from './model.js';
import { parseClientId } from './clientid.js';
import * as auth from './auth.js';
import * as store from './store.js';

const $ = (id) => document.getElementById(id);
const editor = $('editor');
const form = $('form');
let editing = null;
let undoItem = null;
let toastTimer;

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
  const btn = el('button', 'row');
  btn.type = 'button';
  btn.title = '編集';
  btn.dataset.id = item.id;
  btn.addEventListener('click', () => openEditor(item.type, item));
  const li = el('li');
  if (item.type === 'schedule') {
    btn.append(daysLabel(item.days));
    if (item.days < 0) li.className = 'past';
    else if (item.days <= 3) li.className = item.days === 0 ? 'soon is-today' : 'soon';
  } else {
    const box = el('input');
    box.type = 'checkbox';
    box.checked = item.done;
    box.dataset.check = item.id;
    box.setAttribute('aria-label', `${item.title}を完了にする`);
    box.addEventListener('change', () => store.save({ ...item, done: box.checked }));
    li.append(el('label', 'check', box));
    if (item.done) li.className = 'finished';
  }
  btn.append(rowBody(item));
  li.append(btn);
  return li;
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
  undoItem = editing;
  editor.close();
  store.save({ ...editing, deleted: true });
  $('toast').firstElementChild.textContent = `「${undoItem.title}」を削除しました`;
  $('toast').hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { $('toast').hidden = true; }, 8000);
});
$('toast').querySelector('button').addEventListener('click', () => {
  $('toast').hidden = true;
  store.save(undoItem);
});
// 入力中に見送った再接続を、閉じた後に行う
editor.addEventListener('close', () => { if (store.getStatus().kind === 'login') store.sync(); });

for (const b of document.querySelectorAll('[data-add]')) b.addEventListener('click', () => openEditor(b.dataset.add));

function showTab(name) {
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
