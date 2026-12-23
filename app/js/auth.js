// Google ログイン（ページ遷移方式）。ポップアップを使わないので、
// スマホやインストール済みアプリでも起動時に自動で再接続できる。
import { GOOGLE_CLIENT_ID } from '../config.js';

// アプリ専用の隠し領域だけを読み書きできる権限。通常のドライブのファイルには触れない
const SCOPE = 'https://www.googleapis.com/auth/drive.appdata';
const K = { client: 'nokori.clientId', token: 'nokori.token', state: 'nokori.oauthState', email: 'nokori.email', tried: 'nokori.silentTried' };

/** 設定画面で登録したIDを優先し、なければ config.js の値を使う */
export const getClientId = () => localStorage.getItem(K.client) || GOOGLE_CLIENT_ID.trim();
export const isConfigured = () => getClientId() !== '';
export const redirectUri = () => new URL('./', location.href).href.split(/[?#]/)[0];

export function setClientId(id) {
  if (id === getClientId()) return;
  localStorage.setItem(K.client, id);
  localStorage.removeItem(K.token); // 前のIDで得た許可は使えない
}
export const getEmail = () => localStorage.getItem(K.email);
export const setEmail = (v) => localStorage.setItem(K.email, v);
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
}

/** Google から戻ってきた直後の処理。{ ok } / { error } / null（通常の起動） */
export function handleRedirect() {
  const p = new URLSearchParams(location.hash.slice(1));
  if (!p.has('state')) return null;
  history.replaceState(null, '', location.pathname + location.search);
  const expected = localStorage.getItem(K.state);
  localStorage.removeItem(K.state);
  if (!expected || p.get('state') !== expected) return { error: 'state_mismatch' };
  if (p.has('error')) return { error: p.get('error') };
  if (!(p.get('scope') || '').split(' ').includes(SCOPE)) return { error: 'scope_denied' };
  localStorage.setItem(K.token, JSON.stringify({
    value: p.get('access_token'),
    expiresAt: Date.now() + Number(p.get('expires_in')) * 1000,
  }));
  sessionStorage.removeItem(K.tried);
  return { ok: true };
}

function go(prompt) {
  const state = crypto.randomUUID();
  localStorage.setItem(K.state, state);
  const q = new URLSearchParams({
    client_id: getClientId(),
    redirect_uri: redirectUri(),
    response_type: 'token',
    scope: SCOPE,
    state,
    prompt,
  });
  if (prompt === 'none' && getEmail()) q.set('login_hint', getEmail());
  location.replace(`https://accounts.google.com/o/oauth2/v2/auth?${q}`);
}

export const login = () => go('select_account');

/** 画面操作なしの再接続。失敗時に繰り返さないよう、成功するまで1回だけ試す */
export function trySilentLogin() {
  if (!isConfigured() || !getEmail() || sessionStorage.getItem(K.tried)) return false;
  sessionStorage.setItem(K.tried, '1');
  go('none');
  return true;
}
