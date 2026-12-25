// アプリ本体だけを控えておき、オフラインでも開けるようにする。
// 通信できる時は常に最新を取る。CACHE は公開のたびに変わり（.github/workflows/pages.yml）、開いている画面は新しい版に読み直される。
const CACHE = 'nokori-dev';
const FILES = ['./', 'windows.html', 'style.css', 'config.js', 'manifest.webmanifest', 'js/app.js', 'js/model.js', 'js/workdays.js', 
  'js/auth.js', 'js/windows.js', 'js/clientid.js', 'js/store.js', 'js/drive.js', 'js/vault.js', 'icons/icon-192.png', 'icons/icon-512.png'];

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(CACHE)
    .then((c) => c.addAll(FILES.map((f) => new Request(f, { cache: 'reload' }))))
    .then(() => self.skipWaiting()));
});
self.addEventListener('activate', (e) => {
  e.waitUntil(caches.keys()
    .then((ks) => Promise.all(ks.filter((k) => k.startsWith('nokori-') && k !== CACHE).map((k) => caches.delete(k))))
    .then(() => self.clients.claim()));
});
self.addEventListener('fetch', (e) => {
  const url = new URL(e.request.url);
  if (e.request.method !== 'GET' || url.origin !== location.origin) return;
  e.respondWith((async () => {
    const cache = await caches.open(CACHE);
    try {
      const res = await fetch(e.request, { cache: 'no-cache' });
      if (res.ok) await cache.put(e.request, res.clone());
      return res;
    } catch (err) {
      const hit = await cache.match(e.request) || (e.request.mode === 'navigate' && await cache.match('./'));
      if (hit) return hit;
      throw err;
    }
  })());
});
