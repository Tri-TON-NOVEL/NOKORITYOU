// 端末内の控えと、クラウドとの同期
import { emptyData, merge, parseData, put, sameData } from './model.js';
import * as auth from './auth.js';
import * as drive from './drive.js';

const GUEST = 'guest';
const dataKey = (owner) => `nokori.data.${owner}`;
const dirtyKey = (owner) => `nokori.dirty.${owner}`;
const has = (owner) => localStorage.getItem(dataKey(owner)) !== null;
const dirty = (owner) => localStorage.getItem(dirtyKey(owner)) === '1';
/** 控えの持ち主。ユーザー名を登録する前の控えは、メールアドレスだけで表す */
const ownerOf = (email, user) => (user ? `${email}|${user}` : email);

let owner = resolveOwner();
let data = load(owner);
let running = false;
let again = false;
let revision = 0;
let epoch = 0; // ユーザーを切り替えるたびに増える
let users = [];
let checked = false; // 起動してから、他の端末の更新を確かめたか
let held = false; // 「更新しない」を選んだ
let status = { kind: 'idle' };
let notify = () => {};
let confirmUpdate = async () => true;

function resolveOwner() {
  const email = auth.getEmail();
  if (!email) return GUEST;
  // 登録した名前でまだ同期していない間は、登録前の控えを使う（次の同期で引き継ぐ）
  const named = ownerOf(email, auth.getUser());
  return has(named) ? named : email;
}

function load(who) {
  try {
    const raw = localStorage.getItem(dataKey(who));
    return raw ? parseData(JSON.parse(raw)) : emptyData();
  } catch {
    return emptyData();
  }
}

function forget(who) {
  localStorage.removeItem(dataKey(who));
  localStorage.removeItem(dirtyKey(who));
}

const persist = () => localStorage.setItem(dataKey(owner), JSON.stringify(data));

function setStatus(kind, detail) {
  status = { kind, detail, at: Date.now() };
  notify();
}

export const getData = () => data;
export const getStatus = () => status;
/** クラウドに保存データのあるユーザー名 */
export const getUsers = () => users;
export const isDirty = () => dirty(owner);
/** この端末で使った全員のうち、未保存の変更が残っている人がいるか */
export const hasUnsaved = () => Object.keys(localStorage).some((k) => k.startsWith(dirtyKey('')));
export const isSyncing = () => running;

/** onChange: 再描画、onUpdate: 他の端末の更新を取り込むか尋ねる（件数を受け取り、真偽を返す） */
export function init(onChange, onUpdate) {
  notify = onChange;
  confirmUpdate = onUpdate;
}

export function save(...items) {
  for (const item of items) data = put(data, item);
  revision += 1;
  localStorage.setItem(dirtyKey(owner), '1');
  persist();
  notify();
  sync();
}

/** ユーザー名を登録・切り替える。続けて sync を呼ぶ */
export function setUser(name) {
  if (name === auth.getUser()) return;
  auth.setUser(name);
  epoch += 1;
  owner = resolveOwner();
  data = load(owner);
  held = false;
  notify();
}

/** 「更新しない」を選んだ後で、やはり取り込む */
export function adopt() {
  held = false;
  sync();
}

/** ログインした人の控えに切り替える。ログイン前や、名前の登録前に書いた内容は引き継ぐ */
function switchOwner(email, user, first) {
  const target = ownerOf(email, user);
  const old = Boolean(user) && has(email); // 名前の登録前の控え
  if (owner === target && !old) return;
  const carried = [];
  if (owner === GUEST) carried.push(data);
  // 他の人が先に登録していれば、登録前のデータはその人のもの。未保存の変更だけは失わないように引き継ぐ
  if (old && (first || dirty(email))) carried.push(load(email));
  data = merge([load(target), ...carried]);
  if (carried.some((x) => x.items.length)) localStorage.setItem(dirtyKey(target), '1');
  if (owner === GUEST) forget(GUEST);
  owner = target;
  persist();
  if (old) forget(email);
  checked = true; // 初めて開く人のデータなので、尋ねずに取り込む
}

