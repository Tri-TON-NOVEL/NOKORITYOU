// Google ドライブのアプリ専用領域（appDataFolder）の読み書き
const API = 'https://www.googleapis.com/drive/v3';
const UPLOAD = 'https://www.googleapis.com/upload/drive/v3';
// ファイル名にユーザー名を入れる。登録前のデータは nokori-data.json
const fileName = (user) => (user ? `nokori-data-${user}.json` : 'nokori-data.json');
const FILE = /^nokori-data(?:-(.+))?\.json$/;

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

// 送信中に画面を閉じても送り切れるようにする（ブラウザの上限が 64KB）
const keepalive = (body) => new Blob([body]).size < 60000;

export async function getAccountEmail(token) {
  const r = await (await call(token, `${API}/about?fields=user(emailAddress)`)).json();
  return r.user.emailAddress;
}

/** 全ユーザーの保存ファイル [{ id, user }]。登録前のデータは user が空 */
export async function listFiles(token) {
  const q = new URLSearchParams({
    spaces: 'appDataFolder', q: "name contains 'nokori-data'", orderBy: 'createdTime', pageSize: '1000', fields: 'files(id,name)',
  });
  return (await (await call(token, `${API}/files?${q}`)).json()).files
    .map((f) => ({ id: f.id, name: FILE.exec(f.name) }))
    .filter((f) => f.name)
    .map((f) => ({ id: f.id, user: f.name[1] ?? '' }));
}

export const rename = (token, id, user) =>
  call(token, `${API}/files/${encodeURIComponent(id)}`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name: fileName(user) }),
  });

export const download = async (token, id) =>
  (await call(token, `${API}/files/${encodeURIComponent(id)}?alt=media`)).json();

export function update(token, id, data) {
  const body = JSON.stringify(data);
  return call(token, `${UPLOAD}/files/${encodeURIComponent(id)}?uploadType=media`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body, keepalive: keepalive(body),
  });
}

export function create(token, user, data) {
  const b = `nokori-${crypto.randomUUID()}`;
  const part = (x) => `--${b}\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n${JSON.stringify(x)}\r\n`;
  const body = `${part({ name: fileName(user), parents: ['appDataFolder'] })}${part(data)}--${b}--`;
  return call(token, `${UPLOAD}/files?uploadType=multipart`, {
    method: 'POST', headers: { 'Content-Type': `multipart/related; boundary=${b}` }, body, keepalive: keepalive(body),
  });
}

export const remove = (token, id) =>
  call(token, `${API}/files/${encodeURIComponent(id)}`, { method: 'DELETE' });
