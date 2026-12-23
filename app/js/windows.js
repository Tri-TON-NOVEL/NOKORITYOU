// Windows アプリのログイン。このページでログインし、結果を同じ PC のアプリ（固定の宛先）へ渡す。
import { getEmail, prepare, requestToken } from './auth.js';
import { parseClientId } from './clientid.js';

const APP = 'http://localhost:53178/';
const p = new URLSearchParams(location.hash.slice(1));
history.replaceState(null, '', location.pathname);
const { id } = parseClientId(p.get('client') || '');
const state = p.get('state');
const button = document.getElementById('login');
const message = document.getElementById('message');

if (!id || !state) {
  button.hidden = true;
  message.textContent = 'このページは、Windows版のこり帳の「Googleでログイン」から開いてください。';
} else {
  prepare().catch(() => {}); // 失敗は押した時に知らせる
  button.addEventListener('click', async () => {
    button.disabled = true;
    message.textContent = '';
    try {
      const r = await requestToken(id, getEmail());
      location.replace(`${APP}#${new URLSearchParams({ access_token: r.access_token, expires_in: r.expires_in, scope: r.scope, state })}`);
    } catch (e) {
      message.textContent = e.message;
      button.disabled = false;
    }
  });
}
