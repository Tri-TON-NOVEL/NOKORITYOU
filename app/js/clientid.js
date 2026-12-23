// クライアントIDの入力内容を確かめる。{ id } または { error } を返す
export function parseClientId(input) {
  let s = String(input).trim();
  const link = s.match(/#client=([^&\s]+)/); // 「他の端末用のリンク」をそのまま貼り付けた場合
  if (link) {
    try { s = decodeURIComponent(link[1]); } catch { s = ''; }
  }
  s = s.replace(/^['"「]+|['"」]+$/g, '').replace(/^https?:\/\//, '').trim();
  if (!s) return { error: 'クライアントIDを入力してください。' };
  if (s.startsWith('GOCSPX-')) return { error: 'これはクライアント シークレットです。Web版では使わないので、「クライアント ID」のほうを貼り付けてください。' };
  if (!/^\d+-[a-z0-9]+\.apps\.googleusercontent\.com$/i.test(s)) {
    return { error: 'クライアントIDの形ではないようです。「.apps.googleusercontent.com」で終わる文字列を貼り付けてください。' };
  }
  return { id: s };
}
