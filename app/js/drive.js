// Google ドライブのアプリ専用領域（appDataFolder）の読み書き
const API = 'https://www.googleapis.com/drive/v3';
const UPLOAD = 'https://www.googleapis.com/upload/drive/v3';
const FILE = 'nokori-data.json';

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

export async function listFiles(token) {
  const q = new URLSearchParams({
    spaces: 'appDataFolder', q: `name='${FILE}'`, orderBy: 'createdTime', fields: 'files(id)',
  });
  return (await (await call(token, `${API}/files?${q}`)).json()).files.map((f) => f.id);
}

export const download = async (token, id) =>
  (await call(token, `${API}/files/${encodeURIComponent(id)}?alt=media`)).json();

export function update(token, id, data) {
  const body = JSON.stringify(data);
  return call(token, `${UPLOAD}/files/${encodeURIComponent(id)}?uploadType=media`, {
    method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body, keepalive: keepalive(body),
  });
}

export function create(token, data) {
  const b = `nokori-${crypto.randomUUID()}`;
  const part = (x) => `--${b}\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n${JSON.stringify(x)}\r\n`;
  const body = `${part({ name: FILE, parents: ['appDataFolder'] })}${part(data)}--${b}--`;
  return call(token, `${UPLOAD}/files?uploadType=multipart`, {
    method: 'POST', headers: { 'Content-Type': `multipart/related; boundary=${b}` }, body, keepalive: keepalive(body),
  });
}

export const remove = (token, id) =>
  call(token, `${API}/files/${encodeURIComponent(id)}`, { method: 'DELETE' });