/** 取り込むと、この端末で変わる項目の数 */
function countUpdates(merged) {
  const mine = new Map(merge([data]).items.map((x) => [x.id, JSON.stringify(x)]));
  return merged.items.filter((x) => (mine.has(x.id) ? mine.get(x.id) !== JSON.stringify(x) : !x.deleted)).length;
}

class UserRequired extends Error {}

async function syncOnce(token) {
  const started = epoch;
  const user = auth.getUser();
  const email = await drive.getAccountEmail(token);
  const all = await drive.listFiles(token);
  if (started !== epoch) { again = true; return; }

  const named = all.filter((f) => f.user);
  users = [...new Set(named.map((f) => f.user))].sort();
  if (!user && named.length) throw new UserRequired();
  // 最初に登録した人が、名前のないデータを引き継ぐ
  const first = Boolean(user) && !named.length;
  const files = all.filter((f) => f.user === (first ? '' : user));
  if (first) for (const f of files) await drive.rename(token, f.id, user);

  const remotes = [];
  for (const f of files) remotes.push(parseData(await drive.download(token, f.id)));
  if (started !== epoch) { again = true; return; }
  auth.setEmail(email);
  switchOwner(email, user, first);

  // 読み込み中に編集されていても、ここで最新の手元データと統合するので失われない
  const merged = merge([data, ...remotes]);
  if (!checked) {
    checked = true;
    const count = data.items.length ? countUpdates(merged) : 0;
    if (count) {
      setStatus('ask');
      held = !await confirmUpdate(count);
      setStatus('syncing');
      again = true; // 尋ねている間にも変わりうるので、読み直してから続ける
      return;
    }
  }
  const sent = revision;
  // 「更新しない」の間は、画面は変えずに、手元の変更だけをクラウドへ足す
  if (held && !countUpdates(merged)) held = false;
  if (!held) {
    data = merged;
    persist();
    notify();
  }

  if (!files.length) await drive.create(token, user, merged);
  else if (!sameData(merged, remotes[0])) await drive.update(token, files[0].id, merged);
  // 2台で同時に初回保存すると2つできるため、統合し終えた余分を片付ける
  for (const f of files.slice(1)) await drive.remove(token, f.id);

  if (sent === revision && started === epoch) localStorage.removeItem(dirtyKey(owner));
  else again = true;
}

export async function sync() {
  if (!auth.isConfigured()) return setStatus('unconfigured');
  if (running) {
    again = true;
    return undefined;
  }
  if (!auth.getToken()) return setStatus(navigator.onLine ? 'login' : 'offline');
  running = true;
  setStatus('syncing');
  try {
    do {
      again = false;
      const token = auth.getToken();
      if (!token) {
        running = false;
        return setStatus('login');
      }
      await syncOnce(token);
    } while (again);
    running = false;
    return setStatus(held ? 'held' : 'saved');
  } catch (e) {
    running = false;
    if (e instanceof UserRequired) return setStatus('user');
    console.error(e);
    if (e.status === 401) {
      auth.clearToken();
      return setStatus('login');
    }
    if (e instanceof TypeError) return setStatus('offline');
    return setStatus('error', e.status === 403
      ? 'Google Drive API が有効か確認してください'
      : 'しばらくしてから再試行してください');
  }
}

/** この端末からログアウトし、端末内の控えも消す（クラウドのデータは残る） */
export function logout() {
  for (const k of Object.keys(localStorage)) if (k.startsWith(dataKey('')) || k.startsWith(dirtyKey(''))) localStorage.removeItem(k);
  auth.forgetAccount();
  owner = GUEST;
  data = load(GUEST);
  users = [];
  held = false;
  setStatus('login');
}
