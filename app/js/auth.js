// Google ログイン（Google 公式の部品を使うポップアップ方式）。
// Google Cloud 側は「承認済みの JavaScript 生成元」だけでよく、アプリごとの戻り先 URL の登録は要らない。
import { GOOGLE_CLIENT_ID } from '../config.js';

// アプリ専用の隠し領域だけを読み書きできる権限。通常のドライブのファイルには触れない
const SCOPE = 'https://www.googleapis.com/auth/drive.appdata';
const GSI = 'https://accounts.google.com/gsi/client';
const K = { client: 'nokori.clientId', token: 'nokori.token', email: 'nokori.email', user: 'nokori.user', key: 'nokori.key' };

/** 設定画面で登録したIDを優先し、なければ config.js の値を使う */
export const getClientId = () => localStorage.getItem(K.client) || GOOGLE_CLIENT_ID.trim();
export const isConfigured = () => getClientId() !== '';

export function setClientId(id) {
  if (id === getClientId()) return;
  localStorage.setItem(K.client, id);
  localStorage.removeItem(K.token); // 前のIDで得た許可は使えない
}
export const getEmail = () => localStorage.getItem(K.email);
export const setEmail = (v) => localStorage.setItem(K.email, v);
export const getUser = () => localStorage.getItem(K.user) ?? '';
export const setUser = (v) => localStorage.setItem(K.user, v);
/** データの鍵（vault.js）。この端末で一度パスワードを入力すれば、次からは聞かない */
export const getKey = () => localStorage.getItem(K.key);
export const setKey = (v) => (v ? localStorage.setItem(K.key, v) : localStorage.removeItem(K.key));
export const clearToken = () => localStorage.removeItem(K.token);

export function getToken() {
  try {
    const t = JSON.parse(localStorage.getItem(K.token));
    return t && t.expiresAt > Date.now() + 60000 ? t.value : null;
  } catch {
    return null;
  }
}

export function forgetAccount() {
  clearToken();
  localStorage.removeItem(K.email);
  localStorage.removeItem(K.user);
  setKey(null);
}

let loading = null;
/** Google の部品を読み込む。押した直後にログイン画面を出せるよう、起動時に呼んでおく */
export function prepare() {
  loading ??= new Promise((resolve, reject) => {
    const s = document.createElement('script');
    s.src = GSI;
    s.onload = resolve;
    s.onerror = () => {
      s.remove();
      loading = null; // 次に押した時に読み込み直す
      reject(new Error('Googleに接続できませんでした。ネット接続を確認して、もう一度お試しください。'));
    };
    document.head.append(s);
  });
  return loading;
}

const FAILED = {
  popup_failed_to_open: 'ログイン画面を開けませんでした。ブラウザーでポップアップを許可してください。',
  popup_closed: 'ログインが途中で閉じられました。もう一度お試しください。',
};

/** ログイン画面を出し、約1時間有効の許可を受け取る。ボタンを押した時に呼ぶ */
export async function requestToken(clientId, email) {
  if (!window.google?.accounts?.oauth2) await prepare();
  return new Promise((resolve, reject) => {
    window.google.accounts.oauth2.initTokenClient({
      client_id: clientId,
      scope: SCOPE,
      include_granted_scopes: false,
      callback(r) {
        if (r.error || !r.access_token) reject(new Error(`ログインできませんでした（${r.error || '応答なし'}）。`));
        else if (!(r.scope || '').split(' ').includes(SCOPE)) reject(new Error('保存の許可がオフになっています。もう一度ログインし、アプリデータへのアクセスを許可してください。'));
        else resolve(r);
      },
      error_callback: (e) => reject(new Error(FAILED[e?.type] || 'ログインできませんでした。もう一度お試しください。')),
    }).requestAccessToken(email ? { prompt: '', login_hint: email } : { prompt: 'select_account' });
  });
}

export async function login() {
  const r = await requestToken(getClientId(), getEmail());
  localStorage.setItem(K.token, JSON.stringify({ value: r.access_token, expiresAt: Date.now() + Number(r.expires_in) * 1000 }));
}
