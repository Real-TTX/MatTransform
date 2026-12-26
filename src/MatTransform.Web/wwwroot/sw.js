/* The service worker of MatTransform, small on purpose: pages always come from the network and are never kept, because they show data of the person who is signed in.
   Without a network the offline page opens. Files with a version in their address (?v=) come from the cache first; an older version of the same file goes. */
const CACHE = 'mattransform-v1';
const SHELL = [
  '/offline.html',
  '/js/offline.js',
  '/css/mattransform.css',
  '/img/favicon.svg',
  '/_content/MatUi/css/matui.tokens.css',
  '/_content/MatUi/css/matui.base.css',
  '/_content/MatUi/css/matui.shell.css',
  '/_content/MatUi/css/matui.controls.css',
  '/_content/MatUi/css/matui.forms.css',
  '/_content/MatUi/css/matui.pickers.css',
  '/_content/MatUi/css/matui.lists.css',
  '/_content/MatUi/css/matui.dialogs.css',
  '/_content/MatUi/css/matui.layout.css',
  '/_content/MatUi/css/matui.apps.css',
  '/_content/MatUi/css/matui-razor.css',
];

self.addEventListener('install', event => event.waitUntil(caches.open(CACHE).then(cache => cache.addAll(SHELL)).then(() => self.skipWaiting())));

self.addEventListener('activate', event => event.waitUntil(caches.keys()
  .then(keys => Promise.all(keys.filter(key => key !== CACHE).map(key => caches.delete(key)))).then(() => self.clients.claim())));

async function versioned(request, url) {
  const cache = await caches.open(CACHE);
  const hit = await cache.match(request);
  if (hit) { return hit; }
  const answer = await fetch(request);
  if (answer.ok) {
    for (const key of await cache.keys()) {
      const kept = new URL(key.url);
      if (kept.pathname === url.pathname && kept.searchParams.has('v')) { await cache.delete(key); }
    }
    await cache.put(request, answer.clone());
  }
  return answer;
}

self.addEventListener('fetch', event => {
  const request = event.request;
  const url = new URL(request.url);
  if (request.method !== 'GET' || url.origin !== self.location.origin) { return; }
  if (request.mode === 'navigate') {
    event.respondWith(fetch(request).catch(() => caches.match('/offline.html')));
  } else if (url.searchParams.has('v') && /\.(css|js|svg|png)$/.test(url.pathname)) {
    event.respondWith(versioned(request, url));
  } else if (SHELL.includes(url.pathname)) {
    event.respondWith(fetch(request).catch(() => caches.match(url.pathname)));
  }
});
