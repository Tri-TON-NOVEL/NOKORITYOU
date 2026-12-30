import { GOALS, dueMemos, goalLines, goalsOf, linkParts, movePin, parseUser, passwordError, restoreChanges, timeLeft, togglePin, view } from './model.js';
import { PREFS, calendar, dayoffId, parseHolidayCsv, toNum, toStr, weekdayOf } from './workdays.js';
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

function link(text, url) {
  return Object.assign(el('a', '', text), { href: url, target: '_blank', rel: 'noopener noreferrer', title: url });
}
/** 文章の中のURLをリンクにする */
const linked = (text) => linkParts(text).map((p) => (p.url ? link(p.text, p.url) : p.text));

const pad = (n) => String(n).padStart(2, '0');
/** 端末の現地時刻 "YYYY-MM-DDTHH:MM" */
const nowText = () => {
  const d = new Date();
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};
const todayText = () => nowText().slice(0, 10);

let fixedBase = null; // 基準日。null なら常に今日（開き直すと今日に戻る）
const baseDate = () => fixedBase ?? todayText();

const COLUMNS = { total: '全日数', business: '土日祝を除く', office: '出社' };

function counts(item) {
  return el('span', 'nums', ...Object.entries(COLUMNS).map(([key, name]) => el('span', `num ${key}`,
    el('small', 'numName', name), el('b', '', item[key] === null ? '—' : item[key].toLocaleString('ja-JP')), '日')));
}

function rowBody(item, links = true) {
  const text = links ? linked : (s) => [s];
  const body = el('span', 'body', el('span', 'title', ...text(item.title)));
  if (item.date) {
    const when = el('span', 'date', fmtDate(item.date) + (item.time ? ` ${item.time}` : ''));
    const tag = (text, name) => when.append(el('span', `tag ${name}`, text));
    if (!item.done) {
      const left = timeLeft(item, nowText());
      if (item.expired) tag('期限経過', 'expired');
      else if (left) tag(left, 'left');
      if (item.tentative) tag('暫定', 'tentative');
    }
    body.append(when);
  } else if (item.due) {
    const when = el('span', 'date', fmtDate(item.due));
    if (!item.done && item.due <= todayText()) when.append(el('span', 'tag expired', item.due === todayText() ? '今日' : '期限経過'));
    body.append(when);
  }
  if (item.note) body.append(el('span', 'note', ...text(item.note)));
  return body;
}

function row(item) {
  const picking = selection?.type === item.type;
  // ボタンの中にはリンクを置けないので、行の全体に透明なボタンを重ね、リンクだけをその上に出す
  const btn = el('button', 'cover');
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
  const face = el('div', 'row', btn, rowBody(item, !picking));
  if (item.type === 'schedule' && !item.done) {
    if (!picking) li.append(star(item));
    face.append(counts(item));
    if (item.pin !== undefined) li.dataset.pin = item.id;
    if (item.stage) {
      li.classList.add(item.stage.bg ? 'mark-bg' : 'mark-text');
      li.style.setProperty('--mark', item.stage.color);
      li.style.setProperty('--mark-ink', inkFor(item.stage.color));
    }
  }
  const names = [...face.children].slice(1);
  names.forEach((x, i) => { x.id = `row${i}-${item.id}`; });
  btn.setAttribute('aria-labelledby', names.map((x) => x.id).join(' '));
  li.append(face);
  return li;
}

/** 背景色の上で読める文字の色 */
function inkFor(color) {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(color.slice(i, i + 2), 16));
  return r * 0.299 + g * 0.587 + b * 0.114 < 140 ? '#ffffff' : '#19231f';
}

// ---- ★固定。★を押すと付け外し、★を引っぱると★どうしで並べ替え ----
let drag = null;

