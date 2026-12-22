/* Service worker: makes the shop installable and shows a friendly page when the phone is offline.
 *
 * What it does:
 *   - Pages (navigations) always come from the network. They hold personal data (cart, orders, chat), so they are NEVER stored.
 *     If the network is down, the visitor sees /offline.html instead of the browser's error page.
 *   - Fixed files (CSS, JavaScript, icons) and product photos are served from a small cache and refreshed in the background.
 *   - Everything else (forms, POST, live chat, payments, other sites) goes straight to the network, untouched.
 *   - Push notifications: the server sends a small JSON {title, body, url, tag} (encrypted, so the push service cannot read it); the
 *     worker shows it even when the shop is closed, and a tap opens the page. The address is checked: it must be a page of this shop.
 * Change CACHE_VERSION to throw away the old cache.
 */
const CACHE_VERSION = 'v1';
const STATIC_CACHE = 'os-static-' + CACHE_VERSION;
const PHOTO_CACHE = 'os-photos-' + CACHE_VERSION;
const MAX_PHOTOS = 80;
const OFFLINE_URL = '/offline.html';
const PRECACHE = [OFFLINE_URL, '/img/icon-192.png', '/favicon.ico'];

self.addEventListener('install', event => {
    event.waitUntil(caches.open(STATIC_CACHE).then(c => c.addAll(PRECACHE)).then(() => self.skipWaiting()));
});

self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        const keep = [STATIC_CACHE, PHOTO_CACHE];
        for (const key of await caches.keys()) if (key.startsWith('os-') && !keep.includes(key)) await caches.delete(key);
        await self.clients.claim();
    })());
});

const isStatic = path => /^\/(lib|css|js|img)\//.test(path) || path === '/favicon.ico';
const isPhoto = path => path.startsWith('/uploads/') && /\.(jpe?g|png|webp|gif)$/i.test(path);

async function trim(cacheName, max) {
    const cache = await caches.open(cacheName);
    const keys = await cache.keys();
    for (let i = 0; i < keys.length - max; i++) await cache.delete(keys[i]);   // oldest first
}

// Show the cached copy at once and refresh it in the background.
async function staleWhileRevalidate(request, cacheName, max) {
    const cache = await caches.open(cacheName);
    const cached = await cache.match(request);
    const refresh = fetch(request).then(response => {
        if (response && response.status === 200 && response.type === 'basic') {
            cache.put(request, response.clone()).then(() => max && trim(cacheName, max));
        }
        return response;
    }).catch(() => null);
    return cached || (await refresh) || Response.error();
}

// ---------------------------------------------------------------------------------------------- push notifications

// Only an address on THIS shop is followed. Anything else (another site, a javascript: address) becomes the home page.
function safePushUrl(raw) {
    try {
        const u = new URL(String(raw || '/'), self.location.origin);
        return u.origin === self.location.origin ? u.pathname + u.search + u.hash : '/';
    } catch (e) { return '/'; }
}

function readPush(event) {
    let data = {};
    try { data = event.data ? event.data.json() : {}; }
    catch (e) { data = { body: event.data ? event.data.text() : '' }; }          // not JSON: show it as plain text
    if (!data || typeof data !== 'object') data = {};
    return {
        title: String(data.title || 'Notification').slice(0, 100),
        body: String(data.body || '').slice(0, 200),
        url: safePushUrl(data.url),
        tag: data.tag ? String(data.tag).slice(0, 60) : undefined
    };
}

self.addEventListener('push', event => {
    const n = readPush(event);
    // Always shown, even when the shop is open: Safari on iPhone cancels the subscription of a site that receives a push and shows nothing.
    event.waitUntil(self.registration.showNotification(n.title, {
        body: n.body, icon: '/img/icon-192.png', badge: '/img/icon-192.png', tag: n.tag, renotify: !!n.tag, data: { url: n.url }
    }));
});

self.addEventListener('notificationclick', event => {
    event.notification.close();
    const url = safePushUrl(event.notification.data && event.notification.data.url);
    event.waitUntil((async () => {
        const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
        for (const w of windows) {                                               // use a window that is already open
            try { await w.focus(); if ('navigate' in w) await w.navigate(url); return; } catch (e) { /* try the next one, or open a new window */ }
        }
        await self.clients.openWindow(url);
    })());
});

self.addEventListener('fetch', event => {
    const request = event.request;
    if (request.method !== 'GET') return;
    const url = new URL(request.url);
    if (url.origin !== self.location.origin) return;
    if (request.headers.has('range')) return;                       // videos and voice messages

    if (request.mode === 'navigate') {
        event.respondWith(fetch(request).catch(async () => (await caches.match(OFFLINE_URL)) || Response.error()));
        return;
    }
    if (isStatic(url.pathname)) { event.respondWith(staleWhileRevalidate(request, STATIC_CACHE)); return; }
    if (isPhoto(url.pathname)) { event.respondWith(staleWhileRevalidate(request, PHOTO_CACHE, MAX_PHOTOS)); }
});
