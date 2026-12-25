// クラウドの保存データの暗号化。形式は Windows 版（Core/Vault.cs）と同じにする。
//
// 保存データは、人ごとに1つの「データの鍵」で暗号化する（AES-256-GCM）。データの鍵は2通りに包んでファイルに添える。
//   - 本人のパスワードから作った鍵（PBKDF2）で包んだもの
//   - 管理者の公開鍵（RSA-OAEP）で包んだもの。管理者がパスワードを初期化する時だけ使う
// パスワードの変更や初期化では包み直すだけなので、データの鍵を持っている端末はそのまま使える。
// 管理者の秘密鍵は、管理者のデータの鍵で暗号化して nokori-admin.json に置く。
const ITERATIONS = 600000;
const RSA = { name: 'RSA-OAEP', hash: 'SHA-256' };

const toBase64 = (bytes) => btoa(Array.from(new Uint8Array(bytes), (b) => String.fromCharCode(b)).join(''));
const fromBase64 = (s) => Uint8Array.from(atob(s), (c) => c.charCodeAt(0));
const random = (n) => crypto.getRandomValues(new Uint8Array(n));
const aes = (key) => crypto.subtle.importKey('raw', fromBase64(key), 'AES-GCM', false, ['encrypt', 'decrypt']);

async function seal(key, bytes) {
  const iv = random(12);
  return { iv: toBase64(iv), data: toBase64(await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, await aes(key), bytes)) };
}

/** 鍵が違えば null */
async function unseal(key, { iv, data }) {
  try {
    return await crypto.subtle.decrypt({ name: 'AES-GCM', iv: fromBase64(iv) }, await aes(key), fromBase64(data));
  } catch (e) {
    if (e.name === 'OperationError') return null;
    throw e;
  }
}

async function fromPassword(password, salt) {
  const base = await crypto.subtle.importKey('raw', new TextEncoder().encode(password.normalize('NFC')), 'PBKDF2', false, ['deriveBits']);
  return toBase64(await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt: fromBase64(salt), iterations: ITERATIONS }, base, 256));
}

export const newKey = () => toBase64(random(32));
export const isEncrypted = (raw) => raw?.version === 2;

/** データの鍵をパスワードで包む */
export async function lock(key, password) {
  const salt = toBase64(random(16));
  return { iterations: ITERATIONS, salt, key: await seal(await fromPassword(password, salt), fromBase64(key)) };
}

/** パスワードでデータの鍵を取り出す。違えば null */
export async function unlock(raw, password) {
  if (raw.iterations !== ITERATIONS) throw new Error('保存データの形式を読み取れません');
  const key = await unseal(await fromPassword(password, raw.salt), raw.key);
  return key && toBase64(key);
}

/** head: 鍵を包んだ部分（lock の結果と admin） */
export async function encrypt(head, key, data) {
  const { iterations, salt, key: wrapped, admin = null } = head;
  return { version: 2, iterations, salt, key: wrapped, admin, ...await seal(key, new TextEncoder().encode(JSON.stringify(data))) };
}

/** 鍵が違えば null */
export async function decrypt(raw, key) {
  const body = await unseal(key, raw);
  return body && JSON.parse(new TextDecoder().decode(body));
}

/** user を管理者にする */
export async function newAdmin(user, key) {
  const pair = await crypto.subtle.generateKey({ ...RSA, modulusLength: 3072, publicExponent: new Uint8Array([1, 0, 1]) }, true, ['encrypt', 'decrypt']);
  return {
    version: 1, id: crypto.randomUUID(), user,
    publicKey: toBase64(await crypto.subtle.exportKey('spki', pair.publicKey)),
    privateKey: await seal(key, await crypto.subtle.exportKey('pkcs8', pair.privateKey)),
  };
}

export async function wrapForAdmin(admin, key) {
  const pub = await crypto.subtle.importKey('spki', fromBase64(admin.publicKey), RSA, false, ['encrypt']);
  return { id: admin.id, data: toBase64(await crypto.subtle.encrypt({ name: 'RSA-OAEP' }, pub, fromBase64(key))) };
}

/** 管理者として、他の人のデータの鍵を取り出す。できなければ null */
export async function unwrapAsAdmin(admin, adminKey, raw) {
  const pkcs8 = raw.admin?.id === admin.id && await unseal(adminKey, admin.privateKey);
  if (!pkcs8) return null;
  const key = await crypto.subtle.importKey('pkcs8', pkcs8, RSA, false, ['decrypt']);
  return toBase64(await crypto.subtle.decrypt({ name: 'RSA-OAEP' }, key, fromBase64(raw.admin.data)));
}
