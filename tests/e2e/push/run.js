// Browser check of push.js (the "Notifications on this device" card) and of sw.js receiving a real push message, in Chromium:
//   cd tests/e2e/push && node run.js        (needs the "playwright" package, as the other tests here; no database, no site)
// A push SERVICE (Google, Mozilla ...) is not reachable from a test, so the page checks use a faked pushManager; the service worker check delivers a message
// to the real sw.js through the browser's debugging protocol, which is what a push service would do.
const { chromium } = require('playwright'); const http = require('http'); const fs = require('fs'); const path = require('path');
const www = path.join(__dirname, '..', '..', '..', 'wwwroot');
const types = { '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.html': 'text/html', '.ico': 'image/x-icon' };
const t = { 'turn-on': 'Turn on notifications', 'turn-off': 'Turn off notifications', on: 'Notifications are on for this device.', off: 'Notifications are off for this device.',
  blocked: 'Notifications are blocked.', 'not-allowed': 'You did not allow notifications.', unsupported: 'This browser cannot show notifications.',
  'ios-home': 'On iPhone and iPad: add the shop to your Home Screen first.', disabled: 'Notifications are not available right now.', error: 'Something went wrong.', 'test-sent': 'Test sent.' };
const card = `<div class="card card-body js-push" data-config-url="/push/config" data-subscribe-url="/push/subscribe" data-unsubscribe-url="/push/unsubscribe" data-test-url="/push/test"
 ${Object.entries(t).map(([k, v]) => `data-t-${k}="${v}"`).join(' ')}><div class="js-push-status text-muted">…</div>
 <button type="button" class="js-push-toggle btn btn-primary">${t['turn-on']}</button><button type="button" class="js-push-test d-none">Send a test</button></div>`;
const page = () => `<!DOCTYPE html><html><head><meta charset="utf-8"><style>.d-none{display:none}</style></head><body><div class="js-af d-none"><input name="__RequestVerificationToken" value="TOKEN123"></div>${card}<script src="/js/push.js"></script></body></html>`;
const srv = http.createServer((q, r) => {
  const u = q.url.split('?')[0];
  if (u === '/page') { r.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' }); return r.end(page()); }
  const f = path.join(www, u);
  if (u.startsWith('/') && f.startsWith(www) && fs.existsSync(f) && fs.statSync(f).isFile()) { r.writeHead(200, { 'Content-Type': types[path.extname(f)] || 'application/octet-stream' }); r.end(fs.readFileSync(f)); } else { r.writeHead(404); r.end(); }
}).listen(8768);
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) process.exitCode = 1; };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const KEY = 'BEl62iUYgUivxIkv69yViEuiBIa-Ib9-SkvMeAtA3LFgDzkrxZJjSgSnfckjBJuBkr3qBUYIHBQFLXYp5Nksh8U';   // any 65-byte base64url value

// A fake browser push API, installed before the page's scripts run.
const fake = o => `(() => {
  const o = ${JSON.stringify(o)}; const log = (window.__log = []);
  let permission = o.permission, sub = o.subscribed ? mk() : null;
  function mk() { return { endpoint: 'https://fcm.googleapis.com/fcm/send/xyz', toJSON() { return { endpoint: this.endpoint, keys: { p256dh: 'P256', auth: 'AUTH' } }; }, getKey() { return new Uint8Array([1]).buffer; },
    unsubscribe: async () => { log.push('sub.unsubscribe'); sub = null; return true; } }; }
  if (o.supported) {
    window.PushManager = function () {};
    Object.defineProperty(window, 'Notification', { configurable: true, value: { get permission() { return permission; }, requestPermission: async () => { log.push('requestPermission'); permission = o.grant; return permission; } } });
    const reg = { pushManager: { getSubscription: async () => sub, subscribe: async opts => { log.push({ subscribe: { userVisibleOnly: opts.userVisibleOnly, keyLength: opts.applicationServerKey.length, firstByte: opts.applicationServerKey[0] } }); sub = mk(); return sub; } } };
    Object.defineProperty(navigator, 'serviceWorker', { configurable: true, value: { ready: Promise.resolve(reg), register: async () => reg } });
  } else { delete window.PushManager; }
})();`;