function star(item) {
  const on = item.pin !== undefined;
  const b = el('button', 'star', on ? '★' : '☆');
  b.type = 'button';
  b.dataset.star = item.id;
  b.title = on ? '押すと固定を外す。引っぱると並べ替え' : '一番上に固定';
  b.setAttribute('aria-label', `${item.title}を固定`);
  b.setAttribute('aria-pressed', String(on));
  b.addEventListener('click', () => {
    if (b.dataset.moved) return;
    store.save(togglePin(store.getData().items, store.getData().items.find((x) => x.id === item.id)));
  });
  if (!on) return b;
  const mark = () => {
    for (const li of document.querySelectorAll('[data-pin]')) {
      li.classList.toggle('dropBefore', li.dataset.pin === drag?.target && !drag.after);
      li.classList.toggle('dropAfter', li.dataset.pin === drag?.target && drag.after);
    }
  };
  b.addEventListener('pointerdown', (e) => {
    if (e.button) return;
    delete b.dataset.moved;
    drag = { x: e.clientX, y: e.clientY, target: null, after: false };
    b.setPointerCapture(e.pointerId);
  });
  b.addEventListener('pointermove', (e) => {
    if (!drag || (!b.dataset.moved && Math.hypot(e.clientX - drag.x, e.clientY - drag.y) < 8)) return;
    b.dataset.moved = '1';
    const li = document.elementFromPoint(e.clientX, e.clientY)?.closest('[data-pin]');
    const box = li?.getBoundingClientRect();
    drag.target = li && li.dataset.pin !== item.id ? li.dataset.pin : null;
    drag.after = Boolean(box) && e.clientY > box.top + box.height / 2;
    mark();
  });
  const end = (drop) => {
    if (!drag) return;
    const { target, after } = drag;
    const moved = b.dataset.moved;
    drag = null;
    mark();
    const changed = drop && target ? movePin(store.getData().items, item.id, target, after) : [];
    if (changed.length) store.save(...changed);
    else if (moved) setTimeout(render); // 引っぱっている間に止めていた描き直し
  };
  b.addEventListener('pointerup', () => end(true));
  b.addEventListener('pointercancel', () => end(false));
  b.addEventListener('keydown', (e) => {
    const step = { ArrowUp: -1, ArrowDown: 1 }[e.key];
    if (!step) return;
    e.preventDefault();
    const pins = [...document.querySelectorAll('[data-pin]')].map((li) => li.dataset.pin);
    const next = pins[pins.indexOf(item.id) + step];
    if (next) store.save(...movePin(store.getData().items, item.id, next, step > 0));
  });
  return b;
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
  ask: () => '他の端末で更新があります',
  held: () => '他の端末の更新を、まだ反映していません',
  confirm: () => '新しい登録の確認中',
  user: () => 'ユーザー名を設定してください',
  password: (s) => s.detail,
  login: () => (auth.getEmail() ? 'Googleへの再接続が必要です' : 'この端末だけに保存しています'),
  unconfigured: () => 'この端末だけに保存しています',
};

