// 端末内の控えと、クラウドとの同期
import { emptyData, merge, parseData, put, restoreChanges, sameData } from './model.js';
import * as auth from './auth.js';
import * as drive from './drive.js';
import * as vault from './vault.js';

const GUEST = 'guest';
const MAX_BACKUPS = 10; // Windows 版と同じ
const dataKey = (owner) => `nokori.data.${owner}`;
const dirtyKey = (owner) => `nokori.dirty.${owner}`;
const has = (owner) => localStorage.getItem(dataKey(owner)) !== null;
const dirty = (owner) => localStorage.getItem(dirtyKey(owner)) === '1';
/** 控えの持ち主。ユーザー名を登録する前の控えは、メールアドレスだけで表す */
const ownerOf = (email, user) => (user ? `${email}|${user}` : email);

// 前の版で切り替えた、他の人の控えを消す（未保存の変更があるものは残す）
for (const k of Object.keys(localStorage)) {
  const who = k.startsWith(dataKey('')) ? k.slice(dataKey('').length) : '';
  if (who.includes('|') && !who.endsWith(`|${auth.getUser()}`) && !dirty(who)) forget(who);
}

let owner = resolveOwner();
let data = load(owner);
let running = false;
let connecting = 0; // 自動の再接続を始めた時刻。していなければ 0
let unasked = false; // その再接続は、押した時ではなく起動時に始めた
let again = false;
let revision = 0;
let epoch = 0; // ユーザーを切り替えるたびに増える
let users = [];
let checked = false; // 起動してから、他の端末の更新を確かめたか
let held = false; // 「更新しない」を選んだ
let status = { kind: 'idle' };
let notify = () => {};
let confirmUpdate = async () => true;
let admin = null; // 初期化用の鍵（クラウドの控え）
let password = null; // 設定画面で入力され、まだ確かめていないパスワード
let confirmed = false; // 新しく登録してよいか確かめた
let confirmNew = async () => false;
let backedUp = null; // 最後にバックアップした内容の印。保存に失敗してやり直す時に、同じ内容を重ねない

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
/** 再接続の返事が来ないまま（画面が閉じられたなど）なら、1分で待つのをやめる */
const isConnecting = () => Date.now() - connecting < 60000;
export const isSyncing = () => running || isConnecting();

/** onChange: 再描画、onUpdate: 他の端末の更新を取り込むか尋ねる（件数を受け取り、真偽を返す）、
 *  onNew: その名前にまだパスワードがない時、新しく登録するか尋ねる（名前を受け取り、真偽を返す） */
export function init(onChange, onUpdate, onNew) {
  notify = onChange;
  confirmUpdate = onUpdate;
  confirmNew = onNew;
}

export function save(...items) {
  for (const item of items) data = put(data, item);
  revision += 1;
  localStorage.setItem(dirtyKey(owner), '1');
  persist();
  notify();
  sync();
  reconnect();
}

/** 前にログインした端末で許可が切れていたら、もう一度許可を受け取って保存する。
 *  ログイン画面は押した直後にしか開けないので、操作の処理の中から待たずに呼ぶ。だめなら「再接続」ボタンが残る。
 *  atStart: 起動時に、何も押されていないのに呼ぶ時。ブラウザーに止められて返事が来ないことがあるので、後で押された時の再接続を優先する */
export async function reconnect(atStart = false) {
  if (status.kind !== 'login' || !auth.getEmail() || (isConnecting() && !unasked)) return;
  const started = Date.now();
  connecting = started;
  unasked = atStart;
  try {
    await auth.login();
  } catch (e) {
    console.warn(e);
    return;
  } finally {
    if (connecting === started) connecting = 0;
  }
  sync();
}

