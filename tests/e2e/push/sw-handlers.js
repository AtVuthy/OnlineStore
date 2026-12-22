// Checks the push and notificationclick handlers of wwwroot/sw.js with fakes (no browser, no packages needed):
//   node tests/e2e/push/sw-handlers.js
const fs = require('fs'); const path = require('path'); const vm = require('vm');
const source = fs.readFileSync(path.join(__dirname, '..', '..', '..', 'wwwroot', 'sw.js'), 'utf8');
let failed = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { failed++; process.exitCode = 1; } };

function load() {
  const handlers = {}; const shown = []; const calls = { opened: [], closed: 0 };
  let windows = [];
  const self = {
    location: { origin: 'https://shop.test' },
    addEventListener: (type, fn) => { handlers[type] = fn; },
    registration: { showNotification: (title, options) => { shown.push({ title, options }); return Promise.resolve(); } },
    clients: { matchAll: async () => windows, openWindow: async url => { calls.opened.push(url); }, claim: async () => {} },
    skipWaiting: () => Promise.resolve()
  };
  const sandbox = { self, URL, caches: {}, fetch: async () => {}, Response: { error: () => ({}) }, console };
  vm.createContext(sandbox); vm.runInContext(source, sandbox);
  return { handlers, shown, calls, setWindows: w => { windows = w; } };
}
const pushEvent = data => { let wait; return { data: data === undefined ? null : { json: () => JSON.parse(data), text: () => data }, waitUntil: p => { wait = p; }, done: () => wait }; };
const clickEvent = (url, calls) => { let wait; return { notification: { data: url === undefined ? undefined : { url }, close: () => { calls.closed++; } }, waitUntil: p => { wait = p; }, done: () => wait }; };

(async () => {
  // ---- a push message becomes a notification
  let t = load();
  let e = pushEvent(JSON.stringify({ title: 'Order OS-7 shipped', body: 'On its way', url: '/Orders/Details/7', tag: 'n-7' }));
  t.handlers.push(e); await e.done();
  ok(t.shown.length === 1 && t.shown[0].title === 'Order OS-7 shipped', 'push: a notification is shown with the title');
  ok(t.shown[0].options.body === 'On its way' && t.shown[0].options.tag === 'n-7' && t.shown[0].options.renotify === true, 'push: body, tag and renotify (a new message with the same tag alerts again)');
  ok(t.shown[0].options.data.url === '/Orders/Details/7', 'push: the page to open is kept for the tap');
  ok(t.shown[0].options.icon === '/img/icon-192.png' && t.shown[0].options.badge === '/img/icon-192.png', 'push: the shop icon is used');

  // ---- always shown, even when a shop window is open and focused (Safari cancels a subscription that gets a push and shows nothing)
  t = load(); t.setWindows([{ visibilityState: 'visible', focused: true }]);
  e = pushEvent(JSON.stringify({ title: 'Hello' })); t.handlers.push(e); await e.done();
  ok(t.shown.length === 1, 'push: shown even while the shop is open in the foreground');

  // ---- odd input never breaks it and never sends the phone elsewhere
  t = load(); e = pushEvent('just some text'); t.handlers.push(e); await e.done();
  ok(t.shown[0].title === 'Notification' && t.shown[0].options.body === 'just some text', 'push: a message that is not JSON is shown as plain text');
  t = load(); e = pushEvent(); t.handlers.push(e); await e.done();
  ok(t.shown.length === 1 && t.shown[0].title === 'Notification', 'push: a message without any data still shows something');
  t = load(); e = pushEvent('null'); t.handlers.push(e); await e.done();
  ok(t.shown.length === 1, 'push: the JSON value null does not crash it');
  for (const bad of ['https://evil.example/phish', '//evil.example', 'javascript:alert(1)', 'data:text/html,x', 'http://shop.test.evil.example/']) {
    t = load(); e = pushEvent(JSON.stringify({ title: 'x', url: bad })); t.handlers.push(e); await e.done();
    const url = t.shown[0].options.data.url;
    ok(url === '/' || url.startsWith('/'), `push: address "${bad}" cannot leave the shop (becomes ${url})`);
  }
  t = load(); e = pushEvent(JSON.stringify({ title: 'T'.repeat(500), body: 'B'.repeat(900) })); t.handlers.push(e); await e.done();
  ok(t.shown[0].title.length === 100 && t.shown[0].options.body.length === 200, 'push: very long texts are cut');

  // ---- a tap
  t = load(); const focus = []; const navigated = [];
  t.setWindows([{ focus: async () => { focus.push(1); }, navigate: async u => { navigated.push(u); } }]);
  let c = clickEvent('/Messages/Index/5', t.calls); t.handlers.notificationclick(c); await c.done();
  ok(t.calls.closed === 1, 'tap: the notification is closed');
  ok(focus.length === 1 && navigated[0] === '/Messages/Index/5' && t.calls.opened.length === 0, 'tap: an open shop window is brought forward and goes to the page');

  t = load(); t.setWindows([]);
  c = clickEvent('/Driver/Jobs', t.calls); t.handlers.notificationclick(c); await c.done();
  ok(t.calls.opened[0] === '/Driver/Jobs', 'tap: with no window open, a new one is opened on the page');

  t = load(); const second = [];
  t.setWindows([{ focus: async () => { throw new Error('gone'); }, navigate: async () => {} }, { focus: async () => { second.push('focus'); }, navigate: async u => { second.push(u); } }]);
  c = clickEvent('/x', t.calls); t.handlers.notificationclick(c); await c.done();
  ok(second.join(',') === 'focus,/x', 'tap: if one window cannot be used, the next one is tried');

  t = load(); t.setWindows([{ focus: async () => { throw new Error('closed'); } }]);
  c = clickEvent('/y', t.calls); t.handlers.notificationclick(c); await c.done();
  ok(t.calls.opened[0] === '/y', 'tap: if no window can be used, a new one is opened');

  for (const bad of ['https://evil.example/', '//evil.example', 'javascript:alert(1)']) {
    t = load(); t.setWindows([]); c = clickEvent(bad, t.calls); t.handlers.notificationclick(c); await c.done();
    ok(t.calls.opened[0] === '/', `tap: a notification carrying "${bad}" opens the home page, not that address`);
  }
  t = load(); t.setWindows([]); c = clickEvent(undefined, t.calls); t.handlers.notificationclick(c); await c.done();
  ok(t.calls.opened[0] === '/', 'tap: a notification without an address opens the home page');

  // ---- what the file must NOT do: pages and sign-in data are not stored
  ok(!/cache\.put\([^)]*notificationclick/.test(source), 'the push code does not store anything');
  console.log(failed ? `\n${failed} FAILED` : '\nall passed');
})();