function render() {
  if (drag) return;
  if (!['idle', 'syncing', 'ask', 'confirm'].includes(store.getStatus().kind)) remind();
  const v = view(store.getData(), baseDate(), nowText());
  // 描き直してもキーボードの位置を保つ
  const { id, check, star: starred } = document.activeElement?.dataset ?? {};
  $('upcoming').replaceChildren(...v.schedules.map(row));
  $('open').replaceChildren(...v.open.map(row));
  $('done').replaceChildren(...v.done.map(row));
  $('scheduleDone').replaceChildren(...v.scheduleDone.map(row));
  $('scheduleDoneBox').hidden = !v.scheduleDone.length;
  $('scheduleDoneCount').textContent = `${v.scheduleDone.length}件`;
  document.querySelector('[data-select=schedule]').hidden = !(v.schedules.length + v.scheduleDone.length);
  document.querySelector('[data-select=memo]').hidden = !(v.open.length + v.done.length);
  renderSelection();
  if (id) document.querySelector(`[data-id="${CSS.escape(id)}"]`)?.focus();
  if (check) document.querySelector(`[data-check="${CSS.escape(check)}"]`)?.focus();

  if (starred) document.querySelector(`[data-star="${CSS.escape(starred)}"]`)?.focus();

  $('upcoming').hidden = $('cols').hidden = !v.schedules.length;
  $('scheduleEmpty').hidden = v.schedules.length > 0;
  for (const b of document.querySelectorAll('[data-sort]')) {
    const on = b.dataset.sort === v.prefs.sort;
    b.setAttribute('aria-pressed', String(on));
    b.dataset.dir = on ? (v.prefs.desc ? '▼' : '▲') : '';
    b.title = on ? `${v.prefs.desc ? '降順' : '昇順'}。押すと逆順` : '押すと並べ替え';
  }
  $('pace').value = String(v.prefs.pace);
  $('include').checked = v.prefs.include;
  $('formula').textContent = `出社は、土日祝・会社休日・有休を除いた日数 × 週${v.prefs.pace}日 ÷ 5 の概算です。${v.prefs.include ? 'どの日数も、基準日を含めています。' : ''}「暫定」は、祝日がまだ公表されていない年です。`;
  renderGoals();
  $('open').hidden = !v.open.length;
  $('memoEmpty').hidden = v.open.length > 0;

  $('doneBox').hidden = !v.done.length;

  $('doneCount').textContent = `${v.done.length}件`;
  $('today').textContent = new Date().toLocaleDateString('ja-JP', { month: 'long', day: 'numeric', weekday: 'long' });

  $('baseDate').value = baseDate();
  $('baseToday').setAttribute('aria-pressed', String(!fixedBase));
  $('basebar').classList.toggle('moved', Boolean(fixedBase));
  if ($('work').open) renderWork();

  const s = store.getStatus();
  $('status').textContent = STATUS[s.kind](s);
  $('syncBtn').hidden = s.kind === 'unconfigured' || s.kind === 'idle';
  $('user').textContent = auth.getUser() && `${auth.getUser()} さん`;
  $('syncBtn').disabled = ['syncing', 'ask', 'confirm'].includes(s.kind);
  $('syncBtn').textContent = { login: auth.getEmail() ? '再接続' : 'Googleでログイン', held: '更新', user: '設定する', password: '入力する' }[s.kind] ?? '今すぐ同期';
  $('logout').hidden = !auth.getEmail();
  $('logout').disabled = $('syncBtn').disabled;
  $('logout').title = auth.getEmail() ?? '';
}

// ---- 目標。電光掲示板のように、1行ずつ順に右から左へ流す ----
let mottos = null; // まだ描いていない
let mottoAt = 0;
let flow = null;
const still = matchMedia('(prefers-reduced-motion: reduce)');

function renderGoals() {
  const lines = goalLines(store.getData().items);
  if (lines.join('\n') === mottos?.join('\n')) return; // 描き直すたびに、流れが最初に戻らないようにする
  mottos = lines;
  $('goalList').replaceChildren(...lines.map((text) => el('li', '', el('span', 'body', ...linked(text)))));
  $('goalList').hidden = $('goalsHint').hidden = $('board').hidden = !lines.length;
  $('goalsEmpty').hidden = lines.length > 0;
  $('board').setAttribute('aria-label', `目標：${lines.join('、')}`);
  playMotto(0);
}

/** 1行を流し、左の端に消えたら次の行へ進む。最後の行の次は最初に戻る */
function playMotto(index) {
  flow?.cancel();
  flow = null;
  mottoAt = index;
  $('motto').replaceChildren(...linked(mottos?.[index] ?? ''));
  for (const a of $('motto').children) a.tabIndex = -1; // キーボードでは、目標タブの一覧から開く
  if (!mottos?.length) return;
  // 文の長さが違っても、流れる速さは同じにする。動きを減らす設定の時は、止めたまま6秒ずつ出す
  flow = still.matches
    ? $('motto').animate([{ opacity: 1 }, { opacity: 1 }], 6000)
    : $('motto').animate([{ transform: 'none' }, { transform: 'translateX(-100%)' }], Math.max(1000, ($('motto').offsetWidth / 90) * 1000));
  flow.onfinish = () => playMotto((index + 1) % mottos.length);
}