/** ユーザー名とパスワードを登録・切り替える（パスワードが空なら、今の鍵のまま）。続けて sync を呼ぶ */
export function setUser(name, newPassword) {
  const change = name !== auth.getUser();
  if (!change && !newPassword) return;
  if (change && auth.getUser() && isDirty()) {
    throw new Error(`「${auth.getUser()}」に、クラウドへ未保存の変更があります。同期してから切り替えてください。`);
  }
  epoch += 1;
  password = newPassword || null;
  confirmed = false;
  if (!change) return;
  // 前の人の内容が、パスワードなしで見えないようにする
  if (auth.getUser()) forget(owner);
  auth.setKey(null);
  auth.setUser(name);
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
class PasswordRequired extends Error {}

/** 保存ファイルの中身を読む。読めない暗号のファイルが1つでもあれば、書き込まずに止める */
async function open(raws, user) {
  const datas = [];
  let head = null; // 使い続けるファイルの、鍵を包んだ部分
  let key = null;
  for (const raw of raws) {
    if (!vault.isEncrypted(raw)) {
      datas.push(parseData(raw));
      continue;
    }
    const k = password ? await vault.unlock(raw, password) : auth.getKey();
    const plain = k && await vault.decrypt(raw, k);
    if (!plain) throw new PasswordRequired(password ? `「${user}」のパスワードが違います` : 'パスワードを入力してください');
    datas.push(parseData(plain));
    if (!head) [head, key] = [raw, k];
  }
  if (user && !head) {
    if (!password) throw new PasswordRequired('パスワードを設定してください');
    key = vault.newKey();
    head = await vault.lock(key, password);
  }
  return { datas, head, key };
}

/** 初期化用の鍵。変わらないので、一度読んだら使い回す */
async function loadAdmin(token, id) {
  if (id !== admin?.fileId) admin = id ? { ...await drive.download(token, id), fileId: id } : null;
}

/** 上書きする前の保存データを残し、多すぎる分を古い方から消す。
 *  鍵を包んだ部分は残さない（パスワードを変えた後に、前のパスワードで開けないようにするため） */
async function backup(token, user, raw, list) {
  if (raw.iv === backedUp) return;
  // 時計の遅れた端末で作っても、必ず一番新しいものになる
  const time = Math.max(Date.now(), (list.at(-1)?.time ?? 0) + 1);
  await drive.createBackup(token, user, time, { version: 2, iv: raw.iv, data: raw.data });
  backedUp = raw.iv;
  for (const b of list.slice(0, Math.max(0, list.length + 1 - MAX_BACKUPS))) {
    await drive.remove(token, b.id).catch((e) => { if (e.status !== 404) throw e; }); // 他の端末が先に消した
  }
}

async function syncOnce(token) {
  const started = epoch;
  const user = auth.getUser();
  const email = await drive.getAccountEmail(token);
  const { files: all, backups, adminId } = await drive.listFiles(token);
  await loadAdmin(token, adminId);
  if (started !== epoch) { again = true; return; }

  const named = all.filter((f) => f.user);
  users = [...new Set(named.map((f) => f.user))].sort();
  if (!user && named.length) throw new UserRequired();
  // 最初に登録した人が、名前のないデータを引き継ぐ
  const first = Boolean(user) && !named.length;
  const files = all.filter((f) => f.user === (first ? '' : user));
  if (user && !password && !auth.getKey()) throw new PasswordRequired('パスワードを設定してください');

  const raws = [];
  for (const f of files) raws.push(await drive.download(token, f.id));
  const locked = raws.findIndex(vault.isEncrypted); // 今後使うファイル。なければ -1
  if (started !== epoch) { again = true; return; }
  if (password && !confirmed && locked < 0) {
    setStatus('confirm');
    const yes = await confirmNew(user);
    if (started !== epoch) { again = true; return; }
    confirmed = yes;
    if (!yes) {
      password = null;
      throw new PasswordRequired('パスワードを設定してください');
    }
    setStatus('syncing');
    again = true; // 確かめている間に他の端末が登録したかもしれないので、読み直す
    return;
  }
  const { datas: remotes, head, key } = await open(raws, user).catch((e) => {
    if (e instanceof PasswordRequired && started === epoch) password = null;
    throw e;
  });
  if (started !== epoch) { again = true; return; }
  if (first) for (const f of files) await drive.rename(token, f.id, user);
  if (started !== epoch) { again = true; return; }
  const settle = () => {
    if (started !== epoch) return;
    if (user) auth.setKey(key);
    password = null;
  };
  if (locked >= 0) settle(); // 新しいパスワードは、クラウドに書けてから確定する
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

  // 暗号化していないファイルは、上書きすると前の版に中身が残るので、新しく作ってから消す
  const keep = user ? locked : 0;
  // 初期化アプリで付け直せるように、データの鍵を初期化用の鍵でも包んでおく
  const wrap = Boolean(user && admin) && head.admin?.id !== admin.id;
  const body = async () => (user ? vault.encrypt(wrap ? { ...head, admin: await vault.wrapForAdmin(admin, key) } : head, key, merged) : merged);
  if (!files[keep]) {
    await drive.create(token, user, await body());
    settle();
  } else if (wrap || !sameData(merged, remotes[keep])) {
    if (user && !sameData(merged, remotes[keep])) await backup(token, user, raws[keep], backups.filter((b) => b.user === user));
    await drive.update(token, files[keep].id, await body());
  }
  // 2台で同時に初回保存すると2つできるため、統合し終えた余分も片付ける
  for (const f of files) if (f !== files[keep]) await drive.remove(token, f.id);

  // 初期化用の鍵がなければ作る。以前の版の管理者の鍵は、その人の端末で今の形に直す（データが作り直されていて直せなければ、作り直す）
  if (user && (!admin || admin.user === user)) {
    const next = admin && await vault.adoptAdmin(admin, key);
    if (next) await drive.update(token, admin.fileId, next);
    else {
      await drive.createAdmin(token, await vault.newAdmin());
      if (admin) await drive.remove(token, admin.fileId);
    }
    admin = null; // 次の同期で読む
    again = true;
  }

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
    if (e instanceof PasswordRequired) return setStatus('password', e.message);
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

/** 自分のバックアップ [{ time, items }]。新しい順。今の鍵で開けないものは除く */
export async function listBackups() {
  const token = auth.getToken();
  const [user, key] = [auth.getUser(), auth.getKey()];
  if (!user || !key || !token) throw new Error('Googleにログインしてから、もう一度お試しください。');
  try {
    const { backups } = await drive.listFiles(token);
    const all = await Promise.all(backups.filter((b) => b.user === user).map(async ({ id, time }) => {
      const raw = await drive.download(token, id).catch((e) => { if (e.status !== 404) throw e; });
      const plain = raw && await vault.decrypt(raw, key);
      return plain && { time, items: parseData(plain).items };
    }));
    return all.filter(Boolean).reverse();
  } catch (e) {
    console.error(e);
    throw new Error('バックアップを読み込めませんでした。しばらくしてから、もう一度お試しください。');
  }
}

/** バックアップの内容に戻す。戻す前の内容も、保存する時にバックアップに残る */
export function restore(items) {
  if (isDirty() || held) throw new Error('クラウドと同期が終わっていません。同期してから、もう一度お試しください。');
  save(...restoreChanges(data.items, items));
}

/** 自分のパスワードを変える。今使っている端末は、そのまま使える */
export async function changePassword(newPassword) {
  if (running) throw new Error('同期中です。少し待ってから、もう一度お試しください。');
  const token = auth.getToken();
  if (!token) throw new Error('Googleに再接続してから、もう一度お試しください。');
  running = true;
  setStatus('syncing');
  try {
    const { files } = await drive.listFiles(token);
    const key = auth.getKey();
    for (const f of files.filter((x) => x.user === auth.getUser())) {
      const raw = await drive.download(token, f.id);
      if (!vault.isEncrypted(raw)) continue;
      if (!await vault.decrypt(raw, key)) throw new Error('先に、今のパスワードを入力して同期してください。');
      await drive.update(token, f.id, { ...raw, ...await vault.lock(key, newPassword) });
    }
  } catch (e) {
    if (e.status || e instanceof TypeError) throw new Error('保存できませんでした。しばらくしてから、もう一度お試しください。');
    throw e;
  } finally {
    running = false;
    setStatus('idle');
    sync();
  }
}

/** この端末からログアウトし、端末内の控えも消す（クラウドのデータは残る） */
export function logout() {
  for (const k of Object.keys(localStorage)) if (k.startsWith(dataKey('')) || k.startsWith(dirtyKey(''))) localStorage.removeItem(k);
  auth.forgetAccount();
  owner = GUEST;
  data = load(GUEST);
  users = [];
  admin = null;
  held = false;
  password = null;
  epoch += 1;
  setStatus('login');
}
