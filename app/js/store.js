// 端末内の控えと、クラウドとの同期
import { emptyData, merge, parseData, put, sameData } from './model.js';
import * as auth from './auth.js';
import * as drive from './drive.js';

const GUEST = 'guest';
const dataKey = (owner) => `nokori.data.${owner}`;
const dirtyKey = (owner) => `nokori.dirty.${owner}`;

let owner = auth.getEmail() || GUEST;
let data = load(owner);
let running = false;
let again = false;
let revision = 0;
let status = { kind: 'idle' };
let notify = () => {};
let canLeave = () => true;

function load(who) {
  try {
    const raw = localStorage.getItem(dataKey(who));
    return raw ? parseData(JSON.parse(raw)) : emptyData();
  } catch {
    return emptyData();
  }
}

const persist = () => localStorage.setItem(dataKey(owner), JSON.stringify(data));

function setStatus(kind, detail) {
  status = { kind, detail, at: Date.now() };
  notify();
}

export const getData = () => data;
export const getStatus = () => status;
export const isDirty = () => localStorage.getItem(dirtyKey(owner)) === '1';
export const isSyncing = () => running;

/** onChange: 再描画 / mayLeave: 再接続のためにページを離れてよいか（入力中は false） */
export function init({ onChange, mayLeave }) {
  notify = onChange;
  canLeave = mayLeave;
}

export function save(...items) {
  for (const item of items) data = put(data, item);
  revision += 1;
  localStorage.setItem(dirtyKey(owner), '1');
  persist();
  notify();
  sync();
}

function needLogin() {
  if (!canLeave()) return setStatus('login'); // 入力中の内容を失わないよう、閉じた後に再試行する
  if (auth.trySilentLogin()) return setStatus('syncing');
  return setStatus('login');
}

/** ログインしたアカウントの控えに切り替える。ログイン前に書いた内容は引き継ぐ */
function switchOwner(email) {
  if (email === owner) return;
  const carried = owner === GUEST ? data : emptyData();
  if (owner === GUEST) {
    localStorage.removeItem(dataKey(GUEST));
    localStorage.removeItem(dirtyKey(GUEST));
  }
  owner = email;
  data = merge([load(owner), carried]);
  if (carried.items.length) localStorage.setItem(dirtyKey(owner), '1');
  persist();
}

async function syncOnce(token) {
  const email = await drive.getAccountEmail(token);
  auth.setEmail(email);
  switchOwner(email);

  const ids = await drive.listFiles(token);
  const remotes = [];
  for (const id of ids) remotes.push(parseData(await drive.download(token, id)));

  // 読み込み中に編集されていても、ここで最新の手元データと統合するので失われない
  const merged = merge([data, ...remotes]);
  const sent = revision;
  data = merged;
  persist();
  notify();

  if (!ids.length) await drive.create(token, merged);
  else if (!sameData(merged, remotes[0])) await drive.update(token, ids[0], merged);
  // 2台で同時に初回保存すると2つできるため、統合し終えた余分を片付ける
  for (const id of ids.slice(1)) await drive.remove(token, id);

  if (sent === revision) localStorage.removeItem(dirtyKey(owner));
  else again = true;
}

export async function sync() {
  if (!auth.isConfigured()) return setStatus('unconfigured');
  if (running) {
    again = true;
    return undefined;
  }
  if (!auth.getToken() && !auth.getEmail()) return setStatus('login');
  running = true;
  setStatus('syncing');
  try {
    do {
      again = false;
      const token = auth.getToken();
      if (!token) {
        // オフライン時に Google へ遷移してエラー画面にならないよう、先に到達を確かめる
        await fetch('https://www.googleapis.com/drive/v3/about', { mode: 'no-cors', cache: 'no-store' });
        running = false;
        return needLogin();
      }
      await syncOnce(token);
    } while (again);
    running = false;
    return setStatus('saved');
  } catch (e) {
    running = false;
    console.error(e);
    if (e.status === 401) {
      auth.clearToken();
      return needLogin();
    }
    if (e instanceof TypeError) return setStatus('offline');
    return setStatus('error', e.status === 403
      ? 'Google Drive API が有効か確認してください'
      : 'しばらくしてから再試行してください');
  }
}

/** この端末からログアウトし、端末内の控えも消す（クラウドのデータは残る） */
export function logout() {
  localStorage.removeItem(dataKey(owner));
  localStorage.removeItem(dirtyKey(owner));
  auth.forgetAccount();
  owner = GUEST;
  data = load(GUEST);
  setStatus('login');
}