let boardWidth = 0;
new ResizeObserver(() => {
  const width = $('board').offsetWidth;
  if (width && boardWidth && width !== boardWidth) playMotto(mottoAt); // 画面の幅が変わったら、今の行を流し直す
  boardWidth = width || boardWidth;
}).observe($('board'));
still.addEventListener('change', () => playMotto(mottoAt));
// カーソルを合わせている間は止める
$('board').addEventListener('pointerenter', (e) => { if (e.pointerType === 'mouse') flow?.pause(); });
$('board').addEventListener('pointerleave', (e) => { if (e.pointerType === 'mouse') flow?.play(); });

/** 入力欄の中ではリンクを押せないので、入っているURLを欄の下に並べる */
function listLinks(input) {
  const urls = new Set(linkParts(input.value).flatMap((p) => p.url ?? []));
  const box = document.querySelector(`[data-links="${input.form.id}.${input.name}"]`);
  box.replaceChildren(...[...urls].map((url) => link(url, url)));
  box.hidden = !urls.size;
}
for (const box of document.querySelectorAll('[data-links]')) {
  const [id, name] = box.dataset.links.split('.');
  const input = $(id).elements[name];
  input.addEventListener('input', () => listLinks(input));
}

$('editGoals').addEventListener('click', () => {
  $('goalsForm').elements.text.value = goalsOf(store.getData().items).text;
  listLinks($('goalsForm').elements.text);
  $('goalsEditor').showModal();
});
$('goalsCancel').addEventListener('click', () => $('goalsEditor').close());
$('goalsForm').addEventListener('submit', (e) => {
  e.preventDefault();
  const text = $('goalsForm').elements.text.value.trim();
  $('goalsEditor').close();
  if (text !== goalsOf(store.getData().items).text) store.save({ ...GOALS, text });
});

const F = form.elements;
const STAGES = [[7, false], [1, false], [3, true]].map(([amount, hours]) => ({ on: false, amount, hours, bg: true, color: '#ffe0b2' }));

for (let i = 0; i < 3; i += 1) {
  const input = (name, props) => Object.assign(el('input'), { name: `${name}${i}`, ...props });
  const select = (name, ...options) => {
    const s = el('select', '', ...options.map(([value, text]) => Object.assign(el('option', '', text), { value })));
    s.name = `${name}${i}`;
    return s;
  };
  const named = (node, text) => { node.setAttribute('aria-label', `段階${i + 1}の${text}`); return node; };
  $('stages').append(el('div', 'stage',
    el('label', 'inline', input('on', { type: 'checkbox' }), `段階${i + 1}`),
    named(input('amount', { type: 'number', min: 0, max: 100000, step: 0.1, inputMode: 'decimal' }), '数'),
    named(select('unit', ['d', '日前'], ['h', '時間前']), '単位'),
    named(select('where', ['bg', '背景の色'], ['text', '文字の色']), '色の付け方'),
    named(input('color', { type: 'color' }), '色')));
}

function readStages() {
  return STAGES.map((_, i) => ({
    on: F[`on${i}`].checked,
    amount: F[`amount${i}`].valueAsNumber || 0,
    hours: F[`unit${i}`].value === 'h',
    bg: F[`where${i}`].value === 'bg',
    color: F[`color${i}`].value,
  }));
}

function setAllDay(on) {
  F.allDay.checked = on;
  form.querySelector('[data-time]').hidden = on;
  if (!on && !F.time.value) {
    // 次の30分ちょうど
    const next = new Date(Math.floor(Date.now() / 1800000 + 1) * 1800000);
    F.time.value = `${pad(next.getHours())}:${pad(next.getMinutes())}`;
  }
  F.time.required = editing?.type === 'schedule' && !on;
}

