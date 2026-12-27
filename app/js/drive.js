// Google ドライブのアプリ専用領域（appDataFolder）の読み書き
const API = 'https://www.googleapis.com/drive/v3';
const UPLOAD = 'https://www.googleapis.com/upload/drive/v3';
// ファイル名にユーザー名を入れる。登録前のデータは nokori-data.json
const fileName = (user) => (user ? `nokori-data-${user}.json` : 'nokori-data.json');
const FILE = /^nokori-data(?:-(.+))?\.json$/;
const ADMIN = 'nokori-admin.json'; // 初期化用の鍵（vault.js の newAdmin）
// 上書きする前の保存データ。以前の版が保存データと読み違えないよう、nokori-data とは違う名前にする
const BACKUP = /^nokori-backup-(\d+)-(.+)\.json$/;

export class DriveError extends Error {
  constructor(status, detail) {
    super(`Google Drive ${status}: ${detail}`);
    this.status = status;
  }
}

async function call(token, url, init = {}) {
  const res = await fetch(url, {
    cache: 'no-store',
    ...init,
    headers: { ...init.headers, Authorization: `Bearer ${token}` },
  });
  if (!res.ok) throw new DriveError(res.status, (await res.text()).slice(0, 300));
  return res;
}

/** 応答の中身を使わない通信。読み切らないと keepalive の枠が戻らず、保存を重ねるうちに送れなくなる */
const send = async (...args) => { await (await call(...args)).text(); };

// 送信中に画面を閉じても送り切れるようにする（ブラウザの上限が、送信中の合計で 64KB）
const keepalive = (body) => new Blob([body]).size < 60000;

export async function getAccountEmail(token) {
  const r = await (await call(token, `${API}/about?fields=user(emailAddress)`)).json();
  return r.user.emailAddress;
}

/** 全ユーザーの保存ファイル [{ id, user }] とバックアップ [{ id, user, time }]（古い順）、初期化用の鍵のファイルID。
 *  登録前のデータは user が空 */
export async function listFiles(token) {
  const q = new URLSearchParams({
    spaces: 'appDataFolder', q: "name contains 'nokori-'", orderBy: 'createdTime', pageSize: '1000', fields: 'files(id,name)',
  });
  const { files } = await (await call(token, `${API}/files?${q}`)).json();
  return {
    files: files.map((f) => ({ id: f.id, name: FILE.exec(f.name) }))
      .filter((f) => f.name)
      .map((f) => ({ id: f.id, user: f.name[1] ?? '' })),
    backups: files.map((f) => ({ id: f.id, name: BACKUP.exec(f.name) }))
      .filter((f) => f.name)
      .map((f) => ({ id: f.id, user: f.name[2], time: Number(f.name[1]) }))
      .sort((a, b) => a.time - b.time),
    adminId: files.find((f) => f.name === ADMIN)?.id,
  };
}

export const rename = (token, id, user) =>
  send(token, `${API}/files/${encodeURIComponent(id)}`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name: fileName(user) }),
  });

export const download = async (token, id) =>
  (await call(token, `${API}/files/${encodeURIComponent(id)}?alt=media`)).json();

export function update(token, id, data) {
  const body = JSON.stringify(data);
  return send(token, `${UPLOAD}/files/${encodeURIComponent(id)}?uploadType=media`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body, keepalive: keepalive(body),
  });
}

export const create = (token, user, data) => createFile(token, fileName(user), data);
export const createAdmin = (token, data) => createFile(token, ADMIN, data);
export const createBackup = (token, user, time, data) => createFile(token, `nokori-backup-${time}-${user}.json`, data);

function createFile(token, name, data) {
  const b = `nokori-${crypto.randomUUID()}`;
  const part = (x) => `--${b}\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n${JSON.stringify(x)}\r\n`;
  const body = `${part({ name, parents: ['appDataFolder'] })}${part(data)}--${b}--`;
  return send(token, `${UPLOAD}/files?uploadType=multipart`, {
    method: 'POST', headers: { 'Content-Type': `multipart/related; boundary=${b}` }, body, keepalive: keepalive(body),
  });
}

export const remove = (token, id) =>
  send(token, `${API}/files/${encodeURIComponent(id)}`, { method: 'DELETE' });