(async () => {
  // The full Chromium (not the stripped "headless shell") is needed: only it can be given the permission to show notifications.
  const b = await chromium.launch({ channel: 'chromium' }).catch(() => chromium.launch());
  async function open(o, { config = { enabled: true, publicKey: KEY }, subscribeStatus = 200, userAgent } = {}) {
    const ctx = await b.newContext({ userAgent }); const p = await ctx.newPage(); const errs = []; p.on('pageerror', e => errs.push(String(e)));
    const posts = [];
    await p.route('**/push/config', r => r.fulfill({ contentType: 'application/json', body: JSON.stringify(config) }));
    await p.route('**/push/subscribe', r => { posts.push({ url: 'subscribe', body: JSON.parse(r.request().postData() || '{}'), token: r.request().headers()['requestverificationtoken'] }); r.fulfill({ status: subscribeStatus, contentType: 'application/json', body: JSON.stringify({ ok: subscribeStatus === 200 }) }); });
    await p.route('**/push/unsubscribe', r => { posts.push({ url: 'unsubscribe', body: JSON.parse(r.request().postData() || '{}') }); r.fulfill({ contentType: 'application/json', body: '{"ok":true}' }); });
    await p.route('**/push/test', r => { posts.push({ url: 'test' }); r.fulfill({ contentType: 'application/json', body: '{"ok":true,"devices":1}' }); });
    await p.addInitScript(fake(o)); await p.goto('http://localhost:8768/page'); await sleep(400);
    return { p, ctx, errs, posts, text: () => p.textContent('.js-push-status'), button: () => p.textContent('.js-push-toggle'), log: () => p.evaluate(() => window.__log) };
  }

  // ---- not possible here
  { const a = await open({ supported: false }); ok((await a.text()) === t.unsupported && await a.p.isHidden('.js-push-toggle'), 'unsupported browser: says so and hides the button'); await a.ctx.close(); }
  { const a = await open({ supported: false }, { userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148' });
    ok((await a.text()) === t['ios-home'], 'iPhone in Safari (not added to the Home Screen): explains how to add it'); await a.ctx.close(); }
  { const a = await open({ supported: true, permission: 'default', grant: 'granted' }, { config: { enabled: false } }); ok((await a.text()) === t.disabled && await a.p.isHidden('.js-push-toggle'), 'switched off in the shop settings: says so'); await a.ctx.close(); }
  { const a = await open({ supported: true, permission: 'denied', grant: 'denied' }); ok((await a.text()) === t.blocked && await a.p.isHidden('.js-push-toggle'), 'permission blocked earlier: explains how to unblock'); await a.ctx.close(); }

  // ---- turning on
  { const a = await open({ supported: true, permission: 'default', grant: 'granted' });
    ok((await a.text()) === t.off && (await a.button()) === t['turn-on'], 'starts off with a "Turn on" button');
    await a.p.click('.js-push-toggle'); await sleep(500);
    ok((await a.text()) === t.on && (await a.button()) === t['turn-off'], 'after allowing: shows "on" and "Turn off"');
    const log = await a.log(); const sub = log.find(x => x.subscribe)?.subscribe;
    ok(log[0] === 'requestPermission' && sub && sub.userVisibleOnly === true && sub.keyLength === 65 && sub.firstByte === 4, 'it asks permission, then subscribes with the shop key (65 bytes, 0x04) and userVisibleOnly');
    const post = a.posts.find(x => x.url === 'subscribe');
    ok(post && post.body.endpoint === 'https://fcm.googleapis.com/fcm/send/xyz' && post.body.keys.p256dh === 'P256' && post.body.keys.auth === 'AUTH', 'the shop gets the endpoint and both keys');
    ok(post.token === 'TOKEN123', 'the anti-forgery token is sent');
    ok(!(await a.p.isHidden('.js-push-test')), 'the "test" button appears');
    await a.p.click('.js-push-test'); await sleep(300);
    ok(a.posts.some(x => x.url === 'test') && (await a.text()) === t['test-sent'], 'the test button asks the shop to send a test');
    ok(a.errs.length === 0, 'no JavaScript errors ' + a.errs.join('|')); await a.ctx.close(); }

  // ---- already on: remembered and refreshed; turning off
  { const a = await open({ supported: true, permission: 'granted', subscribed: true, grant: 'granted' });
    ok((await a.text()) === t.on && (await a.button()) === t['turn-off'], 'already subscribed: shows "on" straight away');
    ok(a.posts.some(x => x.url === 'subscribe'), 'it tells the shop again that the device is still there (and keeps the device list fresh)');
    a.posts.length = 0;
    await a.p.click('.js-push-toggle'); await sleep(400);
    ok(a.posts.some(x => x.url === 'unsubscribe' && x.body.endpoint === 'https://fcm.googleapis.com/fcm/send/xyz') && (await a.log()).includes('sub.unsubscribe'), 'turning off: the shop is told and the browser unsubscribes');
    ok((await a.text()) === t.off && (await a.button()) === t['turn-on'], '... and the card goes back to "off"'); await a.ctx.close(); }

  // ---- things that go wrong
  { const a = await open({ supported: true, permission: 'default', grant: 'default' });
    await a.p.click('.js-push-toggle'); await sleep(400);
    ok((await a.text()) === t['not-allowed'] && !(await a.log()).some(x => x.subscribe), 'the person closes the question: nothing is subscribed, a calm message'); await a.ctx.close(); }
  { const a = await open({ supported: true, permission: 'default', grant: 'denied' });
    await a.p.click('.js-push-toggle'); await sleep(400);
    ok((await a.text()) === t.blocked && await a.p.isHidden('.js-push-toggle'), 'the person says no: explains it is blocked'); await a.ctx.close(); }
  { const a = await open({ supported: true, permission: 'default', grant: 'granted' }, { subscribeStatus: 400 });
    await a.p.click('.js-push-toggle'); await sleep(500);
    ok((await a.text()) === t.error && (await a.log()).includes('sub.unsubscribe') && (await a.button()) === t['turn-on'], 'the shop refuses the device: error shown and the browser subscription is undone, so nothing is half on'); await a.ctx.close(); }

  // ---- the real service worker receives a real push message
  {
    const ctx = await b.newContext(); await ctx.grantPermissions(['notifications'], { origin: 'http://localhost:8768' });
    const p = await ctx.newPage(); const cdp = await ctx.newCDPSession(p);
    let registrationId = null;
    cdp.on('ServiceWorker.workerRegistrationUpdated', ev => { const r = ev.registrations.find(x => x.scopeURL.startsWith('http://localhost:8768')); if (r) registrationId = r.registrationId; });
    await cdp.send('ServiceWorker.enable');
    await p.goto('http://localhost:8768/offline.html');
    await p.evaluate(() => navigator.serviceWorker.register('/sw.js'));
    await p.evaluate(() => navigator.serviceWorker.ready);
    for (let i = 0; i < 40 && !registrationId; i++) await sleep(100);
    ok(!!registrationId, 'the real sw.js registers');
    if (registrationId) {
      await cdp.send('ServiceWorker.deliverPushMessage', { origin: 'http://localhost:8768', registrationId, data: JSON.stringify({ title: 'Order OS-7 shipped', body: 'ទំនិញរបស់អ្នកកំពុងមក 你的订单已发货', url: '/Orders/Details/7', tag: 'n-7' }) });
      await cdp.send('ServiceWorker.deliverPushMessage', { origin: 'http://localhost:8768', registrationId, data: JSON.stringify({ title: 'Evil', url: 'https://evil.example/' }) });
      await sleep(800);
      const shown = await p.evaluate(async () => (await (await navigator.serviceWorker.ready).getNotifications()).map(n => ({ title: n.title, body: n.body, tag: n.tag, url: n.data && n.data.url, icon: n.icon })));
      if (process.env.DEBUG_PUSH) console.log('shown:', JSON.stringify(shown));
      const first = shown.find(n => n.title === 'Order OS-7 shipped');
      ok(!!first && first.body === 'ទំនិញរបស់អ្នកកំពុងមក 你的订单已发货' && first.tag === 'n-7' && first.url === '/Orders/Details/7' && first.icon.endsWith('/img/icon-192.png'), 'a delivered push message is shown as a notification (Khmer and Chinese intact), with its page and tag');
      ok(shown.find(n => n.title === 'Evil')?.url === '/', 'a push message pointing to another site is shown but would open the home page');
    }
    await ctx.close();
  }
  await b.close(); srv.close();
})();