function openEditor(type, item) {
  editing = item ?? { id: crypto.randomUUID(), type, createdAt: Date.now(), done: false };
  const name = type === 'memo' ? '備忘録' : '予定';
  $('editorTitle').textContent = item ? `${name}を編集` : `${name}を追加`;
  const schedule = type === 'schedule';
  $('dateField').hidden = !schedule;
  $('dueField').hidden = schedule;
  F.due.value = item?.due ?? '';
  F.date.required = schedule;
  F.title.value = item?.title ?? '';
  F.date.value = schedule ? item?.date ?? baseDate() : '';
  F.time.value = item?.time ?? '';
  F.note.value = item?.note ?? '';
  listLinks(F.title);
  listLinks(F.note);
  setAllDay(!schedule || !item?.time);
  STAGES.map((s, i) => item?.stages?.[i] ?? s).forEach((s, i) => {
    F[`on${i}`].checked = s.on;
    F[`amount${i}`].value = s.amount;
    F[`unit${i}`].value = s.hours ? 'h' : 'd';
    F[`where${i}`].value = s.bg ? 'bg' : 'text';
    F[`color${i}`].value = s.color;
  });
  $('stageBox').hidden = !schedule;
  $('stageBox').open = Boolean(item?.stages);
  F.title.setCustomValidity('');
  F.on0.setCustomValidity('');
  $('del').hidden = !item;
  editor.showModal();
  F.title.focus();
}

F.title.addEventListener('input', () => F.title.setCustomValidity(''));
F.allDay.addEventListener('change', () => setAllDay(F.allDay.checked));
$('stages').addEventListener('input', () => F.on0.setCustomValidity(''));

form.addEventListener('submit', (e) => {
  e.preventDefault();
  const fail = (input, text) => {
    input.setCustomValidity(text);
    input.reportValidity();
  };
  const title = F.title.value.trim();
  if (!title) return fail(F.title, '項目名を入力してください');
  const { id, type, createdAt, done, pin } = editing;
  const item = { id, type, createdAt, done, title, note: F.note.value.trim() };
  if (type === 'schedule') {
    const stages = readStages();
    const limits = stages.filter((s) => s.on).map((s) => s.amount * (s.hours ? 1 : 24));
    if (new Set(limits).size !== limits.length) {
      $('stageBox').open = true;
      return fail(F.on0, '同じ長さの段階があります。違う長さにしてください');
    }
    Object.assign(item, { date: F.date.value, stages, pin }, !F.allDay.checked && { time: F.time.value });
  } else if (F.due.value) {
    item.due = F.due.value;
    if (item.due <= todayText()) told.add(toldKey(item)); // 今入れた本人には、すぐには知らせない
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

const narrow = matchMedia('(max-width: 759px)');
function showTab(name) {
  if (selection && selection.type !== name && (narrow.matches || name === 'goals')) select(null);
  document.body.dataset.tab = name;
  // 広い画面では、スケジュールと備忘録を1つのタブに並べて出す
  const on = !narrow.matches && name === 'memo' ? 'schedule' : name;
  for (const b of document.querySelectorAll('[data-show]')) b.setAttribute('aria-pressed', String(b.dataset.show === on));
  localStorage.setItem('nokori.tab', name);
}
narrow.addEventListener('change', () => showTab(document.body.dataset.tab));
for (const b of document.querySelectorAll('[data-show]')) b.addEventListener('click', () => showTab(b.dataset.show));

// ---- 基準日 ----
function setBase(date) {
  fixedBase = date && date !== todayText() ? date : null;
  render();
}
$('baseDate').addEventListener('change', () => setBase($('baseDate').value));
$('baseToday').addEventListener('click', () => setBase(null));

// ---- 数え方と並べ替え ----
const setPrefs = (change) => store.save({ ...PREFS, ...calendar(store.getData().items).prefs, ...change });
$('pace').addEventListener('change', () => setPrefs({ pace: Number($('pace').value) }));
$('include').addEventListener('change', () => setPrefs({ include: $('include').checked }));
for (const b of document.querySelectorAll('[data-sort]')) {
  b.addEventListener('click', () => {
    const { sort, desc } = calendar(store.getData().items).prefs;
    setPrefs({ sort: b.dataset.sort, desc: sort === b.dataset.sort && !desc });
  });
}

// ---- 会社休日・有休 ----
const WEEK = '日月火水木金土';
const KIND = { company: '会社休', paid: '有休' };
let month = null; // 表示中の月の1日（日番号）

$('csv').addEventListener('change', async () => {
  const [file] = $('csv').files;
  $('csv').value = '';
  if (!file) return;
  try {
    if (file.size > 1000000) throw new Error('1MB以下の公式CSVを選んでください。');
    const years = parseHolidayCsv(await file.text());
    store.save(...years);
    $('csvStatus').textContent = `${years.map((y) => y.id.slice(9)).join('、')}年の祝日を取り込みました。`;
  } catch (e) {
    $('csvStatus').textContent = e.message;
  }
});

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
  const [y, m] = toStr(month).split('-').map(Number);
  $('calMonth').textContent = `${y}年${m}月`;
  const length = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const cells = [...WEEK].map((w) => el('span', 'wd', w));
  for (let i = 0; i < weekdayOf(month); i += 1) cells.push(el('span'));
  let count = 0;
  for (let i = 0; i < length; i += 1) {
    const n = month + i;
    const mark = cal.mark(n);
    const on = cal.isBusiness(n);
    if (on) count += 1;
    const label = KIND[mark] ?? cal.holiday(n) ?? '';
    const b = el('button', `day${on ? '' : ' off'}${mark ? ` ${mark}` : ''}`, el('b', '', String(i + 1)), el('small', '', label));
    b.type = 'button';
    b.dataset.day = n;
    if (toStr(n) === todayText()) b.classList.add('now');
    b.title = label;
    b.setAttribute('aria-label', `${m}月${i + 1}日 ${WEEK[weekdayOf(n)]}曜 ${label || (on ? '平日' : '休み')}`);
    b.addEventListener('click', () => toggleDay(n));
    cells.push(b);
  }
  const focused = document.activeElement?.dataset?.day;
  $('cal').replaceChildren(...cells);
  if (focused) document.querySelector(`[data-day="${focused}"]`)?.focus();
  $('calSum').textContent = `土日祝と休みを除くと${count}日です。色のついた日は休みです。`;
}

$('openWork').addEventListener('click', () => {
  month = toNum(`${baseDate().slice(0, 7)}-01`);
  $('csvStatus').textContent = '';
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
  ({ login, held: store.adopt, user: () => openSettings(), password: () => openSettings() }[store.getStatus().kind] ?? store.sync)();
});
$('logout').addEventListener('click', () => {
  const msg = store.hasUnsaved()
    ? 'クラウドに未保存の変更があります。ログアウトすると、その変更は失われます。ログアウトしますか？'
    : 'ログアウトして、この端末内の控えを消します。クラウドのデータは残ります。';
  if (confirm(msg)) store.logout();
});

const settings = $('settings');
const settingsForm = $('settingsForm');

function openSettings(id = auth.getClientId()) {
  auth.prepare().catch(() => {});
  settingsForm.elements.clientId.value = id;
  settingsForm.elements.user.value = auth.getUser();
  settingsForm.elements.password.value = settingsForm.elements.password2.value = '';
  settingsForm.elements.password.placeholder = auth.getKey() ? '入力済み' : '';
  $('changeBox').hidden = !(auth.getUser() && auth.getKey() && auth.getToken());
  $('users').replaceChildren(...store.getUsers().map((value) => Object.assign(el('option'), { value })));
  $('shareBox').hidden = !auth.isConfigured();
  $('settingsMsg').textContent = '';
  if (!settings.open) settings.showModal();
}

const resetForm = $('resetForm');
$('changePassword').addEventListener('click', () => {
  resetForm.reset();
  $('resetMsg').textContent = '';
  $('resetText').textContent = `「${auth.getUser()}」の新しいパスワードを決めます。`;
  $('reset').showModal();
});

$('resetCancel').addEventListener('click', () => $('reset').close());
resetForm.addEventListener('submit', async (e) => {
  e.preventDefault();
  const { first, second } = resetForm.elements;
  const error = passwordError(first.value) || (first.value !== second.value ? '2つのパスワードが違います。' : '');
  if (error) {
    $('resetMsg').textContent = error;
    return;
  }
  const ok = resetForm.querySelector('[type=submit]');
  ok.disabled = true;
  try {
    await store.changePassword(first.value);
    resetForm.reset();
    $('reset').close();
    $('settingsMsg').textContent = 'パスワードを変えました。';
  } catch (err) {
    $('resetMsg').textContent = err.message;
  } finally {
    ok.disabled = false;
  }
});

// ---- バックアップからの復旧 ----
function backupRow({ time, items }) {
  const when = new Date(time).toLocaleString('ja-JP', { dateStyle: 'medium', timeStyle: 'medium' });
  const count = (type) => items.filter((x) => x.type === type && !x.deleted).length;
  const changes = restoreChanges(store.getData().items, items).length;
  const b = el('button', 'row', el('span', 'body', el('span', 'title', when),
    el('span', 'date', `予定${count('schedule')}件・備忘録${count('memo')}件　${changes ? `今と違うところ${changes}件` : '今と同じ内容'}`)));
  b.type = 'button';
  b.disabled = !changes;
  b.addEventListener('click', () => {
    if (!confirm(`${when} のバックアップに戻しますか？\n\nその後の追加・変更・削除は取り消され、他の端末にも反映されます。今の内容もバックアップに残ります。`)) return;
    try {
      store.restore(items);
    } catch (e) {
      $('backupMsg').textContent = e.message;
      return;
    }
    $('backup').close();
    settings.close();
    notice(`${when} のバックアップに戻しました。`);
  });
  return el('li', '', b);
}

$('openBackup').addEventListener('click', async () => {
  $('backupList').replaceChildren();
  $('backupMsg').textContent = '読み込み中…';
  $('backup').showModal();
  try {
    const list = await store.listBackups();
    $('backupList').replaceChildren(...list.map(backupRow));
    $('backupMsg').textContent = list.length ? '' : 'バックアップはまだありません。次に保存した時から作ります。';
  } catch (e) {
    $('backupMsg').textContent = e.message;
  }
});
$('backupClose').addEventListener('click', () => $('backup').close());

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
  const name = parseUser(settingsForm.elements.user.value);
  if (error || name.error) {
    $('settingsMsg').textContent = error || name.error;
    settingsForm.elements[error ? 'clientId' : 'user'].focus();
    return;
  }
  // 同じ名前で入力済みなら、パスワードは空のままでよい
  const { password, password2 } = settingsForm.elements;
  const bad = (password.value || name.user !== auth.getUser() || !auth.getKey()) && passwordError(password.value);
  if (bad) {
    $('settingsMsg').textContent = bad;
    password.focus();
    return;
  }
  if (password.value !== password2.value) {
    $('settingsMsg').textContent = '2つのパスワードが違います。';
    password2.focus();
    return;
  }
  try {
    store.setUser(name.user, password.value);
  } catch (err) {
    $('settingsMsg').textContent = err.message;
    return;
  }
  auth.setClientId(id);
  if (!auth.getToken()) {
    login();
    return;
  }
  settings.close();
  notice('');
  store.sync();
});

// 「他の端末用のリンク」で開いた時は、IDを入れた状態で設定画面を出す（保存は本人が押してから）
function openFromLink() {
  if (!location.hash.startsWith('#client=')) return;
  const { id } = parseClientId(location.hash);
  history.replaceState(null, '', location.pathname + location.search);
  if (id) openSettings(id);
}
addEventListener('hashchange', openFromLink);

/** 起動時に他の端末の更新が見つかったら、取り込むか尋ねる */
function askUpdate(count) {
  const d = $('update');
  $('updateText').textContent = `他の端末で${count}件の更新があります。この端末に反映しますか？`;
  d.returnValue = '';
  d.showModal();
  return new Promise((resolve) => {
    d.addEventListener('close', () => resolve(d.returnValue === 'yes'), { once: true });
  });
}

/** その名前にまだパスワードがない時に尋ねる。名前の打ち間違いで、別の人として登録するのを防ぐ */
function askNew(user) {
  const d = $('newUser');
  $('newUserText').textContent = `「${user}」には、まだパスワードがありません。このパスワードで新しく登録しますか？`;
  d.returnValue = '';
  d.showModal();
  return new Promise((resolve) => {
    d.addEventListener('close', () => resolve(d.returnValue === 'yes'), { once: true });
  });
}

// ---- 備忘録の日にちのお知らせ。起動するたびと、開いている間に日にちになった時に出す ----
const toldKey = (x) => `${x.id}|${x.due}`;
// アプリの自動更新で読み直した時だけ、知らせた記録を引き継ぐ
const told = new Set(JSON.parse(sessionStorage.getItem('nokori.told') ?? '[]'));
sessionStorage.removeItem('nokori.told');

function remind() {
  if (drag || document.querySelector('dialog[open]')) return; // 入力中などは、終わってから出す
  const items = dueMemos(store.getData().items, todayText()).filter((x) => !told.has(toldKey(x)));
  if (!items.length) return;
  for (const x of items) told.add(toldKey(x));
  $('remindList').replaceChildren(...items.map((x) => el('li', '', rowBody(x))));
  $('remind').showModal();
}

// ---- アプリの更新。新しい版が公開されていたら読み直す ----
let newVersion = false;

function reloadIfReady() {
  // 入力や保存の途中では読み直さない
  if (!newVersion || drag || selection || store.isSyncing() || document.querySelector('dialog[open]')) return;
  newVersion = false;
  sessionStorage.setItem('nokori.updated', '1');
  sessionStorage.setItem('nokori.told', JSON.stringify([...told]));
  location.reload();
}

async function watchVersion() {
  if (!('serviceWorker' in navigator)) return;
  const sw = navigator.serviceWorker;
  const installed = Boolean(sw.controller); // 初めて開いた時は、更新ではない
  sw.addEventListener('controllerchange', () => {
    if (!installed) return;
    newVersion = true;
    reloadIfReady();
  });
  const reg = await sw.register('sw.js', { updateViaCache: 'none' });
  const check = () => reg.update().catch(() => {}); // オフラインなら次の機会に確かめる
  check();
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') check(); });
}

// ---- 起動時の再接続。ブラウザーがログイン画面を止めた時は、次にどこかを押した時に行う ----
let connectOnPress = false;

function connectAtStart() {
  if (!auth.isConfigured() || !auth.getEmail() || auth.getToken()) return;
  connectOnPress = true;
  store.reconnect(true);
}
document.addEventListener('click', (e) => {
  if (!connectOnPress) return;
  if (auth.getToken()) connectOnPress = false;
  // ログインや設定のボタンと、別の画面を開くリンクは、その動きを優先する
  else if (store.getStatus().kind === 'login' && !e.target.closest('.sync button, #settings, a')) {
    connectOnPress = false;
    store.reconnect();
  }
});

// 起動時・画面に戻った時に読み込み、離れる時に未保存があれば保存する
let leftAt = Date.now();
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible') {
    render();
    store.sync();
    // スマホでは、開き直しても前の画面に戻るだけのことが多い。しばらく離れていたら起動と同じに扱う
    // （ログイン画面を閉じて戻った時に、また開かないようにするため、すぐ戻った時は除く）
    if (Date.now() - leftAt > 300000) connectAtStart();
    return;
  }
  leftAt = Date.now();
  if (store.isDirty() && auth.getToken()) store.sync();
});
addEventListener('online', () => store.sync());
addEventListener('beforeunload', (e) => {
  if (store.isSyncing() && store.isDirty() && auth.getToken()) e.preventDefault();
});
// 開いたままでも、残り時間・期限経過・期日前の色を今の時刻に合わせる
let shown = nowText();
setInterval(() => {
  reloadIfReady();
  remind(); // 同期が長引いている時や、他の画面を閉じた後は、ここで知らせる
  if (nowText() === shown) return;
  shown = nowText();
  render();
}, 10000);

showTab(localStorage.getItem('nokori.tab') === 'memo' ? 'memo' : 'schedule');
store.init(render, askUpdate, askNew);
if (auth.isConfigured()) auth.prepare().catch(() => {}); // 失敗は押した時に知らせる
else notice('Googleとの連携が未設定です。「設定」から連携すると、クラウドに保存して他の端末でも使えます。');
render();
store.sync();
connectAtStart();

openFromLink();

if (sessionStorage.getItem('nokori.updated')) {
  sessionStorage.removeItem('nokori.updated');
  if (auth.isConfigured()) notice('アプリを新しい版に更新しました。');
}
watchVersion().catch(console.error);
